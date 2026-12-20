using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Agents.LocalState;
using BrimDeck.Protocol;

internal static class AgentLocalUxV2Tests
{
    public static void Run(Action<string, bool> check)
    {
        LocalStateEdgeCases(check);
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentExtension-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var paths = new AgentPaths(temp, temp, temp, _ => null);
            using var prices = new Pricing(temp);
            var reader = new LocalAgentStateReader(prices);
            check("Price for the test model", prices.TrySetManual("test-turn", new TokenPrices(1, 2, 0.5m, 1, 2), false, out _));
            var turn = new AgentTurn("test", now, now.AddSeconds(8), AgentTurnEnd.Done, "text");
            var request = new TimedResponse(now, now.AddSeconds(2), 100, 0, 0, 50) { Model = "test-turn" };
            var reported = request with { Start = now.AddSeconds(3), End = now.AddSeconds(5), ReportedCostUsd = 0.123m };
            var previous = request with { Start = now.AddSeconds(-7), End = now.AddSeconds(-4), Model = "old" };
            var one = AgentTurnUsage.Measure([previous, request, reported], turn, now.AddSeconds(-3), now, prices, "claude");
            var next = request with { Start = now.AddSeconds(8), End = now.AddSeconds(9) };
            var partial = turn with { Speed = TranscriptSpeed.Of([request]) };
            check("Speed: catch up a late step without including the following turn or replacing a full sample with a tail",
                AgentTurnUsage.CatchUp([previous, request, reported, next], partial, now.AddSeconds(-3), now.AddSeconds(10), prices, "claude") == one
                && AgentTurnUsage.CatchUp([reported, next], turn with { Speed = one }, null, now.AddSeconds(10), prices, "claude") is null
                && AgentTurnUsage.CatchUp([request, reported], partial, null, now.AddSeconds(30), prices, "claude") is null);
            check("Hover: only this turn, reported price takes precedence, and the wire preserves both fields",
                one is { Responses: 2, Model: "test-turn" } && one.CostUsd == prices.Estimate(new TokenEntry("", now, "test-turn", 100, 0, 0, 0, 50)) + .123m
                && one.CostUsd > .123m && AgentSpeed.FromWire(one.ToWire()) == one);
            check("Hover: an unknown price does not show an incomplete subtotal",
                AgentTurnUsage.Measure([request, reported with { Model = null, ReportedCostUsd = null }], turn, null, now, prices, "claude") is { CostUsd: null });
            var t = new TranscriptSpeed(TranscriptSpeed.Form.Codex);
            t.Add("""{"type":"turn_context","timestamp":"2026-12-17T00:00:00Z","payload":{"model":"test-turn"}}""");
            t.Add("""{"type":"event_msg","timestamp":"2026-12-17T00:00:01Z","payload":{"type":"task_started"}}""");
            t.Add("""{"type":"token_usage_record","timestamp":"2026-12-17T00:00:02Z","payload":{"usage":{"output_tokens":10}}}""");
            check("Codex reads the model from the turn context", t.Timed().Single().Model == "test-turn");
            foreach (var ext in LocalAgentStateReader.ClineFamily)
            {
                var tool = DesktopAgents.Find(ext.Harness)!;
                check(ext.Name + " is off and absent before discovery", !DesktopAgents.Detected(tool, paths)
                    && !new DeckSettings().AgentDesktopOn.Contains(tool.Id));
                var dir = Path.Combine(temp, "Code", "User", "globalStorage", ext.ExtensionId, "tasks", "job");
                Directory.CreateDirectory(dir);
                var file = Path.Combine(dir, "ui_messages.json");
                File.WriteAllText(file, "[{");
                check(ext.Name + " tolerates a partial write", reader.Scan(temp, temp, now, tool.Id).Count == 0);
                File.WriteAllText(file, """
                    [{"type":"say","say":"task","text":"Check build"},
                     {"type":"say","say":"api_req_started","text":"{\"tokensIn\":10,\"tokensOut\":5,\"cost\":0.012,\"modelId\":\"example\"}"},
                     {"type":"ask","ask":"command","text":"test"}]
                    """);
                var obs = reader.Scan(temp, temp, now, tool.Id).Single();
                var report = obs.ToNoticeMessage();
                check(ext.Name + " is observed alone and can only remind",
                    DesktopAgents.Detected(tool, paths) && report.AppId == tool.Id && report.ReadOnly == true
                    && report.SourceKind == AgentSourceKinds.LocalState && report.TokenOutput == 5 && report.CostUsd == .012
                    && report.Model == "example" && obs.Alert(false) is { Level: "persistent" });
                var sessions = new AgentSessions();
                sessions.Apply(report, now);
                check(ext.Name + " keeps the title even if the first state is waiting",
                    sessions.Find(tool.Id, obs.SessionId) is { Shown: "Check build", IsReadOnly: true });
                File.WriteAllText(file, """
                    [{"type":"say","say":"api_req_started","text":"{\"tokensIn\":100,\"tokensOut\":50,\"modelId\":\"test-turn\"}"}]
                    """);
                var usage = reader.Scan(temp, temp, now, tool.Id).Single();
                check(ext.Name + " estimates known model requests without inventing a speed",
                    usage.CostUsd > 0 && usage.ToNoticeMessage().TurnSpeed is null);
            }
            // A long task's messages run past what was once read whole (4 MB): the session is still listed, with the title from its
            // first message and the usage of every request, before and after the long tool output.
            {
                var dir = Path.Combine(temp, "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "long");
                Directory.CreateDirectory(dir);
                // The long output has escapes all through it and a byte that is not UTF-8 (a tool's raw output): it is shown by its start.
                string output = string.Concat(Enumerable.Repeat("line\\n\\u4e2d\\\"", 600_000));
                var bytes = System.Text.Encoding.UTF8.GetBytes(
                    "[{\"type\":\"say\",\"say\":\"task\",\"text\":\"Long task\"}," +
                    "{\"type\":\"say\",\"say\":\"api_req_started\",\"text\":\"{\\\"tokensIn\\\":10,\\\"tokensOut\\\":5,\\\"cost\\\":0.01}\"}," +
                    "{\"type\":\"say\",\"say\":\"tool\",\"text\":\"" + output + "\"}," +
                    "{\"type\":\"say\",\"say\":\"api_req_started\",\"text\":\"{\\\"tokensIn\\\":20,\\\"tokensOut\\\":7,\\\"cost\\\":0.02}\"}," +
                    "{\"type\":\"say\",\"say\":\"text\",\"text\":\"bad \u0001 byte\"}," +
                    "{\"type\":\"ask\",\"ask\":\"command\",\"text\":\"npm test\"}]");
                bytes[Array.IndexOf(bytes, (byte)1)] = 0xFF;
                File.WriteAllBytes(Path.Combine(dir, "ui_messages.json"), bytes);
                var big = reader.Scan(temp, temp, now, "cline").SingleOrDefault(o => o.SessionId.EndsWith("long", StringComparison.Ordinal));
                check("Cline reads a task whose messages pass 4 MB, title and usage whole",
                    big is { Prompt: "Long task", State: AgentSessionStates.Approval, TokenInput: 30, TokenOutput: 12 } && Math.Abs((big.CostUsd ?? 0) - .03) < 1e-9);
                Directory.Delete(dir, recursive: true);
            }
            string shared = Path.Combine(temp, ".cline", "data", "tasks", "job");
            Directory.CreateDirectory(shared);
            File.WriteAllText(Path.Combine(shared, "ui_messages.json"), """
                [{"type":"say","say":"api_req_started","modelInfo":{"modelId":"test-turn"},
                  "text":"{\"tokensIn\":13,\"tokensOut\":6,\"cacheReads\":5,\"cost\":0}"}]
                """);
            check("Cline shared tasks take the model from modelInfo, keep zero charges and avoid duplicate editor copies",
                reader.Scan(temp, temp, now, "cline").Single() is { HostApp: "", Model: "test-turn", TokenOutput: 6, CostUsd: 0 });
            string cont = Path.Combine(temp, ".continue", "sessions");
            Directory.CreateDirectory(cont);
            File.WriteAllText(Path.Combine(cont, "sessions.json"), """[{"sessionId":"c1","title":"Review"}]""");
            check("Continue lists recent sessions without inventing activity or a host",
                DesktopAgents.Detected(DesktopAgents.Find("continue")!, paths)
                && reader.Scan(temp, temp, now, "continue").Single() is { State: AgentSessionStates.Idle, HostApp: "", CostUsd: null });
        }
        finally { Directory.Delete(temp, true); }
    }

    private static void LocalStateEdgeCases(Action<string, bool> check)
    {
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentA3-Edge-" + Guid.NewGuid().ToString("N"));
        try
        {
            var baseNow = DateTimeOffset.UtcNow;
            string clineDir = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "old-dir-new-file");
            Directory.CreateDirectory(clineDir);
            string uiFile = Path.Combine(clineDir, "ui_messages.json");
            long tsNow = baseNow.ToUnixTimeMilliseconds();
            File.WriteAllText(uiFile, $"[{{\"ts\":{tsNow},\"type\":\"say\",\"say\":\"task\",\"text\":\"Live task\"}},{{\"ts\":{tsNow},\"type\":\"ask\",\"ask\":\"command\",\"text\":\"npm run\"}}]");
            Directory.SetLastWriteTimeUtc(clineDir, baseNow.AddDays(-3).UtcDateTime);
            File.SetLastWriteTimeUtc(uiFile, baseNow.UtcDateTime);

            string contDir = Path.Combine(temp, "Home", ".continue", "sessions");
            Directory.CreateDirectory(contDir);
            var contItems = new List<string>();
            for (int i = 0; i < 10; i++)
                contItems.Add($"{{\"sessionId\":\"c-{i}\",\"title\":\"T{i}\",\"dateCreated\":{baseNow.AddMinutes(-20 + i).ToUnixTimeMilliseconds()}}}");
            contItems.Add("{\"sessionId\":\"bad-ts\",\"title\":\"Bad\",\"dateCreated\":9999999999999999}");
            File.WriteAllText(Path.Combine(contDir, "sessions.json"), "[" + string.Join(",", contItems) + "]");

            var reader = new LocalAgentStateReader();
            var firstScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), baseNow);
            var firstCline = firstScan.FirstOrDefault(o => o.Harness == "cline");
            var secondScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), baseNow.AddMinutes(45));
            var secondCline = secondScan.FirstOrDefault(o => o.Harness == "cline");
            var contList = firstScan.Where(o => o.Harness == "continue").ToList();

            check("AgentV2 LocalState edges: checks file mtime over dir mtime, downgrades cached stale state, and skips corrupt Continue timestamps",
                firstCline is { State: AgentSessionStates.Approval }
                && secondCline is { State: AgentSessionStates.Idle }
                && contList.Count == 6
                && contList[0].SessionId == "c-9"
                && !contList.Any(c => c.SessionId == "bad-ts")
                && !contList.Any(c => c.SessionId == "c-0"));
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }
}
