using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// The session whose speed is read: its tool (AgentSession.Harness), its id as the tool's hooks gave it, the transcript file the
// hooks named (null when they named none), and when its current turn started (a feed that queries a database asks only for what
// came after it, less AgentSpeedWatch's lead).
public sealed record SpeedTarget(string Harness, string Session, string? Transcript, DateTimeOffset TurnStarted);

// Where the tools keep their records, as BrimDeck found them: the folders and variables (AgentPaths, with the data folder each
// running desktop client was started with), the data folders the token statistics read (DataLocations, which follows each
// tool's own variables that move them), and the SQLite reader the statistics use (IDesktopSources.QueryDatabase).
public sealed record SpeedPlaces(AgentPaths Paths, DataLocations Data, IDesktopSources Desktop);

// Reads one session's model responses from its tool's own records as they grow. A feed is opened once for a session and asked
// again every few seconds while the session works and shortly after; it keeps what it read and reads only what was added (a
// transcript from where it stopped, a database by the newest row it saw), never a whole large file or table at once.
public interface ISpeedFeed
{
    // What it reads (a file, a database and the session's key in it): when the session's source changes, the feed is opened anew.
    string Source { get; }

    // Reads what was added since the last call and gives every timed response it knows, oldest first. Called off the interface's
    // thread, never twice at once for one feed. Must not throw for a missing, locked or unreadable source: it gives what it has.
    IEnumerable<TimedResponse> Read(DateTimeOffset now);
}

// A transcript's lines as they are read in order, turned into timed responses (TranscriptSpeed and the tools' own forms).
public interface ILineSpeed
{
    void Add(string line);
    IEnumerable<TimedResponse> Timed();
}

// A feed over a JSONL transcript: reads the lines added since the last call. A transcript first seen is read from up to Back
// before its end, so that a turn already running when BrimDeck started is timed too; the first line then read is the end of one
// that began before, and is passed over.
public sealed class TranscriptFeed : ISpeedFeed
{
    public const long Back = 8L << 20;
    // Chunks read at most per call: the rest comes with the next.
    private const int Chunks = 16;

    private readonly TranscriptTail _tail;
    private readonly ILineSpeed _speed;
    private bool _cut;

    public string Source { get; }
    internal long Position => _tail.Position;

    public TranscriptFeed(string file, ILineSpeed speed, long back = Back)
    {
        Source = file;
        _speed = speed;
        long length = AgentTranscripts.Length(file);
        long from = Math.Max(0, length - back);
        _tail = new TranscriptTail(file, from);
        _cut = from > 0;
    }

    // A feed for the file, or null when it is not on a local drive or cannot be read.
    public static TranscriptFeed? Open(string? file, ILineSpeed speed)
        => AgentSpeedFeeds.IsLocalDrivePath(file) && AgentTranscripts.Length(file!) >= 0 ? new TranscriptFeed(file!, speed) : null;

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        for (int i = 0; i < Chunks; i++)
        {
            var lines = _tail.Read();
            if (lines.Count == 0) break;
            foreach (var line in _cut ? lines.Skip(1) : lines) _speed.Add(line);
            _cut = false;
        }
        return _speed.Timed();
    }
}

// The tools whose sessions' speed is read, and how each one's feed is opened. A tool not listed shows no speed. Each opener
// finds the session's records from SpeedTarget (its id, the transcript its hooks named) and SpeedPlaces (where the tool keeps
// them, following the tool's own variables and the data folder a desktop client was started with); it returns null while they
// are not found, and is asked again later (AgentSpeedWatch.Retry).
public static class AgentSpeedFeeds
{
    public delegate ISpeedFeed? Opener(SpeedTarget target, SpeedPlaces places, DateTimeOffset now);

    private static readonly Dictionary<string, Opener> s_openers = new(StringComparer.Ordinal)
    {
        ["claude"] = (target, _, _) => TranscriptFeed.Open(target.Transcript, new TranscriptSpeed(TranscriptSpeed.Form.Claude)),
        ["codeagent"] = CodeAgentSpeed.Open,
        ["qoder"] = QoderSpeed.Open,
        ["qoder-cn"] = QoderSpeed.Open,
        ["codex"] = (target, places, now) => CodexRollouts.Find(target.Session, now.LocalDateTime, places.Data.CodexHome) is { } file
            ? TranscriptFeed.Open(file, new TranscriptSpeed(TranscriptSpeed.Form.Codex)) : null,
        ["opencode"] = OpenCodeSpeed.Open,
        ["zcode"] = ZCodeSpeed.Open,
        ["trae"] = TraeSpeed.Open,
        ["trae-cn"] = TraeSpeed.Open,
        ["codebuddy"] = CodeBuddySpeed.Open,
        ["workbuddy"] = CodeBuddySpeed.Open,
        ["workbuddy-ai"] = CodeBuddySpeed.Open,
        ["commandcode"] = CommandCodeSpeed.Open,
        ["qwenworkcn"] = QwenWorkSpeed.Open,
        ["antigravity"] = AntigravitySpeed.Open,
        ["kimi"] = KimiSpeed.Open,
        ["dsh"] = DshSpeed.Open,
        ["cursor"] = AnysphereDaemonSpeed.Open,
        ["grokbot"] = AnysphereDaemonSpeed.Open,
    };

    public static bool Supports(string harness) => s_openers.ContainsKey(harness);

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => s_openers.TryGetValue(target.Harness, out var open) ? open(target, places, now) : null;

    public static bool IsLocalDrivePath(string? file)
        => file is { Length: > 3 } && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is ('\\' or '/');
}
