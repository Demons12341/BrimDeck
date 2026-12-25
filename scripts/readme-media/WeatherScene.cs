using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The weather page with invented weather, at the design's states (the page's states, sizes, collapsed part, alerts and settings): the hours,
// rain coming with an hour's readings under the pointer, a warning's text, the days with one under the pointer, the details, the
// city menu, the first use, no data and the first fetch, an update failed, a source without most readings, the English page in
// Fahrenheit, eighteen below with three warnings and a long name, the narrow and low panels; then every built-in theme and high
// contrast; the collapsed part and the two alerts on the island; the settings page and the window that adds a city. The clock is
// fixed at 2026-11-25 14:20 in the city; nothing is fetched (the view only shows what it is given). For checking, not the README.
internal sealed partial class Renderer
{
    private static readonly DateTimeOffset WeatherNow = new(2026, 11, 25, 14, 20, 0, TimeSpan.FromHours(8));

    private async Task WeatherScene()
    {
        const double scale = 2;
        var folder = Path.Combine(Path.GetTempPath(), "BrimDeck.WeatherScene." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        WeatherFiles.UseRoot(folder);
        _settings.Animations = false; _settings.WeatherPage = true;
        _settings.NotchWeather = false; _settings.CapsuleWeather = false;
        _settings.Weather.Warnings = false; _settings.Weather.RainAlerts = false;
        _settings.Weather.LocationChosen = true;
        _settings.WeatherCities = [new City(Loc.T("浦东新区 · 上海市 · 中国", "Brooklyn · Kings County · New York · United States"), 31.22, 121.54),
            new City(Loc.T("朝阳区 · 北京市 · 中国", "Austin · Travis County · Texas · United States"), 39.92, 116.44),
            new City(Loc.T("康定市 · 甘孜藏族自治州 · 四川省 · 中国", "Fairbanks · Fairbanks North Star Borough · Alaska · United States"), 30.05, 101.96)];
        _settings.WeatherSelected = -1;
        var use = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", Program.Any)!;

        object? View() => Program.Field(_deck, "_weatherView");
        async Task Open(double width, double height)
        {
            _settings.WeatherWidth = width; _settings.WeatherHeight = height;
            SelectPage(DeckPage.Weather);
            Refresh();
            _deck.SetExpanded(true, true);
            if (View() is { } view) Program.SetProperty(view, "Frozen", true);
            await Settle();
        }
        void Present(WeatherSnapshot? snapshot, bool failed = false, bool fetching = false, string? reason = null, Action<object>? before = null)
        {
            var view = View()!;
            Program.SetProperty(view, "Clock", (Func<DateTimeOffset>)(() => snapshot?.TimeZoneId == "America/Los_Angeles" ? new DateTimeOffset(2026, 11, 25, 14, 20, 0, TimeSpan.FromHours(-8)) : WeatherNow));
            Set(view, "_hourShift", int.MinValue); Set(view, "_warning", null);
            before?.Invoke(view);
            Program.Call(view, "Present", [typeof(WeatherSnapshot), typeof(bool), typeof(bool), typeof(string)], snapshot, failed, fetching, reason);
        }
        void Set(object view, string name, object? value) => Program.SetField(view, name, value);
        async Task Shot(string name, WeatherSnapshot? snapshot, WeatherPane pane = WeatherPane.Hours, bool failed = false, bool fetching = false, string? reason = null, Action<object>? before = null, Action<object>? after = null)
        {
            _settings.Weather.Pane = pane;
            Present(snapshot, failed, fetching, reason, before);
            await Settle();
            if (after is not null) { after(View()!); await Settle(); }
            await Save("weather-" + name, scale);
            await Align("weather-" + name, (FrameworkElement)View()!);
        }
        void Located(bool windows)
        {
            var data = Type.GetType("BrimDeck.WeatherData, BrimDeck")!;
            data.GetProperty("Located", Program.Any)!.SetValue(null, true);
            data.GetProperty("LocatedByWindows", Program.Any)!.SetValue(null, windows);
        }
        Located(true);

        // ---- The states at the default size ----
        await Open(760, 350);
        await Shot("w1-main", SampleWeather(), after: view => LayoutReport((FrameworkElement)view, "w1-main"));
        // The page switch: the weather icon's ink against its neighbours'.
        var usage = (FrameworkElement)Program.Field(_deck, "AIUsageButton")!;
        await Align("weather-page-switch", (FrameworkElement)System.Windows.Media.VisualTreeHelper.GetParent(System.Windows.Media.VisualTreeHelper.GetParent(usage)));
        var rain = Rain();
        await Shot("w2-rain", rain, after: view => ((Action<int>)Program.GetProperty(view, "HoverHour")!)(2));
        // The grades of rain on the next two hours' bars: light alone, light to rainstorm, heavy and above only, and abroad in
        // fifteen-minute bars (the American Meteorological Society's grades).
        await Shot("w2-rain-light", RainOf([0, 0, .05, .1, .15, .2, .1, .05, 0, 0, 0, 0, .05, .1, .1, .05, 0, 0, 0, 0, 0, 0, 0, 0], 5));
        await Shot("w2-rain-storm", RainOf([.1, .2, .3, .45, .6, .8, 1.1, 1.4, 1.8, 1.5, 1.2, .9, .7, .5, .3, .2, .1, .05, 0, 0, 0, 0, 0, 0], 5));
        await Shot("w2-rain-heavy", RainOf([.6, .7, .8, .9, 1, .95, .8, .7, .6, .6, .65, .7, .75, .7, .6, .55, .52, .6, .7, .8, .7, .6, .55, .51], 5));
        await Shot("w2-rain-abroad", RainOf([.1, 0, .1, 0, 0, 0, 0, 0], 15, abroad: true));
        await Shot("w2-rain-abroad-heavy", RainOf([.3, .8, 1.5, 2.4, 1.2, .5, .2, 0], 15, abroad: true));
        // The bars in the height the column leaves them: taller in a tall panel, the summary in one line, then bare, then none.
        foreach (double tall in new double[] { 420, 335, 320, 305, 295, 285, 275 })
        {
            await Open(760, tall);
            await Shot($"w2-rain-fit-{tall}-light", RainOf([.05, .08, .1, .12, .15, .16, .17, .18], 15, abroad: true));
            await Shot($"w2-rain-fit-{tall}-storm", RainOf([.1, .2, .3, .45, .6, .8, 1.1, 1.4, 1.8, 1.5, 1.2, .9, .7, .5, .3, .2, .1, .05, 0, 0, 0, 0, 0, 0], 5));
        }
        await Open(760, 350);
        await Shot("w3-warning", Warning(), before: view => { Set(view, "_warning", 0); Set(view, "_hourShift", int.MinValue); }, after: view => LayoutReport((FrameworkElement)view, "w3-warning"));
        await Shot("w15-earlier", SampleWeather(), before: view => Set(view, "_hourShift", -14), after: view => LayoutReport((FrameworkElement)view, "w15-earlier"));
        await Shot("w15-yesterday", SampleWeather(), before: view => Set(view, "_hourShift", -38));
        await Shot("w15-last", SampleWeather(), before: view => Set(view, "_hourShift", 100));
        await Shot("w15-earlier-hover", SampleWeather(), before: view => Set(view, "_hourShift", -14), after: view => ((Action<int>)Program.GetProperty(view, "HoverHour")!)(10));
        await Shot("w15-later", SampleWeather(), before: view => Set(view, "_hourShift", 12));
        // Cached hours that all lie before now: no hour is marked as now and no line is drawn at now.
        var past = SampleWeather();
        past.Hours = [.. past.Hours.Select(hour => { hour.Time = Hour(DateTime.Parse(hour.Time, CultureInfo.InvariantCulture).AddHours(-38)); return hour; }).Where(hour => string.CompareOrdinal(hour.Time, "2026-11-25T14:00") < 0)];
        past.Earlier = [];
        await Shot("w15-past-hours", past);
        // Half way through a drag of the chart half its width towards yesterday: the hours, icons, figures and marks that slide in
        // come with the curve. A picture only: a strip caught moving is not measured for alignment.
        _settings.Weather.Pane = WeatherPane.Hours;
        Present(SampleWeather());
        await Settle();
        {
            var view = View()!;
            System.Windows.Controls.Canvas? Chart(DependencyObject parent)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                {
                    var child = VisualTreeHelper.GetChild(parent, i);
                    if (child is System.Windows.Controls.Canvas canvas && System.Windows.Automation.AutomationProperties.GetName(canvas) == Loc.T("逐小时的气温与降水概率", "Hourly temperature and chance of precipitation")) return canvas;
                    if (Chart(child) is { } found) return found;
                }
                return null;
            }
            var chart = Chart((DependencyObject)view)!;
            chart.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
            var drag = Program.Field(view, "_drag")!;
            ((Action<double>)drag.GetType().GetField("Item2")!.GetValue(drag)!)(chart.ActualWidth / 2);
        }
        await Settle();
        await Save("weather-w15-sliding", scale);
        Set(View()!, "_drag", null); Set(View()!, "_chartMoving", false);
        await Shot("w4-days", SampleWeather(), WeatherPane.Days, after: view => ((Action<int>)Program.GetProperty(view, "HoverDay")!)(5));
        await Shot("w5-detail", SampleWeather(), WeatherPane.Details);
        await Shot("w6-cities", SampleWeather(), WeatherPane.Days);
        await WeatherMenu(View()!, SampleWeather());
        _settings.Weather.LocationChosen = false; Located(false);
        await Shot("w7-firstuse", FirstUse());
        _settings.Weather.LocationChosen = true; Located(true);
        await Shot("w8-nodata", null, failed: true, reason: Loc.T("没有网络连接。连接恢复后会自动重试。", "No network connection. BrimDeck tries again once it is back."));
        await Shot("w9-stale", Stale(), WeatherPane.Days, failed: true);
        await Shot("w10-sparse", Sparse());
        await Shot("w10-sparse-details", Sparse(), WeatherPane.Details);
        await Shot("w10-sparse-days", Sparse(), WeatherPane.Days);
        await Shot("w11-extreme", Extreme(), after: view => LayoutReport((FrameworkElement)view, "w11-extreme"));
        File.WriteAllText(Path.Combine(output, "weather-layout.txt"), _layout.ToString());
        await Shot("w11-extreme-warning", Extreme(), before: view => Set(view, "_warning", 1));
        await Shot("w11-extreme-details", Extreme(), WeatherPane.Details);
        await Shot("w14-loading", null, fetching: true);
        // Fahrenheit, as the English page is set.
        _settings.Weather.Temperature = TemperatureUnit.Fahrenheit; _settings.Weather.Wind = WindUnit.Mph;
        await Shot("w10-units", SampleWeather(), WeatherPane.Details);
        await Shot("w10-units-hours", Extreme());
        _settings.Weather.Temperature = TemperatureUnit.Celsius; _settings.Weather.Wind = WindUnit.Scale;

        // ---- Sizes ----
        foreach (var (width, height) in new (double, double)[] { (440, 300), (440, 220), (440, 170), (440, 140), (760, 170), (760, 140), (1200, 400), (600, 220) })
        {
            await Open(width, height);
            await Shot($"size-{width}x{height}-hours", SampleWeather());
            await Shot($"size-{width}x{height}-extreme", Extreme(), before: view => Set(view, "_warning", null));
            await Shot($"size-{width}x{height}-days", SampleWeather(), WeatherPane.Days);
            await Shot($"size-{width}x{height}-details", SampleWeather(), WeatherPane.Details);
            await Shot($"size-{width}x{height}-rain", rain);
        }

        // ---- Themes ----
        await Open(760, 350);
        foreach (var theme in PanelThemes.BuiltIns)
        {
            _settings.PanelTheme = theme.Id;
            use.Invoke(null, [_settings, false, false]); Refresh();
            await Shot("theme-" + theme.Id, Rain(), after: view => ((Action<int>)Program.GetProperty(view, "HoverHour")!)(2));
            await Shot("theme-" + theme.Id + "-warning", Extreme());
            // The "现在" button away from now, under the pointer and pressed, in the dark and the light theme.
            if (theme.Id is "dark" or "light")
                foreach (var (state, events) in new[] { ("hover", new[] { System.Windows.Input.Mouse.MouseEnterEvent }), ("pressed", new[] { System.Windows.Input.Mouse.MouseEnterEvent, (RoutedEvent)UIElement.PreviewMouseLeftButtonDownEvent }) })
                    await Shot($"theme-{theme.Id}-now-{state}", SampleWeather(), before: view => Set(view, "_hourShift", -14), after: view =>
                    {
                        var back = FindNamed((FrameworkElement)view, "回到现在", "Back to now");
                        foreach (var routed in events)
                            back?.RaiseEvent(routed == System.Windows.Input.Mouse.MouseEnterEvent
                                ? new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = routed }
                                : new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = routed });
                    });
        }
        HighContrast(true);
        await Shot("theme-high-contrast", Rain(), after: view => ((Action<int>)Program.GetProperty(view, "HoverHour")!)(2));
        await Shot("theme-high-contrast-warning", Extreme());
        await Shot("theme-high-contrast-details", SampleWeather(), WeatherPane.Details);
        HighContrast(false);
        _settings.PanelTheme = PanelThemes.Dark;
        use.Invoke(null, [_settings, true, false]); Refresh();
        _settings.Weather.Pane = WeatherPane.Hours;
        _deck.SetExpanded(false, true);
        await Settle();

        // ---- The collapsed part and the alerts ----
        await WeatherCollapsed();

        // ---- The settings ----
        foreach (var theme in new[] { SettingsTheme.Dark, SettingsTheme.Light })
            await SettingsPage("weather-settings-" + theme.ToString().ToLowerInvariant(), 24, height: 1320, theme: theme);
        await WeatherSettingsAlign();
        await WeatherAddCity();
        AlignmentSummary();
        WeatherFiles.UseRoot(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BrimDeck"));
        _settings.Animations = true;
        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    // Windows' high contrast in a dark scheme, as the panel's look takes it (PanelLook.Use with high contrast on).
    private void HighContrast(bool on)
    {
        if (!on) return;
        var look = Program.GetProperty(_deck, "Look")!;
        var lookType = look.GetType();
        var theme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        static ThemeColor C(byte r, byte g, byte b) => new(255, r, g, b);
        var palette = PanelThemes.HighContrast(C(0, 0, 0), C(255, 255, 255), C(0x3F, 0xF2, 0x3F), C(0x1A, 0xEB, 0xFF), C(0, 0, 0));
        Program.SetProperty(look, "Current", palette);
        Program.SetField(look, "_hex", lookType.GetMethod("Hexes", Program.Any)!.Invoke(null, [palette]));
        Program.SetProperty(look, "HighContrast", true);
        Program.SetProperty(look, "Generation", theme.GetMethod("NextGeneration", Program.Any)!.Invoke(null, []));
        ((System.Collections.IDictionary)Program.Field(look, "_readable")!).Clear();
        ((System.Collections.IDictionary)Program.Field(look, "_readableColors")!).Clear();
        Program.SetField(look, "_published", null);
        Program.Call(look, "PublishTo", [typeof(ResourceDictionary), typeof(bool)], Application.Current.Resources, false);
        Refresh();
    }

    // The city menu, drawn on its own as it opens under the place.
    private async Task WeatherMenu(object view, WeatherSnapshot shown)
    {
        // The saved cities' temperatures come from their cached snapshots.
        var data = Type.GetType("BrimDeck.WeatherData, BrimDeck")!;
        var state = data.GetMethod("Load", Program.Any)!.Invoke(null, [(Func<DeckSettings>)(() => _settings)])!;
        string KeyFor(City city) => (string)Program.Call(state, "KeyFor", [typeof(City)], city)!;
        void SaveSnapshot(string key, WeatherSnapshot snapshot, string? auto = null) => data.GetMethod("SaveSnapshot", Program.Any)!.Invoke(null, [key, snapshot, auto]);
        int[] codes = [3, 0, 73];
        double[] temperatures = [15, 2, -3];
        for (int i = 0; i < _settings.WeatherCities.Count; i++)
        {
            var city = _settings.WeatherCities[i];
            var snapshot = new WeatherSnapshot { Name = city.Name, FetchedAt = DateTimeOffset.Now, Current = new CurrentPart { Temperature = temperatures[i], Code = codes[i], IsDay = true } };
            snapshot.Sources["Current"] = "test";
            SaveSnapshot(KeyFor(city), snapshot);
        }
        var auto = shown.ShallowCopy(); auto.FetchedAt = DateTimeOffset.Now;
        string key = WeatherKeys.CacheKey(new City(shown.Name, 30.29, 120.0), _settings.Weather.SourceFor(null));
        SaveSnapshot(key, auto, key);
        var menu = (ContextMenu)Program.Call(view, "BuildMenu", [typeof(WeatherSnapshot)], shown)!;
        // A context menu is drawn only in its own pop-up: its rows are laid in a frame of the pop-up's colors instead.
        var items = menu.Items.OfType<FrameworkElement>().ToList();
        menu.Items.Clear();
        // The pointer on the first saved city: its fill must stay apart from the chosen row above and the row below.
        var highlight = (DependencyPropertyKey)typeof(MenuItem).GetField("IsHighlightedPropertyKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        items.OfType<MenuItem>().Skip(1).FirstOrDefault()?.SetValue(highlight, true);
        // As wide as the rows, at least the menu's least width less its border and padding (5 a side).
        var rows = new StackPanel { MinWidth = menu.MinWidth - 10, MaxWidth = menu.MaxWidth - 10, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var item in items) rows.Children.Add(item);
        var look = Program.GetProperty(_deck, "Look")!;
        Brush Brush(string key) => new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)Program.Call(look, "Hex", [typeof(string)], key)!));
        // The menu's own padding (MediaSourceMenu).
        var frame = new Border { Child = rows, Background = Brush("popup"), BorderBrush = Brush("popupBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = (Thickness)new ContextMenu { Style = (Style)_deck.FindResource("MediaSourceMenu") }.Padding };
        // The music source menu shares the rows' style: two sources, the second under the pointer, a line, an action.
        var music = new StackPanel { Width = 240 };
        MenuItem Source(string text, bool chosen, string tag) => new() { Style = (Style)_deck.FindResource("MediaSourceMenuItem"), Header = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, IsCheckable = tag != "action", IsChecked = chosen, Tag = tag };
        music.Children.Add(Source(Loc.T("网易云音乐", "NetEase Cloud Music"), true, "pinned"));
        var second = Source("QQ 音乐", false, ""); second.SetValue(highlight, true); music.Children.Add(second);
        music.Children.Add(Source("Spotify", false, ""));
        music.Children.Add(new Separator { Style = (Style)_deck.FindResource("MediaSourceMenuSeparator") });
        music.Children.Add(Source(Loc.T("重新启动网易云音乐", "Restart NetEase Cloud Music"), false, "action"));
        var musicFrame = new Border { Child = music, Background = Brush("popup"), BorderBrush = Brush("popupBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = frame.Padding, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            };
        TextElement.SetForeground(musicFrame, new SolidColorBrush((Color)ColorConverter.ConvertFromString((string)Program.GetProperty(look, "Primary")!)));
        TextElement.SetFontFamily(musicFrame, (FontFamily)_deck.FindResource("FontPanel"));
        var both = new StackPanel { Orientation = Orientation.Horizontal, Children = { frame, musicFrame } };
        var host = new Border { Child = both, Background = Brush("surface"), Padding = new Thickness(12) };
        host.Resources.MergedDictionaries.Add(_deck.Resources);
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize));
        await Settle();
        host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
        const double scale = 2;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(host); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, "weather-w6-cities-menu.png"));
        Console.WriteLine("weather-w6-cities-menu");
        await Align("weather-w6-cities-menu", frame, host);
        // The music sources' menu beside it shares the rows' style only: measured for comparison, not in the weather summary.
        await Align("weather-w6-music-menu-compare", musicFrame, host, summary: false);
        host.Child = null;
    }

    // An element of the page by its accessible name.
    private static FrameworkElement? FindNamed(DependencyObject parent, params string[] names)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child) continue;
            if (names.Contains(System.Windows.Automation.AutomationProperties.GetName(child))) return child;
            if (FindNamed(child, names) is { } found) return found;
        }
        return null;
    }

    // Where the left column's parts lie, in DIPs from the panel's left edge (the page lies 16 in): the warning's box, the column's
    // content, the line between the columns and the right column; the rain bars against the readings' line; the chart's size.
    private readonly StringBuilder _layout = new();
    private void LayoutReport(FrameworkElement view, string name)
    {
        view.UpdateLayout();
        FrameworkElement? Find(DependencyObject parent, Func<FrameworkElement, bool> match)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child || !child.IsVisible) continue;
                if (match(child)) return child;
                if (Find(child, match) is { } found) return found;
            }
            return null;
        }
        double side = ((FrameworkElement)view.Parent).Margin.Left;
        Rect At(FrameworkElement element) { var r = element.TransformToAncestor(view).TransformBounds(new Rect(element.RenderSize)); r.Offset(side, 0); return r; }
        string Name(FrameworkElement element) => System.Windows.Automation.AutomationProperties.GetName(element);
        var column = Find(view, element => element is Grid { Width: > 0 } grid && Grid.GetColumn(grid) == 0 && grid.RowDefinitions.Count == 5);
        var line = Find(view, element => element is Border && Grid.GetColumn(element) == 2 && element.Parent == view);
        var pane = Find(view, element => Grid.GetColumn(element) == 4 && element.Parent == view);
        var warning = column is null ? null : Find(column, element => element is Button { Content: Border { Height: 24 } });
        var rain = Find(view, element => Name(element) is "未来两小时降水强度" or "Precipitation in the next two hours");
        var readings = column is null ? null : Find(column, element => element is Border { BorderThickness.Top: 1 });
        var chart = Find(view, element => Name(element) is "逐小时的气温与降水概率" or "Hourly temperature and chance of precipitation");
        var text = new StringBuilder($"[{name}]");
        if (column is not null) text.Append(CultureInfo.InvariantCulture, $" column {At(column).Left:0.##}..{At(column).Right:0.##} (width {column.ActualWidth:0.##})");
        if (line is not null) text.Append(CultureInfo.InvariantCulture, $"; line at {At(line).Left:0.##}, {At(line).Left - At(column!).Right:0.##} after the column");
        if (pane is not null && line is not null) text.Append(CultureInfo.InvariantCulture, $"; right column from {At(pane).Left:0.##}, {At(pane).Left - At(line).Right:0.##} after the line, {pane.ActualWidth:0.##} wide");
        if (warning is not null) text.Append(CultureInfo.InvariantCulture, $"; warning box {At(warning).Left:0.##}..{At(warning).Right:0.##}");
        if (rain is not null && readings is not null) text.Append(CultureInfo.InvariantCulture, $"; rain bars end {At(rain).Bottom:0.##}, readings' line {At(readings).Top:0.##}: {At(readings).Top - At(rain).Bottom:0.##} apart");
        if (chart is not null) text.Append(CultureInfo.InvariantCulture, $"; chart {chart.ActualWidth:0.##} x {chart.ActualHeight:0.##}");
        // "现在" against the switch: their tops and bottoms.
        var back = Find(view, element => element is Button && Name(element) is "回到现在" or "Back to now");
        var switches = Find(view, element => element is Border { Child: Grid grid } && grid.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>().Any());
        if (back is not null && switches is not null)
            text.Append(CultureInfo.InvariantCulture, $"; 现在 {At(back).Top:0.##}..{At(back).Bottom:0.##} ({(back.IsEnabled ? "on" : "faded")}), switch {At(switches).Top:0.##}..{At(switches).Bottom:0.##}");
        _layout.AppendLine(text.ToString());
    }

    // The collapsed part as each choice makes it, and the two alerts on the island, each on a capsule.
    private async Task WeatherCollapsed()
    {
        const double scale = 3;
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetProperty("Main", Program.Any)!.GetValue(null)!;
        string Ink(string name) => (string)Program.GetProperty(look, name)!;
        string Hex(string key) => (string)Program.Call(look, "Hex", [typeof(string)], key)!;
        var shots = new List<(string Name, FrameworkElement Content)>();
        FrameworkElement Badge(bool city, bool condition, bool feels, double temperature = 13, int code = 2)
        {
            var prefs = _settings.Weather.Copy();
            prefs.CompactCity = city; prefs.CompactCondition = condition; prefs.CompactFeelsLike = feels;
            var type = Type.GetType("BrimDeck.CompactWeatherBadge, BrimDeck")!;
            return (FrameworkElement)type.GetMethod("Build", Program.Any)!.Invoke(null, [Loc.T("五常街道 · 余杭区", "San Francisco · California"), temperature, (double?)12.0, (int?)code, true, prefs, 1.0, Ink("Primary"), Ink("Secondary"), Activator.CreateInstance(Type.GetType("BrimDeck.WeatherInks, BrimDeck")!, Program.Any, null, [look], null), 1.0])!;
        }
        shots.Add(("collapsed-default", Badge(false, false, false)));
        shots.Add(("collapsed-place-condition", Badge(true, true, false)));
        shots.Add(("collapsed-feels", Badge(false, false, true)));
        shots.Add(("collapsed-extreme", Badge(true, true, false, -18, 75)));
        foreach (var (name, content) in shots)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // The capsule's clock, centred by its ink as the island's own is.
            var clock = (FrameworkElement)Type.GetType("BrimDeck.WeatherInkText, BrimDeck")!.GetMethod("Of", Program.Any)!.Invoke(null, ["14:20", 12.5, Ink("Secondary"), null])!;
            clock.Height = 16;
            row.Children.Add(clock);
            content.Margin = new Thickness(14, 0, 0, 0);
            row.Children.Add(content);
            var capsule = new Border { Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(Hex("surface"))), CornerRadius = new CornerRadius(16), Height = 32, Padding = new Thickness(14, 0, 14, 0), Child = row };
            var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x24, 0x2C, 0x44)), Padding = new Thickness(16), Child = capsule };
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
            await Settle();
            host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(host); bitmap.Freeze();
            Write(bitmap, Path.Combine(output, "weather-" + name + ".png"));
            Console.WriteLine("weather-" + name);
            await Align("weather-" + name, host, host);
        }

        await WeatherBar();

        // The alerts as notices of BrimDeck's own on the island, at level 2 (shown once).
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        var island = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        var swatch = (Func<WarningTone, string>)Delegate.CreateDelegate(typeof(Func<WarningTone, string>), Type.GetType("BrimDeck.WeatherNotices, BrimDeck")!.GetMethod("Swatch", Program.Any)!);
        var ink = (Func<WarningTone, string>)Delegate.CreateDelegate(typeof(Func<WarningTone, string>), Type.GetType("BrimDeck.WeatherNotices, BrimDeck")!.GetMethod("Ink", Program.Any)!);
        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule })
        {
            _settings.Style = style; Refresh();
            await Settle();
            var window = (Window)Activator.CreateInstance(island, Program.Any, null, [_deck, app], null)!;
            void Alert(string name, string title, string glow, string tint, string icon, NoticeCategory category, double time)
            {
                var notice = new Notice { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("weather"), AppName = Loc.T("天气", "Weather"), Title = title, IconRef = icon,
                    Glow = glow, Ink = tint, Category = category, ReceivedAt = _now, CreatedAt = _now };
                var item = new AttentionItem { Lane = "main", Kind = AttentionKind.Notice, Key = notice.Id, Payload = notice, Level = NoticeLevel.Glow, Duration = TimeSpan.FromSeconds(6), Style = _settings.NoticeStyles.For(NoticeLevel.Glow) };
                Program.SetField(window, "_item", item);
                Program.Call(window, "Layout", []); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], scale);
                Program.Call(window, "StartMotion", []);
                if (Program.Field(window, "_liquid") is not null) Program.Call(window, "Step", [typeof(double)], (double)Program.Field(window, "_start")! + time);
                var stage = (FrameworkElement)window.Content;
                var size = new Size(window.Width, window.Height);
                stage.Measure(size); stage.Arrange(new Rect(size)); stage.UpdateLayout();
                var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                picture.Render(stage); picture.Freeze();
                Program.Call(window, "StopMotion", []);
                Write(picture, Path.Combine(output, $"weather-alert-{name}-{style.ToString().ToLowerInvariant()}.png"));
                Align($"weather-alert-{name}-{style.ToString().ToLowerInvariant()}", stage, stage).GetAwaiter();
                Console.WriteLine($"weather-alert-{name}-{style}");
            }
            Alert("rain", Loc.T("25 分钟后有雨", "Rain in 25 min"), NoticeStyle.Swatches[0], "accent", "glyph:cloud", NoticeCategory.Info, .12);
            Alert("yellow", Loc.T("大风黄色预警", "Yellow warning: Gale"), swatch(WarningTone.Yellow), ink(WarningTone.Yellow), "glyph:warning", NoticeCategory.Warning, .12);
            Alert("orange", Loc.T("寒潮橙色预警", "Orange warning: Cold wave"), swatch(WarningTone.Orange), ink(WarningTone.Orange), "glyph:warning", NoticeCategory.Warning, .12);
            Alert("red", Loc.T("暴雪红色预警", "Red warning: Blizzard"), swatch(WarningTone.Red), ink(WarningTone.Red), "glyph:warning", NoticeCategory.Warning, .12);
            window.Close();
        }
        _settings.Style = CompactStyle.Notch; Refresh();
    }

    // The island's own collapsed row with the clock and the weather part, on the notch and the capsule, each choice of the part, a
    // night with the moon and a cold day: the ink of the clock's digits and of each piece of the weather part against the row's
    // middle line, written to weather-bar-align.txt. App.Exiting keeps the background reading from starting; the part shows an
    // invented reading (MainWindow.ReadingShown).
    private async Task WeatherBar()
    {
        const double scale = 4;
        Program.SetProperty(app, "Exiting", true);
        var saved = (_settings.Style, _settings.NotchWeather, _settings.CapsuleWeather, _settings.NotchClock, _settings.CapsuleClock, _settings.NotchNotices, _settings.CapsuleNotices,
            _settings.NotchTransfer, _settings.CapsuleTransfer, _settings.NotchAgenda, _settings.CapsuleAgenda, _settings.Weather.Copy());
        _settings.NotchWeather = true; _settings.CapsuleWeather = true; _settings.NotchClock = true; _settings.CapsuleClock = true;
        _settings.NotchNotices = false; _settings.CapsuleNotices = false; _settings.NotchTransfer = false; _settings.CapsuleTransfer = false;
        _settings.NotchAgenda = false; _settings.CapsuleAgenda = false;
        var readingType = Type.GetType("BrimDeck.WeatherLive+Reading, BrimDeck")!;
        object Reading(double temperature, int code, bool day) => Activator.CreateInstance(readingType, [Loc.T("五常街道 · 余杭区 · 杭州市", "Mission · San Francisco · California"), temperature, (double?)(temperature - 1), (int?)code, day, DateTimeOffset.UtcNow])!;
        var report = new StringBuilder();
        double worst = 0;
        _deck.SetExpanded(false, true);
        foreach (var style in new[] { CompactStyle.Capsule, CompactStyle.Notch })
            foreach (var (name, temperature, code, day, city, condition, feels) in new[]
            {
                ("default", 13.0, 2, true, false, false, false), ("night", 8.0, 0, false, false, false, false), ("place-condition", 13.0, 2, true, true, true, false),
                ("feels", 13.0, 2, true, false, false, true), ("cold", -18.0, 75, true, true, true, false)
            })
            {
                _settings.Style = style;
                _settings.Weather.CompactCity = city; _settings.Weather.CompactCondition = condition; _settings.Weather.CompactFeelsLike = feels;
                Program.SetProperty(_deck, "ReadingShown", Reading(temperature, code, day));
                Refresh(); await Settle(); Refresh(); await Settle();
                string shot = $"weather-bar-{style.ToString().ToLowerInvariant()}-{name}";
                await Save(shot, 3);
                var picture = new InkPicture(_stage, scale);
                Rect Bounds(FrameworkElement element) => element.TransformToAncestor(_stage).TransformBounds(new Rect(element.RenderSize));
                FrameworkElement? Find(DependencyObject parent, Func<FrameworkElement, bool> match)
                {
                    for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    {
                        if (VisualTreeHelper.GetChild(parent, i) is not FrameworkElement child || !child.IsVisible) continue;
                        if (match(child)) return child;
                        if (Find(child, match) is { } found) return found;
                    }
                    return null;
                }
                var clock = Find(_stage, element => element.GetType().Name == "ClockFace");
                var badge = Find(_stage, element => element is StackPanel { Orientation: Orientation.Horizontal } panel && panel.Children.OfType<FrameworkElement>().Any(child => child.GetType().Name == "WeatherIcon"));
                if (clock is null || badge is null) { report.AppendLine($"{shot}: the clock or the weather part is not on the row"); continue; }
                // The row's middle line: the middle of the region the part lies in (MainWindow.CompactRegion).
                var region = Bounds((FrameworkElement)VisualTreeHelper.GetParent(badge));
                double line = region.Top + region.Height / 2;
                report.AppendLine(CultureInfo.InvariantCulture, $"[{shot}] row {region.Top:0.00}..{region.Bottom:0.00} middle {line:0.00}");
                void Part(string label, FrameworkElement element)
                {
                    if (picture.Ink(Bounds(element)) is not { } ink) { report.AppendLine($"   {label,-18} no ink"); return; }
                    double centre = (ink.Top + ink.Bottom) / 2, off = centre - line;
                    worst = Math.Max(worst, Math.Abs(off));
                    report.AppendLine(CultureInfo.InvariantCulture, $"   {label,-18} ink {ink.Top:0.00}..{ink.Bottom:0.00} centre {centre:0.00}  off {(off >= 0 ? "+" : "")}{off:0.00}{(Math.Abs(off) > .5 ? "  !" : "")}");
                }
                Part("clock", clock);
                foreach (var piece in ((StackPanel)badge).Children.OfType<FrameworkElement>())
                {
                    string label = piece.GetType().Name == "WeatherIcon" ? "icon" : Find(piece, element => element is TextBlock) is TextBlock text ? "T:" + new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text : piece.GetType().Name;
                    Part(label, piece);
                }
            }
        report.Insert(0, string.Create(CultureInfo.InvariantCulture, $"The clock and the weather part on the collapsed row: the worst part is {worst:0.00} DIP off the row's middle line.\n"));
        File.WriteAllText(Path.Combine(output, "weather-bar-align.txt"), report.ToString());
        Console.WriteLine("weather-bar-align");
        Program.SetProperty(_deck, "ReadingShown", null);
        (_settings.Style, _settings.NotchWeather, _settings.CapsuleWeather, _settings.NotchClock, _settings.CapsuleClock, _settings.NotchNotices, _settings.CapsuleNotices,
            _settings.NotchTransfer, _settings.CapsuleTransfer, _settings.NotchAgenda, _settings.CapsuleAgenda, var weather) = saved;
        _settings.Weather = weather;
        Refresh();
        Program.SetProperty(app, "Exiting", false);
    }

    // The settings page laid out as SettingsPage draws it, for the alignment check of its rows.
    private async Task WeatherSettingsAlign()
    {
        _settings.Theme = SettingsTheme.Dark;
        var window = new SettingsWindow(app);
        window.ShowPage(24);
        var root = window.RootVisual;
        var resources = window.Resources;
        window.Content = null;
        root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(960, 1320)); root.Arrange(new Rect(0, 0, 960, 1320));
        await Settle();
        root.UpdateLayout();
        // The page's own rows, not the window's list of pages.
        await Align("weather-settings", (FrameworkElement)Program.Field(window, "_content")!, root);
        // The planner's page for comparison: its title row "收起时显示" with a button after it and its outlined buttons are the
        // settings window's own (SectionTitle, ActionButton), as on the weather page.
        window.ShowPage(23);
        root.Measure(new Size(960, 1320)); root.Arrange(new Rect(0, 0, 960, 1320));
        await Settle();
        root.UpdateLayout();
        await Align("weather-settings-compare-agenda", (FrameworkElement)Program.Field(window, "_content")!, root, summary: false);
        // The line under "使用当前位置" as the maintainer saw it, made by the page's own text helper, at 150 % and 400 %: whether
        // its characters keep one face, one size and one baseline.
        foreach (var mode in new[] { TextFormattingMode.Ideal, TextFormattingMode.Display })
            foreach (var scale in new[] { 1.5, 4.0 })
            {
                var block = (TextBlock)Program.Call(window, "TextLine", [typeof(string), typeof(double), typeof(string), typeof(FontWeight?)],
                    Loc.T("温州市 新北 · 按网络地址估计", "Wenzhou Xinbei · Estimated from the network address"), 11.5, "#A1A1AA", null)!;
                var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x18)), Padding = new Thickness(6), Child = block };
                TextOptions.SetTextFormattingMode(host, mode);
                host.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(host.ActualWidth * scale), (int)Math.Ceiling(host.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(host); bitmap.Freeze();
                string name = $"weather-settings-located-{mode.ToString().ToLowerInvariant()}-{scale * 100:0}";
                Write(bitmap, Path.Combine(output, name + ".png"));
                // Which face each character is drawn in, from the text's own glyph runs.
                if (mode == TextFormattingMode.Ideal && scale == 4.0)
                {
                    var faces = new StringBuilder();
                    void Runs(Drawing? drawing)
                    {
                        if (drawing is DrawingGroup group) foreach (var child in group.Children) Runs(child);
                        else if (drawing is GlyphRunDrawing run)
                            faces.AppendLine(CultureInfo.InvariantCulture, $"'{new string([.. run.GlyphRun.Characters])}'  {run.GlyphRun.GlyphTypeface.FamilyNames.Values.FirstOrDefault()} {run.GlyphRun.FontRenderingEmSize * 72 / 96:0.##}pt  baseline y {run.GlyphRun.BaselineOrigin.Y:0.##}");
                    }
                    Runs(VisualTreeHelper.GetDrawing(block));
                    File.WriteAllText(Path.Combine(output, "weather-settings-located-runs.txt"), faces.ToString());
                }
                Console.WriteLine(name);
            }
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }

    // The window that adds a city: its own scenes (AddCityScene.cs).
    private Task WeatherAddCity() => AddCityScenes();

    // ---- Invented weather ----

    private static string Hour(DateTime time) => time.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    private static WeatherSnapshot Base(string name, double temperature, int code, string zone = "")
    {
        var snapshot = new WeatherSnapshot
        {
            Name = name, Today = "2026-11-25", CityKey = "scene", TimeZoneId = zone, UtcOffsetMinutes = 480, FetchedAt = WeatherNow.AddMinutes(-15),
            Current = new CurrentPart { ObservedAt = WeatherNow.AddMinutes(-20), Temperature = temperature, FeelsLike = temperature - 1, Humidity = 58, WindKmh = 14, WindDirDeg = 45, WindScale = 3,
                PressureHpa = 1021, Uv = 2, Code = code, IsDay = true }
        };
        // As Xiaomi Weather joins them: the footer names the daily forecast's source alone.
        snapshot.Sources["Current"] = Loc.T("中国天气网 + 小米天气", "China Weather + Xiaomi Weather"); snapshot.Sources["Daily"] = Loc.T("小米天气", "Xiaomi Weather");
        return snapshot;
    }

    private static HourPoint[] Hours(int[] temperatures, Func<int, int> code, Func<int, int?>? chance = null)
    {
        var start = new DateTime(2026, 11, 25, 14, 0, 0);
        return Enumerable.Range(0, temperatures.Length).Select(i => new HourPoint
        {
            Time = Hour(start.AddHours(i)), Temperature = temperatures[i], Code = code(i), RainProb = chance?.Invoke(i) ?? 0,
            WindKmh = 18, WindDirDeg = 45, Aqi = 40, Humidity = 60 + i % 5
        }).ToArray();
    }

    private static DayPoint[] Days(double yesterday = 18)
    {
        var days = new List<DayPoint> { new() { Date = "2026-11-24", HighC = yesterday, LowC = 9 } };
        (int Code, int? Night, double High, double Low, int? Chance)[] rows =
        [
            (2, 2, 15, 7, 10), (61, 61, 12, 8, 60), (3, 3, 13, 8, 20), (0, 0, 16, 5, 0), (0, 0, 17, 4, 0), (2, 61, 15, 9, 40), (63, 63, 13, 10, 80),
            (2, 2, 14, 8, 10), (3, 3, 12, 6, 20), (0, 0, 11, 3, 0), (0, 0, 12, 2, 0), (1, 2, 13, 4, 10), (61, 3, 10, 5, 70), (3, 3, 9, 4, 20)
        ];
        for (int i = 0; i < rows.Length; i++)
        {
            var (code, night, high, low, chance) = rows[i];
            var date = new DateTime(2026, 11, 25).AddDays(i);
            days.Add(new DayPoint
            {
                Date = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Code = code, NightCode = night, HighC = high, LowC = low, RainProb = chance,
                Sunrise = Hour(date.AddHours(6).AddMinutes(34)), Sunset = Hour(date.AddHours(16).AddMinutes(59)), WindMaxKmh = 14, WindDirDeg = 135, MoonPhase = i == 0 ? Loc.T("盈凸月", "Waxing gibbous") : null
            });
        }
        return [.. days];
    }

    private static AirPart Air(int aqi) => new()
    {
        Aqi = aqi, Standard = "cn-mee", Level = WeatherCodes.AqiBand(aqi),
        Pollutants = new() { ["pm2p5"] = 28, ["pm10"] = 51, ["o3"] = 62, ["no2"] = 24, ["so2"] = 5, ["co"] = .6 }
    };

    private static IndexItem[] Indices() =>
    [
        new() { Type = "3", Category = Loc.T("较冷", "Cool"), Text = Loc.T("建议着厚外套加毛衣等服装。", "A thick coat over a sweater.") },
        new() { Type = "1", Category = Loc.T("较适宜", "Fair"), Text = Loc.T("请适当减少运动时间。", "Keep outdoor exercise short.") },
        new() { Type = "2", Category = Loc.T("较适宜", "Fair"), Text = "" },
        new() { Type = "14", Category = Loc.T("适宜", "Good"), Text = "" },
        new() { Type = "9", Category = Loc.T("较易发", "Likely"), Text = "" },
        new() { Type = "7", Category = Loc.T("不易发", "Unlikely"), Text = "" }
    ];

    private static WeatherSnapshot SampleWeather()
    {
        var s = Base(Loc.T("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国", "Wuchang · Yuhang · Hangzhou · Zhejiang · China"), 13, 2);
        // 72 hours ahead, the source's last.
        s.Hours = Hours([13, 12, 12, 11, 10, 10, 9, 9, 8, 8, 8, 8, 7, 7, 7, 7, 7, 7, 8, 9, 10, 12, 13, 14,
            14, 13, 12, 11, 10, 9, 9, 8, 8, 7, 7, 6, 6, 6, 6, 6, 7, 8, 10, 12, 13, 14, 15, 15,
            15, 14, 13, 12, 11, 10, 9, 9, 8, 8, 8, 7, 7, 7, 7, 7, 8, 9, 11, 13, 14, 15, 16, 16], i => i >= 4 ? 0 : 2);
        s.Days = Days();
        s.Air = Air(45);
        s.Indices = Indices();
        // Yesterday's hours and today's before now, as the source or this PC gave them.
        int[] earlier = [9, 9, 8, 8, 8, 7, 7, 7, 8, 10, 12, 14, 15, 16, 16, 15, 14, 13, 12, 11, 10, 10, 9, 9,
            8, 8, 8, 7, 7, 7, 7, 7, 8, 10, 11, 12, 13, 13];
        var midnight = new DateTime(2026, 11, 24);
        s.Earlier = [.. earlier.Select((value, i) => new HourPoint { Time = Hour(midnight.AddHours(i)), Temperature = value, Code = i < 7 ? 2 : i < 9 ? 3 : 2, RainProb = 0, Humidity = 70 })];
        return s;
    }

    private static WeatherSnapshot FirstUse()
    {
        var s = SampleWeather();
        s.Name = Loc.T("杭州市 · 浙江省 · 中国", "Hangzhou · Zhejiang · China");
        return s;
    }

    // Rain now, with the next two hours' amounts given span by span.
    private static WeatherSnapshot RainOf(double[] amounts, int span, bool abroad = false)
    {
        var s = Rain();
        if (abroad) s.Name = Loc.T("巴黎 · 法兰西岛 · 法国", "Paris · Ile-de-France · France");
        s.MinuteSummary = "";
        s.Minutes = [.. amounts.Select((value, i) => new MinutePoint { Time = WeatherNow.AddMinutes(i * span).ToString("yyyy-MM-ddTHH:mmzzz", CultureInfo.InvariantCulture), Precip = value, SpanMinutes = span })];
        return s;
    }

    private static WeatherSnapshot Rain()
    {
        var s = Base(Loc.T("五常街道 · 余杭区 · 杭州市 · 浙江省 · 中国", "Wuchang · Yuhang · Hangzhou · Zhejiang · China"), 12, 3);
        s.Current.Humidity = 86; s.Current.WindKmh = 22; s.Current.WindScale = 4;
        int[] chances = [70, 90, 80, 50, 30, 15, 10];
        s.Hours = Hours([12, 11, 11, 10, 10, 9, 9, 9, 8, 8, 8, 7, 7, 7, 7, 7, 7, 7, 8, 9, 10, 12, 13, 13], i => i < 3 ? 61 : i < 6 ? 3 : i < 18 ? 0 : 0, i => i < chances.Length ? chances[i] : 0);
        double[] heights = [0, 0, 0, 0, 0, .05, .1, .15, .22, .3, .35, .32, .28, .24, .2, .16, .12, .1, .07, .05, 0, 0, 0, 0];
        s.Minutes = [.. heights.Select((value, i) => new MinutePoint { Time = WeatherNow.AddMinutes(i * 5).ToString("yyyy-MM-ddTHH:mmzzz", CultureInfo.InvariantCulture), Precip = value, SpanMinutes = 5 })];
        s.Days = Days();
        s.Air = Air(32);
        return s;
    }

    private static WarningItem Warn(string type, string level, string text, string instruction, int minutesAgo, string sender = "") => new()
    {
        Type = type, Level = level, Text = text, Instruction = instruction, IssuedAt = WeatherNow.AddMinutes(-minutesAgo), ExpireTime = WeatherNow.AddHours(20), Sender = sender
    };

    private static WeatherSnapshot Warning()
    {
        var s = SampleWeather();
        s.Days[1].LowC = 4;
        s.Current.WindScale = 5; s.Current.WindDirDeg = 0; s.Current.Humidity = 52;
        s.Warnings =
        [
            Warn(Loc.T("大风", "Gale"), "yellow",
                Loc.T("大风黄色预警信号：受强冷空气影响，预计今天傍晚到明天上午，全市有 7～8 级偏北大风，钱塘江沿岸、湖区和高山地区可达 9 级。杭州市气象台 11 月 25 日 13 时 40 分发布。",
                    "Gale yellow warning: with a strong cold air mass, northerly winds of force 7 to 8 are expected across the city from this evening to tomorrow morning, reaching force 9 along the river, the lakes and in the hills."),
                Loc.T("请关好门窗，加固围板、棚架、广告牌等容易被风吹动的搭建物；行人尽量少骑自行车，不要在广告牌、临时搭建物下面逗留；水上作业和过往船舶回港避风。",
                    "Close doors and windows and secure hoardings, frames and signs; avoid cycling and do not stay under signs or temporary structures; boats should return to port."), 40,
                Loc.T("杭州市气象台", "Hangzhou Meteorological Observatory")),
            Warn(Loc.T("寒潮", "Cold wave"), "blue", Loc.T("预计未来 48 小时内最低气温下降 8 ℃ 以上。", "Temperatures are expected to fall by more than 8 °C within 48 hours."), "", 90)
        ];
        s.Sources["Warning"] = "test";
        return s;
    }

    private static WeatherSnapshot Stale()
    {
        var s = SampleWeather();
        s.FetchedAt = WeatherNow.AddMinutes(-135);
        s.Current.Temperature = 14; s.Current.FeelsLike = 13; s.Current.Humidity = 55;
        s.Air = Air(48);
        s.Days = [.. s.Days.Take(8)];
        return s;
    }

    // A source with few readings: no air quality, no minutes, no indices, no chance of precipitation, few details.
    private static WeatherSnapshot Sparse()
    {
        var s = Base(Loc.T("朝阳区 · 北京市 · 中国", "Austin · Travis County · Texas · United States"), 2, 0);
        s.Current = new CurrentPart { Temperature = 2, Code = 0, IsDay = true, Humidity = 30 };
        s.Hours = [.. Hours([2, 2, 1, 1, 0, -1, -2, -2, -3, -3, -4, -4, -4, -5, -5, -5, -4, -3, -1, 0, 1, 2, 3, 3], i => 0).Select(hour => { hour.RainProb = null; hour.Aqi = null; hour.WindKmh = null; hour.Humidity = null; return hour; })];
        s.Days = [.. Days().Take(5).Select(day => { day.RainProb = null; day.Sunrise = day.Sunset = null; day.MoonPhase = null; return day; })];
        s.Sources.Clear(); s.Sources["Current"] = "Open-Meteo";
        return s;
    }

    private static WeatherSnapshot Extreme()
    {
        var s = Base(Loc.T("巴音布鲁克镇 · 和静县 · 巴音郭楞蒙古自治州 · 新疆维吾尔自治区 · 中国", "Bayanbulak Town · Hejing County · Bayingolin Mongol Autonomous Prefecture · Xinjiang · China"), -18, 75);
        s.Current.FeelsLike = -27; s.Current.Humidity = 85; s.Current.WindKmh = 45; s.Current.WindDirDeg = 315; s.Current.WindScale = 6;
        s.Current.DewPointC = -21; s.Current.WindGustKmh = 70; s.Current.VisibilityKm = .8; s.Current.CloudPercent = 100; s.Current.Uv = 0;
        int[] chances = [100, 100, 100, 95, 90, 90, 85, 80, 80, 70, 70, 60, 60, 50, 40, 40, 30, 30, 20, 20, 10, 10, 0, 0];
        s.Hours = Hours([-18, -19, -20, -20, -21, -21, -22, -23, -23, -24, -24, -24, -24, -24, -24, -23, -22, -20, -19, -17, -16, -15, -14, -14], i => i < 18 ? 75 : 3, i => chances[i]);
        foreach (var hour in s.Hours) hour.Aqi = 480;
        s.Minutes = [.. Enumerable.Range(0, 24).Select(i => new MinutePoint { Time = WeatherNow.AddMinutes(i * 5).ToString("yyyy-MM-ddTHH:mmzzz", CultureInfo.InvariantCulture), Precip = .3 + .1 * Math.Sin(i / 3.0), SpanMinutes = 5 })];
        var days = Days(-20);
        foreach (var day in days.Skip(1)) { day.HighC -= 27; day.LowC -= 31; day.Code = day.Code is 0 ? 0 : 75; day.NightCode = day.Code; day.Sunrise = day.Date + "T09:15"; day.Sunset = day.Date + "T18:40"; }
        s.Days = days;
        s.Air = new AirPart { Aqi = 500, Standard = "cn-mee", Pollutants = new() { ["pm2p5"] = 480, ["pm10"] = 600, ["o3"] = 8, ["no2"] = 75, ["so2"] = 40, ["co"] = 3.2 } };
        s.Warnings =
        [
            Warn(Loc.T("道路结冰", "Icy roads"), "yellow", Loc.T("预计未来 24 小时内将出现对交通有影响的道路结冰。", "Icy roads affecting traffic are expected within 24 hours."), "", 300),
            Warn(Loc.T("暴雪", "Blizzard"), "red", Loc.T("过去 6 小时降雪量已达 15 毫米以上，且降雪将持续。", "More than 15 mm of snow fell in the past 6 hours and it will go on."),
                Loc.T("必要时停课停业，关闭道路，做好防寒保暖。", "Close schools and roads where needed; keep warm."), 30),
            Warn(Loc.T("寒潮", "Cold wave"), "orange", Loc.T("预计 24 小时内最低气温下降 12 ℃ 以上。", "Temperatures are expected to fall by more than 12 °C within 24 hours."), "", 120)
        ];
        s.Sources["Warning"] = "test";
        return s;
    }
}
