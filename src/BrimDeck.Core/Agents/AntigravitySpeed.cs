using System.Globalization;
using System.Text;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Model output speed for Antigravity (desktop app, IDE and agy CLI), read from the session's SQLite database in
// ~/.gemini/antigravity/conversations or ~/.gemini/antigravity-cli/conversations (AntigravityUsage.Folders).
// The database format is Antigravity's own and promised by nobody; verified on Antigravity 44.9.1 and agy 1.5.32 (2026-12-16):
//   - Hooks report conversationId, which names <conversationId>.db; each subagent runs in its own conversation database.
//   - steps(idx INTEGER PRIMARY KEY, status INTEGER, metadata BLOB) holds one row per step, queried incrementally by idx.
//   - CortexStepMetadata protobuf: 1 created_at (Timestamp), 7 finished_generating_at (Timestamp), 9 model_usage (ModelUsageStats).
//     finished_generating_at - created_at matches ChatModelMetadata's time_to_first_token + streaming_duration to the millisecond.
//   - ModelUsageStats protobuf: 2 input_tokens (excludes cache reads), 3 output_tokens (thinking included),
//     4 cache_write_tokens, 5 cache_read_tokens, 7 message_id.
//   - CortexStepStatus: 3 DONE (terminal statuses: 3 DONE, 4 INVALID, 5 CLEARED, 6 CANCELED, 7 ERROR, 12 INTERRUPTED).
public sealed class AntigravitySpeed : ISpeedFeed
{
    private const int StatusDone = 3;
    private const int BatchSize = 512, MaxBatches = 16;

    private readonly IDesktopSources _desktop;
    private readonly List<(long Idx, string Key, TimedResponse Response)> _responses = [];
    private readonly List<(long Idx, DateTimeOffset At)> _inputs = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AgentTiming> _timings = new(StringComparer.Ordinal);
    private long _lastGeneration = -1;
    private long _nextIdx;
    private bool _hasStamp;
    private (long DbLen, DateTime DbTime, long WalLen, DateTime WalTime) _stamp;

    public string Source { get; }

    public AntigravitySpeed(string database, IDesktopSources desktop)
    {
        Source = database;
        _desktop = desktop;
    }

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => Find(target.Session, places.Data.AntigravityConversations) is { } file ? new AntigravitySpeed(file, places.Desktop) : null;

    // Finds <session>.db in Antigravity's conversation folders; rejects anything that is not a plain id.
    public static string? Find(string session, IReadOnlyList<string> folders)
    {
        if (session.Length is < 8 or > 64 || !session.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return null;
        foreach (var folder in folders)
        {
            if (string.IsNullOrEmpty(folder)) continue;
            string path = Path.Combine(folder, session + ".db");
            try
            {
                if (AgentSpeedFeeds.IsLocalDrivePath(path) && File.Exists(path)) return path;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        return null;
    }

    // The incremental SQL over the integer primary key (idx), exposed so tests can verify the query plan uses the PK index.
    internal static string Query(long fromIdx)
        => $"SELECT idx, status, hex(metadata), step_type FROM steps WHERE idx >= {fromIdx.ToString(CultureInfo.InvariantCulture)} AND metadata IS NOT NULL ORDER BY idx LIMIT {BatchSize}";

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        var stamp = ReadStamp(Source);
        if (_hasStamp && stamp == _stamp) return Timed();

        bool ok = true;
        for (int batch = 0; batch < MaxBatches; batch++)
        {
            var rows = _desktop.QueryDatabase(Source, Query(_nextIdx));
            if (rows is null) { ok = false; break; }
            if (rows.Count == 0) break;

            bool blocked = false;
            long advancedTo = _nextIdx;
            foreach (var row in rows)
            {
                if (row.Length < 3 || !long.TryParse(row[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long idx)) continue;
                int status = int.TryParse(row[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int st) ? st : 0;
                if (!IsTerminal(status)) blocked = true;
                else if (!blocked && idx >= advancedTo) advancedTo = idx + 1;

                if (status != StatusDone || string.IsNullOrEmpty(row[2])) continue;
                Add(idx, row.Length > 3 ? row[3] : null, row[2]!);
            }

            bool moved = advancedTo > _nextIdx;
            _nextIdx = advancedTo;
            // Stop once the tail of the table is reached or an unfinished step holds the cursor.
            if (rows.Count < BatchSize || blocked || !moved) break;
            if (batch == MaxBatches - 1) ok = false; // resume a long session even when its file stamp stays unchanged
        }

        ReadTimings();
        if (ok) { _stamp = stamp; _hasStamp = true; }
        return Timed();
    }

    private IEnumerable<TimedResponse> Timed()
    {
        foreach (var item in _responses) yield return WithTiming(item);
    }

    private TimedResponse WithTiming((long Idx, string Key, TimedResponse Response) item)
        => _timings.TryGetValue(item.Key, out var timing) ? item.Response with { Timing = timing } : item.Response;

    // gen_metadata and steps use different indexes and can arrive in either order. Join by
    // ModelUsageStats.message_id only. Do not convert multi-megabyte generation blobs to hex.
    internal void ReadTimings()
    {
        var max = _desktop.QueryDatabase(Source, "SELECT max(idx) FROM gen_metadata");
        if (max is not [[var text]] || !long.TryParse(text, CultureInfo.InvariantCulture, out long last) || last <= _lastGeneration) return;
        var sql = FormattableString.Invariant($"SELECT data FROM gen_metadata WHERE idx > {_lastGeneration} AND idx <= {last} ORDER BY idx DESC LIMIT {TranscriptSpeed.Kept}");
        var added = new Dictionary<string, AgentTiming>(StringComparer.Ordinal);
        if (!_desktop.ReadBlobs(Source, sql, blob =>
        {
            var chat = AntigravityUsage.ReadLengthDelimited(blob, 1);
            var usage = AntigravityUsage.ReadLengthDelimited(chat, 4);
            var id = AntigravityUsage.ReadLengthDelimited(usage, 7);
            if (id.IsEmpty || DurationMs(AntigravityUsage.ReadLengthDelimited(chat, 11)) is not { } wait) return;
            double? stream = DurationMs(AntigravityUsage.ReadLengthDelimited(chat, 12));
            if (stream <= 0 || wait + stream > TranscriptSpeed.Longest.TotalMilliseconds) stream = null;
            added.TryAdd(Encoding.UTF8.GetString(id), new AgentTiming(wait, stream));
        })) return;
        foreach (var (id, timing) in added) _timings[id] = timing;
        _lastGeneration = last;
        if (_timings.Count > TranscriptSpeed.Kept)
            foreach (string id in _timings.Keys.Where(id => !_seen.Contains(id) && !added.ContainsKey(id)).ToList()) _timings.Remove(id);
    }

    // A protobuf Duration shorter than one second normally omits its seconds field.
    private static double? DurationMs(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty) return null;
        ulong seconds = 0, nanos = 0;
        int i = 0;
        while (i < bytes.Length)
        {
            if (!TryNextField(bytes, ref i, out int n, out int wire, out ulong value, out _, out _) || wire != 0) return null;
            if (n == 1) seconds = value;
            else if (n == 2) nanos = value;
        }
        return seconds <= 900 && nanos < 1_000_000_000 ? seconds * 1000d + nanos / 1e6 : null;
    }

    // A queued message can be written while the previous response is still streaming. Its
    // position in steps, not its wall clock time or the arrival of the next hook, separates them.
    internal void Add(long idx, string? type, string hex)
    {
        if (type == "14") // USER_INPUT
        {
            if ((_inputs.Count == 0 || idx > _inputs[^1].Idx) && CreatedAt(Convert.FromHexString(hex)) is { } at)
                _inputs.Add((idx, at));
            return;
        }
        if (!TryParseStep(hex, idx, out var key, out var response) || !_seen.Add(key)) return;
        _responses.Add((idx, key, response));
        if (_responses.Count > TranscriptSpeed.Kept)
        {
            int drop = _responses.Count - TranscriptSpeed.Kept;
            for (int i = 0; i < drop; i++) _seen.Remove(_responses[i].Key);
            _responses.RemoveRange(0, drop);
        }
    }

    internal int InputAt(DateTimeOffset time) => _inputs.FindLastIndex(input => input.At <= time);
    internal DateTimeOffset Started(int input) => _inputs[input].At;
    internal IEnumerable<TimedResponse> Responses(int input)
    {
        long from = _inputs[input].Idx, until = input + 1 < _inputs.Count ? _inputs[input + 1].Idx : long.MaxValue;
        return _responses.Where(r => r.Idx > from && r.Idx < until).Select(WithTiming);
    }

    public (AgentSpeed Speed, DateTimeOffset StartedAt)? Measure(AgentTurn turn, AgentTurn? previous)
    {
        int input = InputAt(turn.StartedAt);
        if (input < 0 || previous is not null && Started(input) <= previous.StartedAt) return null;
        return TranscriptSpeed.Of(Responses(input)) is { } speed ? (speed, Started(input)) : null;
    }

    private static bool IsTerminal(int status) => status is 3 or 4 or 5 or 6 or 7 or 12;

    private static (long DbLen, DateTime DbTime, long WalLen, DateTime WalTime) ReadStamp(string path)
    {
        try
        {
            var db = new FileInfo(path);
            var wal = new FileInfo(path + "-wal");
            return (db.Exists ? db.Length : -1, db.Exists ? db.LastWriteTimeUtc : DateTime.MinValue,
                wal.Exists ? wal.Length : -1, wal.Exists ? wal.LastWriteTimeUtc : DateTime.MinValue);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (-1, DateTime.MinValue, -1, DateTime.MinValue);
        }
    }

    internal static bool TryParseStep(string hexMetadata, long idx, out string key, out TimedResponse response)
    {
        key = "";
        response = default;
        byte[] bytes;
        try { bytes = Convert.FromHexString(hexMetadata); }
        catch (FormatException) { return false; }
        return TryParseStep(bytes, idx, out key, out response);
    }

    internal static bool TryParseStep(ReadOnlySpan<byte> metadata, long idx, out string key, out TimedResponse response)
    {
        key = "";
        response = default;
        ReadOnlySpan<byte> createdSpan = default, finishedSpan = default, usageSpan = default;
        int i = 0;
        while (TryNextField(metadata, ref i, out int number, out int wire, out _, out int start, out int len))
        {
            if (wire != 2) continue;
            if (number == 1 && createdSpan.IsEmpty) createdSpan = metadata.Slice(start, len);
            else if (number == 7 && finishedSpan.IsEmpty) finishedSpan = metadata.Slice(start, len);
            else if (number == 9 && usageSpan.IsEmpty) usageSpan = metadata.Slice(start, len);
            if (!createdSpan.IsEmpty && !finishedSpan.IsEmpty && !usageSpan.IsEmpty) break;
        }
        if (createdSpan.IsEmpty || finishedSpan.IsEmpty || usageSpan.IsEmpty) return false;
        if (ReadTimestamp(createdSpan) is not { } created || ReadTimestamp(finishedSpan) is not { } finished) return false;
        if (finished < created || finished - created > TranscriptSpeed.Longest) return false;

        long input = 0, output = 0, cacheWrite = 0, cacheRead = 0;
        ReadOnlySpan<byte> idSpan = default;
        int u = 0;
        while (TryNextField(usageSpan, ref u, out int number, out int wire, out ulong val, out int start, out int len))
        {
            if (wire == 0)
            {
                long clamped = (long)Math.Min(val, 1_000_000_000_000UL);
                switch (number)
                {
                    case 2: input = clamped; break;
                    case 3: output = clamped; break;
                    case 4: cacheWrite = clamped; break;
                    case 5: cacheRead = clamped; break;
                }
            }
            else if (wire == 2 && number == 7 && idSpan.IsEmpty) idSpan = usageSpan.Slice(start, len);
        }
        if (output <= 0) return false;

        key = idSpan.IsEmpty ? "idx:" + idx.ToString(CultureInfo.InvariantCulture) : Encoding.UTF8.GetString(idSpan);
        response = new TimedResponse(created, finished, input, cacheWrite, cacheRead, output);
        return true;
    }

    private static DateTimeOffset? CreatedAt(ReadOnlySpan<byte> metadata)
    {
        int i = 0;
        while (TryNextField(metadata, ref i, out int number, out int wire, out _, out int start, out int len))
            if (number == 1 && wire == 2) return ReadTimestamp(metadata.Slice(start, len));
        return null;
    }

    private static DateTimeOffset? ReadTimestamp(ReadOnlySpan<byte> data)
    {
        ulong? seconds = null;
        ulong nanos = 0;
        int i = 0;
        while (TryNextField(data, ref i, out int number, out int wire, out ulong val, out _, out _))
        {
            if (wire != 0) continue;
            if (number == 1 && seconds is null) seconds = val;
            else if (number == 2) nanos = val;
        }
        if (seconds is not { } sec || sec > 253_402_300_799UL || nanos >= 1_000_000_000UL) return null;
        try { return DateTimeOffset.FromUnixTimeSeconds((long)sec).AddTicks((long)(nanos / 100)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static bool TryNextField(ReadOnlySpan<byte> data, ref int i, out int number, out int wire, out ulong varint, out int byteStart, out int byteLen)
    {
        number = 0; wire = 0; varint = 0; byteStart = 0; byteLen = 0;
        if (i >= data.Length || !TryVarint(data, ref i, out ulong key)) return false;
        number = (int)(key >> 3); wire = (int)(key & 7);
        switch (wire)
        {
            case 0: return TryVarint(data, ref i, out varint);
            case 1: if (data.Length - i < 8) return false; i += 8; return true;
            case 2:
                if (!TryVarint(data, ref i, out ulong size) || size > (ulong)(data.Length - i)) return false;
                byteStart = i; byteLen = (int)size; i += byteLen; return true;
            case 5: if (data.Length - i < 4) return false; i += 4; return true;
            default: return false;
        }
    }

    private static bool TryVarint(ReadOnlySpan<byte> data, ref int i, out ulong value)
    {
        value = 0;
        for (int shift = 0; shift < 64 && i < data.Length; shift += 7)
        {
            byte b = data[i++];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return true;
        }
        return false;
    }
}
