using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;
using BrimDeck.Native;

namespace BrimDeck;

// How fast the model writes in each session's turn (AgentTurn.Speed), read from the tool's own records of the session as they grow
// (AgentSpeedFeeds: Claude Code's transcript its hooks name, Codex's rollout found by the session's id, and the other tools'
// records). A session's records are read while it works or waits for the user, and for a while after its turn ended, since the
// tool may write the last of its last response just after the hook that told the turn finished.
//
// A turn's responses are those TranscriptSpeed.ForTurn takes, as the WSL agent's are (WslSpeedWatcher).
internal sealed class AgentSpeedWatch(Pricing prices)
{
    public static readonly TimeSpan Settle = TranscriptSpeed.TurnSettle;
    // How long a session whose records were not found waits before they are looked for again: a transcript its hooks named is
    // only a file to open, which the tool may create a moment after the turn began; records searched for take longer to find.
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30), RetryNamed = TimeSpan.FromSeconds(3);

    // Held by the reader for as long as it reads every session's records (a large file can take a while): the interface thread
    // never waits on it. What it asks meanwhile (Keep, Clear) waits in _later and is done when the reader lets go.
    private readonly object _gate = new();
    private readonly object _later = new();
    private HashSet<string>? _keepLater;
    private bool _clearLater;
    // Each session's feed, with the transcript its hooks named when it was opened.
    private readonly Dictionary<string, (string? Transcript, ISpeedFeed Feed)> _feeds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? Transcript, DateTimeOffset At)> _missing = new(StringComparer.Ordinal);
    private SpeedPlaces? _places;

    // Whether the session's records are read now. Only this PC's own sessions: the records are looked for in its folders (a
    // session of the same tool and id in WSL, over SSH or in a container would read this PC's).
    public static bool Wanted(AgentSession session, DateTimeOffset now)
        => session.Identity.IsDefaultLocal && AgentSpeedFeeds.Supports(session.Harness) && session.Turns.Count > 0
            && (session.State is AgentState.Working or AgentState.Approval or AgentState.Question || session.Turns[^1].EndedAt is { } ended && now - ended < Settle);

    // Reads what was added to the sessions' records, off the interface's thread, and gives each session's recent turns (by id,
    // which AgentCenter reports the speed of as a sender would: AgentSessions.SpeedReport) with its speed; sessions whose records
    // are not read, or whose turn has no timed response yet or no id, are left out.
    public Task<List<(AgentSession Session, string TurnId, AgentSpeed Speed, DateTimeOffset? StartedAt)>> ReadAsync(IReadOnlyList<AgentSession> sessions, DateTimeOffset now)
        => Task.Run(() =>
        {
            var found = new List<(AgentSession, string, AgentSpeed, DateTimeOffset?)>();
            lock (_gate)
            {
                // The places are found once: the tools' variables and the folders their running clients use are read then.
                _places ??= new SpeedPlaces(DesktopDataDirectories.Paths(), DataLocations.Detect(), new DesktopSources());
                foreach (var session in sessions)
                {
                    if (session.Turns.Count == 0 || session.Turns[^1].Id is not { } turnId || FeedOf(session, now) is not { } feed) continue;
                    var turn = session.Turns[^1];
                    IEnumerable<TimedResponse> timed;
                    try { timed = feed.Read(now).ToList(); }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { _feeds.Remove(session.Key); continue; }
                    var previous = session.Turns.Count > 1 ? session.Turns[^2] : null;
                    if (feed is ITurnSpeed ag)
                    {
                        // A feed that tells its tool's turns apart itself. A queued prompt may only be reported after its first
                        // response (Antigravity): recheck the previous turn too, in case that response was counted there.
                        if (previous is { Id: { } id } && (previous.EndedAt == turn.StartedAt || now - previous.EndedAt < Settle)
                            && ag.Measure(previous, session.Turns.Count > 2 ? session.Turns[^3] : null) is { } prior && previous.Speed != prior.Speed)
                            found.Add((session, id, prior.Speed, null));
                        if (ag.Measure(turn, previous) is { } current)
                        {
                            found.Add((session, turnId, current.Speed, current.StartedAt));
                            continue;
                        }
                    }
                    else
                    {
                        for (int i = session.Turns.Count - 2; i >= 0; i--)
                        {
                            var prior = session.Turns[i];
                            if (prior.EndedAt is not { } end || now - end >= Settle) break;
                            if (prior.Id is { } id && AgentTurnUsage.CatchUp(timed, prior, i > 0 ? session.Turns[i - 1].EndedAt : null,
                                now, prices, session.Harness) is { } late) found.Add((session, id, late, null));
                        }
                    }
                    if (AgentTurnUsage.Measure(timed, turn, previous?.EndedAt, now, prices, session.Harness) is { } speed) found.Add((session, turnId, speed, null));
                }
                Catch();
            }
            return found;
        });

    // The session's feed: the one opened before while the hooks name the same transcript, else a new one; null while its records
    // are not found (looked for again after Retry).
    private ISpeedFeed? FeedOf(AgentSession session, DateTimeOffset now)
    {
        if (_feeds.TryGetValue(session.Key, out var known) && known.Transcript == session.Transcript) return known.Feed;
        if (_missing.TryGetValue(session.Key, out var at) && at.Transcript == session.Transcript
            && now - at.At < (string.IsNullOrEmpty(session.Transcript) ? Retry : RetryNamed)) return null;
        var target = new SpeedTarget(session.Harness, session.Id, session.Transcript, session.Turns[^1].StartedAt);
        ISpeedFeed? feed;
        try { feed = AgentSpeedFeeds.Open(target, _places!, now); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { feed = null; }
        _feeds.Remove(session.Key);
        if (feed is null) { _missing[session.Key] = (session.Transcript, now); return null; }
        _missing.Remove(session.Key);
        _feeds[session.Key] = (session.Transcript, feed);
        return feed;
    }

    // Forgets the sessions no longer known.
    // known: the keys of every session there is now, taken on the interface thread.
    public void Keep(HashSet<string> known)
    {
        lock (_later) _keepLater = known;
        if (!Monitor.TryEnter(_gate)) return;
        try { Catch(); }
        finally { Monitor.Exit(_gate); }
    }

    public void Clear()
    {
        lock (_later) { _clearLater = true; _keepLater = null; }
        if (!Monitor.TryEnter(_gate)) return;
        try { Catch(); }
        finally { Monitor.Exit(_gate); }
    }

    // What was asked while the records were read. Under _gate.
    private void Catch()
    {
        HashSet<string>? known;
        bool clear;
        lock (_later) { known = _keepLater; clear = _clearLater; _keepLater = null; _clearLater = false; }
        if (clear) { _feeds.Clear(); _missing.Clear(); _places = null; }
        if (known is null) return;
        foreach (var key in _feeds.Keys.Where(key => !known.Contains(key)).ToList()) _feeds.Remove(key);
        foreach (var key in _missing.Keys.Where(key => !known.Contains(key)).ToList()) _missing.Remove(key);
    }
}
