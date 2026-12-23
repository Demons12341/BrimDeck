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
        var a = new TimedResponse(Time(0, 0), Time(0, 1), 1, 0, 0, 50) { Timing = new(900, 100) };
        var b = new TimedResponse(Time(0, 4), Time(0, 7), 2, 0, 0, 350) { Timing = new(1100, 1900) };
        var measured = TranscriptSpeed.Of([a, b])!;
        check("AgentSpeed: sum all output over all streamed time and average latency per step, including subsecond streams",
            measured is { Output: 400, Responses: 2, AverageFirstTokenMs: 1000, GenerationMs: 2000, PerSecond: 200 }
            && AgentSpeed.FromWire(measured.ToWire()) == measured && NoticeProtocol.TurnSpeedValid(measured.ToWire())
            && JsonSerializer.Deserialize<AgentSpeed>(JsonSerializer.Serialize(measured)) == measured);
        var missing = b with { Timing = null };
        var mixed = TranscriptSpeed.Of([a, missing, b, missing, a with { Timing = new(400, null) }])!;
        check("AgentSpeed: three measured waits over five steps, with the original rate and a wire round trip",
            mixed is { Responses: 5, Timing: { Samples: 3, StreamMs: null }, AverageFirstTokenMs: 800, GenerationMs: 11000 }
            && NoticeProtocol.TurnSpeedValid(mixed.ToWire()) && AgentSpeed.FromWire(mixed.ToWire()) == mixed
            && JsonSerializer.Deserialize<AgentSpeed>(JsonSerializer.Serialize(mixed)) == mixed);
        check("AgentSpeed: no samples means no average, invalid measurements do not enter the calculation",
            TranscriptSpeed.Of([missing, missing]) is { AverageFirstTokenMs: null }
            && AgentTiming.From(500, 500) is { StreamMs: null } && AgentTiming.From(-1, 500) is null
            && !NoticeProtocol.TurnSpeedValid(new NoticeTurnSpeed { Responses = 1, Ms = 1200, Timing = new(1000, 400) })
            && !NoticeProtocol.TurnSpeedValid(new NoticeTurnSpeed { Responses = 1, Ms = 1200, Timing = new(500, null, 2) }));
        check("AgentSpeed: independent request timestamps and stream counters can differ by milliseconds",
            NoticeProtocol.TurnSpeedValid(new NoticeTurnSpeed { Responses = 1, Ms = 59834, Timing = new(8960.4371, 50874.8374, 1) }));
        var single = Read(TranscriptSpeed.Form.Codex,
            CodexLine(0, 0, "event_msg", """{"type":"task_started","turn_id":"t"}"""),
            CodexLine(0, .2, "event_msg", """{"type":"user_message"}"""),
            CodexLine(0, 2, "token_usage_record", """{"response_id":"r1","usage":{"output_tokens":200}}"""),
            CodexLine(0, 2.1, "event_msg", """{"type":"task_complete","turn_id":"t","time_to_first_token_ms":1500}"""));
        check("Codex: single-step latency is relative to task start, not the later user record",
            TranscriptSpeed.Of(single.Timed()) is { AverageFirstTokenMs: 1500, PerSecond: 400 });
        var multi = Read(TranscriptSpeed.Form.Codex,
            CodexLine(0, 0, "event_msg", """{"type":"task_started"}"""),
            CodexLine(0, 2, "token_usage_record", """{"response_id":"r1","usage":{"output_tokens":200}}"""),
            CodexLine(0, 4, "token_usage_record", """{"response_id":"r2","usage":{"output_tokens":200}}"""),
            CodexLine(0, 4.1, "event_msg", """{"type":"task_complete","time_to_first_token_ms":1500}"""));
        check("Codex: a turn's single latency cannot time several steps",
            TranscriptSpeed.Of(multi.Timed()) is { AverageFirstTokenMs: 1500, Timing.Samples: 1, PerSecond: 100 });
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
        // are not counted; a repeated record counts once; the input holds what was read from the cache and what was written to it.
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
            codex.Between(Time(0, 0), Time(1, 0)) is { Input: 1493, CacheWrite: null, CacheRead: 17000, Output: 320, Millis: 8000, Responses: 2 });

        check("AgentSpeed: Codex's cache writes are a part of its input, unknown where a record leaves them out",
            codex.Timed().Last() is { Input: 493, CacheWrite: 7, CacheRead: 9000, NoCacheWrite: false } && codex.Timed().First() is { Input: 1000, NoCacheWrite: true });
        var spoken = new AgentSpeed(1, 0, 0, 80, 1000, 1);
        check("AgentSpeed: thinking or its time that comes late improves a speed, and never the other way",
            TranscriptSpeed.Improves(spoken, spoken with { Thinking = new(20, 1) }) && TranscriptSpeed.Improves(spoken with { Thinking = new(20, 1) }, spoken with { Thinking = new(20, 1, 500) })
            && TranscriptSpeed.Improves(spoken, spoken with { Effort = "high" }) && !TranscriptSpeed.Improves(spoken with { Thinking = new(20, 1, 500) }, spoken)
            && !TranscriptSpeed.Improves(spoken with { Thinking = new(20, 1) }, spoken with { Output = 79, Thinking = new(20, 1, 500) }));

        // Thinking: Claude Code counts it in the usage and times it on the lines of its blocks (a response may have two); a response
        // that did not think counts in no average. One response without the counts leaves the turn without them.
        static string Block(double second, string id, long output, long thinking, string extra)
            => ClaudeLine("assistant", 0, second, $",\"effort\":\"high\"{extra},\"message\":{{\"id\":\"{id}\",\"model\":\"m\",\"stop_reason\":\"tool_use\",\"usage\":{{\"output_tokens\":{output},\"output_tokens_details\":{{\"thinking_tokens\":{thinking}}}}}}}");
        string[] thinks = [ClaudeLine("api-request", 0, 0), Block(1, "a", 900, 300, ",\"thinkingDurationMs\":1500"), Block(2, "a", 900, 300, ",\"thinkingDurationMs\":500"), Block(3, "a", 900, 300, ""),
            ClaudeLine("api-request", 0, 4), Block(5, "b", 100, 0, ""), ClaudeLine("api-request", 0, 6), Block(8, "c", 200, 100, ",\"thinkingDurationMs\":1000")];
        var thought = Read(TranscriptSpeed.Form.Claude, thinks).Between(Time(0, 0), Time(1, 0));
        check("AgentSpeed: a turn's thinking tokens, how many responses thought and for how long, and the effort, over the wire and saved",
            thought is { Output: 1200, Responses: 3, Effort: "high", Thinking: { Tokens: 400, Responses: 2, Ms: 3000, AverageTokens: 200, AverageMs: 1500 } }
            && NoticeProtocol.TurnSpeedValid(thought.ToWire()) && AgentSpeed.FromWire(thought.ToWire()) == thought
            && JsonSerializer.Deserialize<AgentSpeed>(JsonSerializer.Serialize(thought)) == thought);
        var some = new TimedResponse(Time(0, 0), Time(0, 1), 1, 0, 0, 50) { ThinkingTokens = 20, ThinkingMs = 400, Effort = "high" };
        check("AgentSpeed: thinking, its time, the effort and the cache counts are left out when one response does not say or differs",
            TranscriptSpeed.Of([some, some with { ThinkingTokens = null }]) is { Thinking: null, Effort: "high", CacheWrite: 0 }
            && TranscriptSpeed.Of([some, some with { ThinkingMs = null, Effort = "low", NoCacheWrite = true, NoCacheRead = true }]) is { Thinking: { Tokens: 40, Responses: 2, Ms: null }, Effort: null, CacheWrite: null, CacheRead: null }
            && TranscriptSpeed.Of([some with { ThinkingTokens = 0, ThinkingMs = null }]) is { Thinking: { Tokens: 0, Responses: 0, Ms: null, AverageTokens: null } }
            && TranscriptSpeed.Of([some with { ThinkingTokens = 70 }]) is { Thinking.Tokens: 50 });
        static bool Valid(AgentThinking thinking) => NoticeProtocol.TurnSpeedValid(new NoticeTurnSpeed { Output = 100, Ms = 1000, Responses = 2, Thinking = thinking });
        check("AgentSpeed: a reported thinking must fit its turn",
            Valid(new(100, 2, 0)) && Valid(new(0, 0)) && !Valid(new(101, 1)) && !Valid(new(10, 3)) && !Valid(new(10, 0)) && !Valid(new(0, 1)) && !Valid(new(-1, 1)) && !Valid(new(10, 1, -1)) && !Valid(new(10, 1, double.NaN)));
        check("AgentSpeed: Codex's thinking tokens need every response's count, its effort comes from the turn's settings",
            codex.Between(Time(0, 0), Time(0, 10)) is { Thinking: { Tokens: 50, Responses: 1, Ms: null }, Effort: null } && codex.Between(Time(0, 0), Time(1, 0)) is { Thinking: null }
            && Read(TranscriptSpeed.Form.Codex, CodexLine(0, 0, "turn_context", "{\"model\":\"gpt\",\"effort\":\"high\"}"), CodexLine(0, 1, "event_msg", "{\"type\":\"user_message\"}"),
                CodexLine(0, 3, "token_usage_record", "{\"response_id\":\"r\",\"usage\":{\"output_tokens\":9}}")).Between(Time(0, 0), Time(1, 0)) is { Model: "gpt", Effort: "high" });

        // Older Codex: the usage only in token_count lines; a count repeated with the same total is the same response.
        var legacy = Read(TranscriptSpeed.Form.Codex,
            CodexLine(0, 0, "event_msg", "{\"type\":\"user_message\"}"),
            CodexLine(0, 1, "response_item", "{\"type\":\"reasoning\"}"),
            CodexLine(0, 3, "event_msg", "{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":90},\"last_token_usage\":{\"output_tokens\":60}}}"),
            CodexLine(0, 3.5, "event_msg", "{\"type\":\"token_count\",\"info\":{\"total_token_usage\":{\"total_tokens\":90},\"last_token_usage\":{\"output_tokens\":60}}}"));
        check("AgentSpeed: older Codex usage in token_count lines", legacy.Between(Time(0, 0), Time(1, 0)) is { Output: 60, Millis: 3000, Responses: 1 });

        check("AgentSpeed: numbers read as 6.4, 95, 10 and 1,240 tok/s",
            AgentSpeed.Rate(6.44) == "6.4 tok/s" && AgentSpeed.Rate(95.4) == "95 tok/s" && AgentSpeed.Rate(9.96) == "10 tok/s" && AgentSpeed.Rate(1240.2) == "1,240 tok/s");
        check("AgentSpeed: Claude Code's and Codex's records are read, an unknown tool's are not",
            AgentSpeedFeeds.Supports("claude") && AgentSpeedFeeds.Supports("codex") && !AgentSpeedFeeds.Supports("no-such-tool"));

        // A turn's speed is kept with it: through its end, and in the saved sessions.
        var sessions = new AgentSessions();
        var start = Time(0, 0);
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s", State = "working", Title = "fix" }, start);
        var speed = new AgentSpeed(5, 2300, 82000, 1500, 15000, 2);
        string turnId = sessions.Find("claude", "s")!.Turns[^1].Id!;
        bool set = sessions.Speed(AgentSessions.SpeedReport(sessions.Find("claude", "s")!, turnId, speed)) == TurnSpeedResult.Changed
            && sessions.Speed(AgentSessions.SpeedReport(sessions.Find("claude", "s")!, turnId, speed)) == TurnSpeedResult.Kept
            && sessions.Speed(AgentSessions.SpeedReport(sessions.Find("claude", "s")!, "no-such-turn", speed)) == TurnSpeedResult.NoTurn;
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

        Reported(check);
        Wsl(check);
    }

    private static NoticeMessage Agent(string? state, string? title = null, string? turn = null, NoticeTurnSpeed? speed = null, string? source = null)
        => new() { Type = NoticeTypes.Agent, AppId = "mytool", AppName = "My Tool", Session = "s1", State = state, Title = title, TurnId = turn, TurnSpeed = speed, SourceKind = source };

    // A turn's speed that a sender reports (NoticeMessage.TurnSpeed, brim agent report --output-tokens --gen-ms), and BrimDeck's own
    // reading of the records, which goes the same way (AgentSessions.SpeedReport).
    private static void Reported(Action<string, bool> check)
    {
        var t0 = Time(0, 0);
        var wire = new NoticeTurnSpeed { Output = 1200, Ms = 12000, Responses = 3 };

        check("TurnSpeed: a report of a speed alone needs no state; one with neither is refused; a bad speed is refused",
            NoticeProtocol.Validate(Agent(null, speed: wire)) is null && NoticeProtocol.Validate(Agent(null)) == "bad-agent"
            && NoticeProtocol.Validate(Agent(null, speed: new NoticeTurnSpeed { Output = 5, Ms = 0 })) == "bad-speed"
            && NoticeProtocol.Validate(Agent("working", speed: new NoticeTurnSpeed { Output = -1, Ms = 10 })) == "bad-speed"
            && NoticeProtocol.Validate(Agent(null, speed: new NoticeTurnSpeed { Output = 5, Ms = 10, Responses = 0 })) == "bad-speed"
            && NoticeProtocol.Validate(new NoticeMessage { Type = NoticeTypes.Notify, Title = "x", TurnSpeed = wire }) == "bad-speed");

        var json = NoticeProtocol.Deserialize(NoticeProtocol.Serialize(Agent(null, turn: "t1", speed: wire)));
        check("TurnSpeed: goes over the wire as turnSpeed with turnId, the figures left out staying out",
            System.Text.Encoding.UTF8.GetString(NoticeProtocol.Serialize(Agent(null, speed: wire))).Contains("\"turnSpeed\":{\"output\":1200,\"ms\":12000,\"responses\":3}", StringComparison.Ordinal)
            && json is { TurnId: "t1", TurnSpeed: { Output: 1200, Ms: 12000, Responses: 3, Input: null } });

        check("TurnSpeed: a reported time is at least half a second a response, as a timed one is",
            AgentSpeed.FromWire(new NoticeTurnSpeed { Output = 10, Ms = 100, Responses = 2 }) is { Millis: 1000, Input: null, Responses: 2 }
            && AgentSpeed.FromWire(new NoticeTurnSpeed { Output = 10, Ms = 100 }) is { Millis: 500, Responses: null }
            && AgentSpeed.FromWire(new AgentSpeed(5, 0, 7, 300, 4000, 2).ToWire()) == new AgentSpeed(5, 0, 7, 300, 4000, 2));

        var sessions = new AgentSessions();
        check("TurnSpeed: a speed for a session BrimDeck does not know goes nowhere", sessions.Speed(Agent(null, speed: wire)) == TurnSpeedResult.NoSession);
        sessions.Apply(Agent("working", title: "first", turn: "t1"), t0);
        sessions.Apply(Agent("done"), t0.AddMinutes(1));
        sessions.Apply(Agent("working", title: "second"), t0.AddMinutes(2));
        var turns = sessions.Find("mytool", "s1")!.Turns;
        check("TurnSpeed: a turn keeps the TurnId of the report that started it, else gets one of BrimDeck's own",
            turns.Count == 2 && turns[0].Id == "t1" && turns[1].Id is { Length: > 0 } own && own != "t1");

        // By TurnId, a turn before the last; without it, the last; a state alone is left as it was.
        bool byId = sessions.Apply(Agent(null, turn: "t1", speed: wire), t0.AddMinutes(3), out bool accepted);
        var after = sessions.Find("mytool", "s1")!;
        check("TurnSpeed: a speed by TurnId goes to that turn and changes no state",
            byId && !accepted && after.State == AgentState.Working && after.Turns[0].Speed is { Output: 1200, Millis: 12000, Responses: 3 } && after.Turns[1].Speed is null
            && after.Turns[0].SpeedSource == AgentSourceKinds.Hook);
        sessions.Apply(Agent(null, speed: new NoticeTurnSpeed { Output = 50, Ms = 1000 }), t0.AddMinutes(3));
        check("TurnSpeed: a speed without TurnId goes to the session's last turn", sessions.Find("mytool", "s1")!.Turns[1].Speed is { Output: 50, Millis: 1000 });
        check("TurnSpeed: a speed for a turn not known is refused", sessions.Speed(Agent(null, turn: "t9", speed: wire)) == TurnSpeedResult.NoTurn);

        // BrimDeck's own reading of the records is weaker than what a hook or a script reports, and gives way to it.
        var read = new NoticeTurnSpeed { Output = 999, Ms = 9000 };
        check("TurnSpeed: what BrimDeck reads from the records does not replace a reported speed",
            sessions.Speed(Agent(null, turn: "t1", speed: read, source: AgentSourceKinds.Transcript)) == TurnSpeedResult.Kept
            && sessions.Find("mytool", "s1")!.Turns[0].Speed is { Output: 1200 });
        sessions.Apply(Agent("working", title: "third", turn: "t3"), t0.AddMinutes(4));
        check("TurnSpeed: a reported speed replaces one read from the records",
            sessions.Speed(Agent(null, turn: "t3", speed: read, source: AgentSourceKinds.Transcript)) == TurnSpeedResult.Changed
            && sessions.Speed(Agent(null, turn: "t3", speed: wire)) == TurnSpeedResult.Changed
            && sessions.Find("mytool", "s1")!.Turns[^1] is { Speed.Output: 1200, SpeedSource: AgentSourceKinds.Hook });

        // A report that ends the turn and gives its speed: the speed goes to the turn it ended.
        sessions.Apply(Agent("done", speed: new NoticeTurnSpeed { Output = 70, Ms = 7000 }), t0.AddMinutes(5));
        check("TurnSpeed: a report with a state and a speed changes the state first", sessions.Find("mytool", "s1")!.Turns[^1] is { End: AgentTurnEnd.Done, Speed.Output: 70 });

        // A tool's hooks in Claude Code's format: a speed in an event's input goes with its report; without one, there is none.
        static AgentHookPlan Hook(string json) { using var input = JsonDocument.Parse(json); return AgentHook.Plan(AgentHookFormats.Claude, "my-agent", "My Agent", input.RootElement.Clone(), true); }
        var stop = Hook("""{"hook_event_name":"Stop","session_id":"h1","last_assistant_message":"ok","turn_speed":{"output_tokens":1840,"gen_ms":19200,"responses":3,"cache_read":800}}""");
        var plain = Hook("""{"hook_event_name":"PostToolUse","session_id":"h1","tool_name":"Bash","tool_input":{"command":"ls"}}""");
        var bad = Hook("""{"hook_event_name":"PostToolUse","session_id":"h1","tool_name":"Bash","tool_input":{"command":"ls"},"turn_speed":{"output_tokens":"1840","gen_ms":19200}}""");
        var noGen = Hook("""{"hook_event_name":"PostToolUse","session_id":"h1","tool_name":"Bash","tool_input":{"command":"ls"},"turn_speed":{"output_tokens":5}}""");
        check("brim hook: turn_speed in an event's input goes with its report; none, or one not whole numbers, gives no speed",
            stop.Report is { State: "done", TurnId: null, TurnSpeed: { Output: 1840, Ms: 19200, Responses: 3, CacheRead: 800, Input: null } }
            && plain.Report is { TurnSpeed: null } && bad.Report is { TurnSpeed: null } && noGen.Report is { TurnSpeed: null });
        var hooked = new AgentSessions();
        hooked.Apply(Hook("""{"hook_event_name":"UserPromptSubmit","session_id":"h1","prompt":"go"}""").Report!, t0);
        hooked.Apply(stop.Report!, t0.AddMinutes(1));
        check("brim hook: the speed a hook gives shows on the turn the event ends, from the hook",
            hooked.Find("my-agent", "h1")!.Turns[^1] is { End: AgentTurnEnd.Done, Speed: { Output: 1840, Millis: 19200 }, SpeedSource: AgentSourceKinds.Hook }
            && !AgentSpeedFeeds.Supports("my-agent"));

        // brim agent report.
        static NotifyCommand Brim(params string[] args) => BrimCommandLine.Parse(args);
        var alone = Brim("agent", "report", "--tool", "My Tool", "--session", "s1", "--turn", "t1", "--output-tokens", "1200", "--gen-ms", "12000", "--responses", "3", "--cache-read", "800");
        var both = Brim("agent", "report", "--tool", "My Tool", "--session", "s1", "--state", "done", "--output-tokens", "5", "--gen-ms", "100");
        check("brim agent report: --output-tokens and --gen-ms report a turn's speed, with or without --state",
            alone is { Kind: NotifyCommandKind.Send, Message: { State: null, TurnId: "t1", TurnSpeed: { Output: 1200, Ms: 12000, Responses: 3, CacheRead: 800, Input: null } } }
            && both is { Kind: NotifyCommandKind.Send, Message: { State: "done", TurnSpeed.Output: 5 } } && NoticeProtocol.Validate(alone.Message!) is null);
        check("brim agent report: a speed needs both --output-tokens and --gen-ms, the counts need them, and a report needs a state or a speed",
            Brim("agent", "report", "--tool", "T", "--session", "s", "--output-tokens", "5").Kind == NotifyCommandKind.Error
            && Brim("agent", "report", "--tool", "T", "--session", "s", "--gen-ms", "5").Kind == NotifyCommandKind.Error
            && Brim("agent", "report", "--tool", "T", "--session", "s", "--state", "working", "--responses", "2").Kind == NotifyCommandKind.Error
            && Brim("agent", "report", "--tool", "T", "--session", "s").Kind == NotifyCommandKind.Error
            && Brim("agent", "report", "--tool", "T", "--session", "s", "--output-tokens", "5", "--gen-ms", "0").Kind == NotifyCommandKind.Error
            && Brim("agent", "report", "--tool", "T", "--session", "s", "--output-tokens", "-5", "--gen-ms", "10").Kind == NotifyCommandKind.Error
            && Brim("agent", "report", "--tool", "T", "--session", "s", "--output-tokens", "1.5", "--gen-ms", "10").Kind == NotifyCommandKind.Error);
    }

    // The WSL agent times the turns of the distribution's Claude Code and Codex sessions from their records on the Linux side, and
    // sends each speed that changed as a report of the session's last turn (WslSpeedWatcher).
    private static void Wsl(Action<string, bool> check)
    {
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck-WslSpeed-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var transcript = Path.Combine(folder, "claude.jsonl");
            var rollout = Path.Combine(folder, "rollout.jsonl");
            File.WriteAllText(transcript, "");
            File.WriteAllText(rollout, "");
            var watcher = new WslSpeedWatcher(_ => true, (session, _) => session == "cx" ? rollout : null);
            var t0 = Time(0, 0);
            NoticeMessage Report(string harness, string session, string state, string? title = null)
                => new() { Type = NoticeTypes.Agent, AppId = harness, AppName = harness, Session = session, State = state, Title = title, Transcript = harness == "claude" ? transcript : null };

            check("WslSpeed: supported JSONL harnesses are registered and unsupported ones excluded",
                WslSpeedWatcher.Reads("claude") && WslSpeedWatcher.Reads("codex")
                && WslSpeedWatcher.Reads("copilot") && WslSpeedWatcher.Reads("kimi")
                && WslSpeedWatcher.Reads("codeagent") && WslSpeedWatcher.Reads("codebuddy")
                && WslSpeedWatcher.Reads("commandcode") && WslSpeedWatcher.Reads("qoder") && WslSpeedWatcher.Reads("qoder-cn")
                && !WslSpeedWatcher.Reads("cursor") && !WslSpeedWatcher.Reads("windsurf"));
            watcher.Observe(Report("cursor", "x", "working", "go"), t0);
            check("WslSpeed: nothing is timed before a turn starts", !watcher.HasWanted(t0));

            watcher.Observe(Report("claude", "cl", "working", "fix"), t0);
            File.AppendAllLines(transcript, [ClaudeLine("api-request", 0, 1), Assistant(0, 5, "m1", "end_turn", 400, input: 3, read: 900)]);
            var first = watcher.Poll(Time(0, 6));
            check("WslSpeed: a turn's speed is sent as a report of the session's last turn, from the transcript the hooks named",
                watcher.HasWanted(Time(0, 6)) && first is [{ Message: { Type: NoticeTypes.Agent, AppId: "claude", Session: "cl", State: null, TurnId.Length: > 0, SourceKind: AgentSourceKinds.Transcript, TurnSpeed: { Output: 400, Ms: 4000, Responses: 1, Input: 3, CacheRead: 900 } } }]
                && NoticeProtocol.Validate(first[0].Message) is null);
            check("WslSpeed: a speed that did not change is not sent again", watcher.Poll(Time(0, 9)).Count == 0);

            File.AppendAllLines(transcript, [ClaudeLine("api-request", 0, 20), Assistant(0, 22, "m2", "end_turn", 200)]);
            watcher.Observe(Report("claude", "cl", "done"), Time(0, 23));
            var settled = watcher.Poll(Time(0, 25));
            check("WslSpeed: the turn is read until TurnSettle after it ended",
                settled is [{ Message.TurnSpeed: { Output: 600, Responses: 2 } }] && !watcher.HasWanted(Time(0, 23) + TranscriptSpeed.TurnSettle + TimeSpan.FromSeconds(1)));

            // A new prompt: a speed read for the turn before is no longer current, and the new turn counts only its own responses.
            watcher.Observe(Report("claude", "cl", "working", "next"), Time(1, 0));
            check("WslSpeed: a speed read for the turn before a new prompt is not sent", !watcher.IsCurrent(settled[0].Key, settled[0].Generation));
            File.AppendAllLines(transcript, [ClaudeLine("api-request", 1, 1), Assistant(1, 3, "m3", "end_turn", 100)]);
            check("WslSpeed: the next turn counts its own responses only", watcher.Poll(Time(1, 4)) is [{ Message.TurnSpeed: { Output: 100, Ms: 2000, Responses: 1 } }]);

            // Codex: the rollout found by the session's id.
            watcher.Observe(Report("codex", "cx", "working", "build"), t0);
            File.AppendAllLines(rollout, [
                CodexLine(0, 0, "event_msg", "{\"type\":\"user_message\"}"),
                CodexLine(0, 1, "response_item", "{\"type\":\"reasoning\"}"),
                CodexLine(0, 4, "token_usage_record", "{\"response_id\":\"r1\",\"usage\":{\"input_tokens\":50,\"cached_input_tokens\":20,\"output_tokens\":90}}")]);
            check("WslSpeed: Codex's rollout is found by the session's id",
                watcher.Poll(Time(0, 5)).Where(n => n.Message.AppId == "codex").ToList() is [{ Message: { Session: "cx", TurnSpeed: { Output: 90, Ms: 4000, Input: 30, CacheRead: 20 } } }]);

            // P0 regressions: WorkingSilence eviction (no permanent polling after crash), Paused ignored, Subagent/LateHook guards, Rollback, TurnId catch-up.
            var guardWatcher = new WslSpeedWatcher(_ => true, (_, _) => null);
            guardWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "paused-s", State = AgentSessionStates.Paused }, t0);
            check("WslSpeed: Paused does not start a timed turn", !guardWatcher.HasWanted(t0));

            var rolled = guardWatcher.ObserveTracked(Report("claude", "crash-s", "working", "run"), t0);
            check("WslSpeed: active session expires after WorkingSilence so crashed processes stop polling",
                rolled is not null && guardWatcher.HasWanted(t0 + TimeSpan.FromMinutes(5))
                && !guardWatcher.HasWanted(t0 + WslTranscriptWatcher.WorkingSilence + TimeSpan.FromSeconds(1)));
            guardWatcher.Rollback(rolled!);
            check("WslSpeed: Rollback reverts an unsent or refused report", !guardWatcher.HasWanted(t0));

            guardWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "sub-s", State = AgentSessionStates.Working, Title = "t1", TurnId = "turn-1", Call = "c1" }, t0);
            guardWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "sub-s", State = AgentSessionStates.Done, TurnId = "turn-1" }, Time(0, 10));
            guardWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "sub-s", State = AgentSessionStates.Working, SubagentId = "bg-1" }, Time(0, 30));
            guardWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "sub-s", State = AgentSessionStates.Working, Call = "c1" }, Time(0, 35));
            check("WslSpeed: Subagent pings and late Call hooks do not reopen a finished turn",
                !guardWatcher.HasWanted(Time(0, 10) + TranscriptSpeed.TurnSettle + TimeSpan.FromSeconds(1)));

            // Previous-turn catch-up when a new prompt arrives within TurnSettle of an explicit TurnId turn.
            var catchFile = Path.Combine(folder, "catchup.jsonl");
            File.WriteAllText(catchFile, "");
            var catchWatcher = new WslSpeedWatcher(_ => true);
            catchWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "cu", State = AgentSessionStates.Working, Title = "first", TurnId = "t1", Transcript = catchFile }, Time(0, 0));
            catchWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "cu", State = AgentSessionStates.Done, TurnId = "t1", Transcript = catchFile }, Time(0, 5));
            catchWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "cu", State = AgentSessionStates.Working, Title = "second", TurnId = "t2", Transcript = catchFile }, Time(0, 8));
            File.AppendAllLines(catchFile, [
                ClaudeLine("api-request", 0, 1), Assistant(0, 4, "m-t1", "end_turn", 300),
                ClaudeLine("api-request", 0, 9), Assistant(0, 11, "m-t2", "end_turn", 150)
            ]);
            var both = catchWatcher.Poll(Time(0, 12));
            check("WslSpeed: previous turn with explicit TurnId receives late catch-up alongside current turn",
                both.Any(n => n.Message is { TurnId: "t1", TurnSpeed: { Output: 300 } })
                && both.Any(n => n.Message is { TurnId: "t2", TurnSpeed: { Output: 150 } }));

            // Ordinary hooks don't provide turn ids. Pass the observed frames through the same wire as AgentHost.
            var hooks = new WslSpeedWatcher(_ => true);
            var sessions = new AgentSessions();
            NoticeMessage Receive(NoticeMessage frame)
            {
                var message = NoticeProtocol.Deserialize(NoticeProtocol.Serialize(frame))!;
                message.Distro = "Ubuntu";
                return message;
            }
            void SendHook(string evt, string prompt, int second)
            {
                var input = JsonSerializer.SerializeToElement(new { hook_event_name = evt, session_id = "hook-session", prompt, transcript_path = catchFile });
                var report = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", input, true).Report!;
                hooks.ObserveTracked(report, Time(0, second));
                sessions.Apply(Receive(report), Time(0, second));
            }
            SendHook("UserPromptSubmit", "first", 0);
            SendHook("Stop", "", 5);
            SendHook("UserPromptSubmit", "second", 8);
            foreach (var frame in hooks.Poll(Time(0, 12))) sessions.Apply(Receive(frame.Message), Time(0, 12));
            check("WslSpeed: ordinary hooks without ids preserve both turns across the wire",
                sessions.All.Single().Turns is [{ Speed.Output: 300 }, { Speed.Output: 150 }]);

            var pricedFile = Path.Combine(folder, "priced.jsonl");
            File.WriteAllLines(pricedFile, [ClaudeLine("api-request", 0, 1),
                ClaudeLine("assistant", 0, 4, """ ,"message":{"id":"priced","model":"test-turn","stop_reason":"end_turn","usage":{"input_tokens":100,"output_tokens":50,"speed":"fast","cache_creation_input_tokens":10,"cache_creation":{"ephemeral_1h_input_tokens":7}}}""")]);
            var priced = new WslSpeedWatcher(File.Exists);
            var start = Report("claude", "priced", "working", "go");
            start.Transcript = pricedFile;
            priced.Observe(start, t0);
            var fromWsl = Receive(priced.Poll(Time(0, 6)).Single().Message).TurnSpeed!;
            using var prices = new BrimDeck.Core.Pricing(folder);
            prices.TrySetManual("test-turn", new BrimDeck.Core.TokenPrices(1, 2, 0.5m, 1, 2), false, out _);
            var local = Read(TranscriptSpeed.Form.Claude, File.ReadAllLines(pricedFile));
            var turn = new AgentTurn("go", t0, Time(0, 5), AgentTurnEnd.Done, "");
            var localCost = AgentTurnUsage.Measure(local.Timed(), turn, null, Time(0, 6), prices)?.CostUsd;
            check("WslSpeed: fast mode and hour-long writes survive the wire and use the local pricing rules",
                fromWsl.Request is { Fast: true, CacheWriteHour: 7 } && fromWsl.Request.End == Time(0, 4)
                && NoticeProtocol.TurnSpeedValid(fromWsl) && localCost > 0
                && AgentTurnUsage.ReportCost(fromWsl, Time(0, 6), prices) == localCost);
            fromWsl.Request = new(Time(0, 4), 11, false);
            check("WslSpeed: hourly cache writes cannot exceed the total", !NoticeProtocol.TurnSpeedValid(fromWsl));
            var peak = new DateTimeOffset(2026, 12, 16, 3, 59, 59, TimeSpan.Zero);
            var offPeak = peak.AddSeconds(2);
            var timedCost = new NoticeTurnSpeed { Responses = 1, Model = "deepseek-flash", Output = 100, Ms = 1000, Request = new(peak, 0, false) };
            var cost = AgentTurnUsage.ReportCost(timedCost, offPeak, prices);
            timedCost.Request = null;
            check("WslSpeed: use the completion time across peak boundaries, fall back for older senders",
                cost > 0 && cost == 2 * AgentTurnUsage.ReportCost(timedCost, offPeak, prices));
            timedCost.Responses = 2;
            check("WslSpeed: no per-request price for aggregate counts", AgentTurnUsage.ReportCost(timedCost, offPeak, prices) is null);

            // CodexRollouts.Find timezone midnight crossover (UTC brimdeck-agent vs UTC+8 user shell).
            string tzCodexHome = Path.Combine(folder, "codex-tz");
            var today = new DateTime(2026, 12, 20);
            var tomorrow = today.AddDays(1);
            string tomorrowDir = Path.Combine(tzCodexHome, "sessions", tomorrow.ToString("yyyy"), tomorrow.ToString("MM"), tomorrow.ToString("dd"));
            Directory.CreateDirectory(tomorrowDir);
            string tomorrowRollout = Path.Combine(tomorrowDir, "rollout-2026-12-21T00-05-00-abcd1234-ef56.jsonl");
            File.WriteAllText(tomorrowRollout, "");
            check("WslSpeed: CodexRollouts.Find checks today+1 for UTC vs UTC+N midnight crossover",
                CodexRollouts.Find("abcd1234-ef56", today, tzCodexHome) == tomorrowRollout);

            // Broad WSL JSONL coverage: Copilot, Kimi, CodeAgent, CodeBuddy, CommandCode, Qoder CLI.
            string wslHome = Path.Combine(folder, "wsl-home");
            Directory.CreateDirectory(wslHome);
            var multiWatcher = new WslSpeedWatcher(_ => true, userHome: wslHome, env: _ => null);

            // 1) Copilot
            string cpId = "11111111-2222-3333-4444-555555555555";
            string cpDir = Path.Combine(wslHome, ".copilot", "session-state", cpId);
            var delayed = new WslSpeedWatcher(File.Exists, userHome: wslHome, env: _ => null);
            delayed.Observe(Report("copilot", cpId, "working", "run"), t0);
            bool initiallyMissing = delayed.Poll(Time(0, 3)).Count == 0;
            delayed.Observe(Report("copilot", cpId, "done"), Time(0, 5));
            delayed.Poll(Time(0, 6));
            Directory.CreateDirectory(cpDir);
            File.WriteAllText(Path.Combine(cpDir, "events.jsonl"),
                $$$$"""{"type":"session.usage_record","id":"late","timestamp":"{{{{Time(0, 5).ToUnixTimeSeconds()}}}}","data":{"usage":{"inputTokens":"90","outputTokens":"200","duration":"2500","timeToFirstTokenMs":"500"}}}""" + "\n");
            check("WslSpeed: a short turn retries a missing log during settle and accepts string counts and Unix seconds",
                initiallyMissing && delayed.Poll(Time(0, 9)) is [{ Message.TurnSpeed: { Input: 90, Output: 200, Timing.FirstTokenMs: 500 } }]);
            File.WriteAllLines(Path.Combine(cpDir, "events.jsonl"), [
                $$$$"""{"type":"session.usage_record","id":"ev1","timestamp":"{{{{Time(0, 5):O}}}}","data":{"usage":{"serviceRequestId":"req-cp1","model":"gpt-5.4","inputTokens":120,"cacheReadTokens":20,"cacheWriteTokens":0,"outputTokens":250,"duration":2500,"timeToFirstTokenMs":500}}}"""
            ]);
            multiWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "copilot", Session = cpId, State = AgentSessionStates.Working, Title = "cp" }, Time(0, 0));

            // 2) Kimi
            string kmDir = Path.Combine(wslHome, ".kimi-code", "sessions", "ws1", "session_km1", "agents", "main");
            Directory.CreateDirectory(kmDir);
            long kmBegin = Time(0, 1).ToUnixTimeMilliseconds(), kmEnd = Time(0, 4).ToUnixTimeMilliseconds();
            File.WriteAllLines(Path.Combine(kmDir, "wire.jsonl"), [
                $$$$"""{"type":"context.append_loop_event","time":{{{{kmBegin}}}},"agentId":"main","event":{"type":"step.begin","turnId":"1","step":1}}""",
                $$$$"""{"type":"usage.record","time":{{{{kmEnd}}}},"agentId":"main","model":"moonshot/kimi-k3","usage":{"inputOther":80,"output":300,"inputCacheRead":10,"inputCacheCreation":0}}""",
                $$$$"""{"type":"context.append_loop_event","time":{{{{kmEnd}}}},"agentId":"main","event":{"type":"step.end","turnId":"1","step":1,"finishReason":"stop","llmFirstTokenLatencyMs":400,"llmStreamDurationMs":2600,"usage":{"inputOther":80,"output":300,"inputCacheRead":10,"inputCacheCreation":0}}}"""
            ]);
            multiWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "kimi", Session = "session_km1", State = AgentSessionStates.Working, Title = "km" }, Time(0, 0));

            // 3) CodeAgent
            string caProj = Path.Combine(wslHome, ".cac", "projects", "p1");
            string caObs = Path.Combine(caProj, "ca-session-1", "observability");
            Directory.CreateDirectory(caObs);
            string caFile = Path.Combine(caProj, "ca-session-1.jsonl");
            File.WriteAllLines(caFile, ["""{"type":"assistant","message":{"id":"ca-m1","model":"claude-sonnet-4","stop_reason":"end_turn"}}"""]);
            File.WriteAllLines(Path.Combine(caObs, "obs.jsonl"), [
                $$$"""{"type":"query-metrics","message_id":"ca-m1","model":"claude-sonnet-4","stop_reason":"end_turn","duration_ms":2000,"ttft_ms":300,"timestamp":"{{{Time(0, 4):O}}}","usage":{"input_tokens":40,"cache_creation_input_tokens":0,"cache_read_input_tokens":10,"output_tokens":180}}"""
            ]);
            multiWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "codeagent", Session = "ca-session-1", State = AgentSessionStates.Working, Title = "ca", Transcript = caFile }, Time(0, 0));

            // 4) CodeBuddy
            string cbProj = Path.Combine(wslHome, ".codebuddy", "projects", "p1");
            Directory.CreateDirectory(cbProj);
            File.WriteAllLines(Path.Combine(cbProj, "cb-session-1.jsonl"), [
                $$$$"""{"type":"message","role":"assistant","timestamp":"{{{{Time(0, 4):O}}}}","providerData":{"messageId":"cb-m1","stepSeq":1,"model":"glm-4.7","rawUsage":{"prompt_tokens":100,"completion_tokens":220,"model_calls":[{"result":"success","duration_ms":2200,"time_to_first_token_ms":200}]}}}"""
            ]);
            multiWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "codebuddy", Session = "cb-session-1", State = AgentSessionStates.Working, Title = "cb" }, Time(0, 0));

            // 5) CommandCode
            string ccProj = Path.Combine(wslHome, ".commandcode", "projects", "p1");
            Directory.CreateDirectory(ccProj);
            File.WriteAllLines(Path.Combine(ccProj, "cc-session-1.jsonl"), [
                $$$"""{"type":"message","timestamp":"{{{Time(0, 1):O}}}","message":{"role":"user","meta":{"source":"user","createdAt":{{{Time(0, 1).ToUnixTimeMilliseconds()}}} } } }""",
                $$$"""{"type":"message","timestamp":"{{{Time(0, 4):O}}}","model":"claude-opus-4","message":{"role":"assistant","meta":{"source":"model","messageId":"cc-m1","createdAt":{{{Time(0, 4).ToUnixTimeMilliseconds()}}} } },"usage":{"inputTokens":90,"outputTokens":270,"cacheReadTokens":30,"cacheWriteTokens":10,"costUsd":0.0125}}"""
            ]);
            multiWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "commandcode", Session = "cc-session-1", State = AgentSessionStates.Working, Title = "cc" }, Time(0, 0));

            // 6) Qoder CLI
            string qdProj = Path.Combine(wslHome, ".qoder", "projects", "p1");
            string qdSegs = Path.Combine(wslHome, ".qoder", "logs", "sessions", "p1", "qd-session-1", "segments");
            Directory.CreateDirectory(qdProj);
            Directory.CreateDirectory(qdSegs);
            string qdFile = Path.Combine(qdProj, "qd-session-1.jsonl");
            File.WriteAllLines(qdFile, [
                $$$$"""{"type":"assistant","sessionId":"qd-session-1","timestamp":"{{{{Time(0, 4):O}}}}","message":{"id":"qd-m1","model":"qwen3-coder","stop_reason":"end_turn","usage":{"input_tokens":60,"cache_creation_input_tokens":0,"cache_read_input_tokens":15,"output_tokens":160}}}"""
            ]);
            File.WriteAllLines(Path.Combine(qdSegs, "seg-1.jsonl"), [
                $$$"""{"type":"turn.started","ts":"{{{Time(0, 1):O}}}","turn_id":"qt1","seq":1,"data":{"is_subagent":false}}""",
                $$$"""{"type":"loop.iteration.started","ts":"{{{Time(0, 1):O}}}","turn_id":"qt1","loop_id":"ql1","seq":2,"data":{"request_index":1}}""",
                $$$"""{"type":"loop.iteration.finished","ts":"{{{Time(0, 5):O}}}","turn_id":"qt1","loop_id":"ql1","seq":3,"data":{"request_index":1,"reason":"end_turn"}}""",
                $$$"""{"type":"turn.finished","ts":"{{{Time(0, 5):O}}}","turn_id":"qt1","seq":4,"data":{"reason":"end_turn"}}"""
            ]);
            multiWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "qoder", Session = "qd-session-1", State = AgentSessionStates.Working, Title = "qd", Transcript = qdFile }, Time(0, 0));

            var multiNotices = multiWatcher.Poll(Time(0, 6));
            check("WslSpeed: Copilot, Kimi, CodeAgent, CodeBuddy, CommandCode and Qoder CLI report speed, Model, Timing and CostUsd",
                multiNotices.Any(n => n.Message is { AppId: "copilot", TurnSpeed: { Output: 250, Ms: 2500, Model: "gpt-5.4", Timing: { FirstTokenMs: 500, StreamMs: 2000 } } })
                && multiNotices.Any(n => n.Message is { AppId: "kimi", TurnSpeed: { Output: 300, Ms: 3000, Model: "kimi-k3", Timing: { FirstTokenMs: 400, StreamMs: 2600 } } })
                && multiNotices.Any(n => n.Message is { AppId: "codeagent", TurnSpeed: { Output: 180, Ms: 2000, Model: "claude-sonnet-4", Timing: { FirstTokenMs: 300, StreamMs: 1700 } } })
                && multiNotices.Any(n => n.Message is { AppId: "codebuddy", TurnSpeed: { Output: 220, Ms: 2200, Model: "glm-4.7", Timing: { FirstTokenMs: 200, StreamMs: 2000 } } })
                && multiNotices.Any(n => n.Message is { AppId: "commandcode", TurnSpeed: { Output: 270, Ms: 3000, Model: "claude-opus-4", CostUsd: 0.0125m } })
                && multiNotices.Any(n => n.Message is { AppId: "qoder", TurnSpeed: { Output: 160, Ms: 3000, Model: "qwen3-coder" } }));

            var unix = new CopilotLineSpeed();
            unix.Add($$$$"""{"type":"session.usage_record","id":"ms","timestamp":{{{{Time(0, 5).ToUnixTimeMilliseconds()}}}},"data":{"usage":{"outputTokens":100,"duration":2500,"reasoningTokens":25,"reasoningEffort":"medium"}}}""");
            check("Copilot speed reads numeric Unix milliseconds, the thinking tokens and the effort", unix.Timed().SingleOrDefault() is { ThinkingTokens: 25, Effort: "medium" } one && one.End == Time(0, 5));

            // Protocol symmetry: AgentHook.TurnSpeedOf and BrimCommandLine support model, cost_usd, ttft_ms, stream_ms,
            // and default Responses=1 when timing is provided without an explicit response count.
            using var hookDoc = System.Text.Json.JsonDocument.Parse("""{"hook_event_name":"Stop","session_id":"dsh-1","turn_speed":{"output_tokens":320,"gen_ms":2400,"responses":2,"input_tokens":100,"cache_write":10,"cache_read":40,"model":"deepseek-chat","cost_usd":0.0042,"ttft_ms":400,"stream_ms":2000,"timing_samples":2}}""");
            var hookSpeed = AgentHook.TurnSpeedOf(hookDoc.RootElement);
            using var hookNoRespDoc = System.Text.Json.JsonDocument.Parse("""{"hook_event_name":"Stop","session_id":"dsh-2","turn_speed":{"output_tokens":10,"gen_ms":1000,"ttft_ms":100}}""");
            var hookNoResp = AgentHook.TurnSpeedOf(hookNoRespDoc.RootElement);
            var cliCmd = BrimCommandLine.Parse(["agent", "report", "--tool", "dsh", "--session", "s1", "--output-tokens", "200", "--gen-ms", "2000", "--responses", "1", "--model", "deepseek-chat", "--ttft-ms", "300", "--stream-ms", "1700", "--cost-usd", "0.002"]);
            var cliNoResp = BrimCommandLine.Parse(["agent", "report", "--tool", "dsh", "--session", "s2", "--output-tokens", "200", "--gen-ms", "2000", "--ttft-ms", "300"]);
            static NotifyCommand Cost(string text) => BrimCommandLine.Parse(["agent", "report", "--tool", "dsh", "--session", "s2", "--output-tokens", "200", "--gen-ms", "2000", "--cost-usd", text]);
            check("Agent report rejects comma separators instead of multiplying costs",
                Cost("0,0125").Kind == NotifyCommandKind.Error && Cost("1,25").Kind == NotifyCommandKind.Error
                && Cost("-1").Kind == NotifyCommandKind.Error && Cost("0.0125").Message?.TurnSpeed?.CostUsd == .0125m);
            check("WslSpeed: AgentHook.TurnSpeedOf and BrimCommandLine support model, cost_usd, ttft_ms and default responses=1 with timing",
                hookSpeed is { Output: 320, Ms: 2400, Responses: 2, Model: "deepseek-chat", CostUsd: 0.0042m, Timing: { FirstTokenMs: 400, StreamMs: 2000, Samples: 2 } }
                && hookNoResp is { Output: 10, Ms: 1000, Responses: 1, Timing: { FirstTokenMs: 100, Samples: 1 } }
                && cliCmd is { Kind: NotifyCommandKind.Send, Message.TurnSpeed: { Output: 200, Ms: 2000, Model: "deepseek-chat", CostUsd: 0.002m, Timing: { FirstTokenMs: 300, StreamMs: 1700, Samples: 1 } } }
                && cliNoResp is { Kind: NotifyCommandKind.Send, Message.TurnSpeed: { Output: 200, Ms: 2000, Responses: 1, Timing: { FirstTokenMs: 300, Samples: 1 } } });

            // FindProjectJsonl must not truncate past 512 project folders, and QoderCliFeed must tolerate non-object message fields.
            string manyHome = Path.Combine(folder, "many-projects");
            string manyRoot = Path.Combine(manyHome, "projects");
            Directory.CreateDirectory(manyRoot);
            for (int p = 0; p < 520; p++) Directory.CreateDirectory(Path.Combine(manyRoot, $"proj-{p:D4}"));
            string deepFile = Path.Combine(manyRoot, "proj-0519", "deep-sess-1.jsonl");
            File.WriteAllText(deepFile, "");
            string badQoderFile = Path.Combine(qdProj, "qd-bad-01.jsonl");
            File.WriteAllLines(badQoderFile, [
                $$$$"""{"type":"assistant","sessionId":"qd-bad-01","timestamp":"{{{{Time(0, 4):O}}}}","message":"not-an-object"}"""
            ]);
            var badQoder = QoderCliFeed.Open(badQoderFile, "qd-bad-01", Path.Combine(wslHome, ".qoder"), _ => true);
            bool badQoderSafe = badQoder is not null && badQoder.Read(Time(0, 5)).Count() == 0;
            check("WslSpeed: FindProjectJsonl finds sessions beyond 512 folders and QoderCliFeed tolerates non-object message",
                WslSpeedFeeds.FindProjectJsonl("deep-sess-1", manyHome) == deepFile && badQoderSafe);

            // Catch-up speed notice for a superseded TurnId is flagged CatchUp=true so a later turn C does not drop it.
            string cuFile = Path.Combine(folder, "catchup-flag.jsonl");
            File.WriteAllText(cuFile, "");
            var cuWatcher = new WslSpeedWatcher(_ => true);
            cuWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "cu-1", State = AgentSessionStates.Working, Title = "A", TurnId = "turn-A", Transcript = cuFile }, Time(0, 0));
            cuWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "cu-1", State = AgentSessionStates.Done, TurnId = "turn-A", Transcript = cuFile }, Time(0, 5));
            cuWatcher.Observe(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "cu-1", State = AgentSessionStates.Working, Title = "B", TurnId = "turn-B", Transcript = cuFile }, Time(0, 6));
            File.WriteAllLines(cuFile, [
                $$$$"""{"type":"user","timestamp":"{{{{Time(0, 1):O}}}}","message":{"role":"user","content":"A"}}""",
                $$$$"""{"type":"assistant","timestamp":"{{{{Time(0, 4):O}}}}","message":{"id":"mA","model":"claude-sonnet-4","stop_reason":"end_turn","usage":{"input_tokens":10,"output_tokens":90}}}"""
            ]);
            var cuNotices = cuWatcher.Poll(Time(0, 7));
            check("WslSpeed: previous-turn catch-up marks CatchUp=true independently of newer turn generation",
                cuNotices is [{ CatchUp: true, Message: { TurnId: "turn-A", TurnSpeed.Output: 90 } }]);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
