using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The tools of the notices list's head, for checking: "未读", all read and the more button at the widest and the narrowest list,
// "未读" on, paused (the count under the title), a search, nothing unread, the count after a clearing, "Agent", the English words,
// and the more button's menu as it opens in each case. Then "未读" laid out in the head and drawn at each display scale, its fill
// and its letters measured: notice-head-ink.txt. No notice source is started.
internal sealed partial class Renderer
{
    private async Task NoticeHeadScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var centerType = Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!;
        object center = null!;
        NoticeHub hub = null!;

        void Fill()
        {
            center = Activator.CreateInstance(centerType, Program.Any, null, [app], null)!;
            Program.SetProperty(app, "Notices", center);
            hub = (NoticeHub)centerType.GetProperty("Hub", Program.Any)!.GetValue(center)!;
            int serial = 0;
            Notice Add(string id, string name, string title, string body, double minutesAgo, NoticeTiming? timing = null, bool awaited = false)
                => hub.Receive(new NoticeInput
                {
                    Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, InstanceKey = "w:" + ++serial, Title = title, Body = body,
                    Timing = timing, Awaited = awaited, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
                }, _now.AddMinutes(-minutesAgo).ToUniversalTime()).Notice!;
            var read = new List<string>
            {
                Add("Microsoft.Office.OUTLOOK.EXE.16", "Outlook", Loc.T("十一月的发票已开具", "November's invoice is ready"), Loc.T("财务部：请查收附件", "Finance: see the attachment"), 80).Id,
                Add("Forum.App", Loc.T("论坛", "Forum"), Loc.T("“开发调优”中有新话题", "A new topic in “Tuning”"), "", 60).Id
            };
            Add("Calendar", Loc.T("日历", "Calendar"), Loc.T("产品评审", "Product review"), Loc.T("今天 15:00 开始", "Starts at 15:00 today"), 30,
                new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = _now.AddHours(3).ToUniversalTime(), RemindAt = _now.AddHours(3).ToUniversalTime(), Native = true });
            Add("QQ", "QQ", Loc.T("设计评审群", "Design review"), Loc.T("小林：评审改到下午三点", "Lin: the review moves to three"), 12);
            Add("DingTalk", Loc.T("钉钉", "DingTalk"), Loc.T("王芳", "Wang Fang"), Loc.T("方案我看过了，没有问题", "The plan looks fine to me"), 5);
            hub.MarkViewed(read);
        }

        void Set(string field, object? value) => Program.SetField(_deck, field, value);
        void Render() => Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        void Search(string? query)
        {
            if (query is null) { Program.Call(_deck, "ResetNoticeSearch", []); Render(); return; }
            if (!(bool)Program.Field(_deck, "_noticeSearching")!) Program.Call(_deck, "NoticeSearch_Click", [typeof(object), typeof(RoutedEventArgs)], null, null);
            ((TextBox)Program.GetProperty(_deck, "NoticeSearchBox")!).Text = query;
            Set("_noticeQuery", query);
            Render();
        }
        async Task Shot(string name, double width = 760, double height = 300)
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            _deck.SetExpanded(true, true);
            Render();
            await Settle();
            await Save(name, 2);
        }
        // The more button's menu as it would open now: its rows in a frame of the pop-up's colors (a menu draws only in its pop-up).
        async Task Menu(string name, bool sessions)
        {
            var menu = (ContextMenu)Program.Call(_deck, "HeadMenu", [centerType, typeof(bool)], center, sessions)!;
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
            Console.WriteLine(name);
        }

        Fill();
        SelectPage(DeckPage.Notices);
        Set("_noticeFamily", NoticeFamily.All);
        await Shot("notice-head-760");
        await Menu("notice-head-menu", false);
        await Shot("notice-head-440", 440);
        Set("_noticeUnread", true);
        await Shot("notice-head-440-unread", 440);
        Set("_noticeUnread", false);
        centerType.GetMethod("Pause")!.Invoke(center, [TimeSpan.FromHours(1)]);
        await Shot("notice-head-440-paused", 440);
        await Menu("notice-head-menu-paused", false);
        centerType.GetMethod("Pause")!.Invoke(center, [null]);
        Search(Loc.T("评审", "review"));
        await Shot("notice-head-440-search", 440);
        await Menu("notice-head-menu-search", false);
        Search(null);
        // "Agent" is offered while agent hooks are installed.
        var presence = Type.GetType("BrimDeck.AgentHookPresence, BrimDeck")!.GetField("s_present", Program.Any)!;
        presence.SetValue(null, true);
        Set("_noticeFamily", NoticeFamily.Agents);
        await Shot("notice-head-agents", 520);
        await Menu("notice-head-menu-agents", true);
        Set("_noticeFamily", NoticeFamily.All);
        presence.SetValue(null, false);
        Program.Call(_deck, "MarkScopeRead", [centerType], center);
        await Shot("notice-head-440-all-read", 440);
        Program.Call(_deck, "ClearScope", [centerType], center);
        await Shot("notice-head-440-cleared", 440);
        await Shot("notice-head-760-cleared");
        await Menu("notice-head-menu-cleared", false);

        string language = Loc.Language;
        Loc.Use(Loc.English);
        Set("_noticeSyncSaid", null);
        Fill();
        await Shot("notice-head-en-440", 440);
        await Menu("notice-head-menu-en", false);
        Loc.Use(language);

        Fill();
        await HeadInk(centerType, center);

        _deck.SetExpanded(false, true);
        SelectPage(DeckPage.Usage);
        _settings.Animations = true;
    }

    // "未读" off and on, in the head as the page lays it out (NoticeHead, with the title, a count and the tools), made afresh and
    // drawn at each display scale. Measured in device pixels: the face's fill (on: the selected fill), the head's first line, and
    // the letters' ink; the room above and below the letters within the face (on) and within the line (off).
    private async Task HeadInk(Type centerType, object center)
    {
        var report = new System.Text.StringBuilder();
        foreach (bool display in new[] { true, false })
        foreach (double scale in new[] { 1.0, 1.25, 1.5, 1.75, 2.0 })
            foreach (bool on in new[] { false, true })
            {
                Program.SetField(_deck, "_noticeUnread", on);
                var tools = (Panel)Program.Call(_deck, "HeadTools", [centerType, typeof(bool)], center, false)!;
                var head = (Panel)Activator.CreateInstance(Type.GetType("BrimDeck.NoticeHead, BrimDeck")!, true)!;
                head.Children.Add(new TextBlock { Text = Loc.T("通知", "Notices"), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
                head.Children.Add(new TextBlock { Text = Loc.T("今天 5 条", "5 today"), FontSize = 11.5, Foreground = Brushes.Gray });
                head.Children.Add(tools);
                var look = Program.GetProperty(_deck, "Look")!;
                var surface = (Color)ColorConverter.ConvertFromString((string)Program.Call(look, "Hex", [typeof(string)], "surface")!);
                var host = new Border { Child = head, Width = 228 + 8, Padding = new Thickness(4, 3, 4, 3), Background = new SolidColorBrush(surface), UseLayoutRounding = true };
                host.Resources.MergedDictionaries.Add(_deck.Resources);
                // display: the display's scale, the panel at 100 % (the root's DPI, given before anything is put in it, which the
                // parts take as they join). Otherwise the panel's own scale (UI.Scale, the setting's 125 % and so on) on a display at
                // 100 %.
                var root = new Border { UseLayoutRounding = true, Child = host };
                if (!display) Type.GetType("BrimDeck.UI, BrimDeck")!.GetMethod("Scale", [typeof(FrameworkElement), typeof(double)])!.Invoke(null, [host, scale]);
                root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); root.Arrange(new Rect(root.DesiredSize));
                // The root's DPI reaches only the parts already in the tree: given after the first layout, which puts the buttons'
                // faces in their templates.
                if (display) { VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale)); root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); root.Arrange(new Rect(root.DesiredSize)); }
                // FitHeight changes the face's height during a layout pass: the passes after it take the new height.
                for (int pass = 0; pass < 3; pass++) { await Settle(); root.UpdateLayout(); }
                double dpi = display ? scale : 1;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi), (int)Math.Ceiling(root.ActualHeight * dpi), 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                bitmap.Render(root); bitmap.Freeze();
                string tag = $"{(display ? "display" : "panel")}-{scale * 100:0}-{(on ? "on" : "off")}";
                Write(bitmap, System.IO.Path.Combine(output, $"notice-head-ink-{tag}.png"));

                var face = (FrameworkElement)((Button)tools.Children[0]).Content;
                var box = face.TransformToAncestor(host).TransformBounds(new Rect(face.RenderSize));
                var line = head.TransformToAncestor(host).TransformBounds(new Rect(0, 0, head.ActualWidth, Math.Max(20, tools.ActualHeight)));
                int width = bitmap.PixelWidth, height = bitmap.PixelHeight;
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
                int Lum(int x, int y) { int i = (y * width + x) * 4; return (pixels[i] + pixels[i + 1] + pixels[i + 2]) / 3; }
                int left = (int)Math.Round(box.Left * scale), right = (int)Math.Round(box.Right * scale);
                int baseLum = Lum(Math.Min(width - 1, left + 2), Math.Min(height - 1, (int)(box.Top * scale + box.Height * scale / 2)));
                // The fill: the rows where a column just inside the face's left edge (past its rounded corner's reach in the middle)
                // differs from the surface.
                int fx = Math.Min(width - 1, left + (int)Math.Ceiling(2 * scale));
                int surfaceLum = (surface.R + surface.G + surface.B) / 3;
                var fillRows = Enumerable.Range(0, height).Where(y => Math.Abs(Lum(fx, y) - surfaceLum) > 6).ToList();
                // The letters: rows with a pixel much brighter than the face's middle-left.
                var inkRows = Enumerable.Range(0, height).Where(y => Enumerable.Range(left, Math.Max(0, right - left)).Any(x => x < width && Lum(x, y) > baseLum + 60)).ToList();
                if (inkRows.Count == 0) { report.AppendLine($"{tag}: no ink found"); continue; }
                int inkTop = inkRows[0], inkBottom = inkRows[^1] + 1;
                string fill = fillRows.Count == 0 ? "no fill" : $"fill rows {fillRows[0]}..{fillRows[^1] + 1} ({fillRows[^1] + 1 - fillRows[0]} px), above {inkTop - fillRows[0]} below {fillRows[^1] + 1 - inkBottom}";
                int lineTop = (int)Math.Round(line.Top * scale), lineBottom = (int)Math.Round(line.Bottom * scale);
                // Where InkCentredText believes the letters lie (its own measure, rows weighed by their ink) and where it put them.
                var words = (FrameworkElement)((Border)face).Child;
                var text = (TextBlock)Program.GetProperty(words, "Text")!;
                var span = ((double Top, double Bottom))Type.GetType("BrimDeck.InkCentredText, BrimDeck")!.GetMethod("InkSpan", Program.Any, [typeof(TextBlock), typeof(double)])!.Invoke(null, [text, scale])!;
                double textTop = text.TransformToAncestor(host).Transform(new Point()).Y * scale;
                double weighedTop = textTop + span.Top * scale, weighedBottom = textTop + span.Bottom * scale;
                report.AppendLine($"{tag}: face {box.Top * scale:0.##}..{box.Bottom * scale:0.##} ({box.Height * scale:0.##} px), line {lineTop}..{lineBottom}, ink {inkTop}..{inkBottom}; "
                    + fill + $"; in line above {inkTop - lineTop} below {lineBottom - inkBottom}; weighed ink {weighedTop:0.##}..{weighedBottom:0.##}, "
                    + $"off the face's middle by {(weighedTop + weighedBottom) / 2 - (box.Top + box.Bottom) / 2 * scale:0.##} px"
                    + $" [face.Height {((Border)face).Height:0.###}, words {words.ActualHeight:0.###} at {words.TransformToAncestor(host).Transform(new Point()).Y * scale:0.##} px, text at {textTop:0.##} px, pixels {Type.GetType("BrimDeck.UI, BrimDeck")!.GetMethod("PixelsPerDip")!.Invoke(null, [words])}, dpi root {VisualTreeHelper.GetDpi(root).PixelsPerDip} host {VisualTreeHelper.GetDpi(host).PixelsPerDip} tools {VisualTreeHelper.GetDpi(tools).PixelsPerDip}]");
            }
        Program.SetField(_deck, "_noticeUnread", false);
        System.IO.File.WriteAllText(System.IO.Path.Combine(output, "notice-head-ink.txt"), report.ToString());
        Console.Write(report);
    }
}
