using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices page's two columns, for checking: an ordinary notice's two-line head (a QQ chat of several messages, a single
// message, one closed at its source), the list's share at its default, least and most, at the widest and the narrowest page, the
// line between the columns lit and dragged, and the list at the left. Then whether the wheel goes through to the panel where nothing scrolls, and stays
// with a column that scrolls: notice-columns-wheel.txt. No notice source is started.
internal sealed partial class Renderer
{
    private async Task NoticeColumnsScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        // The panel's own use of the wheel is off: a wheel that arrives at the window is then left unhandled.
        _settings.MouseWheel = MouseWheelAction.None;
        var centerType = Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!;
        var center = Activator.CreateInstance(centerType, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)centerType.GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        Notice Add(string id, string name, string title, string body, double minutesAgo, string? instance = null)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, InstanceKey = instance ?? "w:" + ++serial, Title = title, Body = body,
                Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime()).Notice!;

        void Render() => Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        async Task Shot(string name, double width = 760, double height = 300)
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            _deck.SetExpanded(true, true);
            Render();
            await Settle();
            await Save(name, 2);
        }

        SelectPage(DeckPage.Notices);
        Add("Outlook", "Outlook", Loc.T("十一月的发票已开具", "November's invoice is ready"), Loc.T("财务部：请查收附件", "Finance: see the attachment"), 80);
        Add("DingTalk", Loc.T("钉钉", "DingTalk"), Loc.T("王芳", "Wang Fang"), Loc.T("方案我看过了，没有问题", "The plan looks fine to me"), 40);
        for (int i = 0; i < 5; i++)
            Add("QQ", "QQ", Loc.T("易得AI", "Yide AI"), Loc.T($"第 {i + 1} 条：欢迎来到群聊，为了防止机器人和广告号混进群，请先在群里发送验证码完成验证。", $"Message {i + 1}: welcome to the group; send the code to verify."), 10 - i);
        await Shot("notice-columns-chat");
        await Shot("notice-columns-chat-narrow", 440);

        // The share at its least and most, at the widest and the narrowest page.
        foreach (var (share, label) in new[] { (NoticeColumns.MinShare, "least"), (NoticeColumns.MaxShare, "most") })
        {
            _settings.NoticeListShare = share;
            await Shot("notice-columns-" + label);
            await Shot("notice-columns-" + label + "-narrow", 440);
            await Shot("notice-columns-" + label + "-wide", 1200);
        }
        _settings.NoticeListShare = NoticeColumns.DefaultShare;

        // The list at the left (DeckSettings.NoticeListLeft): the default width, the narrowest page, and folded into its strip.
        _settings.NoticeListLeft = true;
        await Shot("notice-columns-left");
        await Shot("notice-columns-left-narrow", 440);
        _settings.NoticeListCollapsed = true;
        await Shot("notice-columns-left-folded");
        _settings.NoticeListCollapsed = false; _settings.NoticeListLeft = false;

        // The line lit under the pointer, and dragged.
        _settings.NoticesWidth = 760; Refresh(); Render(); await Settle();
        void Show(bool lit)
        {
            var divider = Program.Field(_deck, "_listDivider")!;
            var show = (Action<bool>)divider.GetType().GetField("Item2")!.GetValue(divider)!;
            show(lit);
        }
        Show(true); await Save("notice-columns-lit", 2);
        Program.SetField(_deck, "_listShareDrag", 50.0);
        var content = (Grid)Program.Field(_deck, "NoticesContent")!;
        content.ColumnDefinitions[0].Width = new GridLength(50, GridUnitType.Star);
        content.ColumnDefinitions[1].Width = new GridLength(50, GridUnitType.Star);
        Show(true); await Save("notice-columns-dragged", 2);
        Program.SetField(_deck, "_listShareDrag", null);

        // A single message, and one closed at its source.
        hub.Clear();
        var single = Add("WeChat", Loc.T("微信", "WeChat"), Loc.T("张三", "Zhang San"), Loc.T("明天上午十点开会", "Meeting at ten tomorrow"), 3, "w:closed");
        await Shot("notice-columns-single");
        hub.SourceRemoved(single.InstanceKey);
        await Shot("notice-columns-closed");

        // The wheel over each column: a short text and a short list let it through; a long text keeps it.
        var lines = new List<string>();
        bool Passes(string field)
        {
            var viewer = (ScrollViewer)Program.Field(_deck, field)!;
            var target = (UIElement)viewer.Content;
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.MouseWheelEvent };
            target.RaiseEvent(wheel);
            return !wheel.Handled;
        }
        void Check(string what, string field, bool expected)
        {
            bool passes = Passes(field);
            lines.Add($"{(passes == expected ? "ok " : "BAD")} {what}: {(passes ? "goes to the panel" : "kept")}");
        }
        Check("short text", "_focusScroll", true);
        Check("short list", "_pageScroll", true);
        hub.Clear();
        for (int i = 0; i < 30; i++) Add("App" + i, "App" + i, "Title " + i, "Body " + i, 60 - i);
        Add("QQ", "QQ", "Long", string.Join("\n", Enumerable.Range(1, 60).Select(i => "第 " + i + " 行")), 1);
        await Shot("notice-columns-long");
        Check("long text", "_focusScroll", false);
        Check("long list", "_pageScroll", false);
        File.WriteAllLines(Path.Combine(output, "notice-columns-wheel.txt"), lines);
        foreach (var line in lines) Console.WriteLine(line);
    }
}
