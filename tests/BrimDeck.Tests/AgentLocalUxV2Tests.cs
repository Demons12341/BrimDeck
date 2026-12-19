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
        Pr621ReviewRegressions(check);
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

    private static void Pr621ReviewRegressions(Action<string, bool> check)
    {
        string temp = Path.Combine(Path.GetTempPath(), "BrimDeck-AgentA3-PR621-" + Guid.NewGuid().ToString("N"));
        try
        {
            // 1 & 2. >512 KiB transcript cumulative count + Claude streaming message.id final record (10 -> 40 = 40).
            string bigTranscript = Path.Combine(temp, "big-claude.jsonl");
            Directory.CreateDirectory(temp);
            using (var sw = new StreamWriter(bigTranscript))
            {
                sw.WriteLine("""{"type":"assistant","message":{"id":"m-early","model":"claude-opus-4","usage":{"input_tokens":500,"output_tokens":10}}}""");
                sw.WriteLine("""{"type":"assistant","message":{"id":"m-early","model":"claude-opus-4","usage":{"input_tokens":500,"output_tokens":40}}}""");
                string pad = new('x', 4000);
                for (int i = 0; i < 160; i++)
                    sw.WriteLine("{\"type\":\"progress\",\"pad\":\"" + pad + "\"}");
                sw.WriteLine("""{"type":"assistant","message":{"id":"m-late","model":"claude-opus-4","usage":{"input_tokens":200,"output_tokens":60}}}""");
            }
            var bigSession = new AgentSession("claude", "Claude Code", "s-big", AgentState.Done, "app", "", "", T0, T0) { Transcript = bigTranscript };
            var bigUsage = AgentUsageLinker.ReadTranscriptUsage(bigSession);

            // 3. MatchProviderQuota aligns with DashboardUsage: excludes LocalQuota when not selected by settings.
            var localSnap = new ProviderSnapshot(ProviderId.Claude);
            localSnap.Configurations = [ProviderCatalog.LocalQuota];
            localSnap.Metrics = [UsageMetric.FromQuota(new Quota("Local", 20, null))];
            var onlineEmpty = new ProviderSnapshot(ProviderId.Claude);
            var (remNoLocal, _) = AgentUsageLinker.MatchProviderQuota(bigSession, [onlineEmpty, localSnap]);
            var onlineSettings = new DeckSettings
            {
                Apps = [new AppEntry { Id = ProviderId.Claude, Enabled = true, QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Claude, QuotaOnline = true }]
            };
            var (remOnlineRow, _) = AgentUsageLinker.MatchProviderQuota(bigSession, [onlineEmpty, localSnap], onlineSettings);
            var localSettings = new DeckSettings
            {
                Apps = [new AppEntry { Id = ProviderId.Claude, Enabled = true, QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Claude, QuotaOnline = false }]
            };
            var (remOptInLocal, lblOptInLocal) = AgentUsageLinker.MatchProviderQuota(bigSession, [onlineEmpty, localSnap], localSettings);

            // 4. >64 newer task dirs must not drop an active ui_messages.json inside an older task dir.
            var now = DateTimeOffset.UtcNow;
            string tasksRoot = Path.Combine(temp, "Roaming", "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks");
            for (int i = 0; i < 70; i++)
            {
                string d = Path.Combine(tasksRoot, $"newer-{i:D3}");
                Directory.CreateDirectory(d);
                string f = Path.Combine(d, "ui_messages.json");
                File.WriteAllText(f, $"[{{\"ts\":{now.AddDays(-2).ToUnixTimeMilliseconds()},\"type\":\"say\",\"say\":\"task\",\"text\":\"Old {i}\"}}]");
                File.SetLastWriteTimeUtc(f, now.AddDays(-2).UtcDateTime);
                Directory.SetLastWriteTimeUtc(d, now.AddMinutes(-i).UtcDateTime);
            }
            string activeOldDir = Path.Combine(tasksRoot, "active-old-dir");
            Directory.CreateDirectory(activeOldDir);
            string activeUi = Path.Combine(activeOldDir, "ui_messages.json");
            long tsNow = now.ToUnixTimeMilliseconds();
            // 6. Also exercises {"tokensIn":null,"tokensOut":"bad","cost":null} non-number JSON safety without aborting Scan.
            File.WriteAllText(activeUi, $$"""
                [
                  {"ts": {{tsNow}}, "type": "say", "say": "task", "text": "Fix lock retry"},
                  {"ts": {{tsNow}}, "type": "say", "say": "api_req_started", "text": "{\"tokensIn\":null,\"tokensOut\":\"bad\",\"cost\":null}"},
                  {"ts": {{tsNow}}, "type": "say", "say": "api_req_started", "text": "{\"tokensIn\":300,\"tokensOut\":120,\"cost\":0.01}"}
                ]
                """);
            Directory.SetLastWriteTimeUtc(activeOldDir, now.AddDays(-10).UtcDateTime);
            File.SetLastWriteTimeUtc(activeUi, now.UtcDateTime);

            // 5. Transient exclusive lock failure must not be cached as final; next scan after unlock must succeed.
            var reader = new LocalAgentStateReader();
            List<LocalAgentObservation> lockedScan;
            using (new FileStream(activeUi, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                lockedScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), now);
            }
            var unlockedScan = reader.Scan(Path.Combine(temp, "Roaming"), Path.Combine(temp, "Home"), now);
            var unlockedObs = unlockedScan.FirstOrDefault(o => o.SessionId == "vscode:active-old-dir");

            // 8. Local snapshot idempotency: repeated unchanged snapshot does not add turns or reset Since; real Idle downgrade passes.
            var sessions = new AgentSessions();
            var t1 = T0;
            bool firstApplied = unlockedObs is not null && sessions.Apply(unlockedObs.ToNoticeMessage(), t1);
            var s1 = sessions.Find("cline", "vscode:active-old-dir");
            bool replayApplied = unlockedObs is not null && sessions.Apply(unlockedObs.ToNoticeMessage(), t1.AddSeconds(15));
            var s2 = sessions.Find("cline", "vscode:active-old-dir");
            var updatedObs = unlockedObs is not null ? unlockedObs with { TokenOutput = 240, UpdatedAt = unlockedObs.UpdatedAt.AddSeconds(20) } : null;
            bool midTurnApplied = updatedObs is not null && sessions.Apply(updatedObs.ToNoticeMessage(), t1.AddSeconds(20));
            var s3 = sessions.Find("cline", "vscode:active-old-dir");
            var idleObs = updatedObs is not null ? updatedObs with { State = AgentSessionStates.Idle } : null;
            bool idleApplied = idleObs is not null && sessions.Apply(idleObs.ToNoticeMessage(), t1.AddMinutes(35));
            var s4 = sessions.Find("cline", "vscode:active-old-dir");

            // 10, 11 & 13. Privacy safe title/project (C:\Users\alice -> Project="alice" hidden) + token-boundary workspace matching.
            bool privacyTitleOk = AgentPrivacy.SafeSessionTitle("Secret prompt", "Claude Code", "alice", privacyMode: true) == "Claude Code"
                && AgentPrivacy.SafeProject("alice", privacyMode: true) == ""
                && !AgentPrivacy.SanitizeForDiagnostics("--model sk-1234567890abcdef").Contains("sk-1234567890abcdef");
            bool windowMatchOk = AgentPrivacy.TitleMatchesWorkspace("app - Visual Studio Code", "app", @"D:\work\app")
                && AgentPrivacy.TitleMatchesWorkspace("[app] main.cs", "app", null)
                && !AgentPrivacy.TitleMatchesWorkspace("app-test - Visual Studio Code", "app", @"D:\work\app")
                && !AgentPrivacy.TitleMatchesWorkspace("myapp - Visual Studio Code", "app", @"D:\work\app");

            // Round-2 follow-ups: (a) monotonic usage gate rejects pre-Forget token after same-key recreation;
            // (b) extension update without HostHwnd preserves inferred HostHwndSourceKind instead of promoting it.
            var usageGate = new AgentUsageGate();
            long preForgetTok = usageGate.Begin("claude\u0001s-reuse");
            usageGate.Invalidate("claude\u0001s-reuse");
            long recreatedTok = usageGate.Begin("claude\u0001s-reuse");
            bool gateMonotonicOk = recreatedTok > preForgetTok
                && usageGate.TryAccept("claude\u0001s-reuse", recreatedTok)
                && !usageGate.TryAccept("claude\u0001s-reuse", preForgetTok);

            var hwndSessions = new AgentSessions();
            hwndSessions.Apply(new NoticeMessage
            {
                Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s-hwnd",
                State = AgentSessionStates.Working, HostApp = "vscode", HostPid = 4200, HostHwnd = 98765,
                Workspace = @"D:\work\app", SourceKind = AgentSourceKinds.Hook
            }, T0);
            hwndSessions.Apply(new NoticeMessage
            {
                Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s-hwnd",
                State = AgentSessionStates.Idle, HostApp = "vscode", Workspace = @"D:\work\app",
                SourceKind = AgentSourceKinds.Extension, ReadOnly = true
            }, T0.AddSeconds(2));
            var hwndSession = hwndSessions.Find("claude", "s-hwnd");
            bool hwndProvenanceOk = hwndSession is { HostHwnd: 98765, HostSourceKind: AgentSourceKinds.Extension, HostHwndSourceKind: AgentSourceKinds.Hook };

            check("AgentV2 PR621 regressions: full transcript & final msg usage, quota LocalQuota alignment, >64 dirs, lock retry, null JSON, local idempotency, privacy, monotonic usage gate & hwnd provenance",
                bigUsage is { Model: "claude-opus-4", TokenInput: 700, TokenOutput: 100 }
                && remNoLocal is null
                && remOnlineRow is null
                && remOptInLocal == 80 && lblOptInLocal == "Local"
                && !lockedScan.Any(o => o.SessionId == "vscode:active-old-dir")
                && unlockedObs is { Prompt: "Fix lock retry", TokenInput: 300, TokenOutput: 120, State: AgentSessionStates.Working }
                && firstApplied && !replayApplied && midTurnApplied && idleApplied
                && s1 is { Turns.Count: 1 } && s2 is { Turns.Count: 1 } && s2.Since == s1.Since
                && s3 is { Turns.Count: 1 } && s3.Since == s1.Since && s3.TokenOutput == 240
                && s4 is { State: AgentState.Idle }
                && privacyTitleOk
                && windowMatchOk
                && gateMonotonicOk
                && hwndProvenanceOk);
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (IOException) { }
        }
    }
}
