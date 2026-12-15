using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace ReadmeMedia;

// The menu of a row of the notices list, for checking: a chat's conversation (open, copy, mark unread, its source's switches,
// delete), an application with a long name, unread, received no more and kept off the island, a mailbox's mail, a notice of
// BrimDeck's own, a session, and the English words. Then the page with a conversation marked unread in the focus, and the head's
// count saying what changed at the narrowest list. No notice source is started.
internal sealed partial class Renderer
{
    private async Task NoticeRowMenuScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var centerType = Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!;
        NoticeHub hub = null!;
        var now = DateTimeOffset.UtcNow;
        int serial = 0;
        var mailbox = new MailAccount { Provider = "qq", Address = "someone@qq.com" };
        _settings.MailAccounts.Add(mailbox);
        Notice qq = null!, tracker = null!, mail = null!, weather = null!;

        void Fill()
        {
            var center = Activator.CreateInstance(centerType, Program.Any, null, [app], null)!;
            Program.SetProperty(app, "Notices", center);
            var agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [center], null)!;
            Program.SetProperty(app, "Agents", agents);
            var sessions = (BrimDeck.Core.Agents.AgentSessions)agents.GetType().GetField("_sessions", Program.Any)!.GetValue(agents)!;
            hub = (NoticeHub)centerType.GetProperty("Hub", Program.Any)!.GetValue(center)!;
            Program.SetField(_deck, "_sessionsSubscribed", false);
            Program.SetField(_deck, "_noticesSubscribed", false);
            Notice Add(NoticeInput input, double minutesAgo)
                => hub.Receive(input with { InstanceKey = input.AppKey + ":" + ++serial, CreatedAt = now.AddMinutes(-minutesAgo) }, now.AddMinutes(-minutesAgo)).Notice!;
            NoticeInput Windows(string id, string name, string title, string body)
                => new() { Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, InstanceKey = "", Title = title, Body = body, Capabilities = NoticeCapabilities.OpenApp };
            sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "d1", State = "working", Context = "BrimDeck",
                Title = Loc.T("通知页列表加入右键菜单", "A menu for the rows of the notices list") }, now.AddMinutes(-20));
            sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "d1", State = "done", Context = "BrimDeck",
                Body = Loc.T("已完成。", "Done.") }, now.AddMinutes(-9));
            weather = Add(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("weather"), AppName = Loc.T("天气", "Weather"), InstanceKey = "",
                Title = Loc.T("暴雨蓝色预警", "Rainstorm warning"), Body = Loc.T("未来 6 小时内可能出现暴雨", "Heavy rain is likely within 6 hours") }, 40);
            mail = Add(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = mailbox.AppKey, AppName = "someone@qq.com", InstanceKey = "",
                Title = Loc.T("十一月的发票已开具", "November's invoice is ready"), Body = Loc.T("财务部：请查收附件", "Finance: see the attachment") }, 30);
            tracker = Add(Windows("Contoso.ProjectTracker.Desktop", "Contoso Project Tracker Desktop", Loc.T("任务已分配给你", "A task was assigned to you"),
                Loc.T("明天下午三点前完成首页改版的评审", "Review the home page redesign by 3 pm tomorrow")), 14);
            Add(Windows("QQ", "QQ", "claude交流1群", Loc.T("我根代充：日本的账号", "Gen: the Japanese account")), 19);
            Add(Windows("QQ", "QQ", "claude交流1群", Loc.T("mcdd：老感觉人长歪了", "mcdd: something looks off")), 12);
            Add(Windows("Wide.Chinese.Name", "国家政务服务平台统一身份认证客户端", Loc.T("登录提醒", "Sign-in"), Loc.T("你的账号在新设备上登录", "Your account signed in on a new device")), 16);
            qq = Add(Windows("QQ", "QQ", "claude交流1群", Loc.T("定仙游：[图片]", "Dingxian: [picture]")), 0.5);
            hub.MarkViewed(hub.Notices.Where(n => n.AppKey != tracker.AppKey).Select(n => n.Id).ToList());
        }

        void Set(string field, object? value) => Program.SetField(_deck, field, value);
        void Render() => Program.Call(_deck, "RenderNotices", [typeof(bool)], false);
        async Task Shot(string name, double width = 760, double height = 300)
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            _deck.SetExpanded(true, true);
            Render();
            await Settle();
            await Save(name, 2);
        }
        // The row's menu as it would open now: its rows in a frame of the pop-up's colors (a menu draws only in its pop-up).
        async Task Menu(string name, Notice notice)
        {
            Render();
            var menu = (ContextMenu)Program.Call(_deck, "RowMenu", [typeof(Notice)], notice)!;
            var items = menu.Items.OfType<FrameworkElement>().ToList();
            menu.Items.Clear();
            var rows = new StackPanel { MinWidth = 152 - 10, HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var item in items) rows.Children.Add(item);
            var look = Program.GetProperty(_deck, "Look")!;
            Brush Brush(string key) => new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)Program.Call(look, "Hex", [typeof(string)], key)!));
            var frame = new Border { Child = rows, Background = Brush("popup"), BorderBrush = Brush("popupBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(4) };
            TextElement.SetFontFamily(frame, new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI")); TextElement.SetFontSize(frame, 12);
            var host = new Border { Child = frame, Background = Brush("surface"), Padding = new Thickness(12), UseLayoutRounding = true };
            host.Resources.MergedDictionaries.Add(_deck.Resources);
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
            await Settle();
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
            const double scale = 2;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(host); bitmap.Freeze();
            Write(bitmap, System.IO.Path.Combine(output, name + ".png"));
            Console.WriteLine(name + " (" + items.Count + " items, " + host.ActualWidth + " wide)");
        }

        Fill();
        SelectPage(DeckPage.Notices);
        Set("_noticeFamily", NoticeFamily.All);
        Set("_noticeFocus", qq.Id);
        await Shot("notice-row-760");
        await Menu("notice-row-menu-qq", qq);
        await Menu("notice-row-menu-tracker", tracker);
        await Menu("notice-row-menu-wide-chinese", hub.Notices.First(n => n.AppKey == NoticeKeys.Windows("Wide.Chinese.Name")));
        await Menu("notice-row-menu-mail", mail);
        await Menu("notice-row-menu-weather", weather);
        var session = Program.Field(_deck, "_pageRows") is System.Collections.IList rows
            ? rows.Cast<object>().Select(row => (Notice)row.GetType().GetField("Item1")!.GetValue(row)!).FirstOrDefault(n => n.ReplaceKey?.StartsWith("agent-session:", StringComparison.Ordinal) == true)
            : null;
        if (session is not null) await Menu("notice-row-menu-session", session);
        else Console.WriteLine("notice-row-menu-session: no session row");

        // Received no more, and kept off the island.
        NoticeSourceRules.SetReceives(_settings, tracker.AppKey, tracker.AppName, false);
        NoticeSourceRules.SetOnIsland(_settings, qq.AppKey, "QQ", false);
        NoticeSourceRules.SetOnIsland(_settings, mailbox.AppKey, mailbox.Address, false);
        await Menu("notice-row-menu-tracker-off", tracker);
        await Menu("notice-row-menu-qq-off-island", qq);
        await Menu("notice-row-menu-mail-off-island", mail);
        NoticeSourceRules.SetReceives(_settings, tracker.AppKey, tracker.AppName, true);
        NoticeSourceRules.SetOnIsland(_settings, qq.AppKey, "QQ", true);
        NoticeSourceRules.SetOnIsland(_settings, mailbox.AppKey, mailbox.Address, true);

        // The conversation in the focus marked unread: its row has its dot, and the focus does not read it again.
        Program.Call(_deck, "MarkRowUnread", [typeof(Notice)], qq);
        await Shot("notice-row-760-unread");
        Render();
        Console.WriteLine("kept unread after a render: " + (!hub.Find(qq.Id)!.Viewed));
        // What the head's count says after a change, at the narrowest list, with the longest name.
        Set("_noticeSyncSaid", Loc.T("已停止接收“国家政务服务平台统…”的通知", "Stopped receiving Contoso Project Tracker…"));
        await Shot("notice-row-440-said", 440);
        Set("_noticeSyncSaid", null);

        string language = Loc.Language;
        Loc.Use(Loc.English);
        Fill();
        Set("_noticeFocus", qq.Id);
        await Menu("notice-row-menu-qq-en", qq);
        await Menu("notice-row-menu-tracker-en", tracker);
        await Menu("notice-row-menu-mail-en", mail);
        Loc.Use(language);

        _settings.MailAccounts.Remove(mailbox);
        _deck.SetExpanded(false, true);
        SelectPage(DeckPage.Usage);
        _settings.Animations = true;
    }
}
