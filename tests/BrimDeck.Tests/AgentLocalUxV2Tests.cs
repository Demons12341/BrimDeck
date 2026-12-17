using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Agents.LocalState;
using BrimDeck.Protocol;

internal static class AgentLocalUxV2Tests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

    public static void Run(Action<string, bool> check)
    {
        LocalStateAndUsageLink(check);
        LocalStateEdgeCases(check);
        PrivacySanitization(check);
    }

    private static void LocalStateAndUsageLink(Action<string, bool> check)
    {
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentA3-" + Guid.NewGuid().ToString("N"));
        try
        {
            string clineDir = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "task-101");
            Directory.CreateDirectory(clineDir);
            File.WriteAllText(Path.Combine(clineDir, "ui_messages.json"), """
                [
                  {"ts": 1797200000000, "type": "say", "say": "task", "text": "Refactor parser"},
                  {"ts": 1797200005000, "type": "say", "say": "api_req_started", "text": "{\"tokensIn\":1200,\"tokensOut\":450,\"cost\":0.025}"},
                  {"ts": 1797200010000, "type": "ask", "ask": "command", "text": "dotnet test"}
                ]
                """);
            string corruptDir = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "task-partial");
            Directory.CreateDirectory(corruptDir);
            File.WriteAllText(Path.Combine(corruptDir, "ui_messages.json"), "[{\"ts\":1797200000000,\"type\":\"say\"");

            string contDir = Path.Combine(temp, "Home", ".continue", "sessions");
            Directory.CreateDirectory(contDir);
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(contDir, "sessions.json"), $"[{{\"sessionId\":\"cnt-1\",\"title\":\"Explain mutex\",\"workspaceDirectory\":\"D:\\\\repo\",\"dateCreated\":{nowMs}}}]");

            var reader = new LocalAgentStateReader();
            var list = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), DateTimeOffset.UtcNow);
            var cline = list.FirstOrDefault(o => o.Harness == "cline");
            var cont = list.FirstOrDefault(o => o.Harness == "continue");

            string transcript = Path.Combine(temp, "claude-session.jsonl");
            File.WriteAllLines(transcript,
            [
                """{"type":"assistant","message":{"id":"m1","model":"claude-sonnet-4","usage":{"input_tokens":1000,"cache_read_input_tokens":500,"output_tokens":200}}}""",
                """{"type":"assistant","message":{"id":"m1","model":"claude-sonnet-4","usage":{"input_tokens":1000,"cache_read_input_tokens":500,"output_tokens":200}}}""",
                """{"type":"assistant","message":{"id":"m2","model":"claude-sonnet-4","usage":{"input_tokens":300,"output_tokens":150}}}"""
            ]);
            var session = new AgentSession("claude", "Claude Code", "s1", AgentState.Done, "app", "", "", T0, T0) { Transcript = transcript };
            var usage = AgentUsageLinker.ReadTranscriptUsage(session);
            var snap = new ProviderSnapshot(ProviderId.Claude);
            snap.Metrics = [UsageMetric.FromQuota(new Quota("5h", 35, null))];
            var (rem, qLabel) = AgentUsageLinker.MatchProviderQuota(session, [snap]);

            check("AgentV2 LocalState & UsageLink: reads real Cline/Continue files safely, tolerates partial JSON, and links exact transcript tokens + quota",
                cline is { Prompt: "Refactor parser", TokenInput: 1200, TokenOutput: 450, HostApp: "vscode" }
                && cline.ToNoticeMessage() is { ReadOnly: true, SourceKind: AgentSourceKinds.LocalState }
                && cont is { Prompt: "Explain mutex", SessionId: "cnt-1" }
                && usage is { Model: "claude-sonnet-4", TokenInput: 1800, TokenOutput: 350 }
                && rem == 65 && qLabel == "5h");
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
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

    private static void PrivacySanitization(Action<string, bool> check)
    {
        string raw = @"Authorization: Bearer eyJhbGciOi.secret123 sk-1234567890abcdef C:\Users\alice\repo /home/bob/src";
        string sanitized = AgentPrivacy.SanitizeForDiagnostics(raw);
        bool privacyOk = !sanitized.Contains("secret123") && !sanitized.Contains("sk-1234567890abcdef")
            && !sanitized.Contains("alice") && !sanitized.Contains("bob")
            && sanitized.Contains("[REDACTED]") && sanitized.Contains("<user>");
        check("AgentV2 Privacy: redacts credentials, bearer tokens, and Windows/POSIX usernames", privacyOk);
    }
}
