using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

internal sealed class CopilotSpeed : ILineSpeed
{
    private readonly Queue<(string Key, TimedResponse Response)> _recent = [];
    private readonly HashSet<string> _seen = [];

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => places.Data.CopilotHome.Length > 0 && Guid.TryParseExact(target.Session, "D", out _)
            ? TranscriptFeed.Open(Path.Combine(places.Data.CopilotHome, "session-state", target.Session, "events.jsonl"), new CopilotSpeed())
            : null;

    public void Add(string line)
    {
        if (!line.Contains("\"session.usage_record\"", StringComparison.Ordinal)) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            if (CopilotSessions.Entry(doc.RootElement) is not { Output: > 0 } row) return;
            var u = doc.RootElement.Get("data").Get("usage");
            if (u.Get("duration").Number() is not double ms || ms <= 0 || ms > TranscriptSpeed.Longest.TotalMilliseconds ||
                row.Time - DateTimeOffset.MinValue < TimeSpan.FromMilliseconds(ms) || !_seen.Add(row.Key)) return;
            var timing = AgentTiming.From(u.Get("timeToFirstTokenMs").Number(), ms);
            _recent.Enqueue((row.Key, new TimedResponse(row.Time.AddMilliseconds(-ms), row.Time, row.Input, row.CacheWrite, row.CacheRead, row.Output)
                { Model = row.Model, Timing = timing }));
            if (_recent.Count > TranscriptSpeed.Kept) _seen.Remove(_recent.Dequeue().Key);
        }
        catch (JsonException) { }
    }

    public IEnumerable<TimedResponse> Timed() => _recent.Select(x => x.Response);
}
