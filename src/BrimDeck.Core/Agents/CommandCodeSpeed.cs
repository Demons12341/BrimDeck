using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads model response speed for Command Code transcripts (<home>/projects/<project>/<session>.jsonl).
// Line parser lives in BrimDeck.Protocol.CommandCodeLineSpeed so Windows and WSL share one implementation.
public static class CommandCodeSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (TranscriptFeed.Open(target.Transcript, new CommandCodeLineSpeed()) is { } direct) return direct;
        return Find(target.Session, places.Data.CommandCodeHome) is { } file
            ? TranscriptFeed.Open(file, new CommandCodeLineSpeed()) : null;
    }

    public static string? Find(string session, string home)
        => WslSpeedFeeds.FindProjectJsonl(session, home, AgentSpeedFeeds.IsLocalDrivePath);
}
