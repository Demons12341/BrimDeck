using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

internal static class PixelClipChecks
{
    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static Style _scroll = null!;

    public static int Run()
    {
        _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var resources = new ResourceDictionary { Source = new Uri("/BrimDeck;component/ModelDetailsResources.xaml", UriKind.Relative) };
        _scroll = (Style)resources["ModelScrollViewer"];
        var prior = PixelClip.Off;
        try
        {
            foreach (double scale in new[] { 1, 1.25, 1.5 })
            foreach (string kind in new[] { "grid", "stack", "border", "canvas", "dock", "image", "notice", "scroll", "presenter", "implicit", "path" })
            {
                int Compare(double fraction)
                {
                    var before = Draw(kind, scale, fraction, true);
                    var after = Draw(kind, scale, fraction, false);
                    int size = (int)(80 * scale), first = (int)(8 * scale), last = (int)(40 * scale), changed = 0;
                    for (int i = 0; i < before.Length; i++)
                    {
                        if (before[i] == after[i]) continue;
                        int x = i % size, y = i / size;
                        Require(x == first || x == last || y == first || y == last, $"{kind}: difference away from edge at {x},{y}");
                        changed++;
                    }
                    return changed;
                }
                int whole = Compare(0);
                Require(whole == 0, $"{kind} at {scale}: {whole} whole-pixel differences");
                // The compositor rounds the rectangle to device pixels. A geometry can cover part of an edge pixel.
                Console.WriteLine($"{kind} at {scale}: whole {whole}, quarter-pixel {Compare(.25)} different pixels");
            }
            RegressionChecks();
            MovingClips();
            Places();
            PixelClip.Off = false;
            Boundaries();
            foreach (double scale in Scales) Transforms(scale);
            Changes();
            Scroll(false);
            Scroll(true);
            Console.WriteLine("PASS: overflow, hit tests, changes, physical and logical scrolling");
            return 0;
        }
        finally { PixelClip.Off = prior; }
    }

    private static void RegressionChecks()
    {
        PixelClip.Off = false;
        int failures = 0;
        void Check(bool pass, string message)
        {
            Console.WriteLine($"{(pass ? "PASS" : "FAIL")}: {message}");
            if (!pass) failures++;
        }

        var positions = new HashSet<double>();
        for (int i = 0; i <= 120; i++)
        {
            var carousel = new QuotaCarousel([([.5], "#0088FF", "A", "", false), ([.5], "#0088FF", "B", "", false)],
                20, 2, 1, 4, 1, 2, TimeSpan.FromSeconds(GlideCarousel.StartHold + i / 60d));
            var strip = (Canvas)((Canvas)carousel.Children[0]).Children[0];
            positions.Add(((TranslateTransform)strip.RenderTransform).X);
            if (i != 37) continue;
            var host = new Canvas { Children = { carousel } };
            OptIn(host);
            Layout(host);
            Require(PixelClip.Local(carousel) != null && VisualTreeHelper.GetClip(strip) == null && PixelClip.Local(strip) == null,
                "carousel clips only the viewport");
        }
        Check(positions.Count == 121, $"carousel: {positions.Count}/121 distinct positions");

        static double Sample(DoubleAnimation animation, int ms)
        {
            var clock = animation.CreateClock();
            clock.Controller!.Pause();
            clock.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(ms), TimeSeekOrigin.BeginTime);
            return ((DoubleAnimation)clock.Timeline).GetCurrentValue(0, 0, clock);
        }
        double error = 0;
        for (int i = 0; i <= 320; i += 8)
        {
            double stacked = Sample(MainWindow.LyricSlide(19, 0), i) + Sample(MainWindow.LyricSlide(7, 0), i);
            error = Math.Max(error, Math.Abs(stacked - Sample(MainWindow.LyricSlide(26, 0), i)) * 1.5);
        }
        Check(error < 1e-8, $"lyrics at 150%: max error {error:F3} px");

        foreach (double scale in new[] { 1, 1.5, 2, 3 })
        {
            var pane = new ClipCanvas { Width = 60, Height = 30, ClipToBounds = true, Background = Brushes.Black };
            Canvas.SetLeft(pane, 10);
            Canvas.SetTop(pane, 20);
            var host = new Canvas { Children = { pane } };
            OptIn(host);
            VisualTreeHelper.SetRootDpi(host, new DpiScale(scale, scale));
            Layout(host);
            var offset = VisualTreeHelper.GetOffset(pane);
            double x = PixelClip.FromAncestor(pane, host, new Point(60, 20)).X;
            var secondRow = new Border { Height = 20 };
            var list = new ShelfRowList(item => (Border)item);
            list.Viewer.Style = _scroll;
            list.Items.Add(new Border { Height = 20 });
            list.Items.Add(secondRow);
            var shelf = new Grid { Children = { list } };
            OptIn(shelf);
            VisualTreeHelper.SetRootDpi(shelf, new DpiScale(scale, scale));
            Layout(shelf);
            var bounds = PixelClip.ToAncestor(secondRow, shelf).TransformBounds(new Rect(secondRow.RenderSize));
            double y = bounds.Top;
            Require(bounds.IntersectsWith(new Rect(0, 0, 40, 20)), $"selection at {scale}");
            bool hit = VisualTreeHelper.HitTest(host, new Point(10, 21)) != null;
            Check(Math.Floor(x / 50) == 1 && y == 20 && (scale is 1 or 2 ? offset.X == 10 && hit : offset.X > 10),
                $"boundaries at {scale}: hour x={x:F6}, row top={y:F6}, WPF left hit={hit}");
        }

        var move = new TranslateTransform();
        var plain = new Border { ClipToBounds = true, RenderTransform = move };
        Layout(plain);
        int invalid = 0;
        for (int i = 1; i <= 60; i++)
        {
            move.X = i + (i % 2 == 0 ? 0 : .25);
            if (!plain.IsArrangeValid) invalid++;
            Layout(plain);
        }
        Check(invalid == 0, $"ordinary clip: {invalid}/60 arrange invalidations");

        var own = new TranslateTransform(.25, 0);
        var child = new ClipGrid { ClipToBounds = true, RenderTransform = own };
        var parent = new Grid { Children = { child }, RenderTransform = new TranslateTransform(.5, 0) };
        OptIn(parent);
        Layout(parent);
        Require(!PixelClip.GetWhole(child) && VisualTreeHelper.GetClip(child) != null, "both translations fractional");
        own.X = 1;
        Require(!PixelClip.GetWhole(child) && child.IsArrangeValid, "whole child still under fractional parent");
        parent.ClearValue(UIElement.RenderTransformProperty);
        Layout(parent);
        Require(PixelClip.Local(child) != null, "parent restores pixel clip");

        var content = new ClipGrid { ClipToBounds = true, Width = 24, Height = 24 };
        var resources = new ResourceDictionary { Source = new Uri("/BrimDeck;component/MusicResources.xaml", UriKind.Relative) };
        var button = new Button { Style = (Style)resources["MusicControl"], Content = content };
        OptIn(button);
        Layout(button);
        Require(PixelClip.Local(content) != null, "template at rest");
        var grid = (Grid)VisualTreeHelper.GetChild(button, 0);
        var press = (ScaleTransform)grid.RenderTransform;
        press.ScaleX = .9;
        Layout(button);
        bool blocked = PixelClip.Local(content) == null && VisualTreeHelper.GetClip(content) != null;
        grid.Children[1].RenderTransform = new TranslateTransform(.25, 0);
        press.ScaleX = 1;
        Layout(button);
        bool second = PixelClip.Local(content) == null;
        grid.Children[1].ClearValue(UIElement.RenderTransformProperty);
        Layout(button);
        Check(blocked && second && PixelClip.Local(content) != null, $"template: scaled={blocked}, second part={second}, restored={PixelClip.Local(content) != null}");

        press.ScaleX = .9;
        grid.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Require(PixelClip.GetWhole(button), "unloaded part released control");
        grid.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Require(!PixelClip.GetWhole(button), "loaded part blocked control again");
        button.Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        Layout(button);
        Require(PixelClip.GetWhole(button) && PixelClip.Local(content) != null, "replaced template released control");

        double from = Sample(MainWindow.ThemeFade(1600), 1328), to = Sample(MainWindow.ThemeFade(1600), 1329);
        Check(to > 0 && from > to && from - to < .001, $"theme at 1328/1329 ms: {from:F6} -> {to:F6}");
        foreach (int ms in new[] { 240, 499, 500, 600, 680 })
        {
            var fade = Soft.To(UIElement.OpacityProperty, 1, Soft.Follow);
            fade.Duration = TimeSpan.FromMilliseconds(ms);
            double level = Sample(fade, (int)(ms * .9));
            Require(ms < 500 ? level == 1 : level < 1, $"opacity cutoff at {ms} ms");
        }
        Require(failures == 0, $"{failures} failed regression checks");
    }

    private static void MovingClips()
    {
        static void Check(FrameworkElement window, FrameworkElement moving, bool clipped = false)
        {
            var host = new Canvas { Children = { window } };
            OptIn(host);
            Layout(host);
            Require(PixelClip.Local(window) != null && VisualTreeHelper.GetClip(window) == null, $"{window.GetType().Name} viewport");
            Require(!PixelClip.GetWhole(moving) && PixelClip.Local(moving) == null, "fractional motion");
            var clip = VisualTreeHelper.GetClip(moving);
            Require((clip != null) == clipped, $"{moving.GetType().Name} moving clip");
            Console.WriteLine($"{window.GetType().Name} {window.RenderSize}: {moving.GetType().Name} geometry {clip?.Bounds.ToString() ?? "none"}");
        }
        var elapsed = TimeSpan.FromSeconds(GlideCarousel.StartHold + .37);
        var column = new StackPanel { Width = 30, Height = 84 };
        Check(new ColumnCarousel(column, 30, 60, 24, 2, elapsed, true), column);
        var colors = MonitorThemeColors.Strip(new DeckSettings(), PanelTheme.Main);
        var readings = new MonitorStrip([new CompactReading { Item = CompactMonitorItems.Cpu },
            new CompactReading { Item = CompactMonitorItems.Memory }], colors, 1, false, new StripPresence(), 1);
        Check(new ReadingsCarousel(readings, readings.PreferredWidth - 24, 24, 2, elapsed, true), readings, true);
        var device = new DeviceStrip(new StripDevices([new StripDevice("Mouse", DeviceKind.Mouse, 81, false,
            MemoryLevel.Normal, "#FFFFFF", "#FFFFFF")], true), 1);
        var scroll = new CompactScroll(device, device.PreferredWidth, device.Height, 20, 2, true, false);
        ((TranslateTransform)device.RenderTransform).X = -.4;
        Check(scroll, device);
        var line = new BrowserLabel { Text = "A long scrolling notice", RenderTransform = new TranslateTransform(-.25, 0) };
        Check(new ClipCanvas { ClipToBounds = true, Width = 64, Height = 24, Children = { line } }, line);
        var chart = new Canvas { Width = 240, Height = 60, RenderTransform = new TranslateTransform(-.5, 0) };
        var hours = new ClipCanvas { Width = 60, Height = 60, Children = { chart } };
        PixelClip.SetWindow(hours, new RectangleGeometry(new Rect(0, -40, 60, 140)));
        Check(hours, chart);
        var wash = new ClipCanvas();
        PixelClip.SetWindow(wash, new RectangleGeometry(new Rect(25, 0, 215, 60)));
        chart.Children.Add(wash);
        Layout((Canvas)hours.Parent);
        Require(VisualTreeHelper.GetClip(wash)?.Bounds == new Rect(25, 0, 215, 60), "moving weather fill");
        var viewer = new ScrollViewer { Style = _scroll, Content = new Border { Height = 120 }, RenderTransform = new TranslateTransform(0, -.5) };
        var reveal = new NoticeListReveal { Width = 60, Height = 60, Arrow = new Border(), ContentWidth = 100, Child = viewer };
        Check(reveal, viewer);
        var viewport = Presenter(viewer);
        Require(VisualTreeHelper.GetClip(viewport) != null, "moving notice viewport");
        Console.WriteLine($"Notice viewport geometry {VisualTreeHelper.GetClip(viewport)!.Bounds}");
        var lyric = new MusicMarquee { Width = 64, Height = 26, InkFade = true, Wrap = true, Text = "Lyrics" };
        var mover = new Decorator { Child = lyric, RenderTransform = new TranslateTransform(0, -.5) };
        Check(new ClipGrid { Width = 64, Height = 60, ClipToBounds = true, Children = { mover } }, lyric, true);
    }

    private static int[] Draw(string kind, double scale, double fraction, bool off)
    {
        PixelClip.Off = off;
        var body = new Border { Background = Brushes.RoyalBlue, Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var overflow = new Canvas { Children = { body } };
        FrameworkElement element = kind switch
        {
            "grid" => new ClipGrid { Children = { overflow } },
            "stack" => new ClipStack { Children = { overflow } },
            "border" => new ClipBorder { Child = overflow },
            "canvas" => new ClipCanvas { Children = { new Border { Width = 64, Height = 64, Background = Brushes.RoyalBlue } } },
            "path" => new ClipCanvas { Children = { new System.Windows.Shapes.Path { Data = new RectangleGeometry(new Rect(0, 0, 64, 64)), Fill = Brushes.RoyalBlue } } },
            "dock" => new ClipDockPanel { Children = { overflow } },
            "image" => new ClipImage { Source = new DrawingImage(new GeometryDrawing(Brushes.RoyalBlue, null, new RectangleGeometry(new Rect(0, 0, 64, 64)))) },
            "notice" => new NoticeListReveal { Arrow = new Border(), Child = overflow },
            "scroll" => new ClipScrollViewer { Template = ContentTemplate(), Content = overflow },
            "presenter" => new ScrollViewer { Style = _scroll, Content = new Border { Background = Brushes.RoyalBlue, Height = 64 }, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden },
            "implicit" => new ClipStack { Children = { new Border { Width = 64, Height = 64, Background = Brushes.RoyalBlue } } },
            _ => throw new ArgumentException(kind)
        };
        FrameworkElement slot = element;
        if (kind == "implicit")
        {
            element.Width = element.Height = 64;
            slot = new Grid { Children = { element } };
        }
        else if (kind is "image" or "path") PixelClip.SetWindow(element, new RectangleGeometry(new Rect(0, 0, 32, 32)));
        else if (kind != "presenter") element.ClipToBounds = true;
        if (kind != "path") slot.Width = slot.Height = kind == "image" ? 64 : 32;
        double origin = 8;
        Canvas.SetLeft(slot, origin);
        Canvas.SetTop(slot, origin);
        var root = new Canvas { Children = { slot } };
        OptIn(root);
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        root.RenderTransform = new TranslateTransform(fraction / scale, fraction / scale);
        Layout(root);
        if (element is ScrollViewer viewer && kind == "presenter") element = Presenter(viewer);
        bool geometry = off || fraction != 0;
        Require((VisualTreeHelper.GetClip(element) is null) == !geometry, $"{kind}: geometry, off={off}");
        Require((PixelClip.Local(element) is null) == geometry, $"{kind}: pixel clip, off={off}");
        Require(VisualTreeHelper.HitTest(root, new Point(origin + 12, origin + 12)) != null, $"{kind}: inside");
        Require(VisualTreeHelper.HitTest(root, new Point(origin + 12, origin + 36)) == null, $"{kind}: outside");
        int size = (int)(80 * scale);
        var bmp = new RenderTargetBitmap(size, size, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(root);
        var data = new int[size * size];
        bmp.CopyPixels(data, size * 4, 0);
        Require(data[(int)(20 * scale) * (size + 1)] != 0 && data[(int)(44 * scale) * size + (int)(20 * scale)] == 0, $"{kind}: coverage");
        return data;
    }

    private static ControlTemplate ContentTemplate() => new(typeof(ScrollViewer)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };

    private static void OptIn(FrameworkElement root)
    {
        root.UseLayoutRounding = true;
        PixelClip.SetWhole(root, true);
    }

    private static void Layout(FrameworkElement root)
    {
        root.Measure(new Size(80, 80));
        root.Arrange(new Rect(0, 0, 80, 80));
        root.UpdateLayout();
    }

    private static void Changes()
    {
        var box = new ClipCanvas { ClipToBounds = true };
        var cut = new RectangleGeometry(new Rect(-4, 4, 20, 20));
        PixelClip.SetWindow(box, cut);
        OptIn(box);
        Layout(box);
        Require(PixelClip.Local(box) == new Rect(0, 4, 16, 20), "intersect");
        cut.Rect = new Rect(4, 4, 24, 24);
        Layout(box);
        Require(PixelClip.Local(box) == cut.Rect, "reveal moved");
        var motion = new RectAnimation(cut.Rect, new Rect(4, 4, 48, 24), TimeSpan.FromSeconds(1)).CreateClock();
        cut.ApplyAnimationClock(RectangleGeometry.RectProperty, motion);
        motion.Controller!.Pause();
        motion.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(.5), TimeSeekOrigin.BeginTime);
        Layout(box);
        Require(PixelClip.Local(box)?.Width == 36, "animated reveal");
        cut.ApplyAnimationClock(RectangleGeometry.RectProperty, null);
        box.RenderTransform = new TranslateTransform(.25, 0);
        Layout(box);
        Require(PixelClip.Local(box) == null && VisualTreeHelper.GetClip(box)?.Bounds == cut.Rect, "transform fallback");
        box.ClearValue(UIElement.RenderTransformProperty);
        PixelClip.SetWindow(box, null);
        Layout(box);
        Require(PixelClip.Local(box) == new Rect(box.RenderSize), "reveal removed");
        box.ClipToBounds = false;
        Layout(box);
        Require(PixelClip.Local(box) == null, "no stale clip");

        var field = AgendaFields.Box(PanelTheme.Main, _ => { });
        OptIn(field);
        Layout(field);
        Require(field.Template.FindName("Bands", field) is ClipCanvas bands && PixelClip.Local(bands) != null, "selection band template");

        var label = new BrowserLabel { ClipToBounds = true, Text = "Test" };
        OptIn(label);
        Layout(label);
        Require(PixelClip.Local(label) != null, "text clip");
        label.RenderTransform = new ScaleTransform(.97, 1);
        Layout(label);
        Require(PixelClip.Local(label) == null && VisualTreeHelper.GetClip(label) != null, "text transform fallback");

        var pane = new ClipGrid { Width = 32, Height = 32, ClipToBounds = true, Children = { new Canvas
        {
            Children = { new Border { Background = Brushes.Black, Width = 64, Height = 64 } }
        } } };
        var mover = new Decorator { Child = pane, RenderTransform = new TranslateTransform(8, 4) };
        var root = new Canvas { Children = { mover } };
        OptIn(root);
        Layout(root);
        Require(PixelClip.Local(pane) == new Rect(pane.RenderSize) && VisualTreeHelper.GetClip(mover) is null, "moving parent");
        Require(VisualTreeHelper.HitTest(root, new Point(36, 20)) != null && VisualTreeHelper.HitTest(root, new Point(41, 20)) == null, "translated hit test");
    }

    private static ScrollContentPresenter Presenter(ScrollViewer viewer) =>
        (ScrollContentPresenter)viewer.Template.FindName("PART_ScrollContentPresenter", viewer);

    private static void Scroll(bool logical)
    {
        var stack = new StackPanel();
        for (int i = 0; i < 40; i++) stack.Children.Add(new Border { Height = 10, Background = Brushes.Black });
        var viewer = new ScrollViewer { Style = _scroll, Content = stack, CanContentScroll = logical };
        OptIn(viewer);
        Layout(viewer);
        var presenter = Presenter(viewer);
        var bar = (ScrollBar)viewer.Template.FindName("PART_VerticalScrollBar", viewer);
        IScrollInfo info = logical ? stack : presenter;
        Require(info.ScrollOwner == viewer && viewer.ExtentHeight == (logical ? 40 : 400), "scroll owner and extent");
        Require(viewer.PanningMode == PanningMode.VerticalOnly && bar.Visibility == Visibility.Visible, "pan and bar");
        info.MouseWheelDown();
        Layout(viewer);
        Require(viewer.VerticalOffset > 0 && bar.Value == viewer.VerticalOffset && bar.Maximum == viewer.ScrollableHeight, "wheel and bar");
        viewer.ScrollToVerticalOffset(4);
        Layout(viewer);
        Require(viewer.VerticalOffset == 4 && VisualTreeHelper.GetClip(presenter) == null && PixelClip.Local(presenter) == new Rect(presenter.RenderSize), "scroll offset and clip");
        viewer.Height = 60;
        Layout(viewer);
        Require(PixelClip.Local(presenter)?.Height == 60, "resized viewport");
        presenter.RenderTransform = new TranslateTransform(.25, 0);
        Layout(viewer);
        Require(PixelClip.Local(presenter) == null && VisualTreeHelper.GetClip(presenter) != null, "moving viewport");
        presenter.ClearValue(UIElement.RenderTransformProperty);
        Layout(viewer);
        Require(PixelClip.Local(presenter)?.Height == 60 && VisualTreeHelper.GetClip(presenter) == null, "settled viewport");
        var layout = PixelClip.Offset(presenter);
        PixelClip.SetViewport(presenter, false);
        Require(VisualTreeHelper.GetOffset(presenter) == layout, "viewport offset restored before arrange");
        Layout(viewer);
        Require(PixelClip.Local(presenter) == null && VisualTreeHelper.GetClip(presenter) != null, "viewport detached");
    }

    private static readonly double[] Scales = [1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4];

    private static void Boundaries()
    {
        var box = new ClipGrid { ClipToBounds = true, UseLayoutRounding = true };
        Layout(box);
        Require(PixelClip.Local(box) == null && VisualTreeHelper.GetClip(box) != null, "detached tree");
        var window = new Window { Content = box };
        OptIn(window);
        Layout(box);
        Require(Window.GetWindow(box) == window && !window.AllowsTransparency && PixelClip.Local(box) == null &&
            VisualTreeHelper.GetClip(box) != null, "opaque window");
        window.Content = null;
        window.Close();
        var popup = new Popup { Child = box };
        var root = new Canvas { Children = { popup } };
        OptIn(root);
        Layout(box);
        Require(!PixelClip.GetWhole(box) && PixelClip.Local(box) == null, "popup");
        Console.WriteLine("PASS: unregistered tree, opaque window and popup keep geometry clips");
    }

    // Four nested clips, with lines a device pixel wide reaching across the innermost clip.
    // Reuse the same tree through every change so missing arrange invalidations show up too.
    private static void Transforms(double scale)
    {
        const int size = 96;
        List<(string Step, int[] Pixels)> DrawSteps(bool off)
        {
            PixelClip.Off = off;
            var steps = new List<(string, int[])>();
            var root = new Canvas();
            OptIn(root);
            var parent = new Canvas();
            root.Children.Add(parent);
            var panes = new ClipCanvas[4];
            Canvas area = parent;
            for (int i = 0; i < panes.Length; i++)
            {
                var pane = panes[i] = new ClipCanvas { ClipToBounds = true, Width = (63 - 9 * i) / scale, Height = (61 - 9 * i) / scale };
                Canvas.SetLeft(pane, (i == 3 ? 0 : 7 + i) / scale);
                Canvas.SetTop(pane, (i == 3 ? 0 : 9 - i) / scale);
                area.Children.Add(pane);
                area = pane;
            }
            for (int i = 0; i < 60; i += 3)
            {
                var column = new Border { Width = 1 / scale, Height = 60 / scale, Background = Brushes.RoyalBlue };
                var row = new Border { Width = 60 / scale, Height = 1 / scale, Background = Brushes.Orange };
                Canvas.SetLeft(column, i / scale);
                Canvas.SetTop(row, i / scale);
                area.Children.Add(column);
                area.Children.Add(row);
            }
            void Check(string step, bool whole)
            {
                Layout(root);
                foreach (var pane in panes)
                {
                    bool taken = whole && !off;
                    Require((PixelClip.Local(pane) != null) == taken && (VisualTreeHelper.GetClip(pane) == null) == taken,
                        $"{step} at {scale}: expected pixel clip = {taken}, dpi {VisualTreeHelper.GetDpi(parent).DpiScaleX}, whole {PixelClip.GetWhole(pane)}");
                    Require(PixelClip.Bounds(pane) == new Rect(pane.RenderSize), $"{step}: local bounds");
                }
                var bmp = new RenderTargetBitmap(size, size, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bmp.Render(root);
                var data = new int[size * size];
                bmp.CopyPixels(data, size * 4, 0);
                Require(data.Any(pixel => pixel != 0), $"{step}: empty rendering");
                steps.Add((step, data));
            }
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            Check("rest", true);
            var origin = PixelClip.ToAncestor(area, root).Transform(new Point());
            Require(Math.Abs(origin.X * scale - 24) < 1e-8 && Math.Abs(origin.Y * scale - 24) < 1e-8, "layout offset");
            var grid = PixelGrid.Of(area, scale);
            Require(grid.PhaseX == 0 && grid.PhaseY == 0, "text phase under nested clips");
            Require(VisualTreeHelper.HitTest(root, new Point(24.5 / scale, 24.5 / scale)) != null &&
                VisualTreeHelper.HitTest(root, new Point(23.5 / scale, 24.5 / scale)) == null, "hit on first pixel");
            var move = new TranslateTransform(-3 / scale, 5 / scale);
            parent.RenderTransform = move;
            Check("translated ancestor", true);
            move.X = 3.25 / scale;
            Check("changed X", false);
            move.X = 3 / scale;
            Check("restored X", true);
            if (double.IsPow2(scale))
            {
                move.X = (3 - 1d / 256) / scale;
                Check("just short of a pixel", false);
                move.X = 3 / scale;
            }
            parent.RenderTransform = new TranslateTransform(0, .5 / scale);
            Check("fractional ancestor", false);
            parent.ClearValue(UIElement.RenderTransformProperty);
            Check("removed transform", true);
            parent.RenderTransform = new ScaleTransform(.97, .97);
            Check("scaled ancestor", false);
            var grow = new ScaleTransform();
            parent.RenderTransform = new TransformGroup { Children = { grow, move } };
            Check("group", true);
            var clock = new DoubleAnimation(1, .97, TimeSpan.FromSeconds(1)) { AutoReverse = true }.CreateClock();
            grow.ApplyAnimationClock(ScaleTransform.ScaleXProperty, clock);
            clock.Controller!.Pause();
            clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(.5), TimeSeekOrigin.BeginTime);
            Check("animated child", false);
            clock.Controller.SeekAlignedToLastTick(TimeSpan.FromSeconds(2), TimeSeekOrigin.BeginTime);
            Check("restored child", true);
            parent.ClearValue(UIElement.RenderTransformProperty);
            UI.Scale(parent, 1.25);
            Check("panel scale", false);
            UI.Scale(parent, 1);
            Check("panel restored", true);
            panes[0].UseLayoutRounding = false;
            Canvas.SetLeft(panes[0], 7.5 / scale);
            Check("unrounded layout", false);
            panes[0].ClearValue(FrameworkElement.UseLayoutRoundingProperty);
            Canvas.SetLeft(panes[0], 7 / scale);
            Check("rounded layout", true);
            var own = new TranslateTransform(3 / scale, -2 / scale);
            panes[0].RenderTransform = own;
            Check("own translation", true);
            Require(VisualTreeHelper.HitTest(root, new Point(27.5 / scale, 22.5 / scale)) != null &&
                VisualTreeHelper.HitTest(root, new Point(26.5 / scale, 22.5 / scale)) == null, "translated hit on first pixel");
            own.Y = 2 / scale;
            Check("updated own translation", true);
            own.X = .25 / scale;
            Check("own fraction", false);
            own.X = 0;
            Check("own restored", true);
            panes[2].RenderTransform = new TranslateTransform(-2 / scale, 3 / scale);
            Check("translated overflow", true);
            panes[2].ClearValue(UIElement.RenderTransformProperty);
            PixelClip.SetWhole(parent, false);
            parent.RenderTransform = new ScaleTransform(.9, 1);
            parent.ClearValue(UIElement.RenderTransformProperty);
            Check("explicit opt-out", false);
            parent.ClearValue(PixelClip.WholeProperty);
            Check("opt-out removed", true);
            return steps;
        }

        var before = DrawSteps(true);
        var after = DrawSteps(false);
        for (int i = 0; i < before.Count; i++)
        {
            int different = before[i].Pixels.Zip(after[i].Pixels).Count(pair => pair.First != pair.Second);
            Require(different == 0, $"{before[i].Step} at {scale}: {different} pixels differ");
        }
        var target = new Canvas();
        VisualTreeHelper.SetRootDpi(target, new DpiScale(scale, scale));
        var animation = new PixelMove(target, -16, 8, TimeSpan.FromSeconds(1), Soft.Follow);
        var clock = animation.CreateClock();
        clock.Controller!.Pause();
        for (int i = 0; i <= 100; i++)
        {
            clock.Controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(i * 10), TimeSeekOrigin.BeginTime);
            double value = clock.CurrentState == ClockState.Stopped ? double.NaN :
                ((DoubleAnimation)clock.Timeline).GetCurrentValue(0, 0, clock);
            Require(Math.Abs(value * scale - Math.Round(value * scale)) < 1e-8, $"animation at {scale}: {value}");
            if (i == 0 || i == 100) Require(value == (i == 0 ? -16 : 8), $"animation endpoint at {scale}");
        }
        Console.WriteLine($"transforms at {scale}: {after.Count} frames identical, 101 whole-pixel animation samples, exact endpoints");
    }

    // Clips inside one another at whole device pixels, at every display scale: the content must land on the same pixels
    // as with WPF's own clips. The compositor floors the position of an element with a pixel clip in single precision,
    // so a position that works out to 10.99999 would put the element, and everything in it, a pixel up and left.
    private static void Places()
    {
        foreach (double scale in Scales)
        {
            int wrong = 0, cases = 0, furthest = 0;
            for (int step = 0; step < 90; step++)
            {
                (int X, int Y, int W, int H) Box(bool off)
                {
                    PixelClip.Off = off;
                    int[] at = { 3 + step, 1 + step * 2 % 37, 2 + step * 3 % 23, 1 + step * 5 % 19 };
                    FrameworkElement inner = new Border { Background = Brushes.Black, Width = 12 / scale, Height = 12 / scale };
                    for (int level = at.Length - 1; level >= 0; level--)
                    {
                        Canvas.SetLeft(inner, at[level] / scale);
                        Canvas.SetTop(inner, (at[level] + level) / scale);
                        var pane = new ClipGrid { Width = 300 / scale, Height = 300 / scale, ClipToBounds = true, Children = { new Canvas { Children = { inner } } } };
                        inner = pane;
                    }
                    var root = new Canvas { Children = { inner } };
                    OptIn(root);
                    VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
                    root.Measure(new Size(400, 400)); root.Arrange(new Rect(0, 0, 400, 400)); root.UpdateLayout();
                    Require((PixelClip.Local(inner) is null) == off, "places clip");
                    const int size = 420;
                    var bmp = new RenderTargetBitmap(size, size, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                    bmp.Render(root);
                    var data = new int[size * size];
                    bmp.CopyPixels(data, size * 4, 0);
                    int left = size, top = size, right = -1, bottom = -1;
                    for (int i = 0; i < data.Length; i++)
                    {
                        if ((uint)data[i] >> 24 < 128) continue;
                        int x = i % size, y = i / size;
                        left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
                    }
                    return (left, top, right - left + 1, bottom - top + 1);
                }
                var before = Box(true);
                var after = Box(false);
                cases++;
                if (before != after)
                {
                    wrong++;
                    furthest = Math.Max(furthest, Math.Max(Math.Abs(before.X - after.X), Math.Abs(before.Y - after.Y)));
                }
            }
            Console.WriteLine($"places at {scale}: {wrong} of {cases} moved, by up to {furthest} px");
            Require(wrong == 0, $"content moved under pixel clips at {scale}");
        }
    }
}
