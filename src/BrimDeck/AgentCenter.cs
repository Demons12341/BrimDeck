using System.Text.Json;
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
    private readonly Dictionary<string, long> _usageGen = new(StringComparer.Ordinal);
    private bool _localScanning;
    // Where each session's transcript was read up to, by the session's canonical key.
    private readonly Dictionary<string, TranscriptTail> _tails = new(StringComparer.Ordinal);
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
        notices.AgentReport = ReportAsync;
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
        };
        _watch.Tick += async (_, _) => await ReadTranscriptsAsync();
        _localWatch.Tick += async (_, _) => await PollLocalStateAsync();
        notices.AgentHistory = () => _sessions.All;
        notices.AgentsLoaded += Restore;
        if (notices.LoadedAgents is { } kept) Restore(kept);
        Changed += notices.AgentsChanged;
        UpdateTimers();
    }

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
        int remaining = _asks.PendingCount(sessionKey);
        if (_sessions.AnsweredByKey(sessionKey, now, remaining)) Changed?.Invoke();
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

    internal NoticeMessage Report(NoticeMessage message)
    {
        var identity = AgentIdentity.From(message);
        string harness = identity.Harness, id = identity.NativeSessionId, key = identity.CanonicalKey;
        var before = _sessions.Find(key);
        var now = DateTimeOffset.UtcNow;

        // Read-only IDE companion extension heartbeats enrich existing sessions sharing the same workspace/environment
        // instead of creating phantom standalone IDE rows when no matching session id exists.
        if (before is null && message.ReadOnly == true && AgentSourceKinds.Normalize(message.SourceKind) == AgentSourceKinds.Extension)
        {
            if (_sessions.EnrichHostByWorkspace(message)) Changed?.Invoke();
            return NoticeProtocol.Reply(NoticeResults.Accepted, null, message.EventId);
        }

        // Avoid split state when NoticesEnabled=false: do not leave unactionable island approval spinners stuck when
        // notifications are disabled (Major #10).
        if (!_notices.Enabled && AgentSessions.Parse(message.State) is AgentState.Approval or AgentState.Question && message.ReadOnly != true)
        {
            message = new NoticeMessage
            {
                Version = message.Version, Type = message.Type, EventId = message.EventId, AppId = message.AppId,
                AppName = message.AppName, Session = message.Session, Distro = message.Distro, Env = message.Env,
                RemoteHost = message.RemoteHost, HostApp = message.HostApp, HostPid = message.HostPid, HostHwnd = message.HostHwnd,
                Workspace = message.Workspace, Context = message.Context, Title = message.Title, Body = message.Body,
                State = AgentSessionStates.Working, Call = message.Call, Transcript = message.Transcript, Icon = message.Icon,
                HideIcon = message.HideIcon, ActiveTool = message.ActiveTool, ToolSummary = message.ToolSummary,
                ParentSession = message.ParentSession, SubagentId = message.SubagentId, SubagentType = message.SubagentType,
                SourceKind = message.SourceKind, Seq = message.Seq, CreatedAt = message.CreatedAt, TurnId = message.TurnId,
                Model = message.Model, TokenInput = message.TokenInput, TokenOutput = message.TokenOutput, CostUsd = message.CostUsd,
                ContextPercent = message.ContextPercent
            };
        }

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
            if ((first || prompted) && !session.Muted)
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
                if (message.RequestId is { Length: > 0 } completedReq)
                {
                    if (_asks.TrySettleByRequestId(key, completedReq, AgentAskStatus.NativeHandled, now, out var settled) && settled is not null)
                        _notices.CloseAsk(settled.ReplaceKey, exact: true, distro: askDistro, sessionKey: key);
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

        if (session is not null && (before is null || session.State is AgentState.Done or AgentState.Failed && before.State != session.State))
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
        long gen = _usageGen.GetValueOrDefault(key) + 1;
        _usageGen[key] = gen;
        try
        {
            var usage = await Task.Run(() => AgentUsageLinker.ReadTranscriptUsage(session));
            if (_usageGen.GetValueOrDefault(key) != gen) return;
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
        _usageGen.Remove(session.Key);
        _localApplied.Remove(session.Harness + "|" + session.Id);
        UpdateTimers();
        Changed?.Invoke();
    }

    private void Seen(string harness, string? distro)
    {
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
            if (reads.Count == 0) return;
            var stopped = await Task.Run(() => reads.Where(read => Stopped(read.Tail)).ToList());
            bool changed = false;
            var now = DateTimeOffset.UtcNow;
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
        foreach (var key in _pendingTails.Keys.ToList())
        {
            var session = _sessions.Find(key);
            if (session is null) _pendingTails.Remove(key);
            else if (Busy(session)) watch = true;
        }
        _starting.RemoveWhere(key => _sessions.Find(key) is null);
        foreach (var key in _promptRead.Keys.ToList())
            if (_sessions.Find(key) is null) _promptRead.Remove(key);
        foreach (var key in _usageGen.Keys.ToList())
            if (_sessions.Find(key) is null) _usageGen.Remove(key);
        if (watch && !_watch.IsEnabled) _watch.Start(); else if (!watch) _watch.Stop();
        bool wantLocal = _notices.Settings.AgentLocalStateWatch;
        if (wantLocal && !_localWatch.IsEnabled) { _localWatch.Start(); FireAndForget(PollLocalStateAsync()); }
        else if (!wantLocal && _localWatch.IsEnabled) _localWatch.Stop();
    }

    public void Clear() { _sessions.Clear(); _asks.Clear(); _tails.Clear(); _pendingTails.Clear(); _starting.Clear(); _usageGen.Clear(); _localApplied.Clear(); UpdateTimers(); Changed?.Invoke(); }
}
