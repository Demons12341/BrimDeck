using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace ReadmeMedia;

// The coding agents' sessions on the notices page, for checking: "Agent" with the sessions in each state and the focus on each of
// them (an approval, a question, working, finished, stopped), a session's turns and an earlier turn in the focus, "全部" with the
// sessions among the notices, many sessions with long names, none, a narrow page and the English words. No notice source is
// started: the sessions are made from invented reports, and the notices go straight to the hub. Also the turn's figures in the
// focus (SessionFigures) in both layouts, with every one ticked, none, and only a session's totals, and their settings.
internal sealed partial class Renderer
{
    private async Task NoticeSessionsScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var presence = Type.GetType("BrimDeck.AgentHookPresence, BrimDeck")!;
        presence.GetField("s_present", Program.Any)!.SetValue(null, true);
        object agents = null!;
        AgentSessions sessions = null!;
        NoticeHub hub = null!;
        var now = DateTimeOffset.UtcNow;
        int serial = 0;

        void Make()
        {
            var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
            Program.SetProperty(app, "Notices", center);
            agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [center, Program.GetProperty(app, "Prices")], null)!;
            Program.SetProperty(app, "Agents", agents);
            sessions = (AgentSessions)agents.GetType().GetField("_sessions", Program.Any)!.GetValue(agents)!;
            hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
            Program.SetField(_deck, "_sessionsSubscribed", false);
            Program.SetField(_deck, "_noticesSubscribed", false);
        }
        void Report(string harness, string name, string id, string state, double minutesAgo, string? title = null, string? body = null, string project = "BrimDeck")
            => sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = harness, AppName = name, Session = id, State = state, Context = project, Title = title, Body = body },
                now.AddMinutes(-minutesAgo));
        void Notice(NoticeInput input, double minutesAgo) => hub.Receive(input with { InstanceKey = input.AppKey + ":" + ++serial, CreatedAt = now.AddMinutes(-minutesAgo) }, now.AddMinutes(-minutesAgo));
        void Windows(string id, string name, string title, string body, double minutesAgo)
            => Notice(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, InstanceKey = "", Title = title, Body = body, Capabilities = NoticeCapabilities.OpenApp }, minutesAgo);

        // Gives the session's turns, the oldest first, their speeds.
        void Speed(string harness, string id, params AgentSpeed[] speeds)
        {
            var session = sessions.Find(harness, id)!;
            for (int i = 0; i < speeds.Length && i < session.Turns.Count; i++) sessions.Speed(AgentSessions.SpeedReport(session, session.Turns[i].Id!, speeds[i]));
        }

        void Fill()
        {
            Make();
            Windows("Microsoft.Office.OUTLOOK.EXE.16", "Outlook", "GitHub", Loc.T("[BrimDeck] 1.3.4 的检查已通过", "[BrimDeck] checks passed for 1.3.4"), 10);
            // Finished, four turns, one of them stopped; its hook's "done" notice is in the hub and is not listed.
            Report("claude", "Claude Code", "d1", "working", 82, Loc.T("通知页的 Codex 图标看不见，先查明原因", "The Codex icon is invisible on the notices page; find out why"));
            Report("claude", "Claude Code", "d1", "done", 63, body: Loc.T("原因是 Codex 桌面应用的开始菜单图标为透明底上的白色标志，放在浅色底板上就看不见。", "Codex's Start menu icon is a white mark on a clear ground, which a light plate hides."));
            Report("claude", "Claude Code", "d1", "working", 62, Loc.T("检查 Codex 桌面版的图标为什么是白色", "Check why the Codex desktop icon is white"));
            sessions.Interrupted("claude", "d1", now.AddMinutes(-59));
            Report("claude", "Claude Code", "d1", "working", 44, Loc.T("去掉设置页里重复的“开启”说明", "Remove the repeated words on the settings page"));
            Report("claude", "Claude Code", "d1", "done", 38, body: Loc.T("已删除重复的说明，设置页现在只在 ⓘ 中说明开启后会发生什么。", "Removed; the page now says what happens only in ⓘ."));
            Report("claude", "Claude Code", "d1", "working", 11, Loc.T("Codex 的图标在浅色底板上看不见，改用内置图标。", "The Codex icon is invisible on light plates; use the built-in one."));
            Report("claude", "Claude Code", "d1", "done", 2, body: Loc.T("已改为始终使用内置的白底黑色标志，不再读取以前保存的图标副本。设置页、通知页和岛上均已核对，测试全部通过，改动已提交到 mofeng。",
                "It now always uses the built-in black mark on white and no longer reads the saved copy. Checked on the settings page, the notices page and the island; all tests pass; committed to mofeng."));
            sessions.Titled("claude", "d1", Loc.T("Codex 改用内置图标", "Codex uses its built-in icon"));
            Notice(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:Claude Code", AppName = "Claude Code", InstanceKey = "", ReplaceKey = AgentKeysWire.Done("claude", "d1"), IconRef = "agent:claude",
                Title = Loc.T("已完成", "Done"), Body = "…", Category = NoticeCategory.Success, Context = "BrimDeck" }, 2);
            // Waiting for an approval, with its notice.
            Report("claude", "Claude Code", "a", "working", 12, Loc.T("把展开面板的 Agent 页改为按会话列出", "List the sessions on the panel's Agent page"));
            Report("claude", "Claude Code", "a", "approval", 0.7, Loc.T("请求运行命令", "Wants to run a command"));
            sessions.Titled("claude", "a", Loc.T("Agent 会话页重新设计", "Redesign the Agent sessions page"));
            Notice(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:Claude Code", AppName = "Claude Code", InstanceKey = "", ReplaceKey = AgentKeys.For("claude", "a"), IconRef = "agent:claude",
                Title = Loc.T("请求运行命令", "Wants to run a command"), Body = Loc.T("运行测试", "Run the tests"), Code = "dotnet test tests/BrimDeck.Tests --filter \"FullyQualifiedName~AgentSessions\"",
                Category = NoticeCategory.Warning, Context = "BrimDeck", Awaited = true,
                Actions = [new("allow", Loc.T("允许", "Allow"), Primary: true), new("deny", Loc.T("拒绝", "Deny"))] }, 0.7);
            Report("cursor", "Cursor", "q", "working", 7, Loc.T("设置窗口中帮助图标与标题没有对齐，统一各页的间距。", "Align the help icons with the titles in the settings window."));
            Report("cursor", "Cursor", "q", "question", 3, Loc.T("需要你选择", "Needs your choice"));
            Report("codex", "Codex", "r1", "working", 6, Loc.T("经典模式下打开较早的 QQ 通知会弹出登录窗口，查明原因并修复，不要把链接写入文件或日志。", "Opening an older QQ notice in classic mode shows the sign-in window; find out why and fix it."));
            sessions.Titled("codex", "r1", Loc.T("修复 QQ 经典模式的登录窗口", "Fix the QQ sign-in window in classic mode"));
            Report("claude", "Claude Code", "r2", "working", 18, Loc.T("通知页每分钟刷新时整页重建，只替换内容有变化的行。", "The notices page is rebuilt each minute; replace only the rows that changed."));
            Report("opencode", "OpenCode", "d2", "working", 16, Loc.T("整理 1.3.4 的更新说明，中英文分段。", "Write the 1.3.4 release notes in two languages."));
            Report("opencode", "OpenCode", "d2", "done", 12, body: Loc.T("已按中文、英文两段整理 releases/1.3.4.md，合并了重复的条目。", "Wrote releases/1.3.4.md in two parts and merged the repeated items."));
            Report("antigravity", "Antigravity", "i1", "working", 37, Loc.T("检查 brim 转发程序现在指向哪个版本。", "Check which version the brim router points to."), project: "brim-router");
            sessions.Interrupted("antigravity", "i1", now.AddMinutes(-35));
            // How fast the model wrote in each turn (AgentTurn.Speed), with figures taken from this PC's own transcripts (2026-12-23).
            // OpenCode reports its session's totals only, Cursor nothing.
            AgentSpeed Opus(long input, long write, long read, long output, long ms, int responses, decimal cost, AgentThinking thinking)
                => new(input, write, read, output, ms, responses) { Model = "claude-opus-5-5", Effort = "high", CostUsd = cost, Thinking = thinking };
            Speed("claude", "d1", Opus(32, 25286, 3171200, 18552, 168323, 14, 1.2077m, new(5452, 11, 53687)), Opus(4, 1186, 260173, 1365, 12867, 1, .0888m, new(0, 0)),
                Opus(12, 12427, 2656326, 2184, 26945, 6, .6744m, new(336, 3, 3306)), Opus(16, 4455, 1595310, 3388, 36636, 7, .4225m, new(886, 5, 9078)));
            Speed("claude", "a", Opus(8, 4731, 620545, 1553, 17158, 3, .193m, new(656, 2, 10442)));
            Speed("codex", "r1", new AgentSpeed(9540, 0, 237170, 1185, 43440, 8) { Model = "gpt-6.3-astra", Effort = "high", CostUsd = .2186m, Timing = new(2145, null, 1), Thinking = new(62, 3) });
            Speed("claude", "r2", Opus(302, 359331, 44434763, 143739, 1385078, 145, 14.6376m, new(54000, 103, 612743)));
            Speed("antigravity", "i1", new AgentSpeed(1204331, 0, 9562974, 51222, 414381, 22) { Model = "gemini-4-neon-high / claude-opus-5-5-high", Timing = new(35200, null, 22), Thinking = new(20114, 19) });
            sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "opencode", AppName = "OpenCode", Session = "d2", State = "done", Context = "BrimDeck", Model = "kimi-k3", TokenInput = 14924, TokenOutput = 2851, CostUsd = .0412,
                Body = Loc.T("已按中文、英文两段整理 releases/1.3.4.md，合并了重复的条目。", "Wrote releases/1.3.4.md in two parts and merged the repeated items.") }, now.AddMinutes(-12));
            // The hub lists the newest arrival first, as notices arrive in time.
            Windows("QQ", "QQ", Loc.T("随想AI中转站交流群2群", "AI relay group 2"), Loc.T("好：[动画表情]", "Hao: [sticker]"), 0.2);
        }

        void Set(string field, object? value) => Program.SetField(_deck, field, value);
        void Render() => Program.Call(_deck, "RenderNotices", [typeof(bool)], false);
        async Task Shot(string name, double width = 760, double height = 330)
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            _deck.SetExpanded(true, true);
            Render();
            await Settle();
            await Save(name, 2);
        }
        // The page's key of a session (MainWindow.SessionNoticeKey).
        string K(string harness, string id) => "agent-session:" + sessions.Find(harness, id)!.Key;
        void Focus(string? key) { Set("_noticeFocus", key); Set("_turnsOf", null); Set("_turnShown", 0); }

        Fill();
        SelectPage(DeckPage.Notices);
        Set("_noticeFamily", NoticeFamily.Agents);
        Focus(null);
        await Shot("sessions-agents");
        foreach (var (key, name) in new[] { (K("cursor", "q"), "question"), (K("codex", "r1"), "running"), (K("claude", "d1"), "done"), (K("antigravity", "i1"), "stopped") })
        {
            Focus(key);
            await Shot("sessions-" + name);
        }
        Focus(K("claude", "d1"));
        Set("_turnsOf", K("claude", "d1"));
        await Shot("sessions-turns");
        // Narrow: the time since the first turn does not fit after the total and is left out.
        await Shot("sessions-turns-520", 520, 300);
        Set("_turnShown", 2);
        await Shot("sessions-turn-stopped");
        Set("_turnShown", 3);
        await Shot("sessions-turn-earliest");
        Focus(K("claude", "a"));
        Set("_turnsOf", K("claude", "a"));
        await Shot("sessions-turns-waiting");
        // The figures: each layout, at the default eight, with all of them and with none, on a usual, a wide and the narrowest page.
        foreach (bool table in new[] { false, true })
        {
            _settings.AgentFiguresTable = table;
            string layout = table ? "table" : "cells";
            foreach (var (key, name) in new[] { (K("claude", "d1"), "done"), (K("claude", "a"), "approval"), (K("codex", "r1"), "codex"), (K("opencode", "d2"), "totals"), (K("antigravity", "i1"), "models") })
            {
                Focus(key);
                await Shot($"figures-{layout}-{name}", 791, 395);
            }
            Focus(K("claude", "d1"));
            await Shot($"figures-{layout}-440", 440, 420);
            _settings.AgentFiguresShown = [.. AgentFigures.Order];
            await Shot($"figures-{layout}-all", 791, 480);
            await Shot($"figures-{layout}-all-1000", 1000, 480);
            _settings.AgentFiguresShown = [.. AgentFigures.Default];
        }
        _settings.AgentFiguresTable = false; _settings.AgentFiguresShown = [];
        Focus(K("claude", "d1"));
        await Shot("figures-none", 791, 395);
        _settings.AgentFiguresShown = [.. AgentFigures.Default];
        // A question whose sender waits: the form, with the figures under it.
        Notice(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:Codex", AppName = "Codex", InstanceKey = "", ReplaceKey = AgentKeys.For("codex", "r1"), IconRef = "agent:codex",
            Title = Loc.T("需要你选择", "Needs your choice"), Category = NoticeCategory.Info, Context = "BrimDeck", Awaited = true,
            Questions = [new() { Id = "1", Question = Loc.T("修复后是否合并到 mofeng？", "Merge into mofeng after the fix?"), Options = [new() { Key = "y", Label = Loc.T("合并", "Merge") }, new() { Key = "n", Label = Loc.T("先不合并", "Not yet") }] }] }, 0.1);
        Report("codex", "Codex", "r1", "question", 0.1, Loc.T("需要你选择", "Needs your choice"));
        var waits = (System.Collections.IDictionary)Program.GetProperty(app, "Notices")!.GetType().GetField("_waits", Program.Any)!.GetValue(Program.GetProperty(app, "Notices"))!;
        waits[hub.Notices.First(n => n.ReplaceKey == AgentKeys.For("codex", "r1")).Id] = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(waits.GetType().GetGenericArguments()[1]);
        Focus(K("codex", "r1"));
        await Shot("figures-question", 791, 480);
        waits.Clear();
        Focus(null);
        Set("_noticeFamily", NoticeFamily.All);
        await Shot("sessions-all");
        Set("_noticeFamily", NoticeFamily.Agents);
        await Shot("sessions-agents-520", 520, 300);
        // The narrowest page: "未读" off, on, and on with every session read.
        await Shot("sessions-agents-440", 440, 300);
        Set("_agentsUnread", true);
        await Shot("sessions-agents-440-unread", 440, 300);
        Program.Call(_deck, "MarkScopeRead", [Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!], Program.GetProperty(app, "Notices"));
        await Shot("sessions-agents-440-unread-none", 440, 300);
        Set("_agentsUnread", false);
        // A state chosen in the head: only its sessions; a state with none left still shows, chosen, with its count 0.
        Set("_sessionRank", (int?)1);
        await Shot("sessions-agents-working", 520, 300);
        Set("_sessionRank", (int?)3);
        await Shot("sessions-agents-idle", 520, 300);
        Set("_sessionRank", null);

        // Many sessions, one with a long name and a long folder.
        Make();
        string[] tools = ["claude", "codex", "cursor", "opencode", "antigravity"];
        string[] names = ["Claude Code", "Codex", "Cursor", "OpenCode", "Antigravity"];
        for (int i = 0; i < 32; i++)
        {
            int t = i % tools.Length;
            string state = i < 3 ? "approval" : i < 15 ? "working" : i < 30 ? "done" : "idle";
            Report(tools[t], names[t], "m" + i, "working", 40 - i, Loc.T($"第 {i + 1} 个会话的指令", $"The prompt of session {i + 1}"), project: i % 3 == 0 ? "brimdeck-settings-window-help-icons-and-english-strings" : "BrimDeck");
            if (state != "working") Report(tools[t], names[t], "m" + i, state, 39 - i, body: state == "done" ? "Ok." : null);
        }
        sessions.Titled("claude", "m0", Loc.T("把设置窗口中所有页面的帮助图标、标题与说明文字的间距统一为 4 像素，并补齐英文界面中缺少的对应文字", "Make the spacing of every help icon, title and description in the settings window 4 pixels and add the missing English words"));
        // The widest and the slowest speeds the rows may show.
        Speed("claude", "m0", new AgentSpeed(0, 0, 0, 124020, 100000, 40));
        Speed("codex", "m1", new AgentSpeed(0, 0, 0, 64, 10000, 1));
        Speed("claude", "m5", new AgentSpeed(0, 0, 0, 1200, 12000, 3));
        Focus(K("claude", "m0"));
        await Shot("sessions-many");
        Focus(null);
        Set("_noticeFamily", NoticeFamily.All);
        await Shot("sessions-many-all");

        // None: hooks are installed, no session yet.
        Make();
        Windows("QQ", "QQ", Loc.T("产品讨论组", "Product team"), Loc.T("林雨：下午三点的评审改到四点", "Lin Yu: the review moves to four"), 2);
        Set("_noticeFamily", NoticeFamily.Agents);
        await Shot("sessions-none");

        // The English words.
        string language = Loc.Language;
        Loc.Use(Loc.English);
        Fill();
        Set("_noticeFamily", NoticeFamily.Agents);
        Focus(null);
        await Shot("sessions-en");
        await Shot("sessions-en-440", 440, 300);
        Focus(K("claude", "d1"));
        Set("_turnsOf", K("claude", "d1"));
        await Shot("sessions-turns-en");
        Focus(K("claude", "d1"));
        _settings.AgentFiguresShown = [.. AgentFigures.Order];
        await Shot("figures-en-all", 791, 480);
        _settings.AgentFiguresTable = true;
        await Shot("figures-en-table", 791, 480);
        _settings.AgentFiguresTable = false; _settings.AgentFiguresShown = [.. AgentFigures.Default];
        async Task Settings(string name, SettingsTheme theme) => await SettingsPage(name, 21, height: 2740, theme: theme, prepare: window =>
        {
            Program.SetField(window, "AgentHookState", (Func<AgentHarness, HookState>)(_ => HookState.Installed));
            Program.SetField(window, "AgentBrimPresent", (Func<bool>)(() => true));
            Program.SetField(window, "BrimFindable", (Func<bool>)(() => true));
        });
        await Settings("figures-settings-en", SettingsTheme.Light);
        Loc.Use(language);
        await Settings("figures-settings", SettingsTheme.Light);
        await Settings("figures-settings-dark", SettingsTheme.Dark);

        presence.GetField("s_present", Program.Any)!.SetValue(null, false);
        Set("_noticeFamily", NoticeFamily.All);
        Focus(null);
        _deck.SetExpanded(false, true);
        SelectPage(DeckPage.Usage);
        _settings.Animations = true;
    }
}
