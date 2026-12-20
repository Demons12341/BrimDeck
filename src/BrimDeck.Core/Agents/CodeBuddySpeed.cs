using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads model response speed for CodeBuddy Code transcripts: CodeBuddy CLI, CodeBuddy CN IDE, WorkBuddy and WorkBuddy AI.
// Line parser lives in BrimDeck.Protocol.CodeBuddyLineSpeed so Windows and WSL share one implementation.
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

    public static string? Find(string session, string home)
        => WslSpeedFeeds.FindProjectJsonl(session, home, AgentSpeedFeeds.IsLocalDrivePath);

    internal static bool IsSafeSessionId(string session) => WslSpeedFeeds.IsSafeSessionId(session);
}
