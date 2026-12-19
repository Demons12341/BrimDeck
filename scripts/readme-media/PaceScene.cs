using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The usage page with the even-pace line on each quota bar and the hover tooltip over a bar, across dark and light themes,
// used and remaining modes, panel sizes, edge cases and mixed sources. For checking, not for the README.
internal sealed partial class Renderer
{
    private sealed record PaceCase(string Name, string Theme, double Width, double Height, bool Left, ProviderId[] Apps, Func<List<ProviderSnapshot>> Data, Dictionary<int, int>? Pages = null, string? Tip = null);

    private async Task PaceScene()
    {
        DateTimeOffset In(double days, double hours, double minutes) => _now.AddDays(days).AddHours(hours).AddMinutes(minutes).AddSeconds(30);
        ProviderSnapshot Snap(ProviderId id, string plan, params Quota[] quotas) => new(id)
        {
            Plan = plan, Quotas = quotas.ToList(), LiveQuota = true, QuotaTime = _now, UsageAvailable = true,
            StatusLabel = Loc.T("已连接", "Connected"), Status = Loc.T("已连接", "Connected"),
            Entries = Entries((int)id + 1, ["m"], [1], 9_000_000, 4.2m)
        };
        // Typical 5-hour and weekly quotas, plus a quota without a reset time.
        List<ProviderSnapshot> Real() =>
        [
            Snap(ProviderId.Codex, "", new Quota("每周额度", 39, In(3, 8, 0), 10080)),
            Snap(ProviderId.Claude, "team", new Quota("5 小时额度", 14, In(0, 3, 51), 300), new Quota("每周额度", 49, In(2, 23, 0), 10080), new Quota("Fable 每周", 10, In(2, 23, 0), 10080)),
            Snap(ProviderId.Antigravity, "", new Quota("Gemini · 5 小时", 9, In(0, 3, 44), 300), new Quota("Gemini · 每周", 14, In(3, 2, 0), 10080),
                new Quota("Claude · 5 小时", 0, null, 300)),
        ];
        // Edge cases near the start and end of a period, and at 0% and 100% used.
        List<ProviderSnapshot> Extremes() =>
        [
            Snap(ProviderId.Codex, "", new Quota("5 小时额度", 0, In(0, 4, 58), 300), new Quota("每周额度", 3, In(6, 23, 50), 10080)),
            Snap(ProviderId.Claude, "team", new Quota("5 小时额度", 100, In(0, 0, 3), 300), new Quota("每周额度", 92, In(3, 12, 0), 10080)),
            Snap(ProviderId.Antigravity, "", new Quota("Gemini · 5 小时", 57, In(0, 2, 30), 300), new Quota("Gemini · 每周", 86, In(0, 1, 0), 10080)),
        ];
        // A source without a known period: a balance and a monthly plan whose period length is not read.
        List<ProviderSnapshot> Mixed() =>
        [
            Snap(ProviderId.Claude, "team", new Quota("5 小时额度", 14, In(0, 3, 51), 300), new Quota("每周额度", 49, In(2, 23, 0), 10080)),
            new ProviderSnapshot(ProviderId.DeepSeek) { Metrics = [new UsageMetric(MetricKind.Balance, "账户余额") { Amount = 37.52m, Currency = "CNY" }],
                LiveQuota = true, QuotaTime = _now, StatusLabel = Loc.T("已连接", "Connected"), Status = Loc.T("已连接", "Connected") },
            Snap(ProviderId.Cursor, "pro", new Quota("Cursor 模型", 41, In(12, 6, 0)), new Quota("其他模型", 18, In(12, 6, 0))),
        ];
        ProviderId[] three = [ProviderId.Codex, ProviderId.Claude, ProviderId.Antigravity];
        var cases = new List<PaceCase>
        {
            new("pace-dark", PanelThemes.Dark, 760, 240, false, three, Real, Tip: "1:1"),
            new("pace-light", PanelThemes.Light, 760, 240, false, three, Real, Tip: "1:1"),
            new("pace-left", PanelThemes.Dark, 760, 240, true, three, Real, Tip: "1:1"),
            new("pace-tip-5h", PanelThemes.Dark, 760, 240, false, three, Real, Tip: "1:0"),
            new("pace-page2", PanelThemes.Dark, 760, 240, false, three, Real, new() { [1] = 1, [2] = 1 }),
            new("pace-narrow", PanelThemes.Dark, 470, 190, false, three, Real),
            new("pace-grand", PanelThemes.Dark, 900, 400, false, three, Real),
            new("pace-wide", PanelThemes.Dark, 760, 240, false, [ProviderId.Claude], () => [Real()[1]]),
            new("pace-extremes", PanelThemes.Dark, 760, 240, false, three, Extremes, Tip: "1:0"),
            new("pace-extremes-light", PanelThemes.Light, 760, 240, false, three, Extremes),
            new("pace-mixed", PanelThemes.Dark, 760, 240, false, [ProviderId.Claude, ProviderId.DeepSeek, ProviderId.Cursor], Mixed),
        };
        var theme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        theme.GetProperty("Loaded", Program.Any)!.SetValue(null, true);
        var use = theme.GetMethod("Use", Program.Any)!;
        _settings.Animations = false;
        var sizes = new List<object>();
        foreach (var scale in new[] { 2.0, 1.25 })
            foreach (var c in cases)
            {
                if (scale != 2 && c.Name is not ("pace-dark" or "pace-light")) continue;
                _settings.Apps = [.. c.Apps.Select(id => new AppEntry { QuotaSource = id, UsageSource = ProviderCatalog.IsUsageSource(id) ? id : ProviderId.Claude })];
                _settings.Normalize();
                _settings.Width = c.Width; _settings.Height = c.Height; _settings.QuotaRingRemaining = c.Left;
                _settings.PanelTheme = c.Theme; use.Invoke(null, [_settings, false, false]);
                var data = c.Data();
                for (int i = 0; i < data.Count; i++)
                {
                    var key = _settings.Apps[i].ConfigurationKey;
                    data[i].Configurations = [key];
                }
                var pages = (Dictionary<Guid, int>)Program.Field(_deck, "_quotaPages")!;
                pages.Clear();
                foreach (var (index, flip) in c.Pages ?? []) pages[_settings.Apps[index].InstanceId] = flip;
                Refresh();
                SelectPage(DeckPage.Usage);
                _deck.SetSnapshots(data);
                _deck.SetExpanded(true, true);
                await Settle(); SetSyncRing(.4);
                _deck.RenderUsage();
                await Settle();
                var page = Capture(scale);
                string name = scale == 2 ? c.Name : c.Name + "-125";
                double bottom = 0;
                if (c.Tip is { } tip && scale == 2) (page, bottom) = WithTip(page, scale, tip);
                var island = (FrameworkElement)_deck.FindName("Island")!;
                var corner = island.TranslatePoint(new Point(), _stage);
                double left = Math.Max(0, corner.X - 14), right = Math.Min(page.PixelWidth / scale, corner.X + island.ActualWidth + 14);
                double low = Math.Max(corner.Y + island.ActualHeight + 14, bottom + 10);
                var crop = new Int32Rect((int)Math.Round(left * scale), 0, (int)Math.Round((right - left) * scale), Math.Min(page.PixelHeight, (int)Math.Ceiling(low * scale)));
                page = new CroppedBitmap(page, crop);
                Write(page, Path.Combine(output, name + ".png"));
                sizes.Add(new { name, width = page.PixelWidth, height = page.PixelHeight, scale });
                Console.WriteLine(name);
            }
        File.WriteAllText(Path.Combine(output, "pace-sizes.json"), JsonSerializer.Serialize(sizes));
    }

    // The page with the tip of one bar ("column:quota") open below the pointer, as Windows places a tooltip.
    private (BitmapSource, double) WithTip(BitmapSource page, double scale, string which)
    {
        var parts = which.Split(':').Select(int.Parse).ToArray();
        var content = (FrameworkElement)_deck.FindName("UsageContent")!;
        var hits = new List<Border>();
        void Walk(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Border { Tag: "PaceHit" } hit) hits.Add(hit);
                Walk(child);
            }
        }
        Walk(content);
        // Columns left to right, quotas top to bottom.
        var ordered = hits.OrderBy(h => Math.Round(h.TranslatePoint(new Point(), _stage).X / 50)).ThenBy(h => h.TranslatePoint(new Point(), _stage).Y).ToList();
        var columns = ordered.GroupBy(h => Math.Round(h.TranslatePoint(new Point(), _stage).X / 50)).Select(g => g.ToList()).ToList();
        var target = columns[parts[0]][parts[1]];
        var bar = target.Parent is Grid block ? block.Children.OfType<FrameworkElement>().First(e => e.GetType().Name == "QuotaBar") : target;
        var at = bar.TranslatePoint(new Point(bar.ActualWidth * .62, bar.ActualHeight / 2), _stage);
        var tip = new ToolTip { Content = target.ToolTip };
        tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        tip.Arrange(new Rect(tip.DesiredSize)); tip.UpdateLayout();
        // Give the offscreen tooltip the capture scale so its BrowserLabel glyphs rasterize at the picture's pixels.
        VisualTreeHelper.SetRootDpi(tip, new DpiScale(scale, scale));
        tip.UpdateLayout();
        var sheet = new DrawingVisual();
        using (var context = sheet.RenderOpen())
        {
            context.DrawImage(page, new Rect(0, 0, page.PixelWidth / scale, page.PixelHeight / scale));
            // A plain arrow pointer where the mouse rests; Windows puts the tip below the pointer's 20-pixel cursor.
            var arrow = Geometry.Parse("M0,0 L0,16 L4,12.5 L7,19 L9.5,18 L6.6,11.6 L11.5,11.6 Z");
            context.PushTransform(new TranslateTransform(at.X, at.Y));
            context.DrawGeometry(Brushes.White, new Pen(Brushes.Black, 1), arrow);
            context.Pop();
            var picture = new RenderTargetBitmap((int)Math.Ceiling(tip.ActualWidth * scale), (int)Math.Ceiling(tip.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            picture.Render(tip); picture.Freeze();
            double tx = Math.Round(at.X * scale) / scale, ty = Math.Round((at.Y + 21) * scale) / scale;
            context.DrawImage(picture, new Rect(tx, ty, picture.PixelWidth / scale, picture.PixelHeight / scale));
        }
        var bitmap = new RenderTargetBitmap(page.PixelWidth, Math.Max(page.PixelHeight, (int)Math.Ceiling((at.Y + 21 + tip.ActualHeight + 4) * scale)), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(sheet); bitmap.Freeze();
        return (bitmap, at.Y + 21 + tip.ActualHeight);
    }
}
