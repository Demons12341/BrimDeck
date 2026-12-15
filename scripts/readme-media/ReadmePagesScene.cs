using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace ReadmeMedia;

// The README's pictures of the weather, notices and planner pages, the collapsed row with the weather,
// and the quota notice on the island. ReadmeData fills the invented data these pages show, and the hero uses it too. Nothing is
// read from this PC: the weather is an invented snapshot, the planner's file lives in a folder of this run, and the notices and
// the agents' sessions are made from invented reports.
internal sealed partial class Renderer
{
    private string? _readmeFolder;

    // The invented data of the README's pages: the planner (in a folder of this run), and the notices of chats and mailboxes with
    // two coding agents' sessions among them.
    private async Task ReadmeData()
    {
        if (_readmeFolder is not null) return;
        _readmeFolder = Path.Combine(Path.GetTempPath(), "BrimDeck.ReadmePages." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_readmeFolder);

        var agenda = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null, [_readmeFolder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", agenda);
        for (int i = 0; i < 200 && Program.GetProperty(agenda, "ReadState") is null; i++) await Task.Delay(20);
        var book = (AgendaBook)Program.GetProperty(agenda, "Book")!;
        var now = new DateTime(2026, 11, 22, 14, 20, 0);
        Program.SetProperty(_deck, "AgendaClock", (Func<DateTime>)(() => now));
        FillAgenda(book, now);

        WeatherFiles.UseRoot(_readmeFolder);
        _settings.Weather.LocationChosen = true;
        _settings.WeatherCities = [new City(Loc.T("浦东新区 · 上海市 · 中国", "Brooklyn · Kings County · New York · United States"), 31.22, 121.54)];
        _settings.WeatherSelected = -1;
        var data = Type.GetType("BrimDeck.WeatherData, BrimDeck")!;
        data.GetProperty("Located", Program.Any)!.SetValue(null, true);
        data.GetProperty("LocatedByWindows", Program.Any)!.SetValue(null, true);

        _settings.NoticesPage = true; _settings.AgendaPage = true; _settings.WeatherPage = true;
        _settings.NoticesWidth = 760; _settings.NoticesHeight = 330;
        _settings.AgendaWidth = 760; _settings.AgendaHeight = 300;
        _settings.WeatherWidth = 760; _settings.WeatherHeight = 310;
        _settings.AgendaView = AgendaView.Events; _settings.AgendaBlocks = false;
        Type.GetType("BrimDeck.AgentHookPresence, BrimDeck")!.GetField("s_present", Program.Any)!.SetValue(null, true);

        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [center], null)!;
        Program.SetProperty(app, "Agents", agents);
        var sessions = (AgentSessions)agents.GetType().GetField("_sessions", Program.Any)!.GetValue(agents)!;
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        Program.SetField(_deck, "_sessionsSubscribed", false);
        Program.SetField(_deck, "_noticesSubscribed", false);
        _agentSessions = sessions; _noticeHub = hub; _noticeCenter = center;
        // Codex as its desktop application shows it on the dark panel: the app's white mark on a clear ground, read from its package
        // (BrimDeck itself shows the built-in mark on its white plate, which light themes need).
        var icons = (Dictionary<string, Func<string[]>>)Type.GetType("BrimDeck.AgentIcons, BrimDeck")!.GetField("s_sources", Program.Any)!.GetValue(null)!;
        icons["codex"] = () => [.. AgentApps.Ids("codex").Select(id => "aumid:" + id), "brand:agent-codex"];
        var noticeIcons = center.GetType().GetProperty("Icons", Program.Any)!.GetValue(center)!;
        var logoField = noticeIcons.GetType().GetFields(Program.Any).First(field => field.FieldType == typeof(Func<string, Task<byte[]?>>));
        var windowsLogo = (Func<string, Task<byte[]?>>)logoField.GetValue(noticeIcons)!;
        logoField.SetValue(noticeIcons, (Func<string, Task<byte[]?>>)(id => AgentApps.Ids("codex").Contains(id) ? Task.FromResult(CodexMark()) : windowsLogo(id)));
        var at = DateTimeOffset.UtcNow;
        int serial = 0;
        NoticeOutcome Notice(NoticeInput input, double minutesAgo)
            => hub.Receive(input with { InstanceKey = input.AppKey + ":" + ++serial, CreatedAt = at.AddMinutes(-minutesAgo) }, at.AddMinutes(-minutesAgo));
        // A coding tool's notice from its hook, under the session's key, so the page shows it with the tool's name and icon.
        void AgentNotice(string harness, string name, string key, string title, string body, string project, NoticeCategory category, double minutesAgo)
            => Notice(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = NoticeKeys.Cli(null, name), AppName = name, InstanceKey = "", ReplaceKey = key, IconRef = "agent:" + harness,
                Title = title, Body = body, Context = project, Category = category }, minutesAgo);
        // An application's notice with its built-in icon (AppBrandIcons: "brand:qq" and the like), as BrimDeck shows these apps.
        void Windows(string id, string name, string icon, string title, string body, double minutesAgo)
            => Notice(new NoticeInput { Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, IconRef = icon,
                InstanceKey = "", Title = title, Body = body, Capabilities = NoticeCapabilities.OpenApp }, minutesAgo);
        // A new message of a connected mailbox, made as MailNotices.Notice makes one: the sender as the title, the subject and the
        // start of the text as the body, under the service's name and icon.
        void Mail(string providerId, string address, string from, string subject, string preview, double minutesAgo)
        {
            var provider = MailProviders.Find(providerId);
            Notice(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("mail:" + providerId), AppName = MailProviders.SourceName(provider, address), Context = address,
                IconRef = MailProviders.IconRef(provider), InstanceKey = "", Title = from, Body = subject + "\n" + preview, Timing = new NoticeTiming { Kind = NoticeTimeKind.Mail } }, minutesAgo);
        }

        // The page lists, newest first: a mail from Outlook (its own Windows notification), the product team's chat, two coding tools'
        // notices, the family chat; Gmail and the testing group below. The collapsed row shows the unread ones' applications, newest right.
        Windows(Testing.Id, Testing.Name, Testing.Icon, Loc.T("测试群", "Testing"), Loc.T("小周：安装包已经上传", "Zhou: the installer is uploaded"), 20);
        Mail(MailProviders.Gmail, "lin.design@gmail.com", Loc.T("小林", "Lin"), Loc.T("1.4.0 发布清单", "1.4.0 release checklist"), Loc.T("截图已经更新，请再看一遍。", "The screenshots are updated; please have another look."), 14);
        Windows(Team.Id, Team.Name, Team.Icon, Loc.T("产品群", "Product team"), Loc.T("小林：设计稿我放到共享盘了", "Lin: the design is on the shared drive"), 22);
        Windows(Family.Id, Family.Name, Family.Icon, Loc.T("妈妈", "Mom"), Loc.T("周末回家吃饭吗？", "Coming home for dinner this weekend?"), 9);
        // The coding tools' own notices, as their hooks send them (NoticeCenter.PostAgentPrompt and the finished turn): the moment as the
        // title and what was asked or done as the words, the project under them.
        AgentNotice("codex", "Codex", AgentKeys.Start("codex", "r1"), Loc.T("开始处理指令", "Working on a prompt"),
            Loc.T("登录页在窄屏上按钮被挤出屏幕，查明原因并修复", "The sign-in page pushes its button off narrow screens; find out why and fix it"), "shop-web", NoticeCategory.Info, 7);
        Windows(Team.Id, Team.Name, Team.Icon, Loc.T("产品群", "Product team"), Loc.T("小周：今天的版本几点发？", "Zhou: when does today's build go out?"), 6);
        AgentNotice("claude", "Claude Code", BrimDeck.Protocol.AgentKeysWire.Done("claude", "c"), Loc.T("已完成", "Done"),
            Loc.T("设置页各分组的间距已统一为 12 像素，浅色与深色主题都已核对，测试全部通过。", "The settings groups are now 12 pixels apart in both themes; all tests pass."), "admin-console", NoticeCategory.Success, 5);
        Windows(Team.Id, Team.Name, Team.Icon, Loc.T("产品群", "Product team"), Loc.T("阿杰：下午四点，测试刚通过", "Jie: at four, the tests just passed"), 2);
        Windows(OutlookId, "Outlook", "aumid:" + OutlookId, Loc.T("王敏", "Min Wang"),
            Loc.T("周会改到周四下午三点\n大家好，本周例会改到周四下午三点，会议室换到 5 楼 502。\n请提前看一下上周的待办，会上逐项确认进度。",
                "Weekly meeting moved to Thursday at 3:00 PM\nHi all, this week's meeting is now on Thursday at 3:00 PM, in room 502 on the 5th floor.\nPlease look over last week's to-dos first; we will go through each one."), 1);
    }

    // The Codex desktop application's white mark on a clear ground (its 256-pixel unplated logo); null without the application.
    private static byte[]? CodexMark()
    {
        var package = new Windows.Management.Deployment.PackageManager().FindPackagesForUser("", "OpenAI.Codex_2p2nqsd0c76g0").FirstOrDefault();
        string? file = package is null ? null : Path.Combine(package.InstalledLocation.Path, "assets", "Square44x44Logo.targetsize-256_altform-unplated.png");
        return file is not null && File.Exists(file) ? File.ReadAllBytes(file) : null;
    }

    // The new Outlook for Windows, which sends each new mail as a Windows notification: the sender, the subject and the start of the mail.
    private const string OutlookId = "Microsoft.OutlookForWindows_8wekyb3d8bbwe!Microsoft.OutlookforWindows";

    // The chat applications of the pictures, as readers of each language use them: QQ for the work groups and WeChat for the family
    // in Chinese, with Feishu's testing group; Microsoft Teams for both work groups and Telegram for the family in English. Teams
    // and Telegram show their Start menu icons, as BrimDeck does for their Windows notifications.
    private (string Id, string Name, string Icon) Team => _english ? ("MSTeams_8wekyb3d8bbwe!MSTeams", "Microsoft Teams", "aumid:MSTeams_8wekyb3d8bbwe!MSTeams") : ("QQ", "QQ", "aumid:QQ");
    private (string Id, string Name, string Icon) Testing => _english ? Team : ("com.electron.Feishu", "飞书", "brand:feishu");
    private (string Id, string Name, string Icon) Family => _english ? ("Telegram.TelegramDesktop", "Telegram", "aumid:Telegram.TelegramDesktop") : ("Tencent.WeChat", "微信", "brand:wechat");

    private AgentSessions? _agentSessions;
    private NoticeHub? _noticeHub;
    private object? _noticeCenter;

    private void Report(string harness, string name, string id, string state, double minutesAgo, string? title = null, string? body = null, string project = "my-app")
        => _agentSessions!.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = harness, AppName = name, Session = id, State = state, Context = project, Title = title, Body = body },
            DateTimeOffset.UtcNow.AddMinutes(-minutesAgo));

    // The weather the collapsed row shows: cloudy, 12 °C.
    private static object ReadmeReading()
        => Activator.CreateInstance(Type.GetType("BrimDeck.WeatherLive+Reading, BrimDeck")!,
            [Loc.T("五常街道 · 余杭区 · 杭州市", "Mission · San Francisco · California"), 12.0, (double?)11.0, (int?)2, true, DateTimeOffset.UtcNow])!;

    // The weather view shows the invented rain at the fixed time; it is frozen so nothing is fetched.
    private void PresentWeather()
    {
        if (Program.Field(_deck, "_weatherView") is not { } view) return;
        Program.SetProperty(view, "Frozen", true);
        Program.SetProperty(view, "Clock", (Func<DateTimeOffset>)(() => WeatherNow));
        Program.SetField(view, "_hourShift", int.MinValue); Program.SetField(view, "_warning", null);
        _settings.Weather.Pane = WeatherPane.Hours;
        Program.Call(view, "Present", [typeof(WeatherSnapshot), typeof(bool), typeof(bool), typeof(string)], Rain(), false, false, null);
    }

    // The notices page with the newest notice in its focus (Outlook's mail).
    private void FocusNewest()
    {
        Program.SetField(_deck, "_noticeFamily", NoticeFamily.All);
        Program.SetField(_deck, "_noticeFocus", _noticeHub!.Notices.FirstOrDefault()?.Id);
        Program.SetField(_deck, "_turnsOf", null);
        Program.SetField(_deck, "_turnShown", 0);
        Program.Call(_deck, "RenderNotices", [typeof(bool)], false);
    }

    private async Task ReadmePages()
    {
        const double scale = ReadmeScale;
        bool animations = _settings.Animations;
        _settings.Animations = false;
        Program.SetProperty(app, "Exiting", true);
        await ReadmeData();

        SelectPage(DeckPage.Weather); Refresh();
        _deck.SetExpanded(true, true);
        await Settle();
        PresentWeather();
        await Save("weather", scale);

        SelectPage(DeckPage.Notices); Refresh();
        await Settle();
        FocusNewest();
        // The Start menu icons (Teams, Telegram) arrive a moment later and redraw their rows.
        await Settle(); await Task.Delay(800); await Settle();
        await Save("notices", scale);

        SelectPage(DeckPage.Agenda); Refresh();
        await Settle();
        await Save("planner", scale);

        // The collapsed row with each of its other parts beside the quota rings, one picture each: the coding agents (one waiting
        // for an approval, two working) with the unread notices' applications; the event under way today; the weather.
        // The agents reported here end after the pictures, so the hero's notices page lists only those of ReadmeData.
        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        var saved = (_settings.NotchMusic, _settings.NotchWeather, _settings.NotchAgenda, _settings.NotchNotices, _settings.NotchClock, _settings.NotchAutoWidth, _settings.NotchEqualizer);
        _settings.Style = CompactStyle.Notch; _settings.NotchAutoWidth = true;
        _settings.NotchMusic = false; _settings.NotchEqualizer = false; _settings.NotchClock = false;
        Report("claude", "Claude Code", "a", "approval", 1, Loc.T("请求运行命令", "Wants to run a command"));
        Report("opencode", "OpenCode", "w", "working", 4, Loc.T("整理更新说明", "Write the release notes"));
        Report("codex", "Codex", "r1", "working", 7, Loc.T("修复登录页的窄屏布局", "Fix the sign-in page on narrow screens"), project: "shop-web");
        // The unread notices the row shows: two mailboxes, the family chat and the testing group (the others read for the pictures).
        string[] unread = [NoticeKeys.Windows(Testing.Id), NoticeKeys.Internal("mail:" + MailProviders.Gmail), NoticeKeys.Windows(Family.Id), NoticeKeys.Windows(OutlookId)];
        var wasViewed = _noticeHub!.Notices.ToDictionary(notice => notice, notice => notice.Viewed);
        foreach (var notice in _noticeHub.Notices) notice.Viewed = !unread.Contains(notice.AppKey) || notice.Title == Loc.T("产品群", "Product team");
        _settings.AgendaStripMode = AgendaStripMode.Auto;
        Program.SetProperty(_deck, "ReadingShown", ReadmeReading());
        foreach (var (name, notices, agenda, weather) in new[] { ("compact-notices", true, false, false), ("compact-agenda", false, true, false), ("compact-weather", false, false, true) })
        {
            _settings.NotchNotices = notices; _settings.NotchAgenda = agenda; _settings.NotchWeather = weather;
            Refresh(); await Settle(); await Task.Delay(400); Refresh(); await Settle();
            await Save(name, scale);
        }
        Program.SetProperty(_deck, "ReadingShown", null);
        Report("claude", "Claude Code", "a", "ended", 0); Report("opencode", "OpenCode", "w", "ended", 0); Report("codex", "Codex", "r1", "ended", 0);
        foreach (var (notice, viewed) in wasViewed) notice.Viewed = viewed;
        (_settings.NotchMusic, _settings.NotchWeather, _settings.NotchAgenda, _settings.NotchNotices, _settings.NotchClock, _settings.NotchAutoWidth, _settings.NotchEqualizer) = saved;
        Refresh(); await Settle();

        await QuotaAlertStill(scale);
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = animations;
    }

    // The quota notice on the notch, wide enough for its whole line: the island as it is, with the notice drawn over it.
    private async Task QuotaAlertStill(double scale)
    {
        var center = Program.GetProperty(app, "Notices");
        var type = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        var claude = _settings.Apps[0];
        var island = (FrameworkElement)_deck.FindName("Island")!;
        bool auto = _settings.NotchAutoWidth; double width = _settings.NotchWidth;
        _settings.Style = CompactStyle.Notch; _settings.NotchAutoWidth = false; _settings.NotchWidth = 330;
        Refresh();
        await Settle();
        Equalizer(1.3);
        var under = Capture(scale);
        _stage.UpdateLayout();
        var box = island.TransformToAncestor(_stage).TransformBounds(new Rect(0, 0, island.ActualWidth, island.ActualHeight));
        var window = (Window)Activator.CreateInstance(type, Program.Any, null, [_deck, app], null)!;
        var notice = new Notice
        {
            Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("usage"), AppName = Loc.T("AI 用量", "AI usage"), Category = NoticeCategory.Warning,
            IconRef = "quota:" + claude.InstanceId.ToString("N") + ":91", Title = claude.Name, Body = Loc.T("5 小时 已用 91% · 16:43 重置", "5-hour 91% used · resets 16:43"),
            ReceivedAt = _now, CreatedAt = _now
        };
        var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = NoticeLevel.Plain, Duration = TimeSpan.FromSeconds(6),
            Style = _settings.NoticeStyles.For(NoticeLevel.Plain) };
        Program.SetField(window, "_item", item);
        Program.Call(window, "Layout", []); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
        (Program.Field(window, "_scrollStop") as Action)?.Invoke();
        var stage = (FrameworkElement)window.Content;
        var size = new Size(window.Width, window.Height);
        var at = (Rect)Program.Field(window, "_island")!;
        // The notice's labels draw their text for the scale of the picture, not for the screen's (UseScale).
        VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
        stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
        RefreshLabels.Invoke(null, [stage, 0d]);
        var over = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        over.Render(stage); over.Freeze();
        var both = new DrawingVisual();
        using (var context = both.RenderOpen())
        {
            context.PushClip(new RectangleGeometry(new Rect(size)));
            context.DrawImage(under, new Rect(at.X - box.X, at.Y - box.Y, under.PixelWidth / scale, under.PixelHeight / scale));
            context.DrawImage(over, new Rect(size));
            context.Pop();
        }
        var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(both); picture.Freeze();
        Write(picture, Path.Combine(output, "compact-alert.png"));
        Console.WriteLine("compact-alert");
        Program.SetField(window, "_item", null);
        window.Close();
        _settings.NotchAutoWidth = auto; _settings.NotchWidth = width;
        Refresh();
        await Settle();
    }
}
