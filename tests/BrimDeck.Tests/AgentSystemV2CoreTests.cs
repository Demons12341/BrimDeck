using System.Diagnostics;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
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
        ReviewHardeningRegressions(check);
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
        bool win1 = reg.TrySettle(sessionKey, "agent:claude:s1#req-1", AgentAskStatus.Answered, AgentHook.Allow, T0.AddSeconds(2), out var s1);
        bool doubleClick = reg.TrySettle(sessionKey, "agent:claude:s1#req-1", AgentAskStatus.Answered, AgentHook.Deny, T0.AddSeconds(3), out _);
        bool handBack2 = reg.TryHandBack(sessionKey, "agent:claude:s1#req-2", T0.AddSeconds(4), out var s2);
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
        // A comment of the user's before their own table after BrimDeck's stays when BrimDeck's hooks are removed or written again.
        string withNote = kimiInstalled.TrimEnd() + "\n\n# my own hook\n[[hooks]]\nevent = \"Stop\"\ncommand = \"mine\"\n";
        string noteRemoved = AgentHarnesses.Removed(kimi, withNote)!, noteRewritten = AgentHarnesses.Installed(kimi, withNote, @"C:\BrimDeck\brim.exe")!;
        bool notesKept = noteRemoved.ReplaceLineEndings("\n").Contains("# my own hook\n[[hooks]]", StringComparison.Ordinal) && noteRemoved.Contains("command = \"mine\"", StringComparison.Ordinal)
            && !noteRemoved.Contains("brim.exe", StringComparison.Ordinal) && noteRewritten.Contains("# my own hook", StringComparison.Ordinal);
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
            && !afterRemove.Contains("brim.exe", StringComparison.Ordinal) && notesKept
            && dshWsl && watcher.IsCurrent("claude\u0001s1", obs1!.Value.Generation) && hostsOk);
    }

    private static void ReviewHardeningRegressions(Action<string, bool> check)
    {
        // A call id longer than the protocol keeps is carried as a digest, so the notice's key and the call's end still match;
        // a blank one is none.
        string longId = new string('r', 80);
        string? carried = AgentKeysWire.Request(longId);
        var clipped = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "qoder", Session = "s", State = "working", RequestId = carried };
        NoticeProtocol.ClipTexts(clipped);
        check("Agent request ids: long ids travel as a stable digest that survives the protocol's limit, blank ids are none",
            carried is { Length: <= AgentKeysWire.RequestLimit } && carried == AgentKeysWire.Request(longId) && clipped.RequestId == carried
            && AgentKeysWire.For("qoder", "s", clipped.RequestId) == AgentKeysWire.For("qoder", "s", carried)
            && AgentKeysWire.Request("  ") is null && AgentKeysWire.Request(" id ") == "id");

        // An ask handed back to the tool still waits there after another ask of the session was answered here; its call's end closes it.
        var handing = new AgentAskRegistry();
        handing.Register("claude\u0001h", "agent:claude:h#A", "claude", "h", "A", AgentAskKind.Approval, "t", "s", "Bash", "call-A", true, T0, TimeSpan.FromMinutes(5));
        handing.Register("claude\u0001h", "agent:claude:h#B", "claude", "h", "B", AgentAskKind.Approval, "t", "s", "Bash", "call-B", true, T0, TimeSpan.FromMinutes(5));
        handing.TryHandBack("claude\u0001h", "agent:claude:h#A", T0.AddSeconds(1), out _);
        handing.TrySettle("claude\u0001h", "agent:claude:h#B", AgentAskStatus.Answered, "allow", T0.AddSeconds(2), out _);
        int waitingInTool = handing.HandedBackCount("claude\u0001h"), waitingHere = handing.PendingCount("claude\u0001h");
        bool ended = handing.TrySettleByRequestId("claude\u0001h", "A", AgentAskStatus.NativeHandled, T0.AddSeconds(3), out _);
        check("Agent asks: one handed back to the tool counts as waiting until its call ends",
            waitingInTool == 1 && waitingHere == 0 && ended && handing.HandedBackCount("claude\u0001h") == 0);

        // #1: AgentAskRegistry composite key isolates Windows vs WSL asks sharing identical ReplaceKey
        var reg = new AgentAskRegistry();
        string winKey = AgentIdentity.FormatKey("claude", AgentEnvironments.Windows, "", "s1");
        string ubuKey = AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Ubuntu-24.04", "s1");
        reg.Register(winKey, "agent:claude:s1#r1", "claude", "s1", "r1", AgentAskKind.Approval, "Win", "cmd", "Bash", "c1", true, T0, TimeSpan.FromMinutes(1));
        reg.Register(ubuKey, "agent:claude:s1#r1", "claude", "s1", "r1", AgentAskKind.Approval, "Ubu", "cmd", "Bash", "c1", true, T0.AddSeconds(1), TimeSpan.FromMinutes(1));
        bool winSettled = reg.TrySettle(winKey, "agent:claude:s1#r1", AgentAskStatus.Answered, AgentHook.Allow, T0.AddSeconds(2), out _);
        bool ubuStillPending = reg.PendingCount(winKey) == 0 && reg.PendingCount(ubuKey) == 1 && reg.Find(ubuKey, "agent:claude:s1#r1")?.IsPending == true;
        check("AgentV2 Review #1: AgentAskRegistry isolates Windows and WSL sessions sharing the same ReplaceKey",
            winSettled && ubuStillPending);

        // #2: EnrichHostByWorkspace isolates WSL namespaces and refuses project-name fallback when both sides have differing paths
        var wsSessions = new AgentSessions();
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Ubuntu", State = AgentSessionStates.Working, Workspace = "/home/me/repo", Context = "repo" }, T0);
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", Distro = "Debian", State = AgentSessionStates.Working, Workspace = "/home/me/repo", Context = "repo" }, T0);
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "w1", State = AgentSessionStates.Working, Workspace = @"D:\a\repo", Context = "repo" }, T0);
        wsSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "w2", State = AgentSessionStates.Working, Workspace = @"D:\b\repo", Context = "repo" }, T0);
        wsSessions.EnrichHostByWorkspace(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "vscode", Session = "ide-1", State = AgentSessionStates.Idle, Env = AgentEnvironments.Wsl, Distro = "Ubuntu", Workspace = "/home/me/repo", Context = "repo", HostApp = "vscode", SourceKind = AgentSourceKinds.Extension, ReadOnly = true });
        wsSessions.EnrichHostByWorkspace(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "vscode", Session = "ide-2", State = AgentSessionStates.Idle, Env = AgentEnvironments.Windows, Workspace = @"D:\a\repo", Context = "repo", HostApp = "vscode", SourceKind = AgentSourceKinds.Extension, ReadOnly = true });
        check("AgentV2 Review #2: EnrichHostByWorkspace isolates namespaces and never cross-matches differing non-empty workspace paths",
            wsSessions.Find(AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Ubuntu", "s1"))?.HostApp == "vscode"
            && wsSessions.Find(AgentIdentity.FormatKey("claude", AgentEnvironments.Wsl, "Debian", "s1"))?.HostApp is null
            && wsSessions.Find("claude", "w1")?.HostApp == "vscode"
            && wsSessions.Find("claude", "w2")?.HostApp is null);

        // #3: Failed turn events across Claude, Cursor, Kimi, and Antigravity emit AgentSessionStates.Failed
        static JsonElement Json(string raw) { using var doc = JsonDocument.Parse(raw); return doc.RootElement.Clone(); }
        var claudeFail = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"StopFailure","session_id":"s1","error":"rate_limit"}"""), false);
        var cursorFail = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor", Json("""{"hook_event_name":"stop","conversation_id":"c1","status":"error"}"""), false);
        var kimiFail = AgentHook.Plan(AgentHookFormats.Kimi, "kimi", "Kimi Code", Json("""{"hook_event_name":"StopFailure","session_id":"k1","error_message":"timeout"}"""), false);
        var agyFail = AgentHook.Plan(AgentHookFormats.Antigravity, "antigravity", "Antigravity", Json("""{"hookEventName":"Stop","conversationId":"a1","terminationReason":"error","error":"quota"}"""), false);
        check("AgentV2 Review #3: Claude/Cursor/Kimi/Antigravity error terminations emit Failed state",
            claudeFail.Report?.State == AgentSessionStates.Failed
            && cursorFail.Report?.State == AgentSessionStates.Failed
            && kimiFail.Report?.State == AgentSessionStates.Failed
            && agyFail.Report?.State == AgentSessionStates.Failed);

        // #4: SubagentStop never clears a parent session's active approval
        var subSessions = new AgentSessions();
        subSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "p1", State = AgentSessionStates.Approval, Call = "c1", RequestId = "tu-1" }, T0);
        var subStopPlan = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"SubagentStop","session_id":"p1","agent_id":"sub-1","agent_type":"Explore"}"""), false);
        var bareSubStop = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"SubagentStop","session_id":"p1"}"""), false);
        bool subAccepted = false;
        if (subStopPlan.Report is not null) subSessions.Apply(subStopPlan.Report, T0.AddSeconds(1), out subAccepted);
        check("AgentV2 Review #4: SubagentStop preserves parent session active Approval and drops bare stop pings",
            bareSubStop.Report is null && !subAccepted && subSessions.Find("claude", "p1")?.State == AgentState.Approval);

        // #5: Two concurrent identical-command approvals with distinct RequestId stay isolated on partial completion
        var dupCallSessions = new AgentSessions();
        var planA = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"PermissionRequest","session_id":"s1","tool_use_id":"tu-1","tool_name":"Bash","tool_input":{"command":"npm test"}}"""), false);
        var planB = AgentHook.Plan(AgentHookFormats.Claude, "claude", "Claude Code", Json("""{"hook_event_name":"PermissionRequest","session_id":"s1","tool_use_id":"tu-2","tool_name":"Bash","tool_input":{"command":"npm test"}}"""), false);
        dupCallSessions.Apply(planA.Report!, T0);
        dupCallSessions.Apply(planB.Report!, T0.AddSeconds(1));
        var regDup = new AgentAskRegistry();
        regDup.Register(winKey, planA.Ask!.ReplaceId!, "claude", "s1", "tu-1", AgentAskKind.Approval, "A", "npm test", "Bash", planA.Report!.Call, false, T0, TimeSpan.FromMinutes(1));
        regDup.Register(winKey, planB.Ask!.ReplaceId!, "claude", "s1", "tu-2", AgentAskKind.Approval, "B", "npm test", "Bash", planB.Report!.Call, false, T0.AddSeconds(1), TimeSpan.FromMinutes(1));
        bool ambiguousRegistryBlocked = regDup.SettleByCall(winKey, planA.Report!.Call, AgentAskStatus.NativeHandled, T0.AddSeconds(2)).Count == 0
            && regDup.PendingCount(winKey) == 2;
        dupCallSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s1", State = AgentSessionStates.Working, Call = planA.Report!.Call }, T0.AddSeconds(2), out bool ambiguousSessionAccepted);
        bool ambiguousSessionBlocked = !ambiguousSessionAccepted && dupCallSessions.Find("claude", "s1") is { State: AgentState.Approval, PendingCalls.Count: 2 };
        bool partialAccepted = false;
        dupCallSessions.Apply(planA.Answered!, T0.AddSeconds(3), out partialAccepted);
        var afterOne = dupCallSessions.Find("claude", "s1");
        bool settledA = regDup.TrySettleByRequestId(winKey, "tu-1", AgentAskStatus.NativeHandled, T0.AddSeconds(3), out var askA);
        dupCallSessions.Apply(planB.Answered!, T0.AddSeconds(4));
        var afterBoth = dupCallSessions.Find("claude", "s1");
        check("AgentV2 Review #5: concurrent identical-call approvals isolate RequestId completions and block ambiguous Call-only settlement",
            planA.Report!.Call == planB.Report!.Call && ambiguousRegistryBlocked && ambiguousSessionBlocked
            && partialAccepted && afterOne is { State: AgentState.Approval, PendingCalls.Count: 1 }
            && settledA && askA?.RequestId == "tu-1" && regDup.PendingCount(winKey) == 1
            && afterBoth is { State: AgentState.Working, PendingAskCount: 0 });

        // #6: Long session IDs + domain-separated hashed vs literal RequestId stay within MaxField (256) without collisions
        string longSession = new('x', 240);
        string key1 = AgentKeysWire.For("claude", longSession, "req-1");
        string key2 = AgentKeysWire.For("claude", longSession, "req-2");
        string sess225 = new('x', 225);
        string longReq = new('x', 20);
        string literalHashReq = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(longReq)))[..16].ToLowerInvariant();
        string kLong = AgentKeysWire.For("claude", sess225, longReq);
        string kLit = AgentKeysWire.For("claude", sess225, literalHashReq);
        string kPref = AgentKeysWire.For("claude", sess225, "h:" + literalHashReq);
        check("AgentV2 Review #6: AgentKeysWire.For bounds long keys and domain-separates hashed vs literal RequestId",
            key1.Length <= NoticeProtocol.MaxField && key2.Length <= NoticeProtocol.MaxField && key1 != key2
            && NoticeProtocol.Clip(key1, NoticeProtocol.MaxField) == key1
            && kLong != kLit && kLong != kPref && kLit != kPref
            && kLong.Length <= NoticeProtocol.MaxField && kLit.Length <= NoticeProtocol.MaxField && kPref.Length <= NoticeProtocol.MaxField
            && AgentKeys.AskFull(key1) is ("claude", _, { Length: > 0 })
            && AgentKeys.AskFull(key2) is ("claude", _, { Length: > 0 }));

        // #7: Unknown --env values are rejected by both NoticeProtocol.Validate and BrimCommandLine
        var badEnvMsg = new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Env = "wls" };
        var badEnvCli = BrimCommandLine.Parse(["agent", "report", "--tool", "Claude", "--session", "s1", "--state", "working", "--env", "wls"]);
        var okEnvCli = BrimCommandLine.Parse(["agent", "report", "--tool", "Claude", "--session", "s1", "--state", "working", "--env", "ssh", "--remote-host", "prod-01"]);
        check("AgentV2 Review #7: unknown Env values are rejected instead of silently collapsing to windows",
            NoticeProtocol.Validate(badEnvMsg) == "bad-env"
            && badEnvCli.Kind == NotifyCommandKind.Error
            && okEnvCli.Kind == NotifyCommandKind.Send && okEnvCli.Message?.Env == "ssh"
            && !AgentEnvironments.TryNormalize("wls", null, out _)
            && AgentEnvironments.TryNormalize(null, "Ubuntu", out var inferredWsl) && inferredWsl == AgentEnvironments.Wsl);

        // #8: Apply reports stateAccepted=false for stale Seq, duplicate EventId, and authority-downgraded reports
        var gateSessions = new AgentSessions();
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e1", Seq = 10, AppId = "claude", Session = "s1", State = AgentSessionStates.Approval, Call = "cA" }, T0, out bool accInit);
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e2", Seq = 9, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "cA" }, T0.AddSeconds(1), out bool accStaleSeq);
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e1", Seq = 11, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "cA" }, T0.AddSeconds(2), out bool accDup);
        gateSessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, EventId = "e3", Seq = 12, AppId = "claude", Session = "s1", State = AgentSessionStates.Working, Call = "cA", SourceKind = AgentSourceKinds.LocalState, HostApp = "vscode" }, T0.AddSeconds(3), out bool accWeak);
        check("AgentV2 Review #8: Apply exposes stateAccepted=false for stale Seq, duplicate EventId, and metadata-only authority downgrades",
            accInit && !accStaleSeq && !accDup && !accWeak && gateSessions.Find("claude", "s1")?.State == AgentState.Approval);

        // #9: Windows and SSH notices with identical ReplaceKey keep isolated AgentSessionKey in NoticeHub
        var hub = new NoticeHub();
        var winNotice = NoticeIntake.FromPipe(new NoticeMessage { AppId = "claude", AppName = "Claude Code", Session = "s1", ReplaceId = "agent:claude:s1#r1", Title = "Win approval", Wait = true });
        var sshNotice = NoticeIntake.FromPipe(new NoticeMessage { AppId = "claude", AppName = "Claude Code", Session = "s1", Env = AgentEnvironments.Ssh, RemoteHost = "prod-01", ReplaceId = "agent:claude:s1#r1", Title = "SSH approval", Wait = true });
        var outWin = hub.Receive(winNotice, T0);
        var outSsh = hub.Receive(sshNotice, T0.AddSeconds(1));
        check("AgentV2 Review #9: NoticeIntake stamps canonical AgentSessionKey and NoticeHub isolates Windows vs SSH approvals",
            winNotice.AgentSessionKey == AgentIdentity.FormatKey("claude", AgentEnvironments.Windows, "", "s1")
            && sshNotice.AgentSessionKey == AgentIdentity.FormatKey("claude", AgentEnvironments.Ssh, "prod-01", "s1")
            && outWin.Receipt == NoticeReceipt.Accepted && outSsh.Receipt == NoticeReceipt.Accepted
            && hub.Notices.Count == 2);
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
