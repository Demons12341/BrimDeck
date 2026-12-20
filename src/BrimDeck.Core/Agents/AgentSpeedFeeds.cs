using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// The session whose speed is read: its tool (AgentSession.Harness), its id as the tool's hooks gave it, the transcript file the
// hooks named (null when they named none), and when its current turn started (a feed that queries a database asks only for what
// came after it, less AgentSpeedWatch's lead).
public sealed record SpeedTarget(string Harness, string Session, string? Transcript, DateTimeOffset TurnStarted);

// Where the tools keep their records, as BrimDeck found them: the folders and variables (AgentPaths, with the data folder each
// running desktop client was started with), the data folders the token statistics read (DataLocations, which follows each
// tool's own variables that move them), and the SQLite reader the statistics use (IDesktopSources.QueryDatabase).
public sealed record SpeedPlaces(AgentPaths Paths, DataLocations Data, IDesktopSources Desktop);

// The tools whose sessions' speed is read, and how each one's feed is opened. A tool not listed shows no speed. Each opener
// finds the session's records from SpeedTarget (its id, the transcript its hooks named) and SpeedPlaces (where the tool keeps
// them, following the tool's own variables and the data folder a desktop client was started with); it returns null while they
// are not found, and is asked again later (AgentSpeedWatch.Retry).
// A feed whose records say where each of its tool's turns starts, so it measures a turn itself instead of taking the responses
// between the times the hooks reported (AgentSpeedWatch). Null when the turn has no responses of its own in the records.
public interface ITurnSpeed
{
    (AgentSpeed Speed, DateTimeOffset StartedAt)? Measure(AgentTurn turn, AgentTurn? previous);
}

public static class AgentSpeedFeeds
{
    public delegate ISpeedFeed? Opener(SpeedTarget target, SpeedPlaces places, DateTimeOffset now);

    private static readonly Dictionary<string, Opener> s_openers = new(StringComparer.Ordinal)
    {
        ["claude"] = (target, _, _) => TranscriptFeed.Open(target.Transcript, new TranscriptSpeed(TranscriptSpeed.Form.Claude)),
        ["codeagent"] = CodeAgentSpeed.Open,
        ["qoder"] = QoderSpeed.Open,
        ["qoder-cn"] = QoderSpeed.Open,
        ["codex"] = (target, places, now) => CodexRollouts.Find(target.Session, now.LocalDateTime, places.Data.CodexHome) is { } file
            ? TranscriptFeed.Open(file, new TranscriptSpeed(TranscriptSpeed.Form.Codex)) : null,
        ["opencode"] = OpenCodeSpeed.Open,
        ["zcode"] = ZCodeSpeed.Open,
        ["trae"] = TraeSpeed.Open,
        ["trae-cn"] = TraeSpeed.Open,
        ["codebuddy"] = CodeBuddySpeed.Open,
        ["workbuddy"] = CodeBuddySpeed.Open,
        ["workbuddy-ai"] = CodeBuddySpeed.Open,
        ["commandcode"] = CommandCodeSpeed.Open,
        ["qwenworkcn"] = QwenWorkSpeed.Open,
        ["antigravity"] = AntigravitySpeed.Open,
        ["kimi"] = KimiSpeed.Open,
        ["copilot"] = CopilotSpeed.Open,
        ["dsh"] = DshSpeed.Open,
        ["cursor"] = AnysphereDaemonSpeed.Open,
        ["grokbot"] = AnysphereDaemonSpeed.Open,
    };

    public static bool Supports(string harness) => s_openers.ContainsKey(harness);

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
        => s_openers.TryGetValue(target.Harness, out var open) ? open(target, places, now) : null;

    public static bool IsLocalDrivePath(string? file) => TranscriptFeed.IsLocalDrivePath(file);
}
