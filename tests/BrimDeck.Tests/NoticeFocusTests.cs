using BrimDeck.Core.Notices;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

// Which existing window opening a notice's application brings forward (NoticeAppWindows), with a fake window system.
internal static class NoticeFocusTests
{
    private const int Self = 100;

    private sealed class Fake : IAppWindowSystem
    {
        public readonly List<nint> Order = [];
        public readonly Dictionary<nint, AppWindowInfo> Windows = [];
        public readonly Dictionary<int, string> Paths = [];
        public readonly List<(nint Handle, bool Restore)> Raised = [];
        public bool Accept = true;
        public Action<nint>? OnSecondLook;
        private readonly HashSet<nint> _seen = [];

        public Fake Add(nint handle, int pid, string? path, Func<AppWindowInfo, AppWindowInfo>? change = null)
        {
            var info = new AppWindowInfo(pid, true, false, false, false, false, true, false, false);
            Order.Add(handle); Windows[handle] = change?.Invoke(info) ?? info;
            if (path is not null) Paths[pid] = path;
            return this;
        }

        public IReadOnlyList<nint> TopLevelWindows() => Order.ToList();
        public AppWindowInfo? Inspect(nint handle)
        {
            if (!_seen.Add(handle)) OnSecondLook?.Invoke(handle);
            return Windows.TryGetValue(handle, out var info) ? info : null;
        }
        public string? ImagePath(int pid) => Paths.GetValueOrDefault(pid);
        public bool Foreground(nint handle, bool restore) { Raised.Add((handle, restore)); return Accept; }
    }

    private static readonly AppProcessHint WeChat = NoticeAppWindows.Hint("Weixin", null);
    private const string WeChatPath = @"C:\Program Files\Tencent\Weixin\Weixin.exe";

    public static void Run(Action<string, bool> check)
    {
        Hints(check);
        Selection(check);
        Stale(check);
        AgentHosts(check);
        AgentFocus(check);
    }

    private static void AgentHosts(Action<string, bool> check)
    {
        static HostAttribution? Trace(string[] names, params int[] visible)
        {
            var tree = names.Select((name, i) => (name, i)).ToDictionary(x => x.i + 1, x => (x.i + 2, x.name));
            return ProcessAncestry.FindHost(1, tree, pids => visible.Where(pids.Contains).ToDictionary(id => id, id => (long?)id));
        }
        check("Agent hosts: Claude desktop worker and CLI processes share the same name",
            Trace(["brim", "claude.exe", "claude.exe", "Claude.exe"], 4) is { HostApp: "claude-desktop", HostPid: 4 }
            && Trace(["brim", "claude.exe", "claude.exe", "T3 Code (Beta)", "T3 Code (Beta)"], 5) is { HostApp: "t3code", HostPid: 5 }
            && Trace(["brim", "claude.exe", "powershell", "WindowsTerminal.exe"], 4) is { HostApp: "windows-terminal" }
            && Trace(["brim", "claude.exe", "cmd"]) is null);
        check("Agent hosts: Codex in ChatGPT, VS Code and a stand-alone terminal",
            Trace(["brim", "codex", "ChatGPT", "ChatGPT"], 4) is { HostApp: "codex-desktop", HostPid: 4 }
            && Trace(["brim", "codex", "Code", "Code"], 4) is { HostApp: "vscode", HostPid: 4 }
            && Trace(["brim", "codex", "WindowsTerminal", "Code"], 3, 4) is { HostApp: "windows-terminal" });
        check("Agent hosts: only attribute github.exe to Copilot with its worker in the chain",
            Trace(["brim", "copilot.exe", "github.exe"], 3) is { HostApp: "github-copilot" }
            && Trace(["brim", "copilot-runtime.exe", "github.exe"], 3) is { HostApp: "github-copilot" }
            && Trace(["brim", "github.exe"], 2) is null);
        foreach (var (name, host) in new (string, string)[] {
            ("Cursor", "cursor"), ("Antigravity", "antigravity"), ("WorkBuddy", "workbuddy"), ("WorkBuddyAI", "workbuddy-ai"),
            ("WorkBuddy-app", "workbuddy"), ("WorkBuddyAI-app", "workbuddy-ai"),
            ("opencode-desktop", "opencode-desktop"), ("DeepSeek Harness", "dsh-desktop"), ("Command Code", "commandcode-desktop"),
            ("Qoder", "qoder"), ("Qoder CN", "qoder-cn"), ("Qoder IDE", "qoder-ide"), ("Qoder CN IDE", "qoder-cn-ide"),
            ("mintty", "mintty"), ("Gemini", "gemini-desktop"),
            ("Antigravity IDE", "antigravity-ide"), ("Xshell", "xshell"), ("QwenWork", "qwenwork"),
            ("CodeBuddy", "codebuddy"), ("CodeBuddy CN", "codebuddy-cn"), ("Kimi Code", "kimi-desktop"), ("OpenCode", "opencode-desktop"),
            ("Trae", "trae"), ("Trae CN", "trae-cn"), ("ZCode", "zcode"), ("QwenWorkCN", "qwenworkcn"), ("Xiaomi MiMo", "mimo-desktop"),
            ("Doubao", "doubao"), ("DoubaoWork", "doubaowork"), ("Cici", "dola"), ("Grok Bot", "grokbot") })
            check($"Agent hosts: {name} worker resolves to its window owner",
                Trace(["brim", "node", name, name + ".exe"], 4) is { HostPid: 4 } found && found.HostApp == host);
    }

    private static void AgentFocus(Action<string, bool> check)
    {
        var now = DateTimeOffset.UtcNow;
        var session = new AgentSession("claude", "Claude Code", "id", AgentState.Working, "repo", "", "", now, now)
            { HostApp = "vscode", HostPid = 13, HostHwnd = 2, HostSourceKind = AgentSourceKinds.Hook };
        var app = new Fake().Add(1, 13, "Code.exe").Add(2, 13, "Code.exe", w => w with { Minimized = true });
        check("Agent windows: same process, only one exact project, restore minimized window",
            AgentWindows.TryFocus(session, app, h => h == 1 ? "repo-old - Code" : "file - repo - Code")
            && app.Raised.Single() == (2, true));
        app.Raised.Clear();
        check("Agent windows: ambiguous or absent project never guesses",
            !AgentWindows.TryFocus(session, app, _ => "repo - Code") && !AgentWindows.TryFocus(session, app, _ => "other - Code")
            && app.Raised.Count == 0);
        check("Agent windows: extension can identify an exact window without a project title",
            AgentWindows.TryFocus(session with { HostSourceKind = AgentSourceKinds.Extension }, app, _ => "") && app.Raised.Single().Handle == 2);
        var closed = new Fake().Add(1, 13, "Code.exe").Add(2, 14, "Code.exe");
        check("Agent windows: closed window, reused handle and wrong process rejected",
            !AgentWindows.TryFocus(session, closed, _ => "repo") && closed.Raised.Count == 0);
        var replaced = new Fake().Add(2, 13, "Code.exe");
        replaced.OnSecondLook = _ => replaced.Paths[13] = "another.exe";
        check("Agent windows: recheck executable before focus",
            !AgentWindows.TryFocus(session, replaced, _ => "") && replaced.Raised.Count == 0);
        var local = session with { HostApp = null, HostPid = null, HostHwnd = null };
        var desktop = new Fake().Add(1, 14, "Cici.exe");
        check("Agent windows: desktop-only local records may focus their app, unknown CLI origin cannot",
            AgentWindows.Host(local) is null && AgentWindows.TryFocus(local with { Harness = "dola" }, desktop, _ => ""));
        var sessions = new AgentSessions();
        void Report(string app, int? pid, long? hwnd, int seq) => sessions.Apply(new NoticeMessage
        {
            Type = NoticeTypes.Agent, AppId = "claude", Session = "id", EventId = "host-" + seq,
            State = AgentSessionStates.Working, HostApp = app, HostPid = pid, HostHwnd = hwnd
        }, now.AddSeconds(seq));
        Report("vscode", 13, 2, 1);
        Report("vscode", 13, null, 2);
        check("Agent windows: an ambiguous new report discards the old window",
            sessions.Find("claude", "id") is { HostPid: 13, HostHwnd: null });
        Report("vscode", 13, 3, 3);
        Report("t3code", null, null, 4);
        check("Agent windows: changing host never carries stale process or window IDs",
            sessions.Find("claude", "id") is { HostApp: "t3code", HostPid: null, HostHwnd: null });
    }

    private static void Hints(Action<string, bool> check)
    {
        check("Focus hints: matches known/desktop/Office/packaged apps and enforces install-folder boundary",
            WeChat.Matches(WeChatPath) && WeChat.Matches(@"D:\x\WeChat.exe") && !WeChat.Matches(@"C:\x\Weixin2.exe")
            && NoticeAppWindows.Hint(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\Tencent\QQ\qq.exe", null).Matches(@"C:\Apps\QQ.EXE")
            && NoticeAppWindows.Hint("Microsoft.Office.OUTLOOK.EXE.16", null).Matches(@"C:\O\OUTLOOK.EXE")
            && NoticeAppWindows.Hint("Fam_8we!App", @"C:\Program Files\WindowsApps\Fam_1.0_x64__8we").Matches(@"C:\Program Files\WindowsApps\Fam_1.0_x64__8we\App.exe")
            && !NoticeAppWindows.Hint("Fam_8we!App", @"C:\Program Files\WindowsApps\Fam_1.0_x64__8we").Matches(@"C:\Program Files\WindowsApps\Fam_1.0_x64__8we2\App.exe")
            && !NoticeAppWindows.Hint("Fam_8we!App", null).Matches(@"C:\x\App.exe"));

        check("Focus hints: unknown/empty ids yield empty hint and unreadable process paths never match",
            NoticeAppWindows.Hint("NotifyIconGeneratedAumid_123", null).IsEmpty && NoticeAppWindows.Hint("Some.Dotted.Id", null).IsEmpty
            && NoticeAppWindows.Hint("", null).IsEmpty && !WeChat.Matches(null) && !WeChat.Matches(""));
    }

    private static void Selection(Action<string, bool> check)
    {
        var none = new Fake().Add(1, 5, @"C:\Windows\notepad.exe");
        var empty = new Fake().Add(1, 5, WeChatPath);
        var several = new Fake().Add(1, 7, @"C:\x\other.exe").Add(2, 6, WeChatPath).Add(3, 8, @"D:\more\WeChat.exe");
        var minimised = new Fake().Add(3, 6, WeChatPath, i => i with { Minimized = true });
        var refused = new Fake { Accept = false }.Add(2, 6, WeChatPath).Add(3, 8, WeChatPath);
        check("Focus selection: picks topmost match, restores minimized, stops on refusal, and no-ops when unmatched",
            !NoticeAppWindows.TryFocus(WeChat, none, Self) && !NoticeAppWindows.TryFocus(new AppProcessHint([], null), empty, Self)
            && NoticeAppWindows.TryFocus(WeChat, several, Self) && several.Raised is [(2, false)]
            && NoticeAppWindows.TryFocus(WeChat, minimised, Self) && minimised.Raised is [(3, true)]
            && !NoticeAppWindows.TryFocus(WeChat, refused, Self) && refused.Raised.Count == 1);

        var copies = new Fake().Add(2, 6, WeChatPath).Add(3, 8, WeChatPath);
        check("Focus selection: a given process has its own window raised, and no other when it has none",
            NoticeAppWindows.TryFocus(WeChat, copies, Self, 8) && copies.Raised is [(3, false)]
            && !NoticeAppWindows.TryFocus(WeChat, copies, Self, 9) && copies.Raised.Count == 1);

        var skipped = new Fake()
            .Add(1, 6, WeChatPath, i => i with { Visible = false })
            .Add(2, 6, WeChatPath, i => i with { Cloaked = true })
            .Add(3, 6, WeChatPath, i => i with { ToolWindow = true })
            .Add(4, 6, WeChatPath, i => i with { HasOwner = true })
            .Add(5, 6, WeChatPath, i => i with { HasTitle = false })
            .Add(6, 6, WeChatPath, i => i with { IsShell = true })
            .Add(7, Self, WeChatPath);
        var listed = new Fake().Add(1, 6, WeChatPath, i => i with { ToolWindow = true, AppWindowStyle = true });
        var behind = new Fake().Add(1, 6, WeChatPath, i => i with { Cloaked = true }).Add(2, 6, WeChatPath);
        check("Focus selection: skips unusable/own windows while accepting taskbar tool windows and falling through to usable ones",
            !NoticeAppWindows.TryFocus(WeChat, skipped, Self) && skipped.Raised.Count == 0
            && NoticeAppWindows.TryFocus(WeChat, listed, Self) && listed.Raised is [(1, false)]
            && NoticeAppWindows.TryFocus(WeChat, behind, Self) && behind.Raised is [(2, false)]);
    }

    private static void Stale(Action<string, bool> check)
    {
        var closed = new Fake().Add(1, 6, WeChatPath);
        closed.OnSecondLook = h => closed.Windows.Remove(h);
        var reused = new Fake().Add(1, 6, WeChatPath);
        reused.OnSecondLook = h => reused.Windows[h] = reused.Windows[h] with { Pid = 9 };
        var pid = new Fake().Add(1, 6, WeChatPath);
        pid.OnSecondLook = _ => pid.Paths[6] = @"C:\Windows\notepad.exe";
        var hidden = new Fake().Add(1, 6, WeChatPath);
        hidden.OnSecondLook = h => hidden.Windows[h] = hidden.Windows[h] with { Visible = false };
        check("Focus TOCTOU: refuses to raise windows that closed, changed PID/image, or hid before activation",
            !NoticeAppWindows.TryFocus(WeChat, closed, Self) && closed.Raised.Count == 0
            && !NoticeAppWindows.TryFocus(WeChat, reused, Self) && reused.Raised.Count == 0
            && !NoticeAppWindows.TryFocus(WeChat, pid, Self) && pid.Raised.Count == 0
            && !NoticeAppWindows.TryFocus(WeChat, hidden, Self) && hidden.Raised.Count == 0);
    }
}
