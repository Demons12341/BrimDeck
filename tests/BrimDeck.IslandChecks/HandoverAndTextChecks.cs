using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// Frame-by-frame offscreen verification for:
//   A) Live PageHandover across all switching cadences + InputInk native-DPI clarity + overflowing Notices/Weather glow continuity.
//   B) Staged BrowserLabel painting with zero WPF-native glyphs on any frame, viewport-first order, ClearType fade-in without post-fade shift.
//   C) CompactShadowView / ClockFace / CompactText caching and Notice bold-title ground rule parity.
// Run with: dotnet run -c Release --project tests/BrimDeck.IslandChecks -- handover
internal static class HandoverAndTextChecks
{
    private static bool HasGlyphs(Drawing? d) => d is GlyphRunDrawing || d is DrawingGroup g && g.Children.Any(HasGlyphs);
    private static bool HasBitmap(Drawing? d) => d is ImageDrawing || d is DrawingGroup g && g.Children.Any(HasBitmap);

    private static double? FirstImagePixelScale(Drawing? d)
    {
        if (d is ImageDrawing img && img.ImageSource is BitmapSource bmp && img.Rect.Width > 0)
            return bmp.PixelWidth / img.Rect.Width;
        if (d is DrawingGroup g)
            foreach (var c in g.Children) if (FirstImagePixelScale(c) is { } s) return s;
        return null;
    }

    internal static void Wait(int ms)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    // WPF can throttle the animation clock of an off-screen window even while its dispatcher
    // runs. Keep requesting frames when sampling a fade or a move between its endpoints.
    private static void WaitFrames(UIElement element, int milliseconds)
    {
        var elapsed = Stopwatch.StartNew();
        do
        {
            element.InvalidateVisual();
            Wait(5);
        } while (elapsed.ElapsedMilliseconds < milliseconds);
    }

    private static void Pump(DispatcherPriority priority)
        => Dispatcher.CurrentDispatcher.Invoke(priority, () => { });

    private static void Settle()
    {
        for (int i = 0; i < 4; i++) Pump(DispatcherPriority.ApplicationIdle);
    }

    private static Style SelectableStyle()
    {
        var style = new Style(typeof(TextBox));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(TextBoxBase.IsReadOnlyProperty, true));
        var ct = new ControlTemplate(typeof(TextBox));
        var sv = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        sv.SetValue(Control.BackgroundProperty, Brushes.Transparent);
        sv.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        ct.VisualTree = sv;
        style.Setters.Add(new Setter(Control.TemplateProperty, ct));
        return style;
    }

    private static List<BrowserLabel> FindLabels(DependencyObject root)
    {
        var list = new List<BrowserLabel>();
        void Walk(DependencyObject node)
        {
            if (node is BrowserLabel lbl) list.Add(lbl);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        return list;
    }

    private static bool IsIdentityTransform(FrameworkElement el)
    {
        if (el.RenderTransformOrigin != new Point(0, 0)) return false;
        var m = el.RenderTransform?.Value ?? Matrix.Identity;
        return Math.Abs(m.M11 - 1) < 1e-4 && Math.Abs(m.M22 - 1) < 1e-4
            && Math.Abs(m.M12) < 1e-4 && Math.Abs(m.M21) < 1e-4
            && Math.Abs(m.OffsetX) < 1e-2 && Math.Abs(m.OffsetY) < 1e-2;
    }

    public static int Run()
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        typeof(BrowserLabel).Assembly.GetType("BrimDeck.InputInk")!
            .GetMethod("Register", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, null);

        int failures = 0;
        void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: {name}{(detail.Length > 0 ? " -- " + detail : "")}");
            if (!ok) failures++;
        }

        CheckLeavingPageKeepsPlace(Check);
        CheckSegmentSlide(Check);
        CheckWeatherStrip(Check);
        CheckHandoverCadences(Check);
        CheckGlowContinuity(Check);
        CheckStagedBrowserLabels(Check);
        CheckNoticeTitleGroundRule(Check);
        CheckShadowAndCompactPerf(Check);

        return failures == 0 ? 0 : 1;
    }

    private static void CheckWeatherStrip(Action<string, bool, string> check)
    {
        var strip = new WeatherPaneStrip(WeatherPane.Hours, 320);
        var hours = new Border();
        var days = new Border();
        var details = new Border();
        strip.Add(WeatherPane.Hours, hours);
        strip.Add(WeatherPane.Days, days);
        strip.Add(WeatherPane.Details, details);
        var window = new Window { Left = -20000, Top = -20000, Width = 320, Height = 200,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Content = strip };
        double X(UIElement part) => part.TranslatePoint(new Point(), strip).X;
        try
        {
            window.Show();
            window.UpdateLayout();
            double home = X(hours);
            strip.Select(WeatherPane.Details, true);
            check("weather skips the middle tab and brings details in from the right",
                strip.Moving && X(details) > X(hours) && X(days) > X(details) && !hours.IsHitTestVisible, "");
            WaitFrames(strip, 70);
            double before = X(hours);
            strip.Select(WeatherPane.Hours, true);
            check("reversing a weather slide keeps the visible position",
                Math.Abs(X(hours) - before) < .01 && X(hours) < X(details), "");
            WaitFrames(strip, Soft.Choose + 120);
            check("only the selected weather pane accepts input after a reversal",
                !strip.Moving && Math.Abs(X(hours) - home) < .01 && hours.IsHitTestVisible &&
                !days.IsHitTestVisible && !details.IsHitTestVisible, "");
            strip.Select(WeatherPane.Details, false);
            strip.Select(WeatherPane.Days, true);
            check("a lower weather tab enters from the left", X(days) < X(details), "");
            strip.Select(WeatherPane.Hours, false);
            check("disabling weather motion cancels the previous slide",
                !strip.Moving && Math.Abs(X(hours) - home) < .01 && hours.IsHitTestVisible, "");
        }
        finally { window.Close(); }
    }

    private static void CheckSegmentSlide(Action<string, bool, string> check)
    {
        var buttons = new[] { 42, 58, 36 }.Select(width => new Button
        {
            Width = width, Height = 24, Content = new Border { Background = Brushes.Transparent }
        }).ToArray();
        var track = AgendaDraw.Segments(PanelTheme.Main, buttons, 0, null, false, fit: true, live: true);
        var slide = (AgendaDraw.SegmentSlide)track.Child;
        var window = new Window { Left = -20000, Top = -20000, Width = 240, Height = 100,
            ShowActivated = false, ShowInTaskbar = false, Content = track };
        try
        {
            window.Show();
            window.UpdateLayout();
            var landed = new List<int>();
            slide.Move(buttons[0], buttons[2], () => landed.Add(2));
            WaitFrames(slide, 50);
            var fill = slide.Children[0];
            slide.Move(buttons[2], buttons[1], () => landed.Add(1));
            check("a second click redirects the same fill before rebuilding the list",
                landed.Count == 0 && slide.Children.Count == 2 && ReferenceEquals(fill, slide.Children[0]), "");
            WaitFrames(slide, Soft.Choose + 120);
            check("only the final selection lands and owns its background",
                landed.SequenceEqual([1]) && slide.Children.Count == 1 &&
                buttons.Select(b => ((Border)b.Content).Background != Brushes.Transparent).SequenceEqual([false, true, false]), "");
            slide.Move(buttons[1], buttons[2], () => landed.Add(2), animate: false);
            check("a weather switch with animations disabled updates the content synchronously",
                landed.SequenceEqual([1, 2]) && slide.Children.Count == 1 &&
                ((Border)buttons[2].Content).Background != Brushes.Transparent, "");
        }
        finally { window.Close(); }
    }

    // A page that leaves stays where it was while the header row above the stage takes the next page's height (the music
    // page's row is taller than the others'): the stage moves down or up by the difference, the leaving page must not.
    private static void CheckLeavingPageKeepsPlace(Action<string, bool, string> check)
    {
        var leaving = new Grid();
        var arriving = new Grid { Visibility = Visibility.Collapsed };
        var stage = new PageStage { Children = { leaving, arriving } };
        var row = new RowDefinition { Height = new GridLength(36) };
        var host = new Grid { Width = 400, Height = 300, RowDefinitions = { row, new RowDefinition() }, Children = { stage } };
        Grid.SetRow(stage, 1);
        void Layout() { host.Measure(new Size(400, 300)); host.Arrange(new Rect(0, 0, 400, 300)); host.UpdateLayout(); }
        Layout();
        double before = leaving.TransformToAncestor(host).Transform(new Point()).Y;
        var slot = System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(stage);
        stage.Freeze(leaving, slot.Width, slot.Height);
        foreach (double height in new double[] { 50, 36, 20, 50 })
        {
            arriving.Visibility = Visibility.Visible;
            row.Height = new GridLength(height);
            Layout();
            double after = leaving.TransformToAncestor(host).Transform(new Point()).Y;
            check($"a leaving page keeps its place when the header row becomes {height}", Math.Abs(after - before) < .01, $"was at {before}, now at {after}");
        }
        stage.Unfreeze(leaving);
    }

    // ---- A: Live PageHandover across all switching cadences ----
    private static void CheckHandoverCadences(Action<string, bool, string> check)
    {
        var stage = new PageStage();
        var leavingLayer = new Grid();
        var handover = new PageHandover(leavingLayer);
        var canvas = new Grid { Width = 760, Height = 300, Background = Brushes.Black };
        canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(stage, 1);
        Grid.SetRow(leavingLayer, 0); Grid.SetRowSpan(leavingLayer, 2);
        canvas.Children.Add(stage);
        canvas.Children.Add(leavingLayer);

        var font = new FontFamily("Segoe UI, Microsoft YaHei UI");
        var style = SelectableStyle();

        // Page 0: tall Notices-like page with BrowserLabel + wrapping TextBox (InputInk)
        var page0 = new Grid();
        var bodyBox = new TextBox
        {
            Style = style,
            Text = "单击此处以在 NVIDIA 控制面板中查看/配置 G-SYNC Compatible 设置",
            FontFamily = font, FontSize = 13, Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap,
            Width = 340, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(20, 40, 0, 0)
        };
        page0.Children.Add(new BrowserLabel { Text = "G-SYNC Compatible 显示器已连接", FontFamily = font, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(20, 10, 0, 0) });
        page0.Children.Add(bodyBox);

        var pages = new Grid[5];
        pages[0] = page0;
        var sizes = new (double W, double H)[] { (760, 300), (620, 140), (700, 220), (540, 180), (760, 260) };
        for (int i = 1; i < pages.Length; i++)
        {
            var g = new Grid { Visibility = Visibility.Collapsed };
            g.Children.Add(new BrowserLabel { Text = $"页面 {i} 内容标题", FontFamily = font, FontSize = 14, Foreground = Brushes.White, Margin = new Thickness(20, 16, 0, 0) });
            pages[i] = g;
        }
        foreach (var p in pages) stage.Children.Add(p);

        var win = new Window
        {
            Width = 760, Height = 300, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Black,
            ShowInTaskbar = false, ShowActivated = false, Content = canvas
        };

        win.UseLayoutRounding = true;
        PixelClip.Enable(win);
        var probes = pages.Select(page =>
        {
            var probe = new ClipGrid { ClipToBounds = true, Width = 16, Height = 16 };
            page.Children.Add(probe);
            return probe;
        }).ToArray();
        int current = 0;
        void SwitchTo(int next, bool simulateNoticesEarlyReturn = false)
        {
            var from = pages[current];
            var to = pages[next];
            var slot = LayoutInformation.GetLayoutSlot(stage);
            var live = handover.BeginLiveSwitch(stage, from, to, slot.Width, slot.Height);
            canvas.Width = sizes[next].W;
            canvas.Height = sizes[next].H;
            if (!simulateNoticesEarlyReturn || to.Visibility != Visibility.Visible)
            {
                handover.SetActive(to);
                foreach (var p in pages)
                    if (p != to && p.Visibility == Visibility.Visible && !stage.IsLeaving(p))
                        p.Visibility = Visibility.Collapsed;
                to.Visibility = Visibility.Visible;
                to.IsHitTestVisible = true;
            }
            if (live is { } leaving)
                handover.SendLive(stage, leaving, to, next < current ? Handover.Back : Handover.Forward);
            current = next;
        }

        void AssertSettled(string scenario, int expected)
        {
            var active = pages[expected];
            bool activeOk = active.Visibility == Visibility.Visible && Math.Abs(active.Opacity - 1) < 1e-3
                && active.IsHitTestVisible && !stage.IsLeaving(active) && IsIdentityTransform(active);
            bool othersCollapsed = pages.Where((_, i) => i != expected)
                .All(p => p.Visibility == Visibility.Collapsed && !stage.IsLeaving(p) && Math.Abs(p.Opacity - 1) < 1e-3 && IsIdentityTransform(p));
            var lbls = FindLabels(active);
            bool labelsOk = lbls.Count > 0 && lbls.All(l => l.IsPainted && l.OnGround && HasBitmap(VisualTreeHelper.GetDrawing(l)) && !HasGlyphs(VisualTreeHelper.GetDrawing(l)));
            check($"{scenario}: active visible/opaque/identity/ClearType & all others collapsed",
                activeOk && othersCollapsed && labelsOk,
                $"activeOk={activeOk}(vis={active.Visibility},op={active.Opacity:0.##},hit={active.IsHitTestVisible},id={IsIdentityTransform(active)}) othersOk={othersCollapsed} labelsOk={labelsOk}");
        }

        var inkType = typeof(BrowserLabel).Assembly.GetType("BrimDeck.InputInk")!;
        var activeTable = inkType.GetField("Active", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var tryGet = activeTable.GetType().GetMethod("TryGetValue")!;
        var multilineField = inkType.GetField("_multiline", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var paintWrapped = inkType.GetMethod("PaintWrapped", BindingFlags.Instance | BindingFlags.NonPublic)!;

        try
        {
            win.Show();
            Wait(250);
            double dpi = VisualTreeHelper.GetDpi(win).PixelsPerDip;

            // Cadence 1a: Rapid multi-page wheel BEFORE Loaded runs (0 -> 1 -> 2 -> 3 -> 4 in one tick)
            for (int i = 1; i < pages.Length; i++) SwitchTo(i);
            int midVisible = pages.Count(p => p.Visibility == Visibility.Visible);
            check("rapid pre-Loaded 5-page chain never piles up more than 2 visible pages", midVisible <= 2, $"visible={midVisible}");
            for (int t = 0; t < 24; t++) Wait(18);
            Settle();
            AssertSettled("rapid pre-Loaded 5-page chain", 4);

            // Cadence 1b: Fast multi-page wheel mid-animation (4 -> 3 -> 2 -> 1 -> 0 at 45ms intervals)
            bool maxLeaveOk = true;
            for (int i = 3; i >= 0; i--)
            {
                SwitchTo(i);
                Wait(45);
                int leavingCount = pages.Count(p => stage.IsLeaving(p));
                if (leavingCount > 2) maxLeaveOk = false;
            }
            check("mid-animation 5-page wheel caps concurrent leaving pages at <= 2", maxLeaveOk, "");
            for (int t = 0; t < 24; t++) Wait(18);
            Settle();
            AssertSettled("mid-animation 5-page wheel", 0);

            // Cadence 2a: Pre-Loaded bounce A -> B -> A
            SwitchTo(1);
            SwitchTo(0);
            Wait(280);
            Settle();
            AssertSettled("pre-Loaded bounce A->B->A", 0);

            (double Opacity, double Scale, double Shift, Point Place) Sample(Grid page)
            {
                var matrix = page.RenderTransform.Value;
                var centre = page.TransformToAncestor(win).Transform(new Point(page.ActualWidth / 2, 0));
                return (page.Opacity, matrix.M11, matrix.OffsetX, centre);
            }
            SwitchTo(1);
            win.UpdateLayout();
            Pump(DispatcherPriority.Loaded);
            WaitFrames(canvas, 45);
            var a = Sample(page0);
            var b = Sample(pages[1]);
            SwitchTo(0, simulateNoticesEarlyReturn: true);
            // The island has already moved part of the way to the smaller page.
            canvas.RenderTransform = new TranslateTransform(0, 12);
            win.UpdateLayout();
            var first = Sample(page0);
            var sent = Sample(pages[1]);
            double jump = Math.Max((first.Place - a.Place).Length, (sent.Place - b.Place).Length);
            bool continuous = jump < .01 && Math.Abs(sent.Opacity - b.Opacity) < .01
                && Math.Abs(sent.Scale - b.Scale) < .01 && Math.Abs(sent.Shift - b.Shift) < .01;
            double minimum = first.Opacity;
            var previous = a;
            var sampleTime = Stopwatch.StartNew();
            for (int i = 0; i < 36; i++)
            {
                var now = Sample(page0);
                minimum = Math.Min(minimum, now.Opacity);
                // Follow has a maximum slope of 1.5. Allow one render frame beyond the sample interval.
                double step = 1.5 * (sampleTime.Elapsed.TotalMilliseconds + 17) / Soft.Short;
                if (now.Scale != previous.Scale) sampleTime.Restart();
                continuous &= now.Opacity >= previous.Opacity - .01 && now.Scale >= previous.Scale - .01
                    && now.Opacity - previous.Opacity <= step * (1 - a.Opacity) + OpacityFade.Near
                    && now.Scale - previous.Scale <= step * (1 - a.Scale) + .01
                    && Math.Abs(now.Place.Y - previous.Place.Y) <= 12 * step + 1 / dpi
                    && now.Shift >= previous.Shift - .01 && now.Shift <= .01
                    && Math.Abs(now.Shift - Math.Round(a.Shift * (1 - now.Scale) / (1 - a.Scale) * dpi) / dpi) <= 1 / dpi;
                previous = now;
                canvas.InvalidateVisual();
                Wait(5);
            }
            check("mid-leave reversal stays continuous", continuous && a.Opacity is > 0 and < 1
                && Math.Abs(first.Scale - a.Scale) < .01 && Math.Abs(first.Shift - a.Shift) < .01,
                $"opacity={a.Opacity:0.###} min={minimum:0.###}, scale={a.Scale:0.###}->{first.Scale:0.###}, shift={a.Shift}->{first.Shift}, jump={jump:0.###}");
            Wait(280);
            AssertSettled("sampled reversal", 0);
            canvas.RenderTransform = Transform.Identity;
            win.UpdateLayout();

            // Cadence 2b: Mid-leave bounce A (300px) -> B (140px) -> A with InputInk repaint + Notices early-return + Drop
            SwitchTo(1);
            win.UpdateLayout();
            Pump(DispatcherPriority.Loaded);
            WaitFrames(canvas, 70); // mid-leave: A is scaled down in TransformGroup!
            check("moving arrival keeps its pixel clip while the shrinking page uses geometry",
                PixelClip.Local(probes[1]) != null && PixelClip.Local(probes[0]) == null &&
                VisualTreeHelper.GetClip(probes[0]) != null, $"arrival={PixelClip.Local(probes[1])}, leaving={PixelClip.Local(probes[0])}");
            object?[] inkArgs = [bodyBox, null];
            bool hasInk = (bool)tryGet.Invoke(activeTable, inkArgs)!;
            var ink = inkArgs[1]!;
            paintWrapped.Invoke(ink, null);
            SwitchTo(0, simulateNoticesEarlyReturn: true);
            for (int t = 0; t < 22; t++) Wait(18);
            Settle();
            handover.Drop();
            Wait(40);
            AssertSettled("mid-leave bounce A->B->A + Notices early-return + Drop", 0);
            var ml = (DrawingGroup)multilineField.GetValue(ink)!;
            double? imgScale = FirstImagePixelScale(ml);
            check("InputInk body text stays at native DPI after mid-leave scaled return",
                hasInk && imgScale is { } sc && Math.Abs(sc - dpi) / dpi < 0.05,
                $"dpi={dpi:0.###}, bitmapScale={imgScale?.ToString("0.###") ?? "null"}");

            // Cadence 2c: Repeated rapid ping-pong A <-> B (5 switches at 40ms)
            for (int k = 0; k < 5; k++) { SwitchTo(k % 2 == 0 ? 1 : 0); Wait(40); }
            for (int t = 0; t < 24; t++) Wait(18);
            Settle();
            AssertSettled("5x ping-pong A<->B", 1);

            // Cadence 3: Collapse & re-expand mid-switch
            SwitchTo(2);
            Wait(55);
            canvas.Visibility = Visibility.Hidden;
            Wait(30);
            handover.Drop();
            canvas.Visibility = Visibility.Visible;
            Wait(80);
            Settle();
            AssertSettled("collapse & re-expand mid-switch", 2);

            // Cadence 4: Panel resize mid-switch
            SwitchTo(3);
            Wait(45);
            canvas.Width = 680; canvas.Height = 260;
            Wait(45);
            canvas.Width = 520; canvas.Height = 180;
            for (int t = 0; t < 22; t++) Wait(18);
            Settle();
            bool filledStage = Math.Abs(pages[3].ActualWidth - 520) < 1 && Math.Abs(pages[3].ActualHeight - (180 - 36)) < 1;
            check("panel resize mid-switch arranges active page to final stage size", filledStage,
                $"actual={pages[3].ActualWidth:0.#}x{pages[3].ActualHeight:0.#}");
            AssertSettled("panel resize mid-switch", 3);

            var part = new Border();
            Canvas.SetLeft(part, 0);
            PageHandover.Glide(part, Canvas.LeftProperty, 40, true, 100);
            Wait(35);
            PageHandover.Glide(part, Canvas.LeftProperty, 70, true, 150);
            handover.Hold(pages[3]);
            pages[3].Children.Add(part);
            handover.Release(pages[3], Handover.Forward);
            Pump(DispatcherPriority.Loaded);
            var batch = (Grid)leavingLayer.Children[0];
            var slide = pages[3].RenderTransform;
            Wait(Soft.Short + 300);
            check("sub-page, batch and interrupted glide release clocks",
                !PixelGrid.IsAnimated(slide) && !PixelGrid.IsAnimated(batch.RenderTransform)
                && !part.HasAnimatedProperties && Canvas.GetLeft(part) == 70,
                $"slide={PixelGrid.IsAnimated(slide)}, batch={PixelGrid.IsAnimated(batch.RenderTransform)}, glide={part.HasAnimatedProperties}");
        }
        finally { win.Close(); }
    }

    // ---- A (supplement): Overflowing Notices & Weather glow continuity ----
    private static void CheckGlowContinuity(Action<string, bool, string> check)
    {
        var stage = new PageStage();
        var leavingLayer = new Grid();
        var handover = new PageHandover(leavingLayer);
        var canvas = new Grid { Width = 760, Height = 300, Background = Brushes.Black };
        canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
        canvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(stage, 1);
        Grid.SetRow(leavingLayer, 0); Grid.SetRowSpan(leavingLayer, 2);
        canvas.Children.Add(stage);
        canvas.Children.Add(leavingLayer);

        // Page A: Notices-like glow extending 64 DIP above page into ToolbarRow
        var notices = new Grid { ClipToBounds = false };
        var stops = new GradientStopCollection
        {
            new(Color.FromArgb(140, 120, 180, 255), 0),
            new(Color.FromArgb(80, 120, 180, 255), 0.6),
            new(Color.FromArgb(0, 120, 180, 255), 1)
        };
        var noticeGlowBrush = new RadialGradientBrush(stops); noticeGlowBrush.Freeze();
        notices.Children.Add(new Border
        {
            Width = 360, Height = 300, Margin = new Thickness(-60, -64, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = noticeGlowBrush
        });

        // Page B: plain page (no glow)
        var plain = new Grid { Visibility = Visibility.Collapsed };
        plain.Children.Add(new BrowserLabel { Text = "Plain Page", Foreground = Brushes.White, Margin = new Thickness(20) });

        // Page C: Weather-like TextGlow extending 80 DIP above page into ToolbarRow
        var weather = new Grid { Visibility = Visibility.Collapsed, ClipToBounds = false };
        weather.Children.Add(new TextGlow(new Rect(-76, -80, 400, 300), Color.FromArgb(140, 255, 190, 80), NoticeGlow.Stops));
        var weatherLbl = new BrowserLabel { Text = "晴 24°C", Foreground = Brushes.White, FontSize = 18, Margin = new Thickness(24, 16, 0, 0) };
        weather.Children.Add(weatherLbl);

        stage.Children.Add(notices);
        stage.Children.Add(plain);
        stage.Children.Add(weather);

        var win = new Window
        {
            Width = 760, Height = 300, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Black,
            ShowInTaskbar = false, ShowActivated = false, Content = canvas
        };

        int SampleToolbarMax()
        {
            var rtb = new RenderTargetBitmap(760, 300, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(canvas);
            var px = new byte[760 * 300 * 4];
            rtb.CopyPixels(px, 760 * 4, 0);
            int max = 0;
            for (int y = 6; y < 32; y++)
                for (int x = 40; x < 240; x++)
                {
                    int o = (y * 760 + x) * 4;
                    max = Math.Max(max, Math.Max(px[o], Math.Max(px[o + 1], px[o + 2])));
                }
            return max;
        }

        try
        {
            win.Show();
            Wait(180);
            int beforeNotice = SampleToolbarMax();

            // Leave Notices -> Plain
            var slot = LayoutInformation.GetLayoutSlot(stage);
            var live = handover.BeginLiveSwitch(stage, notices, plain, slot.Width, slot.Height)!.Value;
            plain.Visibility = Visibility.Visible;
            handover.SendLive(stage, live, plain, Handover.Forward);
            Pump(DispatcherPriority.Render);
            int frame1 = SampleToolbarMax();
            WaitFrames(canvas, 85);
            int midFade = SampleToolbarMax();
            WaitFrames(canvas, 260);
            int settled = SampleToolbarMax();
            check("leaving Notices keeps overflowing toolbar glow continuous on frame 1 and fades smoothly to 0",
                beforeNotice > 25 && frame1 >= beforeNotice * 0.7 && midFade < frame1 && settled == 0,
                $"before={beforeNotice}, frame1={frame1}, mid={midFade}, settled={settled}");

            // Arrive Plain -> Weather (TextGlow extending above toolbar)
            slot = LayoutInformation.GetLayoutSlot(stage);
            live = handover.BeginLiveSwitch(stage, plain, weather, slot.Width, slot.Height)!.Value;
            weather.Visibility = Visibility.Visible;
            handover.SendLive(stage, live, weather, Handover.Forward);
            win.UpdateLayout();
            Pump(DispatcherPriority.Loaded);
            WaitFrames(canvas, 90);
            int weatherMid = SampleToolbarMax();
            WaitFrames(canvas, 320);
            Settle();
            int weatherEnd = SampleToolbarMax();
            check("arriving Weather fades overflowing TextGlow into toolbar and settles with ClearType text",
                weatherMid > 0 && weatherEnd > weatherMid && weatherLbl.OnGround,
                $"mid={weatherMid}, end={weatherEnd}, weatherLbl.OnGround={weatherLbl.OnGround}");
        }
        finally { win.Close(); }
    }

    // ---- B: Staged BrowserLabel painting with zero WPF-native glyphs on any frame ----
    private static void CheckStagedBrowserLabels(Action<string, bool, string> check)
    {
        var host = new Border { Background = Brushes.Black };
        var win = new Window
        {
            Width = 760, Height = 540, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Black,
            ShowInTaskbar = false, ShowActivated = false, Content = host
        };
        var font = new FontFamily("Segoe UI, Microsoft YaHei UI");
        try
        {
            win.Show();
            Settle();

            // 160 in-viewport labels (4 columns x 40 rows = 720px? Make height 12 so 160 fit in 540px, plus 40 off-viewport below)
            var container = new StackPanel { Background = Brushes.Black };
            var topGrid = new WrapPanel { Width = 760 };
            var inView = new List<BrowserLabel>();
            for (int i = 0; i < 160; i++)
            {
                var lbl = new BrowserLabel
                {
                    Text = $"列表项 {i:D3} 清晰流畅分帧绘制校验 {i * 11}",
                    FontFamily = font, FontSize = 12, Foreground = Brushes.White, Width = 185, Height = 13
                };
                inView.Add(lbl);
                topGrid.Children.Add(lbl);
            }
            var offView = new List<BrowserLabel>();
            for (int i = 0; i < 40; i++)
            {
                var lbl = new BrowserLabel
                {
                    Text = $"视口外条目 {i:D2}",
                    FontFamily = font, FontSize = 12, Foreground = Brushes.White, Height = 20
                };
                offView.Add(lbl);
            }
            container.Children.Add(topGrid);
            foreach (var lbl in offView) container.Children.Add(lbl);
            var scroll = new ScrollViewer { Content = container, Width = 760, Height = 540, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
            host.Child = scroll;

            // Frame 1: Render priority (before Background slices!)
            var sw = Stopwatch.StartNew();
            Pump(DispatcherPriority.Render);
            double frame1Ms = sw.Elapsed.TotalMilliseconds;

            int frame1WpfGlyphs = inView.Count(l => HasGlyphs(VisualTreeHelper.GetDrawing(l)));
            int frame1Painted = inView.Count(l => l.IsPainted);
            int frame1Empty = inView.Count(l => !l.IsPainted && !HasGlyphs(VisualTreeHelper.GetDrawing(l)));
            int offViewPainted = offView.Count(l => l.IsPainted);
            int offViewWpfGlyphs = offView.Count(l => HasGlyphs(VisualTreeHelper.GetDrawing(l)));

            // Check top-of-viewport labels were painted before bottom labels
            bool viewportTopFirst = frame1Painted == inView.Count || (inView[0].IsPainted && !inView[^1].IsPainted);

            check("staged labels frame 1: ZERO visible or off-viewport labels show WPF native glyphs",
                frame1WpfGlyphs == 0 && offViewWpfGlyphs == 0,
                $"frame1Ms={frame1Ms:0.##}ms, inView(painted={frame1Painted}, empty={frame1Empty}, wpf={frame1WpfGlyphs}), offView(painted={offViewPainted}, wpf={offViewWpfGlyphs})");
            check("staged labels frame 1: paints top in-viewport labels first and skips off-viewport",
                viewportTopFirst && offViewPainted == 0,
                $"firstPainted={inView[0].IsPainted}, lastPainted={inView[^1].IsPainted}, offViewPainted={offViewPainted}");

            // Step through subsequent Background slices frame by frame and verify ZERO WPF glyphs at every single step
            bool sawRevealFade = false;
            int anyStepWpfGlyphs = 0;
            for (int step = 0; step < 30; step++)
            {
                Pump(DispatcherPriority.Background);
                Pump(DispatcherPriority.Render);
                anyStepWpfGlyphs += inView.Count(l => HasGlyphs(VisualTreeHelper.GetDrawing(l)));
                if (inView.Any(l => l.IsRevealing)) sawRevealFade = true;
                if (inView.All(l => l.IsPainted)) break;
            }
            check("staged labels across all slices: ZERO WPF native glyphs on every frame",
                anyStepWpfGlyphs == 0, $"totalWpfGlyphSightings={anyStepWpfGlyphs}");
            if (frame1Empty > 0)
                check("deferred labels fade in smoothly via DrawingGroup.Opacity and paint ClearType directly",
                    sawRevealFade && inView.All(l => l.IsPainted && l.OnGround),
                    $"sawRevealFade={sawRevealFade}, allClearType={inView.All(l => l.OnGround)}");

            // Wait for reveal fade to finish and check already-painted unchanged labels stay untouched on unrelated layout
            Wait(240);
            Settle();
            var sample = inView[0];
            var drawingBefore = VisualTreeHelper.GetDrawing(sample);
            container.Margin = new Thickness(0, 0, 0, 1); // unrelated layout pass
            Pump(DispatcherPriority.Render);
            bool untouched = sample.IsPainted && !sample.IsRevealing && !HasGlyphs(VisualTreeHelper.GetDrawing(sample));
            check("already-painted unchanged labels stay intact without blanking or re-fading on layout pass",
                untouched && drawingBefore is not null, "");

            // Clarity rule: translucent ancestor still uses grayscale
            var dimWrap = new Border { Background = Brushes.Black, Opacity = 0.7 };
            var dimLabel = new BrowserLabel { Text = "半透明底灰度校验", FontFamily = font, FontSize = 13, Foreground = Brushes.White };
            dimWrap.Child = dimLabel;
            host.Child = dimWrap;
            Settle();
            check("clarity rule: label under translucent ancestor uses grayscale (not ClearType)",
                dimLabel.IsPainted && !dimLabel.OnGround && HasBitmap(VisualTreeHelper.GetDrawing(dimLabel)) && !HasGlyphs(VisualTreeHelper.GetDrawing(dimLabel)), "");
        }
        finally { win.Close(); }
    }

    // ---- Notice bold-title ground rule parity (370f7cdf vs current) ----
    private static void CheckNoticeTitleGroundRule(Action<string, bool, string> check)
    {
        var island = new IslandBorder
        {
            Width = 760, Height = 280, Background = Brushes.Black, CornerRadius = new CornerRadius(18),
            MaterialOpacity = 1, SurfaceOpacity = 1, ClipToBounds = true
        };
        var notices = new Grid { Margin = new Thickness(16, 36, 16, 12) };
        notices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56, GridUnitType.Star) });
        notices.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44, GridUnitType.Star) });

        var column = new Grid { Margin = new Thickness(0, 4, 20, 0), ClipToBounds = false };
        var stops = new GradientStopCollection();
        foreach (var (offset, share) in NoticeGlow.Stops)
            stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(70 * share), 0x7A, 0xA8, 0xFF), offset));
        var glowBrush = new RadialGradientBrush(stops); glowBrush.Freeze();
        column.Children.Add(new Border
        {
            Height = 300, Width = 440, Margin = new Thickness(-60, -64, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Background = glowBrush, IsHitTestVisible = false
        });
        var font = new FontFamily("Segoe UI, Microsoft YaHei UI");
        var stack = new StackPanel();
        var titleShown = new BrowserLabel
        {
            Text = "去掉各页面建立时的界面停顿（第…",
            FontFamily = font, FontSize = 19, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White
        };
        stack.Children.Add(titleShown);
        column.Children.Add(stack);
        notices.Children.Add(column);

        var list = new StackPanel { Margin = new Thickness(15, 4, 0, 0) };
        Grid.SetColumn(list, 1);
        var listTitle = new BrowserLabel { Text = "流畅的页面切换与分层动效", FontFamily = font, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
        list.Children.Add(listTitle);
        notices.Children.Add(list);
        island.Child = notices;

        var win = new Window
        {
            Width = 760, Height = 280, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ShowActivated = false, Content = island
        };
        try
        {
            win.Show();
            Wait(250);
            Settle();
            check("notice bold title over radial gradient Border stays DirectWrite grayscale while right list uses ClearType",
                titleShown.IsPainted && !titleShown.OnGround && HasBitmap(VisualTreeHelper.GetDrawing(titleShown))
                && listTitle.IsPainted && listTitle.OnGround && HasBitmap(VisualTreeHelper.GetDrawing(listTitle)),
                $"titleOnGround={titleShown.OnGround}, listOnGround={listTitle.OnGround}");
        }
        finally { win.Close(); }
    }

    // ---- C: CompactShadowView, ClockFace, CompactText performance & caching ----
    private static void CheckShadowAndCompactPerf(Action<string, bool, string> check)
    {
        // 1. CompactShadowView: zero slice rebuilds during animated expand/collapse and while hidden
        CompactShadowView.ClearCache();
        var shadowHost = new Grid { Opacity = 1 };
        var shadow = new CompactShadowView { Width = 360, Height = 32 };
        shadow.SyncShape(new CornerRadius(0, 0, 12, 12), 16);
        shadowHost.Children.Add(shadow);
        var win = new Window
        {
            Width = 800, Height = 320, Left = -20000, Top = -20000,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowInTaskbar = false, ShowActivated = false, Content = shadowHost
        };
        try
        {
            win.Show();
            Settle();
            int buildsAtRest = CompactShadowView.SliceBuilds;

            // Simulate 40 frames of expand animation (ShadowHost fading 1->0, height 32->240, corners/shoulder changing)
            shadowHost.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, 0.2, TimeSpan.FromSeconds(2)));
            var swAnim = Stopwatch.StartNew();
            for (int f = 1; f <= 40; f++)
            {
                double t = f / 40.0;
                shadow.Width = 360 + 400 * t;
                shadow.Height = 32 + 208 * t;
                shadow.SyncShape(new CornerRadius(18 * t, 18 * t, 12 + 6 * t, 12 + 6 * t), 16 * (1 - t), animating: true);
                Pump(DispatcherPriority.Render);
            }
            swAnim.Stop();
            int buildsDuringAnim = CompactShadowView.SliceBuilds - buildsAtRest;

            // Simulate 20 page-switch resizes while expanded (ShadowHost.Opacity == 0)
            shadowHost.BeginAnimation(UIElement.OpacityProperty, null);
            shadowHost.Opacity = 0;
            for (int f = 0; f < 20; f++)
            {
                shadow.Width = 500 + f * 10;
                shadow.Height = 160 + f * 5;
                shadow.SyncShape(new CornerRadius(18), 0, animating: false);
                Pump(DispatcherPriority.Render);
            }
            int buildsWhileHidden = CompactShadowView.SliceBuilds - buildsAtRest - buildsDuringAnim;

            // Return to collapsed resting bar (should hit LRU cache with 0 rebuilds!)
            shadowHost.Opacity = 1;
            shadow.Width = 360;
            shadow.Height = 32;
            shadow.SyncShape(new CornerRadius(0, 0, 12, 12), 16, animating: false);
            Pump(DispatcherPriority.Render);
            int buildsOnReturn = CompactShadowView.SliceBuilds - buildsAtRest - buildsDuringAnim - buildsWhileHidden;

            check("CompactShadowView: zero Gaussian slice rebuilds across 40 anim frames, 20 hidden resizes, and return to rest",
                buildsAtRest == 1 && buildsDuringAnim == 0 && buildsWhileHidden == 0 && buildsOnReturn == 0,
                $"rest={buildsAtRest}, anim40={buildsDuringAnim} ({swAnim.Elapsed.TotalMilliseconds:0.##}ms), hidden20={buildsWhileHidden}, return={buildsOnReturn}");

            // 2. ClockFace + 20 CompactWords widgets inside CompactRings horizontal StackPanel across 4 quarter-pixel shifts
            var island = new IslandBorder { Background = Brushes.Black, Width = 780, Height = 32, SurfaceOpacity = 1, MaterialOpacity = 1 };
            var strip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var clock = new ClockFace(ClockStyle.Minimal, true, true, [ClockFace.White], new DateTime(2026, 12, 19, 3, 25, 10),
                date: new ClockDate(ClockDatePosition.Right, ClockDateFormat.MonthDaySlash, ClockWeekday.After));
            strip.Children.Add(clock);
            var words = new List<CompactWords>();
            for (int i = 0; i < 20; i++)
            {
                var w = new CompactWords($"读数{i:D2} 98%", 11.5, UI.Primary) { Height = 24, Margin = new Thickness(4, 0, 0, 0) };
                words.Add(w);
                strip.Children.Add(w);
            }
            var shift = new TranslateTransform();
            strip.RenderTransform = shift;
            island.Child = strip;
            win.Content = island;
            Settle();

            // Warm all 4 quarter-pixel phases (as karaoke lyric resizes the bar)
            double dpi = VisualTreeHelper.GetDpi(win).PixelsPerDip;
            for (int q = 0; q < 4; q++)
            {
                shift.X = q * 0.25 / dpi;
                clock.Time = new DateTime(2026, 12, 19, 3, 25, 11 + q);
                foreach (var w in words) w.InvalidateVisual();
                Pump(DispatcherPriority.Render);
            }
            // Measure warm redraw of ClockFace + 20 CompactWords across 4 quarter-pixel shifts (all cached in LRU!)
            var swCompact = Stopwatch.StartNew();
            for (int q = 0; q < 4; q++)
            {
                shift.X = q * 0.25 / dpi;
                clock.InvalidateVisual();
                foreach (var w in words) w.InvalidateVisual();
                Pump(DispatcherPriority.Render);
            }
            swCompact.Stop();
            double perFrameMs = swCompact.Elapsed.TotalMilliseconds / 4.0;
            check("ClockFace + 20 CompactWords warm quarter-pixel redraw stays well under 8ms per frame",
                perFrameMs < 8.0, $"avgPerFrame={perFrameMs:0.##}ms (4 frames total={swCompact.Elapsed.TotalMilliseconds:0.##}ms)");
        }
        finally { win.Close(); }
    }
}
