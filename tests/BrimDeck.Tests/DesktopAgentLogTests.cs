using System.Runtime.InteropServices;
using System.Text;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

internal static class DesktopAgentLogTests
{
    private const string First = "f96a4aa7-bf58-48ec-b312-d82aa74aac09";
    private const string Second = "4927cc13-d542-49cb-8e01-8a67f314db6f";
    private const string Third = "32d0a6d9-430d-4627-b52e-19eac4beb973";

    private static string Dola(string turn, bool start, string session = "123", bool question = false)
    {
        int code = question ? 10028 : start ? 10029 : 10030;
        return "[1:2:1121/172456.482:INFO:FRONTEND(0)] [neotix] \"Event: agent_runtime_chat_cmd_delivery " +
            $$"""{"phase":"payload_extracted","channel":"chat_long_link","cmdType":{{code}},"agent_id":"{{turn}}","agent_type":"main_agent","task_id":"{{turn}}","conversation_id":"{{session}}","ask_human_type":"interaction.ask","body":"private"}""" +
            "\", source: chat_long_link (0)";
    }

    private static string DolaLine(string json) =>
        "[1:2:1215/231037.920:INFO:FRONTEND(0)] [neotix] \"Event: agent_runtime_chat_cmd_delivery " + json + "\", source: chat_long_link (0)";

    // One agent of a Dola task: its main agent (agent_id = task_id), its organizer or one of its sub-agents.
    private static string DolaAgent(string task, string agent, string type, bool start, string session = "777") => DolaLine(
        $$"""{"phase":"payload_extracted","channel":"chat_long_link","cmdType":{{(start ? 10029 : 10030)}},"agent_id":"{{agent}}","agent_type":"{{type}}","task_id":"{{task}}","conversation_id":"{{session}}"}""");

    private static string Route(string turn, string session) =>
        "@anysphere/agent-host:turn-routing: Selected Agent Host turn runtime " +
        $$"""{"actionCase":"userMessageAction","runtime":"managed-local","generationUUID":"{{turn}}","conversationId":"{{session}}"}""";

    private static string Response(string turn, bool cancelled = false) =>
        (cancelled ? "warn " : "") + "@anysphere/agent-client:turn-runner: [managed_local_agent_retries] " +
        (cancelled ? "Error not retryable " : "Request successful ") +
        $$"""{"actionCase":"userMessageAction","originalRequestId":"{{turn}}","errorName":"{{(cancelled ? "CancelledError" : "")}}"}""";

    public static void Run(string root, Action<string, bool> check)
    {
        var sources = DesktopAgentLog.Sources(new AgentPaths(root, root, root, _ => null));
        var settings = new DeckSettings { AgentDesktopOn = ["dola"] };
        settings.Copy().AgentDesktopOn.Clear();
        check("Desktop log opt-in is independent of copied settings and hooks",
            settings.AgentDesktopOn.SequenceEqual(["dola"]) && new DeckSettings().AgentDesktopOn.Count == 0 &&
            sources.All(s => AgentHarnesses.Find(s.Id) is null && AgentApps.Ids(s.Id == "mimo-desktop" ? "mimo" : s.Id).Count > 0));

        foreach (var tool in sources)
        {
            var turns = new DesktopAgentTurns(tool);
            AgentHookPlan? Read(string line) => turns.Read(Encoding.UTF8.GetBytes(line), DateTimeOffset.UtcNow);
            if (tool.Id == "grokbot")
            {
                check("Grok Bot matches simultaneous requests by original ID and keeps cancellations quiet",
                    Read(Route(First, Second))?.Report?.Session == Second && Read(Route(Second, First))?.Report?.Session == First &&
                    Read(Response(Second, true)) is { Report.State: AgentSessionStates.Idle, Report.Session: First, Notice: null } &&
                    Read(Response(First)) is { Report.State: AgentSessionStates.Done, Report.Session: Second, Notice.Category: "success" } &&
                    Read(Response(First)) == null && Read(Route(Third, First).Replace("userMessageAction", "backgroundTaskCompletionAction")) == null);
                continue;
            }

            if (tool.Id == "mimo-desktop")
            {
                var desktop = new MiMoDesktopTurns(tool);
                var plans = new List<AgentHookPlan>();
                desktop.Scan(_ => [["10"]], plans.Add);
                void ScanRow(string id, string? finish, string? error, string asking) =>
                    desktop.Scan(_ => [[id, "ses_abc", "msg_" + id, finish, error, asking]], plans.Add);
                ScanRow("10", "stop", null, "0");
                ScanRow("11", null, null, "0");
                ScanRow("11", null, null, "1");
                ScanRow("11", null, null, "1");
                ScanRow("11", null, null, "0");
                ScanRow("11", "stop", null, "0");
                ScanRow("11", "stop", null, "0");
                ScanRow("12", null, "APIError", "0");
                check("Xiaomi MiMo follows in-place updates, questions and errors without replay",
                    plans is [{ Report.State: "working" }, { Report.State: "question", Notice.Level: "persistent" },
                        { Report.State: "working" }, { Report.State: "done", Notice.Category: "success" },
                        { Report.State: "working" }, { Report.State: "failed", Notice.Category: "error" }]);
                plans.Clear();
                // A desktop GLM turn writes one assistant row for each tool and one for the reply.
                void Step(string id, string? finish, string asking) =>
                    desktop.Scan(_ => [[id, "ses_custom", "msg_parent", finish, null, asking]], plans.Add);
                Step("13", null, "1");
                Step("13", "tool-calls", "0");
                Step("14", "tool-calls", "0");
                Step("15", "stop", "0");
                check("MiMo desktop keeps the question, shell tool and final answer in one turn",
                    plans is [{ Report.State: "working" }, { Report.State: "question" }, { Report.State: "working" },
                        { Report.State: "done", Notice.Category: "success" }]);
                plans.Clear();
                // Session ses_ffe5d85b60defffeShrB5DZlXL of 2026-12-15: the explore sub-agent answered its own prompt in the session
                // while the parent's answer waited on the actor tool; then the parent went on and finished.
                void Turn(string id, string turn, string? finish) => desktop.Scan(_ => [[id, "ses_sub", turn, finish, null, "0"]], plans.Add);
                Turn("16", "msg_main", "tool-calls");
                Turn("17", "msg_child", "tool-calls");
                Turn("18", "msg_child", "stop");
                Turn("19", "msg_main", "tool-calls");
                Turn("20", "msg_main", "stop");
                Turn("21", "msg_next", "stop");
                check("MiMo desktop counts a sub-agent's answers in its parent's turn, which finishes once",
                    plans is [{ Report.State: "working" }, { Report.State: "done", Notice.Category: "success" },
                        { Report.State: "working" }, { Report.State: "done", Notice.Category: "success" }]);
                plans.Clear();
                // As scanned while it runs (session ses_ffe5d857de587ffenClc36Is0c of 2026-12-16): the parent's answer has no finish
                // until its actor tool, running all along, returns; the answer reads "tool-calls" only after the sub-agent's last.
                desktop.Scan(_ => [["22", "ses_live", "msg_lead", null, null, "0"]], plans.Add);
                desktop.Scan(_ => [["22", "ses_live", "msg_lead", null, null, "1797348097248"], ["23", "ses_live", "msg_sub", "tool-calls", null, "0"]], plans.Add);
                desktop.Scan(_ => [["22", "ses_live", "msg_lead", null, null, "1797348097248"], ["24", "ses_live", "msg_sub", "stop", null, "0"]], plans.Add);
                desktop.Scan(_ => [["22", "ses_live", "msg_lead", "tool-calls", null, "0"], ["25", "ses_live", "msg_lead", null, null, "0"]], plans.Add);
                desktop.Scan(_ => [["25", "ses_live", "msg_lead", "stop", null, "0"]], plans.Add);
                check("MiMo desktop passes over a sub-agent that runs while its parent's answer is still open",
                    plans is [{ Report.State: "working" }, { Report.State: "done", Notice.Category: "success" }]);
                var folder = Directory.CreateDirectory(Path.Combine(root, "phone-attention"));
                var claims = Path.Combine(folder.FullName, "claims.json");
                File.WriteAllText(claims, """
                    [
                      {"engineId":"mimocode","engineSessionId":"ses_one","kind":"permission-pending","pendingRequestId":"per_first","expiresAt":86401000},
                      {"engineId":"mimocode","engineSessionId":"ses_two","kind":"permission-pending","pendingRequestId":"per_second","expiresAt":86401000},
                      {"engineId":"mimocode","engineSessionId":"ses_other","kind":"question-pending","pendingRequestId":"que_other","expiresAt":86401000},
                      {"engineId":"mimocode","engineSessionId":"ses_expired","kind":"permission-pending","pendingRequestId":"per_old","expiresAt":10}
                    ]
                    """);
                var pending = MiMoDesktopTurns.Permissions(root, (_, _, _) => [["per_first"]], 2000);
                check("MiMo ignores answered, expired and non-permission records",
                    pending.Count == 1 && pending.GetValueOrDefault("ses_two") == 1000);
                File.WriteAllText(claims, "[");
                check("MiMo tolerates a partially written attention file",
                    MiMoDesktopTurns.Permissions(root, (_, _, _) => [], 2000).Count == 0);
                plans.Clear();
                var reloaded = new MiMoDesktopTurns(tool);
                string?[] running = ["18", "ses_two", "msg_turn", null, null, "980"];
                reloaded.Scan(sql => sql.StartsWith("SELECT coalesce") ? [["18"]] : [running], plans.Add, pending);
                reloaded.Scan(_ => [running], plans.Add, pending);
                reloaded.Scan(_ => [running], plans.Add);
                reloaded.Scan(_ => [["19", "ses_two", "msg_turn", null, null, "1200"]], plans.Add, pending);
                reloaded.Scan(_ => [["20", "ses_else", "msg_other", null, null, "980"]], plans.Add, pending);
                check("MiMo recovers an active approval once, clears it and skips stale or cross-session claims",
                    plans is [{ Report.State: "working" }, { Report.State: AgentSessionStates.Approval, Notice.Category: "warning",
                        Notice.Level: "persistent", Ask: null }, { Report.State: "working" }, { Report.Session: "ses_else", Report.State: "working" }]);
                continue;
            }
            check("Dola ignores raw copies, invalid events and unmatched finishes",
                Read(Dola(First, false)) == null && Read(Dola(First, true).Replace("payload_extracted", "raw_received")) == null &&
                Read(Dola(First, true, "")) == null && Read(Dola(First, true).Replace("main_agent", "child")) == null);
            check("Dola pairs questions and completion by main agent and conversation without retaining text",
                Read(Dola(First, true))?.Report is { State: "working", Title: null, Body: null, Session: "123" } &&
                Read(Dola(First, true)) == null && Read(Dola(First, false, "456", true)) == null &&
                Read(Dola(First, false, question: true)) is { Report.State: "question", Notice.Level: "persistent" } &&
                Read(Dola(First, false, question: true)) == null && Read(Dola(First, false))?.Notice?.Category == "success" &&
                Read(Dola(First, false)) == null);
            check("Dola ignores superseded turns", Read(Dola(Second, true)) != null &&
                Read(Dola(Third, true)) != null && Read(Dola(Second, false)) == null && Read(Dola(Third, false)) != null);
            // The order of the log of 2026-12-15: the organizer starts, the main agent ends, a sub-agent runs, the organizer ends.
            check("Dola's turn lasts until the organizer and sub-agents of its task have ended",
                Read(DolaAgent(First, First, "main_agent", true))?.Report?.State == "working" &&
                Read(DolaAgent(First, "o_0000XMgFfD", "organizer", true)) == null && Read(DolaAgent(First, First, "main_agent", false)) == null &&
                Read(DolaAgent(First, "s_0000XMgFhN", "sub_agent", true)) == null && Read(DolaAgent(First, "s_0000XMgFhN", "sub_agent", false)) == null &&
                Read(DolaAgent(First, "o_0000XMgFfD", "organizer", false)) is { Report.State: "done", Notice.Category: "success" });
            check("Dola reports a stopped turn as stopped, not done",
                Read(DolaAgent(Second, Second, "main_agent", true, "888")) != null &&
                Read(DolaLine("""{"phase":"payload_extracted","channel":"chat_long_link","cmdType":50100,"break_stream_msg_notify":{"reply_msg_id":"1","conversation_id":"999"}}""")) == null &&
                Read(DolaLine("""{"phase":"payload_extracted","channel":"chat_long_link","cmdType":50100,"break_stream_msg_notify":{"reply_msg_id":"2","conversation_id":"888"}}""")) == null &&
                Read(DolaAgent(Second, Second, "main_agent", false, "888")) is { Report.State: AgentSessionStates.Idle, Notice: null } &&
                Read(DolaAgent(Third, Third, "main_agent", true, "888")) != null && Read(DolaAgent(Third, Third, "main_agent", false, "888"))?.Notice?.Category == "success");
        }

        var cn = AgentHarnesses.Find("qwenworkcn")!;
        var file = AgentHarnesses.Installed(cn, "{}", @"C:\Tools\brim.exe")!;
        check("QwenWork CN installs user hooks without claiming to arbitrate permissions",
            AgentHarnesses.State(cn, file, @"C:\Tools\brim.exe") == HookState.Installed &&
            !file.Contains("PermissionRequest") && file.Contains("AskUserQuestion") &&
            !AgentHarnesses.Removed(cn, file)!.Contains("brim.exe") && cn.Rows.Single().Questions == AgentAnswer.Notice);
        static AgentHookPlan Qwen(string input) => AgentHook.Plan("claude", "qwenworkcn", "千问办公",
            System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(input), true);
        check("QwenWork CN strips hidden instructions on first submit",
            Qwen("""{"session_id":"s","hook_event_name":"UserPromptSubmit","prompt":"<workspace_context>hidden\n\nAvailable tools:\nmcp__example\n\nhello\n\nworld"}""").Report?.Title == "hello world");
        check("QwenWork 2.5 hides host context and preserves multiline user text",
            Qwen("""{"session_id":"s","hook_event_name":"UserPromptSubmit","prompt":"<host_context>\n<workspace_context>private</workspace_context>\n</host_context>\n\nhi\nthere"}""").Report?.Title == "hi there");
        check("QwenWork CN question is informational only",
            Qwen("""{"session_id":"s","hook_event_name":"PreToolUse","tool_name":"AskUserQuestion","tool_input":{"questions":[{"question":"Which?"}]}}""")
            is { Report.State: "question", Notice.Body: "Which?", Ask: null, Reply: not null } &&
            Qwen("""{"session_id":"s","hook_event_name":"PermissionRequest","tool_name":"bash"}""").Ask is null);
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(DoubaoPlugin.Package()));
        using var script = new StreamReader(zip.GetEntry("com.doubao/hooks/hooks.json")!.Open());
        string hooks = script.ReadToEnd();
        check("Doubao personal plugin contains only the manifest and two non-interactive desktop hooks",
            zip.Entries.Count == 2 && zip.GetEntry("plugin.json") != null && hooks.Contains("UserPromptSubmit") &&
            hooks.Contains("Stop") && hooks.Split("brim.exe hook claude --id doubao --name Doubao").Length == 3 && !hooks.Contains("PreToolUse"));
        check("Shared Doubao plugin labels the correct desktop client",
            AgentHook.Plan("claude", "doubao", "Doubao", System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(
                """{"session_id":"1","hook_event_name":"UserPromptSubmit","cwd":"C:\\Users\\me\\DoubaoWork\\chats\\new-chat"}"""), true).Report?.AppId == "doubaowork");
        var sessions = new AgentSessions();
        var now = DateTimeOffset.UtcNow;
        sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "dola", Session = First, State = AgentSessionStates.Working }, now);
        var restored = new AgentSessions();
        restored.Restore(sessions.All, now, TimeSpan.FromDays(1));
        check("No stale log activity after restart", restored.All is [{ State: AgentState.Idle, Turns: [{ End: AgentTurnEnd.Unknown }] }]);

        var source = sources.First(s => s.Id == "dola");
        Directory.CreateDirectory(source.DirectoryPath);
        var path = Path.Combine(source.DirectoryPath, "saman_frontend_2026.1215.0.log");
        File.WriteAllText(path, Dola(First, true) + "\n");
        var reader = new DesktopAgentReader(source);
        var output = new List<AgentHookPlan>();
        void Scan() => reader.Scan(output.Add, CancellationToken.None);
        Scan();
        File.AppendAllText(path, Dola(First, false) + "\n" + new string('x', 180000) + "\n" + Dola(Second, true));
        Scan();
        check("Log reader skips history and waits for a complete line", output.Count == 0);
        File.AppendAllText(path, "\r\n");
        Scan();
        Scan();
        File.WriteAllText(Path.Combine(source.DirectoryPath, "saman_frontend_2026.1215.1.log"), Dola(Second, false) + "\n");
        Scan();
        check("Log reader follows rotation and ignores re-scans", output is [{ Report.State: AgentSessionStates.Working }, { Report.State: AgentSessionStates.Done }]);
        File.WriteAllText(path, Dola(Third, true) + "\n");
        Scan();
        check("Log reader follows truncation", output.Count == 3 && output[^1].Report?.State == AgentSessionStates.Working);
        using (var writer = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            writer.Write(Encoding.UTF8.GetBytes(Dola(Third, false) + "\n"));
            writer.Flush();
            Scan();
            check("Log reader sees appends before the writer closes its handle", output.Count == 4 && output[^1].Notice is not null);
        }
        File.Move(path, Path.Combine(source.DirectoryPath, "saman_frontend_2026.1215.2.log"));
        Scan();
        check("Renaming a log does not replay its turns", output.Count == 4);
        MiMoQueryUsesRowids(root, check);
        DoubaoAccountFollowsNewestCopy(root, check);
        PluginUpdates(root, check);
        ClientsFollowTheirDataFolders(root, check);
        // Doubao's log of 2026-12-15: a task whose organizer and sub-agent end after its main agent (conversation 38460626857823490),
        // and a task the user stopped, which ends as any other (38460677182817282).
        var doubao = new DoubaoLogTurns(DesktopAgents.Doubao);
        DoubaoLogEvent? Log(string line) => doubao.Read(Encoding.UTF8.GetBytes(line), DateTimeOffset.UtcNow);
        check("Doubao's log tells when every agent of a task ended, after its sub-agents",
            Log(DolaAgent(First, First, "main_agent", true, "38460626857823490")) is { Kind: DoubaoLogKind.Started, Harness: "doubao", Session: "38460626857823490", Task: First } &&
            Log(DolaAgent(First, "o_000OXfRp", "organizer", true, "38460626857823490")) is { Kind: DoubaoLogKind.Helping } &&
            Log(DolaAgent(First, First, "main_agent", false, "38460626857823490")) == null &&
            Log(DolaAgent(First, "s_000OXfRp", "sub_agent", true, "38460626857823490")) is { Kind: DoubaoLogKind.Helping } &&
            Log(DolaAgent(First, "s_000OXfRp", "sub_agent", false, "38460626857823490")) == null &&
            Log(DolaAgent(First, "o_000OXfRp", "organizer", false, "38460626857823490")) is { Kind: DoubaoLogKind.Ended, Task: First } &&
            Log(DolaAgent(First, "o_000OXfRp", "organizer", false, "38460626857823490")) == null &&
            Log(DolaAgent(Second, Second, "main_agent", true, "38460677182817282")) is { Kind: DoubaoLogKind.Started } &&
            Log(DolaAgent(Second, Second, "main_agent", false, "999")) == null &&
            Log(DolaAgent(Second, Second, "main_agent", false, "38460677182817282")) is { Kind: DoubaoLogKind.Ended, Session: "38460677182817282" } &&
            Log(DolaAgent(Third, Third, "main_agent", false, "1")) == null && Log("not a line of the log") == null);

        var seen = new DeckSettings();
        check("A desktop client that reports a session is remembered as connected, as a hook tool is",
            AgentHarnesses.MarkSeen("dola", seen, []) && AgentHarnesses.MarkSeen(DesktopAgents.Doubao, seen, []) &&
            !AgentHarnesses.MarkSeen("dola", seen, []) && !AgentHarnesses.MarkSeen("unknown-tool", seen, []) &&
            seen.AgentHarnessesSeen.SequenceEqual(["dola", DesktopAgents.Doubao]));
        check("Doubao Work's sessions belong to Doubao, and only listed clients are kept switched on",
            DesktopAgents.Owner(DesktopAgents.DoubaoWork) == DesktopAgents.Doubao && DesktopAgents.Owner("claude") is null &&
            !DesktopAgents.ReadsRecords(DesktopAgents.Doubao) && DesktopAgents.ReadsRecords("mimo-desktop") &&
            DesktopAgents.All.All(tool => AgentHarnesses.Find(tool.Id) is null) &&
            Normalized(["doubao", "unknown", "dola", "doubao"]).SequenceEqual(["doubao", "dola"]));
    }

    // Removing the plugin in Doubao empties Doubao's folder at once while Doubao Work keeps its old copy for hours (2026-12-15):
    // the folder that changed last tells whether the account holds the plugin.
    private static void DoubaoAccountFollowsNewestCopy(string root, Action<string, bool> check)
    {
        var home = Path.Combine(root, "doubao-account");
        var paths = new AgentPaths(home, home, home, _ => null);
        string Folder(string app) => Path.Combine(home, app, "User Data", "Default", "." + app.ToLowerInvariant(), "agent_mode", "workspace", "plugins");
        void Copy(string app)
        {
            var plugin = Directory.CreateDirectory(Path.Combine(Folder(app), "509581868546"));
            File.WriteAllText(Path.Combine(plugin.FullName, "plugin.json"),
                """{"name":"brimdeck-status","extensions":{"com.doubao":{"displayName":{"zh":"BrimDeck 会话状态"}}}}""");
            Directory.CreateDirectory(Path.Combine(plugin.FullName, "com.doubao", "hooks"));
            File.WriteAllText(Path.Combine(plugin.FullName, "com.doubao", "hooks", "hooks.json"), "{}");
        }
        Copy("DoubaoWork");
        Directory.CreateDirectory(Folder("Doubao"));
        Directory.SetLastWriteTimeUtc(Folder("DoubaoWork"), DateTime.UtcNow.AddHours(-11));
        Directory.SetLastWriteTimeUtc(Folder("Doubao"), DateTime.UtcNow);
        bool removed = DoubaoPlugin.AccountState(paths) == HookState.Missing;
        Copy("Doubao");
        Directory.SetLastWriteTimeUtc(Folder("Doubao"), DateTime.UtcNow.AddMinutes(1));
        check("Doubao's plugin is in the account as the client folder changed last says, not by any stale copy",
            removed && DoubaoPlugin.AccountState(paths) == HookState.Outdated &&
            DoubaoPlugin.AccountState(new AgentPaths(root, root, root, _ => null)) == HookState.Missing);
        var folder = Path.Combine(Folder("Doubao"), "509581868546");
        using var zip = new System.IO.Compression.ZipArchive(new MemoryStream(DoubaoPlugin.Package()));
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            File.WriteAllText(Path.Combine(folder, entry.FullName), reader.ReadToEnd());
        }
        string file = Path.Combine(folder, "com.doubao", "hooks", "hooks.json");
        string current = File.ReadAllText(file);
        File.WriteAllText(file, current.Replace("brim.exe hook", "brim hook"));
        bool old = DoubaoPlugin.AccountState(paths) == HookState.Outdated;
        File.WriteAllText(file, "  " + current + "\r\n");
        check("Doubao verifies the two commands in place even if the plugin folder did not change",
            old && DoubaoPlugin.AccountState(paths) == HookState.Installed);
        File.WriteAllText(Path.Combine(folder, "plugin.json"),
            """{"name":"brimdeck-status","version":"99.0.0","extensions":{"com.doubao":{"displayName":{"zh":"BrimDeck 会话状态"}}}}""");
        check("A later plugin synced from another PC is not downgraded", DoubaoPlugin.AccountState(paths) == HookState.Installed);
        File.WriteAllText(Path.Combine(folder, "plugin.json"), """{"name":"brimdeck-status"}""");
        check("A namesake Doubao plugin is not offered for automatic replacement", DoubaoPlugin.AccountState(paths) == HookState.Unreadable);
    }

    private static void PluginUpdates(string root, Action<string, bool> check)
    {
        string home = Path.Combine(root, "plugin updates");
        var paths = new AgentPaths(home, home, home, _ => null);
        string brim = Path.Combine(home, "brim.exe");
        foreach (var tool in AgentHarnesses.All.Where(h => h.Plugin != null))
        {
            string file = tool.SettingsFile(paths);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string expected = tool.Plugin!.Text(AgentHookFiles.Program(tool, brim));
            File.WriteAllText(file, expected + "\n");
            const string own = "# user config\n- id: ui-chat\n  config:\n    transcriptView: standard\n";
            if (tool.Registration is { } registration)
                File.WriteAllText(registration.File(paths), registration.Installed(own, Path.Combine(home, "old.mjs")));
            check($"{tool.Name} updates a changed plugin without moving brim.exe and retains user configuration",
                AgentHookFiles.State(tool, paths, brim) == HookState.Outdated &&
                AgentHookFiles.Install(tool, paths, brim) == null && File.ReadAllText(file) == expected &&
                AgentHookFiles.State(tool, paths, brim) == HookState.Installed &&
                (tool.Registration is not { } r || File.ReadAllText(r.File(paths)) == r.Installed(own, file)));
            File.WriteAllText(file, "unrelated");
            check($"{tool.Name} refuses to update someone else's file",
                AgentHookFiles.State(tool, paths, brim) == HookState.Unreadable &&
                AgentHookFiles.Install(tool, paths, brim) != null && File.ReadAllText(file) == "unrelated");
        }
    }

    // A shortcut can start each client with --user-data-dir (AgentPaths.AppData); Grok Bot's host also looks in GROK_HOME.
    private static void ClientsFollowTheirDataFolders(string root, Action<string, bool> check)
    {
        var home = Path.Combine(root, "moved-home");
        var moved = Path.Combine(root, "moved 数据");
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["DoubaoWork"] = Path.Combine(moved, "DoubaoWork"), ["Cici"] = Path.Combine(moved, "Cici"), ["Xiaomi MiMo"] = Path.Combine(moved, "MiMo")
        };
        var grok = Path.Combine(moved, "grok");
        var paths = new AgentPaths(home, home, home, name => name == "GROK_HOME" ? grok : null) { AppData = folders.GetValueOrDefault };
        Directory.CreateDirectory(Path.Combine(folders["DoubaoWork"], "Default", ".doubaowork"));
        Directory.CreateDirectory(Path.Combine(home, "Doubao", "User Data", "Default", ".doubao"));
        var clients = DoubaoPlugin.Clients(paths).ToDictionary(client => client.Id, client => client.Plugins);
        Directory.CreateDirectory(Path.Combine(home, ".grok", "agent-host-daemon"));
        File.WriteAllText(Path.Combine(home, ".grok", "agent-host-daemon", "daemon.log"), "");
        var before = DesktopAgents.GrokDaemon(paths);
        Directory.CreateDirectory(Path.Combine(grok, "agent-host-daemon"));
        File.WriteAllText(Path.Combine(grok, "agent-host-daemon", "daemon.log"), "");
        File.SetLastWriteTimeUtc(Path.Combine(grok, "agent-host-daemon", "daemon.log"), DateTime.UtcNow.AddMinutes(1));
        var dola = DesktopAgentLog.Sources(paths).Single(source => source.Id == "dola");
        check("Desktop clients' folders follow the data folder they run with, and GROK_HOME when its log is the newer",
            clients["doubaowork"] == Path.Combine(folders["DoubaoWork"], "Default", ".doubaowork", "agent_mode", "workspace", "plugins") &&
            clients["doubao"] == Path.Combine(home, "Doubao", "User Data", "Default", ".doubao", "agent_mode", "workspace", "plugins") &&
            dola.DirectoryPath == Path.Combine(folders["Cici"], "sdk_storage", "log") && dola.Locate?.Invoke() == dola.DirectoryPath &&
            DesktopAgents.MiMoFolder(paths) == folders["Xiaomi MiMo"] &&
            before == Path.Combine(home, ".grok", "agent-host-daemon") && DesktopAgents.GrokDaemon(paths) == Path.Combine(grok, "agent-host-daemon"));
    }

    private static List<string> Normalized(List<string> on)
    {
        var settings = new DeckSettings { AgentDesktopOn = on };
        settings.Normalize();
        return settings.AgentDesktopOn;
    }

    // MiMo's own tables and indexes (mimocode.db, 2026-12-15, which has no sqlite_stat tables), a few rows, and the plan Windows'
    // SQLite makes for each scan: the messages are found by rowid and their sessions by key, never walked one by one.
    private static void MiMoQueryUsesRowids(string root, Action<string, bool> check)
    {
        string path = Path.Combine(root, "mimo-plan.db");
        File.Delete(path);
        IntPtr db = IntPtr.Zero;
        try
        {
            if (sqlite3_open_v2(path, out db, 6, IntPtr.Zero) != 0) { check("MiMo test database opens", false); return; }
            Exec(db, """
                CREATE TABLE session (id text PRIMARY KEY, parent_id text, version text NOT NULL);
                CREATE INDEX session_parent_idx ON session (parent_id);
                CREATE TABLE message (id text PRIMARY KEY NOT NULL, session_id text NOT NULL, time_created integer NOT NULL, data text NOT NULL);
                CREATE INDEX message_session_time_created_id_idx ON message (session_id, time_created, id);
                CREATE TABLE part (id text PRIMARY KEY, message_id text NOT NULL, session_id text NOT NULL, data text NOT NULL);
                CREATE INDEX part_message_id_id_idx ON part (message_id, id);
                INSERT INTO session VALUES ('ses_a', NULL, 'desktop-1.0'), ('ses_b', NULL, '1.0');
                INSERT INTO message VALUES ('msg_1', 'ses_a', 1, '{"role":"assistant","parentID":"msg_0","finish":"stop"}'),
                                           ('msg_2', 'ses_b', 2, '{"role":"assistant","parentID":"msg_0"}'),
                                           ('msg_3', 'ses_a', 3, '{"role":"assistant","parentID":"msg_2"}');
                """);
            foreach (long[] open in new long[][] { [], [1, 2] })
            {
                string sql = MiMoDesktopTurns.Query(1, open);
                var plan = Rows(db, "EXPLAIN QUERY PLAN " + sql).Select(row => row[3] ?? "").ToList();
                var rows = Rows(db, sql);
                bool ok = plan.Count > 0 && !plan.Any(step => step.StartsWith("SCAN m", StringComparison.Ordinal) || step == "SCAN message" || step.StartsWith("SCAN s", StringComparison.Ordinal))
                    && rows.Select(row => row[0]).SequenceEqual(open.Length > 0 ? ["1", "3"] : ["3"]);
                if (!ok) Console.WriteLine(string.Join(" | ", plan) + " => " + string.Join(",", rows.Select(row => row[0])));
                check($"MiMo scan finds messages by rowid ({open.Length} open)", ok);
            }
        }
        finally
        {
            if (db != IntPtr.Zero) sqlite3_close(db);
            File.Delete(path);
        }
    }

    private static void Exec(IntPtr db, string sql)
    {
        if (sqlite3_exec(db, sql, IntPtr.Zero, IntPtr.Zero, out var error) != 0)
            throw new InvalidOperationException(Marshal.PtrToStringUTF8(error));
    }

    private static List<string?[]> Rows(IntPtr db, string sql)
    {
        var rows = new List<string?[]>();
        if (sqlite3_prepare_v2(db, sql, -1, out var statement, IntPtr.Zero) != 0) throw new InvalidOperationException(sql);
        try
        {
            int columns = sqlite3_column_count(statement);
            while (sqlite3_step(statement) == 100)
            {
                var row = new string?[columns];
                for (int i = 0; i < columns; i++) row[i] = Marshal.PtrToStringUTF8(sqlite3_column_text(statement, i));
                rows.Add(row);
            }
        }
        finally { sqlite3_finalize(statement); }
        return rows;
    }

    [DllImport("winsqlite3")] private static extern int sqlite3_open_v2([MarshalAs(UnmanagedType.LPUTF8Str)] string path, out IntPtr db, int flags, IntPtr vfs);
    [DllImport("winsqlite3")] private static extern int sqlite3_close(IntPtr db);
    [DllImport("winsqlite3")] private static extern int sqlite3_exec(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, IntPtr callback, IntPtr argument, out IntPtr error);
    [DllImport("winsqlite3")] private static extern int sqlite3_prepare_v2(IntPtr db, [MarshalAs(UnmanagedType.LPUTF8Str)] string sql, int length, out IntPtr statement, IntPtr tail);
    [DllImport("winsqlite3")] private static extern int sqlite3_step(IntPtr statement);
    [DllImport("winsqlite3")] private static extern int sqlite3_column_count(IntPtr statement);
    [DllImport("winsqlite3")] private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
    [DllImport("winsqlite3")] private static extern int sqlite3_finalize(IntPtr statement);
}
