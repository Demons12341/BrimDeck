using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using ZstdSharp;
using BrimDeck.Protocol;

// Tests for Group C model output speed readers: Antigravity, Kimi Code, DeepSeek Harness, and Cursor / Grok Bot daemon log.
internal static class AgentSpeedGroupCTests
{
    private const string MainConv = "983ea7db-c9a3-49a5-a897-9bc324180606";
    private const string SubConv = "e6b93956-894f-44ea-a22c-ae70b0be5d9e";
    private const string MainGen1 = "ef200c55-3a8f-4c27-be39-ab5ae84fc4ba";
    private const string MainGen2 = "30cfcd87-c9e6-4cc0-a592-ecdf9eaef42a";
    private const string SubGen = "b7accaf9-ccb6-4c52-aff0-42a28e6fa512";

    public static void Run(string root, Action<string, bool> check)
    {
        check("AgentSpeedGroupC: AgentSpeedFeeds supports antigravity, cursor, kimi, dsh and grokbot",
            AgentSpeedFeeds.Supports("antigravity") && AgentSpeedFeeds.Supports("cursor")
            && AgentSpeedFeeds.Supports("kimi") && AgentSpeedFeeds.Supports("dsh") && AgentSpeedFeeds.Supports("grokbot"));

        TestAntigravity(root, check);
        TestKimi(root, check);
        TestDsh(root, check);
        TestAnysphereDaemon(root, check);
    }

    // ----- Antigravity -----

    private static void TestAntigravity(string root, Action<string, bool> check)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root, "ag-speed")).FullName;
        const string convId = "29e23244-30f2-4200-963c-c8e18ddf559d";
        var dbPath = Path.Combine(dir, convId + ".db");
        File.Delete(dbPath);
        IntPtr db = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(dbPath, out db, 6, IntPtr.Zero) != 0) { check("AntigravitySpeed: test db opens", false); return; }
            Exec(db, """
                CREATE TABLE gen_metadata (idx integer PRIMARY KEY, data blob);
                CREATE TABLE steps (
                    idx integer,
                    step_type integer NOT NULL DEFAULT 0,
                    status integer NOT NULL DEFAULT 0,
                    has_subtrajectory numeric NOT NULL DEFAULT false,
                    metadata blob,
                    PRIMARY KEY (idx)
                );
                CREATE INDEX idx_steps_status ON steps(status);
                CREATE INDEX idx_steps_step_type ON steps(step_type);
                """);

            long baseSec = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            // Step 1: DONE planner response (4.000s, 400 output -> 100 tok/s)
            InsertStep(db, 1, 15, 3, StepMeta(baseSec, 0, baseSec + 4, 0, input: 1000, output: 400, cw: 50, cr: 2000, id: "m1"));
            // Step 2: tool step without usage (DONE)
            InsertStep(db, 2, 21, 3, StepMeta(baseSec + 4, 0, null, 0, input: 0, output: 0, cw: 0, cr: 0, id: ""));
            // Step 3: ERROR response (status=7) must NOT be timed
            InsertStep(db, 3, 15, 7, StepMeta(baseSec + 10, 0, baseSec + 15, 0, input: 500, output: 200, cw: 0, cr: 0, id: "m_err"));
            // Step 4: checkpoint (type=23) without finished_generating_at must NOT be timed
            InsertStep(db, 4, 23, 3, StepMeta(baseSec + 16, 0, null, 0, input: 500, output: 300, cw: 0, cr: 0, id: "m_chk"));
            // Step 5: still GENERATING (status=8) -> not timed yet, holds cursor
            InsertStep(db, 5, 15, 8, StepMeta(baseSec + 20, 0, null, 0, input: 0, output: 0, cw: 0, cr: 0, id: ""));

            // Verify query plan uses INTEGER PRIMARY KEY search, never a full table scan.
            var plan = Rows(db, "EXPLAIN QUERY PLAN " + AntigravitySpeed.Query(0)).Select(r => r[3] ?? "").ToList();
            bool usesPk = plan.Count > 0 && plan.Any(p => p.Contains("INTEGER PRIMARY KEY", StringComparison.OrdinalIgnoreCase))
                && !plan.Any(p => p.StartsWith("SCAN ", StringComparison.Ordinal));
            check("AntigravitySpeed: incremental query uses INTEGER PRIMARY KEY index", usesPk);

            var places = MakePlaces(root, agFolders: [dir], query: (path, sql) => QueryPath(path, sql));
            var now = DateTimeOffset.FromUnixTimeSeconds(baseSec + 30);
            var target = new SpeedTarget("antigravity", convId, null, DateTimeOffset.FromUnixTimeSeconds(baseSec));
            var feed = AgentSpeedFeeds.Open(target, places, now);
            var first = feed?.Read(now).ToList() ?? [];
            var speed1 = TranscriptSpeed.Between(first, target.TurnStarted - TimeSpan.FromSeconds(5), now);
            check("AntigravitySpeed: reads done step, ignores error/checkpoint/generating steps",
                feed is not null && first.Count == 1
                && speed1 is { Input: 1000, CacheWrite: 50, CacheRead: 2000, Output: 400, Millis: 4000, Responses: 1 });

            // Finish step 5 (2.000s, 200 output) and bump mtime/wal so stamp changes.
            var meta5 = StepMeta(baseSec + 20, 0, baseSec + 22, 0, input: 300, output: 200, cw: 0, cr: 2400, id: "m2");
            Exec(db, $"UPDATE steps SET status = 3, metadata = X'{Convert.ToHexString(meta5)}' WHERE idx = 5;");
            // Duplicate message_id on step 6 must not double count.
            InsertStep(db, 6, 15, 3, StepMeta(baseSec + 23, 0, baseSec + 25, 0, input: 300, output: 200, cw: 0, cr: 2400, id: "m2"));
            File.SetLastWriteTimeUtc(dbPath, DateTime.UtcNow.AddSeconds(2));

            var second = feed!.Read(now.AddSeconds(5)).ToList();
            var speed2 = TranscriptSpeed.Between(second, target.TurnStarted - TimeSpan.FromSeconds(5), now.AddSeconds(10));
            check("AntigravitySpeed: picks up step once finished and deduplicates by message_id",
                second.Count == 2 && speed2 is { Input: 1300, CacheWrite: 50, CacheRead: 4400, Output: 600, Millis: 6000, Responses: 2 });

            check("AntigravitySpeed: Find rejects invalid session ids and wildcards",
                AntigravitySpeed.Find("*", [dir]) is null && AntigravitySpeed.Find("../x", [dir]) is null && AntigravitySpeed.Find(convId, [dir]) == dbPath);

            InsertStep(db, 0, 14, 3, StepMeta(baseSec - 1, 0, null, 0, 0, 0, 0, 0, ""));
            InsertStep(db, 7, 14, 3, StepMeta(baseSec + 26, 0, null, 0, 0, 0, 0, 0, ""));
            InsertStep(db, 8, 15, 3, StepMeta(baseSec + 27, 0, baseSec + 29, 0, 0, 50, 0, 0, "m3"));
            var fragments = Enumerable.Range(0, 20).Select(i => new AgentTurn("same", now.AddSeconds(i),
                i < 19 ? now.AddSeconds(i + 1) : null, i < 19 ? AgentTurnEnd.Done : AgentTurnEnd.Running, "") { Id = $"t{i}" }).ToList();
            var saved = new AgentSession("antigravity", "Antigravity", convId, AgentState.Working, "", "same", "",
                target.TurnStarted, now.AddSeconds(19)) { FirstPrompt = "first", Turns = fragments };
            List<AgentSession> sessions = [saved, saved with { Environment = AgentEnvironments.Wsl, Distro = "Ubuntu" }];
            AntigravityHistory.Repair(sessions, [dir], places.Desktop);
            AntigravityHistory.Repair(sessions, [dir], places.Desktop);
            check("Antigravity: repairs split history once, recovers evicted first prompt and measures each input separately",
                sessions[0].Turns is [{ Prompt: "first", End: AgentTurnEnd.Unknown, Speed: { Output: 600, Responses: 2 } },
                    { Id: "t19", End: AgentTurnEnd.Running, Speed: { Output: 50, Responses: 1 } }]
                && sessions[0].Since == target.TurnStarted.AddSeconds(26) && sessions[1].Turns.Count == 20);
            sessions = [saved with { Turns = [
                new("same", target.TurnStarted, now.AddSeconds(-4), AgentTurnEnd.Done, ""),
                new("same", now.AddSeconds(-4), now, AgentTurnEnd.Done, "")] }];
            AntigravityHistory.Repair(sessions, [dir], places.Desktop);
            check("Antigravity: equal prompts with distinct user inputs stay separate", sessions[0].Turns.Count == 2);

            // The second input was queued during m2. Its hook arrived after m3 completed.
            Exec(db, $"UPDATE steps SET metadata=X'{Convert.ToHexString(StepMeta(baseSec + 21, 0, null, 0, 0, 0, 0, 0, ""))}' WHERE idx=7;");
            var queued = new AgentTurn("next", now, null, AgentTurnEnd.Running, "");
            var previous = new AgentTurn("first", target.TurnStarted, now, AgentTurnEnd.Done, "");
            var native = new AntigravitySpeed(dbPath, places.Desktop);
            _ = native.Read(now).ToList();
            check("Antigravity: step order assigns an overlapping response and a delayed hook to the right inputs",
                native.Measure(previous, null) is { Speed: { Responses: 2, Output: 600 } }
                && native.Measure(queued, previous) is { Speed: { Responses: 1, Output: 50 } });
            var late = previous with { Id = "late", StartedAt = target.TurnStarted.AddSeconds(15), EndedAt = null,
                End = AgentTurnEnd.Running, Speed = speed2, SpeedSource = AgentSourceKinds.Transcript };
            var running = saved with { Turns = [late], Since = late.StartedAt };
            var live = new AgentSessions();
            live.Restore([running], now.AddMinutes(1), TimeSpan.FromHours(1));
            var original = target.TurnStarted.AddSeconds(-1);
            check("Antigravity: a late hook uses the native input time for both the live timer and the turn",
                native.Measure(late, null) is { } measured && measured.StartedAt == original
                && !live.CorrectTurnStart(saved.Key, "other", original)
                && live.CorrectTurnStart(saved.Key, "late", measured.StartedAt)
                && live.All.Single().Since == original && live.All.Single().Turns.Single().StartedAt == original);
            sessions = [running];
            AntigravityHistory.Repair(sessions, [dir], places.Desktop);
            check("Antigravity: a full speed sample confirms the start of a previously saved late turn",
                sessions[0].Since == original && sessions[0].Turns.Single().StartedAt == original);
            sessions = [saved with { Turns = [previous, queued] }];
            AntigravityHistory.Repair(sessions, [dir], places.Desktop);
            check("Antigravity: restores queued inputs without mixing their speeds",
                sessions[0].Turns is [{ Speed.Output: 600 }, { Speed.Output: 50 }] && sessions[0].Since == target.TurnStarted.AddSeconds(21));

            // A late generation row, with a streamed duration under 500 ms and no seconds field.
            var usage = new MemoryStream();
            WriteBytes(usage, 7, Encoding.UTF8.GetBytes("m3"));
            var chat = new MemoryStream();
            WriteBytes(chat, 4, usage.ToArray());
            WriteBytes(chat, 11, Timestamp(1, 750_000_000));
            var stream = new MemoryStream();
            WriteVarintField(stream, 2, 250_000_000);
            WriteBytes(chat, 12, stream.ToArray());
            var gen = new MemoryStream();
            WriteBytes(gen, 1, chat.ToArray());
            Exec(db, $"INSERT INTO gen_metadata VALUES(0,X'{Convert.ToHexString(gen.ToArray())}');");
            File.SetLastWriteTimeUtc(dbPath, DateTime.UtcNow.AddSeconds(5));
            _ = native.Read(now).ToList();
            check("Antigravity: late generation metadata joins by message id without changing request boundaries",
                native.Measure(queued, previous) is { Speed: { PerSecond: 200, AverageFirstTokenMs: 1750, Millis: 2000 } }
                && native.Measure(previous, null) is { Speed.Timing: null });
            AntigravityHistory.Repair(sessions, [dir], places.Desktop);
            check("Antigravity: saved speed gains timing from the exact same responses",
                sessions[0].Turns[^1].Speed is { PerSecond: 200, AverageFirstTokenMs: 1750 });
        }
        finally
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
            File.Delete(dbPath);
        }
    }

    // ----- Kimi Code -----

    private static void TestKimi(string root, Action<string, bool> check)
    {
        var kimiHome = Directory.CreateDirectory(Path.Combine(root, "kimi-custom")).FullName;
        const string sid = "session_83d3c36e-6264-48b1-8dae-a3df4f5ea8de";
        var mainDir = Directory.CreateDirectory(Path.Combine(kimiHome, "sessions", "wm_test", sid, "agents", "main")).FullName;
        var subDir = Directory.CreateDirectory(Path.Combine(kimiHome, "sessions", "wm_test", sid, "agents", "agent-1")).FullName;
        var mainWire = Path.Combine(mainDir, "wire.jsonl");
        var subWire = Path.Combine(subDir, "wire.jsonl");

        long t0 = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        // Subagent wire has huge tokens that must NOT be read for main session.
        File.WriteAllText(subWire,
            $$$"""{"type":"context.append_loop_event","agentId":"agent-1","time":{{{t0}}},"event":{"type":"step.begin","turnId":0,"step":1}}""" + "\n" +
            $$$"""{"type":"context.append_loop_event","agentId":"agent-1","time":{{{t0 + 1000}}},"event":{"type":"step.end","turnId":0,"step":1,"finishReason":"end_turn","usage":{"inputOther":1,"output":99999,"inputCacheRead":0,"inputCacheCreation":0},"llmFirstTokenLatencyMs":100,"llmStreamDurationMs":900}}""" + "\n");

        // Step 1: starts at t0, usage.record at t0+2005 (before 8s tool run), step.end at t0+10005 with exact ttft(500)+stream(1500)=2000ms.
        File.WriteAllText(mainWire,
            $$$"""{"type":"context.append_loop_event","agentId":"main","time":{{{t0}}},"event":{"type":"step.begin","turnId":0,"step":1}}""" + "\n" +
            $$$"""{"type":"usage.record","agentId":"main","model":"kimi-code/k3","usage":{"inputOther":100,"output":200,"inputCacheRead":5000,"inputCacheCreation":50},"usageScope":"turn","time":{{{t0 + 2005}}}}""" + "\n");

        var places = MakePlaces(root, kimiHome: kimiHome);
        var start = DateTimeOffset.FromUnixTimeMilliseconds(t0);
        var target = new SpeedTarget("kimi", sid, null, start);
        var feed = AgentSpeedFeeds.Open(target, places, start.AddSeconds(3));
        var mid = feed?.Read(start.AddSeconds(3)).ToList() ?? [];
        var midSpeed = TranscriptSpeed.Between(mid, start - TimeSpan.FromSeconds(5), start.AddMinutes(1));
        check("KimiSpeed: finds main wire under custom KIMI_CODE_HOME and times provisional usage while tool runs",
            feed is not null && feed.Source == mainWire && midSpeed is { Input: 100, CacheWrite: 50, CacheRead: 5000, Output: 200, Millis: 2005, Responses: 1 });

        // Append step.end (after 8s tool execution!), a compaction usage.record (scope=session), an interrupted step, and step 2.
        File.AppendAllText(mainWire,
            $$$"""{"type":"context.append_loop_event","agentId":"main","time":{{{t0 + 10005}}},"event":{"type":"step.end","turnId":0,"step":1,"finishReason":"tool_use","usage":{"inputOther":100,"output":200,"inputCacheRead":5000,"inputCacheCreation":50},"llmFirstTokenLatencyMs":500,"llmStreamDurationMs":1500}}""" + "\n" +
            $$$"""{"type":"usage.record","agentId":"main","model":"kimi-code/k3","usage":{"inputOther":10,"output":999,"inputCacheRead":0,"inputCacheCreation":0},"usageScope":"session","time":{{{t0 + 10100}}}}""" + "\n" +
            $$$"""{"type":"context.append_loop_event","agentId":"main","time":{{{t0 + 10200}}},"event":{"type":"step.begin","turnId":0,"step":2}}""" + "\n" +
            $$$"""{"type":"usage.record","agentId":"main","model":"kimi-code/k3","usage":{"inputOther":200,"output":300,"inputCacheRead":5200,"inputCacheCreation":0},"usageScope":"turn","time":{{{t0 + 13200}}}}""" + "\n" +
            $$$"""{"type":"context.append_loop_event","agentId":"main","time":{{{t0 + 13205}}},"event":{"type":"step.end","turnId":0,"step":2,"finishReason":"end_turn","usage":{"inputOther":200,"output":300,"inputCacheRead":5200,"inputCacheCreation":0},"llmFirstTokenLatencyMs":1000,"llmStreamDurationMs":2000}}""" + "\n" +
            $$$"""{"type":"context.append_loop_event","agentId":"main","time":{{{t0 + 14000}}},"event":{"type":"step.begin","turnId":0,"step":3}}""" + "\n" +
            $$$"""{"type":"usage.record","agentId":"main","model":"kimi-code/k3","usage":{"inputOther":1,"output":50,"inputCacheRead":0,"inputCacheCreation":0},"usageScope":"turn","time":{{{t0 + 15000}}}}""" + "\n" +
            $$$"""{"type":"context.append_loop_event","agentId":"main","time":{{{t0 + 15005}}},"event":{"type":"step.end","turnId":0,"step":3,"finishReason":"interrupted","usage":{"inputOther":0,"output":0,"inputCacheRead":0,"inputCacheCreation":0},"llmFirstTokenLatencyMs":500,"llmStreamDurationMs":500}}""" + "\n");

        var after = feed!.Read(start.AddSeconds(20)).ToList();
        var finalSpeed = TranscriptSpeed.Between(after, start - TimeSpan.FromSeconds(5), start.AddMinutes(1));
        check("KimiSpeed: refines duration from ttft+stream, excludes tool time, subagents, compaction and interrupted steps",
            after.Count == 2 && finalSpeed is { Input: 300, CacheWrite: 50, CacheRead: 10200, Output: 500, Millis: 5000, Responses: 2 }
            && finalSpeed.AverageFirstTokenMs == 750 && Math.Abs(finalSpeed.PerSecond - 500d / 3.5) < 0.001);
    }

    // ----- DeepSeek Harness -----

    private static void TestDsh(string root, Action<string, bool> check)
    {
        var dshHome = Directory.CreateDirectory(Path.Combine(root, "dsh-custom")).FullName;
        const string sid = "session-9b52fa44-ad33-4d1d-b9b5-aef2cf590032";
        var sessDir = Directory.CreateDirectory(Path.Combine(dshHome, "sessions", "--proj--", sid)).FullName;
        var v3 = Path.Combine(sessDir, "session.v3.jsonl.zstd");
        var v4 = Path.Combine(sessDir, "session.v4.jsonl.zstd");
        File.WriteAllBytes(v3, CompressFrame("{\"type\":\"session\",\"version\":3}\n"));

        long t0 = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        string frame1 =
            $$$$"""{"type":"session","version":4,"id":"{{{{sid}}}}","createdAt":{{{{t0}}}}}""" + "\n" +
            $$$$"""{"type":"step/start","time":{{{{t0 + 100}}}},"data":{"turn":1,"step":1}}""" + "\n" +
            $$$$"""{"type":"assistant/message","time":{{{{t0 + 2100}}}},"data":{"turn":1,"step":1,"message":{"id":"msg1"},"stream":[{"type":"chunk","time":{{{{t0 + 300}}}}},{"type":"reasoning-chunks","time0":{{{{t0 + 1100}}}}}],"usage":{"inputTokens":400,"outputTokens":200,"cacheReadTokens":9000,"cacheWriteTokens":100}}}""" + "\n";
        File.WriteAllBytes(v4, CompressFrame(frame1));

        var places = MakePlaces(root, dshHome: dshHome);
        var start = DateTimeOffset.FromUnixTimeMilliseconds(t0);
        var target = new SpeedTarget("dsh", sid, null, start);
        var feed = AgentSpeedFeeds.Open(target, places, start.AddSeconds(5));
        var first = feed?.Read(start.AddSeconds(5)).ToList() ?? [];
        var sp1 = TranscriptSpeed.Between(first, start - TimeSpan.FromSeconds(5), start.AddMinutes(1));
        check("DshSpeed: picks highest version zstd session under custom DSH_HOME and reads first frame",
            feed is not null && feed.Source == v4 && sp1 is { Input: 400, CacheWrite: 100, CacheRead: 9000, Output: 200, Millis: 2000, Responses: 1 }
            && sp1.AverageFirstTokenMs == 1000 && sp1.PerSecond == 200);

        // Append second zstd frame (after 10s tool execution) plus duplicate message id.
        string frame2 =
            $$$$"""{"type":"step/start","time":{{{{t0 + 12100}}}},"data":{"turn":1,"step":2}}""" + "\n" +
            $$$$"""{"type":"assistant/message","time":{{{{t0 + 15100}}}},"data":{"turn":1,"step":2,"message":{"id":"msg2"},"usage":{"inputTokens":150,"outputTokens":300,"cacheReadTokens":9500,"cacheWriteTokens":0}}}""" + "\n" +
            $$$$"""{"type":"assistant/message","time":{{{{t0 + 15105}}}},"data":{"turn":1,"step":2,"message":{"id":"msg2"},"usage":{"inputTokens":150,"outputTokens":300,"cacheReadTokens":9500,"cacheWriteTokens":0}}}""" + "\n";
        using (var fs = new FileStream(v4, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            fs.Write(CompressFrame(frame2));
        File.SetLastWriteTimeUtc(v4, DateTime.UtcNow.AddSeconds(2));

        var second = feed!.Read(start.AddSeconds(20)).ToList();
        var sp2 = TranscriptSpeed.Between(second, start - TimeSpan.FromSeconds(5), start.AddMinutes(1));
        check("DshSpeed: incrementally decompresses appended zstd frames, excludes tool time and deduplicates",
            second.Count == 2 && sp2 is { Input: 550, CacheWrite: 100, CacheRead: 18500, Output: 500, Millis: 5000, Responses: 2 }
            && Math.Abs(sp2.PerSecond - 100) < 0.001);

        // Subagent session file must emit nothing.
        var subLine = new DshLineSpeed();
        subLine.Add("""{"type":"session","version":4,"id":"sub1","origin":"subagent"}""");
        subLine.Add($$$$"""{"type":"step/start","time":{{{{t0}}}},"data":{"turn":1,"step":1}}""");
        subLine.Add($$$$"""{"type":"assistant/message","time":{{{{t0 + 1000}}}},"data":{"turn":1,"step":1,"message":{"id":"s1"},"usage":{"inputTokens":10,"outputTokens":100,"cacheReadTokens":0,"cacheWriteTokens":0}}}""");
        check("DshSpeed: subagent sessions emit no timed responses", !subLine.Timed().Any());
    }

    // ----- Cursor / Grok Bot shared agent-host-daemon log -----

    private static void TestAnysphereDaemon(string root, Action<string, bool> check)
    {
        var grokHome = Directory.CreateDirectory(Path.Combine(root, "grok-custom")).FullName;
        var daemonDir = Directory.CreateDirectory(Path.Combine(grokHome, "agent-host-daemon")).FullName;
        var logFile = Path.Combine(daemonDir, "daemon.log");

        static string Route(string conv, string gen)
            => $$"""@anysphere/agent-host:turn-routing: Selected Agent Host turn runtime {"runtime":"managed-local","conversationId":"{{conv}}","generationUUID":"{{gen}}","actionCase":"userMessageAction"}""";
        static string Step(string ts)
            => $"{ts} INFO  Running step meta={{loop: \"local_loop\", action: \"userMessageAction\", modelName: \"cursor-grok-4.6-medium\"}}";
        static string Inv(string gen, int step)
            => $"[agent-harness] gen 259467f13bd8 (172a11939fed from 131705f2be74): RunInference invocation={gen}-{step}-abcd";
        static string Ring(string ts, long input, long output, long cr, long cw = 0)
            => $"{ts} DEBUG Setting token details for client token ring meta={{modelName: \"cursor-grok-4.6-medium\", usedTokens: {input + output}, maxTokens: 256000, inputTokens: {input}, outputTokens: {output}, cacheReadTokens: {cr}, cacheWriteTokens: {cw}}}";

        var lines = new List<string>
        {
            // Main session step 0: 2.0s, 200 out, 10000 input (8000 cacheRead, 500 cacheWrite -> 1500 net input).
            Route(MainConv, MainGen1),
            Step("2026-12-16T10:00:00.000Z"),
            Inv(MainGen1, 0),
            Ring("2026-12-16T10:00:02.000Z", input: 10000, output: 200, cr: 8000, cw: 500),
            // Synchronous subagent runs while main waits on Task tool: must NOT count in MainConv!
            Route(SubConv, SubGen),
            Step("2026-12-16T10:00:05.000Z"),
            Inv(SubGen, 0),
            Ring("2026-12-16T10:00:07.000Z", input: 9000, output: 9999, cr: 5000),
            // Main resumes step 1: 3.0s, 300 out.
            Step("2026-12-16T10:00:10.000Z"),
            Inv(MainGen1, 1),
            Ring("2026-12-16T10:00:13.000Z", input: 12000, output: 300, cr: 11000),
            // Overlapping concurrent batch (main + subagent both in-flight at once): MUST be skipped!
            Route(MainConv, MainGen2),
            Step("2026-12-16T10:00:20.000Z"),
            Inv(SubGen, 1),
            Step("2026-12-16T10:00:20.500Z"),
            Inv(MainGen2, 0),
            Ring("2026-12-16T10:00:22.000Z", input: 10000, output: 777, cr: 9000),
            Ring("2026-12-16T10:00:23.000Z", input: 10000, output: 888, cr: 9000),
            // Cancelled inference: Error not retryable arrives right before trailing token ring -> NOT timed.
            Step("2026-12-16T10:00:30.000Z"),
            Inv(MainGen2, 1),
            $$"""warn @anysphere/agent-client:turn-runner: [managed_local_agent_retries] Error not retryable {"actionCase":"userMessageAction","originalRequestId":"{{MainGen2}}","errorName":"CancelledError"}""",
            Ring("2026-12-16T10:00:31.000Z", input: 10000, output: 444, cr: 9000),
            // After drain, next unambiguous step works normally: 1.0s, 100 out.
            Step("2026-12-16T10:00:40.000Z"),
            Inv(MainGen2, 2),
            Ring("2026-12-16T10:00:41.000Z", input: 15000, output: 100, cr: 14000),
        };
        File.WriteAllLines(logFile, lines);

        var start = DateTimeOffset.Parse("2026-12-16T10:00:00Z", CultureInfo.InvariantCulture);
        var places = MakePlaces(root, grokHome: grokHome);
        var cursorFeed = AgentSpeedFeeds.Open(new SpeedTarget("cursor", MainConv, null, start), places, start.AddMinutes(1));
        var grokFeed = AgentSpeedFeeds.Open(new SpeedTarget("grokbot", MainConv, null, start), places, start.AddMinutes(1));
        var timed = cursorFeed?.Read(start.AddMinutes(1)).ToList() ?? [];
        var speed = TranscriptSpeed.Between(timed, start - TimeSpan.FromSeconds(5), start.AddMinutes(2));
        check("AnysphereDaemonSpeed: follows GROK_HOME, separates subagents, skips concurrent/cancelled steps and splits cached input",
            cursorFeed is not null && grokFeed is not null && cursorFeed.Source == logFile && grokFeed.Source == logFile
            && timed.Count == 3
            && speed is { Input: 3500, CacheWrite: 500, CacheRead: 33000, Output: 600, Millis: 6000, Responses: 3 }
            && Math.Abs(speed.PerSecond - 100) < 0.001);
    }

    // ----- Helpers -----

    private static SpeedPlaces MakePlaces(string root, IReadOnlyList<string>? agFolders = null, string? kimiHome = null,
        string? dshHome = null, string? grokHome = null, Func<string, string, IReadOnlyList<string?[]>?>? query = null)
    {
        var paths = new AgentPaths(root, root, root, name => name == "GROK_HOME" ? grokHome : null);
        var data = DataLocations.Resolve(root, root, root, null, null, dshOverride: dshHome, kimiOverride: kimiHome) with
        {
            AntigravityConversations = agFolders ?? []
        };
        return new SpeedPlaces(paths, data, new FakeDesktop(query));
    }

    private sealed class FakeDesktop(Func<string, string, IReadOnlyList<string?[]>?>? query) : IDesktopSources
    {
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
        public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql) => query?.Invoke(database, sql);
        public bool ReadBlobs(string database, string sql, Action<ReadOnlySpan<byte>> visit)
        {
            if (query?.Invoke(database, sql.Replace("SELECT data FROM", "SELECT hex(data) FROM")) is not { } rows) return false;
            foreach (var row in rows) visit(Convert.FromHexString(row[0]!));
            return true;
        }
    }

    private static byte[] CompressFrame(string text)
    {
        using var compressor = new Compressor();
        return compressor.Wrap(Encoding.UTF8.GetBytes(text)).ToArray();
    }

    private static void InsertStep(IntPtr db, int idx, int stepType, int status, byte[] metadata)
        => Exec(db, $"INSERT INTO steps(idx, step_type, status, has_subtrajectory, metadata) VALUES ({idx}, {stepType}, {status}, 0, X'{Convert.ToHexString(metadata)}');");

    private static byte[] StepMeta(long createdSec, int createdNanos, long? finishedSec, int finishedNanos,
        long input, long output, long cw, long cr, string id)
    {
        var ms = new MemoryStream();
        WriteBytes(ms, 1, Timestamp(createdSec, createdNanos));
        if (finishedSec is { } fs) WriteBytes(ms, 7, Timestamp(fs, finishedNanos));
        if (output > 0 || input > 0 || id.Length > 0)
        {
            var u = new MemoryStream();
            WriteVarintField(u, 2, (ulong)input);
            WriteVarintField(u, 3, (ulong)output);
            WriteVarintField(u, 4, (ulong)cw);
            WriteVarintField(u, 5, (ulong)cr);
            if (id.Length > 0) WriteBytes(u, 7, Encoding.UTF8.GetBytes(id));
            WriteBytes(ms, 9, u.ToArray());
        }
        return ms.ToArray();
    }

    private static byte[] Timestamp(long sec, int nanos)
    {
        var ms = new MemoryStream();
        WriteVarintField(ms, 1, (ulong)sec);
        if (nanos > 0) WriteVarintField(ms, 2, (ulong)nanos);
        return ms.ToArray();
    }

    private static void WriteVarintField(MemoryStream ms, int field, ulong val)
    {
        WriteVarint(ms, (ulong)(field << 3));
        WriteVarint(ms, val);
    }

    private static void WriteBytes(MemoryStream ms, int field, byte[] payload)
    {
        WriteVarint(ms, (ulong)((field << 3) | 2));
        WriteVarint(ms, (ulong)payload.Length);
        ms.Write(payload, 0, payload.Length);
    }

    private static void WriteVarint(MemoryStream ms, ulong val)
    {
        while (val >= 0x80) { ms.WriteByte((byte)((val & 0x7F) | 0x80)); val >>= 7; }
        ms.WriteByte((byte)val);
    }

    private static IReadOnlyList<string?[]>? QueryPath(string path, string sql)
    {
        if (sqlite3_open_v2(path, out var db, 1, IntPtr.Zero) != 0) return null;
        try { return Rows(db, sql); }
        finally { sqlite3_close(db); }
    }

    private static void Exec(IntPtr db, string sql)
    {
        if (sqlite3_exec(db, sql, IntPtr.Zero, IntPtr.Zero, out var error) != 0)
            throw new InvalidOperationException(Marshal.PtrToStringUTF8(error));
    }

    private static List<string?[]> Rows(IntPtr db, string sql)
    {
        var rows = new List<string?[]>();
        if (sqlite3_prepare_v2(db, sql, -1, out var statement, IntPtr.Zero) != 0) throw new InvalidOperationException(sql);
        try
        {
            int columns = sqlite3_column_count(statement);
            while (sqlite3_step(statement) == 100)
            {
                var row = new string?[columns];
                for (int i = 0; i < columns; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                rows.Add(row);
            }
        }
        finally { sqlite3_finalize(statement); }
        return rows;
    }

    [DllImport("winsqlite3")] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3")] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3")] private static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, out IntPtr error);
    [DllImport("winsqlite3")] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3")] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3")] private static extern int sqlite3_column_count(IntPtr statement);
    [DllImport("winsqlite3")] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3")] private static extern int sqlite3_finalize(IntPtr statement);
}
