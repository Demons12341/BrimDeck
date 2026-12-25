using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using static AgentSpeedSqliteTests;
using BrimDeck.Protocol;

// Qoder and Qoder CN 2026-12-17 excerpts. Times and token counts retained, ids shortened and unrelated fields omitted.
internal static class AgentSpeedQoderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 4, 10, 0, TimeSpan.Zero);

    public static void Run(string root, Action<string, bool> check)
    {
        var home = Directory.CreateDirectory(Path.Combine(root, "qoder-speed")).FullName;
        var config = Path.Combine(home, "custom");
        var variables = new Dictionary<string, string> { ["QODER_CONFIG_DIR"] = config, ["QODERCN_CONFIG_DIR"] = config + "-cn" };
        var places = new SpeedPlaces(new AgentPaths(home, home, home, k => variables.GetValueOrDefault(k)),
            DataLocations.Resolve(home, home, home, null, null), new WinSqliteSources());
        var cli = new Sample(Path.Combine(home, ".qoder"), "ab77ea95-2706-461b-ad46-8f8d7f9ab0b1");
        var other = new Sample(config, cli.Id);
        var target = new SpeedTarget("qoder", cli.Id, cli.FileName, Now.AddMinutes(-20));
        var feed = AgentSpeedFeeds.Open(target, places, Now)!;
        check("Qoder uses hook path before QODER_CONFIG_DIR and rejects unrelated paths",
            feed.Source == cli.FileName && AgentSpeedFeeds.Open(target with { Transcript = null }, places, Now)?.Source == other.FileName
            && AgentSpeedFeeds.Open(target with { Session = "different" }, places, Now) is null
            && AgentSpeedFeeds.Open(target with { Transcript = @"\\server\other" }, places, Now) is null);

        string read = cli.Message("03:53:03.315", "2c80d", 19557, 0, 69, "call_225b");
        string answer = cli.Message("03:53:06.411", "c86d7", 19647, 19551, 44);
        File.WriteAllText(cli.FileName, read.Replace("\"tool_use\"", "null") + read + read + answer);
        check("Qoder waits for the segment even when usage arrived first", !feed.Read(Now).Any());
        string first = cli.Turn("b0e0", 44, "11:53:00.014", 45, "11:53:00.054", 47, "11:53:02.985", 76, "11:53:03.822", 77, "11:53:05.753", "call_225b");
        File.WriteAllText(cli.Segment(0), first + first);
        var speed = TranscriptSpeed.Of(feed.Read(Now));
        check("Qoder CLI Read and Stop exclude hook time, split blocks and duplicate seq count once",
            speed == new AgentSpeed(39204, 0, 19551, 113, 4862, 2) && Math.Abs(speed.PerSecond - 23.24) < .01);

        File.WriteAllText(cli.Segment(1), cli.Turn("bef1", 43, "11:53:24.363", 44, "11:53:24.400", 46, "11:53:28.035",
            103, "11:53:33.347", 104, "11:53:35.131", "call_62dd") + """
            {"ts":"2026-12-17T11:53:28.101+08:00","seq":50,"type":"turn.started","turn_id":"child","data":{"is_subagent":true}}
            {"ts":"2026-12-17T11:53:28.112+08:00","seq":51,"type":"loop.iteration.started","turn_id":"child","loop_id":"child:1","data":{"request_index":1}}
            {"ts":"2026-12-17T11:53:29.815+08:00","seq":53,"type":"tool.requested","turn_id":"child","loop_id":"child:1","tool_call_id":"call_4dee"}
            """ + "\n");
        check("Qoder waits for a resumed session's transcript", TranscriptSpeed.Of(feed.Read(Now)) == speed);
        File.AppendAllText(cli.FileName, cli.Message("03:53:28.117", "4e05c", 19747, 19641, 239, "call_62dd")
            + cli.Message("03:53:29.826", "2d29e", 8189, 0, 92, "call_4dee", side: true)
            + cli.Message("03:53:35.383", "16ce6", 20074, 19741, 32).TrimEnd());
        check("Qoder ignores an incomplete JSONL line", feed.Read(Now).Count() == 3);
        File.AppendAllText(cli.FileName, "\n");
        var second = TranscriptSpeed.Between(feed.Read(Now), new DateTimeOffset(2026, 12, 17, 3, 53, 20, TimeSpan.Zero), Now);
        check("Qoder CLI resumes across files with repeated sequence numbers and excludes the Agent wait and sidechain",
            second == new AgentSpeed(39821, 0, 39382, 271, 5419, 2) && Math.Abs(second.PerSecond - 50.01) < .01);

        var desktop = new Sample(config, "b976ff16-aa60-49ca-9488-6721fc8c5597");
        File.WriteAllText(desktop.FileName, desktop.Message("04:02:01.335", "cf118", 25737, 0, 57, "call_5081")
            + desktop.Message("04:02:06.281", "aa3da", 25815, 25731, 122)
            + desktop.Message("04:02:32.483", "64ca7", 25979, 25938, 246, "call_5a80")
            + desktop.Message("04:02:45.997", "383f9", 26268, 25973, 605));
        File.WriteAllText(desktop.Segment(0), desktop.Turn("2f9b", 183, "12:01:57.903", 184, "12:01:57.991", 185, "12:02:01.128",
            230, "12:02:02.800", 231, "12:02:05.565", "call_5081") + desktop.Turn("9ff6", 337, "12:02:29.320", 338, "12:02:29.335",
            340, "12:02:32.361", 433, "12:02:38.569", 434, "12:02:45.480", "call_5a80"));
        var timed = AgentSpeedFeeds.Open(target with { Session = desktop.Id, Transcript = null }, places, Now)!.Read(Now).ToArray();
        check("Qoder desktop has multiple turns in one segment",
            TranscriptSpeed.Of(timed.Take(2)) is { Output: 179, Millis: 5902 } && TranscriptSpeed.Of(timed.Skip(2)) is { Output: 851, Millis: 9937 });

        var cn = new Sample(config + "-cn", "4987fd83-7749-4fce-9fbf-524f31dc5a83");
        var cnTarget = new SpeedTarget("qoder-cn", cn.Id, null, target.TurnStarted);
        File.WriteAllText(cn.FileName, cn.Message("03:52:38.145", "ff80c", 19320, 2432, 100, "Read")
            + cn.Message("03:52:40.117", "b397f", 19438, 19200, 154)
            + cn.Message("03:54:34.995", "466c3", 8195, 2432, 528, "Agent")
            + cn.Message("03:54:41.924", "6c648", 8745, 8576, 130));
        File.WriteAllText(cn.Segment(1), cn.Turn("c23c", 44, "11:52:36.083", 45, "11:52:36.112", 46, "11:52:37.480", 76, "11:52:38.368", 77, "11:52:39.625"));
        File.WriteAllText(cn.Segment(2), """
            {"ts":"2026-12-17T11:53:00.240+08:00","seq":44,"type":"turn.started","turn_id":"ab27","data":{"is_subagent":false}}
            {"ts":"2026-12-17T11:53:00.277+08:00","seq":45,"type":"loop.iteration.started","turn_id":"ab27","loop_id":"ab27:1","data":{"request_index":1}}
            """ + "\n");
        File.WriteAllText(cn.Segment(3), cn.Turn("6d83", 42, "11:54:31.326", 43, "11:54:31.435", 45, "11:54:34.779", 118, "11:54:40.313", 119, "11:54:41.512")
            + """{"ts":"2026-12-17T11:54:34.833+08:00","seq":47,"type":"tool.requested","turn_id":"6d83","loop_id":"6d83:1"}""" + "\n");
        var cnFeed = AgentSpeedFeeds.Open(cnTarget, places, Now)!;
        var values = cnFeed.Read(Now).ToList();
        check("Qoder CN follows QODERCN_CONFIG_DIR and takes the first of two calls after an interrupted run",
            cnFeed.Source == cn.FileName && TranscriptSpeed.Of(values.Take(2)) == new AgentSpeed(38758, 0, 21632, 254, 2625, 2)
            && TranscriptSpeed.Of(values.Skip(2)) == new AgentSpeed(16940, 0, 11008, 658, 4543, 2));
        File.AppendAllText(cn.FileName, cn.Message("03:52:38.145", "ambiguous", 19320, 2432, 100, "Read"));
        check("Qoder CN skips an ambiguous match without tool ids", cnFeed.Read(Now).Count() == 3);

        var cnDesktop = new Sample(config + "-cn", "a914145e-f3f0-4ada-a6ea-3bf43e55a476");
        File.WriteAllText(cnDesktop.FileName, cnDesktop.Message("04:02:34.080", "2bb22", 25845, 2560, 127, "Read")
            + cnDesktop.Message("04:02:37.086", "84f4d", 25990, 25856, 148));
        File.WriteAllText(cnDesktop.Segment(1), cnDesktop.Turn("6456", 199, "12:02:32.051", 200, "12:02:32.099",
            201, "12:02:33.412", 242, "12:02:34.205", 243, "12:02:36.204") + """
            {"ts":"2026-12-17T12:02:37.309+08:00","seq":253,"type":"loop.iteration.finished","turn_id":"6456","loop_id":"6456:2","data":{"request_index":2,"reason":"end_turn"}}
            {"ts":"2026-12-17T12:02:37.570+08:00","seq":254,"type":"turn.finished","turn_id":"6456","data":{"reason":"end_turn","client_request_id":"84f4d","output_tokens":275}}
            """ + "\n");
        var desktopFeed = AgentSpeedFeeds.Open(cnTarget with { Session = cnDesktop.Id }, places, Now)!;
        check("Qoder CN desktop matches client_request_id without adding the turn total",
            TranscriptSpeed.Of(desktopFeed.Read(Now)) == new AgentSpeed(51835, 0, 28416, 275, 3312, 2));
        File.AppendAllText(cnDesktop.Segment(1),
            """{"ts":"2026-12-17T12:02:34.206+08:00","seq":244,"type":"loop.iteration.started","turn_id":"6456","loop_id":"6456:2","data":{"request_index":2}}""" + "\n");
        check("Qoder CN skips retried iterations when the request index is ambiguous", desktopFeed.Read(Now).Single().Output == 127);

        var off = new Sample(config + "-cn", "eba4d307-be02-4a1d-b2c4-e178e3f38bc5");
        File.WriteAllText(off.Segment(1), """
            {"ts":"2026-12-17T11:55:07.028+08:00","seq":44,"type":"turn.started","turn_id":"10a0","data":{"is_subagent":false}}
            {"ts":"2026-12-17T11:55:07.073+08:00","seq":45,"type":"loop.iteration.started","turn_id":"10a0","loop_id":"10a0:1","data":{"request_index":1}}
            {"ts":"2026-12-17T11:55:08.965+08:00","seq":47,"type":"hook.started","turn_id":"10a0","data":{"hook_event_name":"Stop"}}
            """ + "\n");
        File.WriteAllText(off.FileName, off.Message("03:55:09.171", "a0b2a", 0, 0, 0)
            + off.Message("03:55:09.171", "partial", 1, 0, 7).Replace("\"usage\"", "\"absent\""));
        var offFeed = AgentSpeedFeeds.Open(cnTarget with { Session = off.Id }, places, Now)!;
        check("Qoder CN ignores missing and all-zero usage", !offFeed.Read(Now).Any());
        File.AppendAllText(off.FileName, off.Message("03:55:08.900", "a0b2a", 12, 3, 7).Replace("\"cache_creation_input_tokens\":0", "\"cache_creation_input_tokens\":5"));
        check("Qoder keeps cache writes separate and uses assistant time when earlier than Stop",
            TranscriptSpeed.Of(offFeed.Read(Now)) == new AgentSpeed(12, 5, 3, 7, 1827, 1));

        LiveDesktop(config + "-cn", places, check);
        Ide(places, variables, check);
    }

    private static void LiveDesktop(string home, SpeedPlaces places, Action<string, bool> check)
    {
        var sample = new Sample(home, "3d1bf56f-0d40-4ab9-b331-088596558f4a");
        string segment = sample.Segment(0);
        File.WriteAllText(segment, """
            {"ts":"2026-12-17T12:45:55.502+08:00","seq":258,"type":"turn.started","turn_id":"ef86","data":{"is_subagent":false}}
            {"ts":"2026-12-17T12:45:55.543+08:00","seq":259,"type":"loop.iteration.started","turn_id":"ef86","loop_id":"ef86:1","data":{"request_index":1}}
            {"ts":"2026-12-17T12:45:56.601+08:00","seq":260,"type":"hook.started","turn_id":"ef86","data":{"hook_event_name":"Stop"}}
            """ + "\n");
        File.WriteAllText(sample.FileName, sample.Message("04:45:57.373", "aa3fd", 25841, 25600, 45));
        var first = new DateTimeOffset(2026, 12, 17, 4, 45, 55, 450, TimeSpan.Zero);
        var before = first.AddMilliseconds(2010);
        var start = new DateTimeOffset(2026, 12, 17, 4, 46, 17, 35, TimeSpan.Zero);
        var end = start.AddMilliseconds(3846);
        var feed = AgentSpeedFeeds.Open(new SpeedTarget("qoder-cn", sample.Id, sample.FileName, first), places, first)!;
        check("Qoder CN desktop reads the first turn", feed.Read(first.AddSeconds(3)).Single().Output == 45);

        using var writer = new StreamWriter(new FileStream(segment, FileMode.Append, FileAccess.Write, FileShare.ReadWrite));
        writer.Write(sample.Turn("d6d8", 361, "12:46:17.257", 362, "12:46:17.274", 363, "12:46:18.353",
            404, "12:46:19.156", 405, "12:46:19.766", "call_00"));
        writer.Flush();
        File.AppendAllText(sample.FileName, sample.Message("04:46:18.377", "f717d", 25914, 25728, 132, "call_00"));
        var poll = start.AddSeconds(3);
        check("Qoder CN desktop reads an open segment after Stop before the last assistant line",
            TranscriptSpeed.Between(feed.Read(poll), start.AddSeconds(-30), poll.AddMinutes(1), before)
                == new AgentSpeed(25914, 0, 25728, 132, 1079, 1));
        File.AppendAllText(sample.FileName, sample.Message("04:46:20.822", "5dff8", 26064, 25856, 15));
        check("Qoder CN desktop includes the late answer in the second turn while the segment stays open",
            TranscriptSpeed.Between(feed.Read(poll.AddSeconds(3)), start.AddSeconds(-30), end.AddSeconds(15), before)
                == new AgentSpeed(51978, 0, 51584, 147, 1689, 2));
    }

    private sealed class Sample(string home, string session)
    {
        public string Id => session;
        public string FileName { get; } = Create(home, session);

        private static string Create(string home, string session)
        {
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(home, "projects", "test")).FullName, session + ".jsonl");
            File.WriteAllText(path, "");
            return path;
        }

        public string Segment(int number) => Path.Combine(Directory.CreateDirectory(
            Path.Combine(home, "logs", "sessions", "test", session, "segments")).FullName, number + ".jsonl");

        public string Message(string time, string request, int input, int cached, int output, string? call = null, bool side = false)
            => JsonSerializer.Serialize(new
            {
                type = "assistant", sessionId = session, timestamp = $"2026-12-17T{time}Z", isSidechain = side, requestTokenAnchor = new { requestId = request },
                message = new
                {
                    stop_reason = call is null ? "end_turn" : "tool_use", content = new[] { new { type = call is null ? "text" : "tool_use", id = call } },
                    usage = new { input_tokens = input, cache_creation_input_tokens = 0, cache_read_input_tokens = cached, output_tokens = output }
                }
            }) + "\n";

        public string Turn(string turn, int a, string began, int b, string first, int c, string tool, int d, string second, int e, string stop, string? call = null)
        {
            string Line(int seq, string time, string type, object data, int index = 0) => JsonSerializer.Serialize(new
            {
                ts = $"2026-12-17T{time}+08:00", seq, type, turn_id = type == "hook.started" ? session : turn,
                loop_id = $"{turn}:{index}", tool_call_id = type == "tool.requested" ? call : null, data
            }) + "\n";
            return Line(a, began, "turn.started", new { is_subagent = false })
                + Line(b, first, "loop.iteration.started", new { request_index = 1 }, 1)
                + Line(c, tool, "tool.requested", new { }, 1)
                + Line(d, second, "loop.iteration.started", new { request_index = 2 }, 2)
                + Line(e, stop, "hook.started", new { hook_event_name = "Stop", hook_input = new { session_id = session } });
        }
    }

    private static void Ide(SpeedPlaces places, Dictionary<string, string> variables, Action<string, bool> check)
    {
        const string global = "4de44163-4c77-4866-aa9c-ffc1dde5f847", china = "6253bc77-0d30-480d-8667-ccbf02495f19";
        const string child = "ec0baadb-c01b-4a1f-b3eb-ed58f6767594";
        string home = places.Paths.Home;
        string work = Path.Combine(home, "moved", "SharedClientCache");
        variables["VSCODE_PORTABLE"] = Path.Combine(home, "portable");
        variables["VSCODE_APPDATA"] = Path.Combine(home, "editor");
        var paths = places.Paths with { AppData = name => name == "Qoder" ? work : null };
        var desktop = new Database();
        places = places with { Paths = paths, Desktop = desktop };
        var start = DateTimeOffset.FromUnixTimeMilliseconds(1797480375000);
        SpeedTarget Target(string session) => new(session == china ? "qoder-cn" : "qoder", session,
            Path.Combine(home, "projects", "test", "transcript", session + ".jsonl"), start);
        static SqliteDb Create(string path, string session)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var db = SqliteDb.Create(path);
            db.Exec($"""
                CREATE TABLE chat_session(session_id TEXT PRIMARY KEY, parent_session_id TEXT);
                INSERT INTO chat_session VALUES('{session}', '');
                CREATE TABLE chat_message(id TEXT PRIMARY KEY, session_id TEXT, request_id TEXT, role TEXT, gmt_create INTEGER, token_info TEXT);
                CREATE INDEX message_session_id_request_id_gmt_create ON chat_message(session_id,request_id,gmt_create);
                """);
            return db;
        }

        string moved = Path.Combine(work, "cache", "db", "local.db");
        string portable = Path.Combine(variables["VSCODE_PORTABLE"], "user-data", "SharedClientCache", "cache", "db", "local.db");
        using var db = Create(moved, global);
        using var portableDb = Create(portable, global);
        using var cnDb = Create(QoderUsage.IdeDatabase(variables["VSCODE_APPDATA"], QoderUsage.China), china);
        using var fallback = Create(QoderUsage.IdeDatabase(home, QoderUsage.China), china);
        db.Exec($$"""
            INSERT INTO chat_session VALUES('{{child}}','{{global}}');
            INSERT INTO chat_message VALUES
            ('168','{{global}}','read','user',1797480411745,''),
            ('169','{{global}}','read','assistant',1797480414044,'{"prompt_tokens":18017,"completion_tokens":50,"cached_tokens":0}'),
            ('170','{{global}}','read','tool',1797480414648,''),
            ('171','{{global}}','read','assistant',1797480416022,''),
            ('176','{{child}}','sub','user',1797480488576,''),
            ('177','{{child}}','sub','assistant',1797480491142,'{"prompt_tokens":7100,"completion_tokens":32,"cached_tokens":0}');
            """);
        check("Qoder IDE rejects malformed UUIDs before any SQL",
            AgentSpeedFeeds.Open(Target(global + "'"), places, Now) is null && AgentSpeedFeeds.Open(Target("xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"), places, Now) is null
            && desktop.Queries.Count == 0);
        var feed = AgentSpeedFeeds.Open(Target(global), places, Now)!;
        check("Qoder IDE uses backend workDir first and excludes child sessions",
            feed.Source.StartsWith(moved) && TranscriptSpeed.Of(feed.Read(Now)) == new AgentSpeed(18017, null, 0, 50, 2299, 1)
            && AgentSpeedFeeds.Open(Target(child), places, Now) is null);
        check("Qoder IDE queries use indexes for both session and recent messages",
            desktop.Queries.Distinct().All(sql => db.Query("EXPLAIN QUERY PLAN " + sql) is { Count: > 0 } plan
                && plan.All(row => row[3]!.StartsWith("SEARCH "))) && desktop.Queries.Any(q => q.Contains("gmt_create >= 1797480345000")));
        db.Exec("""
            UPDATE chat_message SET token_info='{"prompt_tokens":18128,"completion_tokens":19,"cached_tokens":18011}' WHERE id='171';
            """);
        check("Qoder IDE fills in a pending assistant once", TranscriptSpeed.Of(feed.Read(Now)) == new AgentSpeed(18134, null, 18011, 69, 3673, 2)
            && feed.Read(Now).Count() == 2);
        db.Exec($$"""
            INSERT INTO chat_message VALUES
            ('172','{{global}}','second','user',1797480449315,''),
            ('173','{{global}}','second','assistant',1797480455517,'{"prompt_tokens":18252,"completion_tokens":375,"cached_tokens":18122}'),
            ('174','{{global}}','review','user',1797480485253,''),
            ('175','{{global}}','review','assistant',1797480488268,'{"prompt_tokens":18737,"completion_tokens":191,"cached_tokens":18246}'),
            ('180','{{global}}','review','tool',1797480498788,''),
            ('181','{{global}}','review','assistant',1797480502079,'{"prompt_tokens":18976,"completion_tokens":117,"cached_tokens":18731}');
            """);
        var rows = feed.Read(Now).ToArray();
        check("Qoder IDE groups turns by request and excludes CodeReview execution",
            rows.Length == 5 && TranscriptSpeed.Of(rows.Skip(2).Take(1)) is { Output: 375, Millis: 6202 }
            && TranscriptSpeed.Of(rows.Skip(3)) is { Output: 308, Millis: 6306 });
        cnDb.Exec($$"""
            INSERT INTO chat_message VALUES
            ('1','{{china}}','glob','user',1797480375238,''),
            ('2','{{china}}','glob','assistant',1797480400973,'{"prompt_tokens":16966,"completion_tokens":1326,"cached_tokens":0}'),
            ('3','{{china}}','glob','tool',1797480401634,''),
            ('4','{{china}}','glob','assistant',1797480411187,'{"prompt_tokens":18619,"completion_tokens":425,"cached_tokens":15488}'),
            ('5','{{china}}','glob','tool',1797480411775,''),
            ('6','{{china}}','glob','assistant',1797480420267,'{"prompt_tokens":19072,"completion_tokens":389,"cached_tokens":18560}'),
            ('7','{{china}}','agent','user',1797480442583,''),
            ('8','{{china}}','agent','assistant',1797480455672,'{"prompt_tokens":19554,"completion_tokens":628,"cached_tokens":19072}'),
            ('9','{{china}}','agent','tool',1797480458634,''),
            ('10','{{china}}','agent','assistant',1797480460105,'{"prompt_tokens":20187,"completion_tokens":3,"cached_tokens":19520}');
            """);
        var cn = AgentSpeedFeeds.Open(Target(china), places, Now)!;
        var readings = cn.Read(Now).ToList();
        check("Qoder CN IDE skips a portable database missing the session and reads VSCODE_APPDATA",
            TranscriptSpeed.Of(readings.Take(3)) == new AgentSpeed(20609, null, 34048, 2140, 43780, 3)
            && TranscriptSpeed.Of(readings.Skip(3)) == new AgentSpeed(1149, null, 38592, 631, 14560, 2));
        cnDb.Exec("""
            UPDATE chat_message SET token_info='{"prompt_tokens":1,"completion_tokens":4,"cached_tokens":2}' WHERE id='10';
            """);
        check("Qoder CN IDE replaces changed counts by id and clamps cache reads",
            TranscriptSpeed.Of(cn.Read(Now).Skip(3)) == new AgentSpeed(482, null, 19073, 632, 14560, 2));
        cnDb.Exec($$"""
            INSERT INTO chat_message VALUES
            ('11','{{china}}','late','user',1797480461000,''),
            ('12','{{china}}','late','assistant',1797480462000,''),
            ('13','{{china}}','late','assistant',1797480463000,'{"completion_tokens":123}'),
            ('14','{{china}}','next','user',1797480511000,''),
            ('15','{{china}}','other','assistant',1797480512000,'{"completion_tokens":123}');
            """);
        check("Qoder IDE cannot reuse a pending row's start or borrow one from another turn", cn.Read(Now).Count() == 5);
        cnDb.Exec("""
            UPDATE chat_message SET token_info='{"completion_tokens":42}' WHERE id='12';
            """);
        check("Qoder IDE rechecks pending rows past the normal overlap", cn.Read(Now).Last().Output == 42);
        check("Qoder IDE follows portable and default profiles",
            AgentSpeedFeeds.Open(Target(global), places with { Paths = places.Paths with { AppData = _ => null } }, Now)!.Source.StartsWith(portable)
            && AgentSpeedFeeds.Open(Target(china), places with { Paths = paths with { Variable = _ => null } }, Now)!.Source.StartsWith(QoderUsage.IdeDatabase(home, QoderUsage.China)));
    }

    private sealed class Database : IDesktopSources
    {
        private readonly WinSqliteSources _sqlite = new();
        public readonly List<string> Queries = [];
        public string? ReadCursorToken(string database) => null;
        public Task<IReadOnlyList<LocalEndpoint>> FindAntigravityAsync(CancellationToken cancellation) => Task.FromResult<IReadOnlyList<LocalEndpoint>>([]);
        public IReadOnlyList<string?[]>? QueryDatabase(string database, string sql)
        {
            Queries.Add(sql);
            return _sqlite.QueryDatabase(database, sql);
        }
    }
}
