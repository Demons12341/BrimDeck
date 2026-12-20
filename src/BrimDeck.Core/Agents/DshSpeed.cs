using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ZstdSharp;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Model output speed for DeepSeek Harness (desktop app, local web app and headless CLI), read from
// <DSH_HOME or ~/.dsh>\sessions\<project>\<session>\session.v<N>.jsonl.zstd (or .jsonl when compression is off, DshSessions.Folder).
// The session format is DeepSeek Harness's own and promised by nobody; verified on DeepSeek Harness 0.2.2-rc.5 (2026-12-16):
//   - DshPlugin reports session.id ("session-<uuid>"), which names the session folder.
//   - Subagents write to their own session folders with header origin "subagent" and are excluded from the main session.
//   - Each model call writes step/start ({ time (ms), data: { turn, step } }) right before the request, then assistant/message
//     ({ time (ms), data: { turn, step, message: { id }, usage: { inputTokens, outputTokens, cacheReadTokens, cacheWriteTokens } } })
//     as streaming finishes, before tool/call and tool/result. inputTokens excludes cached reads; outputTokens includes reasoning.
public static partial class DshSpeed
{
    [GeneratedRegex(@"^session(?:\.v(\d+))?\.jsonl(\.zstd)?$", RegexOptions.CultureInvariant)]
    private static partial Regex GenerationRegex();

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (Find(target.Session, places.Data.DshHome) is not { } file) return null;
        var lead = TimeSpan.FromMinutes(5);
        var cutoff = target.TurnStarted > DateTimeOffset.MinValue + lead ? target.TurnStarted - lead : DateTimeOffset.MinValue;
        return file.EndsWith(".zstd", StringComparison.OrdinalIgnoreCase)
            ? new DshZstdFeed(file, cutoff)
            : TranscriptFeed.Open(file, new DshLineSpeed());
    }

    // Finds the highest-version session file for session id under DeepSeek Harness's sessions folder.
    public static string? Find(string session, string dshHome)
    {
        if (string.IsNullOrEmpty(dshHome) || !SessionIds.IsSafe(session))
            return null;
        string root = DshSessions.Folder(dshHome);
        try
        {
            if (!Directory.Exists(root)) return null;
            foreach (var project in Directory.EnumerateDirectories(root))
            {
                string folder = Path.Combine(project, session);
                if (!Directory.Exists(folder)) continue;
                string? best = null;
                int bestVersion = -1;
                DateTime bestTime = DateTime.MinValue;
                foreach (var file in Directory.EnumerateFiles(folder, "session*.jsonl*"))
                {
                    var match = GenerationRegex().Match(Path.GetFileName(file));
                    if (!match.Success || !AgentSpeedFeeds.IsLocalDrivePath(file)) continue;
                    int version = match.Groups[1].Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (best is null || version > bestVersion || (version == bestVersion && written > bestTime))
                    {
                        best = file; bestVersion = version; bestTime = written;
                    }
                }
                if (best is not null) return best;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }
}

public sealed class DshLineSpeed : ILineSpeed
{
    private readonly List<(string Key, TimedResponse Response)> _responses = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _stepStarts = new(StringComparer.Ordinal);
    private bool _subagent;

    public void Add(string line)
    {
        if (_subagent) return;
        if (!line.Contains("\"step/start\"", StringComparison.Ordinal)
            && !line.Contains("\"assistant/message\"", StringComparison.Ordinal)
            && !line.Contains("\"turn/end\"", StringComparison.Ordinal)
            && !line.Contains("\"type\":\"session\"", StringComparison.Ordinal)
            && !line.Contains("\"type\": \"session\"", StringComparison.Ordinal))
            return;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            string? type = Word(root, "type");
            var data = root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object ? d : default;

            if (type == "session")
            {
                if (string.Equals(Word(root, "origin"), "subagent", StringComparison.Ordinal)
                    || string.Equals(Word(data, "origin"), "subagent", StringComparison.Ordinal))
                {
                    _subagent = true;
                    _responses.Clear();
                    _seen.Clear();
                    _stepStarts.Clear();
                }
                return;
            }
            if (type == "turn/end") { _stepStarts.Clear(); return; }
            if (TimeMs(root, "time") is not { } time) return;

            if (type == "step/start")
            {
                if (StepKey(data) is { } key)
                {
                    if (_stepStarts.Count > 256) _stepStarts.Clear();
                    _stepStarts[key] = time;
                }
                return;
            }

            if (type != "assistant/message" || data.ValueKind != JsonValueKind.Object) return;
            if (!data.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;
            if (StepKey(data) is not { } stepKey || !_stepStarts.TryGetValue(stepKey, out var start)) return;
            if (time < start || time - start > TranscriptSpeed.Longest) return;

            long output = Tokens(usage, "outputTokens");
            if (output <= 0) return;
            long input = Tokens(usage, "inputTokens");
            long cr = Tokens(usage, "cacheReadTokens");
            long cw = Tokens(usage, "cacheWriteTokens");

            string id = data.TryGetProperty("message", out var msg) && Word(msg, "id") is { Length: > 0 } msgId
                ? msgId
                : stepKey + ":" + (IdText(root, "seq") ?? time.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
            if (!_seen.Add(id)) return;

            // block-start is a header. The first reasoning, text or tool delta has its
            // own time0, followed by the intervals between successive deltas.
            AgentTiming? timing = null;
            if (data.Get("stream") is { ValueKind: JsonValueKind.Array } stream)
                foreach (var part in stream.EnumerateArray())
                {
                    if (Word(part, "type") is not ("reasoning-chunks" or "text-chunks" or "tool-call-chunks")) continue;
                    if (TimeMs(part, "time0") is { } first)
                        timing = AgentTiming.From((first - start).TotalMilliseconds, (time - start).TotalMilliseconds);
                    break;
                }
            _responses.Add((id, new TimedResponse(start, time, input, cw, cr, output)
                { Model = msg.Get("source").Get("model").Text(), Timing = timing }));
            if (_responses.Count > TranscriptSpeed.Kept)
            {
                int drop = _responses.Count - TranscriptSpeed.Kept;
                for (int i = 0; i < drop; i++) _seen.Remove(_responses[i].Key);
                _responses.RemoveRange(0, drop);
            }
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed()
    {
        if (_subagent) yield break;
        foreach (var item in _responses) yield return item.Response;
    }

    private static string? StepKey(JsonElement data)
    {
        string? turn = IdText(data, "turn");
        string? step = IdText(data, "step");
        return turn is not null && step is not null ? turn + ":" + step : null;
    }

    private static DateTimeOffset? TimeMs(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double ms)
            || !double.IsFinite(ms) || ms is < 0 or > 253_402_300_799_999)
            return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds((long)ms); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static string? Word(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? IdText(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString()
            : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;
    }

    private static long Tokens(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? Math.Clamp(n, 0, 1_000_000_000_000) : 0;
}

// Incrementally reads newly appended complete Zstandard frames from a DeepSeek Harness .jsonl.zstd session file.
// On first read, skips historical frames earlier than cutoff (after checking frame 0's session header for subagent origin).
public sealed class DshZstdFeed(string file, DateTimeOffset cutoff) : ISpeedFeed
{
    private const int MaxLine = 1 << 20;
    private const int MaxReadBytes = 32 << 20;

    private DshLineSpeed _speed = new();
    private long _offset, _length;
    private DateTime _modified;
    private bool _hasStamp;
    private byte[] _pending = [];
    private bool _skipping;
    // Not read yet: history before cutoff is skipped on this read.
    private bool _first = true;

    public string Source { get; } = file;

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        try
        {
            var info = new FileInfo(Source);
            if (!info.Exists) return _speed.Timed();
            if (_hasStamp && info.Length == _length && info.LastWriteTimeUtc == _modified) return _speed.Timed();
            if (info.Length < _offset)
            {
                _offset = 0;
                _pending = [];
                _skipping = false;
                _first = true;
                _speed = new DshLineSpeed();
            }

            using var stream = SharedFile.Open(Source);
            if (_first && stream.Length > MaxReadBytes) SkipToTail(stream);
            long unread = Math.Max(0, stream.Length - _offset);
            if (unread > 0 && unread <= MaxReadBytes)
            {
                stream.Seek(_offset, SeekOrigin.Begin);
                var tail = new byte[unread];
                int read = 0;
                while (read < tail.Length && stream.Read(tail, read, tail.Length - read) is > 0 and var n) read += n;
                if (read < tail.Length) Array.Resize(ref tail, read);

                var frames = Frames(tail);
                if (frames.Count > 0)
                {
                    int complete = frames[^1].Start + frames[^1].Length;
                    if (_first)
                    {
                        // Always inspect frame 0 so the session header's origin ("subagent") is seen even when skipping history.
                        int startFrame = FirstFrameFrom(tail, frames, cutoff);
                        if (startFrame > 0 && _offset == 0) DecompressRange(tail, frames[0].Start, frames[0].Length);
                        int from = frames[startFrame].Start;
                        DecompressRange(tail, from, complete - from);
                    }
                    else
                    {
                        DecompressRange(tail, 0, complete);
                    }
                    _offset += complete;
                    _first = false;
                }
            }
            _length = info.Length;
            _modified = info.LastWriteTimeUtc;
            _hasStamp = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ZstdException or ArgumentException) { }
        return _speed.Timed();
    }

    // A session already past the read limit when first seen: whole frames are stepped over, unread, until what is left fits
    // (frame 0 is still read for its header). Without this the file was never read, as it only grows.
    private void SkipToTail(Stream stream)
    {
        var chunk = new byte[MaxReadBytes];
        bool header = true;
        while (stream.Length - _offset > MaxReadBytes)
        {
            stream.Seek(_offset, SeekOrigin.Begin);
            int read = 0;
            while (read < chunk.Length && stream.Read(chunk, read, chunk.Length - read) is > 0 and var n) read += n;
            var frames = Frames(chunk.AsSpan(0, read));
            if (frames.Count == 0) return;
            if (header) { DecompressRange(chunk, frames[0].Start, frames[0].Length); header = false; }
            long need = stream.Length - MaxReadBytes - _offset;
            int skip = 0;
            foreach (var frame in frames) { if (skip >= need) break; skip = frame.Start + frame.Length; }
            _offset += skip;
        }
    }

    private void DecompressRange(byte[] data, int start, int length)
    {
        using var decoder = new DecompressionStream(new MemoryStream(data, start, length));
        var buffer = new byte[Math.Min(MaxLine, Math.Max(64 << 10, _pending.Length * 2))];
        _pending.CopyTo(buffer, 0);
        int filled = _pending.Length, n;
        while ((n = decoder.Read(buffer, filled, buffer.Length - filled)) > 0)
        {
            filled += n;
            int lineStart = 0, newline;
            while ((newline = Array.IndexOf(buffer, (byte)'\n', lineStart, filled - lineStart)) >= 0)
            {
                if (_skipping) _skipping = false;
                else
                {
                    int len = newline - lineStart;
                    if (len > 0 && buffer[lineStart + len - 1] == (byte)'\r') len--;
                    if (len > 0) _speed.Add(Encoding.UTF8.GetString(buffer, lineStart, len));
                }
                lineStart = newline + 1;
            }
            Buffer.BlockCopy(buffer, lineStart, buffer, 0, filled - lineStart);
            filled -= lineStart;
            if (filled < buffer.Length) continue;
            if (buffer.Length < MaxLine) Array.Resize(ref buffer, (int)Math.Min(MaxLine, buffer.Length * 2L));
            else { _skipping = true; filled = 0; }
        }
        _pending = filled > 0 ? buffer[..filled] : [];
    }

    private static List<(int Start, int Length)> Frames(ReadOnlySpan<byte> data)
    {
        var frames = new List<(int Start, int Length)>();
        int position = 0;
        while (FrameLength(data[position..]) is > 0 and var length) { frames.Add((position, length)); position += length; }
        return frames;
    }

    private static int FirstFrameFrom(byte[] data, List<(int Start, int Length)> frames, DateTimeOffset cutoff)
    {
        int low = 0, high = frames.Count - 1, found = 0;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (FirstTime(data, frames[mid]) is { } time && time >= cutoff) high = mid - 1;
            else { found = mid; low = mid + 1; }
        }
        return found;
    }

    private static DateTimeOffset? FirstTime(byte[] data, (int Start, int Length) frame)
    {
        using var decoder = new DecompressionStream(new MemoryStream(data, frame.Start, frame.Length));
        using var line = new MemoryStream();
        int b;
        while ((b = decoder.ReadByte()) is >= 0 and not '\n')
        {
            if (line.Length >= MaxLine) return DateTimeOffset.MaxValue;
            line.WriteByte((byte)b);
        }
        try
        {
            using var doc = JsonDocument.Parse(line.ToArray());
            var root = doc.RootElement;
            if (root.Get("type").Text() == "session") return null;
            return root.Get("time").Date();
        }
        catch (JsonException) { return null; }
    }

    // Complete Zstandard frame length from RFC 8878 section 3.1 headers without decompressing.
    private static int FrameLength(ReadOnlySpan<byte> data)
    {
        if (data.Length < 8) return 0;
        uint magic = BitConverter.ToUInt32(data);
        if ((magic & 0xFFFFFFF0) == 0x184D2A50)
        {
            long skippable = 8L + BitConverter.ToUInt32(data[4..]);
            return skippable <= data.Length ? (int)skippable : 0;
        }
        if (magic != 0xFD2FB528) throw new InvalidDataException();
        byte descriptor = data[4];
        int contentSizeFlag = descriptor >> 6, dictionaryFlag = descriptor & 3;
        bool singleSegment = (descriptor & 0x20) != 0, checksum = (descriptor & 0x04) != 0;
        int position = 5 + (singleSegment ? 0 : 1)
            + dictionaryFlag switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 }
            + contentSizeFlag switch { 0 => singleSegment ? 1 : 0, 1 => 2, 2 => 4, _ => 8 };
        while (true)
        {
            if (position + 3 > data.Length) return 0;
            int header = data[position] | data[position + 1] << 8 | data[position + 2] << 16;
            bool last = (header & 1) != 0;
            int type = header >> 1 & 3, size = header >> 3;
            if (type == 3) throw new InvalidDataException();
            position += 3 + (type == 1 ? 1 : size);
            if (position > data.Length) return 0;
            if (last) break;
        }
        position += checksum ? 4 : 0;
        return position <= data.Length ? position : 0;
    }
}
