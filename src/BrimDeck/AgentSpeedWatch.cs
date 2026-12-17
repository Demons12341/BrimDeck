using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

namespace BrimDeck;

// How fast the model writes in each session's turn (AgentTurn.Speed), read from the tool's own records of the session as they grow
// (AgentSpeedFeeds: Claude Code's transcript its hooks name, Codex's rollout found by the session's id, and the other tools'
// records). A session's records are read while it works or waits for the user, and for a while after its turn ended, since the
// tool may write the last of its last response just after the hook that told the turn finished.
//
// A turn's responses are those requested from Lead before it started on (its prompt's hook is heard just after the tool may have
// sent the request) and ended after the turn before it ended, up to Settle after it ended.
internal sealed class AgentSpeedWatch
{
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(15), Lead = TimeSpan.FromSeconds(30);
    // How long a session whose records were not found waits before they are looked for again: a transcript its hooks named is
    // only a file to open, which the tool may create a moment after the turn began; records searched for take longer to find.
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30), RetryNamed = TimeSpan.FromSeconds(3);

    private readonly object _gate = new();
    // Each session's feed, with the transcript its hooks named when it was opened.
    private readonly Dictionary<string, (string? Transcript, ISpeedFeed Feed)> _feeds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? Transcript, DateTimeOffset At)> _missing = new(StringComparer.Ordinal);
    private SpeedPlaces? _places;

    // Whether the session's records are read now. Only this PC's own sessions: the records are looked for in its folders (a
    // session of the same tool and id in WSL, over SSH or in a container would read this PC's).
    public static bool Wanted(AgentSession session, DateTimeOffset now)
        => session.Identity.IsDefaultLocal && AgentSpeedFeeds.Supports(session.Harness) && session.Turns.Count > 0
            && (session.State is AgentState.Working or AgentState.Approval or AgentState.Question || session.Turns[^1].EndedAt is { } ended && now - ended < Settle);

    // Reads what was added to the sessions' records, off the interface's thread, and gives each session's last turn (by when it
    // started) with its speed; sessions whose records are not read, or whose turn has no timed response yet, are left out.
    public Task<List<(AgentSession Session, DateTimeOffset Started, AgentSpeed Speed)>> ReadAsync(IReadOnlyList<AgentSession> sessions, DateTimeOffset now)
        => Task.Run(() =>
        {
            var found = new List<(AgentSession, DateTimeOffset, AgentSpeed)>();
            lock (_gate)
            {
                // The places are found once: the tools' variables and the folders their running clients use are read then.
                _places ??= new SpeedPlaces(DesktopDataDirectories.Paths(), DataLocations.Detect(), new DesktopSources());
                foreach (var session in sessions)
                {
                    if (session.Turns.Count == 0 || FeedOf(session, now) is not { } feed) continue;
                    var turn = session.Turns[^1];
                    IEnumerable<TimedResponse> timed;
                    try { timed = feed.Read(now).ToList(); }
                    catch (Exception ex) when (ex is not OutOfMemoryException) { _feeds.Remove(session.Key); continue; }
                    DateTimeOffset? before = session.Turns.Count > 1 ? session.Turns[^2].EndedAt : null;
                    var to = turn.EndedAt is { } ended ? ended + Settle : now + TimeSpan.FromMinutes(1);
                    if (TranscriptSpeed.Between(timed, turn.StartedAt - Lead, to, before) is { } speed) found.Add((session, turn.StartedAt, speed));
                }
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
    public void Keep(Func<string, bool> known)
    {
        lock (_gate)
        {
            foreach (var key in _feeds.Keys.Where(key => !known(key)).ToList()) _feeds.Remove(key);
            foreach (var key in _missing.Keys.Where(key => !known(key)).ToList()) _missing.Remove(key);
        }
    }

    public void Clear()
    {
        lock (_gate) { _feeds.Clear(); _missing.Clear(); _places = null; }
    }
}
