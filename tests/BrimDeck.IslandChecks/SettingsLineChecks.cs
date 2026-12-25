using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;

// dotnet run -c Release --project tests/BrimDeck.IslandChecks -- settings-lines [folder]
// Read the rendered pixels on either side of the gap, independently of the layout's font metrics.
internal static class SettingsLineChecks
{
    public static int Run(string? folder = null)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // Match App.xaml's implicit TextBlock style so single-line controls that forget TextWrapping.NoWrap fail here too.
        var wrap = new Style(typeof(TextBlock));
        wrap.Setters.Add(new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap));
        app.Resources[typeof(TextBlock)] = wrap;

        int failures = 0;
        foreach (bool dark in new[] { false, true })
        foreach (double dpi in new[] { 1d, 1.25, 1.5, 1.75, 2 })
        {
            var palette = new SettingsPalette(dark);
            var dot = new Ellipse { Width = 7, Height = 7, Fill = UI.Brush(palette.Positive) };
            var text = UI.Line("", 12.5, palette.Secondary);
            text.FontFamily = UI.PanelFont;
            var root = new Border { Background = UI.Brush(palette.Surface), UseLayoutRounding = true, SnapsToDevicePixels = true,
                Child = new MarkedLine(dot, text, 6), Width = 160, Height = 30 };
            VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
            foreach (string word in new[] { "已安装", "已启用", "未安装", "正在卸载…", "Installed", "On" })
            {
                text.Text = word;
                root.Measure(new Size(160, 30));
                root.Arrange(new Rect(root.DesiredSize));
                root.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
                int width = (int)Math.Round(root.ActualWidth * dpi), height = (int)Math.Round(root.ActualHeight * dpi);
                var image = new RenderTargetBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                image.Render(root);
                var bytes = new byte[width * height * 4];
                image.CopyPixels(bytes, width * 4, 0);
                int gap = (int)Math.Round(10 * dpi);
                double mark = Middle(bytes, width, height, 0, gap, 0), letters = Middle(bytes, width, height, gap, width, 0);
                if (Math.Abs(mark - letters) <= .55 && Math.Abs(mark - height / 2d) <= .6) continue;
                Console.Error.WriteLine($"{word} {dpi:P0} dark={dark}: mark {mark:F2}, text {letters:F2}, row {height / 2d:F2}");
                failures++;
            }
        }
        failures += CheckPickChips(folder);
        failures += CheckLoginFiles();
        Console.WriteLine($"Settings status lines: {failures} failures");
        return failures == 0 ? 0 : 1;
    }

    private static int CheckLoginFiles()
    {
        var folder = Directory.CreateTempSubdirectory("BrimDeck-LoginRows-");
        try
        {
            var row = Guid.NewGuid();
            var mimo = new BrimDeck.Native.MiMoAccount(folder.FullName);
            BrimDeck.Native.ProtectedFile.WriteText(System.IO.Path.Combine(folder.FullName, "mimo-session.dat"), "original");
            BrimDeck.Native.ProtectedFile.WriteText(System.IO.Path.Combine(folder.FullName, $"mimo-session-{row:N}.dat"), "another");
            mimo.Renew(row, "renewed");
            if (mimo.Read(row) != "renewed" || mimo.Read(Guid.Empty) != "original") return 1;
            mimo.SignOut(row);
            mimo.Renew(row, "late");
            if (mimo.SignedIn(row) || mimo.Read(Guid.Empty) != "original") return 1;
            var doubao = new BrimDeck.Native.DoubaoQuotaAccount(folder.FullName);
            foreach (var id in new[] { ProviderId.Doubao, ProviderId.Dola })
            {
                doubao.Save(id, Guid.Empty, "original");
                doubao.Save(id, row, "another");
                if (doubao.Read(id, row) != "another" || doubao.Read(id, Guid.Empty) != "original") return 1;
                doubao.SignOut(id, Guid.Empty);
                if (doubao.SignedIn(id, Guid.Empty) || doubao.Read(id, row) != "another") return 1;
            }
            var muse = new BrimDeck.Native.MuseAccount(folder.FullName);
            BrimDeck.Native.ProtectedFile.WriteText(System.IO.Path.Combine(folder.FullName, "muse-session.dat"), "original");
            BrimDeck.Native.ProtectedFile.WriteText(System.IO.Path.Combine(folder.FullName, $"muse-session-{row:N}.dat"), "another");
            muse.Renew(row, "renewed");
            if (muse.Read(row) != "renewed" || muse.Read(Guid.Empty) != "original") return 1;
            muse.SignOut(row);
            muse.Renew(row, "late");
            if (muse.SignedIn(row) || muse.Read(Guid.Empty) != "original") return 1;
            Console.WriteLine("Independent MiMo, Doubao, Dola and Muse protected login files passed.");
            return 0;
        }
        finally { folder.Delete(true); }
    }

    private static int CheckNavigation(SettingsWindow window)
    {
        var navigation = (Panel)typeof(SettingsWindow).GetField("_navigation", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        var items = navigation.Children.Cast<UIElement>().ToArray();
        var buttons = items.OfType<Button>().ToArray();
        var gestures = buttons.Single(b => AutomationProperties.GetName(b) == Loc.T("快捷操作", "Quick actions"));
        foreach (var target in new[] { gestures, gestures, buttons[0] })
        {
            target.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (items.SequenceEqual(navigation.Children.Cast<UIElement>()) &&
                buttons.Where(b => b.Tag is "Selected").SequenceEqual([target])) continue;
            Console.Error.WriteLine($"Navigation was rebuilt or selected the wrong button for {AutomationProperties.GetName(target)}.");
            return 1;
        }
        return 0;
    }

    private static int CheckSourceMenus(SettingsWindow window)
    {
        var selector = typeof(SettingsWindow).GetMethod("SourceSelector", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var layer = (Canvas)typeof(SettingsWindow).GetField("_sourceLayer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        int failures = 0;
        foreach (bool quota in new[] { true, false })
        {
            var anchor = (DropDownButton)selector.Invoke(window, [new AppEntry(), quota])!;
            layer.Children.Add(anchor);
            anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Func<ProviderId, string> label = quota ? AppPresets.Name : ProviderCatalog.UsageName;
            var panel = (DockPanel)layer.Children.OfType<Border>().Single().Child;
            var field = panel.Children.OfType<Grid>().Single();
            var input = field.Children.OfType<TextBox>().Single(b => !b.IsReadOnly);
            if (!window.RootVisual.IsAncestorOf(input) || !System.Windows.Input.InputMethod.GetIsInputMethodEnabled(input))
            {
                Console.Error.WriteLine($"Source search quota={quota} needs an IME-enabled field in the settings window.");
                failures++;
            }
            var rows = ((StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content).Children.Cast<UIElement>();
            void Check(string text, params ProviderId[] expected)
            {
                input.Text = text;
                var shown = rows.Where(row => row.Visibility == Visibility.Visible).ToArray();
                var names = shown.OfType<Button>().Select(AutomationProperties.GetName);
                int groups = quota && text.Length == 0 ? expected.Select(ProviderCatalog.Group).Distinct().Count() : 0;
                if (names.SequenceEqual(expected.Select(id => Loc.T("选择 ", "Select ") + label(id))) &&
                    shown.OfType<Border>().Count() == Math.Max(0, groups - 1) &&
                    shown.Length == (expected.Length == 0 ? 1 : expected.Length + groups + Math.Max(0, groups - 1))) return;
                Console.Error.WriteLine($"Source search quota={quota} '{text}': {string.Join(", ", names)}");
                failures++;
            }
            Check("Gemini", ProviderId.Antigravity);
            Check(" CHAT-gPt ", ProviderId.Codex);
            Check("gpt", ProviderId.Codex, ProviderId.Copilot);
            Check("cdx", ProviderId.Codex);
            Check("Anthropic", ProviderId.Claude);
            Check("no-such-source");
            if (quota)
            {
                Check("自定义", ProviderId.Custom);
                Check("DeepSeek", ProviderId.DeepSeek, ProviderId.Dsh);
                Check("Hermes");
            }
            else
            {
                Check("自定义");
                Check("DeepSeek", ProviderId.Dsh);
                Check("Hermes", ProviderId.Hermes);
            }
            anchor.CloseMenu!();
            anchor.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (input.Text.Length != 0) failures++;
            Check("", quota ? ProviderCatalog.Sources : ProviderCatalog.UsageSources);
            anchor.CloseMenu!();
            layer.Children.Remove(anchor);
        }
        return failures;
    }

    private static int CheckPickChips(string? folder)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        var pickChip = typeof(SettingsWindow).GetMethod("PickChip", Any)!;
        var expandedName = typeof(SettingsWindow).GetMethod("ExpandedName", Any)!;
        var expandedRoles = typeof(SettingsWindow).GetMethod("ExpandedRoles", Any)!;
        var settings = new DeckSettings();
        var fakeApp = (App)RuntimeHelpers.GetUninitializedObject(typeof(App));
        typeof(App).GetField("<Settings>k__BackingField", Any)!.SetValue(fakeApp, settings);
        typeof(App).GetField("<Prices>k__BackingField", Any)!.SetValue(fakeApp, RuntimeHelpers.GetUninitializedObject(typeof(Pricing)));
        typeof(App).GetField("<Updates>k__BackingField", Any)!.SetValue(fakeApp, RuntimeHelpers.GetUninitializedObject(typeof(AppUpdates)));
        typeof(App).GetField("<Exiting>k__BackingField", Any)!.SetValue(fakeApp, true);

        int failures = 0;
        if (folder is not null) Directory.CreateDirectory(folder);
        foreach (bool dark in new[] { false, true })
        {
            settings.Theme = dark ? SettingsTheme.Dark : SettingsTheme.Light;
            var window = new SettingsWindow(fakeApp);
            try
            {
                failures += CheckNavigation(window);
                failures += CheckSourceMenus(window);
                var copilot = typeof(SettingsWindow).GetMethod("CopilotAccountDetails", Any)!;
                foreach (bool signedIn in new[] { false, true, false })
                {
                    var accountRow = new AppEntry { QuotaSource = ProviderId.Copilot, CopilotAccountId = signedIn ? "selected" : "" };
                    var details = (Grid)copilot.Invoke(window, [accountRow])!;
                    var button = details.Children.OfType<WrapPanel>().Single().Children.OfType<Button>().Single();
                    string expected = signedIn ? Loc.T("退出登录", "Sign out") : Loc.T("登录 Copilot", "Sign in to Copilot");
                    if (button.Content as string == expected) continue;
                    Console.Error.WriteLine($"Copilot account button expected {expected}, got {button.Content}");
                    failures++;
                }
                var palette = new SettingsPalette(dark);
                foreach (double dpi in new[] { 1d, 1.25, 1.5, 1.75, 2 })
                {
                    var refresh = new List<Action>();
                    var cells = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, -8, -8) };
                    var specs = new List<(string Name, ToggleButton Chip)>();
                    foreach (var item in ExpandedMonitor.Order)
                    {
                        string name = (string)expandedName.Invoke(null, [item])!;
                        var roles = (MonitorRole[])expandedRoles.Invoke(null, [item])!;
                        var chip = (ToggleButton)pickChip.Invoke(window, [name, roles, "", refresh])!;
                        chip.IsChecked = item != ExpandedItem.Processes;
                        cells.Children.Add(chip);
                        specs.Add((name, chip));
                    }
                    var heat = (ToggleButton)pickChip.Invoke(window, ["温度", Array.Empty<MonitorRole>(), "", refresh])!;
                    heat.IsChecked = false;
                    cells.Children.Add(heat);
                    specs.Add(("温度", heat));
                    foreach (var update in refresh) update();

                    var host = new Border
                    {
                        Background = UI.Brush(palette.Surface),
                        Padding = new Thickness(12),
                        Width = 760,
                        UseLayoutRounding = true,
                        SnapsToDevicePixels = true,
                        Resources = window.Resources,
                        Child = cells
                    };
                    TextElement.SetFontFamily(host, UI.PanelFont);
                    VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
                    host.Measure(new Size(760, double.PositiveInfinity));
                    host.Arrange(new Rect(host.DesiredSize));
                    host.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });

                    int fullW = (int)Math.Round(host.ActualWidth * dpi), fullH = (int)Math.Round(host.ActualHeight * dpi);
                    var full = new RenderTargetBitmap(fullW, fullH, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                    full.Render(host);
                    if (folder is not null && dpi is 1.0 or 1.25 or 1.5)
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(full));
                        using var stream = File.Create(System.IO.Path.Combine(folder, $"pick-chips-{(dark ? "dark" : "light")}-{dpi * 100:0}.png"));
                        encoder.Save(stream);
                    }

                    var fullBytes = new byte[fullW * fullH * 4];
                    full.CopyPixels(fullBytes, fullW * 4, 0);

                    foreach (var (name, chip) in specs)
                    {
                        var line = (Panel)chip.Content;
                        var dots = (FrameworkElement)VisualTreeHelper.GetChild(line, 0);
                        var label = (FrameworkElement)VisualTreeHelper.GetChild(line, 1);
                        var chipBounds = chip.TransformToAncestor(host).TransformBounds(new Rect(chip.RenderSize));
                        var dotsBounds = dots.TransformToAncestor(host).TransformBounds(new Rect(dots.RenderSize));
                        var labelBounds = label.TransformToAncestor(host).TransformBounds(new Rect(label.RenderSize));

                        int pad = Math.Max(2, (int)Math.Ceiling(2 * dpi));
                        int chipTop = (int)Math.Round(chipBounds.Top * dpi);
                        int chipBottom = (int)Math.Round(chipBounds.Bottom * dpi);
                        int chipLeft = (int)Math.Round(chipBounds.Left * dpi);
                        int chipRight = (int)Math.Round(chipBounds.Right * dpi);
                        double chipMid = (chipTop + chipBottom) / 2d;
                        int bgIdx = ((chipTop + pad) * fullW + (chipLeft + pad)) * 4;
                        int dotLeft = Math.Max(chipLeft + pad, (int)Math.Floor(dotsBounds.Left * dpi) - 1);
                        int dotRight = Math.Min(chipRight - pad, (int)Math.Ceiling(dotsBounds.Right * dpi) + 1);
                        int textLeft = Math.Max(dotRight, (int)Math.Floor(labelBounds.Left * dpi) - 1);
                        int textRight = Math.Min(chipRight - pad, (int)Math.Ceiling(labelBounds.Right * dpi) + 1);

                        double mark = Middle(fullBytes, fullW, fullH, dotLeft, dotRight, bgIdx, chipTop + pad, chipBottom - pad);
                        double letters = Middle(fullBytes, fullW, fullH, textLeft, textRight, bgIdx, chipTop + pad, chipBottom - pad);
                        if (Math.Abs(mark - letters) <= .65 && Math.Abs(mark - chipMid) <= .75 && Math.Abs(letters - chipMid) <= .75) continue;
                        Console.Error.WriteLine($"PickChip {name} {dpi:P0} dark={dark}: mark {mark - chipTop:F2}, text {letters - chipTop:F2}, chip {(chipBottom - chipTop) / 2d:F2}");
                        failures++;
                    }
                }
            }
            finally { try { window.Close(); } catch (ArgumentOutOfRangeException) { } }
        }
        return failures;
    }

    // Weight the antialiased edges by the strongest pixel in each row.
    private static double Middle(byte[] bytes, int width, int height, int left, int right, int bgIdx, int top = 0, int bottom = -1)
    {
        if (bottom < 0) bottom = height;
        double Light(int i) => .2126 * bytes[i + 2] + .7152 * bytes[i + 1] + .0722 * bytes[i];
        double bg = Light(bgIdx);
        var rows = new double[bottom - top];
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                rows[y - top] = Math.Max(rows[y - top], Math.Abs(Light((y * width + x) * 4) - bg));
        double peak = rows.Max();
        if (peak == 0) return double.NaN;
        int first = Array.FindIndex(rows, v => v > .08 * peak), last = Array.FindLastIndex(rows, v => v > .08 * peak);
        return top + (first + 1 - rows[first] / peak + last + rows[last] / peak) / 2;
    }
}
