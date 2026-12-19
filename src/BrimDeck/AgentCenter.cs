using System.Text.Json;
using System.IO;
using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Agents.LocalState;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck;

// The coding agents' sessions as their hooks, companion extensions and read-only watchers report them.
// Coordinates unified identity, concurrent multi-request approvals (AgentAskRegistry), transcript watching with delayed file
// creation retries, Codex/Claude title loading, and privacy/usage enrichment on the UI thread.
internal sealed class AgentCenter
{
    private readonly AgentSessions _sessions = new();
    private readonly AgentAskRegistry _asks = new();
    private readonly NoticeCenter _notices;
    private readonly DispatcherTimer _age = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly DispatcherTimer _localWatch = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly LocalAgentStateReader _localReader = new();
    private readonly Dictionary<string, LocalAgentObservation> _localApplied = new(StringComparer.Ordinal);
    private readonly AgentUsageGate _usageGate = new();
    private bool _localScanning;
    // Where each session's transcript was read up to, by the session's canonical key.
    private readonly Dictionary<string, TranscriptTail> _tails = new(StringComparer.Ordinal);
    // How fast the model writes in each session's turns, read from the same transcripts (AgentTurn.Speed).
    private readonly AgentSpeedWatch _speeds = new();
    // Sessions whose transcript file had not appeared on disk yet when the turn started (retried on poll ticks).
    private readonly Dictionary<string, string> _pendingTails = new(StringComparer.Ordinal);
    private bool _reading;
    // The sessions that said they started and have shown no prompt yet (Report), by the session's canonical key.
    private readonly HashSet<string> _starting = new(StringComparer.Ordinal);

    public event Action? Changed;

    public AgentAskRegistry Asks => _asks;

    public AgentCenter(NoticeCenter notices)
    {
        _notices = notices;
        // Known before the first report arrives: a Doubao report is heard only while its switch is on.
        _desktopOn = notices.Settings.AgentDesktopOn.ToHashSet(StringComparer.Ordinal);
        notices.AgentReport = ReportAsync;
        notices.AgentNoticeHeld = HoldNotice;
        notices.AgentSessionIcon = SessionIcon;
        notices.AskStarted += OnAskStarted;
        // Answered on the island: single-winner settle in AgentAskRegistry. "Handle in <tool>" marks HandedBack instead of
        // leaving a buttonless zombie approval card.
        notices.Answered += (notice, key) =>
        {
            if (key == AgentHook.Terminal) HandedBack(notice);
            else Moved(notice, AgentAskStatus.Answered, key);
        };
        // The hook went away before an answer here: the tool ended it, having been answered in its own window.
        notices.Abandoned += notice => Moved(notice, AgentAskStatus.NativeHandled, null);
        _age.Tick += (_, _) =>
        {
            var now = DateTimeOffset.UtcNow;
            var expiredAsks = _asks.PruneExpired(now);
            bool changed = expiredAsks.Count > 0;
            foreach (var ask in expiredAsks)
            {
                int left = _asks.PendingCount(ask.SessionKey);
                if (_sessions.SetPendingAskCount(ask.SessionKey, left)) changed = true;
            }
            if (_sessions.Age(now, Keep)) { DropNotices(); changed = true; }
            if (changed) Changed?.Invoke();
            UpdateTimers();
            CleanIcons();
            ReleaseStale();
        };
        _watch.Tick += async (_, _) => await ReadTranscriptsAsync();
        _localWatch.Tick += async (_, _) => await PollLocalStateAsync();
        notices.AgentHistory = () => _sessions.All;
        notices.AgentsLoaded += Restore;
        if (notices.LoadedAgents is { } kept) Restore(kept);
        Changed += notices.AgentsChanged;
        UpdateTimers();
    }

    // The readers of the desktop clients whose local records are read (DesktopAgentKind.LocalRecords), by tool, and the desktop
    // clients turned on when the settings were last applied.
    private readonly Dictionary<string, CancellationTokenSource> _logs = new();
    private HashSet<string> _desktopOn = new(StringComparer.Ordinal);

    // Follows the desktop clients' switches (DeckSettings.AgentDesktopOn): a client turned off has its working sessions on this PC
    // rest (one of the same tool reported from WSL, over SSH or from a container is not the client's), and the readers of the
    // records of those turned on run, the others stop.
    public void ApplyDesktopSettings()
    {
        var on = _notices.Settings.AgentDesktopOn.ToHashSet(StringComparer.Ordinal);
        foreach (string id in _desktopOn.Except(on))
            foreach (var session in _sessions.All.Where(s => DesktopAgents.Owner(s.Harness) == id && s.Identity.IsDefaultLocal && Busy(s)).ToList())
                Report(new NoticeMessage { Type = NoticeTypes.Agent, AppId = session.Harness, Session = session.Id, State = AgentSessionStates.Idle });
        _desktopOn = on;
        ApplyDoubaoLogs();
        var reading = on.Where(DesktopAgents.ReadsRecords).ToHashSet(StringComparer.Ordinal);
        if (_logs.Count == reading.Count && reading.All(_logs.ContainsKey)) return;
        foreach (string id in _logs.Keys.Except(reading).ToArray())
        {
            _logs[id].Cancel();
            _logs.Remove(id);
        }
        foreach (var tool in DesktopAgentLog.Sources(Native.DesktopDataDirectories.Paths()))
        {
            if (!reading.Contains(tool.Id) || _logs.ContainsKey(tool.Id)) continue;
            var source = _logs[tool.Id] = new CancellationTokenSource();
            var stop = source.Token;
            var dispatcher = Dispatcher.CurrentDispatcher;
            // Serialize with hook reports, ignoring pending callbacks after switching off or restarting.
            void Receive(AgentHookPlan plan) => dispatcher.BeginInvoke(() =>
            {
                if (stop.IsCancellationRequested || plan.Report is not { } report) return;
                Report(report, fromLog: true);
                if (plan.Notice is { } notice) _notices.PostAgentLogNotice(notice);
            });
            _ = Task.Run(() => tool.Id == "mimo-desktop"
                ? MiMoDesktopTurns.RunAsync(tool, new Native.DesktopSources().QueryDatabase, Receive, stop)
                : DesktopAgentWatch.RunAsync(tool, Receive, stop));
        }
    }

    public void StopLogs()
    {
        foreach (var source in _logs.Values.Concat(_doubaoLogs.Values)) source.Cancel();
        _logs.Clear();
        _doubaoLogs.Clear();
    }

    // ----- Doubao: its plugin, and its log for what the plugin does not hear (DoubaoLogTurns) -----

    // A Doubao session's task as its log tells it: whether an organizer or sub-agents of it run (Helping), whether all its agents
    // ended (Ended), whether the plugin's Stop came (Stopped), and the finished turn (Report and its Notice) held back while they run.
    private sealed class DoubaoTurn(string task)
    {
        public readonly string Task = task;
        public bool Helping, Ended, Stopped;
        public NoticeMessage? Report, Notice;
        public DateTimeOffset HeldAt;
    }

    // By session key (harness and session, as ReportAsync makes it), and the readers of Doubao's and Doubao Work's logs.
    private readonly Dictionary<string, DoubaoTurn> _doubao = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CancellationTokenSource> _doubaoLogs = new(StringComparer.Ordinal);
    // How long after a task's agents all ended its plugin's Stop may still come: Doubao runs the hook in its sandbox, which it
    // ends after 5 seconds (2026-12-15). Without it by then, the user stopped the turn (or the hook failed): the session rests.
    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(10);

    private static string SessionKey(string harness, string session) => harness + "\u0001" + session;

    // Reads the logs of the Doubao clients on this PC while Doubao is on.
    private void ApplyDoubaoLogs()
    {
        if (!_desktopOn.Contains(DesktopAgents.Doubao))
        {
            foreach (var source in _doubaoLogs.Values) source.Cancel();
            _doubaoLogs.Clear();
            foreach (var (key, turn) in _doubao.ToArray()) Release(key, turn);
            _doubao.Clear();
            return;
        }
        foreach (var log in DesktopAgents.DoubaoLogs(Native.DesktopDataDirectories.Paths()))
        {
            if (_doubaoLogs.ContainsKey(log.Id) || !Directory.Exists(Path.GetDirectoryName(log.DirectoryPath))) continue;
            var source = _doubaoLogs[log.Id] = new CancellationTokenSource();
            var stop = source.Token;
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ = Task.Run(() => DesktopAgentWatch.RunDoubaoAsync(log, e => dispatcher.BeginInvoke(() => { if (!stop.IsCancellationRequested) DoubaoLog(e); }), stop));
        }
    }

    private void DoubaoLog(DoubaoLogEvent e)
    {
        string key = SessionKey(e.Harness, e.Session);
        var turn = _doubao.GetValueOrDefault(key);
        switch (e.Kind)
        {
            case DoubaoLogKind.Started:
                if (turn is not null) Release(key, turn);
                _doubao[key] = new DoubaoTurn(e.Task);
                break;
            case DoubaoLogKind.Helping when turn?.Task == e.Task:
                turn.Helping = true;
                break;
            case DoubaoLogKind.Ended when turn?.Task == e.Task:
                turn.Ended = true;
                _doubao.Remove(key);
                if (turn.Report is not null) { Release(key, turn); break; }
                if (turn.Stopped) break;
                var wait = new DispatcherTimer { Interval = StopWait };
                var ended = DateTimeOffset.UtcNow;
                wait.Tick += (_, _) =>
                {
                    wait.Stop();
                    // Not once a new prompt came (a report since, or its task in the log): that turn runs.
                    if (!turn.Stopped && !_doubao.ContainsKey(key) && _sessions.Find(e.Harness, e.Session) is { } session && Busy(session) && session.UpdatedAt <= ended)
                        Report(new NoticeMessage { Type = NoticeTypes.Agent, AppId = e.Harness, Session = e.Session, State = AgentSessionStates.Idle });
                };
                wait.Start();
                break;
        }
    }

    // A finished turn of Doubao (its plugin's Stop) while an organizer or sub-agents of its task still run is held until they end.
    // Returns whether the report was held.
    private bool HoldDoubao(string key, NoticeMessage message)
    {
        if (_doubao.GetValueOrDefault(key) is not { } turn) return false;
        var state = AgentSessions.Parse(message.State);
        if (state == AgentState.Done)
        {
            turn.Stopped = true;
            if (!turn.Helping || turn.Ended) return false;
            message.Icon = null;
            (turn.Report, turn.HeldAt) = (message, DateTimeOffset.UtcNow);
            return true;
        }
        // A new prompt while the helpers of the turn before still run: that turn shows finished first.
        if (state == AgentState.Working && turn.Report is not null) Release(key, turn);
        return false;
    }

    // The plugin's notice of a finished turn goes with its report: held with it, or let go unheard while Doubao is off, as its
    // reports are (ReportAsync). Only this PC's: the clients run here. Returns whether the notice is kept from the notices.
    private bool HoldNotice(NoticeMessage message)
    {
        if ((AgentKeys.Done(message.ReplaceId) ?? AgentKeys.Ask(message.ReplaceId)) is not var (harness, session)
            || DesktopAgents.Owner(harness) is not { } owner || !AgentIdentity.From(message).IsDefaultLocal) return false;
        if (!_desktopOn.Contains(owner)) return true;
        if (_doubao.GetValueOrDefault(SessionKey(harness, session)) is not { Report: not null, Notice: null } turn) return false;
        turn.Notice = message;
        return true;
    }

    private void Release(string key, DoubaoTurn turn)
    {
        var (report, notice) = (turn.Report, turn.Notice);
        (turn.Report, turn.Notice) = (null, null);
        if (report is not null) Report(report);
        if (notice is not null) _notices.PostAgentLogNotice(notice);
    }

    // A turn held longer than a working session may be silent (its log stopped telling) is shown finished.
    private void ReleaseStale()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (key, turn) in _doubao.ToArray())
            if (turn.Report is not null && now - turn.HeldAt > AgentSessions.WorkingSilence) { _doubao.Remove(key); Release(key, turn); }
    }

    // How long a silent session is kept: as long as the recent notices are (DeckSettings.NoticeHistoryHours). Before that, a
    // session idle for a day is history (AgentSessions.RecordAfter).
    private TimeSpan Keep => TimeSpan.FromHours(Math.Max(1, _notices.Settings.NoticeHistoryHours));

    private void Restore(List<AgentSession> kept)
    {
        if (!_sessions.Restore(kept, DateTimeOffset.UtcNow, Keep)) return;
        DropNotices();
        Changed?.Invoke();
        UpdateTimers();
    }

    public IReadOnlyList<AgentSession> All => _sessions.All;
    public int Count => _sessions.Count;
    public IReadOnlyList<AgentSession> Active => _sessions.Active(DateTimeOffset.UtcNow);
    public IReadOnlyList<AgentPendingAsk> PendingAsks => _asks.AllPending();
    public AgentSession? Find(string key) => _sessions.Find(key);
    public IReadOnlyList<AgentSession> ChildrenOf(string parentKey) => _sessions.ChildrenOf(parentKey);

    public bool SetPinned(AgentSession session, bool pinned)
    {
        if (!_sessions.SetPinned(session.Key, pinned)) return false;
        Changed?.Invoke();
        return true;
    }

    public bool SetMuted(AgentSession session, bool muted)
    {
        if (!_sessions.SetMuted(session.Key, muted)) return false;
        Changed?.Invoke();
        return true;
    }

    public bool UpdateUsage(string sessionKey, string? model, long? inputTokens, long? outputTokens, double? costUsd, double? contextPercent)
    {
        if (!_sessions.UpdateUsage(sessionKey, model, inputTokens, outputTokens, costUsd, contextPercent)) return false;
        Changed?.Invoke();
        return true;
    }

    private static bool Waits(AgentSession? session) => session?.State is AgentState.Approval or AgentState.Question;
    private static bool Busy(AgentSession? session) => session?.State is AgentState.Working or AgentState.Approval or AgentState.Question;

    private string ResolveSessionKey(Notice notice, string harness, string sessionId)
    {
        if (!string.IsNullOrWhiteSpace(notice.AgentSessionKey)) return notice.AgentSessionKey;
        if (!string.IsNullOrWhiteSpace(notice.Distro))
            return AgentIdentity.FormatKey(harness, AgentEnvironments.Wsl, notice.Distro, sessionId);
        string local = AgentIdentity.FormatKey(harness, AgentEnvironments.Windows, "", sessionId);
        if (_sessions.Find(local) is not null) return local;
        return _sessions.All.FirstOrDefault(s => s.Harness == harness && s.Id == sessionId && string.IsNullOrWhiteSpace(s.Distro))?.Key ?? local;
    }

    private void OnAskStarted(Notice notice, NoticeMessage message, TimeSpan timeout)
    {
        if (AgentKeys.AskFull(notice.ReplaceKey) is not var (harness, sessionId, reqId)) return;
        string sessionKey = ResolveSessionKey(notice, harness, sessionId);
        if (AgentIdentity.TryParseKey(sessionKey, out var parsedId))
        {
            harness = parsedId.Harness;
            sessionId = parsedId.NativeSessionId;
        }
        var kind = notice.Questions.Count > 0 || notice.Category == NoticeCategory.Info ? AgentAskKind.Question : AgentAskKind.Approval;
        _asks.Register(
            sessionKey: sessionKey,
            replaceKey: notice.ReplaceKey!,
            harness: harness,
            sessionId: sessionId,
            requestId: message.RequestId ?? reqId ?? message.EventId ?? notice.Id,
            kind: kind,
            title: notice.Title,
            summary: string.IsNullOrWhiteSpace(notice.Code) ? notice.Body : notice.Code,
            toolName: message.ActiveTool,
            callStamp: message.Call,
            holds: message.Holds == true,
            now: DateTimeOffset.UtcNow,
            timeout: timeout);
        int count = _asks.PendingCount(sessionKey);
        if (_sessions.SetPendingAskCount(sessionKey, count) | _sessions.SetHandedBack(sessionKey, false))
            Changed?.Invoke();
    }

    private void HandedBack(Notice notice)
    {
        if (notice.ReplaceKey is not { } rk || AgentKeys.Ask(rk) is not var (harness, sessionId)) return;
        var now = DateTimeOffset.UtcNow;
        string sessionKey = ResolveSessionKey(notice, harness, sessionId);
        _asks.TryHandBack(sessionKey, rk, now, out _);
        int remaining = _asks.PendingCount(sessionKey);
        bool changed = _sessions.SetPendingAskCount(sessionKey, remaining) | _sessions.SetHandedBack(sessionKey, remaining == 0);
        if (changed) Changed?.Invoke();
    }

    private void Moved(Notice notice, AgentAskStatus status, string? actionKey)
    {
        if (notice.ReplaceKey is not { } rk || AgentKeys.Ask(rk) is not var (harness, sessionId)) return;
        var now = DateTimeOffset.UtcNow;
        string sessionKey = ResolveSessionKey(notice, harness, sessionId);
        _asks.TrySettle(sessionKey, rk, status, actionKey, now, out _);
        // Asks handed back to the tool still wait there: the session waits until they end too.
        int remaining = _asks.PendingCount(sessionKey), inTool = _asks.HandedBackCount(sessionKey);
        bool changed = _sessions.AnsweredByKey(sessionKey, now, remaining + inTool);
        if (remaining == 0 && inTool > 0) changed |= _sessions.SetHandedBack(sessionKey, true);
        if (changed) Changed?.Invoke();
    }

    // ----- The sessions' icons (AgentIconCopies) -----

    private static readonly TimeSpan IconWait = TimeSpan.FromSeconds(1);
    private readonly Dictionary<string, Task<string?>> _copying = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Task> _taking = new(StringComparer.Ordinal);
    private string _cleaned = "\0";

    public string? SessionIcon(string harness, string id)
        => (_sessions.Find(harness, id) ?? _sessions.All.FirstOrDefault(s => s.Harness == harness && s.Id == id))?.Icon ?? AgentIcons.Ref(harness);

    public string? ToolIcon(string harness) => AgentIcons.Ref(harness) ?? _sessions.LastIcon(harness);

    private async Task<NoticeMessage> ReportAsync(NoticeMessage message)
    {
        var identity = AgentIdentity.From(message);
        string key = identity.CanonicalKey;
        // A client whose plugin lives in the user's account (Doubao) keeps reporting once its switch is off here: the plugin stays
        // in the account, and the user removes it in the client. Its reports are let go unheard.
        if (identity.IsDefaultLocal && DesktopAgents.Owner(identity.Harness) is { } owner && !_desktopOn.Contains(owner)) return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
        if (identity.IsDefaultLocal && HoldDoubao(key, message)) return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
        string? path = message.Icon is { Length: > 0 } named && message.HideIcon != true && AgentSessions.Parse(message.State) != AgentState.Ended ? named.Trim() : null;
        message.Icon = null;
        if (path is null && !_taking.ContainsKey(key)) return Report(message);
        var earlier = _taking.GetValueOrDefault(key) ?? Task.CompletedTask;
        var taken = new TaskCompletionSource();
        _taking[key] = taken.Task;
        try
        {
            Task<string?>? late = null;
            var copying = path is null ? null : Copy(path);
            await earlier;
            if (copying is not null)
            {
                if (await Task.WhenAny(copying, Task.Delay(IconWait)) == copying) message.Icon = await copying;
                else late = copying;
            }
            var reply = Report(message);
            if (late is not null) _ = late.ContinueWith(done => IconByKey(key, done.Result), TaskScheduler.FromCurrentSynchronizationContext());
            return reply;
        }
        finally
        {
            taken.SetResult();
            if (_taking.GetValueOrDefault(key) == taken.Task) _taking.Remove(key);
        }
    }

    private Task<string?> Copy(string path)
    {
        if (_copying.TryGetValue(path, out var copying)) return copying;
        _copying[path] = copying = Task.Run(() => AgentIconCopies.Make(path));
        _ = copying.ContinueWith(_ => _copying.Remove(path), TaskScheduler.FromCurrentSynchronizationContext());
        return copying;
    }

    private void IconByKey(string key, string? copy)
    {
        if (copy is not null && _sessions.IconedByKey(key, copy)) Changed?.Invoke();
    }

    private void CleanIcons()
    {
        if (_notices.Settings.NoticeHistory && !_notices.HistoryLoaded) return;
        var keep = _sessions.All.Select(s => s.Icon).OfType<string>().ToHashSet(StringComparer.Ordinal);
        string mark = string.Join('|', keep.Order(StringComparer.Ordinal));
        if (mark == _cleaned && _copying.Count == 0) return;
        _cleaned = mark;
        _ = Task.Run(() => AgentIconCopies.Clean(keep));
    }

    internal NoticeMessage Report(NoticeMessage message, bool fromLog = false)
    {
        var identity = AgentIdentity.From(message);
        string harness = identity.Harness, id = identity.NativeSessionId, key = identity.CanonicalKey;
        var before = _sessions.Find(key);
        var now = DateTimeOffset.UtcNow;

        // A report of a turn's speed alone changes nothing else (AgentSessions.Speed); one that names no session or turn BrimDeck
        // knows is refused, so that the sender hears it went nowhere.
        if (message.State is null)
        {
            var sped = _sessions.Speed(message);
            if (sped == TurnSpeedResult.Changed) Changed?.Invoke();
            return sped switch
            {
                TurnSpeedResult.NoSession => NoticeProtocol.Reply(NoticeResults.Rejected, "no-session", message.EventId),
                TurnSpeedResult.NoTurn => NoticeProtocol.Reply(NoticeResults.Rejected, "no-turn", message.EventId),
                _ => NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId)
            };
        }

        // Read-only IDE companion extension heartbeats enrich existing sessions sharing the same workspace/environment
        // instead of creating phantom standalone IDE rows when no matching session id exists.
        if (before is null && message.ReadOnly == true && AgentSourceKinds.Normalize(message.SourceKind) == AgentSourceKinds.Extension)
        {
            if (_sessions.EnrichHostByWorkspace(message)) Changed?.Invoke();
            return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
        }

        // With notices off an approval or question still shows as waiting: the tool asks in its own window, and the collapsed
        // row is where the user sees that it waits (the hook gets no answer here and leaves it to the tool).
        if (_sessions.Apply(message, now, out bool stateAccepted)) { DropNotices(); Changed?.Invoke(); }
        var session = _sessions.Find(key);
        if (id.Length > 0 && AgentSessions.Parse(message.State) is not null) Seen(harness, message.Distro);

        bool prompted = message.Title is { Length: > 0 } && session?.State == AgentState.Working
            && !(Busy(before) && before!.Prompt == session.Prompt);
        if (session is null) _starting.Remove(key);
        else if (before is null && session.State == AgentState.Started) _starting.Add(key);
        else if (Busy(session))
        {
            bool first = _starting.Remove(key) || before is null;
            if ((first || prompted || fromLog && !Busy(before)) && !session.Muted)
                _notices.PostAgentPrompt(session.Harness, session.Id, session.Name, session.Project, prompted ? session.Prompt : "", first: first, distro: session.Distro, sessionKey: session.Key);
        }
        else if (session.State is AgentState.Done or AgentState.Failed) _starting.Remove(key);

        string? askDistro = session?.Distro ?? message.Distro;
        if (stateAccepted)
        {
            if (!Waits(session))
            {
                _asks.CloseSession(key, AgentAskStatus.NativeHandled, now);
                _notices.CloseAsk(AgentKeys.For(harness, id), distro: askDistro, sessionKey: key);
            }
            else if (AgentSessions.Parse(message.State) == AgentState.Working)
            {
                if (AgentKeysWire.Request(message.RequestId) is { } completedReq)
                {
                    if (_asks.TrySettleByRequestId(key, completedReq, AgentAskStatus.NativeHandled, now, out var settled) && settled is not null)
                        _notices.CloseAsk(settled.ReplaceKey, exact: true, distro: askDistro, sessionKey: key);
                    // An ask only told on the island (handled in the tool's window) was never registered: its notice goes by its key.
                    else _notices.CloseAsk(AgentKeys.For(harness, id, completedReq), exact: true, distro: askDistro, sessionKey: key);
                }
                else if (message.Call is { Length: > 0 } completedCall)
                {
                    foreach (var settled in _asks.SettleByCall(key, completedCall, AgentAskStatus.NativeHandled, now))
                        _notices.CloseAsk(settled.ReplaceKey, exact: true, distro: askDistro, sessionKey: key);
                }
                _sessions.SetPendingAskCount(key, _asks.PendingCount(key));
            }
        }

        if (session is null)
        {
            _tails.Remove(key);
            _pendingTails.Remove(key);
        }
        else if (message.Title is { Length: > 0 } && session.State == AgentState.Working || !Busy(before) || (!_tails.ContainsKey(key) && !_pendingTails.ContainsKey(key)))
        {
            Follow(session);
        }

        if (!fromLog && session is not null && (before is null || session.State is AgentState.Done or AgentState.Failed && before.State != session.State))
        {
            FireAndForget(ReadTitleAsync(session));
            FireAndForget(ReadUsageAsync(session));
        }
        if (session is { Turns.Count: > 0, Transcript: { Length: > 0 } } && session.Turns[^1].Prompt.Length == 0)
            FireAndForget(ReadPromptAsync(session));
        UpdateTimers();
        return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
    }

    private async Task ReadUsageAsync(AgentSession session)
    {
        if (!IsLocalDrivePath(session.Transcript)) return;
        string key = session.Key;
        long token = _usageGate.Begin(key);
        try
        {
            var usage = await Task.Run(() => AgentUsageLinker.ReadTranscriptUsage(session));
            if (!_usageGate.TryAccept(key, token)) return;
            if (usage is not null && _sessions.UpdateUsage(key, usage.Model, usage.TokenInput, usage.TokenOutput, usage.CostUsd, null))
                Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    public void RefreshLocalWatch() => UpdateTimers();

    private async Task PollLocalStateAsync()
    {
        if (_localScanning || !_notices.Settings.AgentLocalStateWatch) return;
        _localScanning = true;
        try
        {
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var now = DateTimeOffset.UtcNow;
            var observations = await Task.Run(() => _localReader.Scan(roaming, home, now));
            bool changed = false;
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var obs in observations)
            {
                string obsKey = obs.Harness + "|" + obs.SessionId;
                seenKeys.Add(obsKey);
                if (_localApplied.TryGetValue(obsKey, out var prev) && prev == obs) continue;
                _localApplied[obsKey] = obs;
                if (_sessions.Apply(obs.ToNoticeMessage(), now)) changed = true;
            }
            foreach (var stale in _localApplied.Keys.Where(k => !seenKeys.Contains(k)).ToList())
                _localApplied.Remove(stale);
            if (changed) { DropNotices(); UpdateTimers(); Changed?.Invoke(); }
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        finally { _localScanning = false; }
    }

    // Builds a sanitized JSON diagnostic report (redacting usernames, credentials and private payloads).
    public string BuildSanitizedDiagnostics(DeckSettings settings)
    {
        var summary = new
        {
            generatedAt = DateTimeOffset.UtcNow.ToString("O"),
            noticesEnabled = _notices.Enabled,
            localStateWatch = settings.AgentLocalStateWatch,
            privacyMode = settings.AgentPrivacyMode,
            discoveredWindowsTools = settings.AgentHarnessesFound,
            discoveredWslTools = settings.AgentWslFound.Select(e => new { e.HarnessId, e.Distro, home = AgentPrivacy.SanitizeForDiagnostics(e.Home) }),
            connectedTools = settings.AgentHarnessesSeen,
            pendingAsks = _asks.AllPending().Select(a => new { a.Harness, a.Kind, a.Status, a.Holds, createdAt = a.CreatedAt }),
            sessions = _sessions.All.Select(s => new
            {
                s.Harness,
                s.Environment,
                ns = AgentPrivacy.SanitizeForDiagnostics(s.Namespace),
                state = s.State.ToString(),
                health = s.ConnectionHealth.ToString(),
                hostApp = AgentPrivacy.SanitizeForDiagnostics(s.HostApp),
                s.SourceKind,
                s.IsReadOnly,
                s.PendingAskCount,
                s.HandedBack,
                s.Pinned,
                s.Muted,
                model = AgentPrivacy.SanitizeForDiagnostics(s.Model),
                s.TokenInput,
                s.TokenOutput,
                s.CostUsd,
                turns = s.Turns.Count,
                updatedAt = s.UpdatedAt
            })
        };
        return JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true });
    }

    private static void FireAndForget(Task task)
    {
        _ = task.ContinueWith(t => { if (t.Exception is { } ex) NoticeCenter.Log(ex.GetBaseException()); }, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }

    private readonly HashSet<string> _titling = new(StringComparer.Ordinal);

    private async Task ReadTitleAsync(AgentSession session)
    {
        // Fix Major #4: Codex titles come from ~/.codex/session_index.jsonl even when session.Transcript is null.
        bool isCodexLocal = session.Harness == "codex" && session.Environment == AgentEnvironments.Windows;
        if (!isCodexLocal && !IsLocalDrivePath(session.Transcript)) return;
        if (!_titling.Add(session.Key)) return;
        try
        {
            string? localTranscript = IsLocalDrivePath(session.Transcript) ? session.Transcript : null;
            var title = await Task.Run(() => AgentTitles.Read(session.Harness, session.Id, localTranscript));
            if (_sessions.TitledByKey(session.Key, title)) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        finally { _titling.Remove(session.Key); }
    }

    private readonly Dictionary<string, DateTimeOffset> _promptRead = new(StringComparer.Ordinal);

    private async Task ReadPromptAsync(AgentSession session)
    {
        if (!IsLocalDrivePath(session.Transcript)) return;
        string key = session.Key;
        var turn = session.Turns[^1].StartedAt;
        if (_promptRead.TryGetValue(key, out var read) && read == turn) return;
        _promptRead[key] = turn;
        try
        {
            var prompt = await Task.Run(() => AgentTitles.LastPromptOf(session.Transcript));
            if (_sessions.PromptedByKey(key, prompt)) Changed?.Invoke();
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
    }

    private static string NormDistro(string? distro) => string.IsNullOrWhiteSpace(distro) ? "" : distro.Trim().ToLowerInvariant();

    private void DropNotices()
    {
        var dropped = _sessions.TakeDropped();
        if (dropped.Count == 0) return;
        var goneKeys = dropped.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
        var goneLegacyIds = dropped
            .Where(s => s.Environment is AgentEnvironments.Windows or AgentEnvironments.Wsl)
            .Select(s => (s.Harness, s.Id, NormDistro(s.Distro))).ToHashSet();
        var notices = _notices.Hub.Notices.Where(n =>
            !string.IsNullOrEmpty(n.AgentSessionKey)
                ? goneKeys.Contains(n.AgentSessionKey)
                : (AgentKeys.Done(n.ReplaceKey) ?? AgentKeys.Started(n.ReplaceKey) ?? AgentKeys.Ask(n.ReplaceKey)) is var (harness, session)
                    && goneLegacyIds.Contains((harness, session, NormDistro(n.Distro)))).ToList();
        if (notices.Count > 0) _notices.Delete(notices);
    }

    public void ClearRecords()
    {
        if (!_sessions.ClearRecords()) return;
        UpdateTimers();
        Changed?.Invoke();
    }

    public void Forget(AgentSession session)
    {
        if (!_sessions.ForgetByKey(session.Key)) return;
        _asks.CloseSession(session.Key, AgentAskStatus.Dismissed, DateTimeOffset.UtcNow);
        _tails.Remove(session.Key);
        _pendingTails.Remove(session.Key);
        _usageGate.Invalidate(session.Key);
        _localApplied.Remove(session.Harness + "|" + session.Id);
        UpdateTimers();
        Changed?.Invoke();
    }

    private void Seen(string harness, string? distro)
    {
        // Doubao Work's sessions connect Doubao, whose one plugin serves both clients.
        if (AgentHarnesses.Find(harness) is null && DesktopAgents.Owner(harness) is { } owner) { _notices.MarkAgentSeen(owner); return; }
        if (AgentHarnesses.Find(harness) is null) return;
        string key = string.IsNullOrWhiteSpace(distro) ? harness : WslAgentHarnesses.SeenKey(distro.Trim(), harness);
        _notices.MarkAgentSeen(key);
    }

    private static bool IsLocalDrivePath(string? file)
        => file is { Length: > 3 } && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is '\\' or '/';

    private void Follow(AgentSession session)
    {
        _tails.Remove(session.Key);
        _pendingTails.Remove(session.Key);
        if (!IsLocalDrivePath(session.Transcript) || session.Transcript is not { } file) return;
        long length = AgentTranscripts.Length(file);
        if (length >= 0) _tails[session.Key] = new TranscriptTail(file, length);
        else _pendingTails[session.Key] = file; // Delayed file creation retry (Minor #15).
    }

    private async Task ReadTranscriptsAsync()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            if (_pendingTails.Count > 0)
            {
                var pendingList = _pendingTails.Where(p => _sessions.Find(p.Key) is { } s && Busy(s)).ToList();
                if (pendingList.Count > 0)
                {
                    var opened = await Task.Run(() => pendingList
                        .Where(p => AgentTranscripts.Length(p.Value) >= 0)
                        .Select(p => (p.Key, Tail: new TranscriptTail(p.Value, 0)))
                        .ToList());
                    foreach (var (key, tail) in opened)
                    {
                        if (_pendingTails.Remove(key) && _sessions.Find(key) is { } s && Busy(s))
                            _tails[key] = tail;
                    }
                }
            }

            var reads = new List<(AgentSession Session, TranscriptTail Tail)>();
            foreach (var (key, tail) in _tails)
                if (_sessions.Find(key) is { } session && Busy(session)) reads.Add((session, tail));
            var now = DateTimeOffset.UtcNow;
            var timed = _sessions.All.Where(s => AgentSpeedWatch.Wanted(s, now)).ToList();
            if (reads.Count == 0 && timed.Count == 0) return;
            var stopped = reads.Count == 0 ? [] : await Task.Run(() => reads.Where(read => Stopped(read.Tail)).ToList());
            bool changed = false;
            // A turn's speed so far, or once it ended, reported as a sender would report it (by the turn's id, so that a session
            // that started another turn meanwhile keeps the speed on the turn it was read for).
            foreach (var (session, turnId, speed) in timed.Count == 0 ? [] : await _speeds.ReadAsync(timed, now))
                Report(AgentSessions.SpeedReport(session, turnId, speed));
            foreach (var (session, tail) in stopped)
            {
                if (!ReferenceEquals(_tails.GetValueOrDefault(session.Key), tail) || !_sessions.InterruptedByKey(session.Key, now)) continue;
                _asks.CloseSession(session.Key, AgentAskStatus.NativeHandled, now);
                _notices.CloseAsk(AgentKeys.For(session.Harness, session.Id), distro: session.Distro, sessionKey: session.Key);
                changed = true;
            }
            if (changed) Changed?.Invoke();
        }
        finally { _reading = false; UpdateTimers(); }
    }

    private static bool Stopped(TranscriptTail tail)
    {
        bool stopped = false;
        foreach (var line in tail.Read())
        {
            if (!line.Contains(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) continue;
            using var record = AgentTranscripts.Record(line);
            stopped |= record is not null && AgentTranscripts.Interrupted(record.RootElement);
        }
        return stopped;
    }

    // The timers run only while there is a session to age, and one whose transcript is read (for a stopped turn, or for its speed).
    private void UpdateTimers()
    {
        if (_sessions.Count > 0 && !_age.IsEnabled) _age.Start(); else if (_sessions.Count == 0) _age.Stop();
        bool watch = false;
        foreach (var key in _tails.Keys.ToList())
        {
            var session = _sessions.Find(key);
            if (session is null) _tails.Remove(key);
            else if (Busy(session)) watch = true;
        }
        var now = DateTimeOffset.UtcNow;
        watch |= _sessions.All.Any(s => AgentSpeedWatch.Wanted(s, now));
        _speeds.Keep(key => _sessions.Find(key) is not null);
        foreach (var key in _pendingTails.Keys.ToList())
        {
            var session = _sessions.Find(key);
            if (session is null) _pendingTails.Remove(key);
            else if (Busy(session)) watch = true;
        }
        _starting.RemoveWhere(key => _sessions.Find(key) is null);
        foreach (var key in _promptRead.Keys.ToList())
            if (_sessions.Find(key) is null) _promptRead.Remove(key);
        _usageGate.Prune(key => _sessions.Find(key) is not null);
        if (watch && !_watch.IsEnabled) _watch.Start(); else if (!watch) _watch.Stop();
        bool wantLocal = _notices.Settings.AgentLocalStateWatch;
        if (wantLocal && !_localWatch.IsEnabled) { _localWatch.Start(); FireAndForget(PollLocalStateAsync()); }
        else if (!wantLocal && _localWatch.IsEnabled) _localWatch.Stop();
    }

    public void Clear() { _sessions.Clear(); _asks.Clear(); _tails.Clear(); _pendingTails.Clear(); _speeds.Clear(); _starting.Clear(); _usageGate.Clear(); _localApplied.Clear(); UpdateTimers(); Changed?.Invoke(); }
}
