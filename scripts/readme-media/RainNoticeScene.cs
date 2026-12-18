using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// Design draft of the rain alert as a listed notice: the notices page with rain, snow and sleet rows, each in the focus, a spell
// whose end is not seen, the narrowest page, the light theme, and the island's capsule and notch showing it. For the design, not
// for the README.
internal sealed partial class Renderer
{
    private async Task RainNoticeScene()
    {
        const double scale = 2;
        _settings.Animations = false; _settings.NoticesPage = true; _settings.AgendaPage = true;
        foreach (var listed in new[] { "QQ", "Outlook" })
            if (_settings.NoticeRule("windows:" + listed) is null) _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:" + listed, Name = listed });
        _settings.NoticeAppsListed = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Chat(string appName, string title, string body, int minutesAgo)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + appName, AppName = appName, AppId = appName, InstanceKey = "windows:" + appName + ":" + ++serial, Title = title, Body = body,
                Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        Notice Rain(string place, RainOutlook rain, int minutesAgo, bool china = true)
        {
            var at = _now.AddMinutes(-minutesAgo);
            string key = "weather:rain:" + place;
            hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("weather"), AppName = Loc.T("天气", "Weather"),
                IconRef = rain.Sleet ? "glyph:cloud:sleet" : rain.Snow ? "glyph:cloud:snow" : "glyph:cloud",
                InstanceKey = key, Title = WeatherSummary.RainAlert(rain), Body = WeatherSummary.RainAlertBody(rain, at, china), Context = City.NoticePlaceOf(place),
                Category = NoticeCategory.Info, Level = NoticeLevel.Glow, CreatedAt = at, Glow = NoticeStyle.Swatches[0], Ink = "accent"
            }, at.ToUniversalTime());
            return hub.Notices.First(notice => notice.InstanceKey == key);
        }
        static double[] Bars(int from, int to, double amount, double peak = 0, int peakAt = -1)
            => [.. Enumerable.Range(0, 24).Select(i => i >= from && i < to ? i == peakAt ? peak : amount : 0)];

        Chat("Outlook", "周会改到周四下午三点", "王敏：会议室改到 5 楼", 52);
        var sleet = Rain("孙扎齐牛录镇 · 察布查尔锡伯自治县 · 伊犁哈萨克自治州 · 新疆维吾尔自治区 · 中国", new RainOutlook(Bars(4, 10, .1), 20, 50, false, Sleet: true), 40);
        Chat("QQ", "产品群", "小周：今天的版本什么时候发？", 21);
        var snow = Rain("洪山区 · 武汉市 · 湖北省 · 中国", new RainOutlook(Bars(8, 24, .1), 40, null, true), 14);
        Chat("QQ", "设计评审群", "小林：稿子我放到共享盘了", 6);
        var rain = Rain("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国", new RainOutlook(Bars(5, 17, .2, .6, 9), 25, 85, false), 1);
        SelectPage(DeckPage.Notices);

        async Task Shot(string name, Notice focus, double w = 760, double h = 330)
        {
            _settings.NoticesWidth = w; _settings.NoticesHeight = h; Refresh();
            Program.SetField(_deck, "_noticeFocus", focus.Id);
            _deck.SetExpanded(true, true);
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            await Save("rain-notice-" + name, scale);
        }
        await Shot("rain", rain);
        await Shot("snow", snow);
        await Shot("sleet", sleet);
        await Shot("rain-narrow", rain, 460, 280);
        await Shot("sleet-narrow", sleet, 460, 280);
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        string wasTheme = _settings.PanelTheme;
        _settings.PanelTheme = PanelThemes.Light; look.Invoke(null, [_settings, false, false]);
        await Shot("rain-light", rain);
        _settings.PanelTheme = wasTheme; look.Invoke(null, [_settings, false, false]);
        _deck.SetExpanded(false, true);

        // The island: the capsule and the notch showing the rain alert, mid-flash and at rest, on a dark desktop.
        var type = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        _settings.Animations = true;
        var cells = new List<(string Label, BitmapSource Picture, Size Size)>();
        foreach (var style in new[] { CompactStyle.Capsule, CompactStyle.Notch })
        {
            _settings.Style = style; Refresh();
            await Settle();
            var window = (Window)Activator.CreateInstance(type, Program.Any, null, [_deck, app], null)!;
            foreach (var (shown, label) in new[] { (rain, "雨"), (snow, "雪"), (sleet, "雨夹雪") })
                foreach (double time in new[] { .42, 5.0 })
                {
                    var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = shown.Id, Payload = shown, Level = NoticeLevel.Glow, Duration = TimeSpan.FromSeconds(6), Style = _settings.NoticeStyles.Flash };
                    Program.SetField(window, "_item", item);
                    Program.Call(window, "Layout", [typeof(bool)], false); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
                    Program.Call(window, "StartMotion", [typeof(bool)], false);
                    if (Program.Field(window, "_liquid") is not null) Program.Call(window, "Step", [typeof(double)], (double)Program.Field(window, "_start")! + time);
                    var stage = (FrameworkElement)window.Content;
                    var size = new Size(window.Width, window.Height);
                    stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
                    var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    picture.Render(stage); picture.Freeze();
                    Program.Call(window, "StopMotion", [typeof(bool), typeof(bool)], true, false);
                    cells.Add(($"{style} {label} {(time < 1 ? "flash" : "rest")}", picture, size));
                }
            Program.SetField(window, "_item", null);
            window.Close();
        }
        foreach (var (label, picture, size) in cells)
        {
            var sheet = new DrawingVisual();
            using (var context = sheet.RenderOpen())
            {
                context.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x16, 0x18, 0x1C)), null, new Rect(0, 0, size.Width + 24, size.Height + 24));
                context.DrawImage(picture, new Rect(12, 12, size.Width, size.Height));
            }
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling((size.Width + 24) * scale), (int)Math.Ceiling((size.Height + 24) * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(sheet); bitmap.Freeze();
            string file = "rain-island-" + label.ToLowerInvariant().Replace(' ', '-').Replace("雨夹雪", "sleet").Replace("雨", "rain").Replace("雪", "snow");
            Write(bitmap, Path.Combine(output, file + ".png"));
            Console.WriteLine(file);
        }
        _settings.Style = CompactStyle.Notch; Refresh();
    }
}
