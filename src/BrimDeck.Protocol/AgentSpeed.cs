using System.Globalization;
using System.Text.Json;

namespace BrimDeck.Protocol;

// How fast the model wrote in a turn: the output tokens of the turn's model responses over the time the model spent on them, each
// from its request to the end of its response (the wait for the first token included). The time between responses, while tools
// run or the session waits for the user, is not in it. Thinking tokens are part of the output (Claude Code writes no thinking
// text, yet counts it in output_tokens; Codex too). The input of those responses is kept beside, split as the token statistics
// split it (LogReader): new input, written to the cache, read from the cache. A speed a sender reported (NoticeTurnSpeed) may
// leave out the input and the count of responses: they are null then, and shown nowhere.
public sealed record AgentSpeed(long? Input, long? CacheWrite, long? CacheRead, long Output, long Millis, int? Responses)
{
    public string? Model { get; init; }
    public decimal? CostUsd { get; init; }
    public double PerSecond => Millis > 0 ? Output * 1000.0 / Millis : 0;

    // "6.4 tok/s" under 10, "95 tok/s", "1,240 tok/s".
    public string Text => Rate(PerSecond);

    public static string Rate(double perSecond)
        => (perSecond < 9.95 ? perSecond.ToString("0.0", CultureInfo.InvariantCulture) : Math.Round(perSecond).ToString("#,0", CultureInfo.InvariantCulture)) + " tok/s";

    // As a report carries it (NoticeMessage.TurnSpeed).
    public NoticeTurnSpeed ToWire() => new() { Output = Output, Ms = Millis, Responses = Responses, Input = Input, CacheWrite = CacheWrite, CacheRead = CacheRead, Model = Model, CostUsd = CostUsd };

    // A reported speed (checked by NoticeProtocol.Validate). Its time is at least TranscriptSpeed.Shortest for each response, as a
    // speed read from a transcript is, so that a few tokens said to be written at once give no absurd speed.
    public static AgentSpeed FromWire(NoticeTurnSpeed wire)
    {
        long floor = (long)TranscriptSpeed.Shortest.TotalMilliseconds * (wire.Responses ?? 1);
        return new(wire.Input, wire.CacheWrite, wire.CacheRead, wire.Output, Math.Max(wire.Ms, floor), wire.Responses)
            { Model = wire.Model, CostUsd = wire.CostUsd };
    }
}

// One model response a transcript timed: when it was requested, when it ended, and what it wrote.
public readonly record struct TimedResponse(DateTimeOffset Start, DateTimeOffset End, long Input, long CacheWrite, long CacheRead, long Output)
{
    public string? Model { get; init; }
    public decimal? ReportedCostUsd { get; init; }
    public long CacheWriteHour { get; init; }
    public bool Fast { get; init; }
}

// The model responses of one transcript, as its lines are read in order. The forms are the tools' own and promised by nobody:
// a line that cannot be read times nothing, and a response with no known request time counts in no speed.
//
// - Claude Code writes {"type":"api-request","timestamp":…} as it sends each request, then its response as "assistant" lines,
//   one per content block, each with the message's id, its usage so far and its stop_reason once it ended. A response ends with
//   the last of its lines. Where no api-request line comes (older versions), a "user" line (the prompt, a tool's result) starts
//   the next request.
// - Codex starts a request with the input it sends (a user message, a tool's output: task_started, user_message, a response_item
//   ending in "_output" or a message from the user, developer or system) and ends it with a token_usage_record carrying the
//   response's usage; the output lines between them (reasoning, calls, the assistant's message) are its response. Older versions
//   write the usage only in event_msg token_count lines (last_token_usage beside the running total).
public sealed class TranscriptSpeed(TranscriptSpeed.Form form) : ILineSpeed
{
    public enum Form { Claude, Codex }

    // Responses kept, the oldest dropped first: far more than a turn has.
    public const int Kept = 4000;
    // A response timed longer than this is no response's real time (a request whose start was missed); one timed shorter counts
    // as this long, so that a few tokens written at once give no absurd speed.
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(15), Shortest = TimeSpan.FromMilliseconds(500);

    private sealed class Response
    {
        public required string Key;
        public DateTimeOffset? Start;
        public DateTimeOffset End;
        public long Input, CacheWrite, CacheRead, Output;
        public bool Final;
        public string? Model;
        public long CacheWriteHour;
        public bool Fast;
    }

    private readonly List<Response> _responses = [];
    private readonly Dictionary<string, Response> _byKey = new(StringComparer.Ordinal);
    private DateTimeOffset? _pending;
    // Claude: the request's start came from its api-request line, which a later user line does not move.
    private bool _precise;
    // Codex: output of the current response has been written; a usage record without a token_usage_record before (older versions).
    private bool _streaming, _modern;
    private string _lastTotal = "";
    private string? _codexModel;
    private bool _fast;

    private static readonly string[] ClaudeMarks = ["\"type\":\"assistant\"", "\"type\":\"api-request\"", "\"type\":\"user\""];
    private static readonly string[] CodexMarks = ["\"type\":\"token_usage_record\"", "\"type\":\"event_msg\"", "\"type\":\"response_item\"", "\"type\":\"turn_context\""];

    public int Count => _responses.Count;

    // Takes the transcript's next line.
    public void Add(string line)
    {
        bool marked = false;
        foreach (var mark in form == Form.Claude ? ClaudeMarks : CodexMarks)
            if (line.Contains(mark, StringComparison.Ordinal)) { marked = true; break; }
        if (!marked) return;
        try
        {
            using var record = JsonDocument.Parse(line);
            var root = record.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Time(root) is not { } time) return;
            if (form == Form.Claude) Claude(root, time); else Codex(root, time);
        }
        catch (JsonException) { }
    }

    private void Claude(JsonElement root, DateTimeOffset time)
    {
        // A sub-agent's lines in its parent's transcript (older versions): its responses are its own, not the session's.
        if (root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) return;
        switch (Word(root, "type"))
        {
            case "api-request":
                _pending = time; _precise = true;
                break;
            case "user":
                if (Interrupted(root)) { _pending = null; _precise = false; }
                else if (!_precise) _pending = time;
                break;
            case "assistant":
                if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object || Word(message, "model") == "<synthetic>") return;
                string key = Word(message, "id") ?? Word(root, "requestId") ?? Word(root, "uuid") ?? "";
                if (key.Length == 0) return;
                if (!_byKey.TryGetValue(key, out var response))
                {
                    response = Keep(new Response { Key = key, Start = _pending, End = time });
                    _pending = null; _precise = false;
                }
                if (time > response.End) response.End = time;
                response.Model = Word(message, "model") ?? response.Model;
                if (message.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
                {
                    response.Fast |= Word(usage, "speed") == "fast";
                    if (usage.TryGetProperty("cache_creation", out var cache) && cache.ValueKind == JsonValueKind.Object)
                        response.CacheWriteHour = Math.Max(response.CacheWriteHour, Tokens(cache, "ephemeral_1h_input_tokens"));
                    response.Input = Math.Max(response.Input, Tokens(usage, "input_tokens"));
                    response.CacheWrite = Math.Max(response.CacheWrite, Tokens(usage, "cache_creation_input_tokens"));
                    response.CacheRead = Math.Max(response.CacheRead, Tokens(usage, "cache_read_input_tokens"));
                    response.Output = Math.Max(response.Output, Tokens(usage, "output_tokens"));
                }
                if (message.TryGetProperty("stop_reason", out var stop) && stop.ValueKind == JsonValueKind.String) response.Final = true;
                break;
        }
    }

    private static bool Interrupted(JsonElement root)
    {
        if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var content)) return false;
        if (content.ValueKind == JsonValueKind.String) return content.GetString()!.StartsWith(AgentTranscripts.InterruptMark, StringComparison.Ordinal);
        if (content.ValueKind != JsonValueKind.Array) return false;
        foreach (var part in content.EnumerateArray())
            if (Word(part, "type") == "text" && Word(part, "text") is { } text && text.StartsWith(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) return true;
        return false;
    }

    private void Codex(JsonElement root, DateTimeOffset time)
    {
        string? type = Word(root, "type");
        var payload = root.TryGetProperty("payload", out var p) && p.ValueKind == JsonValueKind.Object ? p : default;
        string kind = payload.ValueKind == JsonValueKind.Object ? Word(payload, "type") ?? "" : "";
        if (type == "turn_context") { _codexModel = Word(payload, "model"); return; }
        if (kind == "thread_settings_applied" && payload.TryGetProperty("thread_settings", out var settings))
            _fast = Word(settings, "service_tier") is "priority" or "fast";
        if (type == "token_usage_record")
        {
            _modern = true;
            if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                string key = Word(payload, "response_id") ?? "codex:" + time.UtcTicks.ToString(CultureInfo.InvariantCulture);
                Ended(key, time, usage, Word(payload, "model"));
            }
            return;
        }
        if (type == "event_msg")
        {
            if (kind is "task_started" or "user_message") { if (!_streaming) _pending = time; }
            else if (kind is "task_complete" or "turn_aborted") { _pending = null; _streaming = false; }
            else if (kind == "token_count")
            {
                // With usage records, a count without one means the response ended unrecorded.
                if (_modern) { if (_streaming) { _streaming = false; _pending = time; } return; }
                if (!payload.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) return;
                string total = info.TryGetProperty("total_token_usage", out var running) && running.ValueKind == JsonValueKind.Object ? running.GetRawText() : "";
                if (total.Length > 0 && total == _lastTotal) return;
                _lastTotal = total;
                if (!info.TryGetProperty("last_token_usage", out var last) || last.ValueKind != JsonValueKind.Object) return;
                Ended("codex-legacy:" + time.UtcTicks.ToString(CultureInfo.InvariantCulture) + ":" + total, time, last);
            }
            return;
        }
        if (type != "response_item") return;
        string role = Word(payload, "role") ?? "";
        bool input = kind.EndsWith("_output", StringComparison.Ordinal) || kind == "message" && role is "user" or "developer" or "system";
        bool output = kind == "reasoning" || kind.EndsWith("_call", StringComparison.Ordinal) || kind == "message" && role == "assistant";
        if (input && !_streaming) _pending = time;
        else if (output) _streaming = true;
    }

    // Codex's input_tokens holds the cached part (cached_input_tokens); the cache writes are counted apart.
    private void Ended(string key, DateTimeOffset time, JsonElement usage, string? model = null)
    {
        long input = Tokens(usage, "input_tokens"), cached = Math.Min(input, Tokens(usage, "cached_input_tokens"));
        if (!_byKey.ContainsKey(key))
            Keep(new Response { Key = key, Start = _pending, End = time, Input = input - cached, CacheWrite = Tokens(usage, "cache_write_input_tokens"), CacheRead = cached, Output = Tokens(usage, "output_tokens"), Final = true, Model = model ?? _codexModel, Fast = _fast });
        _pending = time; _streaming = false;
    }

    private Response Keep(Response response)
    {
        _responses.Add(response);
        _byKey[response.Key] = response;
        if (_responses.Count > Kept)
        {
            foreach (var old in _responses.Take(_responses.Count - Kept)) _byKey.Remove(old.Key);
            _responses.RemoveRange(0, _responses.Count - Kept);
        }
        return response;
    }

    // The responses that ended with a known request time and a believable length.
    public IEnumerable<TimedResponse> Timed()
    {
        foreach (var r in _responses)
            if (r.Final && r.Start is { } start && r.End >= start && r.End - start <= Longest)
                yield return new TimedResponse(start, r.End, r.Input, r.CacheWrite, r.CacheRead, r.Output)
                    { Model = r.Model, CacheWriteHour = Math.Min(r.CacheWrite, r.CacheWriteHour), Fast = r.Fast };
    }

    // How long before a turn's start its responses may have been requested (its prompt's hook is heard just after the tool may
    // have sent the request), and how long after its end they may still end (the tool may write the last of its last response
    // just after the hook that told the turn finished).
    public static readonly TimeSpan TurnLead = TimeSpan.FromSeconds(30), TurnSettle = TimeSpan.FromSeconds(15);

    // The speed of a turn that started at `started` and ended at `ended` (null while it runs), the turn before it having ended at
    // `before`: its responses requested from TurnLead before it started, ended after `before` and by TurnSettle after it ended.
    // BrimDeck (AgentSpeedWatch) and the WSL agent (WslSpeedWatcher) both time a turn so.
    public static AgentSpeed? ForTurn(IEnumerable<TimedResponse> timed, DateTimeOffset started, DateTimeOffset? ended, DateTimeOffset? before, DateTimeOffset now)
        => Of(InTurn(timed, started, ended, before, now));

    public static IEnumerable<TimedResponse> InTurn(IEnumerable<TimedResponse> timed, DateTimeOffset started, DateTimeOffset? ended, DateTimeOffset? before, DateTimeOffset now)
        => InRange(timed, started - TurnLead, ended is { } end ? end + TurnSettle : now + TimeSpan.FromMinutes(1), before);

    // The speed of the responses requested from `from` on and ended by `to`, and after `after` (the end of the turn before): null
    // when there is none.
    public AgentSpeed? Between(DateTimeOffset from, DateTimeOffset to, DateTimeOffset? after = null) => Between(Timed(), from, to, after);

    public static AgentSpeed? Between(IEnumerable<TimedResponse> timed, DateTimeOffset from, DateTimeOffset to, DateTimeOffset? after = null)
        => Of(InRange(timed, from, to, after));

    private static IEnumerable<TimedResponse> InRange(IEnumerable<TimedResponse> timed, DateTimeOffset from, DateTimeOffset to, DateTimeOffset? after)
        => timed.Where(r => r.Start >= from && r.End <= to && r.End >= r.Start && r.End - r.Start <= Longest && (after is null || r.End > after));

    public static AgentSpeed? Of(IEnumerable<TimedResponse> responses)
    {
        long input = 0, write = 0, read = 0, output = 0, millis = 0;
        int count = 0;
        foreach (var r in responses)
        {
            input += r.Input; write += r.CacheWrite; read += r.CacheRead; output += r.Output; count++;
            millis += (long)Math.Max(Shortest.TotalMilliseconds, (r.End - r.Start).TotalMilliseconds);
        }
        return count > 0 ? new AgentSpeed(input, write, read, output, millis, count) : null;
    }

    private static DateTimeOffset? Time(JsonElement root)
        => Word(root, "timestamp") is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;

    private static string? Word(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Tokens(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? Math.Clamp(n, 0, 1_000_000_000_000) : 0;
}

// Where Codex keeps a session's transcript: %CODEX_HOME% (else ~/.codex)\sessions\<yyyy>\<MM>\<dd>\rollout-<time>-<id>.jsonl, in
// the folder of the day it began (local time), named with the session's id, which its hooks give (checked on this PC, 2026-12-16).
public static class CodexRollouts
{
    // Days looked back through for a session's file.
    public const int Days = 7;

    public static string? Find(string session, DateTime today, string? home = null)
    {
        // An id is letters, digits and dashes: nothing that could widen the search.
        if (session.Length is < 8 or > 64 || !session.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return null;
        home ??= Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } set ? set
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        string root = Path.Combine(home, "sessions");
        for (int back = 0; back < Days; back++)
        {
            var day = today.Date.AddDays(-back);
            string folder = Path.Combine(root, day.ToString("yyyy", CultureInfo.InvariantCulture), day.ToString("MM", CultureInfo.InvariantCulture), day.ToString("dd", CultureInfo.InvariantCulture));
            try
            {
                if (!Directory.Exists(folder)) continue;
                if (Directory.EnumerateFiles(folder, "rollout-*-" + session + ".jsonl").FirstOrDefault() is { } file) return file;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }
}
