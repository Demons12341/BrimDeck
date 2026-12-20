namespace BrimDeck.Protocol;

// How fast the model writes in the turns of the coding-agent sessions that run in a WSL distribution, read on the Linux side from
// the tools' own JSONL records (Windows never touches \\wsl.localhost) and reported to BrimDeck via NoticeMessage.TurnSpeed.
// The turns are told by the same reports BrimDeck gets (Observe / ObserveTracked), and each is timed as BrimDeck times local
// sessions (TranscriptSpeed.ForTurn), including bounded crash eviction (WorkingSilence) and previous-turn catch-up.
public sealed class WslSpeedWatcher
{
    public const int MaxSessions = 32;
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LateHookGrace = TimeSpan.FromSeconds(30);
    // How long a session whose records were not found waits before they are looked for again (as AgentSpeedWatch waits).
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30), RetryNamed = TimeSpan.FromSeconds(3);

    // A speed to send, for the turn counted as Generation of the session Key; sent only while it is still that session's turn
    // (or targeting an explicit TurnId for previous-turn catch-up).
    public readonly record struct SpeedNotice(string Key, long Generation, NoticeMessage Message, bool CatchUp = false);

    // Snapshot of one session before ObserveTracked mutated it, so a refused or unsent report can be rolled back cleanly.
    public sealed record Observed(string Key, long Revision, bool WasPresent, string? PrevAppName, string? PrevTranscript,
        DateTimeOffset PrevUpdatedAt, bool PrevEnded, long PrevGeneration, DateTimeOffset? PrevStarted, DateTimeOffset? PrevStopped,
        DateTimeOffset? PrevBefore, string? PrevTurnId, AgentSpeed? PrevSent, PreviousTurn? PrevPrevious);

    public sealed record PreviousTurn(DateTimeOffset Started, DateTimeOffset Stopped, DateTimeOffset? Before, string? TurnId, AgentSpeed? Sent);

    private sealed class Entry
    {
        public string AppId = "";
        public string? AppName;
        public string Session = "";
        public string? Transcript;
        public DateTimeOffset UpdatedAt;
        public bool Ended;
        public long Generation;
        public long Revision;
        public DateTimeOffset? Started, Stopped, Before;
        public string? TurnId;
        public AgentSpeed? Sent;
        public PreviousTurn? Previous;
        public ISpeedFeed? Feed;
        public DateTimeOffset? MissingAt;
        public string? MissingTranscript;
    }

    private readonly object _gate = new();
    private readonly Func<string, bool> _acceptPath;
    private readonly Func<string, DateTime, string?> _findRollout;
    private readonly Func<string, string, string?, DateTime, ISpeedFeed?>? _openFeed;
    private readonly Func<string, string?>? _env;
    private readonly string? _userHome;
    private readonly Dictionary<string, Entry> _sessions = new(StringComparer.Ordinal);

    // acceptPath: a file path that may be read (on Linux, a regular file); findRollout: Codex's rollout of a session on a day.
    public WslSpeedWatcher(Func<string, bool>? acceptPath = null, Func<string, DateTime, string?>? findRollout = null,
        Func<string, string, string?, DateTime, ISpeedFeed?>? openFeed = null, Func<string, string?>? env = null, string? userHome = null)
    {
        _acceptPath = acceptPath ?? (static p => p.StartsWith('/'));
        _findRollout = findRollout ?? ((session, today) => CodexRollouts.Find(session, today));
        _openFeed = openFeed;
        _env = env;
        _userHome = userHome;
    }

    // The tools whose JSONL records are read on the Linux side without external native dependencies.
    public static bool Reads(string? harness) => harness is "claude" or "codex" or "copilot" or "kimi"
        or "codeagent" or "codebuddy" or "commandcode" or "qoder" or "qoder-cn";

    // Whether a turn is timed now: one that runs (bounded by WorkingSilence so crashed processes cannot poll forever),
    // or ended less than TurnSettle ago (including a just-superseded previous turn with an explicit TurnId).
    public bool HasWanted(DateTimeOffset now)
    {
        lock (_gate) return _sessions.Values.Any(e => Wanted(e, now));
    }

    private static bool Wanted(Entry entry, DateTimeOffset now)
        => (entry.Started is not null && (entry.Stopped is not { } stopped
            ? now - entry.UpdatedAt <= WslTranscriptWatcher.WorkingSilence
            : now - stopped < TranscriptSpeed.TurnSettle))
        || (entry.Previous is { TurnId: { Length: > 0 } } prev && now - prev.Stopped < TranscriptSpeed.TurnSettle);

    public void Observe(NoticeMessage message, DateTimeOffset now) => _ = ObserveTracked(message, now);

    // Takes a report BrimDeck was sent and returns a rollback handle in case Windows refuses the frame or stdout fails.
    public Observed? ObserveTracked(NoticeMessage message, DateTimeOffset now)
    {
        if (message.Type != NoticeTypes.Agent || !Reads(message.AppId?.Trim()) || string.IsNullOrWhiteSpace(message.Session) || message.State is not { } state)
            return null;
        string harness = message.AppId!.Trim(), id = message.Session.Trim(), key = harness + "\u0001" + id;
        lock (_gate)
        {
            bool wasPresent = _sessions.TryGetValue(key, out var entry);
            if (!wasPresent && state == AgentSessionStates.Ended) return null;

            string? prevAppName = entry?.AppName, prevTranscript = entry?.Transcript, prevTurnId = entry?.TurnId;
            DateTimeOffset prevUpdatedAt = entry?.UpdatedAt ?? default;
            bool prevEnded = entry?.Ended ?? false;
            long prevGeneration = entry?.Generation ?? 0;
            DateTimeOffset? prevStarted = entry?.Started, prevStopped = entry?.Stopped, prevBefore = entry?.Before;
            AgentSpeed? prevSent = entry?.Sent;
            PreviousTurn? prevPrevious = entry?.Previous;

            entry ??= new Entry { AppId = harness, Session = id };
            if (!string.IsNullOrWhiteSpace(message.AppName)) entry.AppName = message.AppName;
            if (!string.IsNullOrWhiteSpace(message.Transcript)) entry.Transcript = message.Transcript;
            entry.UpdatedAt = now;
            entry.Revision++;

            bool runs = entry.Started is not null && entry.Stopped is null;
            bool fresh = state == AgentSessionStates.Working && !string.IsNullOrWhiteSpace(message.Title);

            // Mirror AgentSessions subagent and late-hook guards so background pings never reopen a finished turn.
            bool subagentPing = !fresh && state == AgentSessionStates.Working && !runs
                && string.IsNullOrWhiteSpace(message.Call) && string.IsNullOrWhiteSpace(message.RequestId)
                && (!string.IsNullOrWhiteSpace(message.SubagentId) || !string.IsNullOrWhiteSpace(message.SubagentType)
                    || string.Equals(message.ActiveTool, "Subagent", StringComparison.Ordinal));
            bool lateWorking = !fresh && state == AgentSessionStates.Working && entry.Stopped is { } lastStopped
                && (message.CreatedAt is { } created && created <= lastStopped
                    || !string.IsNullOrWhiteSpace(message.TurnId) && string.Equals(message.TurnId.Trim(), entry.TurnId, StringComparison.Ordinal)
                    || !string.IsNullOrWhiteSpace(message.Call) && now - lastStopped <= LateHookGrace);

            if (!subagentPing && !lateWorking)
            {
                entry.Ended = state == AgentSessionStates.Ended;
                if (fresh || !runs && state is AgentSessionStates.Working or AgentSessionStates.Approval or AgentSessionStates.Question)
                {
                    if (entry.Started is { } oldStart)
                    {
                        var oldStop = entry.Stopped ?? now;
                        entry.Previous = !string.IsNullOrWhiteSpace(entry.TurnId) && now - oldStop < TranscriptSpeed.TurnSettle
                            ? new PreviousTurn(oldStart, oldStop, entry.Before, entry.TurnId, entry.Sent) : null;
                    }
                    entry.Before = runs ? now : entry.Stopped;
                    entry.Started = now;
                    entry.Stopped = null;
                    // AgentHost forwards this same prompt to Windows after observing it. Assign the id here
                    // so both ends can address this turn even if the next prompt arrives before the first poll.
                    // A tool event alone may be joining a turn Windows already knows under a different id.
                    if (fresh && string.IsNullOrWhiteSpace(message.TurnId))
                        message.TurnId = "wsl-" + Guid.NewGuid().ToString("N");
                    entry.TurnId = string.IsNullOrWhiteSpace(message.TurnId) ? null : message.TurnId.Trim();
                    entry.Sent = null;
                    entry.Generation++;
                }
                else if (runs && state is AgentSessionStates.Done or AgentSessionStates.Failed or AgentSessionStates.Interrupted or AgentSessionStates.Idle or AgentSessionStates.Ended)
                {
                    entry.Stopped = now;
                }
            }

            if (!wasPresent) _sessions[key] = entry;
            if (_sessions.Count > MaxSessions)
                foreach (var oldKey in _sessions.OrderBy(p => p.Value.UpdatedAt).Take(_sessions.Count - MaxSessions).Select(p => p.Key).ToList())
                    _sessions.Remove(oldKey);

            return new Observed(key, entry.Revision, wasPresent, prevAppName, prevTranscript, prevUpdatedAt, prevEnded,
                prevGeneration, prevStarted, prevStopped, prevBefore, prevTurnId, prevSent, prevPrevious);
        }
    }

    public void Rollback(Observed observed)
    {
        lock (_gate)
        {
            if (!_sessions.TryGetValue(observed.Key, out var entry) || entry.Revision != observed.Revision) return;
            if (!observed.WasPresent) { _sessions.Remove(observed.Key); return; }
            entry.AppName = observed.PrevAppName;
            entry.Transcript = observed.PrevTranscript;
            entry.UpdatedAt = observed.PrevUpdatedAt;
            entry.Ended = observed.PrevEnded;
            entry.Generation = observed.PrevGeneration;
            entry.Started = observed.PrevStarted;
            entry.Stopped = observed.PrevStopped;
            entry.Before = observed.PrevBefore;
            entry.TurnId = observed.PrevTurnId;
            entry.Sent = observed.PrevSent;
            entry.Previous = observed.PrevPrevious;
            entry.Revision++;
        }
    }

    public bool IsCurrent(string key, long generation)
    {
        lock (_gate) return _sessions.TryGetValue(key, out var entry) && entry.Generation == generation;
    }

    // Reads what was added to the records of the sessions whose turn is timed, and gives the speeds that changed.
    // Called from one loop only, never twice at once.
    public List<SpeedNotice> Poll(DateTimeOffset now)
    {
        List<(string Key, Entry Entry, long Generation, DateTimeOffset? Started, DateTimeOffset? Stopped, DateTimeOffset? Before, string? TurnId, PreviousTurn? Previous)> timed;
        lock (_gate)
        {
            foreach (var entry in _sessions.Values)
                if (entry.Previous is { } prev && now - prev.Stopped >= TranscriptSpeed.TurnSettle)
                    entry.Previous = null;
            foreach (var staleKey in _sessions.Where(p => !Wanted(p.Value, now) && (p.Value.Ended || now - p.Value.UpdatedAt > WslTranscriptWatcher.WorkingSilence)).Select(p => p.Key).ToList())
                _sessions.Remove(staleKey);
            timed = [.. _sessions.Where(p => Wanted(p.Value, now)).Select(p =>
                (p.Key, p.Value, p.Value.Generation, p.Value.Started, p.Value.Stopped, p.Value.Before, p.Value.TurnId, p.Value.Previous))];
        }

        var found = new List<SpeedNotice>();
        foreach (var (key, entry, generation, started, stopped, before, turnId, previous) in timed)
        {
            if (FeedOf(entry, now) is not { } feed) continue;
            List<TimedResponse> responses;
            try { responses = feed.Read(now).ToList(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { lock (_gate) entry.Feed = null; continue; }

            if (previous is { TurnId: { Length: > 0 } prevId } prev && now - prev.Stopped < TranscriptSpeed.TurnSettle)
            {
                var prior = TranscriptSpeed.InTurn(responses.Where(r => r.End <= prev.Stopped), prev.Started, prev.Stopped, prev.Before, now);
                var caught = TranscriptSpeed.Of(prior);
                if (caught is not null && IsImprovement(prev.Sent, caught))
                {
                    lock (_gate)
                    {
                        if (entry.Previous is not null && entry.Previous.TurnId == prevId)
                        {
                            entry.Previous = entry.Previous with { Sent = caught };
                            found.Add(new SpeedNotice(key, generation, new NoticeMessage
                            {
                                Type = NoticeTypes.Agent,
                                AppId = entry.AppId,
                                AppName = entry.AppName,
                                Session = entry.Session,
                                TurnId = prevId,
                                SourceKind = AgentSourceKinds.Transcript,
                                TurnSpeed = Wire(caught, prior)
                            }, CatchUp: true));
                        }
                    }
                }
            }

            if (started is not { } start) continue;
            if (stopped is { } end && now - end >= TranscriptSpeed.TurnSettle) continue;
            var current = TranscriptSpeed.InTurn(responses, start, stopped, before, now);
            var speed = TranscriptSpeed.Of(current);
            if (speed is null) continue;
            lock (_gate)
            {
                if (entry.Generation != generation || speed == entry.Sent) continue;
                entry.Sent = speed;
                found.Add(new SpeedNotice(key, generation, new NoticeMessage
                {
                    Type = NoticeTypes.Agent,
                    AppId = entry.AppId,
                    AppName = entry.AppName,
                    Session = entry.Session,
                    TurnId = turnId,
                    SourceKind = AgentSourceKinds.Transcript,
                    TurnSpeed = Wire(speed, current)
                }));
            }
        }
        return found;
    }

    private static NoticeTurnSpeed Wire(AgentSpeed speed, IEnumerable<TimedResponse> rows)
    {
        var wire = speed.ToWire();
        if (speed is { Responses: 1, CostUsd: null, Model: not null })
        {
            var request = rows.First();
            wire.Request = new(request.End, request.CacheWriteHour, request.Fast);
        }
        return wire;
    }

    private static bool IsImprovement(AgentSpeed? old, AgentSpeed updated)
    {
        if (old is null) return true;
        if (updated.Output < old.Output || updated.Responses < old.Responses) return false;
        return updated.Responses > old.Responses || updated.Output > old.Output
            || (updated.Timing?.Samples ?? 0) > (old.Timing?.Samples ?? 0)
            || old.Timing?.StreamMs is null && updated.Timing?.StreamMs is not null;
    }

    private ISpeedFeed? FeedOf(Entry entry, DateTimeOffset now)
    {
        string? transcript;
        bool settling;
        lock (_gate)
        {
            transcript = entry.Transcript;
            settling = entry.Stopped is not null || entry.Previous is not null;
        }
        bool namedTranscript = entry.AppId is "claude" or "codeagent" or "codebuddy" or "commandcode" or "qoder" or "qoder-cn";
        if (entry.Feed is { } known && (!namedTranscript || string.IsNullOrEmpty(transcript) || known.Source == transcript))
            return known;
        if (entry.MissingAt is { } at && entry.MissingTranscript == transcript
            && now - at < (settling || namedTranscript && transcript is not null ? RetryNamed : Retry))
            return null;

        ISpeedFeed? feed = _openFeed is not null
            ? _openFeed(entry.AppId, entry.Session, transcript, now.LocalDateTime)
            : WslSpeedFeeds.OpenForWsl(entry.AppId, entry.Session, transcript, now.LocalDateTime, _acceptPath, _findRollout, _env, _userHome);
        lock (_gate)
        {
            entry.Feed = feed;
            entry.MissingAt = feed is null ? now : null;
            entry.MissingTranscript = feed is null ? transcript : null;
        }
        return feed;
    }
}
