using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using BrimDeck.Core.Agents;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices list unfolded and folded into its strip of icons (DeckSettings.NoticeListCollapsed), each with the focus's glow as
// it is drawn now and as it was drawn before it was held to the unfolded column's width (glow-stretched), in the dark, light and
// pixel themes; for checking.
internal sealed partial class Renderer
{
    private async Task NoticeFoldScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var centerType = Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!;
        var center = Activator.CreateInstance(centerType, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)centerType.GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Add(string id, string name, string title, string body, double minutesAgo)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, InstanceKey = "w:" + ++serial, Title = title, Body = body,
                Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        for (int i = 0; i < 8; i++)
            Add("App" + i, "App " + i, "标题 " + i + " 数据工程平台变更通知群", "朱睿: [图文] 第 " + i + " 条消息", 5 + i * 7);
        Add("DingTalk", "钉钉", "王芳", "方案我看过了，没有问题", 1);
        SelectPage(DeckPage.Notices);
        _settings.NoticesWidth = 760; _settings.NoticesHeight = 350;
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        string wasTheme = _settings.PanelTheme;
        foreach (string theme in new[] { PanelThemes.Dark, PanelThemes.Light, PanelThemes.PixelBlocks })
        foreach (bool folded in new[] { false, true })
        {
            _settings.PanelTheme = theme; look.Invoke(null, [_settings, false, false]);
            _settings.NoticeListCollapsed = folded;
            Refresh();
            _deck.SetExpanded(true, true);
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            string name = (folded ? "notice-fold-folded" : "notice-fold-unfolded") + "-" + theme;
            await Save(name, 2);
            if (theme != PanelThemes.Dark) continue;
            // The glow as it was: stretched across the whole column.
            var glowField = Program.Field(_deck, "_focusGlow");
            if (glowField is null) continue;
            var glow = (Border)glowField.GetType().GetField("Item1")!.GetValue(glowField)!;
            glow.Width = double.NaN; glow.HorizontalAlignment = HorizontalAlignment.Stretch;
            await Settle();
            await Save(name + "-glow-stretched", 2);
        }
        _settings.PanelTheme = PanelThemes.Dark; look.Invoke(null, [_settings, false, false]);
        _settings.NoticeListCollapsed = false;
        Refresh();
        UseScale(1);
        await FoldFrames(hub);
        await Settle();
        var failures = new List<string>();
        void Check(bool good, string what)
        {
            Console.WriteLine((good ? "PASS " : "FAIL ") + what);
            if (!good) failures.Add(what);
        }
        ScrollViewer List() => (ScrollViewer)Program.Field(_deck, "_pageScroll")!;
        (Action<double> Draw, Action Finish) Begin()
        {
            _settings.Animations = true;
            return ((Action<double>, Action))Program.Call(_deck, "BeginListMove", [])!;
        }
        _settings.NoticeListCollapsed = false;
        Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        await Settle();
        var move = Begin();
        move.Draw(70);
        var host = (Grid)((FrameworkElement)Program.Field(_deck, "_listReveal")!).Parent;
        var rail = (Grid)host.Children[0];
        var copies = rail.Children.OfType<TextBlock>().Concat(rail.Children.OfType<StackPanel>().Single().Children.OfType<TextBlock>()).ToList();
        Check(string.IsNullOrEmpty(AutomationProperties.GetName(rail)) && copies.Count == 3 && copies.All(t =>
            string.IsNullOrEmpty(AutomationProperties.GetName(t)) && UIElementAutomationPeer.CreatePeerForElement(t)?.IsControlElement() != true),
            "10 temporary header copies excluded from control view");
        Program.Call(_deck, "PickNotice", [typeof(Notice)], hub.Notices[2]);
        move.Draw(160);
        Check(Program.Field(_deck, "_listMoving") is false && List().VerticalScrollBarVisibility == ScrollBarVisibility.Hidden,
            "9 pick finishes fold before row replacement");
        move.Finish();

        foreach (bool folded in new[] { false, true })
        {
            _settings.Animations = false;
            _settings.NoticeListCollapsed = !folded;
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            move = Begin();
            move.Draw(80);
            _deck.SetExpanded(false, true);
            move.Finish();
            Add("More", "More", "Arrival " + folded, "new", 0);
            _settings.Animations = false;
            _deck.SetExpanded(true, true);
            await Settle();
            Check(_settings.NoticeListCollapsed == folded && List().VerticalScrollBarVisibility == (folded ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto)
                && NoticeElements().All(r => (r.Width == 40) == folded), $"3 close during move restores compact={folded}");
        }

        _settings.NoticeListCollapsed = false;
        Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        var session = new AgentSession("claude", "Claude", "one", AgentState.Working, "Project", "", "", _now, _now);
        void Summary(params AgentSession[] items) => Program.Call(_deck, "RefreshSessionSummary", [typeof(ICollection<AgentSession>)], (object)items);
        Summary(session);
        Summary(session with { State = AgentState.Done });
        await Settle();
        var current = ((DockPanel)List().Parent).Children.OfType<WrapPanel>().Single();
        move = Begin();
        move.Draw(60);
        bool fades = current.Opacity is > 0 and < 1 && current.OpacityMask != null;
        Summary();
        var reveal = Program.Field(_deck, "_listReveal")!;
        Check(fades && reveal.GetType().GetProperty("Summary")!.GetValue(reveal) == null, "13 replaced session summary fades and clears");
        move.Finish();
        _settings.Animations = false;
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(", ", failures));
        _settings.NoticeListCollapsed = false;
        _settings.PanelTheme = wasTheme; look.Invoke(null, [_settings, false, false]); Refresh();
    }

    private async Task FoldFrames(NoticeHub hub)
    {
        var island = (FrameworkElement)Program.Field(_deck, "Island")!;
        var clock = (TextBlock)Program.Field(_deck, "ClockLabel")!;
        string time = clock.Text;
        async Task Frame(string name)
        {
            clock.Text = time;
            // BrowserLabel rechecks the glyph backdrop after layout has rested.
            await Settle(); await Settle();
            var image = Capture(1);
            var at = island.TranslatePoint(new Point(), _stage);
            var rect = new Int32Rect((int)Math.Round(at.X), (int)Math.Round(at.Y), 760, 350);
            Write(new CroppedBitmap(image, rect), Path.Combine(output, $"notice-fold-motion-{name}.png"));
            Console.WriteLine(name);
        }
        async Task Move(string name, params int[] times)
        {
            _settings.Animations = true;
            var (draw, finish) = ((Action<double>, Action))Program.Call(_deck, "BeginListMove", [])!;
            foreach (int ms in times)
            {
                draw(ms);
                await Frame($"{name}-{ms}");
            }
            finish();
            _settings.Animations = false;
            await Settle();
        }

        void Build() => Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        Build();
        await Frame("unfolded");
        await Move("fold", 0, 40, 80, 120, 180, 240);
        Build();
        await Frame("folded");
        await Move("unfold", 0, 40, 100, 160, 240);
        Program.SetField(_deck, "_noticeFocus", hub.Notices.First(n => n.Body.Contains("消息")).Id);
        Program.SetField(_deck, "_noticeSearching", true);
        Program.SetField(_deck, "_noticeQuery", "消息");
        Build();
        ((TextBox)Program.Field(_deck, "_noticeSearchBox")!).Text = "消息";
        await Settle();
        await Move("search", 0, 40, 100, 160, 240);
        Program.SetField(_deck, "_noticeFocus", null);
        Program.SetField(_deck, "_noticeSearching", false);
        Program.SetField(_deck, "_noticeQuery", "");
        ((TextBox)Program.Field(_deck, "_noticeSearchBox")!).Text = "";
    }
}
