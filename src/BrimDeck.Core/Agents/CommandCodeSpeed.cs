using System.Globalization;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads model response speed for Command Code transcripts (checked on this PC, 2026-12-16: command-code CLI 1.96.1 and
// Command Code desktop 0.2.5).
//
// The format is Command Code's own and promised by nobody:
// - Both the CLI and desktop app write %USERPROFILE%\.commandcode\projects\<project>\<session>.jsonl (DataLocations.CommandCodeHome;
//   neither offers a variable that moves it). CommandCodeMod reports session_id without transcript_path, so the file is found by id.
// - Each conversation message is {"type":"message","timestamp":<ISO>,"message":{"role":"user"|"assistant","meta":{"source","createdAt",
//   "messageId"}},"usage":{inputTokens,outputTokens,cacheReadTokens,cacheWriteTokens}}.
// - Timing: when a model reply calls tools, Command Code buffers [user, assistant, tool_result] and flushes all three to disk once
//   the tools finish, giving them the same top-level timestamp. message.meta.createdAt holds the real moment the user submitted
//   (source "user") and the model finished responding (source "model", before tools ran); tool_result messages (source "tool") carry
//   no createdAt, so their top-level timestamp marks when tools finished and the next model request began. Error notices written as
//   user messages without meta.source clear the pending start.
// - inputTokens includes cacheReadTokens and cacheWriteTokens (LogReader.ParseCommandCode); outputTokens includes thinking tokens.
// - Sub-agents run inside an Agent tool call without writing their own messages into the parent session file.
public static class CommandCodeSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (TranscriptFeed.Open(target.Transcript, new CommandCodeLineSpeed()) is { } direct) return direct;
        return Find(target.Session, places.Data.CommandCodeHome) is { } file
            ? TranscriptFeed.Open(file, new CommandCodeLineSpeed()) : null;
    }

    // Finds <home>\projects\<project>\<session>.jsonl without wildcards or recursion (never matches *.checkpoints.jsonl).
    public static string? Find(string session, string home)
    {
        if (string.IsNullOrEmpty(home) || !CodeBuddySpeed.IsSafeSessionId(session)) return null;
        string projects = Path.Combine(home, "projects");
        try
        {
            if (!Directory.Exists(projects)) return null;
            string fileName = session + ".jsonl";
            foreach (var project in Directory.EnumerateDirectories(projects))
            {
                string candidate = Path.Combine(project, fileName);
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }
}

public sealed class CommandCodeLineSpeed : ILineSpeed
{
    private readonly List<(string Key, TimedResponse Response)> _responses = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private DateTimeOffset? _pending;

    public int Count => _responses.Count;

    public void Add(string line)
    {
        if (!line.Contains("\"message\"", StringComparison.Ordinal)) return;
        try
        {
            using var record = JsonDocument.Parse(line);
            var root = record.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Word(root, "type") != "message") return;
            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return;

            string? role = Word(message, "role");
            var meta = message.TryGetProperty("meta", out var m) && m.ValueKind == JsonValueKind.Object ? m : default;
            var lineTime = IsoTime(root, "timestamp");

            if (role == "user")
            {
                string? source = Word(meta, "source");
                if (source == "user") _pending = Millis(meta, "createdAt") ?? lineTime;
                else if (source == "tool") _pending = lineTime;
                else _pending = null;
                return;
            }

            if (role != "assistant") return;
            if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) return;

            var start = _pending;
            _pending = null;
            var end = Millis(meta, "createdAt") ?? lineTime;
            if (start is null || end is null || end < start || end.Value - start.Value > TranscriptSpeed.Longest) return;

            string key = Word(meta, "messageId") ?? Word(root, "id") ?? end.Value.UtcTicks.ToString(CultureInfo.InvariantCulture);
            if (!_seen.Add(key)) return;

            long totalIn = Tokens(usage, "inputTokens");
            long cacheRead = Math.Min(totalIn, Tokens(usage, "cacheReadTokens"));
            long cacheWrite = Math.Min(totalIn - cacheRead, Tokens(usage, "cacheWriteTokens"));
            long input = totalIn - cacheRead - cacheWrite;
            long output = Tokens(usage, "outputTokens");

            _responses.Add((key, new TimedResponse(start.Value, end.Value, input, cacheWrite, cacheRead, output)
            {
                Model = Word(root, "model"), CacheWriteHour = Math.Min(cacheWrite, Tokens(usage, "cacheWriteTokens1h")),
                ReportedCostUsd = usage.TryGetProperty("costUsd", out var cost) && cost.ValueKind == JsonValueKind.Number
                    && cost.TryGetDecimal(out decimal value) && value >= 0 ? value : null
            }));
            if (_responses.Count > TranscriptSpeed.Kept)
            {
                int drop = _responses.Count - TranscriptSpeed.Kept;
                for (int i = 0; i < drop; i++) _seen.Remove(_responses[i].Key);
                _responses.RemoveRange(0, drop);
            }
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed() => _responses.Select(entry => entry.Response);

    private static DateTimeOffset? IsoTime(JsonElement element, string name)
        => Word(element, name) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static DateTimeOffset? Millis(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long ms) && ms is > 0 and < 253_402_300_799_999
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;

    private static string? Word(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Tokens(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? Math.Clamp(n, 0, 1_000_000_000_000) : 0;
}
