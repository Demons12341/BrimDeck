using static TestSqlite;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// TRAE and TRAE CN model output speed reading (TraeSpeed): indexed SQLite query plan, turn timing without tool time,
// sub-agent exclusion, unfinished/malformed rows, token reconciliation, custom --user-data-dir / VSCODE_APPDATA, and
// IDE + SOLO database selection.
internal static class AgentSpeedTraeTests
{
    private const long T0 = 1796990800; // 2026-12-11T12:06:40Z
    private static DateTimeOffset At(long offsetSeconds) => DateTimeOffset.FromUnixTimeSeconds(T0 + offsetSeconds);

    public static void Run(string root, Action<string, bool> check)
    {
        // 1. Real SQLite database: verify EXPLAIN QUERY PLAN uses indexes (no table scan, no temp B-tree) and executes
        //    cleanly over multi-response turns, sub-agents, unfinished rows, soft deletes, and invalid JSON.
        var dir = Path.Combine(root, "trae-speed");
        var roaming = Path.Combine(dir, "roaming");
        var traeDb = Path.Combine(roaming, "Trae", "ModularData", "ai-agent", "database.db");
        Directory.CreateDirectory(Path.GetDirectoryName(traeDb)!);
        const string sid = "6b1be7743017d9f7851d5233";

        BuildDatabase(traeDb, db =>
        {
            Exec(db, """
                CREATE TABLE chat_session (id INTEGER PRIMARY KEY AUTOINCREMENT, session_id TEXT NOT NULL);
                CREATE UNIQUE INDEX uniq_chat_session_session_id ON chat_session (session_id);
                CREATE TABLE agent_run (id INTEGER PRIMARY KEY AUTOINCREMENT, agent_run_id TEXT NOT NULL UNIQUE, parent_run_id TEXT);
                CREATE UNIQUE INDEX idx_agent_run_agent_run_id ON agent_run (agent_run_id);
                CREATE TABLE history_v2 (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    history_v2_id TEXT NOT NULL,
                    session_id TEXT NOT NULL,
                    messages TEXT NOT NULL,
                    created_at INTEGER NOT NULL,
                    deleted_at INTEGER NOT NULL DEFAULT 0,
                    agent_run_id TEXT NOT NULL DEFAULT ''
                );
                CREATE UNIQUE INDEX idx_history_v2_history_v2_id ON history_v2 (history_v2_id);
                CREATE INDEX idx_history_v2_session_id ON history_v2 (session_id);
                CREATE TABLE server_history_info (
                    history_id TEXT NOT NULL PRIMARY KEY,
                    client_history_id TEXT NOT NULL,
                    messages TEXT NOT NULL,
                    created_at INTEGER NOT NULL,
                    is_deleted BOOLEAN NULL DEFAULT FALSE,
                    extra_info TEXT NULL
                );
                CREATE INDEX idx_server_history_info_client_history_id ON server_history_info (client_history_id);
                """);

            Exec(db, $$"""
                INSERT INTO chat_session (session_id) VALUES ('{{sid}}');
                INSERT INTO agent_run (agent_run_id, parent_run_id) VALUES ('run-main', NULL), ('run-sub', 'run-main');

                -- Older turn well before TurnStarted - 2 min: excluded by created_at filter.
                INSERT INTO history_v2 (history_v2_id, session_id, messages, created_at, agent_run_id) VALUES
                  ('old-u', '{{sid}}', '{"raw_messages":[{"role":"user"}]}', {{T0 - 600}}, 'run-main'),
                  ('old-a', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 - 595}}, 'run-main');
                INSERT INTO server_history_info (history_id, client_history_id, messages, created_at, extra_info) VALUES
                  ('s-old-a', 'old-a', '{"raw_messages":[{"role":"assistant"}]}', {{T0 - 595}}, '{"exact_prompt_tokens_v1":"1000","exact_output_tokens_v1":"999","exact_total_tokens_v1":"1999"}');

                -- Other session: must never leak into this session.
                INSERT INTO history_v2 (history_v2_id, session_id, messages, created_at, agent_run_id) VALUES
                  ('other-u', 'other_session_1234', '{"raw_messages":[{"role":"user"}]}', {{T0 + 1}}, 'run-main'),
                  ('other-a', 'other_session_1234', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 3}}, 'run-main');
                INSERT INTO server_history_info (history_id, client_history_id, messages, created_at, extra_info) VALUES
                  ('s-other-a', 'other-a', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 3}}, '{"exact_prompt_tokens_v1":"500","exact_output_tokens_v1":"500","exact_total_tokens_v1":"1000"}');

                -- Current turn: user at +4s -> assistant1 at +8s (200 out, 4s); tool runs 16s -> tool at +24s -> assistant2 at +26s (100 out, 2s).
                -- Total: 300 out / 6000ms = 50 tok/s.
                INSERT INTO history_v2 (history_v2_id, session_id, messages, created_at, agent_run_id) VALUES
                  ('h1', '{{sid}}', '{"raw_messages":[{"role":"user"}]}', {{T0 + 4}}, 'run-main'),
                  ('h2', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 8}}, 'run-main'),
                  -- Sub-agent rows inside the same session during the tool call: must be excluded and must not disturb pending.
                  ('sub-u', '{{sid}}', '{"raw_messages":[{"role":"user"}]}', {{T0 + 10}}, 'run-sub'),
                  ('sub-a', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 12}}, 'run-sub'),
                  ('h3', '{{sid}}', '{"raw_messages":[{"role":"tool"}]}', {{T0 + 24}}, 'run-main'),
                  ('h4', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 26}}, 'run-main'),
                  -- Unfinished / no-usage assistant row followed by another assistant row: neither counts.
                  ('h5', '{{sid}}', '{"raw_messages":[{"role":"user"}]}', {{T0 + 30}}, 'run-main'),
                  ('h6', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 32}}, 'run-main'),
                  ('h7', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 34}}, 'run-main'),
                  -- Malformed JSON row + soft-deleted row: query must not fail and rows must not count.
                  ('h8', '{{sid}}', '{not-json', {{T0 + 36}}, 'run-main'),
                  ('h9', '{{sid}}', '{"raw_messages":[{"role":"user"}]}', {{T0 + 37}}, 'run-main'),
                  ('h10', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 39}}, 'run-main'),
                  ('h11', '{{sid}}', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 40}}, 'run-main');
                UPDATE history_v2 SET deleted_at = 1 WHERE history_v2_id = 'h11';

                INSERT INTO server_history_info (history_id, client_history_id, messages, created_at, is_deleted, extra_info) VALUES
                  ('s2', 'h2', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 8}}, 0, '{"exact_prompt_tokens_v1":"19000","exact_output_tokens_v1":"200","exact_reasoning_tokens_v1":"50","exact_total_tokens_v1":"19200"}'),
                  ('s-sub', 'sub-a', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 12}}, 0, '{"exact_prompt_tokens_v1":"5000","exact_output_tokens_v1":"9999","exact_total_tokens_v1":"14999"}'),
                  ('s4', 'h4', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 26}}, 0, '{"exact_prompt_tokens_v1":"19500","exact_output_tokens_v1":"100","exact_reasoning_tokens_v1":"20","exact_total_tokens_v1":"19600"}'),
                  ('s6', 'h6', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 32}}, 0, '{}'),
                  ('s7', 'h7', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 34}}, 0, '{"exact_prompt_tokens_v1":"19600","exact_output_tokens_v1":"80","exact_total_tokens_v1":"19680"}'),
                  ('s8', 'h8', '{bad', {{T0 + 36}}, 0, '{bad'),
                  ('s10', 'h10', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 39}}, 1, '{"exact_prompt_tokens_v1":"19700","exact_output_tokens_v1":"70","exact_total_tokens_v1":"19770"}'),
                  ('s11', 'h11', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 40}}, 0, '{"exact_prompt_tokens_v1":"19800","exact_output_tokens_v1":"60","exact_total_tokens_v1":"19860"}');
                """);

            var sql = TraeSpeed.BuildQuery(sid, T0 - 120);
            var plan = Rows(db, "EXPLAIN QUERY PLAN " + sql).Select(r => r[^1] ?? "").ToList();
            bool usesIndexes = plan.Count > 0 && plan.All(p => !p.Contains("SCAN ", StringComparison.Ordinal) && !p.Contains("TEMP B-TREE", StringComparison.Ordinal));
            check("AgentSpeed (TRAE): query runs with no table scan or temp B-tree", usesIndexes);
        });

        var desktop = new SqliteDesktop();
        var places = new SpeedPlaces(new AgentPaths(dir, roaming, dir, _ => null), DataLocations.Resolve(dir, roaming, dir, null, null), desktop);
        var feed = AgentSpeedFeeds.Open(new SpeedTarget("trae", sid, null, At(0)), places, At(1));
        var timed = feed?.Read(At(45)).ToList() ?? [];
        var speed = TranscriptSpeed.Between(timed, At(0) - TimeSpan.FromSeconds(30), At(45));
        check("AgentSpeed (TRAE): times responses from preceding user/tool row, excludes tool time, sub-agents, unfinished/deleted/malformed rows",
            feed is not null && feed.Source == traeDb + "|" + sid
            && timed.Count == 2
            && speed is { Input: 38500, CacheWrite: null, CacheRead: null, Output: 300, Millis: 6000, Responses: 2 }
            && Math.Abs(speed.PerSecond - 50) < 0.001);

        // 2. Unreadable database does not throw and keeps last known responses; fixed SQL stays identical across polls.
        int callsBefore = desktop.Calls;
        string? firstSql = desktop.LastSql;
        desktop.FailNext = true;
        var kept = feed!.Read(At(48)).ToList();
        desktop.FailNext = false;
        var reread = feed.Read(At(51)).ToList();
        check("AgentSpeed (TRAE): failed query keeps last responses and repeated polls reuse one fixed SQL string",
            kept.Count == 2 && reread.Count == 2 && desktop.Calls == callsBefore + 2 && desktop.LastSql == firstSql);

        // 3. Token reconciliation: reasoning added when completion excludes it, cache subtracted when prompt includes it,
        //    zero-second responses clamped to Shortest (500ms) by TranscriptSpeed.Of, >15m dropped, invalid session IDs rejected.
        var parsed = TraeSpeed.Parse([
            // Ascending rows also work; row 1->2: prompt includes cache (2000 read, 500 write), completion excludes reasoning (30).
            ["1", (T0 + 0).ToString(), "user", null, null, null, null, null, null, null],
            ["2", (T0 + 2).ToString(), "assistant", "10000", "70", "30", "10100", "2000", "500", null],
            // Same-second response: 0s delta -> accepted as TimedResponse and clamped to 500ms by TranscriptSpeed.Of.
            ["3", (T0 + 5).ToString(), "tool", null, null, null, null, null, null, null],
            ["4", (T0 + 5).ToString(), "assistant", "10500", "50", "10", "10550", null, null, null],
            // Over 15 minutes: dropped.
            ["5", (T0 + 10).ToString(), "user", null, null, null, null, null, null, null],
            ["6", (T0 + 1000).ToString(), "assistant", "11000", "40", null, "11040", null, null, null],
        ]);
        var combined = TranscriptSpeed.Of(parsed);
        check("AgentSpeed (TRAE): reconciles reasoning and cache tokens, clamps 0s to 500ms, drops >15m, and rejects unsafe session IDs",
            parsed.Count == 2
            && parsed[0] is { Input: 7500, CacheRead: 2000, CacheWrite: 500, Output: 100 }
            && parsed[1] is { Input: 10500, Output: 50 }
            && parsed[0] is { ThinkingTokens: 30, NoCacheRead: false, NoCacheWrite: false } && parsed[1] is { ThinkingTokens: 10, NoCacheRead: true, NoCacheWrite: true }
            && combined is { Output: 150, Millis: 2500, Responses: 2 }
            && AgentSpeedFeeds.Open(new SpeedTarget("trae", "bad'session", null, At(0)), places, At(1)) is null
            && AgentSpeedFeeds.Open(new SpeedTarget("trae", "", null, At(0)), places, At(1)) is null);

        // 4. Custom --user-data-dir override (TRAE CN) and multi-database (IDE + SOLO) selection.
        var moved = Path.Combine(dir, "moved-trae-cn");
        var movedDb = Path.Combine(moved, "ModularData", "ai-agent", "database.db");
        Directory.CreateDirectory(Path.GetDirectoryName(movedDb)!);
        BuildDatabase(movedDb, db =>
        {
            Exec(db, """
                CREATE TABLE chat_session (id INTEGER PRIMARY KEY AUTOINCREMENT, session_id TEXT NOT NULL);
                CREATE TABLE agent_run (id INTEGER PRIMARY KEY AUTOINCREMENT, agent_run_id TEXT NOT NULL UNIQUE, parent_run_id TEXT);
                CREATE TABLE history_v2 (id INTEGER PRIMARY KEY AUTOINCREMENT, history_v2_id TEXT NOT NULL, session_id TEXT NOT NULL, messages TEXT NOT NULL, created_at INTEGER NOT NULL, deleted_at INTEGER NOT NULL DEFAULT 0, agent_run_id TEXT NOT NULL DEFAULT '');
                CREATE TABLE server_history_info (history_id TEXT NOT NULL PRIMARY KEY, client_history_id TEXT NOT NULL, messages TEXT NOT NULL, created_at INTEGER NOT NULL, is_deleted BOOLEAN NULL DEFAULT FALSE, extra_info TEXT NULL);
                """);
            Exec(db, $$"""
                INSERT INTO chat_session (session_id) VALUES ('cn_sess_1');
                INSERT INTO history_v2 (history_v2_id, session_id, messages, created_at) VALUES
                  ('u1', 'cn_sess_1', '{"raw_messages":[{"role":"user"}]}', {{T0 + 10}}),
                  ('a1', 'cn_sess_1', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 13}});
                INSERT INTO server_history_info (history_id, client_history_id, messages, created_at, extra_info) VALUES
                  ('sa1', 'a1', '{"raw_messages":[{"role":"assistant"}]}', {{T0 + 13}}, '{"exact_prompt_tokens_v1":"18000","exact_output_tokens_v1":"90","exact_total_tokens_v1":"18090"}');
                """);
        });
        var cnDesktop = new SqliteDesktop { Redirects = { ["Trae CN"] = moved } };
        var cnPlaces = new SpeedPlaces(new AgentPaths(dir, roaming, dir, _ => null), DataLocations.Resolve(dir, roaming, dir, null, null), cnDesktop);
        var cnFeed = AgentSpeedFeeds.Open(new SpeedTarget("trae-cn", "cn_sess_1", null, At(10)), cnPlaces, At(15));
        var cnSpeed = cnFeed is null ? null : TranscriptSpeed.Between(cnFeed.Read(At(15)), At(0), At(30));

        // Both Trae and TRAE SOLO exist: Open probes chat_session and selects the database holding the session.
        var soloDb = Path.Combine(roaming, "TRAE SOLO", "ModularData", "ai-agent", "database.db");
        Directory.CreateDirectory(Path.GetDirectoryName(soloDb)!);
        BuildDatabase(soloDb, db =>
        {
            Exec(db, """
                CREATE TABLE chat_session (id INTEGER PRIMARY KEY AUTOINCREMENT, session_id TEXT NOT NULL);
                CREATE TABLE agent_run (id INTEGER PRIMARY KEY AUTOINCREMENT, agent_run_id TEXT NOT NULL UNIQUE, parent_run_id TEXT);
                CREATE TABLE history_v2 (id INTEGER PRIMARY KEY AUTOINCREMENT, history_v2_id TEXT NOT NULL, session_id TEXT NOT NULL, messages TEXT NOT NULL, created_at INTEGER NOT NULL, deleted_at INTEGER NOT NULL DEFAULT 0, agent_run_id TEXT NOT NULL DEFAULT '');
                CREATE TABLE server_history_info (history_id TEXT NOT NULL PRIMARY KEY, client_history_id TEXT NOT NULL, messages TEXT NOT NULL, created_at INTEGER NOT NULL, is_deleted BOOLEAN NULL DEFAULT FALSE, extra_info TEXT NULL);
                INSERT INTO chat_session (session_id) VALUES ('solo_sess_9');
                """);
        });
        var soloFeed = AgentSpeedFeeds.Open(new SpeedTarget("trae", "solo_sess_9", null, At(0)), places, At(1));
        var missingMulti = AgentSpeedFeeds.Open(new SpeedTarget("trae", "unknown_sess", null, At(0)), places, At(1));
        check("AgentSpeed (TRAE): follows --user-data-dir for trae-cn and selects the matching database across Trae and TRAE SOLO",
            cnFeed is not null && cnFeed.Source == movedDb + "|cn_sess_1" && cnSpeed is { Output: 90, Millis: 3000, Responses: 1 }
            && soloFeed is not null && soloFeed.Source == soloDb + "|solo_sess_9"
            && missingMulti is null);
    }

    private sealed class SqliteDesktop : IDesktopSources
    {
        public Dictionary<string, string> Redirects { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool FailNext;
        public int Calls;
        public string? LastSql;

        public string? UserDataDirectory(string application) => Redirects.GetValueOrDefault(application);
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);

        public IReadOnlyList<string?[]>? QueryTraeDatabase(string database, string sql)
        {
            Calls++;
            LastSql = sql;
            return FailNext ? null : Read(database, sql);
        }
    }

    private static void BuildDatabase(string path, Action<IntPtr> setup)
    {
        var db = Open(path, write: true);
        try { setup(db); }
        finally { Close(db); }
    }
}
