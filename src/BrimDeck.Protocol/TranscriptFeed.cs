namespace BrimDeck.Protocol;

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
    public long Position => _tail.Position;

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
        => IsLocalDrivePath(file) && AgentTranscripts.Length(file!) >= 0 ? new TranscriptFeed(file!, speed) : null;

    // A Windows path on a drive (C:\...), not a share or a WSL path (\\wsl.localhost\...).
    public static bool IsLocalDrivePath(string? file)
        => file is { Length: > 3 } && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is ('\\' or '/');

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        for (int i = 0; i < Chunks; i++)
        {
            long before = _tail.Position;
            var lines = _tail.Read();
            // No lines though the tail moved on: part of a line longer than a chunk was passed over, and what follows is still to read.
            if (lines.Count == 0) { if (_tail.Position == before) break; continue; }
            foreach (var line in _cut ? lines.Skip(1) : lines) _speed.Add(line);
            _cut = false;
        }
        return _speed.Timed();
    }
}
