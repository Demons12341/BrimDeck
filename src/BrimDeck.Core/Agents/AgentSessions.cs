using System.Text.Json.Serialization;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// What a coding agent's session is doing, as its hooks or bridges report it (NoticeMessage of type "agent").
public enum AgentState
{
    Started,
    Working,
    Approval,
    Question,
    Done,
    Idle,
    Ended,
    Paused,
    Failed,
    Interrupted,
    Disconnected
}

// Connection health orthogonal to turn lifecycle: distinguishes live verified hooks from restored history or stale links.
public enum AgentConnectionHealth { Live, Restored, Stale, Disconnected }

// One session of a coding agent. Harness is the tool's id (AgentHarnessIds), Name the name it is shown by; Project the folder
// it works in (its last part); Prompt what it was last asked; Message what it said last. Since: when its current task began,
// the start of the working turn (a wait for the user within it does not start it again); the collapsed row counts from it.
public sealed record AgentSession(string Harness, string Name, string Id, AgentState State, string Project, string Prompt, string Message,
    DateTimeOffset StartedAt, DateTimeOffset UpdatedAt)
{
    // Environment & namespace keep Windows, WSL distros, Remote SSH and Dev Containers isolated while preserving
    // "<harness>\u0001<id>" keys for default local Windows sessions.
    public string Environment { get; init; } = AgentEnvironments.Windows;
    public string Namespace { get; init; } = "";
    public string? Distro { get; init; }
    public string? RemoteHost { get; init; }

    [JsonIgnore] public AgentIdentity Identity => new(Harness, Environment, Namespace, Id);
    [JsonIgnore] public string Key => AgentIdentity.FormatKey(Harness, Environment, Namespace, Id);

    public DateTimeOffset Since { get; init; } = UpdatedAt;
    // While it waits for the user: the mark of the tool call it waits on (NoticeMessage.Call), when its hook gave one,
    // plus all active concurrent call stamps so finishing one sibling approval never clears another pending approval.
    public string? Call { get; init; }
    public IReadOnlyList<string> PendingCalls { get; init; } = [];
    // The file the tool writes the session to, when its hook names one (AgentTranscripts).
    public string? Transcript { get; init; }
    // The session's name in its tool, read from the tool's own files (AgentTitles); null when none was read.
    public string? Title { get; init; }
    // The icon its reports gave it (brim agent report --icon): BrimDeck's copy of the picture ("agent-icon:<name>", which
    // AgentCenter puts in the report's Icon in place of the file), null for none. A report without an icon keeps it; one that
    // asks for none (HideIcon) takes it away.
    public string? Icon { get; init; }
    // The first prompt BrimDeck saw, which names the session when its tool gives no name.
    public string FirstPrompt { get; init; } = "";
    // Its turns as BrimDeck saw them, the oldest first, the newest last.
    public IReadOnlyList<AgentTurn> Turns { get; init; } = [];

    // Host IDE / terminal attribution and workspace root for accurate jump-to-source.
    public string? HostApp { get; init; }
    public int? HostPid { get; init; }
    public long? HostHwnd { get; init; }
    public string? WorkspacePath { get; init; }
    // A report since BrimDeck started said that Project and WorkspacePath are where the session started (NoticeMessage.AtLaunch).
    [JsonIgnore] public bool StartKnown { get; init; }

    // Parent/subagent hierarchy and live tool activity.
    public string? ParentSessionKey { get; init; }
    public string? SubagentId { get; init; }
    public string? SubagentType { get; init; }
    public string? ActiveTool { get; init; }
    public string? ToolSummary { get; init; }
    public string? ErrorDetail { get; init; }

    // Multi-source provenance, connection health, concurrency, user curation and linked telemetry.
    public string SourceKind { get; init; } = AgentSourceKinds.Hook;
    public string HostSourceKind { get; init; } = AgentSourceKinds.System;
    public bool IsReadOnly { get; init; }
    public AgentConnectionHealth ConnectionHealth { get; init; } = AgentConnectionHealth.Live;
    public int PendingAskCount { get; init; }
    public bool HandedBack { get; init; }
    public bool Pinned { get; init; }
    public bool Muted { get; init; }

    // Reliable usage correlation (populated only when transcript or session id matches with certainty).
    public string? Model { get; init; }
    public long? TokenInput { get; init; }
    public long? TokenOutput { get; init; }
    public double? CostUsd { get; init; }
    public double? ContextPercent { get; init; }

    // What the notices page calls the session: its name in its tool, else its first prompt, else its folder, else its tool.
    [JsonIgnore] public string Shown => Title is { Length: > 0 } title ? title : FirstPrompt.Length > 0 ? FirstPrompt : Project.Length > 0 ? Project : Name;
}

// How a turn ended: it still runs (or waits for the user), it finished, the user stopped it, it failed, or the session fell
// silent with no word of how it ended (a terminal closed, BrimDeck not running then).
public enum AgentTurnEnd { Running, Done, Stopped, Failed, Unknown }

// One turn of a session: the prompt that started it, when it started and ended, how, and the last thing the agent said in it.
// Id: the TurnId of the report that started it, else one BrimDeck gave it; reports name the turn by it (null for a turn kept from
// a version without it). Speed: how fast the model wrote in it, as reports said (NoticeMessage.TurnSpeed: from a hook, a script,
// or AgentSpeedWatch reading the session's records), from the source SpeedSource (AgentSourceKinds); null while no response of it
// ended, for a tool whose records are not read and that reports none, and for a turn kept from a version without it.
public sealed record AgentTurn(string Prompt, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, AgentTurnEnd End, string Reply)
{
    public string? Id { get; init; }
    public AgentSpeed? Speed { get; init; }
    public string? SpeedSource { get; init; }
}

// What a report of a turn's speed did (AgentSessions.Speed): changed it; left it, the same or from a weaker source than the one it
// has; or found no session, or no turn of that TurnId.
public enum TurnSpeedResult { Changed, Kept, NoSession, NoTurn }

// The sessions BrimDeck knows of, with their turns. They are kept with the recent notices (NoticeHistory, for as long as the
// notices are), so that a restart brings them back (Restore). A session that works but reports nothing for a while counts as
// idle: a terminal closed without its session ending says nothing more.
public sealed class AgentSessions
{
    // How long a finished turn shows, on the collapsed row and on the notices page, before the session counts as idle.
    public static readonly TimeSpan DoneFor = TimeSpan.FromMinutes(10);
    // How long a working session may be silent before it counts as idle (a long tool run says nothing between hooks).
    public static readonly TimeSpan WorkingSilence = TimeSpan.FromMinutes(30);
    // How long a silent session counts as idle; after that it is history (AgentState.Ended): still one row, listed last, in
    // none of the states counted. It leaves, with its notices, once the recent notices are no longer kept that long (Age's keep).
    public static readonly TimeSpan RecordAfter = TimeSpan.FromHours(24);
    // Window during which a late out-of-order Working/PostToolUse hook without a new prompt cannot regress a terminal Done/Failed/Interrupted turn.
    public static readonly TimeSpan LateHookGrace = TimeSpan.FromSeconds(4);
    private const int EventDedupLimit = 64;

    private sealed class EventGuard
    {
        private readonly Queue<string> _order = new();
        private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
        public long? LastSeq;
        public DateTimeOffset? LastTerminalAt;
        public string? LastTerminalTurnId;

        public bool RememberEvent(string? eventId)
        {
            if (string.IsNullOrWhiteSpace(eventId)) return true;
            if (!_seen.Add(eventId)) return false;
            _order.Enqueue(eventId);
            while (_order.Count > EventDedupLimit) _seen.Remove(_order.Dequeue());
            return true;
        }
    }

    private readonly Dictionary<string, AgentSession> _sessions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EventGuard> _guards = new(StringComparer.Ordinal);
    private IReadOnlyList<AgentSession>? _cachedAll;

    private void Invalidate() => _cachedAll = null;

    // In the order the collapsed row and the panel show them: those waiting for the user first, then failed/working, then finished,
    // with pinned sessions prioritized within the same urgency tier. Cached until mutation.
    public IReadOnlyList<AgentSession> All => _cachedAll ??=
        [.. _sessions.Values.OrderBy(s => Rank(s.State)).ThenByDescending(s => s.Pinned).ThenByDescending(s => s.UpdatedAt)];

    // The sessions worth showing on the collapsed row: waiting for the user, working, failed recently, or finished a short while ago.
    public IReadOnlyList<AgentSession> Active(DateTimeOffset now) => [.. All.Where(s =>
        !s.Muted && (s.State is AgentState.Approval or AgentState.Question or AgentState.Working
            || s.State is AgentState.Done or AgentState.Failed && now - s.UpdatedAt < DoneFor))];

    public static int Rank(AgentState state) => state switch
    {
        AgentState.Approval or AgentState.Question => 0,
        AgentState.Failed => 1,
        AgentState.Working => 2,
        AgentState.Done => 3,
        AgentState.Paused or AgentState.Interrupted or AgentState.Disconnected => 3,
        AgentState.Started or AgentState.Idle => 4,
        _ => 5
    };

    public static AgentState? Parse(string? state) => state switch
    {
        AgentSessionStates.Started => AgentState.Started,
        AgentSessionStates.Working => AgentState.Working,
        AgentSessionStates.Approval => AgentState.Approval,
        AgentSessionStates.Question => AgentState.Question,
        AgentSessionStates.Paused => AgentState.Paused,
        AgentSessionStates.Done => AgentState.Done,
        AgentSessionStates.Failed => AgentState.Failed,
        AgentSessionStates.Interrupted => AgentState.Interrupted,
        AgentSessionStates.Idle => AgentState.Idle,
        AgentSessionStates.Disconnected => AgentState.Disconnected,
        AgentSessionStates.Ended => AgentState.Ended,
        _ => null
    };

    public int Count => _sessions.Count;
    public AgentSession? Find(string key) => _sessions.GetValueOrDefault(key);
    public AgentSession? Find(string harness, string id) => Find(harness + AgentIdentity.Separator + id);
    public AgentSession? Find(AgentIdentity identity) => Find(identity.CanonicalKey);

    // Takes one report (validated: NoticeProtocol.Validate). True when what is shown changed.
    public bool Apply(NoticeMessage message, DateTimeOffset now) => Apply(message, now, out _);

    // Takes one report and reports whether it changed anything, and whether its state transition/completion was accepted (as
    // opposed to rejected as stale, duplicate, authority-downgraded or subagent-metadata-only) so callers never settle asks on
    // rejected events. A report without a state carries only a turn's speed; one with both changes the state first, so that the
    // speed of a turn the report ends goes to that turn.
    public bool Apply(NoticeMessage message, DateTimeOffset now, out bool stateAccepted)
    {
        stateAccepted = false;
        if (message.Type != NoticeTypes.Agent) return false;
        bool changed = message.State is not null && ApplyState(message, now, out stateAccepted);
        if (message.TurnSpeed is not null) changed |= Speed(message) == TurnSpeedResult.Changed;
        return changed;
    }

    private bool ApplyState(NoticeMessage message, DateTimeOffset now, out bool stateAccepted)
    {
        stateAccepted = false;
        if (message.Type != NoticeTypes.Agent || Parse(message.State) is not { } state || string.IsNullOrWhiteSpace(message.AppId) || string.IsNullOrWhiteSpace(message.Session)) return false;
        if (!AgentEnvironments.TryNormalize(message.Env, message.Distro, out _)) return false;
        var identity = AgentIdentity.From(message);
        string harness = identity.Harness, id = identity.NativeSessionId, key = identity.CanonicalKey;
        _sessions.TryGetValue(key, out var before);
        // The end of a session not known is not taken (below): no guard is kept for it either, as none would ever be removed.
        if (state == AgentState.Ended && before is null) return false;

        if (!_guards.TryGetValue(key, out var guard)) _guards[key] = guard = new EventGuard();
        if (!guard.RememberEvent(message.EventId)) return false;
        if (message.Seq is { } seq)
        {
            if (guard.LastSeq is { } lastSeq && seq <= lastSeq) return false;
            guard.LastSeq = seq;
        }

        string sourceKind = AgentSourceKinds.Normalize(message.SourceKind);
        bool incomingReadOnly = message.ReadOnly == true || sourceKind is AgentSourceKinds.LocalState or AgentSourceKinds.System;

        // The session ended: it stays, one row with its turns and notices, as idle (a turn it just finished shows for its time);
        // a day later it is history (Age). One not known is not added.
        if (state == AgentState.Ended)
        {
            if (before is null || before.State == AgentState.Ended) return false;
            state = AgentState.Idle;
        }

        string Text(string? text, string kept) => string.IsNullOrWhiteSpace(text) ? kept : NoticeProtocol.Clean(text, singleLine: true).Trim();
        string? icon = message.HideIcon == true ? null : string.IsNullOrWhiteSpace(message.Icon) ? before?.Icon : message.Icon.Trim();

        // A new prompt starts the words over; a later report keeps what it does not say.
        bool repeatedTask = sourceKind == AgentSourceKinds.LocalState && before is { State: AgentState.Working or AgentState.Approval or AgentState.Question }
            && before.Prompt == message.Title;
        // Antigravity repeats lastUserInput before every model call. Compare with the open turn because
        // ask_question temporarily replaces the session prompt. A real Stop closes it even for identical prompts.
        if (harness == AgentHookFormats.Antigravity && sourceKind == AgentSourceKinds.Hook
            && before?.Turns is [.., { End: AgentTurnEnd.Running } current]
            && (string.IsNullOrWhiteSpace(message.TurnId) || message.TurnId == current.Id))
            repeatedTask = current.Prompt == Text(message.Title, "");
        bool fresh = state == AgentState.Working && message.Title is { Length: > 0 } && !repeatedTask;

        // Out-of-order terminal guard: a late async Working/PostToolUse hook without a new prompt must never regress a
        // recently finished/failed/interrupted turn back to Working.
        if (!fresh && state == AgentState.Working && before is { State: AgentState.Done or AgentState.Failed or AgentState.Interrupted })
        {
            bool staleByTime = message.CreatedAt is { } created && guard.LastTerminalAt is { } termAt && created <= termAt;
            bool staleByTurn = !string.IsNullOrEmpty(message.TurnId) && string.Equals(message.TurnId, guard.LastTerminalTurnId, StringComparison.Ordinal);
            bool staleByCall = !string.IsNullOrEmpty(message.Call) && guard.LastTerminalAt is { } recentTerm && now - recentTerm <= LateHookGrace;
            if (staleByTime || staleByTurn || staleByCall)
                return MergeMetadataOnly(key, before, message, sourceKind, icon);
        }

        // Multi-source authority gate: a weaker/read-only source enriches host/telemetry metadata without overwriting a live hook state.
        if (before is not null && !AgentSourceAuthority.MayOverrideState(before.SourceKind, sourceKind,
            before.State is AgentState.Working or AgentState.Approval or AgentState.Question, before.UpdatedAt, now))
        {
            return MergeMetadataOnly(key, before, message, sourceKind, icon);
        }

        // SubagentStart/SubagentStop lifecycle pings without a Call/RequestId must never clear a parent session's pending approval/question,
        // nor start a turn again: a subagent that ends after its session's turn did (CodeBuddy, a subagent left running in the
        // background) leaves the turn finished.
        if (!fresh && state == AgentState.Working && before is { State: AgentState.Approval or AgentState.Question or AgentState.Done or AgentState.Failed or AgentState.Interrupted or AgentState.Idle }
            && string.IsNullOrWhiteSpace(message.Call) && string.IsNullOrWhiteSpace(message.RequestId)
            && (!string.IsNullOrWhiteSpace(message.SubagentId) || !string.IsNullOrWhiteSpace(message.SubagentType)
                || string.Equals(message.ActiveTool, "Subagent", StringComparison.Ordinal)))
        {
            return MergeMetadataOnly(key, before, message, sourceKind, icon);
        }

        // A tool call finishing while this session has concurrent pending asks: remove only the finished request/call token;
        // if another pending token remains (or this call belongs to a sibling/subagent tool), keep the session in Approval/Question.
        if (!fresh && state == AgentState.Working && before is { State: AgentState.Approval or AgentState.Question }
            && (!string.IsNullOrWhiteSpace(message.RequestId) || !string.IsNullOrWhiteSpace(message.Call)))
        {
            string? reqId = string.IsNullOrWhiteSpace(message.RequestId) ? null : message.RequestId.Trim();
            string? call = string.IsNullOrWhiteSpace(message.Call) ? null : message.Call.Trim();
            IReadOnlyList<string> currentTokens = before.PendingCalls.Count > 0
                ? before.PendingCalls
                : (!string.IsNullOrEmpty(before.Call) ? [before.Call] : []);
            if (currentTokens.Count > 0)
            {
                var nextList = new List<string>(currentTokens.Count);
                bool matchedExisting = false;
                if (reqId is not null)
                {
                    foreach (var token in currentTokens)
                    {
                        if (!matchedExisting && TokenMatchesRequest(token, reqId)) { matchedExisting = true; continue; }
                        nextList.Add(token);
                    }
                    // Fallback when the waiting token was recorded before RequestId existed (Call-only).
                    if (!matchedExisting && call is not null)
                    {
                        nextList.Clear();
                        foreach (var token in currentTokens)
                        {
                            if (!matchedExisting && !token.StartsWith("req:", StringComparison.Ordinal) && string.Equals(token, call, StringComparison.Ordinal))
                            {
                                matchedExisting = true;
                                continue;
                            }
                            nextList.Add(token);
                        }
                    }
                }
                else if (call is not null)
                {
                    // Without RequestId, remove a call token only when it uniquely matches one pending ask; ambiguous identical
                    // concurrent calls stay pending so neither sibling is settled blindly.
                    int matchCount = 0;
                    foreach (var token in currentTokens)
                        if (string.Equals(CallOfToken(token), call, StringComparison.Ordinal)) matchCount++;
                    if (matchCount == 1)
                    {
                        foreach (var token in currentTokens)
                        {
                            if (!matchedExisting && string.Equals(CallOfToken(token), call, StringComparison.Ordinal))
                            {
                                matchedExisting = true;
                                continue;
                            }
                            nextList.Add(token);
                        }
                    }
                }
                IReadOnlyList<string> remaining = matchedExisting ? nextList : currentTokens;
                if (remaining.Count > 0)
                {
                    stateAccepted = matchedExisting;
                    var updated = ApplyMetadata(before with
                    {
                        UpdatedAt = now,
                        Icon = icon,
                        Call = matchedExisting ? CallOfToken(remaining[^1]) : before.Call,
                        PendingCalls = remaining,
                        PendingAskCount = matchedExisting ? Math.Max(remaining.Count, Math.Max(1, before.PendingAskCount - 1)) : before.PendingAskCount,
                        ConnectionHealth = AgentConnectionHealth.Live
                    }, message, sourceKind);
                    _sessions[key] = updated;
                    Invalidate();
                    return before with { UpdatedAt = now } != updated;
                }
            }
        }

        // A session BrimDeck already knows that says it started goes on as it was: WorkBuddy says so right after each prompt,
        // Qoder when a task is opened again, Claude Code when it compacts in the middle of a turn. A record that starts again is
        // a session again.
        if (state == AgentState.Started && before is not null && before.State != AgentState.Ended)
        {
            var next = before;
            if (before.State is AgentState.Working or AgentState.Approval or AgentState.Question) next = next with { UpdatedAt = now };
            next = ApplyMetadata(next with { Icon = icon, ConnectionHealth = AgentConnectionHealth.Live }, message, sourceKind);
            _sessions[key] = next;
            if (before with { UpdatedAt = next.UpdatedAt } != next) { Invalidate(); return true; }
            return false;
        }

        // A tool that says it is idle right after its turn finished (Claude Code's and Qoder's idle_prompt) leaves the finished
        // turn showing for its time.
        if (state == AgentState.Idle && before?.State == AgentState.Done)
        {
            var next = ApplyMetadata(before with { Icon = icon }, message, sourceKind);
            _sessions[key] = next;
            if (before != next) { Invalidate(); return true; }
            return false;
        }

        string? parentKey = before?.ParentSessionKey;
        if (!string.IsNullOrWhiteSpace(message.ParentSession))
            parentKey = AgentIdentity.FormatKey(harness, identity.Environment, identity.Namespace, message.ParentSession);

        IReadOnlyList<string> pendingCalls = [];
        string? activeCall = null;
        if (state is AgentState.Approval or AgentState.Question)
        {
            var list = new List<string>();
            if (before is { State: AgentState.Approval or AgentState.Question })
            {
                if (before.PendingCalls.Count > 0)
                {
                    foreach (var c in before.PendingCalls) if (!string.IsNullOrEmpty(c) && !list.Contains(c)) list.Add(c);
                }
                else if (!string.IsNullOrEmpty(before.Call)) list.Add(before.Call);
            }
            if (WaitToken(message.RequestId, message.Call) is { } token && !list.Contains(token)) list.Add(token);
            pendingCalls = list;
            activeCall = !string.IsNullOrWhiteSpace(message.Call) ? message.Call.Trim() : (list.Count > 0 ? CallOfToken(list[^1]) : null);
        }

        var session = new AgentSession(harness, Text(message.AppName, before?.Name ?? harness), id, state,
            Text(before is null || TakesProject(before, message) ? message.Context : null, before?.Project ?? ""), Text(message.Title, before?.Prompt ?? ""), fresh ? Text(message.Body, "") : Text(message.Body, before?.Message ?? ""),
            before?.StartedAt ?? now, now)
        {
            Environment = identity.Environment,
            Namespace = identity.Namespace,
            Distro = identity.Environment == AgentEnvironments.Wsl ? (string.IsNullOrEmpty(identity.Namespace) ? before?.Distro : identity.Namespace) : before?.Distro,
            // The report's host, model and usage are laid over these by ApplyMetadata.
            RemoteHost = before?.RemoteHost,
            // A turn starts with a new prompt, or with work that follows anything but working or waiting for the user.
            Since = before is not null && !fresh && (state is AgentState.Approval or AgentState.Question
                || before.State is AgentState.Working or AgentState.Approval or AgentState.Question) ? before.Since : now,
            Call = activeCall,
            PendingCalls = pendingCalls,
            Transcript = string.IsNullOrWhiteSpace(message.Transcript) ? before?.Transcript : message.Transcript,
            Title = before?.Title,
            Icon = icon,
            FirstPrompt = before?.FirstPrompt is { Length: > 0 } first ? first
                : fresh || sourceKind == AgentSourceKinds.LocalState ? Text(message.Title, "") : "",
            ParentSessionKey = parentKey,
            SubagentId = string.IsNullOrWhiteSpace(message.SubagentId) ? before?.SubagentId : message.SubagentId.Trim(),
            SubagentType = string.IsNullOrWhiteSpace(message.SubagentType) ? before?.SubagentType : message.SubagentType.Trim(),
            ActiveTool = state is AgentState.Working or AgentState.Approval or AgentState.Question
                ? (string.IsNullOrWhiteSpace(message.ActiveTool) ? (fresh ? null : before?.ActiveTool) : message.ActiveTool.Trim())
                : null,
            ToolSummary = state is AgentState.Working or AgentState.Approval or AgentState.Question
                ? (string.IsNullOrWhiteSpace(message.ToolSummary) ? (fresh ? null : before?.ToolSummary) : NoticeProtocol.Clean(message.ToolSummary, singleLine: true).Trim())
                : null,
            ErrorDetail = state == AgentState.Failed
                ? (string.IsNullOrWhiteSpace(message.ErrorDetail) ? Text(message.Body, before?.ErrorDetail ?? "") : NoticeProtocol.Clean(message.ErrorDetail, singleLine: true).Trim())
                : (fresh ? null : before?.ErrorDetail),
            SourceKind = before is null || AgentSourceAuthority.StateRank(sourceKind) >= AgentSourceAuthority.StateRank(before.SourceKind) ? sourceKind : before.SourceKind,
            HostSourceKind = before?.HostSourceKind ?? AgentSourceKinds.System,
            HostApp = before?.HostApp,
            HostPid = before?.HostPid,
            HostHwnd = before?.HostHwnd,
            WorkspacePath = before?.WorkspacePath,
            StartKnown = before?.StartKnown ?? false,
            IsReadOnly = before is null ? incomingReadOnly : (before.IsReadOnly && incomingReadOnly),
            ConnectionHealth = state == AgentState.Disconnected ? AgentConnectionHealth.Disconnected : AgentConnectionHealth.Live,
            PendingAskCount = state is AgentState.Approval or AgentState.Question ? Math.Max(pendingCalls.Count, Math.Max(1, before?.PendingAskCount ?? 0)) : 0,
            HandedBack = state is AgentState.Approval or AgentState.Question && (before?.HandedBack ?? false),
            Pinned = before?.Pinned ?? false,
            Muted = before?.Muted ?? false,
            Model = before?.Model,
            TokenInput = before?.TokenInput,
            TokenOutput = before?.TokenOutput,
            CostUsd = before?.CostUsd,
            ContextPercent = before?.ContextPercent
        };
        session = ApplyMetadata(session, message, sourceKind);
        session = session with { Turns = Turned(before, session, state, fresh, message.TurnId, now) };

        if (state is AgentState.Done or AgentState.Failed or AgentState.Interrupted)
        {
            guard.LastTerminalAt = message.CreatedAt ?? now;
            guard.LastTerminalTurnId = message.TurnId;
        }
        else if (fresh)
        {
            guard.LastTerminalAt = null;
            guard.LastTerminalTurnId = null;
        }

        _sessions[key] = session;
        Invalidate();
        stateAccepted = true;
        return before is null || before with { UpdatedAt = now } != session;
    }

    private static string? WaitToken(string? requestId, string? call)
    {
        string? req = string.IsNullOrWhiteSpace(requestId) ? null : requestId.Trim();
        string? stamp = string.IsNullOrWhiteSpace(call) ? null : call.Trim();
        if (req is not null) return stamp is not null ? "req:" + req + "|" + stamp : "req:" + req;
        return stamp;
    }

    private static string? CallOfToken(string token)
    {
        if (!token.StartsWith("req:", StringComparison.Ordinal)) return token;
        int bar = token.IndexOf('|');
        return bar >= 0 && bar + 1 < token.Length ? token[(bar + 1)..] : null;
    }

    private static bool TokenMatchesRequest(string token, string requestId)
    {
        if (!token.StartsWith("req:", StringComparison.Ordinal)) return false;
        int bar = token.IndexOf('|');
        ReadOnlySpan<char> id = bar >= 0 ? token.AsSpan(4, bar - 4) : token.AsSpan(4);
        return id.Equals(requestId.AsSpan(), StringComparison.Ordinal);
    }

    private bool MergeMetadataOnly(string key, AgentSession before, NoticeMessage message, string sourceKind, string? icon)
    {
        var updated = ApplyMetadata(before with { Icon = icon }, message, sourceKind);
        if (updated == before) return false;
        _sessions[key] = updated;
        Invalidate();
        return true;
    }

    // A session keeps the project it was first reported in: many tools report the folder the agent is in at the moment. A name
    // that came without a folder (a log's session label) gives way to a later one.
    private static bool TakesProject(AgentSession session, NoticeMessage message)
        => message.AtLaunch == true || session.Project.Length == 0 || string.IsNullOrEmpty(session.WorkspacePath);

    private static AgentSession ApplyMetadata(AgentSession session, NoticeMessage message, string sourceKind)
    {
        bool canUpdateHost = AgentSourceAuthority.HostRank(sourceKind) >= AgentSourceAuthority.HostRank(session.HostSourceKind)
            || string.IsNullOrEmpty(session.HostApp);
        string? hostApp = canUpdateHost && !string.IsNullOrWhiteSpace(message.HostApp) ? message.HostApp.Trim() : session.HostApp;
        bool changedHost = !string.Equals(hostApp, session.HostApp, StringComparison.OrdinalIgnoreCase);
        int? hostPid = canUpdateHost && message.HostPid is > 0 ? message.HostPid : changedHost ? null : session.HostPid;
        // The same editor may start another workspace window between reports. An ambiguous
        // process-only hook must not keep an old window handle or a different app's PID.
        bool suppliesHost = !string.IsNullOrWhiteSpace(message.HostApp) || message.HostPid is > 0 || message.HostHwnd is > 0;
        bool resetWindow = changedHost || hostPid != session.HostPid || (canUpdateHost && suppliesHost &&
            (sourceKind != session.HostSourceKind || (message.HostPid is > 0 && sourceKind == AgentSourceKinds.Hook)));
        long? hostHwnd = canUpdateHost && message.HostHwnd is > 0 ? message.HostHwnd : resetWindow ? null : session.HostHwnd;
        string? workspace = !string.IsNullOrWhiteSpace(message.Workspace) && (message.AtLaunch == true || canUpdateHost && string.IsNullOrEmpty(session.WorkspacePath))
            ? message.Workspace.Trim() : session.WorkspacePath;
        string hostSource = canUpdateHost && suppliesHost ? sourceKind : session.HostSourceKind;
        string project = message.AtLaunch == true && !string.IsNullOrWhiteSpace(message.Context)
            ? NoticeProtocol.Clean(message.Context, singleLine: true).Trim() : session.Project;
        if (string.IsNullOrEmpty(project) && !string.IsNullOrEmpty(workspace))
        {
            string trimmed = workspace.TrimEnd('/', '\\');
            int cut = trimmed.LastIndexOfAny(['/', '\\']);
            project = cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
        }
        return session with
        {
            Project = project,
            HostApp = hostApp,
            HostPid = hostPid,
            HostHwnd = hostHwnd,
            WorkspacePath = workspace,
            StartKnown = session.StartKnown || message.AtLaunch == true,
            HostSourceKind = hostSource,
            RemoteHost = string.IsNullOrWhiteSpace(message.RemoteHost) ? session.RemoteHost : message.RemoteHost.Trim(),
            Model = string.IsNullOrWhiteSpace(message.Model) ? session.Model : message.Model.Trim(),
            TokenInput = message.TokenInput ?? session.TokenInput,
            TokenOutput = message.TokenOutput ?? session.TokenOutput,
            // A tool's own records give the whole session each time: totals that moved on without a price leave the old price a part.
            CostUsd = message.CostUsd ?? (message.SourceKind == AgentSourceKinds.LocalState
                && ((message.TokenInput ?? session.TokenInput) != session.TokenInput || (message.TokenOutput ?? session.TokenOutput) != session.TokenOutput) ? null : session.CostUsd),
            ContextPercent = message.ContextPercent ?? session.ContextPercent
        };
    }

    // The session's turns after a report.
    // A turn that starts takes the report's TurnId, else an id of BrimDeck's own.
    private static IReadOnlyList<AgentTurn> Turned(AgentSession? before, AgentSession session, AgentState state, bool fresh, string? turnId, DateTimeOffset now)
    {
        string id = string.IsNullOrWhiteSpace(turnId) ? "brimdeck-" + Guid.NewGuid().ToString("N")[..12] : turnId.Trim();
        var turns = before?.Turns ?? [];
        var open = turns.Count > 0 && turns[^1].End == AgentTurnEnd.Running ? turns[^1] : null;
        List<AgentTurn>? next = null;
        void Close(AgentTurnEnd end, string reply) { next ??= [.. turns]; next[^1] = open! with { EndedAt = now, End = end, Reply = reply }; open = null; }
        void Open(string prompt, DateTimeOffset at) { next ??= [.. turns]; next.Add(open = new AgentTurn(prompt, at, null, AgentTurnEnd.Running, "") { Id = id }); }
        if (fresh)
        {
            if (open is not null) Close(AgentTurnEnd.Done, open.Reply);
            Open(session.Prompt, now);
        }
        else if (state is AgentState.Working or AgentState.Approval or AgentState.Question or AgentState.Paused)
        {
            if (open is null) Open(session.Prompt, session.Since);
        }
        else if (state == AgentState.Done)
        {
            if (open is null) Open(session.Prompt, before?.Since ?? now);
            Close(AgentTurnEnd.Done, session.Message);
        }
        else if (state == AgentState.Failed)
        {
            if (open is null) Open(session.Prompt, before?.Since ?? now);
            Close(AgentTurnEnd.Failed, session.ErrorDetail ?? session.Message);
        }
        else if (state is AgentState.Idle or AgentState.Interrupted && open is not null)
        {
            Close(AgentTurnEnd.Stopped, before?.Message ?? "");
        }
        if (next is null) return turns;
        return next;
    }

    // The session's name in its tool (AgentTitles). True when it changed.
    public bool Titled(string harness, string id, string? title) => TitledByKey(harness + AgentIdentity.Separator + id, title);

    public bool TitledByKey(string key, string? title)
    {
        title = string.IsNullOrWhiteSpace(title) ? null : NoticeProtocol.Clean(title, singleLine: true).Trim();
        if (!_sessions.TryGetValue(key, out var session) || session.Title == title || title is null) return false;
        _sessions[key] = session with { Title = title };
        Invalidate();
        return true;
    }

    // The session's icon (AgentSession.Icon), once BrimDeck made its copy of the picture a report named. True when it changed.
    public bool Iconed(string harness, string id, string? icon) => IconedByKey(harness + AgentIdentity.Separator + id, icon);

    public bool IconedByKey(string key, string? icon)
    {
        if (!_sessions.TryGetValue(key, out var session) || session.Icon == icon) return false;
        _sessions[key] = session with { Icon = icon };
        Invalidate();
        return true;
    }

    // The icon the tool's sessions were given last (AgentSession.Icon), for where the tool shows apart from any session; null
    // when none of them has one.
    public string? LastIcon(string harness)
        => _sessions.Values.Where(s => s.Harness == harness && s.Icon is not null).OrderByDescending(s => s.UpdatedAt).FirstOrDefault()?.Icon;

    // The prompt of the session's last turn, read from its transcript when no hook told it (the turn began before BrimDeck saw the
    // session, AgentTitles.LastPrompt): it fills the turn's prompt and the session's where they are empty. True when it changed.
    public bool Prompted(string harness, string id, string? prompt) => PromptedByKey(harness + AgentIdentity.Separator + id, prompt);

    // first: the session's first prompt, where the transcript tells it apart from the last. turn: the id of the turn the transcript
    // was read for; a turn begun during the read does not get that turn's prompt.
    public bool PromptedByKey(string key, string? prompt, string? first = null, string? turn = null)
    {
        prompt = OneLine(prompt);
        first = OneLine(first) ?? prompt;
        if (first is null || !_sessions.TryGetValue(key, out var session) || session.Turns.Count == 0) return false;
        bool fill = prompt is not null && session.Turns[^1].Prompt.Length == 0 && (turn is null || session.Turns[^1].Id == turn);
        bool name = session.FirstPrompt.Length == 0;
        if (!fill && !name) return false;
        _sessions[key] = session with
        {
            Turns = fill ? [.. session.Turns.Take(session.Turns.Count - 1), session.Turns[^1] with { Prompt = prompt! }] : session.Turns,
            Prompt = fill && session.Prompt.Length == 0 ? prompt! : session.Prompt, FirstPrompt = name ? first : session.FirstPrompt
        };
        Invalidate();
        return true;

        static string? OneLine(string? text)
        {
            text = string.IsNullOrWhiteSpace(text) ? "" : NoticeProtocol.Clean(text, singleLine: true).Trim();
            return text.Length == 0 ? null : text.Length > 200 ? text[..199] + "…" : text;
        }
    }

    // When BrimDeck joins a running turn, its first hook can be minutes after the user input.
    // Only adjust the turn the reader measured, even if a new prompt came in during the read.
    public bool CorrectTurnStart(string key, string turnId, DateTimeOffset start)
    {
        if (!_sessions.TryGetValue(key, out var s) || s.Turns is not [.., var last]
            || last.Id != turnId || start >= last.StartedAt
            || s.Turns.Count > 1 && start <= s.Turns[^2].StartedAt) return false;
        var turns = s.Turns.ToArray();
        turns[^1] = last with { StartedAt = start };
        _sessions[key] = s with { Turns = turns, Since = last.End == AgentTurnEnd.Running ? start : s.Since };
        Invalidate();
        return true;
    }

    // A turn's speed from a report (NoticeMessage.TurnSpeed): the turn its TurnId names, else the session's last. A speed from a
    // weaker source (AgentSourceAuthority.StateRank: the records BrimDeck reads itself are weaker than a hook or a script that
    // reports) does not replace one from a stronger; a speed kept from a version without SpeedSource was read from records.
    public TurnSpeedResult Speed(NoticeMessage message)
    {
        if (message.TurnSpeed is not { } wire || !NoticeProtocol.TurnSpeedValid(wire)) return TurnSpeedResult.Kept;
        string key = AgentIdentity.From(message).CanonicalKey;
        if (!_sessions.TryGetValue(key, out var session)) return TurnSpeedResult.NoSession;
        string? turnId = string.IsNullOrWhiteSpace(message.TurnId) ? null : message.TurnId.Trim();
        int at = turnId is null ? session.Turns.Count - 1 : -1;
        if (turnId is not null)
            for (int i = session.Turns.Count - 1; i >= 0; i--) if (session.Turns[i].Id == turnId) { at = i; break; }
        if (at < 0) return TurnSpeedResult.NoTurn;
        var turn = session.Turns[at];
        string source = AgentSourceKinds.Normalize(message.SourceKind);
        if (turn.Speed is not null && AgentSourceAuthority.StateRank(source) < AgentSourceAuthority.StateRank(turn.SpeedSource ?? AgentSourceKinds.Transcript))
            return TurnSpeedResult.Kept;
        var speed = AgentSpeed.FromWire(wire);
        if (turn.Speed == speed && turn.SpeedSource == source) return TurnSpeedResult.Kept;
        var turns = session.Turns.ToList();
        turns[at] = turn with { Speed = speed, SpeedSource = source };
        _sessions[key] = session with { Turns = turns };
        Invalidate();
        return TurnSpeedResult.Changed;
    }

    // The report of a turn's speed that BrimDeck makes of what it read from the session's records (AgentSpeedWatch), which goes
    // to AgentCenter.Report as any report does.
    public static NoticeMessage SpeedReport(AgentSession session, string turnId, AgentSpeed speed) => new()
    {
        Type = NoticeTypes.Agent, AppId = session.Harness, Session = session.Id, Env = session.Environment,
        Distro = session.Environment == AgentEnvironments.Wsl ? session.Namespace : null,
        RemoteHost = session.Environment is AgentEnvironments.Ssh or AgentEnvironments.Container ? session.Namespace : null,
        SourceKind = AgentSourceKinds.Transcript, TurnId = turnId, TurnSpeed = speed.ToWire()
    };

    public bool SetPinned(string key, bool pinned)
    {
        if (!_sessions.TryGetValue(key, out var session) || session.Pinned == pinned) return false;
        _sessions[key] = session with { Pinned = pinned };
        Invalidate();
        return true;
    }

    public bool SetMuted(string key, bool muted)
    {
        if (!_sessions.TryGetValue(key, out var session) || session.Muted == muted) return false;
        _sessions[key] = session with { Muted = muted };
        Invalidate();
        return true;
    }

    public bool SetHandedBack(string key, bool handedBack)
    {
        if (!_sessions.TryGetValue(key, out var session) || session.HandedBack == handedBack) return false;
        _sessions[key] = session with { HandedBack = handedBack };
        Invalidate();
        return true;
    }

    public bool SetPendingAskCount(string key, int count)
    {
        count = Math.Max(0, count);
        if (!_sessions.TryGetValue(key, out var session) || session.PendingAskCount == count) return false;
        _sessions[key] = session with { PendingAskCount = count };
        Invalidate();
        return true;
    }

    // Enriches existing active sessions matching a companion IDE extension's workspace/environment/namespace without spawning a phantom IDE row.
    public bool EnrichHostByWorkspace(NoticeMessage message)
    {
        if (!AgentEnvironments.TryNormalize(message.Env, message.Distro, out var env)) return false;
        string sourceKind = AgentSourceKinds.Normalize(message.SourceKind);
        string ns = env == AgentEnvironments.Wsl
            ? (message.Distro ?? "").Trim()
            : env is AgentEnvironments.Ssh or AgentEnvironments.Container
                ? (message.RemoteHost ?? message.Distro ?? "").Trim()
                : "";
        string? ws = NormalizeWorkspace(message.Workspace);
        string? project = string.IsNullOrWhiteSpace(message.Context) ? null : NoticeProtocol.Clean(message.Context, singleLine: true).Trim();
        if (ws is null && project is null) return false;
        bool changed = false;
        foreach (var (key, session) in _sessions.ToList())
        {
            if (session.State == AgentState.Ended
                || !string.Equals(session.Environment, env, StringComparison.Ordinal)
                || !string.Equals(session.Namespace, ns, StringComparison.OrdinalIgnoreCase))
                continue;
            string? sessionWs = NormalizeWorkspace(session.WorkspacePath);
            bool matched;
            if (ws is not null && sessionWs is not null)
                matched = string.Equals(sessionWs, ws, StringComparison.OrdinalIgnoreCase);
            else
                matched = project is not null && string.Equals(session.Project, project, StringComparison.OrdinalIgnoreCase);
            if (!matched) continue;
            var updated = ApplyMetadata(session, message, sourceKind);
            if (updated == session) continue;
            _sessions[key] = updated;
            changed = true;
        }
        if (changed) Invalidate();
        return changed;
    }

    private static string? NormalizeWorkspace(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string normalized = path.Trim().Replace('\\', '/');
        string trimmed = normalized.TrimEnd('/');
        return trimmed.Length > 0 ? trimmed : normalized;
    }

    // Takes a session off the list (the notices page's delete); its next report brings it back.
    public bool Forget(string harness, string id) => ForgetByKey(harness + AgentIdentity.Separator + id);

    public bool ForgetByKey(string key)
    {
        _guards.Remove(key);
        if (!_sessions.Remove(key)) return false;
        Invalidate();
        return true;
    }

    // A session whose waiting was answered, on the island or (its hook gone) in the tool: it works again until its next report
    // says otherwise (when no other concurrent pending asks remain).
    public bool Answered(string harness, string id, DateTimeOffset now, int remainingPending = 0)
        => AnsweredByKey(harness + AgentIdentity.Separator + id, now, remainingPending);

    public bool AnsweredByKey(string key, DateTimeOffset now, int remainingPending = 0)
    {
        if (!_sessions.TryGetValue(key, out var session) || session.State is not (AgentState.Approval or AgentState.Question)) return false;
        if (remainingPending > 0)
        {
            _sessions[key] = session with { UpdatedAt = now, PendingAskCount = remainingPending };
            Invalidate();
            return true;
        }
        _sessions[key] = session with { State = AgentState.Working, UpdatedAt = now, Call = null, PendingCalls = [], PendingAskCount = 0, HandedBack = false };
        Invalidate();
        return true;
    }

    // A session whose turn the user stopped, as its transcript tells (no hook does): it is idle.
    public bool Interrupted(string harness, string id, DateTimeOffset now)
        => InterruptedByKey(harness + AgentIdentity.Separator + id, now);

    public bool InterruptedByKey(string key, DateTimeOffset now)
    {
        if (!_sessions.TryGetValue(key, out var session) || session.State is not (AgentState.Working or AgentState.Approval or AgentState.Question)) return false;
        var turns = session.Turns;
        if (turns.Count > 0 && turns[^1].End == AgentTurnEnd.Running)
            turns = [.. turns.Take(turns.Count - 1), turns[^1] with { EndedAt = now, End = AgentTurnEnd.Stopped, Reply = session.Message }];
        _sessions[key] = session with { State = AgentState.Idle, UpdatedAt = now, Call = null, PendingCalls = [], ActiveTool = null, ToolSummary = null, PendingAskCount = 0, HandedBack = false, Turns = turns };
        if (_guards.TryGetValue(key, out var guard)) guard.LastTerminalAt = now;
        Invalidate();
        return true;
    }

    // Drops the sessions silent for longer than keep (the time the recent notices are kept), turns a working session that fell
    // silent idle (its turn ending unknown), and a finished one idle after a while. True when anything changed.
    public bool Age(DateTimeOffset now, TimeSpan keep)
    {
        bool changed = false;
        foreach (var session in _sessions.Values.ToList())
        {
            var silent = now - session.UpdatedAt;
            if (silent > keep) { Drop(session.Key); changed = true; }
            else if (session.State is AgentState.Working or AgentState.Approval or AgentState.Question && silent > WorkingSilence)
            {
                _sessions[session.Key] = Quieted(session);
                changed = true;
            }
            else if (session.State is AgentState.Done or AgentState.Failed or AgentState.Interrupted && silent >= DoneFor)
            {
                _sessions[session.Key] = session with { State = AgentState.Idle };
                changed = true;
            }
            else if (session.State is AgentState.Idle or AgentState.Started or AgentState.Disconnected or AgentState.Paused && silent > RecordAfter)
            {
                _sessions[session.Key] = session with { State = AgentState.Ended };
                changed = true;
            }
        }
        if (changed) Invalidate();
        return changed;
    }

    // A session that no longer reports: idle, its open turn ended where it last reported, how unknown.
    private static AgentSession Quieted(AgentSession session)
    {
        var turns = session.Turns;
        if (turns.Count > 0 && turns[^1].End == AgentTurnEnd.Running)
            turns = [.. turns.Take(turns.Count - 1), turns[^1] with { EndedAt = session.UpdatedAt, End = AgentTurnEnd.Unknown, Reply = session.Message }];
        return session with
        {
            State = AgentState.Idle, Call = null, PendingCalls = [], ActiveTool = null, ToolSummary = null,
            PendingAskCount = 0, HandedBack = false, ConnectionHealth = AgentConnectionHealth.Stale, Turns = turns
        };
    }

    // The sessions kept from before BrimDeck restarted (NoticeHistory), those silent for longer than keep left out. A session that
    // reported meanwhile keeps what it reported, with the earlier turns put before its own. One that was working or waiting
    // goes on as working (its hook that waited for an answer here is gone, so ConnectionHealth is Restored and PendingAskCount=0)
    // until a live source re-confirms it or it falls silent (Age). True when anything was added.
    public bool Restore(IEnumerable<AgentSession> kept, DateTimeOffset now, TimeSpan keep)
    {
        bool changed = false;
        foreach (var saved in kept)
        {
            if (string.IsNullOrEmpty(saved.Harness) || string.IsNullOrEmpty(saved.Id) || now - saved.UpdatedAt > keep) continue;
            var turns = saved.Turns ?? [];
            string env = AgentEnvironments.Normalize(saved.Environment, saved.Distro);
            string ns = !string.IsNullOrEmpty(saved.Namespace) ? saved.Namespace : (env == AgentEnvironments.Wsl ? saved.Distro ?? "" : "");
            var normalized = saved with { Environment = env, Namespace = ns };
            if (normalized is { Harness: "cursor", Name: "Cursor" })
                normalized = normalized with { Name = AgentHookFormats.DefaultName(AgentHookFormats.Cursor) };
            string key = normalized.Key;
            if (_sessions.TryGetValue(key, out var live))
            {
                var first = live.Turns.Count > 0 ? live.Turns[0].StartedAt : live.StartedAt;
                List<AgentTurn> earlier = [.. turns.Where(t => t.StartedAt < first && t.End != AgentTurnEnd.Running)];
                // A report that came before the kept sessions were read may name a folder the agent has changed to since it started.
                bool started = !live.StartKnown && normalized is { Project.Length: > 0, WorkspacePath.Length: > 0 }
                    && (live.Project != normalized.Project || live.WorkspacePath != normalized.WorkspacePath);
                if (earlier.Count == 0 && !started && live.Title is not null && (live.Icon is not null || normalized.Icon is null)) continue;
                List<AgentTurn> merged = [.. earlier, .. live.Turns];
                _sessions[key] = live with
                {
                    Project = started ? normalized.Project : live.Project, WorkspacePath = started ? normalized.WorkspacePath : live.WorkspacePath,
                    Turns = merged, StartedAt = normalized.StartedAt < live.StartedAt ? normalized.StartedAt : live.StartedAt,
                    Title = live.Title ?? normalized.Title, Icon = live.Icon ?? normalized.Icon,
                    FirstPrompt = !string.IsNullOrEmpty(normalized.FirstPrompt) ? normalized.FirstPrompt : live.FirstPrompt,
                    Pinned = live.Pinned || normalized.Pinned, Muted = live.Muted || normalized.Muted
                };
                changed = true;
                continue;
            }
            var session = normalized with
            {
                Turns = turns, Call = null, PendingCalls = [], PendingAskCount = 0, HandedBack = false,
                ConnectionHealth = AgentConnectionHealth.Restored,
                FirstPrompt = normalized.FirstPrompt ?? "", Prompt = normalized.Prompt ?? "",
                Message = normalized.Message ?? "", Project = normalized.Project ?? ""
            };
            if (session.State is AgentState.Approval or AgentState.Question) session = session with { State = AgentState.Working };
            // A log watcher starts at EOF and cannot match the previous process's unfinished turns.
            if (session.State == AgentState.Working && session.Identity.IsDefaultLocal && DesktopAgentLog.Known(session.Harness)) session = Quieted(session);
            _sessions[key] = session;
            changed = true;
        }
        if (changed) Invalidate();
        return changed;
    }

    public void Clear() { _sessions.Clear(); _guards.Clear(); Invalidate(); }

    // The notice history was cleared: every session but those working or waiting for the user goes too. True when any went.
    public bool ClearRecords()
    {
        var gone = _sessions.Values.Where(s => s.State is not (AgentState.Working or AgentState.Approval or AgentState.Question)).Select(s => s.Key).ToList();
        foreach (var key in gone) { _sessions.Remove(key); _guards.Remove(key); }
        if (gone.Count > 0) Invalidate();
        return gone.Count > 0;
    }

    // The sessions that left the list since the last call (silent for longer than the notices are kept), not those the page
    // deleted (Forget): their notices go with them (AgentCenter), so a session never shows as loose notices of its moments.
    public IReadOnlyList<AgentSession> TakeDropped()
    {
        if (_dropped.Count == 0) return [];
        var dropped = _dropped.ToList();
        _dropped.Clear();
        return dropped;
    }

    private readonly List<AgentSession> _dropped = [];

    private bool Drop(string key)
    {
        if (!_sessions.Remove(key, out var session)) return false;
        _guards.Remove(key);
        _dropped.Add(session);
        return true;
    }
}

// The key (NoticeMessage.ReplaceId) of the notice an agent's hook sends for an approval or a question, so that BrimDeck knows
// which session (and which concurrent request) an answer on the island belongs to:
// "agent:<harness>:<session>" (legacy / single request) or "agent:<harness>:<session>#<requestId>" (concurrent requests).
public static class AgentKeys
{
    private const string Prefix = "agent:", DonePrefix = "agent-done:", StartPrefix = "agent-start:";

    public static string For(string harness, string session) => BrimDeck.Protocol.AgentKeysWire.For(harness, session);
    public static string For(string harness, string session, string? requestId) => BrimDeck.Protocol.AgentKeysWire.For(harness, session, requestId);

    // The key of the notice BrimDeck itself posts when a session starts (AgentCenter): "agent-start:<harness>:<session>".
    public static string Start(string harness, string session) => StartPrefix + harness + ":" + session;

    public static (string Harness, string Session)? Ask(string? replaceKey)
        => AskFull(replaceKey) is var (h, s, _) ? (h, s) : null;

    public static (string Harness, string Session, string? RequestId)? AskFull(string? replaceKey)
    {
        if (Split(replaceKey, Prefix) is not var (harness, rest)) return null;
        int hash = rest.IndexOf('#');
        if (hash < 0) return (harness, rest, null);
        if (hash == 0) return null;
        string req = hash + 1 < rest.Length ? rest[(hash + 1)..] : "";
        return (harness, rest[..hash], req.Length > 0 ? req : null);
    }

    public static (string Harness, string Session)? Done(string? replaceKey) => Split(replaceKey, DonePrefix);
    public static (string Harness, string Session)? Started(string? replaceKey) => Split(replaceKey, StartPrefix);

    // The tool any notice of an agent's session is from: an approval or a question (Ask), a finished turn ("agent-done:<harness>:
    // <session>", AgentKeysWire.Done) or its start (Start). Null for every other notice.
    public static string? Harness(string? replaceKey) => (Ask(replaceKey) ?? Split(replaceKey, DonePrefix) ?? Split(replaceKey, StartPrefix))?.Harness;

    private static (string Harness, string Session)? Split(string? replaceKey, string prefix)
    {
        if (replaceKey is null || !replaceKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        int split = replaceKey.IndexOf(':', prefix.Length);
        return split > prefix.Length && split < replaceKey.Length - 1 ? (replaceKey[prefix.Length..split], replaceKey[(split + 1)..]) : null;
    }
}
