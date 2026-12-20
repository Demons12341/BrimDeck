using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// CodeAgent CLI 1.2615.02.06 dual-JSONL speed reader (<session>.jsonl + <session>/observability/obs.jsonl).
// Shared with WSL via BrimDeck.Protocol.CodeAgentFeed.
internal static class CodeAgentSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => CodeAgentFeed.Open(target.Transcript, target.Session, places.Paths.Under("CODEAGENT3_CONFIG_DIR", ".cac"), AgentSpeedFeeds.IsLocalDrivePath);
}
