using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

internal sealed class CopilotSpeed : ILineSpeed
{
    private readonly CopilotLineSpeed _inner = new();

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => places.Data.CopilotHome.Length > 0 && Guid.TryParseExact(target.Session, "D", out _)
            ? TranscriptFeed.Open(Path.Combine(places.Data.CopilotHome, "session-state", target.Session, "events.jsonl"), new CopilotSpeed())
            : null;

    public void Add(string line) => _inner.Add(line);
    public IEnumerable<TimedResponse> Timed() => _inner.Timed();
}
