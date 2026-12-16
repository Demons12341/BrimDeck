using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

namespace BrimDeck;

// How fast the model writes in each session's turn (AgentTurn.Speed), read from the session's transcript as it grows: Claude
// Code's is the file its hooks name, Codex's is found by the session's id (CodexRollouts). A transcript is read while its session
// works or waits for the user, and for a while after its turn ended, since the tool may write the last line of its last
// response just after the hook that told the turn finished. Only what was added since the last read is read; a transcript first
// seen is read from up to Back before its end, so that a turn already running when BrimDeck started is timed too.
//
// A turn's responses are those requested from Lead before it started on (its prompt's hook is heard just after the tool may have
// sent the request) and ended after the turn before it ended, up to Settle after it ended. Only a file on a local drive is read.
internal sealed class AgentSpeedWatch
{
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(15), Lead = TimeSpan.FromSeconds(30);
    // How long a Codex session whose file was not found waits before it is looked for again.
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);
    private const long Back = 8L << 20;
    // Read at most per session and pass: the rest comes with the next.
    private const int Chunks = 16;

    private sealed class Follow(string file, TranscriptTail tail, TranscriptSpeed speed, bool cut)
    {
        public readonly string File = file;
        public readonly TranscriptTail Tail = tail;
        public readonly TranscriptSpeed Speed = speed;
        // Started inside the file: the first line read is the end of one that began before.
        public bool Cut = cut;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Follow> _follows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string? File, DateTimeOffset At)> _codexFiles = new(StringComparer.Ordinal);

    // Whether the session's transcript is read now.
    public static bool Wanted(AgentSession session, DateTimeOffset now)
        => AgentSpeed.FormOf(session.Harness) is not null && session.Turns.Count > 0
            && (session.State is AgentState.Working or AgentState.Approval or AgentState.Question || session.Turns[^1].EndedAt is { } ended && now - ended < Settle);

    // Reads what was added to the sessions' transcripts, off the interface's thread, and gives each session's last turn (by when it
    // started) with its speed; sessions whose transcript is not read, or whose turn has no timed response yet, are left out.
    public Task<List<(AgentSession Session, DateTimeOffset Started, AgentSpeed Speed)>> ReadAsync(IReadOnlyList<AgentSession> sessions, DateTimeOffset now)
        => Task.Run(() =>
        {
            var found = new List<(AgentSession, DateTimeOffset, AgentSpeed)>();
            lock (_gate)
            {
                foreach (var session in sessions)
                {
                    if (session.Turns.Count == 0 || AgentSpeed.FormOf(session.Harness) is not { } form || FileOf(session, now) is not { } file) continue;
                    if (!_follows.TryGetValue(session.Key, out var follow) || follow.File != file)
                    {
                        long length = AgentTranscripts.Length(file);
                        if (length < 0) continue;
                        long from = Math.Max(0, length - Back);
                        _follows[session.Key] = follow = new Follow(file, new TranscriptTail(file, from), new TranscriptSpeed(form), from > 0);
                    }
                    for (int i = 0; i < Chunks; i++)
                    {
                        var lines = follow.Tail.Read();
                        if (lines.Count == 0) break;
                        foreach (var line in follow.Cut ? lines.Skip(1) : lines) follow.Speed.Add(line);
                        follow.Cut = false;
                    }
                    var turn = session.Turns[^1];
                    DateTimeOffset? before = session.Turns.Count > 1 ? session.Turns[^2].EndedAt : null;
                    var to = turn.EndedAt is { } ended ? ended + Settle : now + TimeSpan.FromMinutes(1);
                    if (follow.Speed.Between(turn.StartedAt - Lead, to, before) is { } speed) found.Add((session, turn.StartedAt, speed));
                }
            }
            return found;
        });

    private string? FileOf(AgentSession session, DateTimeOffset now)
    {
        if (session.Harness != "codex") return IsLocalDrivePath(session.Transcript) ? session.Transcript : null;
        if (_codexFiles.TryGetValue(session.Id, out var known) && (known.File is not null || now - known.At < Retry)) return known.File;
        string? file = CodexRollouts.Find(session.Id, now.LocalDateTime);
        _codexFiles[session.Id] = (file, now);
        return file;
    }

    private static bool IsLocalDrivePath(string? file)
        => file is { Length: > 3 } && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is ('\\' or '/');

    // Forgets the sessions no longer known.
    public void Keep(Func<string, bool> known)
    {
        lock (_gate)
        {
            foreach (var key in _follows.Keys.Where(key => !known(key)).ToList()) _follows.Remove(key);
            if (_codexFiles.Count > 256) _codexFiles.Clear();
        }
    }

    public void Clear()
    {
        lock (_gate) { _follows.Clear(); _codexFiles.Clear(); }
    }
}
