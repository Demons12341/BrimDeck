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

            check("WslSpeed: only Claude Code's and Codex's records are read", WslSpeedWatcher.Reads("claude") && WslSpeedWatcher.Reads("codex") && !WslSpeedWatcher.Reads("cursor"));
            watcher.Observe(Report("cursor", "x", "working", "go"), t0);
            check("WslSpeed: nothing is timed before a turn starts", !watcher.HasWanted(t0));

            watcher.Observe(Report("claude", "cl", "working", "fix"), t0);
            File.AppendAllLines(transcript, [ClaudeLine("api-request", 0, 1), Assistant(0, 5, "m1", "end_turn", 400, input: 3, read: 900)]);
            var first = watcher.Poll(Time(0, 6));
            check("WslSpeed: a turn's speed is sent as a report of the session's last turn, from the transcript the hooks named",
                watcher.HasWanted(Time(0, 6)) && first is [{ Message: { Type: NoticeTypes.Agent, AppId: "claude", Session: "cl", State: null, TurnId: null, SourceKind: AgentSourceKinds.Transcript, TurnSpeed: { Output: 400, Ms: 4000, Responses: 1, Input: 3, CacheRead: 900 } } }]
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
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
