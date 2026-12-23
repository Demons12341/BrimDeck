using System.Globalization;
using System.Text.Json;

namespace BrimDeck.Protocol;

// Pure-JSONL speed parsers and safe path finders shared between Windows (BrimDeck.Core) and Linux WSL (BrimDeck.WslAgent).
// Zero external dependencies so BrimDeck.WslAgent stays a lean self-contained binary across all Linux RIDs.
public static class WslSpeedFeeds
{
    public static bool IsSafeSessionId(string session) => SessionIds.IsSafe(session, 8, 64);

    internal static bool IsSafeFolderId(string session) => SessionIds.IsSafe(session);

    public static string? FindCopilot(string session, string? copilotHome = null, Func<string, bool>? acceptPath = null)
    {
        if (!Guid.TryParseExact(session, "D", out _)) return null;
        string home = ResolveHome(copilotHome, "COPILOT_HOME", ".copilot");
        if (home.Length == 0) return null;
        string file = Path.Combine(home, "session-state", session, "events.jsonl");
        return Accept(file, acceptPath) ? file : null;
    }

    public static string? FindKimi(string session, string? kimiHome = null, Func<string, bool>? acceptPath = null)
    {
        if (!IsSafeFolderId(session)) return null;
        string home = ResolveHome(kimiHome, "KIMI_CODE_HOME", ".kimi-code");
        if (home.Length == 0) return null;
        string root = Path.Combine(home, "sessions");
        try
        {
            if (!Directory.Exists(root)) return null;
            foreach (var workspace in Directory.EnumerateDirectories(root))
            {
                string direct = Path.Combine(workspace, session, "agents", "main", "wire.jsonl");
                if (Accept(direct, acceptPath)) return direct;
                if (!session.StartsWith("session_", StringComparison.Ordinal))
                {
                    string prefixed = Path.Combine(workspace, "session_" + session, "agents", "main", "wire.jsonl");
                    if (Accept(prefixed, acceptPath)) return prefixed;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    public static string? FindProjectJsonl(string session, string home, Func<string, bool>? acceptPath = null)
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
                if (Accept(candidate, acceptPath)) return candidate;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return null;
    }

    public static string? FindQoderCli(string session, string home, Func<string, bool>? acceptPath = null)
    {
        if (string.IsNullOrEmpty(home) || !IsSafeSessionId(session)) return null;
        string projects = Path.Combine(home, "projects");
        string? found = null;
        try
        {
            if (!Directory.Exists(projects)) return null;
            string fileName = session + ".jsonl";
            foreach (var project in Directory.EnumerateDirectories(projects))
            {
                string candidate = Path.Combine(project, fileName);
                if (!Accept(candidate, acceptPath)) continue;
                if (found is not null) return null;
                found = candidate;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        return found;
    }

    public static ISpeedFeed? OpenForWsl(string harness, string session, string? transcript, DateTime today,
        Func<string, bool> acceptPath, Func<string, DateTime, string?> findRollout, Func<string, string?>? env = null, string? userHome = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        userHome ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string Under(string varName, string folder)
        {
            if (env(varName) is { Length: > 0 } set && Path.IsPathFullyQualified(set)) return set;
            return userHome.Length > 0 ? Path.Combine(userHome, folder) : "";
        }

        switch (harness)
        {
            case "claude":
                return transcript is { Length: > 0 } cl && Accept(cl, acceptPath)
                    ? new TranscriptFeed(cl, new TranscriptSpeed(TranscriptSpeed.Form.Claude)) : null;
            case "codex":
                return findRollout(session, today) is { Length: > 0 } cx && Accept(cx, acceptPath)
                    ? new TranscriptFeed(cx, new TranscriptSpeed(TranscriptSpeed.Form.Codex)) : null;
            case "copilot":
                return FindCopilot(session, Under("COPILOT_HOME", ".copilot"), acceptPath) is { } cp
                    ? new TranscriptFeed(cp, new CopilotLineSpeed()) : null;
            case "kimi":
                return FindKimi(session, Under("KIMI_CODE_HOME", ".kimi-code"), acceptPath) is { } km
                    ? new TranscriptFeed(km, new KimiLineSpeed()) : null;
            case "codeagent":
                return CodeAgentFeed.Open(transcript, session, Under("CODEAGENT3_CONFIG_DIR", ".cac"), acceptPath);
            case "codebuddy":
                {
                    string? cb = transcript is { Length: > 0 } t && Accept(t, acceptPath)
                        ? t : FindProjectJsonl(session, Under("CODEBUDDY_CONFIG_DIR", ".codebuddy"), acceptPath);
                    return cb is null ? null : new TranscriptFeed(cb, new CodeBuddyLineSpeed());
                }
            case "commandcode":
                {
                    string? cc = transcript is { Length: > 0 } t && Accept(t, acceptPath)
                        ? t : FindProjectJsonl(session, userHome.Length > 0 ? Path.Combine(userHome, ".commandcode") : "", acceptPath);
                    return cc is null ? null : new TranscriptFeed(cc, new CommandCodeLineSpeed());
                }
            case "qoder":
            case "qoder-cn":
                {
                    string qHome = harness == "qoder-cn" ? Under("QODERCN_CONFIG_DIR", ".qoder-cn") : Under("QODER_CONFIG_DIR", ".qoder");
                    return QoderCliFeed.Open(transcript, session, qHome, acceptPath);
                }
            default:
                return null;
        }
    }

    internal static string ResolveHome(string? explicitHome, string envVar, string defaultFolder)
    {
        if (!string.IsNullOrWhiteSpace(explicitHome)) return explicitHome;
        if (Environment.GetEnvironmentVariable(envVar) is { Length: > 0 } set && Path.IsPathFullyQualified(set)) return set;
        string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return user.Length > 0 ? Path.Combine(user, defaultFolder) : "";
    }

    private static bool Accept(string path, Func<string, bool>? acceptPath)
        => (acceptPath is null || acceptPath(path)) && AgentTranscripts.Length(path) >= 0;

    internal static string NormalizeKimiModel(string model)
    {
        var id = model.Trim();
        id = id[(id.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return id switch
        {
            "k3" or "kimi-k3" => "kimi-k3",
            "k3.1-pro" or "kimi-k3.1-pro" => "kimi-k3.1-pro",
            "k3.1-pro-highspeed" or "kimi-k3.1-pro-highspeed" => "kimi-k3.1-pro-highspeed",
            _ => id
        };
    }

    internal static JsonElement Prop(this JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : default;

    internal static string Str(this JsonElement element)
        => element.ValueKind == JsonValueKind.String ? element.GetString() ?? "" : "";

    internal static string? Word(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    internal static long Tokens(JsonElement element, string name)
        => element.Prop(name).Count();

    internal static long Count(this JsonElement element)
        => (long)Math.Clamp(element.Num() ?? 0, 0, 1_000_000_000_000);

    internal static double? Num(this JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out double d) && double.IsFinite(d)) return d;
        return element.ValueKind == JsonValueKind.String
            && double.TryParse(element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && double.IsFinite(d) ? d : null;
    }

    internal static double? Number(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value.Num() : null;

    // As in the Windows usage reader, timestamps may be ISO strings or Unix seconds/milliseconds.
    internal static DateTimeOffset? Timestamp(this JsonElement element)
    {
        if (element.Num() is { } epoch)
        {
            double ms = epoch > 100_000_000_000 ? epoch : epoch * 1000;
            return ms is >= -62135596800000 and <= 253402300799999 ? DateTimeOffset.FromUnixTimeMilliseconds((long)ms) : null;
        }
        return element.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(element.GetString(), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var time) ? time : null;
    }
}

// GitHub Copilot CLI / VS Code Agent Mode: <COPILOT_HOME|~/.copilot>/session-state/<guid>/events.jsonl.
public sealed class CopilotLineSpeed : ILineSpeed
{
    private readonly Queue<(string Key, TimedResponse Response)> _recent = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    public void Add(string line)
    {
        if (!line.Contains("\"session.usage_record\"", StringComparison.Ordinal)) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.Prop("type").Str() != "session.usage_record" || root.Prop("timestamp").Timestamp() is not { } time) return;
            var u = root.Prop("data").Prop("usage");
            var accounting = u.Prop("accounting");
            string key = u.Prop("serviceRequestId").Str();
            if (key.Length == 0)
            {
                string source = accounting.Prop("sourceSessionId").Str();
                key = source.Length > 0 && accounting.Prop("sequence").Num() is { } seq
                    ? $"{source}:{seq}" : root.Prop("id").Str();
            }
            if (key.Length is 0 or > 256) return;
            long inputTotal = u.Prop("inputTokens").Count(), output = u.Prop("outputTokens").Count();
            long read = u.Prop("cacheReadTokens").Count(), write = u.Prop("cacheWriteTokens").Count();
            if (output <= 0) return;
            if (u.Prop("duration").Num() is not double ms || ms <= 0 || ms > TranscriptSpeed.Longest.TotalMilliseconds
                || time - DateTimeOffset.MinValue < TimeSpan.FromMilliseconds(ms)) return;
            string dedupKey = "copilot:" + key;
            if (!_seen.Add(dedupKey)) return;
            string model = u.Prop("model").Str();
            var timing = AgentTiming.From(u.Prop("timeToFirstTokenMs").Num(), ms);
            _recent.Enqueue((dedupKey, new TimedResponse(time.AddMilliseconds(-ms), time, Math.Max(0, inputTotal - read - write), write, read, output)
            {
                Model = model.Length is > 0 and <= 128 ? model : "unknown",
                Timing = timing,
                Effort = u.Prop("reasoningEffort").Str() is { Length: > 0 } effort ? effort : null,
                ThinkingTokens = u.Prop("reasoningTokens").Num() is >= 0 ? u.Prop("reasoningTokens").Count() : null,
                NoCacheRead = u.Prop("cacheReadTokens").Num() is null, NoCacheWrite = u.Prop("cacheWriteTokens").Num() is null
            }));
            if (_recent.Count > TranscriptSpeed.Kept) _seen.Remove(_recent.Dequeue().Key);
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed() => _recent.Select(x => x.Response);
}

// Kimi Code (CLI / desktop / VS Code extension): <KIMI_CODE_HOME|~/.kimi-code>/sessions/<workspace>/<session>/agents/main/wire.jsonl.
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
            if (WslSpeedFeeds.Word(root, "agentId") is { Length: > 0 } agent && !string.Equals(agent, "main", StringComparison.Ordinal)) return;

            string? type = WslSpeedFeeds.Word(root, "type");
            if (type == "turn.ended") { _stepBegin = null; _usageTime = null; return; }
            if (TimeMs(root, "time") is not { } time) return;

            if (type == "usage.record")
            {
                if (string.Equals(WslSpeedFeeds.Word(root, "usageScope"), "session", StringComparison.Ordinal)) return;
                _usageTime = time;
                if (_stepBegin is { } begin && root.TryGetProperty("usage", out var usage) && ReadUsage(usage, out long input, out long cw, out long cr, out long output))
                {
                    if (time >= begin.Time && time - begin.Time <= TranscriptSpeed.Longest)
                        Upsert(begin.StepKey, new TimedResponse(begin.Time, time, input, cw, cr, output)
                        { Model = WslSpeedFeeds.Word(root, "model") is { } model ? WslSpeedFeeds.NormalizeKimiModel(model) : null });
                }
                return;
            }

            if (type != "context.append_loop_event" || !root.TryGetProperty("event", out var ev) || ev.ValueKind != JsonValueKind.Object) return;
            string? evType = WslSpeedFeeds.Word(ev, "type");
            if (evType == "step.begin")
            {
                string stepKey = StepKey(ev, time);
                _stepBegin = (stepKey, time);
                _usageTime = null;
            }
            else if (evType == "step.end")
            {
                string stepKey = StepKey(ev, _stepBegin?.Time ?? time);
                string finish = WslSpeedFeeds.Word(ev, "finishReason") ?? "";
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
                    var latency = WslSpeedFeeds.Number(ev, "llmFirstTokenLatencyMs");
                    AgentTiming? timing = latency is >= 0 && latency <= TranscriptSpeed.Longest.TotalMilliseconds ? new(latency.Value, null) : null;
                    if (latency is { } ttft && ttft >= 0
                        && WslSpeedFeeds.Number(ev, "llmStreamDurationMs") is { } stream && stream >= 0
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
        return WslSpeedFeeds.Word(ev, "uuid") ?? fallbackTime.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
    }

    private static bool ReadUsage(JsonElement usage, out long input, out long cw, out long cr, out long output)
    {
        input = cw = cr = output = 0;
        if (usage.ValueKind != JsonValueKind.Object) return false;
        input = WslSpeedFeeds.Tokens(usage, "inputOther");
        cw = WslSpeedFeeds.Tokens(usage, "inputCacheCreation");
        cr = WslSpeedFeeds.Tokens(usage, "inputCacheRead");
        output = WslSpeedFeeds.Tokens(usage, "output");
        return output > 0;
    }

    private static DateTimeOffset? TimeMs(JsonElement obj, string name)
    {
        if (WslSpeedFeeds.Number(obj, name) is not { } ms || ms is < 0 or > 253_402_300_799_999) return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds((long)ms); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static string? IdText(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
        return value.ValueKind == JsonValueKind.String ? value.GetString()
            : value.ValueKind == JsonValueKind.Number ? value.GetRawText() : null;
    }
}

// CodeAgent CLI: <session>.jsonl + <session>/observability/obs.jsonl.
public sealed class CodeAgentFeed : ISpeedFeed, ILineSpeed
{
    private readonly TranscriptFeed _transcript, _metrics;
    private readonly Func<string, bool> _acceptPath;
    private readonly Queue<string> _messages = new(), _requests = new();
    private readonly HashSet<string> _completed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimedResponse> _timings = new(StringComparer.Ordinal);

    public CodeAgentFeed(string file, Func<string, bool>? acceptPath = null)
    {
        _acceptPath = acceptPath ?? (static _ => true);
        _transcript = new TranscriptFeed(file, this);
        _metrics = new TranscriptFeed(Path.Combine(Path.ChangeExtension(file, null), "observability", "obs.jsonl"), this);
    }

    public string Source => _transcript.Source;

    public static CodeAgentFeed? Open(string? transcript, string session, string home, Func<string, bool> acceptPath)
    {
        if (transcript is { Length: > 0 } direct && acceptPath(direct) && AgentTranscripts.Length(direct) >= 0)
            return new CodeAgentFeed(direct, acceptPath);
        return home.Length > 0 && WslSpeedFeeds.FindProjectJsonl(session, home, acceptPath) is { } file
            ? new CodeAgentFeed(file, acceptPath) : null;
    }

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        _transcript.Read(now);
        return _acceptPath(_metrics.Source) ? _metrics.Read(now) : Timed();
    }

    public void Add(string line)
    {
        if (!line.Contains("\"assistant\"", StringComparison.Ordinal) && !line.Contains("\"query-metrics\"", StringComparison.Ordinal)) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var row = doc.RootElement;
            switch (row.Prop("type").Str())
            {
                case "assistant":
                    var message = row.Prop("message");
                    string id = message.Prop("id").Str();
                    if (row.Prop("isSidechain").ValueKind == JsonValueKind.True || message.Prop("model").Str() == "<synthetic>"
                        || message.Prop("stop_reason").Str().Length == 0 || id.Length == 0 || !_completed.Add(id)) return;
                    _messages.Enqueue(id);
                    if (_messages.Count > TranscriptSpeed.Kept) _completed.Remove(_messages.Dequeue());
                    break;
                case "query-metrics":
                    Record(row);
                    break;
            }
        }
        catch (JsonException) { }
    }

    private void Record(JsonElement row)
    {
        string id = row.Prop("message_id").Str();
        var usage = row.Prop("usage");
        long ms = row.Prop("duration_ms").Count();
        if (id.Length == 0 || row.Prop("stop_reason").Str().Length == 0 || usage.Prop("output_tokens").Num() is not >= 0
            || ms <= 0 || ms > TranscriptSpeed.Longest.TotalMilliseconds || row.Prop("timestamp").Timestamp() is not { } end
            || Math.Min(end.Ticks, end.UtcTicks) < ms * TimeSpan.TicksPerMillisecond) return;

        if (!_timings.ContainsKey(id)) _requests.Enqueue(id);
        _timings[id] = new TimedResponse(end.AddMilliseconds(-ms), end, usage.Prop("input_tokens").Count(),
            usage.Prop("cache_creation_input_tokens").Count(), usage.Prop("cache_read_input_tokens").Count(), usage.Prop("output_tokens").Count())
        {
            Model = row.Prop("model").Str() is { Length: > 0 } model ? model : null,
            Timing = AgentTiming.From(row.Prop("ttft_ms").Num(), ms)
        };
        if (_requests.Count > TranscriptSpeed.Kept) _timings.Remove(_requests.Dequeue());
    }

    public IEnumerable<TimedResponse> Timed()
    {
        foreach (string id in _messages)
            if (_timings.TryGetValue(id, out var response)) yield return response;
    }
}

// CodeBuddy / WorkBuddy / WorkBuddy AI: <home>/projects/<project>/<session>.jsonl.
public sealed class CodeBuddyLineSpeed : ILineSpeed
{
    private sealed class Response
    {
        public required string Key;
        public DateTimeOffset? Start;
        public DateTimeOffset End;
        public long Input, CacheWrite, CacheRead, Output;
        public long? Thinking;
        public bool ExactDuration;
        // A raw usage came, which counts the cache writes; the other form does not.
        public bool Raw;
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
            if (root.Prop("timestamp").Timestamp() is not { } time) return;
            if (root.TryGetProperty("isSidechain", out var side) && side.ValueKind == JsonValueKind.True) return;

            string? type = WslSpeedFeeds.Word(root, "type");
            if (type == "function_call_result") { _pending = time; return; }
            if (type == "message" && WslSpeedFeeds.Word(root, "role") == "user")
            {
                _pending = Interrupted(root) ? null : time;
                return;
            }
            if (!(type == "message" && WslSpeedFeeds.Word(root, "role") == "assistant") && type != "function_call") return;

            if (!root.TryGetProperty("providerData", out var data) || data.ValueKind != JsonValueKind.Object) return;
            bool hasRaw = data.TryGetProperty("rawUsage", out var raw) && raw.ValueKind == JsonValueKind.Object;
            bool hasUsage = data.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object;
            if (!hasRaw && !hasUsage) return;

            long totalIn, read, write, output;
            long? thinking = null;
            void Thought(JsonElement counts, string name) { if (counts.Prop(name).Num() is >= 0) thinking = Math.Max(thinking ?? 0, counts.Prop(name).Count()); }
            if (hasRaw)
            {
                totalIn = WslSpeedFeeds.Tokens(raw, "prompt_tokens");
                long detailCached = raw.TryGetProperty("prompt_tokens_details", out var ptd) && ptd.ValueKind == JsonValueKind.Object
                    ? WslSpeedFeeds.Tokens(ptd, "cached_tokens") : 0;
                read = Math.Max(detailCached, Math.Max(WslSpeedFeeds.Tokens(raw, "prompt_cache_hit_tokens"), WslSpeedFeeds.Tokens(raw, "cache_read_input_tokens")));
                write = Math.Max(WslSpeedFeeds.Tokens(raw, "cache_creation_input_tokens"), WslSpeedFeeds.Tokens(raw, "prompt_cache_write_tokens"));
                output = WslSpeedFeeds.Tokens(raw, "completion_tokens");
                Thought(raw, "completion_thinking_tokens");
                Thought(raw.Prop("completion_tokens_details"), "reasoning_tokens");
            }
            else
            {
                totalIn = WslSpeedFeeds.Tokens(usage, "inputTokens");
                read = 0;
                if (usage.TryGetProperty("inputTokensDetails", out var details) && details.ValueKind == JsonValueKind.Array)
                    foreach (var detail in details.EnumerateArray())
                        if (detail.ValueKind == JsonValueKind.Object) read = Math.Max(read, WslSpeedFeeds.Tokens(detail, "cached_tokens"));
                write = 0;
                output = WslSpeedFeeds.Tokens(usage, "outputTokens");
                if (usage.Prop("outputTokensDetails") is { ValueKind: JsonValueKind.Array } parts)
                    foreach (var part in parts.EnumerateArray()) Thought(part, "reasoning_tokens");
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
                    string? result = WslSpeedFeeds.Word(call, "result");
                    if (result is not (null or "success")) continue;
                    if (call.Prop("duration_ms").Num() is double ms && ms > 0 && ms <= TranscriptSpeed.Longest.TotalMilliseconds)
                    {
                        durationMs = (long)Math.Round(ms);
                        timing = AgentTiming.From(WslSpeedFeeds.Number(call, "time_to_first_token_ms"), ms);
                    }
                }
                if (durationMs is null) { _pending = null; return; }
                start = time - TimeSpan.FromMilliseconds(durationMs.Value);
                exact = true;
            }

            string messageId = WslSpeedFeeds.Word(data, "messageId") ?? "";
            if (start is null && TryParseUuid7(messageId) is { } minted && minted <= time && time - minted <= TranscriptSpeed.Longest)
                start = minted;
            if (start is null) start = _pending;
            _pending = null;

            string key = messageId.Length > 0
                ? messageId + ":" + (data.TryGetProperty("stepSeq", out var seq) && seq.ValueKind == JsonValueKind.Number ? seq.GetRawText() : "")
                : WslSpeedFeeds.Word(root, "id") ?? time.UtcTicks.ToString(CultureInfo.InvariantCulture);

            if (!_byKey.TryGetValue(key, out var response))
                response = Keep(new Response { Key = key, Start = start, End = time, ExactDuration = exact });
            else
            {
                if (!response.ExactDuration && time > response.End) response.End = time;
                if (exact && !response.ExactDuration) { response.Start = start; response.End = time; response.ExactDuration = true; }
                else if (response.Start is null && start is not null) response.Start = start;
            }
            response.Model = WslSpeedFeeds.Word(data, "model") ?? response.Model;
            response.Timing ??= timing;
            response.Input = Math.Max(response.Input, input);
            response.CacheWrite = Math.Max(response.CacheWrite, write);
            response.CacheRead = Math.Max(response.CacheRead, read);
            response.Output = Math.Max(response.Output, output);
            response.Raw |= hasRaw;
            if (thinking is not null) response.Thinking = Math.Max(response.Thinking ?? 0, thinking.Value);
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed()
    {
        foreach (var r in _responses)
            if (r.Start is { } start && r.End >= start && r.End - start <= TranscriptSpeed.Longest)
                yield return new TimedResponse(start, r.End, r.Input, r.CacheWrite, r.CacheRead, r.Output) { Model = r.Model, Timing = r.Timing, ThinkingTokens = r.Thinking, NoCacheWrite = !r.Raw };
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
            if (WslSpeedFeeds.Word(part, "text") is { } text && text.StartsWith(AgentTranscripts.InterruptMark, StringComparison.Ordinal)) return true;
        return false;
    }

}

// Command Code: ~/.commandcode/projects/<project>/<session>.jsonl.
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
            if (root.ValueKind != JsonValueKind.Object || WslSpeedFeeds.Word(root, "type") != "message") return;
            if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object) return;

            string? role = WslSpeedFeeds.Word(message, "role");
            var meta = message.TryGetProperty("meta", out var m) && m.ValueKind == JsonValueKind.Object ? m : default;
            var lineTime = root.Prop("timestamp").Timestamp();

            if (role == "user")
            {
                string? source = WslSpeedFeeds.Word(meta, "source");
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

            string key = WslSpeedFeeds.Word(meta, "messageId") ?? WslSpeedFeeds.Word(root, "id") ?? end.Value.UtcTicks.ToString(CultureInfo.InvariantCulture);
            if (!_seen.Add(key)) return;

            long totalIn = WslSpeedFeeds.Tokens(usage, "inputTokens");
            long cacheRead = Math.Min(totalIn, WslSpeedFeeds.Tokens(usage, "cacheReadTokens"));
            long cacheWrite = Math.Min(totalIn - cacheRead, WslSpeedFeeds.Tokens(usage, "cacheWriteTokens"));
            long input = totalIn - cacheRead - cacheWrite;
            long output = WslSpeedFeeds.Tokens(usage, "outputTokens");

            _responses.Add((key, new TimedResponse(start.Value, end.Value, input, cacheWrite, cacheRead, output)
            {
                Model = WslSpeedFeeds.Word(root, "model"),
                CacheWriteHour = Math.Min(cacheWrite, WslSpeedFeeds.Tokens(usage, "cacheWriteTokens1h")),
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

    private static DateTimeOffset? Millis(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long ms) && ms is > 0 and < 253_402_300_799_999)
            try { return DateTimeOffset.FromUnixTimeMilliseconds(ms); } catch (ArgumentOutOfRangeException) { return null; }
        if (value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed))
            return parsed;
        return null;
    }
}

// Qoder and Qoder CN CLI/desktop dual-JSONL speed reader: <home>/projects/<project>/<session>.jsonl + logs/sessions/<project>/<session>/segments/*.jsonl.
public sealed class QoderCliFeed : ISpeedFeed
{
    private readonly string _folder, _session;
    private readonly Func<string, bool> _acceptPath;
    private readonly TranscriptFeed _main;
    private readonly Dictionary<string, TranscriptFeed> _segments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Message> _messages = new(StringComparer.Ordinal);
    private readonly Queue<string> _ids = new();
    private readonly Dictionary<(string File, long Seq), Event> _events = [];
    private readonly Queue<(string File, long Seq)> _keys = new();
    private List<TimedResponse>? _timed;

    public QoderCliFeed(string path, string segmentsFolder, string session, Func<string, bool>? acceptPath = null)
    {
        _folder = segmentsFolder;
        _session = session;
        _acceptPath = acceptPath ?? (static _ => true);
        _main = new TranscriptFeed(path, new Lines(AddMessage));
    }

    public static QoderCliFeed? Open(string? transcript, string session, string home, Func<string, bool> acceptPath)
    {
        if (!WslSpeedFeeds.IsSafeSessionId(session)) return null;
        string? file = !string.IsNullOrEmpty(transcript) ? transcript : WslSpeedFeeds.FindQoderCli(session, home, acceptPath);
        if (string.IsNullOrEmpty(file) || !acceptPath(file) || !Path.IsPathFullyQualified(file)
            || !Path.GetFileName(file).Equals(session + ".jsonl", StringComparison.OrdinalIgnoreCase)
            || AgentTranscripts.Length(file) < 0)
            return null;
        var folder = new FileInfo(file).Directory;
        if (folder is null || folder.Name.Equals("transcript", StringComparison.OrdinalIgnoreCase)) return null;
        if (folder.Parent is not { Parent: { } root } projects || !projects.Name.Equals("projects", StringComparison.OrdinalIgnoreCase)) return null;
        return new QoderCliFeed(file, Path.Combine(root.FullName, "logs", "sessions", folder.Name, session, "segments"), session, acceptPath);
    }

    public string Source => _main.Source;

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        _main.Read(now);
        try
        {
            if (Directory.Exists(_folder))
            {
                foreach (var file in new DirectoryInfo(_folder).EnumerateFiles("*.jsonl").OrderBy(f => f.LastWriteTimeUtc))
                {
                    string path = file.FullName;
                    if (!_acceptPath(path)) continue;
                    if (!_segments.TryGetValue(path, out var feed))
                        _segments[path] = feed = new TranscriptFeed(path, new Lines(row => AddEvent(path, row)));
                    else if (feed.Position == AgentTranscripts.Length(path)) continue;
                    feed.Read(now);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return _timed ??= Match().ToList();
    }

    private sealed class Lines(Action<JsonElement> accept) : ILineSpeed
    {
        public void Add(string line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                accept(doc.RootElement);
            }
            catch (JsonException) { }
        }

        public IEnumerable<TimedResponse> Timed() => [];
    }

    private sealed class Message(string id)
    {
        public readonly string Id = id;
        public readonly HashSet<string> Tools = new(StringComparer.Ordinal);
        public string Reason = "";
        public TimedResponse? Usage;
    }

    private void AddMessage(JsonElement row)
    {
        if (row.Prop("type").Str() != "assistant" || row.Prop("sessionId").Str() != _session
            || row.Prop("isSidechain").ValueKind == JsonValueKind.True || row.Prop("timestamp").Timestamp() is not { } time) return;
        var message = row.Prop("message");
        var usage = message.Prop("usage");
        string id = row.Prop("requestTokenAnchor").Prop("requestId").Str();
        if (id.Length == 0) id = usage.Prop("request_id").Str();
        if (id.Length == 0) id = message.Prop("id").Str();
        string model = message.Prop("model").Str();
        if (id.Length == 0 || model == "<synthetic>"
            || usage.Prop("request_id").Str() is { Length: > 0 } request && request != id) return;

        if (!_messages.TryGetValue(id, out var item))
        {
            _messages[id] = item = new Message(id);
            _ids.Enqueue(id);
            if (_ids.Count > TranscriptSpeed.Kept) { _messages.Remove(_ids.Dequeue()); _timed = null; }
        }
        if (message.ValueKind == JsonValueKind.Object && message.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
            foreach (var part in content.EnumerateArray())
                if (part.Prop("type").Str() == "tool_use" && part.Prop("id").Str() is { Length: > 0 } call && item.Tools.Add(call))
                    _timed = null;

        string reason = message.Prop("stop_reason").Str();
        long output = usage.Prop("output_tokens").Count();
        if (reason is not ("tool_use" or "end_turn") || output == 0) return;
        item.Reason = reason;
        item.Usage = new TimedResponse(default, time, usage.Prop("input_tokens").Count(), usage.Prop("cache_creation_input_tokens").Count(),
            usage.Prop("cache_read_input_tokens").Count(), output)
        { Model = model.Length > 0 ? model : null };
        _timed = null;
    }

    private sealed record Event(string Type, DateTimeOffset Time, string Turn, string Loop, long Index, string Tool, string Request, string Reason);

    private void AddEvent(string file, JsonElement row)
    {
        string type = row.Prop("type").Str();
        if (type is not ("turn.started" or "turn.finished" or "loop.iteration.started" or "loop.iteration.finished" or "tool.requested" or "hook.started")
            || row.Prop("ts").Timestamp() is not { } time || row.Prop("turn_id").Str() is not { Length: > 0 } turn
            || !row.TryGetProperty("seq", out var seq) || seq.ValueKind != JsonValueKind.Number || !seq.TryGetInt64(out long n)) return;
        var data = row.Prop("data");
        if (type == "turn.started" && data.Prop("is_subagent").ValueKind != JsonValueKind.False) return;
        if (type == "hook.started" && (data.Prop("hook_event_name").Str() != "Stop"
            || data.Prop("hook_input").Prop("session_id").Str() is { Length: > 0 } session && session != _session)) return;
        var key = (file, n);
        if (!_events.TryAdd(key, new Event(type, time, turn, row.Prop("loop_id").Str(), data.Prop("request_index").Count(),
            row.Prop("tool_call_id").Str(), data.Prop("client_request_id").Str(), data.Prop("reason").Str()))) return;
        _keys.Enqueue(key);
        if (_keys.Count > TranscriptSpeed.Kept * 6) _events.Remove(_keys.Dequeue());
        _timed = null;
    }

    private sealed class Loop(Event start, string segment)
    {
        public readonly Event Start = start;
        public readonly string Segment = segment;
        public readonly HashSet<string> Tools = new(StringComparer.Ordinal);
        public DateTimeOffset? Tool, Stop, Finished;
        public string Request = "", Reason = "";
        public bool Ambiguous;

        public bool Accepts(Message message)
        {
            if (Ambiguous || message.Usage is not { } usage || usage.End < Start.Time || usage.End > Finished) return false;
            if (message.Reason == "tool_use")
                return (Tool is not null || Reason == "continue_after_tool_results") && (Tools.Count == 0 || Tools.IsSubsetOf(message.Tools));
            return Tool is null && (Stop is not null || Reason == "end_turn") && (Request.Length == 0 || Request == message.Id);
        }
    }

    private List<Loop> Loops()
    {
        List<Loop> loops = [];
        var current = new Dictionary<string, Loop?>(StringComparer.Ordinal);
        var indices = new Dictionary<(string Turn, long Index), Loop>();
        foreach (var entry in _events.OrderBy(e => e.Value.Time).ThenBy(e => e.Key.Seq))
        {
            var e = entry.Value;
            if (e.Type == "turn.started") { current[e.Turn] = null; continue; }
            if (e.Type == "hook.started")
            {
                var open = current.Values.Where(l => l is { Finished: null, Stop: null, Tool: null } && l.Segment == entry.Key.File
                    && (e.Turn == _session || e.Turn == l.Start.Turn)).Take(2).ToArray();
                if (open is [{ } active]) active.Stop ??= e.Time;
                continue;
            }
            if (!current.TryGetValue(e.Turn, out var loop)) continue;
            if (e.Type == "loop.iteration.started")
            {
                if (e.Loop.Length == 0 || e.Index <= 0) continue;
                var next = new Loop(e, entry.Key.File);
                if (!indices.TryAdd((e.Turn, e.Index), next))
                    next.Ambiguous = indices[(e.Turn, e.Index)].Ambiguous = true;
                if (loop is not null && (loop.Start.Loop == e.Loop || loop.Start.Time == e.Time))
                    loop.Ambiguous = next.Ambiguous = true;
                current[e.Turn] = next;
                loops.Add(next);
                continue;
            }
            if (e.Type == "turn.finished")
            {
                current.Remove(e.Turn);
                if (loop is null) continue;
                loop.Finished ??= e.Time;
                loop.Request = e.Request;
                if (e.Reason == "end_turn") loop.Reason = e.Reason;
                continue;
            }
            if (loop is null || loop.Start.Loop != e.Loop || loop.Finished is not null) continue;
            if (e.Type == "tool.requested")
            {
                loop.Tool ??= e.Time;
                if (e.Tool.Length > 0) loop.Tools.Add(e.Tool);
            }
            if (e.Type == "loop.iteration.finished")
            {
                if (e.Index > 0 && e.Index != loop.Start.Index) loop.Ambiguous = true;
                loop.Finished = e.Time;
                loop.Reason = e.Reason;
            }
        }
        return loops;
    }

    private IEnumerable<TimedResponse> Match()
    {
        var loops = Loops();
        var messages = _messages.Values.Where(m => m.Usage.HasValue).OrderBy(m => m.Usage!.Value.End).ToArray();
        int at = 0;
        for (int i = 0; i < loops.Count; i++)
        {
            var loop = loops[i];
            var until = i + 1 < loops.Count ? loops[i + 1].Start.Time : DateTimeOffset.MaxValue;
            Message? matched = null;
            while (at < messages.Length && messages[at].Usage!.Value.End < until)
            {
                var message = messages[at++];
                if (!loop.Accepts(message)) continue;
                if (matched is not null) { matched = null; break; }
                matched = message;
            }
            if (matched?.Usage is not { } usage) continue;
            var end = usage.End;
            if (loop.Tool is { } tool && tool < end) end = tool;
            if (loop.Stop is { } stop && stop < end) end = stop;
            if (end >= loop.Start.Time && end - loop.Start.Time <= TranscriptSpeed.Longest)
                yield return usage with { Start = loop.Start.Time, End = end };
        }
    }
}
