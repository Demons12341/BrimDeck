using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    private async Task TextPerf()
    {
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        _settings.Animations = false;
        _deck.SetExpanded(true, true);
        await Settle();
        _ = Capture(1);
        double panel = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        await SettingsPage("settings-perf", 3);
        Console.WriteLine($"panel_ms={panel:F1} settings_ms={clock.Elapsed.TotalMilliseconds:F1}");
        process.Refresh();
        Console.WriteLine($"cpu_ms={(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} working_set={process.WorkingSet64} managed_heap={GC.GetTotalMemory(false)}");
    }

    private async Task TextFields(string prefix, double dpi)
    {
        var settings = new SettingsWindow(app);
        var fields = new StackPanel { Margin = new Thickness(12), Resources = settings.Resources };
        var text = new TextBox { Text = "显示名称 BrimDeck 125%", Style = (Style)settings.FindResource("SettingsField") };
        var password = new PasswordBox { Password = "sample", Style = (Style)settings.FindResource("SettingsPassword") };
        var combo = new ComboBox { Style = (Style)settings.FindResource("SettingsCombo"), SelectedIndex = 0 };
        foreach (string item in new[] { "跟随系统", "浅色", "深色" }) combo.Items.Add(item);
        fields.Children.Add(text);
        fields.Children.Add(password);
        fields.Children.Add(combo);
        var window = new Window { Width = 300, Height = 160, WindowStyle = WindowStyle.None, ShowActivated = false,
            ShowInTaskbar = false, Left = -20000, Top = -20000, Content = fields, Background = (Brush)settings.FindResource("SettingsInput") };
        void SaveVisual(FrameworkElement visual, string kind)
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth * dpi), (int)Math.Ceiling(visual.ActualHeight * dpi),
                96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            Write(bitmap, Path.Combine(output, $"{prefix}-{kind}.png"));
        }
        try
        {
            window.Show();
            Visual root = window;
            while (VisualTreeHelper.GetParent(root) is Visual parent) root = parent;
            VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
            text.IsInactiveSelectionHighlightEnabled = true;
            text.Select(5, 8);
            await Settle();
            fields.UpdateLayout();
            SaveVisual(fields, "inputs");
            // Lay out the production drop-down's own child without opening a popup on the desktop.
            var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
            var menu = (FrameworkElement)popup.Child;
            menu.Resources = settings.Resources;
            if (VisualTreeHelper.GetParent(menu) == null) VisualTreeHelper.SetRootDpi(menu, new DpiScale(dpi, dpi));
            menu.Measure(new Size(275, double.PositiveInfinity));
            menu.Arrange(new Rect(0, 0, 275, menu.DesiredSize.Height));
            menu.UpdateLayout();
            SaveVisual(menu, "dropdown");
        }
        finally
        {
            window.Close();
            try { settings.Close(); } catch (ArgumentOutOfRangeException) { }
        }
    }

    private async Task TextPages(string dataFolder, bool check = false)
    {
        _settings.Animations = false;
        if (check)
        {
            // The renderer normally captures a transparent, off-screen window.
            // Exercise the actual opaque panel path without showing it on screen.
            if (_deck.Left >= -10000) throw new InvalidOperationException("Expected an off-screen panel.");
            _deck.Opacity = 1;
            _settings.ExpandedSurfaceTransparency = 0;
            _settings.Width = 760;
            _settings.Height = 280;
            _settings.WeatherWidth = 760;
            _settings.WeatherHeight = 350;
            _settings.WeatherSelected = -1;
            _settings.Weather.LocationChosen = true;
            _settings.Weather.Pane = WeatherPane.Hours;
        }
        Program.SetProperty(app, "Exiting", true);
        _settings.UsagePage = _settings.MusicPage = _settings.MonitorPage = _settings.ClipboardPage = true;
        var notices = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", notices);
        var agenda = Activator.CreateInstance(Type.GetType("BrimDeck.AgendaCenter, BrimDeck")!, Program.Any, null,
            [dataFolder, Dispatcher.CurrentDispatcher], null)!;
        Program.SetProperty(app, "Agenda", agenda);
        WeatherFiles.UseRoot(dataFolder);
        _settings.DevicesPage = _settings.NoticesPage = _settings.AgendaPage = _settings.WeatherPage = true;
        var panelTheme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        panelTheme.GetProperty("Loaded", Program.Any)!.SetValue(null, true);
        var use = panelTheme.GetMethod("Use", Program.Any)!;
        foreach (var theme in new[] { SettingsTheme.Dark, SettingsTheme.Light })
        foreach (var dpi in new[] { 1d, 1.25, 1.5 })
        {
            string prefix = $"{theme}-{dpi * 100:0}";
            _settings.PanelTheme = theme == SettingsTheme.Dark ? PanelThemes.Dark : PanelThemes.Light;
            _settings.Theme = theme;
            use.Invoke(null, [_settings, false, false]);
            Visual root = _stage;
            while (VisualTreeHelper.GetParent(root) is Visual parent) root = parent;
            VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
            Refresh();
            _deck.SetExpanded(true, true);
            foreach (var page in Enum.GetValues<DeckPage>())
            {
                SelectPage(page);
                if (check && page == DeckPage.Weather)
                {
                    // Without a snapshot this scene only exercises the empty state.
                    var view = Program.Field(_deck, "_weatherView")!;
                    Program.SetProperty(view, "Frozen", true);
                    Program.SetProperty(view, "Clock", (Func<DateTimeOffset>)(() => WeatherNow));
                    var snapshot = SampleWeather();
                    snapshot.Name = Loc.T("东莞市 · 广东省 · 中国", "Dongguan · Guangdong · China");
                    Program.Call(view, "Present", [typeof(WeatherSnapshot), typeof(bool), typeof(bool), typeof(string)], snapshot, false, false, null);
                }
                if (page == DeckPage.Monitor && Program.Field(_deck, "_monitorView") is { } monitor)
                    Program.Call(monitor, "Update", [typeof(MonitorSnapshot), typeof(bool)], MonitorSample(), false);
                await Settle();
                if (check)
                {
                    UseScale(dpi);
                    await Settle();
                    await CheckPanelText($"{prefix} {page}", weather: page == DeckPage.Weather);
                    continue;
                }
                // A detached drawing target uses this DPI for WPF's layout as well as its bitmap.
                await Save($"{prefix}-panel-{page}", dpi);
            }
            if (check) await CheckTrend(prefix, dpi);
            _deck.SetExpanded(false, true);
            if (check) continue;
            await Save($"{prefix}-compact", dpi);
            await TextFields(prefix, dpi);
            for (int page = 0; page <= 24; page++)
                await SettingsPage($"{prefix}-settings-{page:00}", page, theme: theme, scale: dpi, setDpi: true);
        }
    }

    // Walk the visual tree, including control templates. Check the retained drawing's
    // backdrop, not just what a fresh background lookup would return after the slide.
    private async Task<Dictionary<string, Button>> CheckPanelText(string scene, bool weather = false)
    {
        // Only backdrop assertions require the final repaint after layout and all deferred batches.
        var pending = typeof(BrowserLabel).GetMethod("PendingTextWork", Program.Any)!.CreateDelegate<Func<Dispatcher, string?>>();
        var dispatcher = Dispatcher.CurrentDispatcher;
        var wait = Stopwatch.StartNew();
        while (pending(dispatcher) is { } work)
        {
            if (wait.Elapsed >= TimeSpan.FromSeconds(3))
                throw new TimeoutException($"{scene}: text rendering still busy after {wait.ElapsedMilliseconds} ms ({work}).");
            await Task.Delay(15);
        }

        var style = (Style)app.FindResource("SegmentButton");
        var buttons = new Dictionary<string, Button>();
        var resolve = typeof(BrowserLabel).Assembly.GetType("BrimDeck.TextSurface")!.GetMethod("ForLabel", Program.Any)!;
        var grayscale = new HashSet<string>();
        HashSet<string> expected = weather
            ? [Loc.T("东莞市", "Dongguan"), Loc.T("广东省", "Guangdong"), Loc.T("今天", "Today"),
                Loc.T($"{WeatherNow.Month}月{WeatherNow.Day}日 {WeatherText.Weekday(WeatherNow.DayOfWeek)}",
                    WeatherNow.ToString("ddd, MMM d", System.Globalization.CultureInfo.InvariantCulture))]
            : [];
        Visit(_stage, null);
        if (expected.Count > 0)
            throw new InvalidOperationException($"{scene}: missing weather labels {string.Join(", ", expected)}.");
        if (weather) Console.WriteLine($"PASS: {scene} location, title and date glyphs");
        if (grayscale.Count > 0)
            Console.WriteLine($"{scene} grayscale ({grayscale.Count} distinct): {string.Join(", ", grayscale.Take(10))}");
        return buttons;

        void Visit(DependencyObject node, Button? segment)
        {
            if (node is UIElement { IsVisible: false } or UIElement { Opacity: 0 }) return;
            if (node is Button button)
                for (var current = button.Style; current != null; current = current.BasedOn)
                    if (current == style) { segment = button; break; }
            if (node is TextBlock { ActualWidth: > 0, ActualHeight: > 0 } text)
            {
                bool header = expected.Remove(text.Text);
                if (header || segment is { IsEnabled: true })
                {
                    if (text is not BrowserLabel || Program.Field(text, "_ground") == null)
                        throw new InvalidOperationException($"{scene}: no opaque text backdrop for '{text.Text}' ({segment?.Tag}).");
                    if (header && (text.Foreground is not SolidColorBrush ink || !HasLcdEdges(VisualTreeHelper.GetDrawing(text), ink.Color)))
                        throw new InvalidOperationException($"{scene}: no subpixel edges in '{text.Text}'.");
                    if (segment != null) buttons[text.Text] = segment;
                }
                else if (text is BrowserLabel label && Program.Field(label, "_painted") is true &&
                    Program.Field(label, "_ground") == null && label.Text.Any(char.IsLetterOrDigit))
                {
                    // Also cover new pages and control styles. A genuinely translucent
                    // backdrop is valid. A label still gray after it clears is stale.
                    if (resolve.Invoke(null, [label, null, null]) != null)
                        throw new InvalidOperationException($"{scene}: stale grayscale bitmap for '{label.Text}'.");
                    grayscale.Add(label.Text[..Math.Min(24, label.Text.Length)].ReplaceLineEndings(" "));
                }
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Visit(VisualTreeHelper.GetChild(node, i), segment);
        }
    }

    // Grayscale coverage gives the same alpha to every channel. Inspect the
    // retained glyph pixels as well as the backdrop decision that produced them.
    private static bool HasLcdEdges(Drawing? drawing, Color ink)
    {
        if (drawing is DrawingGroup group) return group.Children.Any(child => HasLcdEdges(child, ink));
        if (drawing is not ImageDrawing { ImageSource: BitmapSource image } || image.Format != PixelFormats.Pbgra32) return false;
        int stride = image.PixelWidth * 4;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int a = pixels[i + 3];
            if (Math.Abs(pixels[i] - ink.B * a / 255) > 3 || Math.Abs(pixels[i + 1] - ink.G * a / 255) > 3 ||
                Math.Abs(pixels[i + 2] - ink.R * a / 255) > 3) return true;
        }
        return false;
    }

    private async Task CheckTrend(string prefix, double dpi)
    {
        SelectPage(DeckPage.Usage);
        Program.SetField(_deck, "_modelChart", true);
        Program.SetField(_deck, "_trendCost", false);
        Program.Call(_deck, "OpenModelDetails", [typeof(ProviderId), typeof(int)], ProviderId.Claude, 7);
        string day = Loc.T("天", "Day"), hour = Loc.T("小时", "Hour");
        string token = Loc.T("Token", "Tokens"), cost = Loc.T("费用", "Cost");
        Dictionary<string, Button>? buttons = null;
        foreach (var (time, unit, click) in new[] { (day, token, ""), (day, cost, cost), (hour, cost, hour), (hour, token, token) })
        {
            if (buttons != null)
            {
                buttons[click].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle();
                // Wait for the page's fade as well as the shorter switch animation.
                var content = (FrameworkElement)_deck.FindName("UsageContent");
                for (int i = 0; i < 100 && content.Opacity < 1; i++) await Task.Delay(20);
            }
            await Settle();
            UseScale(dpi);
            await Settle();
            buttons = await CheckPanelText($"{prefix} {time} {unit}");
            foreach (string key in new[] { day, hour, token, cost })
                if ((buttons[key].Tag is "Selected") != (key == time || key == unit))
                    throw new InvalidOperationException($"{prefix}: wrong selection for {key} in {time} / {unit}.");
            _settings.Animations = true;
        }
        _settings.Animations = false;
        Program.Call(_deck, "ShowModelDetails", [typeof(bool)], false);
        Console.WriteLine($"PASS: {prefix} panel segments and four trend combinations");
    }
}
