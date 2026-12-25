using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Native;

// A text drawn by DirectWrite (CompactRaster) is rasterized at its device-pixel phase. When an ancestor moves it without laying it
// out again, WPF does not redraw it; TextPlacement notices the move after the layout pass and asks for a redraw. One listener per
// dispatcher now does this for every text (it was one per text, and every layout pass walked them all), so check that a text still
// follows a fractional move, ignores a whole-pixel one, is left alone while hidden and is redrawn once shown at a new phase.
//   dotnet run -c Release --project tests/BrimDeck.IslandChecks -- placement
internal static class TextPlacementChecks
{
    private sealed class Probe : FrameworkElement
    {
        internal int Renders;
        protected override void OnRender(DrawingContext dc)
        {
            Renders++;
            CompactRaster.Grid(this, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        }
    }

    public static int Run()
    {
        var probe = new Probe { Width = 40, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
        var mover = new Border { Margin = new Thickness(10, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Child = probe };
        var window = new Window
        {
            Width = 200, Height = 100, Content = new Grid { Children = { mover } }, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, ResizeMode = ResizeMode.NoResize, Left = -20000, Top = -20000,
        };
        int failures = 0;
        void Check(string what, bool ok)
        {
            Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
            if (!ok) failures++;
        }
        try
        {
            window.Show();
            Settle();
            double dpi = VisualTreeHelper.GetDpi(probe).PixelsPerDip;
            int renders = probe.Renders;
            Check("the probe text is drawn once shown", renders > 0);

            // Half a device pixel to the right: the text's phase changes, so it must be drawn again.
            mover.Margin = new Thickness(10 + .5 / dpi, 10, 0, 0);
            Settle();
            Check("a text moved by half a device pixel by its parent is drawn again", probe.Renders > renders);

            // A whole device pixel further: the same phase, so the bitmap is reused and nothing is drawn.
            renders = probe.Renders;
            mover.Margin = new Thickness(10 + 1.5 / dpi, 10, 0, 0);
            Settle();
            Check("a text moved by a whole device pixel is not drawn again", probe.Renders == renders);

            // Hidden, a move asks for nothing; shown again at a new phase, it is drawn at that phase.
            mover.Visibility = Visibility.Hidden;
            Settle();
            renders = probe.Renders;
            mover.Margin = new Thickness(10 + 2.25 / dpi, 10, 0, 0);
            Settle();
            Check("a hidden text that moves is not drawn", probe.Renders == renders);
            mover.Visibility = Visibility.Visible;
            Settle();
            Check("a hidden text moved to a new phase is drawn again once shown", probe.Renders > renders);

            var shift = new TranslateTransform();
            mover.RenderTransform = shift;
            Settle();
            renders = probe.Renders;
            shift.X = .5 / dpi;
            Settle();
            Check("translation without layout updates the pixel phase", probe.Renders > renders);
            renders = probe.Renders;
            mover.Margin = new Thickness(10 + 3.25 / dpi, 10, 0, 0);
            Settle();
            Check("layout and translation agree on the phase after a whole pixel move", probe.Renders == renders);
            var scale = new ScaleTransform(1.25, 1.25);
            mover.RenderTransform = scale;
            Settle();
            renders = probe.Renders;
            scale.ScaleX = 1.5;
            Settle();
            Check("a replacement scale transform still changes the text grid", probe.Renders > renders);

            CheckSwitchWords(Check);
            CheckHostSize(window, Check);
            CheckBackdrops(window, Check);
            CheckAdjacentLabels(window, Check);
            CheckEdges(window, Check);
            CheckGlow(window, Check);
            CheckHeaderOverGlow(window, Check);
            CheckMonitorClearType(window, Check);
            CheckStripClearType(window, Check);
        }
        finally { window.Close(); }
        return failures == 0 ? 0 : 1;
    }

    // The weather page's switch: the room above and below each word in the chosen fill is the same but for the pixel an odd
    // difference leaves over. "小" and "时" reach less far down than "多", so on one baseline for all three they stood high.
    private static void CheckSwitchWords(Action<string, bool> check)
    {
        string[] names = ["小时", "多日", "详情"];
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
        {
            var off = names.Select(name =>
            {
                var words = AgendaDraw.Label(name, 12, "#FFFFFF", whole: true);
                var face = new Border { Height = 20, Child = words, Background = Brushes.Black, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
                var root = new Grid { UseLayoutRounding = true, Children = { face } };
                VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
                words.FitHeight(face, 20, names);
                root.Measure(new Size(200, 60)); root.Arrange(new Rect(0, 0, 200, 60)); root.UpdateLayout();
                return InkMiddle(face, 0, face.ActualWidth, scale) - face.ActualHeight * scale / 2;
            }).ToArray();
            check($"the weather switch's words are in the middle of its fill at {scale:0%} (off by {string.Join(", ", off.Select(o => o.ToString("0.00")))} pixels)", off.All(o => Math.Abs(o) <= .75));
        }
    }

    private static void CheckHostSize(Window window, Action<string, bool> check)
    {
        var source = (HwndSource)PresentationSource.FromVisual(window);
        var dpi = VisualTreeHelper.GetDpi(window);
        double left = window.Left, top = window.Top, width = window.Width, height = window.Height;
        int sizes = 0;
        IntPtr CountSize(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x0005) sizes++; // WM_SIZE
            return IntPtr.Zero;
        }
        void Resize(double w, double h)
        {
            sizes = 0;
            bool resized = WindowsHost.TryResizePanel(window, w, h);
            Settle();
            check("a two-axis resize sends one WM_SIZE and preserves the panel origin",
                resized && sizes == 1 && window.Left == left && window.Top == top);
            check("WPF picks up both host dimensions at the window DPI",
                Math.Abs(window.Width - w) * dpi.DpiScaleX <= .501 && Math.Abs(window.Height - h) * dpi.DpiScaleY <= .501);
        }
        source.AddHook(CountSize);
        try { Resize(363, 207); Resize(width, height); }
        finally { source.RemoveHook(CountSize); }
    }

    private static void CheckBackdrops(Window window, Action<string, bool> check)
    {
        var look = PanelTheme.Main;
        var mail = AgendaDraw.Label("邮箱", 12, look.Primary);
        var apps = AgendaDraw.Label("应用", 12, look.Secondary);
        Button Segment(InkCentredText label, bool on) =>
            AgendaDraw.Segment(look, label, label.Text.Text, on, () => { }, _ => { }, 24, new Thickness(8, 0, 8, 0));
        var track = AgendaDraw.Segments(look, [Segment(apps, false), Segment(mail, true)], 1, null, false, fit: true);
        track.HorizontalAlignment = HorizontalAlignment.Right;
        track.VerticalAlignment = VerticalAlignment.Top;
        var glow = new Border { Width = 30, Height = 52, Background = Brushes.Blue, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var page = new Grid { Children = { glow, new Border { Background = Brushes.Gray, Margin = new Thickness(0, 60, 0, 0) } } };
        var root = new Grid { Background = Brushes.Black, Children = { new Grid { Children = { page } }, track } };
        window.Content = root;
        Settle();
        var selected = TextSurface.Behind(mail.Text);
        check("the chosen and idle labels see distinct solid backgrounds above a two-column page",
            selected.HasValue && TextSurface.Behind(apps.Text) is { } other && selected != other);
        glow.HorizontalAlignment = HorizontalAlignment.Right;
        Settle();
        check("real overlapping artwork still uses grayscale", TextSurface.Behind(mail.Text) == null);
        glow.Visibility = Visibility.Collapsed;
        root.Opacity = .7;
        Settle();
        check("a translucent switch stays grayscale", TextSurface.Behind(mail.Text) == null);

        var list = new ViewportStack { Margin = new Thickness(0, 0, 0, 24) };
        for (int i = 0; i < 6; i++)
        {
            var words = new NoticeRowTexts();
            words.Children.Add(UI.Fixed("排查问题原因", 12.5, NoticeLines.RowTitleLine, look.Primary, FontWeights.SemiBold));
            words.Children.Add(UI.Fixed("刚刚", 11, NoticeLines.RowTitleLine, look.Tertiary));
            words.Children.Add(UI.Fixed("运行中", 12, NoticeLines.RowPreviewLine, look.Secondary));
            list.Children.Add(new Border { Child = words, Padding = new Thickness(7) });
        }
        var scroll = new ScrollViewer { Content = list, Height = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        NoticeFade.Rows(scroll, list, 24);
        window.Content = new Border { Background = Brushes.Black, Child = scroll };
        Settle();
        bool Solid(int index) => ((NoticeRowTexts)((Border)list.Children[index]).Child).Children.Cast<Visual>().All(label => TextSurface.Behind(label) != null);
        check("the bottom fade leaves the title, time and preview above it on a solid background", Solid(0) && !Solid(1));
        scroll.ScrollToVerticalOffset(50);
        Settle();
        check("scrolling a faded row up restores its backdrop", Solid(1) && !Solid(2));
        scroll.ScrollToEnd();
        Settle();
        check("the last row is clear at the end of the list", Solid(5) && list.Children.Cast<UIElement>().All(row => row.OpacityMask == null));
    }

    private static void CheckAdjacentLabels(Window window, Action<string, bool> check)
    {
        var title = new BrowserLabel { Text = "湿度", FontSize = 11, Height = 15 };
        var value = new BrowserLabel { Text = "58%", FontSize = 13 };
        var column = new Canvas { Background = Brushes.White, Children = { title, value } };
        window.Content = column;
        Rest();
        check("the heading is painted with known ink bounds", title.TextBounds.HasValue);
        if (title.TextBounds is not { } ink) return;
        Canvas.SetTop(value, ink.Bottom);
        Rest();
        check("the value below a heading has a solid background", value.OnGround);

        // Recheck the value before the heading's queued paint, as when switching themes.
        title.InvalidateArrange();
        title.Arrange(new Rect(title.DesiredSize));
        DeferPaint(title);
        BrowserLabel.RefreshBackground(value);
        check("a pending heading repaint keeps its transparent bitmap padding out of the next row",
            title.TextBounds == ink && value.OnGround);
        Settle();
        Canvas.SetTop(value, ink.Top + ink.Height / 2);
        Settle();
        BrowserLabel.RefreshBackground(value);
        check("a value overlapping the heading's actual ink still uses grayscale", !value.OnGround);

        // WPF has already replaced the bitmap with a longer line. The original bounds no longer apply.
        value.Arrange(new Rect(new Point(ink.Right + 3, 0), value.DesiredSize));
        title.Text = "室外相对湿度";
        title.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        title.Arrange(new Rect(title.DesiredSize));
        check("new glyphs extending past the old heading still occlude the value",
            title.TextBounds == null && TextSurface.Behind(value, []) == null);

        [System.Runtime.CompilerServices.UnsafeAccessor(System.Runtime.CompilerServices.UnsafeAccessorKind.Method,
            Name = "SuppressNativeWhileDeferred")]
        static extern void DeferPaint(BrowserLabel label);
    }

    private static void CheckEdges(Window window, Action<string, bool> check)
    {
        var hover = new Border { Background = Brushes.Blue, Opacity = 0 };
        var label = new BrowserLabel { Text = "小时", FontSize = 11 };
        var button = new Grid { Background = Brushes.Black, Children = { hover, label } };
        window.Content = button;
        Settle();
        check("an invisible hover layer does not obscure the theme color", TextSurface.Behind(label) == Colors.Black);
        hover.Opacity = .5;
        check("a visible overlay still uses grayscale", TextSurface.Behind(label) == null);

        // The planner's fields lay their fill under the whole frame, which must not count as something drawn over the ground.
        foreach (bool ring in new[] { true, false })
        {
            var field = AgendaFields.Box(PanelTheme.Main, _ => { }, ring: ring);
            field.Text = "19:30"; field.Background = Brushes.Navy;
            window.Content = new Grid { Background = Brushes.Black, Children = { field } };
            Settle();
            check($"a planner field{(ring ? " with a ring" : "")} shows its words' ground", field.Template.FindName("PART_ContentHost", field) is Visual words && TextSurface.Behind(words) == Colors.Navy);
        }

        // The arrow at the end of a usage row, level with the row's figures as they are drawn (RowMark). Rows of an even and an odd
        // height: the figures move by half a pixel, which rounds either way.
        foreach (double high in new[] { 17d, 18 })
        {
            var figure = UI.Centered("26.4M", 11, "#FFFFFF");
            figure.HorizontalAlignment = HorizontalAlignment.Left;
            var arrow = new RowMark(UI.CenteredSymbol("›", 12, "#FFFFFF"), figure, figure) { HorizontalAlignment = HorizontalAlignment.Right };
            var usage = new Grid { Width = 80, Height = high, Background = Brushes.Black, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left, Children = { figure, arrow } };
            window.Content = new Grid { Background = Brushes.Black, UseLayoutRounding = true, Children = { usage } }; // as the panel's window
            Settle();
            double scale = VisualTreeHelper.GetDpi(usage).PixelsPerDip, apart = InkMiddle(usage, 0, 45, scale) - InkMiddle(usage, 65, 80, scale);
            check($"a usage row {high} high has its arrow level with its figures ({apart:0.00} pixels apart)", Math.Abs(apart) <= .3);
        }

        var rows = new StackPanel();
        for (int i = 0; i < 8; i++)
            rows.Children.Add(new BrowserLabel { Text = "19:30", FontSize = 11, Height = 20 });
        var scroll = new ScrollViewer { Content = rows, Height = 100, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        NoticeFade.Foot(scroll, 24);
        window.Content = new Border { Background = Brushes.Black, Child = scroll };
        Settle();
        bool Solid(int row) => TextSurface.Behind(rows.Children[row]) == Colors.Black;
        check("only the rows crossing the viewer fade use grayscale", Solid(0) && Solid(2) && !Solid(3) && !Solid(4));
        scroll.ScrollToVerticalOffset(40);
        Settle();
        check("a scrolled label regains its solid backdrop above the fade", Solid(3) && Solid(4) && !Solid(5));
        scroll.ScrollToEnd();
        Settle();
        check("the final row regains its backdrop when the viewer mask clears", Solid(7));
        scroll.OpacityMask = Brushes.Gray;
        check("an unrecognized mask is never assumed opaque", !Solid(7));

        var columns = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < 6; i++) columns.Children.Add(new BrowserLabel { Text = "文件", Width = 40 });
        var across = new ScrollViewer { Width = 200, Content = columns, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var mask = new LinearGradientBrush(new GradientStopCollection
        {
            new(Colors.Transparent, 0), new(Colors.Black, .08), new(Colors.Black, .9), new(Colors.Transparent, 1)
        }, new Point(), new Point(1, 0));
        across.OpacityMask = mask;
        window.Content = new Border { Background = Brushes.Black, Child = across };
        Settle();
        bool Clear(int i) => TextSurface.Behind(columns.Children[i]) == Colors.Black;
        check("horizontal fades protect both edges while keeping the middle clear", !Clear(0) && Clear(2) && !Clear(4));
        mask.RelativeTransform = new TranslateTransform(.5, 0);
        check("a transformed gradient is not a plain edge fade", !Clear(2));
    }

    // The middle of the ink between two places across, in device pixels: a row the ink only touches counts for as much as it holds.
    private static double InkMiddle(FrameworkElement drawn, double from, double to, double scale)
    {
        int width = (int)Math.Ceiling(drawn.ActualWidth * scale), height = (int)Math.Ceiling(drawn.ActualHeight * scale);
        var picture = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(drawn);
        var pixels = new byte[width * height * 4];
        picture.CopyPixels(pixels, width * 4, 0);
        var rows = Enumerable.Range(0, height).Select(y => (double)Enumerable.Range((int)(from * scale), (int)((to - from) * scale)).Max(x => pixels[(y * width + x) * 4 + 1])).ToArray();
        double most = rows.Max();
        int top = Array.FindIndex(rows, r => r > most * .12), foot = Array.FindLastIndex(rows, r => r > most * .12);
        return (top + 1 - rows[top] / most + foot + rows[foot] / most) / 2;
    }

    private static void CheckGlow(Window window, Action<string, bool> check)
    {
        var glow = new TextGlow(new Rect(-20, -10, 160, 100), Color.FromArgb(64, 255, 0, 0), [(0, 1), (1, 0)]);
        var label = new BrowserLabel { Text = "今天", FontSize = 15, Margin = new Thickness(10, 10, 0, 0) };
        var root = new Grid { Background = Brushes.Black, Children = { glow, label } };
        window.Content = root;
        Settle();
        var ground = TextSurface.ForLabel(label, null, out var map);
        check("the glow is sampled in label coordinates over the real base", ground == Colors.Black && map != null &&
            map.At(50, 30, Colors.Black).R == 64 && map.At(90, 30, Colors.Black).R == 32 && map.At(140, 30, Colors.Black).R == 0);
        check("a renderer without gradient support still declines the glow", TextSurface.Behind(label) == null);
        // Text over a glow is drawn for the place it has in the glow, so only once the layout rests: new and moving text in
        // grayscale (or with the bitmap it has), and a glow in a new color has the text over it drawn again.
        var started = System.Diagnostics.Stopwatch.StartNew();
        var late = new BrowserLabel { Text = "明天", FontSize = 15 };
        // Moved by what holds it, as a row is by its list: a label given another margin is laid out and drawn again itself.
        var holder = new Border { Margin = new Thickness(10, 40, 0, 0), Child = late };
        root.Children.Add(holder);
        Settle();
        bool gray = late.IsPainted && !late.OnGround && late.OverGlow == null;
        bool measured = started.ElapsedMilliseconds < 90;
        check("new text over a glow is drawn in grayscale while the layout is not at rest" + (measured ? "" : " (not measured: the machine was too slow)"),
            !measured || gray);
        Rest();
        check("text over a glow is drawn for the glow once the layout rests", late.OnGround && late.OverGlow is { Bounds.Y: -50 } &&
            label.OnGround && label.OverGlow is { Bounds.Y: -20 });
        started.Restart();
        holder.Margin = new Thickness(10, 60, 0, 0);
        Settle();
        // Either the bitmap it had (nothing asked it to draw again) or grayscale (it was laid out again), not the glow at this place.
        bool kept = late.IsPainted && late.OverGlow is null or { Bounds.Y: -50 };
        measured = started.ElapsedMilliseconds < 90;
        check("text that moves over a glow is not drawn for the glow at each place on the way" + (measured ? "" : " (not measured: the machine was too slow)"), !measured || kept);
        Rest();
        check("and is drawn for its new place once the layout rests", late.OnGround && late.OverGlow is { Bounds.Y: -70 });
        glow.Paint(Color.FromArgb(64, 0, 0, 255), [(0, 1), (1, 0)]);
        BrowserLabel.Resettle(root);
        Rest();
        check("a glow in another color has the text over it drawn again", late.OverGlow is { Glow.Tint.B: 255 } && label.OverGlow is { Glow.Tint.B: 255 });
        root.Children.Remove(holder);
        Settle();

        // Words side by side: ink that reaches less than half a pixel into the next box is not artwork behind it.
        var first = new BrowserLabel { Text = "合计", FontSize = 15 };
        var second = new BrowserLabel { Text = "本轮", FontSize = 15 };
        var side = new Canvas { Children = { first, second } };
        window.Content = new Border { Background = Brushes.Black, Child = side };
        Canvas.SetLeft(second, 200);
        Rest();
        double edge = first.TextBounds is { } ink ? ink.Right : double.NaN;
        Canvas.SetLeft(second, edge - .3);
        Settle();
        bool touching = TextSurface.Behind(second) == Colors.Black;
        Canvas.SetLeft(second, edge - 3);
        Settle();
        check("words whose ink only touches the next box leave it on its ground, words over it do not",
            !double.IsNaN(edge) && touching && TextSurface.Behind(second) == null);
        window.Content = root;
        Settle();
        root.Opacity = .7;
        check("a transparent window or panel cannot use the glow as an opaque backdrop",
            TextSurface.ForLabel(label, null, out var faded) == null && faded == null);
        root.Opacity = 1;
        root.Children.Insert(1, new Border { Background = Brushes.Blue });
        Settle();
        check("artwork above the glow still prevents LCD compositing", TextSurface.ForLabel(label, null, out var art) == null && art == null);
    }

    // The notices page's filter in the header: its words lie over the glow inside the page, with the switch's see-through track and
    // the chosen segment's fill between them.
    private static void CheckHeaderOverGlow(Window window, Action<string, bool> check)
    {
        static Brush Fill(byte alpha, Color color) { var brush = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)); brush.Freeze(); return brush; }
        var glow = new TextGlow(new Rect(-20, -40, 160, 100), Color.FromArgb(64, 255, 0, 0), [(0, 1), (1, 0)]);
        var column = new Grid { Children = { glow } };
        var page = new Grid { Children = { column } };
        var stage = new PageStage { Margin = new Thickness(0, 30, 0, 0), Children = { page } };
        var label = new BrowserLabel { Text = "全部", FontSize = 15 };
        var segment = new Border { Child = label, Background = Brushes.Transparent };
        var track = new Border { Background = Fill(51, Colors.White), Child = segment, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        window.Content = new Border { Background = Brushes.Black, Child = new Grid { Children = { new ClipGrid { Children = { stage } }, new Grid { Children = { track } } } } };
        Rest();
        // The glow lies from -20,-10 to 140,90 here; its middle at 60,40.
        byte Red(double x, double y) => label.OverGlow is { } map ? map.At(x, y, Colors.Black).R : (byte)0;
        check("words in the header are drawn for the glow of the page and the track over it",
            label.OnGround && Red(60, 40) == 102 && Red(140, 40) == 51);
        segment.Background = Fill(128, Colors.Blue);
        BrowserLabel.RefreshBackground(track);
        check("the chosen segment's fill over the track is taken in at once", label.OnGround && Red(60, 40) == 51);
        page.Opacity = .5;
        check("a fading page's glow is not a known ground", TextSurface.ForLabel(label, null, out _) == null);
        page.Opacity = 1;
        column.Children.Add(new Border { Background = Brushes.Blue, Margin = new Thickness(0, -30, 0, 0) });
        Settle();
        check("artwork in the page over its glow is not a known ground", TextSurface.ForLabel(label, null, out _) == null);
        column.Children.RemoveAt(1);
        stage.Clip = new RectangleGeometry(new Rect(0, -20, 400, 200));
        Settle();
        check("a glow cut off within the words is not a known ground", TextSurface.ForLabel(label, null, out _) == null);
    }

    private sealed class MonitorTextProbe : RasterTextElement
    {
        public Color? SeenGround;
        public PixelGrid? SeenGrid;
        public bool DefaultScopeKeepsState;
        protected override void OnRender(DrawingContext dc)
        {
            double ppd = MonitorDraw.PixelsPerDip(this);
            using var on = MonitorDraw.On(this, ppd);
            SeenGround = MonitorDraw.CurrentGround;
            SeenGrid = MonitorDraw.CurrentGrid;
            using (default(MonitorDraw.GridScope)) { }
            DefaultScopeKeepsState = MonitorDraw.CurrentGround == SeenGround && MonitorDraw.CurrentGrid == SeenGrid;
            var text = MonitorDraw.Text("网络 CPU", 12, "#FFFFFF", ppd, strong: true);
            MonitorDraw.BaselineKept(dc, text, 6, 16);
        }
    }

    private static void CheckMonitorClearType(Window window, Action<string, bool> check)
    {
        var probe = new MonitorTextProbe { Width = 120, Height = 28, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var root = new Border { Background = Brushes.Black, Child = probe };
        TextClarity.SetClearType(root, true);
        window.Content = root;
        Settle();
        double dpi = VisualTreeHelper.GetDpi(probe).PixelsPerDip;
        int w = (int)Math.Ceiling(120 * dpi), h = (int)Math.Ceiling(28 * dpi);
        var image = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        image.Render(root);
        var pixels = new byte[w * h * 4];
        image.CopyPixels(pixels, w * 4, 0);
        int subpixel = 0, lit = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i] > 0 || pixels[i + 1] > 0 || pixels[i + 2] > 0) lit++;
            if (pixels[i] != pixels[i + 1] || pixels[i + 1] != pixels[i + 2]) subpixel++;
        }
        check($"MonitorDraw.On captures opaque ground ({probe.SeenGround}), default GridScope preserves state ({probe.DefaultScopeKeepsState}), grid ({probe.SeenGrid}), lit ({lit}), and BaselineKept renders ClearType subpixels ({subpixel})",
            probe.SeenGround == Colors.Black && probe.SeenGrid is not null && probe.DefaultScopeKeepsState && lit > 0 && subpixel > 0);

        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Grayscale);
        probe.InvalidateVisual();
        Settle();
        image.Clear();
        image.Render(root);
        image.CopyPixels(pixels, w * 4, 0);
        int graySubpixel = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            if (pixels[i] != pixels[i + 1] || pixels[i + 1] != pixels[i + 2]) graySubpixel++;
        check("MonitorDraw falls back to grayscale without ClearType subpixels on translucent surfaces",
            probe.SeenGround == null && graySubpixel == 0);
        TextOptions.SetTextRenderingMode(root, TextRenderingMode.Auto);
    }

    // The collapsed row's readings are drawings inside their element. Another part before them in the row took their ClearType away, and
    // letters first drawn while the row faded in stayed gray (a dial's letter changes with nothing).
    private static void CheckStripClearType(Window window, Action<string, bool> check)
    {
        var strip = new MonitorStrip([new CompactReading { Item = CompactMonitorItems.Memory, ShowValue = false }],
            new StripColors(MonitorColors.For(MonitorPalette.Sea)), 1, true, new StripPresence(), VisualTreeHelper.GetDpi(window).PixelsPerDip) { Width = 40, Margin = new Thickness(60, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var row = new Grid { Children = { new Border { Width = 40, Height = 20, Background = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }, strip } };
        var root = new Border { Background = Brushes.Black, Child = row };
        TextClarity.SetClearType(root, true);
        row.Opacity = .5;
        window.Content = root;
        strip.Update(null, false);
        Settle();
        bool faded = Colored();
        row.Opacity = 1;
        strip.InvalidateVisual();
        Settle();
        check("the collapsed row's letters are gray while the row fades and take ClearType once it is opaque, with another part before them", !faded && Colored());

        // Without a reading the dial is its gray track alone, so any color is the letter's.
        bool Colored()
        {
            double dpi = VisualTreeHelper.GetDpi(root).PixelsPerDip;
            int w = (int)Math.Ceiling(120 * dpi), h = (int)Math.Ceiling(28 * dpi);
            var image = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            image.Render(root);
            var pixels = new byte[w * h * 4];
            image.CopyPixels(pixels, w * 4, 0);
            for (int i = 0; i < pixels.Length; i += 4) if (Math.Abs(pixels[i] - pixels[i + 2]) > 24) return true;
            return false;
        }
    }

    // Long enough for the settled layout's timer (BrowserLabel.SettledLayout: 100 ms without a layout change).
    private static void Rest()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(400) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
        Settle();
    }

    private static void Settle()
    {
        for (int i = 0; i < 3; i++) Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { });
    }
}
