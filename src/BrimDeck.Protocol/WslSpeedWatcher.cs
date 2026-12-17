namespace BrimDeck.Protocol;

// How fast the model writes in the turns of the coding-agent sessions that run in a WSL distribution, read on the Linux side from
// the tools' own records (Windows never touches \\wsl.localhost) and reported to BrimDeck as any sender reports a turn's speed
// (NoticeMessage.TurnSpeed, by the session's last turn). Claude Code's transcript is the one its hooks name; Codex's rollout is
// found by the session's id (CodexRollouts). The turns are told by the same reports BrimDeck gets (Observe), and each is timed
// as BrimDeck times the turns of this PC's sessions (TranscriptSpeed.ForTurn).
public sealed class WslSpeedWatcher
{
    public const int MaxSessions = 32;
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(3);
    // How long a session whose records were not found waits before they are looked for again (as AgentSpeedWatch waits).
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30), RetryNamed = TimeSpan.FromSeconds(3);

    // A speed to send, for the turn counted as Generation of the session Key; sent only while it is still that session's turn.
    public readonly record struct SpeedNotice(string Key, long Generation, NoticeMessage Message);

    private sealed class Entry
    {
        public string AppId = "";
        public string? AppName;
        public string Session = "";
        public string? Transcript;
        public DateTimeOffset UpdatedAt;
        public bool Ended;
        // The turn timed: when it started and ended (null while it runs), and when the turn before it ended. Generation counts the
        // turns, so that a speed read for one is not sent once another began.
        public long Generation;
        public DateTimeOffset? Started, Stopped, Before;
        public AgentSpeed? Sent;
        public TranscriptFeed? Feed;
        public DateTimeOffset? MissingAt;
        public string? MissingTranscript;
    }

    private readonly object _gate = new();
    private readonly Func<string, bool> _acceptPath;
    private readonly Func<string, DateTime, string?> _findRollout;
    private readonly Dictionary<string, Entry> _sessions = new(StringComparer.Ordinal);

    // acceptPath: a transcript the hooks name that may be read (a Linux path); findRollout: Codex's rollout of a session on a day.
    public WslSpeedWatcher(Func<string, bool>? acceptPath = null, Func<string, DateTime, string?>? findRollout = null)
    {
        _acceptPath = acceptPath ?? (static p => p.StartsWith('/'));
        _findRollout = findRollout ?? ((session, today) => CodexRollouts.Find(session, today));
    }

    // The tools whose records are read here.
    public static bool Reads(string? harness) => harness is "claude" or "codex";

    // Whether a turn is timed now: one that runs, or ended less than TurnSettle ago.
    public bool HasWanted(DateTimeOffset now)
    {
        lock (_gate) return _sessions.Values.Any(e => Wanted(e, now));
    }

    private static bool Wanted(Entry entry, DateTimeOffset now)
        => entry.Started is not null && (entry.Stopped is not { } stopped || now - stopped < TranscriptSpeed.TurnSettle);

    // Takes a report BrimDeck was sent: a new prompt starts a turn; work, an approval or a question starts one when none runs, as
    // BrimDeck's turns do (AgentSessions); the turn ends when the session is done, failed, stopped, idle or ended.
    public void Observe(NoticeMessage message, DateTimeOffset now)
    {
        if (message.Type != NoticeTypes.Agent || !Reads(message.AppId?.Trim()) || string.IsNullOrWhiteSpace(message.Session) || message.State is not { } state) return;
        string harness = message.AppId!.Trim(), id = message.Session.Trim(), key = harness + "\u0001" + id;
        lock (_gate)
        {
            if (!_sessions.TryGetValue(key, out var entry))
            {
                if (state == AgentSessionStates.Ended) return;
                _sessions[key] = entry = new Entry { AppId = harness, Session = id };
            }
            if (!string.IsNullOrWhiteSpace(message.AppName)) entry.AppName = message.AppName;
            if (!string.IsNullOrWhiteSpace(message.Transcript)) entry.Transcript = message.Transcript;
            entry.UpdatedAt = now;
            entry.Ended = state == AgentSessionStates.Ended;
            bool runs = entry.Started is not null && entry.Stopped is null;
            bool fresh = state == AgentSessionStates.Working && !string.IsNullOrWhiteSpace(message.Title);
            if (fresh || !runs && state is AgentSessionStates.Working or AgentSessionStates.Approval or AgentSessionStates.Question or AgentSessionStates.Paused)
            {
                entry.Before = runs ? now : entry.Stopped;
                entry.Started = now;
                entry.Stopped = null;
                entry.Sent = null;
                entry.Generation++;
            }
            else if (runs && state is AgentSessionStates.Done or AgentSessionStates.Failed or AgentSessionStates.Interrupted or AgentSessionStates.Idle or AgentSessionStates.Ended)
            {
                entry.Stopped = now;
            }
            if (_sessions.Count > MaxSessions)
                foreach (var oldKey in _sessions.OrderBy(p => p.Value.UpdatedAt).Take(_sessions.Count - MaxSessions).Select(p => p.Key).ToList())
                    _sessions.Remove(oldKey);
        }
    }

    public bool IsCurrent(string key, long generation)
    {
        lock (_gate) return _sessions.TryGetValue(key, out var entry) && entry.Generation == generation;
    }

    // Reads what was added to the records of the sessions whose turn is timed, and gives the speeds that changed. Called from one
    // loop only, never twice at once.
    public List<SpeedNotice> Poll(DateTimeOffset now)
    {
        List<(string Key, Entry Entry, long Generation, DateTimeOffset Started, DateTimeOffset? Stopped, DateTimeOffset? Before)> timed;
        lock (_gate)
        {
            foreach (var staleKey in _sessions.Where(p => !Wanted(p.Value, now) && (p.Value.Ended || now - p.Value.UpdatedAt > WslTranscriptWatcher.WorkingSilence)).Select(p => p.Key).ToList())
                _sessions.Remove(staleKey);
            timed = [.. _sessions.Where(p => Wanted(p.Value, now)).Select(p => (p.Key, p.Value, p.Value.Generation, p.Value.Started!.Value, p.Value.Stopped, p.Value.Before))];
        }

        var found = new List<SpeedNotice>();
        foreach (var (key, entry, generation, started, stopped, before) in timed)
        {
            if (FeedOf(entry, now) is not { } feed) continue;
            AgentSpeed? speed;
            try { speed = TranscriptSpeed.ForTurn(feed.Read(now).ToList(), started, stopped, before, now); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { lock (_gate) entry.Feed = null; continue; }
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
                    SourceKind = AgentSourceKinds.Transcript,
                    TurnSpeed = speed.ToWire()
                }));
            }
        }
        return found;
    }

    // The session's feed: Claude Code's transcript its hooks named (opened anew when they name another), Codex's rollout found by
    // the session's id; null while it is not found (looked for again after RetryNamed or Retry).
    private TranscriptFeed? FeedOf(Entry entry, DateTimeOffset now)
    {
        string? transcript;
        lock (_gate) transcript = entry.Transcript;
        bool claude = entry.AppId == "claude";
        if (entry.Feed is { } known && (!claude || known.Source == transcript)) return known;
        if (entry.MissingAt is { } at && entry.MissingTranscript == transcript && now - at < (claude && transcript is not null ? RetryNamed : Retry)) return null;
        string? file = claude
            ? transcript is { Length: > 0 } named && _acceptPath(named) && AgentTranscripts.Length(named) >= 0 ? named : null
            : _findRollout(entry.Session, now.LocalDateTime);
        var feed = file is null ? null : new TranscriptFeed(file, new TranscriptSpeed(claude ? TranscriptSpeed.Form.Claude : TranscriptSpeed.Form.Codex));
        lock (_gate)
        {
            entry.Feed = feed;
            entry.MissingAt = feed is null ? now : null;
            entry.MissingTranscript = feed is null ? transcript : null;
        }
        return feed;
    }
}
