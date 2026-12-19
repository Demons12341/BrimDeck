using System.Globalization;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads model response speed for CodeBuddy Code transcripts: CodeBuddy CLI, CodeBuddy CN IDE, WorkBuddy and WorkBuddy AI
// (checked on this PC, 2026-12-16: @tencent-ai/codebuddy-code 2.191.3, CodeBuddy CN 1.122.1, WorkBuddy 5.12.1, WorkBuddy AI 5.12.4).
//
// The format is the tools' own and promised by nobody:
// - Each session writes <home>\projects\<project>\<session>.jsonl, where <home> follows WorkBuddyUsage.CodeBuddyConfig or
//   WorkBuddyUsage.ConfigOverride (DataLocations.CodeBuddyHome, WorkBuddyHome, WorkBuddyAiHome).
// - Sub-agents write separate files under <home>\projects\<project>\<session>\subagents\agent-*.jsonl and never appear in the
//   parent session file; lines marked isSidechain are ignored as well.
// - Each model step writes its usage on one line: either {"type":"message","role":"assistant"} or {"type":"function_call"},
//   keyed by providerData.messageId and providerData.stepSeq. rawUsage is OpenAI-style (prompt_tokens includes cached and
//   cache-write tokens; completion_tokens includes reasoning); providerData.usage is used when rawUsage is absent.
// - Timing: newer versions write providerData.rawUsage.model_calls with exact attempt duration_ms (including time_to_first_token_ms).
//   Where model_calls is absent (WorkBuddy AI 5.12.4, older WorkBuddy), providerData.messageId is a UUIDv7 minted right alongside
//   attemptStartedAt, giving the request start within ~60-130 ms without including UserPromptSubmit hook overhead; failing that,
//   the preceding user message or function_call_result timestamp is used.
// - CodeBuddy International IDE (Craft, 1.106.1) stores only per-request cumulative totals in index.json and stream-only
//   elapsedMs (excluding TTFT), so its sessions are not timed here.
public static class CodeBuddySpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (TranscriptFeed.Open(target.Transcript, new CodeBuddyLineSpeed()) is { } direct) return direct;
        string home = target.Harness switch
        {
            "workbuddy" => places.Data.WorkBuddyHome,
            "workbuddy-ai" => places.Data.WorkBuddyAiHome,
            _ => places.Data.CodeBuddyHome
        };
        return Find(target.Session, home) is { } file ? TranscriptFeed.Open(file, new CodeBuddyLineSpeed()) : null;
    }

    // Finds <home>\projects\<project>\<session>.jsonl without recursing into subagents or using wildcards.
    public static string? Find(string session, string home)
    {
        if (string.IsNullOrEmpty(home) || !IsSafeSessionId(session)) return null;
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

    internal static bool IsSafeSessionId(string session)
        => session.Length is >= 8 and <= 64 && session.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

public sealed class CodeBuddyLineSpeed : ILineSpeed
{
    private sealed class Response
    {
        public required string Key;
        public DateTimeOffset? Start;
        public DateTimeOffset End;
        public long Input, CacheWrite, CacheRead, Output;
        public bool ExactDuration;
        public AgentTiming? Timing;
        public string? Model;
    }

    private readonly List<Response> _responses = [];
    private readonly Dictionary<string, Response> _byKey = new(StringComparer.Ordinal);
    private DateTimeOffset? _pending;

    public int Count => _responses.Count;

    public void Add(string line)
    {
        if (!line.Contains("\"message\"", StringComparison.Ordinal) && !line.Contains("\"function_call", StringComparison.Ordinal)) return;
        try
        {
            using var record = JsonDocument.Parse(line);
            var root = record.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Time(root) is not { } time) return;
            if (root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) return;

            string? type = Word(root, "type");
            if (type == "function_call_result") { _pending = time; return; }
            if (type == "message" && Word(root, "role") == "user")
            {
                _pending = Interrupted(root) ? null : time;
                return;
            }
            if (!(type == "message" && Word(root, "role") == "assistant") && type != "function_call") return;

            if (!root.TryGetProperty("providerData", out var data) || data.ValueKind != JsonValueKind.Object) return;
            bool hasRaw = data.TryGetProperty("rawUsage", out var raw) && raw.ValueKind == JsonValueKind.Object;
            bool hasUsage = data.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object;
            if (!hasRaw && !hasUsage) return;

            long totalIn, read, write, output;
            if (hasRaw)
            {
                totalIn = Tokens(raw, "prompt_tokens");
                long detailCached = raw.TryGetProperty("prompt_tokens_details", out var ptd) && ptd.ValueKind == JsonValueKind.Object
                    ? Tokens(ptd, "cached_tokens") : 0;
                read = Math.Max(detailCached, Math.Max(Tokens(raw, "prompt_cache_hit_tokens"), Tokens(raw, "cache_read_input_tokens")));
                write = Math.Max(Tokens(raw, "cache_creation_input_tokens"), Tokens(raw, "prompt_cache_write_tokens"));
                output = Tokens(raw, "completion_tokens");
            }
            else
            {
                totalIn = Tokens(usage, "inputTokens");
                read = 0;
                if (usage.TryGetProperty("inputTokensDetails", out var details) && details.ValueKind == JsonValueKind.Array)
                    foreach (var detail in details.EnumerateArray())
                        if (detail.ValueKind == JsonValueKind.Object) read = Math.Max(read, Tokens(detail, "cached_tokens"));
                write = 0;
                output = Tokens(usage, "outputTokens");
            }
            read = Math.Min(read, totalIn);
            write = Math.Min(write, totalIn - read);
            long input = totalIn - read - write;

            DateTimeOffset? start = null;
            bool exact = false;
            AgentTiming? timing = null;
            if (hasRaw && raw.TryGetProperty("model_calls", out var calls) && calls.ValueKind == JsonValueKind.Array && calls.GetArrayLength() > 0)
            {
                long? durationMs = null;
                foreach (var call in calls.EnumerateArray())
                {
                    if (call.ValueKind != JsonValueKind.Object) continue;
                    string? result = Word(call, "result");
                    if (result is not (null or "success")) continue;
                    if (call.TryGetProperty("duration_ms", out var dur) && dur.ValueKind == JsonValueKind.Number && dur.TryGetDouble(out double ms)
                        && double.IsFinite(ms) && ms > 0 && ms <= TranscriptSpeed.Longest.TotalMilliseconds)
                    {
                        durationMs = (long)Math.Round(ms);
                        timing = AgentTiming.From(call.Get("time_to_first_token_ms").Number(), ms);
                    }
                }
                // model_calls recorded only failed/aborted attempts: do not time it.
                if (durationMs is null) { _pending = null; return; }
                start = time - TimeSpan.FromMilliseconds(durationMs.Value);
                exact = true;
            }

            string messageId = Word(data, "messageId") ?? "";
            if (start is null && TryParseUuid7(messageId) is { } minted && minted <= time && time - minted <= TranscriptSpeed.Longest)
                start = minted;
            if (start is null) start = _pending;
            _pending = null;

            string key = messageId.Length > 0
                ? messageId + ":" + (data.TryGetProperty("stepSeq", out var seq) && seq.ValueKind == JsonValueKind.Number ? seq.GetRawText() : "")
                : Word(root, "id") ?? time.UtcTicks.ToString(CultureInfo.InvariantCulture);

            if (!_byKey.TryGetValue(key, out var response))
                response = Keep(new Response { Key = key, Start = start, End = time, ExactDuration = exact });
            else
            {
                if (!response.ExactDuration && time > response.End) response.End = time;
                if (exact && !response.ExactDuration) { response.Start = start; response.End = time; response.ExactDuration = true; }
                else if (response.Start is null && start is not null) response.Start = start;
            }
            response.Model = Word(data, "model") ?? response.Model;
            response.Timing ??= timing;
            response.Input = Math.Max(response.Input, input);
            response.CacheWrite = Math.Max(response.CacheWrite, write);
            response.CacheRead = Math.Max(response.CacheRead, read);
            response.Output = Math.Max(response.Output, output);
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed()
    {
        foreach (var r in _responses)
            if (r.Start is { } start && r.End >= start && r.End - start <= TranscriptSpeed.Longest)
                yield return new TimedResponse(start, r.End, r.Input, r.CacheWrite, r.CacheRead, r.Output) { Model = r.Model, Timing = r.Timing };
    }

    private Response Keep(Response response)
    {
        _responses.Add(response);
        _byKey[response.Key] = response;
        if (_responses.Count > TranscriptSpeed.Kept)
        {
            foreach (var old in _responses.Take(_responses.Count - TranscriptSpeed.Kept)) _byKey.Remove(old.Key);
            _responses.RemoveRange(0, _responses.Count - TranscriptSpeed.Kept);
        }
        return response;
    }

    // Extracts the Unix millisecond timestamp from a UUIDv7 (32 hex digits, with or without hyphens, version nibble '7').
    internal static DateTimeOffset? TryParseUuid7(string id)
    {
        Span<char> hex = stackalloc char[32];
        int n = 0;
        foreach (char c in id)
        {
            if (c == '-') continue;
            if (n >= 32 || !Uri.IsHexDigit(c)) return null;
            hex[n++] = c;
        }
        if (n != 32 || hex[12] != '7') return null;
        if (!long.TryParse(hex[..12], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long millis)) return null;
        if (millis is < 1_700_000_000_000 or > 253_402_300_799_999) return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds(millis); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static bool Interrupted(JsonElement root)
    {
        if (!root.TryGetProperty("content", out var content)) return false;
        if (content.ValueKind == JsonValueKind.String) return content.GetString()!.StartsWith(AgentTranscripts.InterruptMark, StringComparison.Ordinal);
        if (content.ValueKind != JsonValueKind.Array) return false;
        foreach (var part in content.EnumerateArray())
            if (Word(part, "text") is { } text && text.StartsWith(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) return true;
        return false;
    }

    private static DateTimeOffset? Time(JsonElement root)
    {
        if (!root.TryGetProperty("timestamp", out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long ms) && ms is > 0 and < 253_402_300_799_999)
            try { return DateTimeOffset.FromUnixTimeMilliseconds(ms); } catch (ArgumentOutOfRangeException) { return null; }
        if (value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed;
        return null;
    }

    private static string? Word(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Tokens(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? Math.Clamp(n, 0, 1_000_000_000_000) : 0;
}
