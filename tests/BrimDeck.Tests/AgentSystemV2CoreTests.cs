using System.Diagnostics;
using System.Text;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

internal static class AgentSystemV2CoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 1, 0, 0, TimeSpan.Zero);

    public static void Run(Action<string, bool> check)
    {
        IdentityAndMultiSource(check);
        OutOfOrderAndDedup(check);
        ConcurrentAskRegistry(check);
        BaselineFixesAndRegressions(check);
        PerformanceBudget(check);
    }

    private static void IdentityAndMultiSource(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        var win = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Working, Title = "win task", Context = "repo-a" };
        var wslUbu = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Ubuntu-24.04", State = AgentSessionStates.Approval, Title = "wsl task", Context = "repo-b" };
        var wslDeb = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Debian", State = AgentSessionStates.Done, Body = "deb ok" };
        var ssh = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Env = AgentEnvironments.Ssh, RemoteHost = "prod-01", State = AgentSessionStates.Working, Title = "ssh task" };

        sessions.Apply(win, T0);
        sessions.Apply(wslUbu, T0.AddSeconds(1));
        sessions.Apply(wslDeb, T0.AddSeconds(2));
        sessions.Apply(ssh, T0.AddSeconds(3));

        bool isolated = sessions.Count == 4
            && sessions.Find(AgentIdentity.FormatKey("claude", "windows", "", "s1"))?.Prompt == "win task"
            && sessions.Find(AgentIdentity.FormatKey("claude", "wsl", "Ubuntu-24.04", "s1"))?.State == AgentState.Approval
            && sessions.Find(AgentIdentity.FormatKey("claude", "wsl", "Debian", "s1"))?.State == AgentState.Done
            && sessions.Find(AgentIdentity.FormatKey("claude", "ssh", "prod-01", "s1"))?.RemoteHost == "prod-01";
        check("AgentV2 Core Identity: Windows, multi-WSL distros and SSH sessions with identical native ID stay isolated", isolated);

        bool parsed = AgentIdentity.TryParseKey(AgentIdentity.FormatKey("codex", "wsl", "Ubuntu", "abc"), out var id1)
            && id1 is { Harness: "codex", Environment: "wsl", Namespace: "Ubuntu", NativeSessionId: "abc" }
            && AgentIdentity.TryParseKey("claude\u0001legacy-1", out var id2)
            && id2 is { Harness: "claude", Environment: "windows", Namespace: "", NativeSessionId: "legacy-1" };
        check("AgentV2 Core Identity: canonical key round-trips both legacy local and scoped remote formats", parsed);

        // Multi-source authority: extension enriches host/workspace without overwriting live hook state
        var ext = new NoticeMessage
        {
            Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1",
            State = AgentSessionStates.Idle, HostApp = "vscode", Workspace = @"D:\repo-a",
            SourceKind = AgentSourceKinds.Extension
        };
        sessions.Apply(ext, T0.AddSeconds(5));
        var merged = sessions.Find(AgentIdentity.FormatKey("claude", "windows", "", "s1"));
        check("AgentV2 Core MultiSource: extension enriches host/workspace without overwriting live hook state",
            merged is { State: AgentState.Working, HostApp: "vscode", WorkspacePath: @"D:\repo-a", SourceKind: AgentSourceKinds.Hook, HostSourceKind: AgentSourceKinds.Extension });

        // Read-only authority gate: both wait and non-wait read-only messages strip actions
        var weakWait = new NoticeMessage
        {
            Type = NoticeTypes.Notify, AppName = "Cline", Title = "Run?", Wait = true,
            SourceKind = AgentSourceKinds.LocalState, ReadOnly = true,
            Actions = [new NoticeActionInfo { Key = "allow", Label = "Allow" }]
        };
        var (weakInput, weakWaitPlan) = AgentAsks.FromPipe(weakWait, new DeckSettings(), _ => null);
        var weakNonWait = new NoticeMessage
        {
            Type = NoticeTypes.Notify, AppName = "Cline", Title = "Note",
            SourceKind = AgentSourceKinds.LocalState, ReadOnly = true,
            Actions = [new NoticeActionInfo { Key = "allow", Label = "Allow" }]
        };
        var (weakNonWaitInput, _) = AgentAsks.FromPipe(weakNonWait, new DeckSettings(), _ => null);
        check("AgentV2 Core Authority: read-only sources strip actionable buttons for both wait and non-wait notices",
            !weakInput.Awaited && weakInput.Actions.Count == 0 && weakWaitPlan is null && weakNonWaitInput.Actions.Count == 0);
    }

    private static void OutOfOrderAndDedup(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        var m1 = new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-1", Seq = 10, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Working, Title = "build", CreatedAt = T0 };
        bool first = sessions.Apply(m1, T0);
        bool dup = sessions.Apply(m1, T0.AddSeconds(1));
        bool staleSeq = sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-2", Seq = 9, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Done }, T0.AddSeconds(2));

        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-3", Seq = 11, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Done, Body = "finished", CreatedAt = T0.AddSeconds(5), TurnId = "t1" }, T0.AddSeconds(5));
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "ev-4", AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Working, Call = "late-tool", CreatedAt = T0.AddSeconds(4) }, T0.AddSeconds(6));
        var afterLate = sessions.Find("claude", "s1");

        check("AgentV2 Core Ordering: deduplicates EventId, rejects stale Seq, and blocks late async Working from regressing Done",
            first && !dup && !staleSeq && afterLate is { State: AgentState.Done, Message: "finished" });
    }

    private static void ConcurrentAskRegistry(Action<string, bool> check)
    {
        var reg = new AgentAskRegistry();
        string sessionKey = AgentIdentity.FormatKey("claude", "windows", "", "s1");
        reg.Register(sessionKey, "agent:claude:s1#req-1", "claude", "s1", "req-1", AgentAskKind.Approval, "Run A", "npm test", "Bash", "call-1", true, T0, TimeSpan.FromMinutes(1));
        reg.Register(sessionKey, "agent:claude:s1#req-2", "claude", "s1", "req-2", AgentAskKind.Approval, "Run B", "git status", "Bash", "call-2", true, T0.AddSeconds(1), TimeSpan.FromMinutes(1));

        bool twoPending = reg.PendingCount(sessionKey) == 2 && reg.AllPending().Count == 2;
        bool win1 = reg.TrySettle("agent:claude:s1#req-1", AgentAskStatus.Answered, AgentHook.Allow, T0.AddSeconds(2), out var s1);
        bool doubleClick = reg.TrySettle("agent:claude:s1#req-1", AgentAskStatus.Answered, AgentHook.Deny, T0.AddSeconds(3), out _);
        bool handBack2 = reg.TryHandBack("agent:claude:s1#req-2", T0.AddSeconds(4), out var s2);
        var parsedKey = AgentKeys.AskFull("agent:claude:s1#req-2");
        check("AgentV2 Core Concurrency: parallel asks coexist, enforce single-winner settlement, support HandBack and parse scoped ReplaceId",
            twoPending && win1 && !doubleClick && s1?.ActionKey == AgentHook.Allow
            && handBack2 && s2?.Status == AgentAskStatus.HandedBack && reg.PendingCount(sessionKey) == 0
            && parsedKey is ("claude", "s1", "req-2"));

        reg.Register(sessionKey, "agent:claude:s1#req-3", "claude", "s1", "req-3", AgentAskKind.Approval, "Run C", "ls", "Bash", "call-3", true, T0.AddSeconds(5), TimeSpan.FromSeconds(10));
        reg.Register(sessionKey, "agent:claude:s1#req-4", "claude", "s1", "req-4", AgentAskKind.Approval, "Run D", "pwd", "Bash", "call-4", true, T0.AddSeconds(6), TimeSpan.FromSeconds(10));
        bool emptySafe = reg.SettleByCall(sessionKey, "", AgentAskStatus.NativeHandled, T0.AddSeconds(7)).Count == 0
            && reg.SettleByCall(sessionKey, null, AgentAskStatus.NativeHandled, T0.AddSeconds(7)).Count == 0;
        var closed = reg.SettleByCall(sessionKey, "call-3", AgentAskStatus.NativeHandled, T0.AddSeconds(8));
        var expired = reg.PruneExpired(T0.AddMinutes(2));
        for (int i = 0; i < 140; i++)
            reg.Register("cap", "agent:c:cap#" + i, "c", "cap", "r" + i, AgentAskKind.Approval, "t", "x", null, null, false, T0.AddSeconds(i), TimeSpan.FromMinutes(30));
        check("AgentV2 Core Concurrency: SettleByCall ignores empty stamps, isolates siblings, prunes expired, and enforces cap 128",
            emptySafe && closed.Count == 1 && closed[0].RequestId == "req-3"
            && expired.Count == 1 && expired[0].RequestId == "req-4"
            && reg.AllPending().Count == AgentAskRegistry.MaxPendingAsks);
    }

    private static void BaselineFixesAndRegressions(Action<string, bool> check)
    {
        // Parallel PendingCalls preservation + Workspace enrichment + WSL Restore namespace
        var sessions = new AgentSessions();
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Working, Title = "t", Workspace = @"D:\repo" }, T0);
        const string bridgeJson = """{"version":1,"type":"agent","eventId":"vsc-1","seq":1,"appId":"vscode","appName":"Visual Studio Code","session":"ide-vscode-1","state":"idle","context":"repo","workspace":"D:\\repo","env":"windows","hostApp":"vscode","sourceKind":"extension","readOnly":true}""";
        var bridgeMsg = NoticeProtocol.Deserialize(Encoding.UTF8.GetBytes(bridgeJson));
        bool wireOk = bridgeMsg is not null && NoticeProtocol.Validate(bridgeMsg) is null
            && sessions.EnrichHostByWorkspace(bridgeMsg) && sessions.Count == 1 && sessions.Find("claude", "p1")?.HostApp == "vscode";

        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Approval, Call = "call-A" }, T0.AddSeconds(1));
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Approval, Call = "call-B" }, T0.AddSeconds(2));
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Working, Call = "call-B" }, T0.AddSeconds(3));
        var afterB = sessions.Find("claude", "p1");
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Working, Call = "call-A" }, T0.AddSeconds(4));
        var afterA = sessions.Find("claude", "p1");

        var restored = new AgentSessions();
        var legacyWsl = new AgentSession("claude", "Claude Code", "w1", AgentState.Working, "app", "hi", "", T0, T0) { Environment = AgentEnvironments.Wsl, Namespace = "", Distro = "Ubuntu-24.04" };
        restored.Restore([legacyWsl], T0.AddMinutes(1), TimeSpan.FromHours(1));
        var rWsl = restored.Find(AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Ubuntu-24.04", "w1"));

        // Failed priority in AgentStacks
        var sFail = new AgentSession("claude", "Claude Code", "f1", AgentState.Failed, "app", "", "err", T0, T0);
        var sWork = new AgentSession("claude", "Claude Code", "w1", AgentState.Working, "app", "go", "", T0, T0.AddSeconds(10));
        var stack = AgentStacks.Of([sWork, sFail]);

        // TomlHooks comment resilience, WslAgentHarnesses dsh discovery, WslTranscriptWatcher Rollback, ProcessAncestry
        var kimi = AgentHarnesses.Find("kimi")!;
        string kimiInstalled = AgentHarnesses.Installed(kimi, "", @"C:\BrimDeck\brim.exe")!;
        string afterRemove = AgentHarnesses.Removed(kimi, kimiInstalled.Replace("event = \"Stop\"", "event = \"Stop\"\n# note"))!;
        bool dshWsl = WslAgentHarnesses.Evidence(AgentHarnesses.Find("dsh")!, @"\\wsl.localhost\Ubuntu\home\me").Any();
        var watcher = new WslTranscriptWatcher();
        var obs1 = watcher.ObserveTracked(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude", Session = "s1", Context = "p1", State = AgentSessionStates.Working }, T0);
        var obs2 = watcher.ObserveTracked(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Other", Session = "s1", Context = "p2", State = AgentSessionStates.Working, Title = "new" }, T0.AddSeconds(5));
        watcher.Rollback(obs2!.Value);
        bool hostsOk = ProcessAncestry.ClassifyExecutable("Code.exe") == "vscode"
            && ProcessAncestry.ClassifyExecutable("idea64.exe") == "idea"
            && ProcessAncestry.DisplayName("idea") == "IntelliJ IDEA";

        check("AgentV2 Core Regressions: camelCase bridge enrichment, PendingCalls, WSL Restore, Failed stack priority, TOML/DSH/Rollback/Ancestry",
            wireOk
            && afterB is { State: AgentState.Approval, Call: "call-A" } && afterB.PendingCalls.Contains("call-A")
            && afterA is { State: AgentState.Working, Call: null, PendingAskCount: 0 }
            && rWsl is { Namespace: "Ubuntu-24.04", ConnectionHealth: AgentConnectionHealth.Restored }
            && stack is { Label: AgentLabel.Failed, Front.Id: "f1" }
            && !afterRemove.Contains("brim.exe", StringComparison.Ordinal)
            && dshWsl && watcher.IsCurrent("claude\u0001s1", obs1!.Value.Generation) && hostsOk);
    }

    private static void PerformanceBudget(Action<string, bool> check)
    {
        var sessions = new AgentSessions();
        var swApply = Stopwatch.StartNew();
        for (int i = 0; i < 10_000; i++)
        {
            sessions.Apply(new NoticeMessage
            {
                Type = NoticeTypes.Agent, EventId = "perf-" + i, AppId = "claude", AppName = "Claude Code",
                Session = "s-" + (i % 200),
                State = (i % 4) switch { 0 => AgentSessionStates.Working, 1 => AgentSessionStates.Approval, 2 => AgentSessionStates.Working, _ => AgentSessionStates.Done },
                Title = i % 4 == 0 ? "task " + i : null, Context = "proj"
            }, T0.AddMilliseconds(i));
        }
        swApply.Stop();

        var swRead = Stopwatch.StartNew();
        int total = 0;
        for (int i = 0; i < 10_000; i++) total += sessions.All.Count;
        swRead.Stop();

        Console.WriteLine($"BENCH AgentV2 Core: 10000 Apply={swApply.ElapsedMilliseconds}ms, 10000 CachedAll(200 sessions)={swRead.ElapsedMilliseconds}ms");
        check("AgentV2 Core Performance: 10k event ingest < 1500ms and 10k cached All reads < 100ms",
            total == 2_000_000 && swApply.ElapsedMilliseconds < 1500 && swRead.ElapsedMilliseconds < 100);
    }
}
