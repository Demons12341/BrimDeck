using System.Text.Json;
using System.Text.Json.Nodes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

internal static class AgentProtocolV2Tests
{
    public static void Run(Action<string, bool> check)
    {
        NewNativeProtocols(check);
        HarnessesAndWslCoverage(check);
        SchemaAndFailSafeRegressions(check);
        NativeEvents(check);
        AcpConnection(check);
    }

    private static void NativeEvents(Action<string, bool> check)
    {
        static AgentHookPlan Copilot(string evt, string json) =>
            AgentHook.Plan("copilot", "copilot", "GitHub Copilot", JsonSerializer.Deserialize<JsonElement>(json), false, evt);
        var sessions = new AgentSessions();
        var now = DateTimeOffset.UtcNow;
        sessions.Apply(Copilot("preToolUse", """{"sessionId":"c","toolName":"bash","toolArgs":{"command":"git status"}}""").Report!, now);
        var start = Copilot("subagentStart", """{"sessionId":"c","agentName":"explore"}""");
        var stop = Copilot("subagentStop", """{"sessionId":"c","agentId":"a","agentType":"explore","stopReason":"end_turn"}""");
        sessions.Apply(start.Report!, now.AddSeconds(1));
        sessions.Apply(stop.Report!, now.AddSeconds(2));
        check("Copilot subagent events preserve the parent approval",
            stop.Report is { SubagentId: "a", SubagentType: "explore" }
            && Copilot("subagentStop", """{"sessionId":"c"}""").Report is null
            && sessions.Find("copilot", "c") is { State: AgentState.Approval, PendingAskCount: 1 });
        var retry = Copilot("errorOccurred", """{"sessionId":"c","error":{"message":"retrying"},"recoverable":true}""");
        var fatal = Copilot("errorOccurred", """{"sessionId":"c","error":{"message":"bad input","name":"Error"},"recoverable":false}""");
        check("Copilot recoverable errors leave the turn running and fatal errors carry their message",
            retry is { Report: null, Notice: null } && fatal.Report is { State: AgentSessionStates.Failed, ErrorDetail: "bad input" }
            && fatal.Notice?.Body == "bad input");

        static AgentHookPlan Stop(string cause) => AgentHook.Plan("augment", "augment", "Augment Code",
            JsonSerializer.SerializeToElement(new { hook_event_name = "Stop", conversation_id = "a", agent_stop_cause = cause }), false);
        check("Augment distinguishes errors and interruptions from normal completion",
            Stop("error").Notice?.Category == "error" && Stop("end_turn").Report?.State == AgentSessionStates.Done
            && Stop("interrupted") is { Report.State: AgentSessionStates.Interrupted, Notice: null });

        var gemini = AgentHarnesses.Find("gemini-cli")!;
        static AgentPaths Paths(string? home) => new(@"C:\Users\u", "", "", key => key == "GEMINI_CLI_HOME" ? home : null);
        const string custom = @"D:\custom\.gemini\settings.json";
        check("Gemini CLI always uses .gemini under the selected home for detection and installation",
            gemini.SettingsFile(Paths(@"D:\custom")) == custom && gemini.Evidence(Paths(@"D:\custom")).Contains(custom)
            && gemini.SettingsFile(Paths(null)) == @"C:\Users\u\.gemini\settings.json"
            && gemini.SettingsFile(Paths("relative")) == @"C:\Users\u\.gemini\settings.json");
    }

    private static void AcpConnection(Action<string, bool> check)
    {
        const string lines = """
            {"jsonrpc":"2.0","id":1,"method":"session/new","params":{"cwd":"/work/sample","mcpServers":[]}}
            {"jsonrpc":"2.0","id":1,"result":{"sessionId":"a"}}
            {"jsonrpc":"2.0","id":2,"method":"session/prompt","params":{"sessionId":"a","prompt":[{"type":"text","text":"fix"},{"type":"image","data":"hidden"},{"type":"text","text":"tests"}]}}
            {"jsonrpc":"2.0","id":"2","method":"session/prompt","params":{"sessionId":"b","prompt":[{"type":"text","text":"review"}]}}
            not-json
            {"jsonrpc":"2.0","id":2,"method":"session/request_permission","params":{"sessionId":"a","toolCall":{"toolCallId":"tc1","title":"Test"}}}
            {"jsonrpc":"2.0","id":2,"result":{"outcome":{"outcome":"selected","optionId":"once"}}}
            {"jsonrpc":"2.0","id":"2","error":{"code":-32603,"message":"failed to start"}}
            {"jsonrpc":"2.0","id":2,"result":{"stopReason":"end_turn"}}
            {"jsonrpc":"2.0","id":2,"result":{"stopReason":"end_turn"}}
            {"jsonrpc":"2.0","id":3,"method":"session/prompt","params":{"sessionId":"a","prompt":[]}}
            {"jsonrpc":"2.0","method":"session/cancel","params":{"sessionId":"a"}}
            {"jsonrpc":"2.0","id":3,"result":{"stopReason":"cancelled"}}
            {"jsonrpc":"2.0","id":4,"method":"session/prompt","params":{"sessionId":"b","prompt":[]}}
            {"jsonrpc":"2.0","id":4,"result":{"stopReason":"cancelled"}}
            """;
        var sent = new List<NoticeMessage>();
        var sender = new NotifySender("test", message =>
        {
            sent.Add(message);
            return Task.FromResult<NoticeMessage?>(NoticeProtocol.Reply(NoticeResults.Accepted));
        }, _ => (null, 1, false), "", "")
        {
            Input = () => new MemoryStream(System.Text.Encoding.UTF8.GetBytes(lines))
        };
        int code = NotifyCli.RunAsync(BrimCommandLine.Parse(["hook", "acp"]), sender).GetAwaiter().GetResult();
        var reports = sent.Where(m => m.Type == NoticeTypes.Agent).ToArray();
        check("ACP reads both directions, distinguishes numeric and string ids and finishes each prompt once",
            code == 0 && reports is [
                { Session: "a", State: AgentSessionStates.Started, Workspace: "/work/sample" },
                { Session: "a", State: AgentSessionStates.Working, Title: "fix tests" },
                { Session: "b", State: AgentSessionStates.Working, Title: "review" },
                { Session: "a", State: AgentSessionStates.Approval, RequestId: "tc1" },
                { Session: "b", State: AgentSessionStates.Failed, ErrorDetail: "failed to start" },
                { Session: "a", State: AgentSessionStates.Done },
                { Session: "a", State: AgentSessionStates.Working },
                { Session: "a", State: AgentSessionStates.Interrupted },
                { Session: "b", State: AgentSessionStates.Working },
                { Session: "b", State: AgentSessionStates.Interrupted }]
            && sent.Count(m => m.Category == "success") == 1);

        var longId = new string('x', AgentKeysWire.RequestLimit + 1);
        var approval = AgentHook.Plan("acp", "acp", "ACP", JsonSerializer.SerializeToElement(new
        {
            method = "session/request_permission", @params = new { sessionId = "a", toolCall = new { toolCallId = longId } }
        }), false);
        var finished = AgentHook.Plan("acp", "acp", "ACP", JsonSerializer.SerializeToElement(new
        {
            method = "session/update", @params = new { sessionId = "a", update = new { sessionUpdate = "tool_call_update", toolCallId = longId, status = "completed" } }
        }), false);
        check("ACP uses the same bounded request id for the approval, its notice and completion",
            approval.Report?.RequestId is { Length: <= AgentKeysWire.RequestLimit } key
            && approval.Notice?.ReplaceId == AgentKeysWire.For("acp", "a", key) && finished.Report?.RequestId == key);
    }

    private static void NewNativeProtocols(Action<string, bool> check)
    {
        static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();
        static NoticeMessage Chosen(string key) => new() { Type = NoticeTypes.Result, Result = NoticeWaits.Action, ActionKey = key };

        // GitHub Copilot
        var copilotAsk = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c1","tool_use_id":"tu1","cwd":"D:\\repo","toolName":"run_in_terminal","toolArgs":{"command":"npm test"}}"""), chinese: false);
        var copilotErr = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"errorOccurred","session_id":"c1","error":"rate limited"}"""), chinese: false);
        check("AgentV2 Copilot: preToolUse returns permissionDecision allow/deny, scoped RequestId, and errorOccurred maps to Failed",
            copilotAsk.Ask is { Wait: true, Holds: true, ReplaceId: "agent:copilot:c1#tu1" }
            && copilotAsk.Reply(Chosen(AgentHook.Allow)) == """{"permissionDecision":"allow"}"""
            && (copilotAsk.Reply(Chosen(AgentHook.Deny))?.Contains("\"permissionDecision\":\"deny\"") ?? false)
            && copilotErr.Report?.State == AgentSessionStates.Failed && copilotErr.Notice?.Category == "error");

        // Windsurf Cascade (exit code 2 blocking on Deny)
        var wsAsk = AgentHook.Plan(AgentHookFormats.Windsurf, "windsurf", "Windsurf",
            Json("""{"agent_action_name":"pre_run_command","trajectory_id":"w1","tool_info":{"command_line":"rm -rf tmp"}}"""), chinese: false);
        var wsDone = AgentHook.Plan(AgentHookFormats.Windsurf, "windsurf", "Windsurf",
            Json("""{"agent_action_name":"post_cascade_response","trajectory_id":"w1","tool_info":{"response":"Completed."}}"""), chinese: false);
        check("AgentV2 Windsurf: pre_run_command blocks via exit code 2 + stderr on Deny and post_cascade_response finishes turn",
            wsAsk.Ask is { Wait: true, Holds: true, Code: "rm -rf tmp" }
            && wsAsk.ExitCode?.Invoke(Chosen(AgentHook.Deny)) == 2
            && wsAsk.ExitCode?.Invoke(Chosen(AgentHook.Allow)) == 0
            && !string.IsNullOrEmpty(wsAsk.Stderr?.Invoke(Chosen(AgentHook.Deny)))
            && wsDone.Report?.State == AgentSessionStates.Done);

        // Gemini CLI (strict JSON stdout decision)
        var gemAsk = AgentHook.Plan(AgentHookFormats.GeminiCli, "gemini-cli", "Gemini CLI",
            Json("""{"hook_event_name":"BeforeTool","session_id":"g1","tool_name":"write_file","tool_input":{"file_path":"a.cs"}}"""), chinese: false);
        check("AgentV2 Gemini CLI: BeforeTool emits clean JSON decision allow/deny on stdout",
            gemAsk.Ask is { Wait: true, Holds: true }
            && gemAsk.Reply(Chosen(AgentHook.Allow)) == """{"decision":"allow"}"""
            && (gemAsk.Reply(Chosen(AgentHook.Deny))?.Contains("\"decision\":\"deny\"") ?? false));

        // Cursor enhanced beforeShellExecution + subagentStart
        var curAsk = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor",
            Json("""{"hook_event_name":"beforeShellExecution","conversation_id":"cur1","command":"git status"}"""), chinese: false);
        var curSub = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor",
            Json("""{"hook_event_name":"subagentStart","conversation_id":"cur1","agent_id":"sub1","agent_type":"explore"}"""), chinese: false);
        check("AgentV2 Cursor: beforeShellExecution supports permission allow/deny and subagentStart reports subagent activity",
            curAsk.Ask is { Wait: true, Holds: true, Code: "git status" }
            && curAsk.Reply(Chosen(AgentHook.Allow)) == """{"permission":"allow"}"""
            && (curAsk.Reply(Chosen(AgentHook.Deny))?.Contains("\"permission\":\"deny\"") ?? false)
            && curSub.Report is { State: AgentSessionStates.Working, SubagentId: "sub1", SubagentType: "explore" });

        // Augment Code, Kiro, ACP
        var augAsk = AgentHook.Plan(AgentHookFormats.Augment, "augment", "Augment Code",
            Json("""{"hook_event_name":"PreToolUse","session_id":"a1","tool_name":"shell","tool_input":{"command":"pytest"}}"""), chinese: false);
        var kiroAsk = AgentHook.Plan(AgentHookFormats.Kiro, "kiro", "Kiro",
            Json("""{"hook_event_name":"PreToolUse","session_id":"k1","tool_name":"fs_write","tool_input":{"path":"app.ts"}}"""), chinese: false);
        var acpPerm = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","id":7,"method":"session/requestPermission","params":{"sessionId":"acp-1","toolName":"bash","command":"gradle test"}}"""), chinese: false);
        check("AgentV2 Augment/Kiro/ACP: exit-2 hooks and ACP JSON-RPC envelopes parse cleanly",
            augAsk.ExitCode?.Invoke(Chosen(AgentHook.Deny)) == 2
            && kiroAsk.ExitCode?.Invoke(Chosen(AgentHook.Deny)) == 2
            && acpPerm.Report is { State: AgentSessionStates.Approval, ActiveTool: "bash" }
            && acpPerm.Notice is { ReplaceId: "agent:acp:acp-1#7" });
    }

    private static void HarnessesAndWslCoverage(Action<string, bool> check)
    {
        string[] expectedIds = ["copilot", "windsurf", "gemini-cli", "augment", "kiro"];
        bool catalogHasAll = expectedIds.All(id => AgentHarnesses.Find(id) is not null);
        bool wslHasAll = expectedIds.All(id => WslAgentHarnesses.Evidence(AgentHarnesses.Find(id)!, @"\\wsl.localhost\Ubuntu\home\me").Any());

        const string brim = @"C:\BrimDeck\brim.exe";
        var kiro = AgentHarnesses.Find("kiro")!;
        string kiroJson = AgentHarnesses.Installed(kiro, null, brim)!;
        bool kiroRoundTrip = AgentHarnesses.State(kiro, kiroJson, brim) == HookState.Installed
            && AgentHarnesses.Removed(kiro, kiroJson) == ""
            && JsonNode.Parse(kiroJson)?["version"]?.GetValue<string>() == "v1";

        check("AgentV2 Harnesses/WSL: new native harnesses registered, WSL discovers new tools, and Kiro v1 round-trips",
            catalogHasAll && wslHasAll && kiroRoundTrip);
    }

    private static void SchemaAndFailSafeRegressions(Action<string, bool> check)
    {
        static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement.Clone();
        static NoticeMessage Chosen(string key) => new() { Type = NoticeTypes.Result, Result = NoticeWaits.Action, ActionKey = key };
        var dismissed = new NoticeMessage { Type = NoticeTypes.Result, Result = NoticeWaits.Dismissed };
        var expired = new NoticeMessage { Type = NoticeTypes.Result, Result = NoticeWaits.Expired };

        const string brimWin = @"C:\BrimDeck\brim.exe";
        const string brimPosix = "/home/me/.local/bin/brim";
        var copilot = AgentHarnesses.Find("copilot")!;
        string copWinJson = AgentHarnesses.Installed(copilot, null, brimWin)!;
        string copPosixJson = AgentHarnesses.Installed(copilot, null, brimPosix)!;
        var copWinNode = JsonNode.Parse(copWinJson)!["hooks"]!["preToolUse"]![0]!.AsObject();
        var copPosixNode = JsonNode.Parse(copPosixJson)!["hooks"]!["preToolUse"]![0]!.AsObject();
        bool copSchemaOk = copWinNode["type"]?.GetValue<string>() == "command"
            && (copWinNode["powershell"]?.GetValue<string>().Contains("--event preToolUse") ?? false)
            && copWinNode["timeoutSec"]?.GetValue<int>() == AgentHarnesses.WaitingTimeoutSeconds
            && (copPosixNode["bash"]?.GetValue<string>().Contains("--event preToolUse") ?? false)
            && AgentHarnesses.State(copilot, copWinJson, brimWin) == HookState.Installed
            && JsonNode.Parse(AgentHarnesses.Removed(copilot, copWinJson)!)!["hooks"] is null;

        var parsedCli = BrimCommandLine.Parse(["hook", "copilot", "--event", "preToolUse"]);
        var copStringArgs = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"session_id":"c2","toolName":"bash","toolArgs":"{\"command\":\"git diff\"}"}"""), chinese: false, eventOverride: "preToolUse");
        var curPlan = AgentHook.Plan(AgentHookFormats.Cursor, "cursor", "Cursor",
            Json("""{"hook_event_name":"beforeShellExecution","conversation_id":"cur2","command":"npm test"}"""), chinese: false);
        var wsPlan = AgentHook.Plan(AgentHookFormats.Windsurf, "windsurf", "Windsurf",
            Json("""{"agent_action_name":"pre_run_command","trajectory_id":"w2","tool_info":{"command_line":"del *"}}"""), chinese: false);
        check("AgentV2 Protocols: Copilot official schema + --event + stringified toolArgs + fail-safe/fail-closed replies",
            copSchemaOk
            && parsedCli.Hook?.Event == "preToolUse"
            && copStringArgs.Ask?.Code == "git diff"
            && copStringArgs.Reply(dismissed) == """{"permissionDecision":"ask"}"""
            && copStringArgs.Reply(expired) == """{"permissionDecision":"ask"}"""
            && curPlan.Reply(dismissed) == """{"permission":"ask"}"""
            && curPlan.Reply(Chosen(AgentHook.Terminal)) == """{"permission":"ask"}"""
            && wsPlan.Ask?.Actions?.All(a => a.Key != AgentHook.Terminal) == true
            && wsPlan.ExitCode?.Invoke(dismissed) == 2
            && wsPlan.ExitCode?.Invoke(expired) == 2
            && wsPlan.ExitCode?.Invoke(Chosen(AgentHook.Allow)) == 0);

        var gemini = AgentHarnesses.Find("gemini-cli")!;
        var augment = AgentHarnesses.Find("augment")!;
        var cursor = AgentHarnesses.Find("cursor")!;
        var gemInstalled = JsonNode.Parse(AgentHarnesses.Installed(gemini, null, brimWin)!)!;
        var augInstalled = JsonNode.Parse(AgentHarnesses.Installed(augment, null, brimWin)!)!;
        int gemWaitMs = gemInstalled["hooks"]!["BeforeTool"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>();
        int gemFastMs = gemInstalled["hooks"]!["AfterTool"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>();
        int augWaitMs = augInstalled["hooks"]!["PreToolUse"]![0]!["hooks"]![0]!["timeout"]!.GetValue<int>();
        check("AgentV2 Protocols: Gemini CLI & Augment write millisecond timeouts and Cursor avoids duplicate preToolUse",
            gemWaitMs == AgentHarnesses.WaitingTimeoutSeconds * 1000
            && gemFastMs == 10_000
            && augWaitMs == AgentHarnesses.WaitingTimeoutSeconds * 1000
            && cursor.Hooks.Any(h => h.Event == "beforeShellExecution")
            && cursor.Hooks.All(h => h.Event != "preToolUse"));

        var acpNested = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","id":9,"method":"session/requestPermission","params":{"sessionId":"s9","toolCall":{"toolCallId":"tc9","title":"Run tests","kind":"execute","rawInput":{"command":"cargo test"}}}}"""),
            chinese: false);
        var acpSiblingInProgress = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s9","update":{"sessionUpdate":"tool_call_update","toolCallId":"tc10","status":"in_progress","title":"Read"}}}"""),
            chinese: false);
        var acpGenericUpdate = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s9","update":{"sessionUpdate":"agent_message_chunk","content":"thinking"}}}"""),
            chinese: false);
        var acpCompleted = AgentHook.Plan(AgentHookFormats.Acp, "acp", "Junie ACP",
            Json("""{"jsonrpc":"2.0","method":"session/update","params":{"sessionId":"s9","update":{"sessionUpdate":"tool_call_update","toolCallId":"tc9","status":"completed","title":"Run tests"}}}"""),
            chinese: false);
        check("AgentV2 ACP: parses nested params.toolCall and settles only terminal tool_call_update by toolCallId without clearing sibling approvals",
            acpNested.Report is { State: AgentSessionStates.Approval, ActiveTool: "Run tests", RequestId: "tc9" }
            && acpNested.Notice is { ReplaceId: "agent:acp:s9#tc9", Code: "cargo test" }
            && acpSiblingInProgress.Report is null
            && acpGenericUpdate.Report is null
            && acpCompleted.Report is { State: AgentSessionStates.Working, RequestId: "tc9" });

        // PR #620 CodeRabbit regressions: Copilot parallel IDs + toolCallId, Augment PromptSubmit + .* matcher, Kiro KIRO_HOME, Gemini prompt_response + pass-hook clarity
        var copNoId1 = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c-par","toolName":"bash","toolArgs":{"command":"git status"}}"""), chinese: false);
        var copNoId2 = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c-par","toolName":"bash","toolArgs":{"command":"git status"}}"""), chinese: false);
        var copToolCallId = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"preToolUse","session_id":"c-par","toolCallId":"tc-42","toolName":"bash","toolArgs":{"command":"npm test"}}"""), chinese: false);
        var copPostToolCallId = AgentHook.Plan(AgentHookFormats.Copilot, "copilot", "GitHub Copilot",
            Json("""{"hook_event_name":"postToolUse","session_id":"c-par","toolCallId":"tc-42","toolName":"bash","toolArgs":{"command":"npm test"}}"""), chinese: false);

        var augPrompt = AgentHook.Plan(AgentHookFormats.Augment, "augment", "Augment Code",
            Json("""{"hook_event_name":"PromptSubmit","session_id":"a2","user_prompt":"fix mcp matcher"}"""), chinese: false);
        bool augHooksOk = augment.Hooks.Any(h => h.Event == "PromptSubmit")
            && augment.Hooks.All(h => h.Event != "UserPromptSubmit")
            && augment.Hooks.Where(h => h.Event is "PreToolUse" or "PostToolUse").All(h => h.Matcher == ".*");

        var kiro = AgentHarnesses.Find("kiro")!;
        var kiroEnvPaths = new AgentPaths(@"C:\Users\u", @"C:\Users\u\AppData\Roaming", @"C:\Users\u\AppData\Local",
            v => v == "KIRO_HOME" ? @"D:\custom-kiro" : null);
        var kiroRelPaths = new AgentPaths(@"C:\Users\u", @"C:\Users\u\AppData\Roaming", @"C:\Users\u\AppData\Local",
            v => v == "KIRO_HOME" ? "relative-path" : null);
        bool kiroHomeOk = kiro.SettingsFile(kiroEnvPaths) == @"D:\custom-kiro\hooks\brimdeck.json"
            && kiro.Evidence(kiroEnvPaths).Contains(@"D:\custom-kiro")
            && kiro.SettingsFile(kiroRelPaths) == @"C:\Users\u\.kiro\hooks\brimdeck.json";

        var gemAfter = AgentHook.Plan(AgentHookFormats.GeminiCli, "gemini-cli", "Gemini CLI",
            Json("""{"hook_event_name":"AfterAgent","session_id":"g1","prompt_response":"Completed."}"""), chinese: false);
        var gemBefore = AgentHook.Plan(AgentHookFormats.GeminiCli, "gemini-cli", "Gemini CLI",
            Json("""{"hook_event_name":"BeforeTool","session_id":"g1","tool_name":"run_shell_command","tool_input":{"command":"ls"}}"""), chinese: false);

        check("AgentV2 PR620 regressions: Copilot parallel IDs & toolCallId, Augment PromptSubmit & .* matcher, Kiro KIRO_HOME, Gemini prompt_response & pass-hook copy",
            !string.IsNullOrEmpty(copNoId1.Ask?.RequestId)
            && !string.IsNullOrEmpty(copNoId2.Ask?.RequestId)
            && copNoId1.Ask!.ReplaceId != copNoId2.Ask!.ReplaceId
            && copNoId1.Report?.RequestId == copNoId1.Ask.RequestId
            && copNoId1.Answered?.RequestId == copNoId1.Ask.RequestId
            && copToolCallId.Ask?.ReplaceId == "agent:copilot:c-par#tc-42"
            && copToolCallId.Ask?.Actions?.FirstOrDefault(a => a.Key == AgentHook.Allow)?.Label == "Allow"
            && string.IsNullOrEmpty(copToolCallId.Ask?.Body)
            && copPostToolCallId.Report?.RequestId == "tc-42"
            && augPrompt.Report is { State: AgentSessionStates.Working, Title: "fix mcp matcher" }
            && augHooksOk
            && kiroHomeOk
            && gemAfter.Report is { State: AgentSessionStates.Done, Body: "Completed." }
            && (gemBefore.Ask?.Actions?.FirstOrDefault(a => a.Key == AgentHook.Allow)?.Label == "Pass hook")
            && (gemBefore.Ask?.Body?.Contains("policy", StringComparison.OrdinalIgnoreCase) ?? false));
    }
}
