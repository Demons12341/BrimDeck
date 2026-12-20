using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Model output speed for Kimi Code (desktop app, CLI and VS Code extension), read from the session's main agent wire log:
// <KIMI_CODE_HOME or ~/.kimi-code>\sessions\<workspace>\<session>\agents\main\wire.jsonl (KimiSessions.Folder).
// Line parser lives in BrimDeck.Protocol.KimiLineSpeed so Windows and WSL share one implementation.
public static class KimiSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => Find(target.Session, places.Data.KimiHome) is { } file ? TranscriptFeed.Open(file, new KimiLineSpeed()) : null;

    public static string? Find(string session, string kimiHome)
        => WslSpeedFeeds.FindKimi(session, kimiHome, AgentSpeedFeeds.IsLocalDrivePath);
}
