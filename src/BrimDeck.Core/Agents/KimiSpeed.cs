using System.Globalization;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Model output speed for Kimi Code (desktop app, CLI and VS Code extension), read from the session's main agent wire log:
// <KIMI_CODE_HOME or ~/.kimi-code>\sessions\<workspace>\<session>\agents\main\wire.jsonl (KimiSessions.Folder).
// The wire format is Kimi Code's own and promised by nobody; verified on Kimi Code 1.7.0 (2026-12-16):
//   - Hooks report session_id ("session_<uuid>"), which names the session folder.
//   - Subagents write only to their own agents\<subagentId>\wire.jsonl, never to agents\main\wire.jsonl.
//   - Each step writes context.append_loop_event step.begin (time in ms), then usage.record right as the model finishes
//     streaming (before tool execution), then context.append_loop_event step.end with finishReason, usage
//     ({ inputOther, output (thinking included), inputCacheRead, inputCacheCreation }, disjoint), llmFirstTokenLatencyMs and
//     llmStreamDurationMs.
//   - While a tool runs, usage.record.time - step.begin.time matches llmFirstTokenLatencyMs + llmStreamDurationMs within ~10 ms;
//     once step.end arrives, the exact ttft + stream duration replaces the provisional timing and excludes tool execution time.
public static class KimiSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => Find(target.Session, places.Data.KimiHome) is { } file ? TranscriptFeed.Open(file, new KimiLineSpeed()) : null;

    // Finds sessions\<workspace>\<session>\agents\main\wire.jsonl under Kimi Code's home.
    public static string? Find(string session, string kimiHome)
    {
        if (string.IsNullOrEmpty(kimiHome) || session.Length is < 1 or > 128 || !session.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return null;
        string root = KimiSessions.Folder(kimiHome);
        try
        {
            if (!Directory.Exists(root)) return null;
            foreach (var workspace in Directory.EnumerateDirectories(root))
            {
                string direct = Path.Combine(workspace, session, "agents", "main", "wire.jsonl");
                if (AgentSpeedFeeds.IsLocalDrivePath(direct) && File.Exists(direct)) return direct;
                if (!session.StartsWith("session_", StringComparison.Ordinal))
                {
                    string prefixed = Path.Combine(workspace, "session_" + session, "agents", "main", "wire.jsonl");
                    if (AgentSpeedFeeds.IsLocalDrivePath(prefixed) && File.Exists(prefixed)) return prefixed;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }
}

public sealed class KimiLineSpeed : ILineSpeed
{
    private readonly List<(string Key, TimedResponse Response)> _responses = [];
    private readonly Dictionary<string, int> _indexByKey = new(StringComparer.Ordinal);
    private (string StepKey, DateTimeOffset Time)? _stepBegin;
    private DateTimeOffset? _usageTime;

    public void Add(string line)
    {
        if (!line.Contains("\"step.begin\"", StringComparison.Ordinal)
            && !line.Contains("\"step.end\"", StringComparison.Ordinal)
            && !line.Contains("\"usage.record\"", StringComparison.Ordinal)
            && !line.Contains("\"turn.ended\"", StringComparison.Ordinal))
            return;

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            // Ignore any non-main agent record if one ever appears in the stream.
            if (Word(root, "agentId") is { Length: > 0 } agent && !string.Equals(agent, "main", StringComparison.Ordinal)) return;

            string? type = Word(root, "type");
            if (type == "turn.ended") { _stepBegin = null; _usageTime = null; return; }
            if (TimeMs(root, "time") is not { } time) return;

            if (type == "usage.record")
            {
                // "session" marks out-of-turn calls such as compaction.
                if (string.Equals(Word(root, "usageScope"), "session", StringComparison.Ordinal)) return;
                _usageTime = time;
                if (_stepBegin is { } begin && root.TryGetProperty("usage", out var usage) && ReadUsage(usage, out long input, out long cw, out long cr, out long output))
                {
                    if (time >= begin.Time && time - begin.Time <= TranscriptSpeed.Longest)
                        Upsert(begin.StepKey, new TimedResponse(begin.Time, time, input, cw, cr, output)
                            { Model = Word(root, "model") is { } model ? KimiUsage.ModelName(model) : null });
                }
                return;
            }

            if (type != "context.append_loop_event" || !root.TryGetProperty("event", out var ev) || ev.ValueKind != JsonValueKind.Object) return;
            string? evType = Word(ev, "type");
            if (evType == "step.begin")
            {
                string stepKey = StepKey(ev, time);
                _stepBegin = (stepKey, time);
                _usageTime = null;
            }
            else if (evType == "step.end")
            {
                string stepKey = StepKey(ev, _stepBegin?.Time ?? time);
                string finish = Word(ev, "finishReason") ?? "";
                if (finish is "error" or "interrupted")
                {
                    Remove(stepKey);
                    _stepBegin = null;
                    _usageTime = null;
                    return;
                }

                bool matchedBegin = _stepBegin is { } begin && begin.StepKey == stepKey;
                if (ev.TryGetProperty("usage", out var usage) && ReadUsage(usage, out long input, out long cw, out long cr, out long output))
                {
                    DateTimeOffset? start = null, end = null;
                    var latency = Number(ev, "llmFirstTokenLatencyMs");
                    AgentTiming? timing = latency is >= 0 && latency <= TranscriptSpeed.Longest.TotalMilliseconds ? new(latency.Value, null) : null;
                    if (latency is { } ttft && ttft >= 0
                        && Number(ev, "llmStreamDurationMs") is { } stream && stream >= 0
                        && ttft + stream <= TranscriptSpeed.Longest.TotalMilliseconds)
                    {
                        var duration = TimeSpan.FromMilliseconds(ttft + stream);
                        if (duration <= TranscriptSpeed.Longest)
                        {
                            if (stream > 0) timing = new AgentTiming(ttft, stream);
                            if (matchedBegin) { start = _stepBegin!.Value.Time; end = start.Value + duration; }
                            else if (_usageTime is { } uTime) { end = uTime; start = end.Value - duration; }
                            else { end = time; start = end.Value - duration; }
                        }
                    }
                    else if (matchedBegin && _usageTime is { } uTime && uTime >= _stepBegin!.Value.Time && uTime - _stepBegin!.Value.Time <= TranscriptSpeed.Longest)
                    {
                        start = _stepBegin!.Value.Time;
                        end = uTime;
                    }

                    if (start is { } s && end is { } e && e >= s && e - s <= TranscriptSpeed.Longest)
                        Upsert(stepKey, new TimedResponse(s, e, input, cw, cr, output) { Timing = timing });
                }
                _stepBegin = null;
                _usageTime = null;
            }
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed()
    {
        foreach (var item in _responses) yield return item.Response;
    }

    private void Upsert(string key, TimedResponse response)
    {
        if (_indexByKey.TryGetValue(key, out int idx))
        {
            _responses[idx] = (key, response with { Model = response.Model ?? _responses[idx].Response.Model });
            return;
        }
        _indexByKey[key] = _responses.Count;
        _responses.Add((key, response));
        if (_responses.Count > TranscriptSpeed.Kept)
        {
            int drop = _responses.Count - TranscriptSpeed.Kept;
            _responses.RemoveRange(0, drop);
            _indexByKey.Clear();
            for (int i = 0; i < _responses.Count; i++) _indexByKey[_responses[i].Key] = i;
        }
    }

    private void Remove(string key)
    {
        if (!_indexByKey.Remove(key, out int idx)) return;
        _responses.RemoveAt(idx);
        for (int i = idx; i < _responses.Count; i++) _indexByKey[_responses[i].Key] = i;
    }

    private static string StepKey(JsonElement ev, DateTimeOffset fallbackTime)
    {
        string? turn = IdText(ev, "turnId");
        string? step = IdText(ev, "step");
        if (turn is not null && step is not null) return turn + ":" + step;
        return Word(ev, "uuid") ?? fallbackTime.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
    }

    private static bool ReadUsage(JsonElement usage, out long input, out long cw, out long cr, out long output)
    {
        input = cw = cr = output = 0;
        if (usage.ValueKind != JsonValueKind.Object) return false;
        input = Tokens(usage, "inputOther");
        cw = Tokens(usage, "inputCacheCreation");
        cr = Tokens(usage, "inputCacheRead");
        output = Tokens(usage, "output");
        return output > 0;
    }

    private static DateTimeOffset? TimeMs(JsonElement obj, string name)
    {
        if (Number(obj, name) is not { } ms || ms is < 0 or > 253_402_300_799_999) return null;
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

    private static double? Number(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double d) && double.IsFinite(d) ? d : null;

    private static long Tokens(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n) ? Math.Clamp(n, 0, 1_000_000_000_000) : 0;
}
