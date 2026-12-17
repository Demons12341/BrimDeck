using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// Excerpts from CodeAgent CLI 1.2615.02.06, with content and unrelated fields removed.
internal static class AgentSpeedCodeAgentTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        string home = Path.Combine(root, "codeagent-speed");
        string custom = Path.Combine(home, "custom");
        string defaults = Path.Combine(home, ".cac");
        SpeedPlaces Places(string? config) => new(new AgentPaths(home, home, home, key => key == "CODEAGENT3_CONFIG_DIR" ? config : null),
            DataLocations.Resolve(home, home, home, null, null, codeAgentOverride: config), new NoDesktop());
        static string Session(string folder, string id) => Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "projects", "workspace")).FullName, id + ".jsonl");
        static string Metrics(string file) => Path.Combine(Directory.CreateDirectory(Path.Combine(Path.ChangeExtension(file, null), "observability")).FullName, "obs.jsonl");

        const string normal = "051ce157-b671-4ff4-98f3-954329b01d62";
        var now = new DateTimeOffset(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);
        var places = Places(custom);
        var file = Session(defaults, normal);
        File.WriteAllText(file, """
            {"type":"user","timestamp":"2026-12-17T11:51:35.002+08:00","isSidechain":false}
            {"type":"assistant","timestamp":"2026-12-17T03:51:37.842Z","isSidechain":false,"message":{"id":"msg_1797479497776","stop_reason":"end_turn","usage":{"input_tokens":17658,"cache_creation_input_tokens":0,"cache_read_input_tokens":1024,"output_tokens":5}}}
            """ + "\n");
        var other = Session(custom, normal);
        File.WriteAllText(other, "");
        var target = new SpeedTarget("codeagent", normal, file, now);
        var feed = AgentSpeedFeeds.Open(target, places, now);
        check("CodeAgent: prefers hook path and waits for request timing instead of timing from the user line",
            AgentSpeedFeeds.Supports("codeagent") && feed?.Source == file && !feed.Read(now).Any());
        const string metric = """{"type":"query-metrics","timestamp":"2026-12-17T11:51:37.857+08:00","agent_id":"main","duration_ms":2105,"ttft_ms":2006,"stop_reason":"end_turn","message_id":"msg_1797479497776","usage":{"input_tokens":17658,"output_tokens":5,"cache_read_input_tokens":1024,"cache_creation_input_tokens":0}}""";
        File.WriteAllText(Metrics(file), metric + "\n" + metric + "\n");
        var end = new DateTimeOffset(2026, 12, 17, 3, 51, 37, 857, TimeSpan.Zero);
        check("CodeAgent: one response includes TTFT and counts duplicate metrics once",
            feed!.Read(now).Single() == new TimedResponse(end.AddMilliseconds(-2105), end, 17658, 0, 1024, 5));
        // A partial or invalid update must not replace the last good measurement. Simulate a nonzero cache write.
        File.AppendAllText(Metrics(file), metric.Replace("\"output_tokens\":5", "\"output_tokens\":null") + "\n"
            + metric.Replace("\"duration_ms\":2105", "\"duration_ms\":900001") + "\n");
        check("CodeAgent: missing output and excessive durations do not overwrite a valid request",
            feed.Read(now).Single() == new TimedResponse(end.AddMilliseconds(-2105), end, 17658, 0, 1024, 5));
        File.AppendAllText(Metrics(file), metric.Replace("\"cache_creation_input_tokens\":0", "\"cache_creation_input_tokens\":71") + "\n");
        check("CodeAgent: a corrected metric keeps cache writes separate from input and reads",
            feed.Read(now).Single() == new TimedResponse(end.AddMilliseconds(-2105), end, 17658, 71, 1024, 5));
        var unnamed = target with { Transcript = null };
        check("CodeAgent: follows CODEAGENT3_CONFIG_DIR, defaults to .cac and rejects traversal",
            AgentSpeedFeeds.Open(unnamed, places, now)?.Source == other
            && AgentSpeedFeeds.Open(unnamed, Places(null), now)?.Source == file
            && AgentSpeedFeeds.Open(unnamed with { Session = "../workspace/" + normal }, places, now) is null);

        const string tools = "c5af79b5-1be4-47b3-8ec8-52bb039dd174";
        var main = Session(custom, tools);
        var metrics = Metrics(main);
        File.WriteAllText(main, """{"type":"assistant","isSidechain":false,"message":{"id":"msg_1796983963813","stop_reason":null}}""" + "\n");
        File.WriteAllText(metrics, """
            {"type":"query-metrics","timestamp":"2026-12-11T18:12:44.352+08:00","agent_id":"main","duration_ms":2542,"stop_reason":"tool_use","message_id":"msg_1796983963813","usage":{"input_tokens":14752,"output_tokens":144,"cache_read_input_tokens":4096,"cache_creation_input_tokens":0}}
            {"type":"query-metrics","timestamp":"2026-12-11T18:12:49.452+08:00","agent_id":"main","duration_ms":4206,"stop_reason":"tool_use","message_id":"msg_1796983966682","usage":{"input_tokens":209,"output_tokens":463,"cache_read_input_tokens":18944,"cache_creation_input_tokens":0}}
            {"type":"query-metrics","timestamp":"2026-12-11T18:12:52.061+08:00","agent_id":"main","duration_ms":1641,"stop_reason":"tool_use","message_id":"msg_1796983971758","usage":{"input_tokens":48,"output_tokens":67,"cache_read_input_tokens":19584,"cache_creation_input_tokens":0}}
            {"type":"query-metrics","timestamp":"2026-12-11T18:12:55.230+08:00","agent_id":"main","duration_ms":2387,"stop_reason":"end_turn","message_id":"msg_1796983974073","usage":{"input_tokens":130,"output_tokens":192,"cache_read_input_tokens":19584,"cache_creation_input_tokens":0}}
            """ + "\n");
        var session = AgentSpeedFeeds.Open(unnamed with { Session = tools }, places, now)!;
        check("CodeAgent: metrics alone and unfinished assistant blocks do not count", !session.Read(now).Any());
        File.AppendAllText(main, """
            {"type":"assistant","isSidechain":false,"message":{"id":"msg_1796983963813","stop_reason":"tool_use"}}
            {"type":"assistant","isSidechain":false,"message":{"id":"msg_1796983966682","stop_reason":"tool_use"}}
            {"type":"assistant","isSidechain":false,"message":{"id":"msg_1796983971758","stop_reason":"tool_use"}}
            {"type":"assistant","isSidechain":false,"message":{"id":"msg_1796983974073","stop_reason":"end_turn"}}
            """ + "\n");
        check("CodeAgent: four requests exclude time running Bash, Glob and Read",
            TranscriptSpeed.Of(session.Read(now)) == new AgentSpeed(15139, 0, 62208, 866, 10776, 4));

        // The two intervening requests are in subagents/agent-*.jsonl but also have agent_id "main" in obs.jsonl.
        File.AppendAllText(metrics, """
            {"type":"query-metrics","timestamp":"2026-12-11T18:13:43.397+08:00","agent_id":"main","duration_ms":2731,"stop_reason":"tool_use","message_id":"msg_1796984022072","usage":{"input_tokens":105,"output_tokens":286,"cache_read_input_tokens":21248,"cache_creation_input_tokens":0}}
            {"type":"query-metrics","timestamp":"2026-12-11T18:13:45.735+08:00","agent_id":"main","duration_ms":1725,"stop_reason":"tool_use","message_id":"msg_1796984025352","usage":{"input_tokens":15081,"output_tokens":92,"cache_read_input_tokens":0,"cache_creation_input_tokens":0}}
            {"type":"query-metrics","timestamp":"2026-12-11T18:13:49.715+08:00","agent_id":"main","duration_ms":3082,"stop_reason":"end_turn","message_id":"msg_1796984028812","usage":{"input_tokens":275,"output_tokens":174,"cache_read_input_tokens":15104,"cache_creation_input_tokens":0}}
            {"type":"query-metrics","timestamp":"2026-12-11T18:13:52.552+08:00","agent_id":"main","duration_ms":2057,"stop_reason":"end_turn","message_id":"msg_1796984031939","usage":{"input_tokens":272,"output_tokens":94,"cache_read_input_tokens":21632,"cache_creation_input_tokens":0}}
            """ + "\n");
        File.AppendAllText(main, """
            {"type":"assistant","isSidechain":false,"message":{"id":"msg_1796984022072","stop_reason":"tool_use"}}
            {"type":"assistant","isSidechain":true,"message":{"id":"msg_1796984025352","stop_reason":"tool_use"}}
            {"type":"assistant","isSidechain":false,"message":{"id":"msg_1796984031939","stop_reason":"end_turn"}}
            """ + "\n");
        var from = new DateTimeOffset(2026, 12, 11, 10, 13, 40, TimeSpan.Zero);
        check("CodeAgent: Agent tool counts only parent requests, excluding sidechains and other metrics",
            TranscriptSpeed.Between(session.Read(now), from, from.AddMinutes(1)) == new AgentSpeed(377, 0, 42880, 380, 4788, 2));
    }

    private sealed class NoDesktop : IDesktopSources
    {
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
    }
}
