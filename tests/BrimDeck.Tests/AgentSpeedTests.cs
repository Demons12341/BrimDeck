using System.Text.Json;
using System.Text.Json.Serialization;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// How fast the model wrote in a turn, from Claude Code's and Codex's transcripts (AgentSpeed, TranscriptSpeed, CodexRollouts).
internal static class AgentSpeedTests
{
    private static string At(int minute, double second) => $"2026-12-16T10:{minute:00}:{second:00.000}Z";
    private static DateTimeOffset Time(int minute, double second) => DateTimeOffset.Parse(At(minute, second), System.Globalization.CultureInfo.InvariantCulture);

    private static TranscriptSpeed Read(TranscriptSpeed.Form form, params string[] lines)
    {
        var speed = new TranscriptSpeed(form);
        foreach (var line in lines) speed.Add(line);
        return speed;
    }

    private static string ClaudeLine(string type, int minute, double second, string rest = "") => $"{{\"type\":\"{type}\",\"timestamp\":\"{At(minute, second)}\"{rest}}}";
    private static string Assistant(int minute, double second, string id, string? stop, long output, string extra = "", long input = 0, long write = 0, long read = 0)
        => ClaudeLine("assistant", minute, second, $",\"message\":{{\"id\":\"{id}\",\"model\":\"claude-opus-5-5\",\"stop_reason\":{(stop is null ? "null" : $"\"{stop}\"")},\"usage\":{{\"input_tokens\":{input},\"cache_creation_input_tokens\":{write},\"cache_read_input_tokens\":{read},\"output_tokens\":{output}}}}}{extra}");
    private static string CodexLine(int minute, double second, string type, string payload) => $"{{\"timestamp\":\"{At(minute, second)}\",\"type\":\"{type}\",\"payload\":{payload}}}";

    public static void Run(Action<string, bool> check)
    {
        // Claude Code: a request from its api-request line to its response's last line; the tool's 30 seconds between two
        // responses are not counted; each response's input, cache writes and cache reads (repeated on its every line) count once.
        var claude = Read(TranscriptSpeed.Form.Claude,
            ClaudeLine("user", 0, 0, ",\"message\":{\"role\":\"user\",\"content\":\"fix it\"}"),
            ClaudeLine("api-request", 0, 0.2),
            Assistant(0, 3, "m1", null, 8, input: 3, write: 2000, read: 40000),
            Assistant(0, 10.2, "m1", "tool_use", 1000, input: 3, write: 2000, read: 40000),
            ClaudeLine("user", 0, 40, ",\"message\":{\"content\":[{\"type\":\"tool_result\",\"content\":\"ok\"}]}"),
            ClaudeLine("api-request", 0, 40.1),
            Assistant(0, 45.1, "m2", "end_turn", 500, input: 2, write: 300, read: 42000),
            // A sub-agent's line in the parent's transcript, and a synthetic one: neither is the session's response.
            Assistant(0, 46, "side", "end_turn", 9999, extra: ",\"isSidechain\":true"),
            ClaudeLine("assistant", 0, 46, ",\"message\":{\"id\":\"syn\",\"model\":\"<synthetic>\",\"stop_reason\":\"end_turn\",\"usage\":{\"output_tokens\":5}}"));
        var turn = claude.Between(Time(0, 0) - TimeSpan.FromSeconds(30), Time(1, 0));
        check("AgentSpeed: Claude Code times each request from api-request and leaves the tool's time out",
            turn is { Input: 5, CacheWrite: 2300, CacheRead: 82000, Output: 1500, Millis: 15000, Responses: 2 } && Math.Abs(turn.PerSecond - 100) < 0.001 && turn.Text == "100 tok/s");

        // A response that never wrote its final usage counts in no speed; one cut by the user has no request time left.
        var cut = Read(TranscriptSpeed.Form.Claude,
            ClaudeLine("api-request", 0, 0), Assistant(0, 2, "a", null, 8),
            ClaudeLine("api-request", 0, 5), ClaudeLine("user", 0, 6, ",\"message\":{\"content\":[{\"type\":\"text\",\"text\":\"[Request interrupted by user]\"}]}"),
            Assistant(0, 7, "b", "end_turn", 50));
        check("AgentSpeed: unfinished and interrupted Claude responses are not timed", cut.Timed().Count() == 0);

        // Without api-request lines (older versions) the user line starts the request.
        var old = Read(TranscriptSpeed.Form.Claude, ClaudeLine("user", 0, 0, ",\"message\":{\"content\":\"go\"}"), Assistant(0, 4, "c", "end_turn", 200));
        check("AgentSpeed: without api-request a user line starts the request", old.Between(Time(0, 0), Time(1, 0)) is { Output: 200, Millis: 4000 });

        // Turns: a second turn's responses only, after the first turn ended.
        var two = Read(TranscriptSpeed.Form.Claude,
            ClaudeLine("api-request", 0, 0), Assistant(0, 10, "t1", "end_turn", 1000),
            ClaudeLine("user", 5, 0, ",\"message\":{\"content\":\"next\"}"), ClaudeLine("api-request", 5, 1), Assistant(5, 3, "t2", "end_turn", 100));
        var second = two.Between(Time(5, 0) - TimeSpan.FromSeconds(30), Time(6, 0), after: Time(0, 11));
        var first = two.Between(Time(0, 0) - TimeSpan.FromSeconds(30), Time(0, 11) + TimeSpan.FromSeconds(15));
        check("AgentSpeed: a turn takes only the responses between its start and end", second is { Output: 100, Millis: 2000, Responses: 1 } && first is { Output: 1000, Responses: 1 });

        // A response under half a second counts as half a second; one over 15 minutes is no real response time.
        var edges = Read(TranscriptSpeed.Form.Claude,
            ClaudeLine("api-request", 0, 0), Assistant(0, 0.1, "q", "end_turn", 10),
            ClaudeLine("api-request", 1, 0), ClaudeLine("assistant", 17, 0, ",\"message\":{\"id\":\"l\",\"model\":\"m\",\"stop_reason\":\"end_turn\",\"usage\":{\"output_tokens\":10}}"));
        var timed = edges.Timed().ToList();
        check("AgentSpeed: the shortest and longest response times", timed.Count == 1 && TranscriptSpeed.Of(timed) is { Millis: 500 });

        // Codex: from the input it sends (the user's message, a tool's output) to the usage record; the tool's 16 seconds between
        // are not counted; a repeated record counts once; the cached part of the input is a cache read.
        var codex = Read(TranscriptSpeed.Form.Codex,
            CodexLine(0, 0, "session_meta", "{\"id\":\"t1\"}"),
            CodexLine(0, 0.1, "event_msg", "{\"type\":\"task_started\"}"),
            CodexLine(0, 0.2, "response_item", "{\"type\":\"message\",\"role\":\"user\",\"content\":[]}"),
            CodexLine(0, 2, "response_item", "{\"type\":\"reasoning\"}"),
            CodexLine(0, 4, "response_item", "{\"type\":\"function_call\",\"name\":\"exec\"}"),
            CodexLine(0, 4.2, "token_usage_record", "{\"response_id\":\"r1\",\"usage\":{\"input_tokens\":9000,\"cached_input_tokens\":8000,\"output_tokens\":200,\"reasoning_output_tokens\":50}}"),
            CodexLine(0, 20.2, "response_item", "{\"type\":\"function_call_output\",\"output\":\"x\"}"),
            CodexLine(0, 22, "response_item", "{\"type\":\"message\",\"role\":\"assistant\"}"),
            CodexLine(0, 24.2, "token_usage_record", "{\"response_id\":\"r2\",\"usage\":{\"input_tokens\":9500,\"cached_input_tokens\":9000,\"cache_write_input_tokens\":7,\"output_tokens\":120}}"),
            CodexLine(0, 24.3, "token_usage_record", "{\"response_id\":\"r2\",\"usage\":{\"output_tokens\":120}}"),
            CodexLine(0, 25, "event_msg", "{\"type\":\"task_complete\"}"));
        check("AgentSpeed: Codex times each response from its input to its usage record",
            codex.Between(Time(0, 0), Time(1, 0)) is { Input: 1500, CacheWrite: 7, CacheRead: 17000, Output: 320, Millis: 8000, Responses: 2 });

        // Older Codex: the usage only in token_count lines; a count repeated with the same total is the same response.
        var legacy = Read(TranscriptSpeed.Form.Codex,
            CodexLine(0, 0, "event_msg", "{\"type\":\"user_message\"}"),
            CodexLine(0, 1, "response_item", "{\"type\":\"reasoning\"}"),
            CodexLine(0, 3, "event_msg", "{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":90},\"last_token_usage\":{\"output_tokens\":60}}}"),
            CodexLine(0, 3.5, "event_msg", "{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":90},\"last_token_usage\":{\"output_tokens\":60}}}"));
        check("AgentSpeed: older Codex usage in token_count lines", legacy.Between(Time(0, 0), Time(1, 0)) is { Output: 60, Millis: 3000, Responses: 1 });

        check("AgentSpeed: numbers read as 6.4, 95, 10 and 1,240 tok/s",
            AgentSpeed.Rate(6.44) == "6.4 tok/s" && AgentSpeed.Rate(95.4) == "95 tok/s" && AgentSpeed.Rate(9.96) == "10 tok/s" && AgentSpeed.Rate(1240.2) == "1,240 tok/s");
        check("AgentSpeed: only Claude Code's and Codex's transcripts are read",
            AgentSpeed.FormOf("claude") == TranscriptSpeed.Form.Claude && AgentSpeed.FormOf("codex") == TranscriptSpeed.Form.Codex && AgentSpeed.FormOf("cursor") is null && AgentSpeed.FormOf("codeagent") is null);

        // A turn's speed is kept with it: through its end, and in the saved sessions.
        var sessions = new AgentSessions();
        var start = Time(0, 0);
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s", State = "working", Title = "fix" }, start);
        var speed = new AgentSpeed(5, 2300, 82000, 1500, 15000, 2);
        bool set = sessions.Sped("claude", "s", start, speed) && !sessions.Sped("claude", "s", start, speed) && !sessions.Sped("claude", "s", start.AddSeconds(1), speed);
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "s", State = "done", Body = "ok" }, start.AddMinutes(1));
        var kept = sessions.Find("claude", "s")!;
        var options = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var saved = JsonSerializer.Deserialize<AgentSession>(JsonSerializer.Serialize(kept, options), options)!;
        var older = JsonSerializer.Deserialize<AgentTurn>("{\"Prompt\":\"a\",\"StartedAt\":\"2026-12-16T10:00:00Z\",\"EndedAt\":null,\"End\":\"Done\",\"Reply\":\"\"}", options)!;
        check("AgentSpeed: a turn keeps its speed through its end and in the saved sessions; older saved turns have none",
            set && kept.Turns[^1] is { End: AgentTurnEnd.Done, Speed: { } done } && done == speed && saved.Turns[^1].Speed == speed && older.Speed is null);

        // Codex's transcript is found by the session's id in the folder of the day it began.
        var home = Path.Combine(Path.GetTempPath(), "BrimDeck-CodexRollouts-" + Guid.NewGuid().ToString("N"));
        try
        {
            const string id = "01a27f22-3001-74b1-808f-6a531692794a";
            var folder = Directory.CreateDirectory(Path.Combine(home, "sessions", "2026", "12", "15")).FullName;
            var file = Path.Combine(folder, "rollout-2026-12-15T21-54-37-" + id + ".jsonl");
            File.WriteAllText(file, "");
            check("AgentSpeed: Codex rollouts are found by id within a week and never by a pattern",
                CodexRollouts.Find(id, new DateTime(2026, 12, 16), home) == file && CodexRollouts.Find(id, new DateTime(2026, 12, 30), home) is null
                && CodexRollouts.Find("*", new DateTime(2026, 12, 16), home) is null && CodexRollouts.Find("01a27f22*", new DateTime(2026, 12, 16), home) is null);
        }
        finally { if (Directory.Exists(home)) Directory.Delete(home, true); }
    }
}
