using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// CodeAgent CLI 1.2615.02.06 writes no api-request line. The user line can precede the request by hundreds
// of milliseconds. Instead, <session>/observability/obs.jsonl gives the duration including TTFT for each request.
// Even subagent requests can have agent_id "main" there. Match only completed messages in <session>.jsonl.
internal sealed class CodeAgentSpeed : ISpeedFeed, ILineSpeed
{
    private readonly TranscriptFeed _transcript, _metrics;
    private readonly Queue<string> _messages = new(), _requests = new();
    private readonly HashSet<string> _completed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TimedResponse> _timings = new(StringComparer.Ordinal);

    private CodeAgentSpeed(string file)
    {
        _transcript = new TranscriptFeed(file, this);
        _metrics = new TranscriptFeed(Path.Combine(Path.ChangeExtension(file, null), "observability", "obs.jsonl"), this);
    }

    public string Source => _transcript.Source;

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (AgentSpeedFeeds.IsLocalDrivePath(target.Transcript) && File.Exists(target.Transcript))
            return new CodeAgentSpeed(target.Transcript);

        // CodeBuddy uses the same projects/<project>/<session>.jsonl layout and session filename rules.
        string home = places.Paths.Under("CODEAGENT3_CONFIG_DIR", ".cac");
        return AgentSpeedFeeds.IsLocalDrivePath(home) && CodeBuddySpeed.Find(target.Session, home) is { } file
            ? new CodeAgentSpeed(file) : null;
    }

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        // Both incremental readers feed the same parser. Either file can be written first.
        _transcript.Read(now);
        return _metrics.Read(now);
    }

    public void Add(string line)
    {
        if (!line.Contains("\"assistant\"", StringComparison.Ordinal) && !line.Contains("\"query-metrics\"", StringComparison.Ordinal)) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var row = doc.RootElement;
            switch (row.Get("type").Text())
            {
                case "assistant":
                    var message = row.Get("message");
                    string id = message.Get("id").Text();
                    if (row.Get("isSidechain").ValueKind == JsonValueKind.True || message.Get("model").Text() == "<synthetic>"
                        || message.Get("stop_reason").Text().Length == 0 || id.Length == 0 || !_completed.Add(id)) return;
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
        string id = row.Get("message_id").Text();
        var usage = row.Get("usage");
        long ms = row.Get("duration_ms").Count();
        if (id.Length == 0 || row.Get("stop_reason").Text().Length == 0 || usage.Get("output_tokens").Number() is not >= 0
            || ms <= 0 || ms > TranscriptSpeed.Longest.TotalMilliseconds || row.Get("timestamp").Date() is not { } end
            || Math.Min(end.Ticks, end.UtcTicks) < ms * TimeSpan.TicksPerMillisecond) return;

        if (!_timings.ContainsKey(id)) _requests.Enqueue(id);
        _timings[id] = new TimedResponse(end.AddMilliseconds(-ms), end, usage.Get("input_tokens").Count(),
            usage.Get("cache_creation_input_tokens").Count(), usage.Get("cache_read_input_tokens").Count(), usage.Get("output_tokens").Count())
            { Model = row.Get("model").Text() is { Length: > 0 } model ? model : null,
                Timing = AgentTiming.From(row.Get("ttft_ms").Number(), ms) };
        if (_requests.Count > TranscriptSpeed.Kept) _timings.Remove(_requests.Dequeue());
    }

    public IEnumerable<TimedResponse> Timed()
    {
        foreach (string id in _messages)
            if (_timings.TryGetValue(id, out var response)) yield return response;
    }
}
