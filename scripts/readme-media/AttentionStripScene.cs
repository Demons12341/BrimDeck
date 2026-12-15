using System.Windows;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace ReadmeMedia;

// The collapsed row's unread notices and coding agents (MainWindow.CompactAttention.cs): the stacked round icons of the
// applications and the total, a call, the bell; the agents' sessions in each state, a tool with several sessions, several tools,
// many sessions; both merged into the notices' place; and a capsule with a width of its own that is too short for everything,
// where they give up their words and then all icons but one instead of widening it. Real icons are read from this machine's
// Start menu (QQ, 钉钉, 飞书 and the coding tools' desktop applications) where installed. For checking.
internal sealed partial class Renderer
{
    private async Task AttentionStripScene()
    {
        const double scale = 3;
        Program.SetProperty(app, "Exiting", true);
        bool animations = _settings.Animations;
        _settings.Animations = false; _settings.NoticesPage = true;
        var occupied = _settings.Occupied; _settings.Occupied = WindowBehavior.Normal;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [center], null)!;
        Program.SetProperty(app, "Agents", agents);
        var sessions = (BrimDeck.Core.Agents.AgentSessions)agents.GetType().GetField("_sessions", Program.Any)!.GetValue(agents)!;
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        Notice Add(string appKey, string name, string iconRef, bool call = false, string? title = null, string? body = null)
        {
            hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + appKey, AppName = name, AppId = appKey, InstanceKey = "windows:" + appKey + ":" + ++serial,
                Title = title ?? Loc.T("消息", "Message"), Body = body ?? Loc.T("内容", "Body"), IconRef = iconRef, CreatedAt = _now.AddSeconds(serial), Call = call
            }, _now.ToUniversalTime().AddSeconds(serial));
            return hub.Notices.First(notice => notice.InstanceKey == "windows:" + appKey + ":" + serial);
        }
        void Session(string harness, string name, string id, string state, int minutesAgo)
            => sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = harness, AppName = name, Session = id, State = state, Context = "brimdeck", Title = state == "working" ? "fix" : null },
                DateTimeOffset.UtcNow.AddMinutes(-minutesAgo).AddSeconds(-12));
        void Clear() { sessions.Clear(); hub.MarkAllViewed(); }
        _settings.NotchNotices = true; _settings.CapsuleNotices = true; _settings.NoticeStripAgents = true;
        _settings.NotchTransfer = false; _settings.CapsuleTransfer = false; _settings.NotchClock = true; _settings.CapsuleClock = true;
        _settings.Style = CompactStyle.Capsule;
        _deck.SetExpanded(false, true);

        async Task Shot(string name)
        {
            Refresh(); await Settle(); await Task.Delay(1500); Refresh(); await Settle(); await Task.Delay(300); Refresh();
            await Save("attention-" + name, scale);
        }

        // The notices.
        Add("QQ", "QQ", "aumid:QQ");
        await Shot("notices-1");
        Add("ali.dingtalk.release", "钉钉", "aumid:ali.dingtalk.release"); Add("com.electron.Feishu", "飞书", "aumid:com.electron.Feishu"); Add("QQ", "QQ", "aumid:QQ");
        await Shot("notices-3");
        for (int i = 0; i < 120; i++) Add("app" + i % 7, "App " + i % 7, "");
        await Shot("notices-many");
        _settings.NoticeStripIcons = false;
        await Shot("notices-bell");
        _settings.NoticeStripIcons = true;
        Clear();
        Add("QQ", "QQ", "aumid:QQ");
        Add("QQ", "QQ", "", call: true).SourcePresent = false;
        await Shot("notices-call");
        Clear();

        // The newest notice's words after the icons (DeckSettings.NoticeStripSummary, off by default).
        _settings.NoticeStripSummary = true;
        Add("QQ", "QQ", "aumid:QQ", title: "张三", body: "晚上一起吃饭吗？");
        await Shot("summary-1");
        Add("QQ", "QQ", "aumid:QQ", title: "张三", body: "好，七点见");
        await Shot("summary-2");
        Add("ali.dingtalk.release", "钉钉", "aumid:ali.dingtalk.release", title: "2026 年第四季度产品规划讨论组", body: "王敏：本周完成登录模块重构，下周开始支付流程联调，请各位按时参加");
        await Shot("summary-long");
        Add("QQ", "QQ", "aumid:QQ", title: "QQ", body: "你收到了一条新消息");
        await Shot("summary-appname");
        Add("com.electron.Feishu", "飞书", "aumid:com.electron.Feishu", title: "飞书", body: "验证码 482913，5 分钟内有效");
        bool codeCopy = _settings.NoticeCodeCopy, codes = _settings.NoticeCodes;
        _settings.NoticeCodeCopy = true; _settings.NoticeCodes = true;
        await Shot("summary-code");
        _settings.NoticeCodeCopy = codeCopy; _settings.NoticeCodes = codes;
        Add("QQ", "QQ", "aumid:QQ", title: "Alex Chen", body: "Are we still on for dinner tonight at seven, by the river?");
        await Shot("summary-english");
        Add("QQ", "QQ", "aumid:QQ", title: "李四", body: "👍👍 好的🎉🎉🎉 明天见");
        await Shot("summary-emoji");
        Add("QQ", "QQ", "", call: true, title: "张三", body: "").SourcePresent = false;
        await Shot("summary-call");
        _settings.NoticeStripIcons = false;
        await Shot("summary-bell");
        _settings.NoticeStripIcons = true;
        _settings.NoticeStripSummary = false;
        await Shot("summary-off");
        _settings.NoticeStripSummary = true;
        Clear();
        Add("ali.dingtalk.release", "钉钉", "aumid:ali.dingtalk.release", title: "产品群", body: "小林：下午三点的会改到四点，会议室不变");
        Add("QQ", "QQ", "aumid:QQ", title: "张三", body: "晚上一起吃饭吗？今晚七点在江边那家店");
        _settings.CapsuleAutoWidth = false;
        foreach (var width in new[] { 640, 560, 480, 400, 300, 240 })
        {
            _settings.CapsuleWidth = width;
            await Shot("summary-fixed-" + width);
        }
        // The devices' batteries beside them: both narrow together with the rings, each by a share of its whole width (MainWindow.ShrinkShares).
        _settings.CapsuleDevices = true;
        foreach (var width in new[] { 760, 680, 600, 520, 440, 360, 300 })
        {
            _settings.CapsuleWidth = width;
            await Shot("scroll-devices-" + width);
        }
        _settings.CapsuleDevices = false;
        _settings.CapsuleAutoWidth = true; _settings.CapsuleWidth = CollapsedLimits.CapsuleWidthDefault;
        // The indicator's unread dot (MainWindow.LineDot.cs).
        _settings.Style = CompactStyle.Line;
        await Shot("line-dot");
        foreach (var edge in new[] { ScreenEdge.Bottom, ScreenEdge.Left })
        {
            _settings.LineEdge = edge;
            await Shot("line-dot-" + edge.ToString().ToLowerInvariant());
        }
        _settings.LineEdge = ScreenEdge.Top;
        _settings.LineThickness = 8;
        await Shot("line-dot-8");
        _settings.LineThickness = CollapsedLimits.LineThicknessDefault;
        // Switched off (DeckSettings.NoticeLineDot), no dot with notices unread.
        _settings.NoticeLineDot = false;
        await Shot("line-dot-off");
        _settings.NoticeLineDot = true;
        Clear();
        await Shot("line-read");
        _settings.Style = CompactStyle.Capsule;

        // The agents.
        Session("claude", "Claude Code", "a", "working", 3);
        await Shot("agents-working");
        Session("claude", "Claude Code", "a", "approval", 3);
        await Shot("agents-approval");
        Clear(); Session("codex", "Codex", "b", "question", 1);
        await Shot("agents-question");
        Clear(); Session("codex", "Codex", "b", "done", 1);
        await Shot("agents-done");
        Clear(); Session("claude", "Claude Code", "a", "working", 2); Session("claude", "Claude Code", "c", "working", 5); Session("codex", "Codex", "b", "working", 1);
        await Shot("agents-tools");
        Session("claude", "Claude Code", "c", "approval", 5); Session("kimi", "Kimi Code", "d", "question", 4);
        await Shot("agents-waiting");
        Clear(); foreach (var id in new[] { "1", "2", "3", "4", "5" }) Session("claude", "Claude Code", id, "working", 1);
        await Shot("agents-five");
        Session("qoder", "Qoder", "q", "working", 1);
        Clear(); Session("qoder", "Qoder", "q", "working", 1);
        await Shot("agents-letter");

        // Both, apart and merged.
        Clear(); Session("claude", "Claude Code", "a", "approval", 2); Session("codex", "Codex", "b", "working", 1);
        Add("QQ", "QQ", "aumid:QQ"); Add("ali.dingtalk.release", "钉钉", "aumid:ali.dingtalk.release");
        await Shot("both-apart");
        _settings.NoticeAgentsMerged = true;
        await Shot("both-merged");
        _settings.NoticeAgentsMerged = false;

        // A capsule with a width of its own, narrowing.
        _settings.CapsuleAutoWidth = false;
        foreach (var width in new[] { 420, 300, 240, 190, 150 })
        {
            _settings.CapsuleWidth = width;
            await Shot("fixed-" + width);
        }
        _settings.NoticeAgentsMerged = true;
        foreach (var width in new[] { 300, 190 })
        {
            _settings.CapsuleWidth = width;
            await Shot("fixed-merged-" + width);
        }
        _settings.NoticeAgentsMerged = false; _settings.CapsuleAutoWidth = true; _settings.CapsuleWidth = CollapsedLimits.CapsuleWidthDefault;
        // The notch on a side edge: a column.
        _settings.Style = CompactStyle.Notch; _settings.NotchEdge = ScreenEdge.Left;
        await Shot("column");
        _settings.NotchEdge = ScreenEdge.Top;

        Clear();
        _settings.NotchNotices = false; _settings.CapsuleNotices = false; _settings.NoticeStripSummary = false;
        _settings.Occupied = occupied; _settings.Animations = animations; Refresh();
        Program.SetProperty(app, "Exiting", false);
        await Settle();
    }
}
