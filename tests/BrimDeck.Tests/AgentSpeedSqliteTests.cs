using System.Globalization;
using System.Runtime.InteropServices;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// Speed feeds backed by SQLite databases (OpenCode 2.x and ZCode), tested against real winsqlite3 databases and query plans.
internal static class AgentSpeedSqliteTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        check("AgentSpeedSqlite: OpenCode and ZCode are registered; MiMo tools stay untimed",
            AgentSpeedFeeds.Supports("opencode") && AgentSpeedFeeds.Supports("zcode")
            && !AgentSpeedFeeds.Supports("mimo") && !AgentSpeedFeeds.Supports("mimo-desktop"));

        OpenCode(root, check);
        ZCode(root, check);
    }

    private static void OpenCode(string root, Action<string, bool> check)
    {
        var dir = Path.Combine(root, "speed-opencode");
        var xdg = Path.Combine(dir, "xdg");
        var ocDir = Directory.CreateDirectory(Path.Combine(xdg, "opencode")).FullName;
        var dbPath = Path.Combine(ocDir, "custom.db");
        var v1Path = Path.Combine(ocDir, "legacy.db");

        var t0 = DateTimeOffset.Parse("2026-12-16T10:00:00Z", CultureInfo.InvariantCulture);
        long Ms(double sec) => t0.AddSeconds(sec).ToUnixTimeMilliseconds();

        using (var db = SqliteDb.Create(dbPath))
        {
            db.Exec("""
                CREATE TABLE session_v2 (id text PRIMARY KEY, parent_id text);
                CREATE TABLE session_message (
                    id text PRIMARY KEY, session_id text NOT NULL, type text NOT NULL,
                    seq integer NOT NULL, time_created integer NOT NULL, time_updated integer NOT NULL, data text NOT NULL
                );
                CREATE UNIQUE INDEX session_message_session_seq_idx ON session_message (session_id, seq);
                CREATE INDEX session_message_session_type_seq_idx ON session_message (session_id, type, seq);
                CREATE INDEX session_message_session_time_created_id_idx ON session_message (session_id, time_created, id);
                CREATE INDEX session_message_time_created_idx ON session_message (time_created);
                """);
            db.Exec("INSERT INTO session_v2 VALUES ('ses_main', NULL), ('ses_sub', 'ses_main');");
            // Step 1: finished tool-calls step: streamed in 4s, tool waited 20s before completed (tool wait must not count).
            db.Exec($$"""
                INSERT INTO session_message VALUES
                ('m1', 'ses_main', 'assistant', 6, {{Ms(1)}}, {{Ms(25)}},
                 '{"time":{"created":{{Ms(1)}},"firstToken":{{Ms(3)}},"streamed":{{Ms(5)}},"completed":{{Ms(25)}} },"finish":"tool-calls","tokens":{"input":500,"output":120,"reasoning":280,"cache":{"read":4000,"write":100} } }'),
                ('m_sub', 'ses_sub', 'assistant', 2, {{Ms(6)}}, {{Ms(8)}},
                 '{"time":{"created":{{Ms(6)}},"streamed":{{Ms(8)}},"completed":{{Ms(8)}} },"finish":"stop","tokens":{"input":99,"output":9999,"reasoning":0,"cache":{"read":0,"write":0} } }'),
                ('m_err', 'ses_main', 'assistant', 10, {{Ms(26)}}, {{Ms(30)}},
                 '{"time":{"created":{{Ms(26)}},"streamed":{{Ms(27)}},"completed":{{Ms(30)}} },"finish":"error","error":{"type":"aborted"},"tokens":{"input":10,"output":50,"reasoning":0,"cache":{"read":0,"write":0} } }'),
                ('m_long', 'ses_main', 'assistant', 12, {{Ms(31)}}, {{Ms(1200)}},
                 '{"time":{"created":{{Ms(31)}},"streamed":{{Ms(1100)}},"completed":{{Ms(1200)}} },"finish":"stop","tokens":{"input":10,"output":50,"reasoning":0,"cache":{"read":0,"write":0} } }'),
                ('m2', 'ses_main', 'assistant', 15, {{Ms(32)}}, {{Ms(34)}},
                 '{"time":{"created":{{Ms(32)}},"streamed":{{Ms(34)}} } }');
                """);

            // Query plans on real winsqlite3: neither initial nor incremental scans the table.
            var initPlan = db.Query("EXPLAIN QUERY PLAN " + OpenCodeSpeed.Query("ses_main", null, Ms(-60)))!.Select(r => r[3] ?? "").ToList();
            var incPlan = db.Query("EXPLAIN QUERY PLAN " + OpenCodeSpeed.Query("ses_main", 12, Ms(-60)))!.Select(r => r[3] ?? "").ToList();
            bool plansOk = initPlan.Count > 0 && incPlan.Count > 0
                && !initPlan.Any(s => s.StartsWith("SCAN ", StringComparison.Ordinal))
                && !incPlan.Any(s => s.StartsWith("SCAN ", StringComparison.Ordinal) || s.Contains("TEMP B-TREE", StringComparison.Ordinal))
                && incPlan.Any(s => s.Contains("session_message_session_type_seq_idx", StringComparison.Ordinal));
            check("AgentSpeedSqlite: OpenCode queries use session_message indexes under winsqlite3 without full scans", plansOk);

            var data = DataLocations.Resolve(dir, dir, dir, null, null).WithOpenCode(dir, xdg, "custom.db");
            var places = new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), data, new WinSqliteSources());
            var feed = AgentSpeedFeeds.Open(new SpeedTarget("opencode", "ses_main", null, t0), places, t0);
            var first = feed?.Read(t0.AddSeconds(35)).ToList() ?? [];
            var speed1 = TranscriptSpeed.Between(first, t0 - TimeSpan.FromSeconds(30), t0.AddMinutes(5));

            // Finish step 2 in place (tokens + completed + finish written) and poll again.
            db.Exec($$"""
                UPDATE session_message
                SET time_updated = {{Ms(36)}},
                    data = '{"time":{"created":{{Ms(32)}},"streamed":{{Ms(34)}},"completed":{{Ms(36)}} },"finish":"stop","tokens":{"input":200,"output":80,"reasoning":120,"cache":{"read":4500,"write":0} } }'
                WHERE id = 'm2';
                """);
            var second = feed?.Read(t0.AddSeconds(37)).ToList() ?? [];
            var speed2 = TranscriptSpeed.Between(second, t0 - TimeSpan.FromSeconds(30), t0.AddMinutes(5));

            // Invalid session id rejected.
            bool badRejected = AgentSpeedFeeds.Open(new SpeedTarget("opencode", "ses_a' OR '1'='1", null, t0), places, t0) is null;

            check("AgentSpeedSqlite: OpenCode times created..streamed (excluding tools, subagents, errors, unfinished) and picks up completed steps incrementally",
                feed is not null && first.Count == 1
                && speed1 is { Input: 500, CacheWrite: 100, CacheRead: 4000, Output: 400, Millis: 4000, Responses: 1 }
                && speed1 is { AverageFirstTokenMs: 2000, PerSecond: 200 }
                && second.Count == 2
                && speed2 is { Input: 700, CacheWrite: 100, CacheRead: 8500, Output: 600, Millis: 6000, Responses: 2 }
                && Math.Abs(speed2.PerSecond - 100) < 0.001 && badRejected);
        }

        // OpenCode 1.x database (only message table, no session_message) returns null.
        using (var v1 = SqliteDb.Create(v1Path))
        {
            v1.Exec("CREATE TABLE message (id text PRIMARY KEY, session_id text NOT NULL, time_created integer NOT NULL, data text NOT NULL);");
            var data = DataLocations.Resolve(dir, dir, dir, null, null).WithOpenCode(dir, xdg, "legacy.db");
            var places = new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), data, new WinSqliteSources());
            check("AgentSpeedSqlite: OpenCode 1.x database without session_message returns null",
                AgentSpeedFeeds.Open(new SpeedTarget("opencode", "ses_old", null, t0), places, t0) is null);
        }
    }

    private static void ZCode(string root, Action<string, bool> check)
    {
        var dir = Path.Combine(root, "speed-zcode");
        var zcodeHome = Directory.CreateDirectory(Path.Combine(dir, "custom-zcode")).FullName;
        var cliDir = Directory.CreateDirectory(Path.Combine(zcodeHome, "cli")).FullName;
        var customDbDir = Directory.CreateDirectory(Path.Combine(dir, "moved-db")).FullName;
        var dbPath = Path.Combine(customDbDir, "session.sqlite");
        File.WriteAllText(Path.Combine(cliDir, "config.json"),
            "{\"storage\":{\"sessionDbPath\":\"" + dbPath.Replace("\\", "\\\\") + "\"}}");

        var t0 = DateTimeOffset.Parse("2026-12-16T11:00:00Z", CultureInfo.InvariantCulture);
        long Ms(double sec) => t0.AddSeconds(sec).ToUnixTimeMilliseconds();

        using var db = SqliteDb.Create(dbPath);
        db.Exec("""
            CREATE TABLE model_usage (
                id text PRIMARY KEY, session_id text NOT NULL, turn_id text, query_source text NOT NULL,
                status text NOT NULL, started_at integer NOT NULL, completed_at integer,
                input_tokens integer NOT NULL DEFAULT 0, output_tokens integer NOT NULL DEFAULT 0,
                reasoning_tokens integer NOT NULL DEFAULT 0,
                cache_creation_input_tokens integer NOT NULL DEFAULT 0,
                cache_read_input_tokens integer NOT NULL DEFAULT 0
            );
            CREATE INDEX model_usage_started_model_idx ON model_usage (started_at);
            CREATE INDEX model_usage_session_turn_idx ON model_usage (session_id, turn_id);
            CREATE INDEX model_usage_query_source_idx ON model_usage (query_source);
            """);
        db.Exec($"""
            INSERT INTO model_usage VALUES
            ('u1', 'sess_main', 't1', 'main_turn', 'completed', {Ms(1)}, {Ms(4)}, 25000, 300, 0, 1000, 20000),
            ('u_title', 'sess_main', 't1', 'session_title', 'completed', {Ms(4.5)}, {Ms(5.5)}, 500, 20, 0, 0, 0),
            ('u_sub1', 'sess_main', 't1', 'subagent', 'completed', {Ms(5)}, {Ms(7)}, 8000, 500, 0, 0, 0),
            ('u_sub2', 'sess_child', 't2', 'main_turn', 'completed', {Ms(6)}, {Ms(8)}, 8000, 500, 0, 0, 0),
            ('u_cancel', 'sess_main', 't1', 'main_turn', 'cancelled', {Ms(8)}, {Ms(10)}, 0, 0, 0, 0, 0),
            ('u2', 'sess_main', 't1', 'main_turn', 'running', {Ms(15)}, NULL, 0, 0, 0, 0, 0);
            """);

        // Query plan on real winsqlite3: must use model_usage_started_model_idx, never query_source idx or table scan or temp sort.
        var plan = db.Query("EXPLAIN QUERY PLAN " + ZCodeSpeed.Query("sess_main", Ms(-60)))!.Select(r => r[3] ?? "").ToList();
        bool planOk = plan.Count > 0
            && !plan.Any(s => s.StartsWith("SCAN ", StringComparison.Ordinal) || s.Contains("query_source_idx", StringComparison.Ordinal) || s.Contains("TEMP B-TREE", StringComparison.Ordinal))
            && plan.Any(s => s.Contains("model_usage_started_model_idx", StringComparison.Ordinal));
        check("AgentSpeedSqlite: ZCode query uses started_at index under winsqlite3 without query_source scan or temp sort", planOk);

        // Follow ZCODE_HOME + cli\config.json storage.sessionDbPath.
        var data = DataLocations.Resolve(dir, dir, dir, null, null, zcodeOverride: zcodeHome);
        var places = new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), data, new WinSqliteSources());
        var feed = AgentSpeedFeeds.Open(new SpeedTarget("zcode", "sess_main", null, t0), places, t0);
        var first = feed?.Read(t0.AddSeconds(16)).ToList() ?? [];
        var speed1 = TranscriptSpeed.Between(first, t0 - TimeSpan.FromSeconds(30), t0.AddMinutes(5));

        // u2 finishes in place after a 5s response (15..20s); tool gap (4..15s) is outside both responses.
        db.Exec($"""
            UPDATE model_usage
            SET status = 'completed', completed_at = {Ms(20)},
                input_tokens = 26000, output_tokens = 500, cache_read_input_tokens = 25000, cache_creation_input_tokens = 0
            WHERE id = 'u2';
            """);
        var second = feed?.Read(t0.AddSeconds(21)).ToList() ?? [];
        var speed2 = TranscriptSpeed.Between(second, t0 - TimeSpan.FromSeconds(30), t0.AddMinutes(5));

        // Explicit ZCODE_SESSION_DB_PATH override also resolves directly.
        var envData = DataLocations.Resolve(dir, dir, dir, null, null) with { ZCodeSessionDatabase = dbPath };
        var envFeed = AgentSpeedFeeds.Open(new SpeedTarget("zcode", "sess_main", null, t0),
            new SpeedPlaces(new AgentPaths(dir, dir, dir, _ => null), envData, new WinSqliteSources()), t0);

        check("AgentSpeedSqlite: ZCode times main_turn completed rows, excludes subagents/title/running/cancelled, splits cache, and follows custom DB path",
            feed is not null && envFeed is not null && first.Count == 1
            && speed1 is { Input: 4000, CacheWrite: 1000, CacheRead: 20000, Output: 300, Millis: 3000, Responses: 1 }
            && second.Count == 2
            && speed2 is { Input: 5000, CacheWrite: 1000, CacheRead: 45000, Output: 800, Millis: 8000, Responses: 2 }
            && Math.Abs(speed2.PerSecond - 100) < 0.001
            && AgentSpeedFeeds.Open(new SpeedTarget("zcode", "sess_bad'", null, t0), places, t0) is null);
        db.Exec("ALTER TABLE model_usage ADD COLUMN time_to_first_token_ms INTEGER; UPDATE model_usage SET time_to_first_token_ms=1000;");
        var measured = AgentSpeedFeeds.Open(new SpeedTarget("zcode", "sess_main", null, t0), places, t0)!;
        check("ZCode: optional TTFT excludes first-token latency while retaining support for older schemas",
            TranscriptSpeed.Of(measured.Read(t0.AddSeconds(22))) is { AverageFirstTokenMs: 1000, GenerationMs: 6000 });
    }

    internal sealed class WinSqliteSources : IDesktopSources
    {
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
        public string? UnprotectUserData(string base64) => null;
        public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql)
        {
            if (!File.Exists(database)) return null;
            if (sqlite3_open_v2(database, out var db, 1, IntPtr.Zero) != 0) return null;
            try { return ReadRows(db, sql); }
            finally { if (db != IntPtr.Zero) sqlite3_close(db); }
        }
    }

    internal sealed class SqliteDb : IDisposable
    {
        private IntPtr _db;
        private SqliteDb(IntPtr db) => _db = db;

        public static SqliteDb Create(string path)
        {
            File.Delete(path);
            if (sqlite3_open_v2(path, out var db, 6, IntPtr.Zero) != 0)
                throw new InvalidOperationException("Failed to open test SQLite database: " + path);
            return new SqliteDb(db);
        }

        public void Exec(string sql)
        {
            if (sqlite3_exec(_db, sql, IntPtr.Zero, IntPtr.Zero, out var err) != 0)
                throw new InvalidOperationException(Marshal.PtrToStringUTF8(err));
        }

        public List<string?[]>? Query(string sql) => ReadRows(_db, sql);

        public void Dispose()
        {
            if (_db != IntPtr.Zero) { sqlite3_close(_db); _db = IntPtr.Zero; }
        }
    }

    private static List<string?[]>? ReadRows(IntPtr db, string sql)
    {
        if (sqlite3_prepare_v2(db, sql, -1, out var stmt, IntPtr.Zero) != 0) return null;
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

    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, out IntPtr error);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_column_count(IntPtr statement);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3", CallingConvention = CallingConvention.Cdecl)] private static extern int sqlite3_finalize(IntPtr statement);
}
