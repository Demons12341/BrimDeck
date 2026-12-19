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
            var reader = new LocalAgentStateReader();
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
            }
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
