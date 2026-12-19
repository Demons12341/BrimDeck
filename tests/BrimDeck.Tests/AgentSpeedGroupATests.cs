using System.Globalization;
using System.Runtime.InteropServices;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// Model output speed tests for Group A tools: CodeBuddy / WorkBuddy / WorkBuddy AI, Command Code, and QwenWork CN.
internal static class AgentSpeedGroupATests
{
    private static readonly DateTimeOffset Base = DateTimeOffset.Parse("2026-12-16T10:00:00.000Z", CultureInfo.InvariantCulture);
    private static long Ms(double seconds) => Base.AddSeconds(seconds).ToUnixTimeMilliseconds();
    private static string Iso(double seconds) => Base.AddSeconds(seconds).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

    // Builds a synthetic UUIDv7 encoding the given Unix millisecond timestamp.
    private static string Uuid7(long ms, int seq = 1) => $"{ms:x12}70008000{seq:x12}";

    public static void Run(string root, Action<string, bool> check)
    {
        check("AgentSpeed Group A: supported harnesses are registered",
            AgentSpeedFeeds.Supports("codebuddy")
            && AgentSpeedFeeds.Supports("workbuddy")
            && AgentSpeedFeeds.Supports("workbuddy-ai")
            && AgentSpeedFeeds.Supports("commandcode")
            && AgentSpeedFeeds.Supports("qwenworkcn"));

        TestCodeBuddy(root, check);
        TestCommandCode(root, check);
        TestQwenWork(root, check);
    }

    private static void TestCodeBuddy(string root, Action<string, bool> check)
    {
        // 1. Exact model_calls timing (CodeBuddy CLI / CN IDE / WorkBuddy 5.12.1):
        //    function_call + assistant message both count; tool time between them is excluded; failed attempts are ignored.
        var exact = new CodeBuddyLineSpeed();
        string mid1 = Uuid7(Ms(2), 1), mid2 = Uuid7(Ms(30), 2), midFail = Uuid7(Ms(40), 3);
        exact.Add($"{{\"type\":\"message\",\"role\":\"user\",\"timestamp\":{Ms(0)},\"content\":\"go\"}}");
        exact.Add($"{{\"type\":\"function_call\",\"timestamp\":{Ms(5)},\"providerData\":{{\"messageId\":\"{mid1}\",\"stepSeq\":1,\"rawUsage\":{{\"prompt_tokens\":10000,\"completion_tokens\":300,\"prompt_tokens_details\":{{\"cached_tokens\":6000}},\"cache_creation_input_tokens\":500,\"model_calls\":[{{\"attempt_no\":1,\"duration_ms\":900,\"result\":\"failed\"}},{{\"attempt_no\":2,\"duration_ms\":2500,\"result\":\"success\",\"time_to_first_token_ms\":1200,\"output_tokens\":300}}]}}}}}}");
        // Duplicate step line must not double-count.
        exact.Add($"{{\"type\":\"function_call\",\"timestamp\":{Ms(5.1)},\"providerData\":{{\"messageId\":\"{mid1}\",\"stepSeq\":1,\"rawUsage\":{{\"prompt_tokens\":10000,\"completion_tokens\":300,\"prompt_tokens_details\":{{\"cached_tokens\":6000}},\"cache_creation_input_tokens\":500,\"model_calls\":[{{\"attempt_no\":2,\"duration_ms\":2500,\"result\":\"success\",\"output_tokens\":300}}]}}}}}}");
        exact.Add($"{{\"type\":\"function_call_result\",\"timestamp\":{Ms(30)},\"name\":\"Bash\"}}");
        exact.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"timestamp\":{Ms(32)},\"providerData\":{{\"messageId\":\"{mid2}\",\"stepSeq\":2,\"rawUsage\":{{\"prompt_tokens\":12000,\"completion_tokens\":200,\"prompt_cache_hit_tokens\":10000,\"model_calls\":[{{\"attempt_no\":1,\"duration_ms\":1500,\"result\":\"success\",\"output_tokens\":200}}]}}}}}}");
        // Failed-only model_calls, sidechain, and missing-usage assistant lines must not count.
        exact.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"timestamp\":{Ms(42)},\"providerData\":{{\"messageId\":\"{midFail}\",\"stepSeq\":3,\"rawUsage\":{{\"prompt_tokens\":100,\"completion_tokens\":5,\"model_calls\":[{{\"attempt_no\":1,\"duration_ms\":800,\"result\":\"aborted\"}}]}}}}}}");
        exact.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"isSidechain\":true,\"timestamp\":{Ms(43)},\"providerData\":{{\"messageId\":\"{Uuid7(Ms(42), 4)}\",\"stepSeq\":4,\"rawUsage\":{{\"prompt_tokens\":100,\"completion_tokens\":999,\"model_calls\":[{{\"attempt_no\":1,\"duration_ms\":1000,\"result\":\"success\"}}]}}}}}}");
        exact.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"timestamp\":{Ms(44)},\"content\":\"incomplete\"}}");

        var speedExact = TranscriptSpeed.Between(exact.Timed(), Base.AddSeconds(-30), Base.AddMinutes(1));
        check("CodeBuddy: retain the successful attempt's first token time and fall back for mixed coverage",
            exact.Timed().First().Timing == new AgentTiming(1200, 1300) && speedExact is { Timing.Samples: 1, AverageFirstTokenMs: 1200 });
        check("CodeBuddySpeed: exact model_calls timing excludes tool time, failed retries, sidechains and duplicates",
            speedExact is { Input: 5500, CacheWrite: 500, CacheRead: 16000, Output: 500, Millis: 4000, Responses: 2 }
            && Math.Abs(speedExact.PerSecond - 125.0) < 0.01);

        // 2. Without model_calls (WorkBuddy AI / older WorkBuddy): UUIDv7 messageId avoids UserPromptSubmit delay;
        //    non-UUIDv7 falls back to preceding user / function_call_result; providerData.usage fallback works; interrupt clears pending.
        var fallback = new CodeBuddyLineSpeed();
        fallback.Add($"{{\"type\":\"message\",\"role\":\"user\",\"timestamp\":{Ms(0)},\"content\":\"hi\"}}");
        // 4s hook/prompt delay before UUIDv7 messageId minted at t=4s, completed at t=6s => 2000ms (not 6000ms!).
        fallback.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"timestamp\":{Ms(6)},\"providerData\":{{\"messageId\":\"{Uuid7(Ms(4), 10)}\",\"stepSeq\":1,\"usage\":{{\"inputTokens\":5000,\"outputTokens\":120,\"inputTokensDetails\":[{{\"cached_tokens\":4000}}]}}}}}}");
        fallback.Add($"{{\"type\":\"function_call_result\",\"timestamp\":{Ms(20)},\"name\":\"Read\"}}");
        fallback.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"timestamp\":{Ms(23)},\"providerData\":{{\"messageId\":\"not-a-uuid\",\"stepSeq\":2,\"rawUsage\":{{\"prompt_tokens\":6000,\"completion_tokens\":180,\"prompt_cache_hit_tokens\":5000}}}}}}");
        // Interrupted user line clears pending so an untimed non-UUIDv7 reply is dropped.
        fallback.Add($"{{\"type\":\"message\",\"role\":\"user\",\"timestamp\":{Ms(30)},\"content\":\"[Request interrupted by user]\"}}");
        fallback.Add($"{{\"type\":\"message\",\"role\":\"assistant\",\"timestamp\":{Ms(32)},\"providerData\":{{\"messageId\":\"not-a-uuid-2\",\"stepSeq\":3,\"rawUsage\":{{\"prompt_tokens\":100,\"completion_tokens\":50}}}}}}");

        var speedFallback = TranscriptSpeed.Between(fallback.Timed(), Base.AddSeconds(-30), Base.AddMinutes(1));
        check("CodeBuddySpeed: UUIDv7 messageId, pending fallback, usage fallback, and interrupt handling",
            speedFallback is { Input: 2000, CacheWrite: 0, CacheRead: 9000, Output: 300, Millis: 5000, Responses: 2 });

        // 3. File discovery & custom directory overrides (CODEBUDDY_CONFIG_DIR / WORKBUDDY_CONFIG_DIR), excluding subagents and wildcards.
        var dir = Path.Combine(root, "cb-speed-" + Guid.NewGuid().ToString("N"));
        var customCb = Path.Combine(dir, "custom-cb");
        var customWb = Path.Combine(dir, "custom-wb");
        Directory.CreateDirectory(Path.Combine(customCb, "projects", "proj-a"));
        Directory.CreateDirectory(Path.Combine(customCb, "projects", "proj-a", "01a27f24-f239-7267-87a6-77fac7c3ac96", "subagents"));
        Directory.CreateDirectory(Path.Combine(customWb, "projects", "proj-b"));
        Directory.CreateDirectory(Path.Combine(customWb, "product-snapshots"));
        File.WriteAllText(Path.Combine(customWb, "product-snapshots", "acc-product-config-v3-1.json"), """{"dataFolderName":".workbuddy"}""");

        const string sid = "01a27f24-f239-7267-87a6-77fac7c3ac96";
        const string wbSid = "9e41f431-97aa-4ef0-a3e7-3fc8710ec58b";
        const string subId = "agent-b982a224-46e0-4d66-b49d-e5e0ef2e3ab4";
        string cbFile = Path.Combine(customCb, "projects", "proj-a", sid + ".jsonl");
        string subFile = Path.Combine(customCb, "projects", "proj-a", sid, "subagents", subId + ".jsonl");
        string wbFile = Path.Combine(customWb, "projects", "proj-b", wbSid + ".jsonl");
        File.WriteAllText(cbFile, "");
        File.WriteAllText(subFile, "");
        File.WriteAllText(wbFile, "");

        var data = DataLocations.Resolve(dir, dir, dir, null, null).WithOverrides(dir, name => name switch
        {
            "CODEBUDDY_CONFIG_DIR" => customCb,
            "WORKBUDDY_CONFIG_DIR" => customWb,
            _ => null
        });
        var places = new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), data, new SqliteDesktop());
        var cbFeed = AgentSpeedFeeds.Open(new SpeedTarget("codebuddy", sid, null, Base), places, Base);
        var wbFeed = AgentSpeedFeeds.Open(new SpeedTarget("workbuddy", wbSid, null, Base), places, Base);
        check("CodeBuddySpeed: locates transcripts via custom config dirs, ignores subagents and rejects wildcards",
            cbFeed?.Source == cbFile
            && wbFeed?.Source == wbFile
            && CodeBuddySpeed.Find(subId, customCb) is null
            && CodeBuddySpeed.Find("*", customCb) is null
            && CodeBuddySpeed.Find("../secret", customCb) is null);
    }

    private static void TestCommandCode(string root, Action<string, bool> check)
    {
        // Buffered flush: [user, assistant, tool_result] share top-level timestamp t=30s (after 25s tool run),
        // while meta.createdAt is t=0s for user and t=5s for assistant; next assistant ends at t=33s.
        var cc = new CommandCodeLineSpeed();
        cc.Add($"{{\"type\":\"session\",\"id\":\"eebdc7cc-34a1-4fe5-8e59-a9a7637eb6c8\",\"timestamp\":\"{Iso(0)}\"}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"u1\",\"timestamp\":\"{Iso(30)}\",\"message\":{{\"role\":\"user\",\"content\":[{{\"type\":\"text\",\"text\":\"hi\"}}],\"meta\":{{\"source\":\"user\",\"createdAt\":{Ms(0)},\"messageId\":\"mu1\"}}}}}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"a1\",\"timestamp\":\"{Iso(30)}\",\"message\":{{\"role\":\"assistant\",\"content\":[],\"meta\":{{\"source\":\"model\",\"createdAt\":{Ms(5)},\"messageId\":\"ma1\"}}}},\"usage\":{{\"inputTokens\":25000,\"outputTokens\":250,\"cacheReadTokens\":20000,\"cacheWriteTokens\":1000}}}}");
        // Duplicate messageId ignored.
        cc.Add($"{{\"type\":\"message\",\"id\":\"a1-dup\",\"timestamp\":\"{Iso(30)}\",\"message\":{{\"role\":\"assistant\",\"content\":[],\"meta\":{{\"source\":\"model\",\"createdAt\":{Ms(5)},\"messageId\":\"ma1\"}}}},\"usage\":{{\"inputTokens\":25000,\"outputTokens\":250,\"cacheReadTokens\":20000,\"cacheWriteTokens\":1000}}}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"t1\",\"timestamp\":\"{Iso(30)}\",\"message\":{{\"role\":\"user\",\"content\":[{{\"type\":\"tool_result\"}}],\"meta\":{{\"source\":\"tool\",\"messageId\":\"mt1\"}}}}}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"a2\",\"timestamp\":\"{Iso(33)}\",\"message\":{{\"role\":\"assistant\",\"content\":[],\"meta\":{{\"source\":\"model\",\"createdAt\":{Ms(33)},\"messageId\":\"ma2\"}}}},\"usage\":{{\"inputTokens\":26000,\"outputTokens\":150,\"cacheReadTokens\":25000,\"cacheWriteTokens\":0}}}}");
        // Error notice without meta.source clears pending; assistant without usage ignored.
        cc.Add($"{{\"type\":\"message\",\"id\":\"err\",\"timestamp\":\"{Iso(40)}\",\"message\":{{\"role\":\"user\",\"content\":[{{\"type\":\"text\",\"text\":\"Error: 404\"}}],\"meta\":{{\"messageId\":\"me1\"}}}}}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"a3\",\"timestamp\":\"{Iso(42)}\",\"message\":{{\"role\":\"assistant\",\"content\":[],\"meta\":{{\"source\":\"model\",\"createdAt\":{Ms(42)},\"messageId\":\"ma3\"}}}},\"usage\":{{\"inputTokens\":100,\"outputTokens\":10}}}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"u2\",\"timestamp\":\"{Iso(50)}\",\"message\":{{\"role\":\"user\",\"content\":[],\"meta\":{{\"source\":\"user\",\"createdAt\":{Ms(50)},\"messageId\":\"mu2\"}}}}}}");
        cc.Add($"{{\"type\":\"message\",\"id\":\"a4\",\"timestamp\":\"{Iso(52)}\",\"message\":{{\"role\":\"assistant\",\"content\":[],\"meta\":{{\"source\":\"model\",\"createdAt\":{Ms(52)},\"messageId\":\"ma4\"}}}}}}");

        var speed = TranscriptSpeed.Between(cc.Timed(), Base.AddSeconds(-30), Base.AddMinutes(2));
        check("CommandCodeSpeed: uses meta.createdAt to exclude buffered tool wait, splits tokens and ignores errors/duplicates",
            speed is { Input: 5000, CacheWrite: 1000, CacheRead: 45000, Output: 400, Millis: 8000, Responses: 2 }
            && Math.Abs(speed.PerSecond - 50.0) < 0.01);

        // File discovery under CommandCodeHome\projects\<project>\<session>.jsonl; ignores .checkpoints.jsonl.
        var dir = Path.Combine(root, "cc-speed-" + Guid.NewGuid().ToString("N"));
        var ccHome = Path.Combine(dir, ".commandcode");
        var proj = Directory.CreateDirectory(Path.Combine(ccHome, "projects", "p1")).FullName;
        const string sid = "eebdc7cc-34a1-4fe5-8e59-a9a7637eb6c8";
        string sessionFile = Path.Combine(proj, sid + ".jsonl");
        File.WriteAllText(sessionFile, "");
        File.WriteAllText(Path.Combine(proj, sid + ".checkpoints.jsonl"), "");
        var data = DataLocations.Resolve(dir, dir, dir, null, null);
        var places = new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), data, new SqliteDesktop());
        var feed = AgentSpeedFeeds.Open(new SpeedTarget("commandcode", sid, null, Base), places, Base);
        check("CommandCodeSpeed: finds session file by id, skips checkpoints and rejects unsafe ids",
            feed?.Source == sessionFile
            && CommandCodeSpeed.Find(sid + ".checkpoints", ccHome) is null
            && CommandCodeSpeed.Find("*", ccHome) is null);
    }

    private static void TestQwenWork(string root, Action<string, bool> check)
    {
        var dir = Path.Combine(root, "qw-speed-" + Guid.NewGuid().ToString("N"));
        var qwHome = Path.Combine(dir, ".qwenworkcn");
        var dbDir = Directory.CreateDirectory(Path.Combine(qwHome, ".harness", "flash-cli", "qwenwork")).FullName;
        var dbPath = Path.Combine(dbDir, "qwenwork.db");
        var hookDir = Directory.CreateDirectory(Path.Combine(qwHome, "logs", "hooks")).FullName;
        var transcript = Path.Combine(hookDir, "d992b90b.jsonl");

        File.WriteAllLines(transcript, [
            $"{{\"type\":\"user\",\"uuid\":\"u-1\",\"timestamp\":\"{Iso(0)}\",\"promptId\":\"msg_user_1\",\"message\":{{\"content\":\"hi\"}},\"sessionId\":\"457d1692-c7f5-457c-b403-8bfd1544c8c3\"}}"
        ]);

        IntPtr db = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(dbPath, out db, 6, IntPtr.Zero) != 0) { check("QwenWorkSpeed: test database opens", false); return; }
            Exec(db, """
                CREATE TABLE session (id text PRIMARY KEY, parent_id text, time_created integer NOT NULL);
                CREATE INDEX session_parent_idx ON session (parent_id);
                CREATE TABLE message (id text PRIMARY KEY NOT NULL, session_id text NOT NULL, time_created integer NOT NULL, time_updated integer NOT NULL, data text NOT NULL);
                CREATE INDEX message_session_time_created_id_idx ON message (session_id, time_created, id);
                CREATE TABLE part (id text PRIMARY KEY, message_id text NOT NULL, session_id text NOT NULL, time_created integer NOT NULL, time_updated integer NOT NULL, data text NOT NULL);
                CREATE INDEX part_message_id_id_idx ON part (message_id, id);
                """);

            // Main session + subagent session (parent_id = ses_main).
            // msg_a1: [0s..32s], with two overlapping tool runs [2s..20s] and [15s..30s] => merged tool = 28s => model = 4s; output 120 + reasoning 80 = 200.
            // msg_a2: starts at 32s, initially INCOMPLETE (no completed), then completed at 34s (model = 2s; output 70 + reasoning 30 = 100).
            // msg_err: has error field => ignored.
            // msg_sub: belongs to subagent ses_sub => excluded.
            Exec(db, $$$"""
                INSERT INTO session VALUES ('ses_main', NULL, {{{Ms(0)}}}), ('ses_sub', 'ses_main', {{{Ms(5)}}});
                INSERT INTO message VALUES
                  ('msg_user_1', 'ses_main', {{{Ms(0)}}}, {{{Ms(0)}}}, '{"role":"user","time":{"created":{{{Ms(0)}}}}}'),
                  ('msg_a1', 'ses_main', {{{Ms(0)}}}, {{{Ms(32)}}}, '{"role":"assistant","tokens":{"input":1000,"output":120,"reasoning":80,"cache":{"read":30000,"write":200}},"time":{"created":{{{Ms(0)}}},"completed":{{{Ms(32)}}}},"finish":"tool-calls"}'),
                  ('msg_a2', 'ses_main', {{{Ms(32)}}}, {{{Ms(33)}}}, '{"role":"assistant","tokens":{"input":500,"output":70,"reasoning":30,"cache":{"read":31000,"write":0}},"time":{"created":{{{Ms(32)}}}}}'),
                  ('msg_err', 'ses_main', {{{Ms(31)}}}, {{{Ms(31.5)}}}, '{"role":"assistant","error":{"name":"APIError"},"tokens":{"input":10,"output":1},"time":{"created":{{{Ms(31)}}},"completed":{{{Ms(31.5)}}}}}'),
                  ('msg_sub', 'ses_sub', {{{Ms(5)}}}, {{{Ms(7)}}}, '{"role":"assistant","tokens":{"input":100,"output":999,"reasoning":0,"cache":{"read":0,"write":0}},"time":{"created":{{{Ms(5)}}},"completed":{{{Ms(7)}}}},"finish":"stop"}');
                INSERT INTO part VALUES
                  ('prt_t1', 'msg_a1', 'ses_main', {{{Ms(1.5)}}}, {{{Ms(20)}}}, '{"type":"tool","tool":"bash","state":{"status":"completed","time":{"start":{{{Ms(2)}}},"end":{{{Ms(20)}}} } } }'),
                  ('prt_t2', 'msg_a1', 'ses_main', {{{Ms(14)}}}, {{{Ms(30)}}}, '{"type":"tool","tool":"question","state":{"status":"completed","time":{"start":{{{Ms(15)}}},"end":{{{Ms(30)}}} } } }');
                """);

            // Verify EXPLAIN QUERY PLAN uses indexes for all queries (no full table SCAN).
            var desktop = new SqliteDesktop();
            bool AllIndexed(string sql)
            {
                var plan = desktop.QueryDatabase(dbPath, "EXPLAIN QUERY PLAN " + sql);
                return plan is { Count: > 0 } && !plan.Any(r => (r.Length > 3 ? r[3] ?? "" : "").StartsWith("SCAN ", StringComparison.Ordinal));
            }
            check("QwenWorkSpeed: SQLite queries use indexes without table scans",
                AllIndexed(QwenWorkSpeed.ResolveByMessageQuery("msg_user_1"))
                && AllIndexed(QwenWorkSpeed.MessagesQuery("ses_main", Ms(-60)))
                && AllIndexed(QwenWorkSpeed.ToolPartsQuery(["msg_a1"])));

            var data = DataLocations.Resolve(dir, dir, dir, null, null);
            var places = new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), data, desktop);
            var feed = AgentSpeedFeeds.Open(new SpeedTarget("qwenworkcn", "457d1692-c7f5-457c-b403-8bfd1544c8c3", transcript, Base), places, Base);
            check("QwenWorkSpeed: opens feed for hook transcript", feed is not null);
            if (feed is null) return;

            // First Read: msg_a1 is timed (4000ms, 200 out), msg_a2 is still incomplete, msg_err and ses_sub are excluded.
            var first = TranscriptSpeed.Between(feed.Read(Base.AddSeconds(33)), Base.AddSeconds(-30), Base.AddMinutes(2));
            check("QwenWorkSpeed: subtracts merged tool intervals, adds reasoning to output, skips incomplete/error/subagent",
                first is { Input: 1000, CacheWrite: 200, CacheRead: 30000, Output: 200, Millis: 4000, Responses: 1 }
                && Math.Abs(first.PerSecond - 50.0) < 0.01);

            // Complete msg_a2 and poll again: incremental read picks it up without losing msg_a1.
            Exec(db, $$$"""
                UPDATE message SET time_updated = {{{Ms(34)}}},
                  data = '{"role":"assistant","tokens":{"input":500,"output":70,"reasoning":30,"cache":{"read":31000,"write":0}},"time":{"created":{{{Ms(32)}}},"completed":{{{Ms(34)}}}},"finish":"stop"}'
                WHERE id = 'msg_a2';
                """);
            var second = TranscriptSpeed.Between(feed.Read(Base.AddSeconds(35)), Base.AddSeconds(-30), Base.AddMinutes(2));
            check("QwenWorkSpeed: incremental read picks up newly completed response",
                second is { Input: 1500, CacheWrite: 200, CacheRead: 61000, Output: 300, Millis: 6000, Responses: 2 }
                && Math.Abs(second.PerSecond - 50.0) < 0.01);

            // Direct ses_ session id works without a transcript.
            var direct = AgentSpeedFeeds.Open(new SpeedTarget("qwenworkcn", "ses_main", null, Base), places, Base);
            var directSpeed = direct is null ? null : TranscriptSpeed.Between(direct.Read(Base.AddSeconds(35)), Base.AddSeconds(-30), Base.AddMinutes(2));
            check("QwenWorkSpeed: supports direct OpenCode ses_ session id",
                directSpeed is { Output: 300, Millis: 6000, Responses: 2 });
        }
        finally
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    private sealed class SqliteDesktop : IDesktopSources
    {
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);

        public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql)
        {
            if (!File.Exists(database)) return null;
            if (sqlite3_open_v2(database, out var conn, 1, IntPtr.Zero) != 0)
            {
                if (conn != IntPtr.Zero) sqlite3_close(conn);
                return null;
            }
            try
            {
                if (sqlite3_prepare_v2(conn, sql, -1, out var stmt, IntPtr.Zero) != 0) return null;
                try
                {
                    var rows = new List<string?[]>();
                    int cols = sqlite3_column_count(stmt);
                    while (sqlite3_step(stmt) == 100)
                    {
                        var row = new string?[cols];
                        for (int i = 0; i < cols; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(stmt, i));
                        rows.Add(row);
                    }
                    return rows;
                }
                finally { sqlite3_finalize(stmt); }
            }
            finally { sqlite3_close(conn); }
        }
    }

    private static void Exec(IntPtr db, string sql)
    {
        if (sqlite3_exec(db, sql, IntPtr.Zero, IntPtr.Zero, out var error) != 0)
            throw new InvalidOperationException(Marshal.PtrToStringUTF8(error));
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
