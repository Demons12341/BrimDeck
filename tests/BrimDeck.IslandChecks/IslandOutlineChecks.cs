using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

// Off-screen pixel comparison for replacing IslandBorder's StreamGeometry outline clip with PixelClip's
// zero-surface rectangular clip across pages, page transitions, opening/closing, DPI scales, themes
// (smooth and pixel-stepped), corner radii, screen edges, and deliberate spill probes.
// Run with: dotnet run -c Release --project tests/BrimDeck.IslandChecks -- outline
internal static class IslandOutlineChecks
{
    private sealed class PanelRig
    {
        public readonly Grid Stage = new() { Background = null };
        public readonly Grid HoverZone = new() { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        public readonly IslandBorder Island = new()
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Background = Brushes.Black,
            BorderThickness = new Thickness(0),
            MaterialOpacity = 1,
            SurfaceOpacity = 1,
            RimOpacity = 1,
            TopRimOpacity = 0,
            ClipToBounds = true
        };
        public readonly Grid IslandContent = new();
        public readonly Grid ContentLayer = new();
        public readonly Border MusicIndicator = new() { Height = 4, Width = 80, Background = Brushes.Gray, Visibility = Visibility.Collapsed };
        public readonly Grid Compact = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden, Opacity = 0 };
        public readonly ClipGrid ExpandedContent = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Visibility = Visibility.Visible, Opacity = 1 };
        public readonly ClipGrid ContentCanvas = new() { HorizontalAlignment = HorizontalAlignment.Center };
        public readonly RowDefinition ToolbarRow = new() { Height = new GridLength(36) };
        public readonly PageStage PageHost = new();
        public readonly Grid UsageContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid MonitorContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid MusicContent = new() { Visibility = Visibility.Collapsed, Background = Brushes.Transparent };
        public readonly Grid NoticesContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid ShelfContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid WeatherContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid DevicesContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid AgendaContent = new() { Visibility = Visibility.Collapsed };
        public readonly Grid LeavingContent = new();
        public readonly ClipCanvas GestureLayer = new() { ClipToBounds = true, IsHitTestVisible = false };
        public readonly Grid Toolbar = new() { Height = 36, VerticalAlignment = VerticalAlignment.Top };
        public readonly Border PageSwitch = new() { Width = 140, Height = 28, CornerRadius = new CornerRadius(8), Background = UI.Brush("#26FFFFFF"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        public readonly Grid ToolbarActions = new();
        public readonly StackPanel ToolbarRightStack = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        public readonly Border SettingsChip = new() { Width = 28, Height = 24, CornerRadius = new CornerRadius(6), Background = UI.Brush("#20FFFFFF"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        public readonly Grid ShelfToolbar = new() { Visibility = Visibility.Collapsed };
        public readonly Grid NoticeToolbar = new() { Visibility = Visibility.Collapsed };

        public bool WeatherHasClassicGlow;
        public bool NoticesHasGlow;
        public double ShelfStackedOutset;
        public double PanelScale = 1;
        public ScreenEdge Edge = ScreenEdge.Top;

        public PanelRig()
        {
            PixelClip.SetWhole(Stage, true);
            // Only the island takes the clip under test. Keep the probes' fractional content and stage offsets.
            Island.UseLayoutRounding = true;
            IslandContent.UseLayoutRounding = false;
            ContentCanvas.RowDefinitions.Add(ToolbarRow);
            ContentCanvas.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(PageHost, 1);
            Grid.SetRow(LeavingContent, 0); Grid.SetRowSpan(LeavingContent, 2);
            Grid.SetRow(GestureLayer, 0); Grid.SetRowSpan(GestureLayer, 2);
            foreach (var p in AllPages()) PageHost.Children.Add(p);
            ContentCanvas.Children.Add(PageHost);
            ContentCanvas.Children.Add(LeavingContent);
            ContentCanvas.Children.Add(GestureLayer);

            ToolbarActions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ToolbarActions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(ToolbarRightStack, 0);
            Grid.SetColumn(SettingsChip, 1);
            ToolbarActions.Children.Add(ToolbarRightStack);
            ToolbarActions.Children.Add(SettingsChip);

            Toolbar.Children.Add(new Border { Width = 44, Height = 16, Background = UI.Brush("#33FFFFFF"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            Toolbar.Children.Add(PageSwitch);
            Toolbar.Children.Add(ShelfToolbar);
            Toolbar.Children.Add(NoticeToolbar);
            Toolbar.Children.Add(ToolbarActions);

            ExpandedContent.Children.Add(ContentCanvas);
            ExpandedContent.Children.Add(Toolbar);

            Compact.Children.Add(new Border { Width = 180, Height = 22, CornerRadius = new CornerRadius(4), Background = UI.Brush("#AAFFFFFF") });

            ContentLayer.Children.Add(MusicIndicator);
            ContentLayer.Children.Add(Compact);
            ContentLayer.Children.Add(ExpandedContent);

            IslandContent.Children.Add(ContentLayer);
            Island.Child = IslandContent;
            HoverZone.Children.Add(Island);
            Stage.Children.Add(HoverZone);

            Island.RectClipMode = b => IslandClip.Evaluate(b, MakeParts(), out _);
        }

        public FrameworkElement[] AllPages() =>
            [UsageContent, MonitorContent, MusicContent, NoticesContent, ShelfContent, WeatherContent, DevicesContent, AgendaContent];

        public IslandClip.Parts MakeParts() => new(
            IslandContent,
            ContentLayer,
            MusicIndicator,
            Compact,
            HoverFrames: null,
            ExpandedContent,
            Toolbar,
            ToolbarActions,
            ShelfToolbar,
            NoticeToolbar,
            ContentCanvas,
            PageHost,
            LeavingContent,
            GestureLayer,
            MusicContent,
            WeatherContent,
            NoticesContent,
            ShelfContent,
            WeatherHasClassicGlow,
            NoticesHasGlow,
            ShelfStackedOutset,
            HasCompactFade: false,
            HasFxMarks: false);

        public void ShowOnly(FrameworkElement active)
        {
            foreach (var p in AllPages())
            {
                PageHost.Unfreeze(p);
                p.RenderTransform = Transform.Identity;
                p.RenderTransformOrigin = new Point(0, 0);
                p.Opacity = 1;
                p.Visibility = ReferenceEquals(p, active) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        public void ApplyTheme(PanelLook look, double dpi)
        {
            Island.Background = UI.Brush(look.Hex("surface"));
            look.Dress(Island, dpiScale: dpi);
            look.Text(Island);
        }

        public void ConfigureFrame(ScreenEdge edge, double pageW, double pageH, double panelScale, bool floating, double? cornerOverride = null, double islandWOverride = double.NaN, double islandHOverride = double.NaN, double shoulder = 0)
        {
            Edge = edge;
            PanelScale = panelScale;
            var frame = EdgeFrame.For(edge, 1920, 1080, new DipRect(0, 0, 1920, 1032));
            PixelClip.SetLayout(Stage, Turn(frame.Matrix));
            PixelClip.SetLayout(IslandContent, Turn(frame.Upright));
            UI.Scale(ExpandedContent, panelScale);

            double headerExtra = floating || edge != ScreenEdge.Top ? CollapsedLimits.FloatingHeaderExtra : 0;
            bool across = frame.Across;
            double targetIslandW = across ? pageH * panelScale + headerExtra : pageW * panelScale;
            double targetIslandH = across ? pageW * panelScale : pageH * panelScale + headerExtra;
            double islandW = double.IsNaN(islandWOverride) ? targetIslandW : islandWOverride;
            double islandH = double.IsNaN(islandHOverride) ? targetIslandH : islandHOverride;

            double r = cornerOverride ?? (PanelHeader.PanelRadius * panelScale);
            Island.Width = islandW;
            Island.Height = islandH;
            Island.ShoulderRadius = shoulder;
            Island.CornerRadius = floating ? new CornerRadius(r) : new CornerRadius(0, 0, r, r);
            Island.TopRimOpacity = floating ? 1 : 0;

            ExpandedContent.Width = across ? pageW : islandW / panelScale;
            ExpandedContent.Height = pageH;
            ExpandedContent.Margin = new Thickness(0, headerExtra, 0, 0);
            (ExpandedContent.HorizontalAlignment, ExpandedContent.VerticalAlignment) = edge switch
            {
                ScreenEdge.Bottom => (HorizontalAlignment.Center, VerticalAlignment.Bottom),
                ScreenEdge.Left => (HorizontalAlignment.Left, VerticalAlignment.Center),
                ScreenEdge.Right => (HorizontalAlignment.Right, VerticalAlignment.Center),
                _ => (HorizontalAlignment.Center, VerticalAlignment.Top)
            };

            ContentCanvas.Width = pageW;
            ContentCanvas.Height = pageH;

            var header = PanelHeader.ForPanel(pageH);
            ToolbarRow.Height = new GridLength(header.Row);
            Toolbar.Height = header.Height;
            PageSwitch.Height = header.SwitchHeight;
            PageSwitch.Margin = new Thickness(header.Side, 0, 0, 0);
            SettingsChip.Height = header.SettingsHeight;
            ToolbarActions.Margin = new Thickness(0, 0, header.RightMargin, 0);
        }

        private static Transform Turn((double M11, double M12, double M21, double M22) m)
        {
            if (m == (1, 0, 0, 1)) return Transform.Identity;
            var t = new MatrixTransform(new Matrix(m.M11, m.M12, m.M21, m.M22, 0, 0));
            t.Freeze();
            return t;
        }
    }

    private readonly record struct DiffStats(
        IslandBorder.ClipKind ActiveClip,
        bool HasNoWpfClipLayer,
        int MaxDiffAll,
        int MaxDiffEmptyIsland,
        int MaxDiffChild,
        int MaxDiffOutside,
        int DiffPixelsAll,
        int DiffPixelsChild,
        int DiffPixelsOutside);

    private static (byte[] Pixels, int W, int H) RenderOffscreen(FrameworkElement root, double dipW, double dipH, double dpi)
    {
        VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
        root.Measure(new Size(dipW, dipH));
        root.Arrange(new Rect(0, 0, dipW, dipH));
        root.UpdateLayout();
        int pw = Math.Max(1, (int)Math.Ceiling(dipW * dpi));
        int ph = Math.Max(1, (int)Math.Ceiling(dipH * dpi));
        var rtb = new RenderTargetBitmap(pw, ph, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        rtb.Render(root);
        var px = new byte[pw * ph * 4];
        rtb.CopyPixels(px, pw * 4, 0);
        return (px, pw, ph);
    }

    private const double StagePad = 16;

    private static DiffStats Compare(PanelRig rig, double dpi, double extraLeft = 0)
    {
        rig.HoverZone.Margin = new Thickness(StagePad + extraLeft, StagePad, StagePad, StagePad);
        bool across = rig.Edge is ScreenEdge.Left or ScreenEdge.Right;
        double stageW = (across ? rig.Island.Height : rig.Island.Width) + 2 * StagePad + extraLeft;
        double stageH = (across ? rig.Island.Width : rig.Island.Height) + 2 * StagePad;

        // Pass 1: reference with AlwaysOutlineClip = true.
        IslandBorder.AlwaysOutlineClip = true;
        rig.Island.InvalidateArrange();
        rig.Island.InvalidateVisual();
        var (refPx, w, h) = RenderOffscreen(rig.Stage, stageW, stageH, dpi);

        // Pass 2: candidate with AlwaysOutlineClip = false.
        IslandBorder.AlwaysOutlineClip = false;
        rig.Island.InvalidateArrange();
        rig.Island.InvalidateVisual();
        var (candPx, w2, h2) = RenderOffscreen(rig.Stage, stageW, stageH, dpi);
        if (w != w2 || h != h2) throw new InvalidOperationException("Mismatched bitmap dimensions.");

        var activeSpec = rig.Island.ActiveClipSpec;
        var activeClip = activeSpec.Kind;
        bool noLayer = VisualTreeHelper.GetClip(rig.Island) is null;

        // Pass 3 & 4: empty-island baseline (children hidden, same clip mode) to separate IslandBorder's own
        // double-AA edge / inner-rim difference from any child clipping difference.
        var savedMode = rig.Island.RectClipMode;
        rig.IslandContent.Visibility = Visibility.Hidden;
        rig.Island.RectClipMode = _ => activeSpec;

        IslandBorder.AlwaysOutlineClip = true;
        rig.Island.InvalidateArrange();
        rig.Island.InvalidateVisual();
        var (refEmpty, _, _) = RenderOffscreen(rig.Stage, stageW, stageH, dpi);

        IslandBorder.AlwaysOutlineClip = false;
        rig.Island.InvalidateArrange();
        rig.Island.InvalidateVisual();
        var (candEmpty, _, _) = RenderOffscreen(rig.Stage, stageW, stageH, dpi);

        rig.Island.RectClipMode = savedMode;
        rig.IslandContent.Visibility = Visibility.Visible;

        int maxAll = 0, maxEmpty = 0, maxChild = 0, maxOut = 0;
        int cntAll = 0, cntChild = 0, cntOut = 0;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                int dAll = 0, dEmpty = 0, dChild = 0;
                for (int c = 0; c < 4; c++)
                {
                    int da = Math.Abs(refPx[o + c] - candPx[o + c]);
                    int de = Math.Abs(refEmpty[o + c] - candEmpty[o + c]);
                    int dc = Math.Abs((candPx[o + c] - candEmpty[o + c]) - (refPx[o + c] - refEmpty[o + c]));
                    if (da > dAll) dAll = da;
                    if (de > dEmpty) dEmpty = de;
                    if (dc > dChild) dChild = dc;
                }
                if (dEmpty > maxEmpty) maxEmpty = dEmpty;
                if (dAll > 0)
                {
                    cntAll++;
                    if (dAll > maxAll) maxAll = dAll;
                }
                if (dChild > 0)
                {
                    cntChild++;
                    if (dChild > maxChild) maxChild = dChild;
                }
                // Strictly outside the island's drawn outline (where even the unclipped empty island has alpha == 0).
                if (candEmpty[o + 3] == 0 && refEmpty[o + 3] == 0 && dAll > 0)
                {
                    cntOut++;
                    if (dAll > maxOut) maxOut = dAll;
                }
            }
        }
        return new DiffStats(activeClip, noLayer, maxAll, maxEmpty, maxChild, maxOut, cntAll, cntChild, cntOut);
    }

    // ---- Realistic page builders ----

    private static void FillUsage(PanelRig rig, double bottom = 16, double side = 6)
    {
        rig.UsageContent.Children.Clear();
        rig.UsageContent.Margin = new Thickness(side, 0, side, bottom);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 3, Rows = 1 };
        for (int i = 0; i < 3; i++)
        {
            var col = new Border
            {
                Padding = new Thickness(14, 2, 14, 0),
                BorderThickness = new Thickness(i > 0 ? 1 : 0, 0, 0, 0),
                BorderBrush = UI.Brush("#22FFFFFF"),
                Child = new Border { Background = UI.Brush("#18FFFFFF"), CornerRadius = new CornerRadius(6) }
            };
            grid.Children.Add(col);
        }
        rig.UsageContent.Children.Add(grid);
    }

    private static void FillMusic(PanelRig rig, double pageW, double pageH)
    {
        rig.MusicContent.Children.Clear();
        var layout = MusicLayout.Calculate(pageW, pageH, false, false, false, false);
        var c = layout.Metrics;
        rig.MusicContent.Margin = new Thickness(c.Side, 0, c.Side, 0);
        var body = new Grid();
        body.Children.Add(new Border
        {
            Height = layout.Cover, Width = layout.Cover, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, layout.CoverY, 0, 0), Background = UI.Brush("#557799FF"), CornerRadius = new CornerRadius(layout.CoverRadius)
        });
        body.Children.Add(new Border
        {
            Height = c.Bar, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.ProgressY, 0, 0),
            Background = UI.Brush("#66FFFFFF"), CornerRadius = new CornerRadius(2)
        });
        var controls = new Canvas { Width = layout.BodyWidth, Height = c.Play, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, layout.ControlsY, 0, 0) };
        void AddBtn(double x, double size)
        {
            var btn = new Border { Width = size + 16, Height = size + 16, CornerRadius = new CornerRadius((size + 16) / 2), Background = UI.Brush("#24FFFFFF") };
            Canvas.SetLeft(btn, x - 8);
            Canvas.SetTop(btn, (c.Play - size) / 2 - 8);
            controls.Children.Add(btn);
        }
        AddBtn(layout.ModeX, c.Mode);
        AddBtn(layout.TripletX, c.Skip);
        AddBtn(layout.TripletX + layout.TripletWidth / 2 - c.Play / 2, c.Play);
        double likeX = layout.TripletX + layout.TripletWidth + (layout.TripletX - layout.ModeX - c.Mode);
        double volSize = Math.Round(c.Mode * 1.25);
        double volX = Math.Min(likeX + Math.Round((c.Mode - volSize) / 2), layout.BodyWidth - volSize / 2 - 8);
        AddBtn(volX, volSize);
        rig.MusicContent.Children.Add(body);
        rig.MusicContent.Children.Add(controls);
    }

    private static void FillMonitor(PanelRig rig, PanelLook look, double pageW, double pageH)
    {
        rig.MonitorContent.Children.Clear();
        var header = PanelHeader.ForPanel(pageH);
        double bottom = pageH < 170 ? 10 : 16;
        rig.MonitorContent.Margin = new Thickness(header.ContentSide, 0, header.ContentSide, bottom);
        var plan = ExpandedLayout.For(ExpandedMonitor.Shown(ExpandedMonitor.Defaults()),
            pageW - 2 * header.ContentSide, pageH - header.Row - bottom, new ExpandedContent(2, 0), null, MonitorMain.Cpu, null);
        var colors = MonitorThemeColors.For(new DeckSettings(), look);
        var view = new MonitorView(plan, colors, MonitorMain.Cpu, ProcessSort.Cpu, _ => { }, _ => { }, _ => { }, _ => { }, false, false, new PowerOptions(PowerStyle.For(colors, look), 20, false, default, false), null, CoreDisplay.Auto, false, 8);
        view.Update(MonitorSnapshot.Empty(8, "Reading"), motion: false);
        rig.MonitorContent.Children.Add(view);
    }

    private static void FillDevices(PanelRig rig, PanelLook look, double pageW, double pageH)
    {
        rig.DevicesContent.Children.Clear();
        var header = PanelHeader.ForPanel(pageH);
        double bottom = pageH < 170 ? 10 : 16;
        rig.DevicesContent.Margin = new Thickness(header.ContentSide, 0, header.ContentSide, bottom);
        var layout = DevicesLayout.For(pageW - 2 * header.ContentSide, pageH - header.Row - bottom, 3, null);
        var inks = new DeviceInks(MonitorThemeColors.For(new DeckSettings(), look), [], 30, 15, look);
        var view = new DevicesView(layout, inks, null);
        view.Update([
            new DeviceBattery("m1", "Mouse", DeviceKind.Mouse, DeviceSource.Hid, 82),
            new DeviceBattery("k1", "Keyboard", DeviceKind.Keyboard, DeviceSource.Hid, 64),
            new DeviceBattery("h1", "Headphones", DeviceKind.Headphones, DeviceSource.Bluetooth, 45) { Charging = true }
        ], settled: true, motion: false);
        rig.DevicesContent.Children.Add(view);
    }

    private static void FillShelf(PanelRig rig, double pageW, double pageH, bool stacked)
    {
        rig.ShelfContent.Children.Clear();
        var layout = ShelfLayout.For(pageW, pageH, stacked: stacked);
        rig.ShelfContent.Margin = new Thickness(layout.Side, pageH < 150 ? 4 : 0, layout.Side, layout.Tier == ShelfTier.Compact ? 8 : 12);
        rig.ShelfStackedOutset = stacked ? layout.StripOutset : 0;
        var grid = new Grid();
        grid.Children.Add(new Border { Background = UI.Brush("#24FFFFFF"), CornerRadius = new CornerRadius(6) });
        if (stacked)
        {
            grid.Children.Add(new Border
            {
                Width = layout.Strip, HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-layout.StripOutset, 0, 0, 0),
                Background = UI.Brush("#30FFFFFF"), CornerRadius = new CornerRadius(8)
            });
        }
        rig.ShelfContent.Children.Add(grid);
    }

    private static void FillAgenda(PanelRig rig, double pageH)
    {
        rig.AgendaContent.Children.Clear();
        var header = PanelHeader.ForPanel(pageH);
        rig.AgendaContent.Margin = new Thickness(header.ContentSide, 0, header.ContentSide, 14);
        rig.AgendaContent.Children.Add(new Border { Background = UI.Brush("#20FFFFFF"), CornerRadius = new CornerRadius(8) });
    }

    private static void FillWeather(PanelRig rig, double pageH, bool classicGlow)
    {
        rig.WeatherContent.Children.Clear();
        var header = PanelHeader.ForPanel(pageH);
        rig.WeatherContent.Margin = new Thickness(header.ContentSide, 0, header.ContentSide, 14);
        rig.WeatherHasClassicGlow = classicGlow;
        var host = new Grid { ClipToBounds = false };
        if (classicGlow)
            host.Children.Add(new TextGlow(new Rect(-76, -80, 400, 300), Color.FromArgb(140, 255, 190, 80), NoticeGlow.Stops));
        host.Children.Add(new Border { Background = UI.Brush("#22FFFFFF"), CornerRadius = new CornerRadius(8) });
        rig.WeatherContent.Children.Add(host);
    }

    private static void FillNotices(PanelRig rig, double pageH, bool withGlow)
    {
        rig.NoticesContent.Children.Clear();
        var header = PanelHeader.ForPanel(pageH);
        rig.NoticesContent.Margin = new Thickness(header.ContentSide, 0, Math.Max(0, header.ContentSide - 6), 14);
        rig.NoticesHasGlow = withGlow;
        var column = new Grid { Margin = new Thickness(0, 4, 20, 0), ClipToBounds = false };
        if (withGlow)
        {
            var stops = new GradientStopCollection();
            foreach (var (offset, share) in NoticeGlow.Stops)
                stops.Add(new GradientStop(Color.FromArgb((byte)Math.Round(90 * share), 0x7A, 0xA8, 0xFF), offset));
            var brush = new RadialGradientBrush(stops); brush.Freeze();
            column.Children.Add(new Border
            {
                Width = 340, Height = 300, Margin = new Thickness(-60, -64, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Background = brush
            });
        }
        column.Children.Add(new Border { Background = UI.Brush("#22FFFFFF"), CornerRadius = new CornerRadius(6) });
        rig.NoticesContent.Children.Add(column);
    }

    private static int CheckLiveSwitch(PanelLook look)
    {
        int failures = 0;
        void Check(bool ok, string detail)
        {
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: {detail}");
            if (!ok) failures++;
        }

        foreach (double dpi in new[] { 1d, 1.25, 1.5 })
        foreach (var edge in new[] { ScreenEdge.Top, ScreenEdge.Bottom, ScreenEdge.Left, ScreenEdge.Right })
        {
            var rig = new PanelRig();
            rig.ApplyTheme(look, dpi);
            rig.HoverZone.HorizontalAlignment = HorizontalAlignment.Center;
            var root = new Grid { Children = { rig.Stage } };
            VisualTreeHelper.SetRootDpi(root, new DpiScale(dpi, dpi));
            void Layout()
            {
                root.Measure(new Size(1000, 800));
                root.Arrange(new Rect(0, 0, 1000, 800));
                root.UpdateLayout();
            }
            rig.ConfigureFrame(edge, 760, 300, 1, false);
            rig.ShowOnly(rig.MonitorContent);
            Layout();
            Point Position() => rig.MonitorContent.TransformToAncestor(root).Transform(new Point());
            var before = Position();
            double w = rig.Island.Width, h = rig.Island.Height;
            rig.PageHost.Freeze(rig.MonitorContent, rig.PageHost.ActualWidth, rig.PageHost.ActualHeight);
            rig.MusicContent.Visibility = Visibility.Visible;
            rig.ConfigureFrame(edge, 440, 200, 1, false);
            double endW = rig.Island.Width, endH = rig.Island.Height;
            double error = 0;
            foreach (double progress in new[] { 0d, .25, .5, .75, 1 })
            {
                rig.ConfigureFrame(edge, 440, 200, 1, false, islandWOverride: w + (endW - w) * progress,
                    islandHOverride: h + (endH - h) * progress);
                Layout();
                error = Math.Max(error, (Position() - before).Length);
            }
            rig.PageHost.Unfreeze(rig.MonitorContent);
            Check(error < .01, $"leaving {edge} @ {dpi * 100}% max drift={error:0.###} DIP");
        }

        var live = new PanelRig();
        live.ConfigureFrame(ScreenEdge.Top, 440, 200, 1, false);
        live.ShowOnly(live.MusicContent);
        FillWeather(live, 200, classicGlow: true);
        var window = new Window
        {
            Left = -20000, Top = -20000, Width = 640, Height = 360, WindowStyle = WindowStyle.None,
            ShowInTaskbar = false, ShowActivated = false, Content = live.Stage
        };
        int completions = 0;
        var handover = new PageHandover(live.LeavingContent)
        {
            MotionEnded = () => { completions++; live.Island.InvalidateArrange(); }
        };
        void Switch(Grid from, Grid to)
        {
            var stage = live.PageHost;
            var change = handover.BeginLiveSwitch(stage, from, to, stage.ActualWidth, stage.ActualHeight)!.Value;
            to.Visibility = Visibility.Visible;
            handover.SendLive(stage, change, to, Handover.Forward);
            live.Island.InvalidateArrange();
            window.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.Loaded, () => window.UpdateLayout());
        }
        try
        {
            window.Show();
            HandoverAndTextChecks.Wait(80);
            Switch(live.MusicContent, live.WeatherContent);
            var initial = live.Island.ActiveClip;
            int visible = 0, missed = 0;
            for (int i = 0; i < 6; i++)
            {
                HandoverAndTextChecks.Wait(18);
                if (live.WeatherContent.Opacity <= 0) continue;
                visible++;
                if (live.Island.ActiveClip != IslandBorder.ClipKind.Outline) missed++;
            }
            Check(initial == IslandBorder.ClipKind.Outline && visible > 0 && missed == 0,
                $"arriving glow initial={initial}, missed={missed}/{visible}");
            HandoverAndTextChecks.Wait(300);
            live.ConfigureFrame(ScreenEdge.Top, 440, 200, 1.25, false);
            completions = 0;
            Switch(live.WeatherContent, live.MusicContent);
            var leaving = live.WeatherContent.RenderTransform;
            var arriving = live.MusicContent.RenderTransform;
            HandoverAndTextChecks.Wait(Soft.Short + 300);
            IslandClip.Evaluate(live.Island, live.MakeParts(), out bool recheck);
            bool animated = PixelGrid.IsAnimated(leaving) || PixelGrid.IsAnimated(arriving)
                || live.AllPages().Any(p => PixelGrid.IsAnimated(p.RenderTransform));
            var label = new BrowserLabel { Text = "Music" };
            live.MusicContent.Children.Add(label);
            window.UpdateLayout();
            double dpi = VisualTreeHelper.GetDpi(window).PixelsPerDip;
            var grid = PixelGrid.Of(label, dpi);
            Check(!animated && !recheck && completions == 2 && Math.Abs(grid.X / dpi - 1.25) < .01 && Math.Abs(grid.Y / dpi - 1.25) < .01,
                $"after switch animated={animated}, recheck={recheck}, text scale={grid.X / dpi:0.##}x{grid.Y / dpi:0.##}, completions={completions}");

            live.MusicContent.Children.Clear();
            live.ConfigureFrame(ScreenEdge.Top, 440, 200, 1, false);
            var probe = new Border { Background = Brushes.White, Width = 8, Height = 8 };
            live.MonitorContent.Children.Add(probe);
            Switch(live.MusicContent, live.MonitorContent);
            var safe = live.Island.ActiveClip;
            probe.VerticalAlignment = VerticalAlignment.Bottom;
            probe.Margin = new Thickness(16, 0, 16, 2);
            foreach (var side in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
            {
                probe.HorizontalAlignment = side;
                window.UpdateLayout();
                live.Island.InvalidateArrange();
                window.UpdateLayout();
                var corner = live.Island.ActiveClip;
                Check(safe == IslandBorder.ClipKind.None && corner == IslandBorder.ClipKind.Outline,
                    $"arrival travel {side}: inset={safe}, near corner={corner}");
            }
        }
        finally { window.Close(); }
        return failures;
    }

    public static int Run()
    {
        var _ = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Motion.Enabled = false;
        PixelClip.Off = false;

        var defaultLook = new PanelLook(new ResourceDictionary());
        defaultLook.Use(new DeckSettings { PanelTheme = PanelThemes.Dark });

        var pixelLook = new PanelLook(new ResourceDictionary());
        pixelLook.Use(new DeckSettings { PanelTheme = PanelThemes.PixelBlocks });

        int failures = CheckLiveSwitch(defaultLook);
        void Report(string label, DiffStats stats, bool? expectNoOutline, bool expectZeroAll = false, bool expectZeroEmpty = false, IslandBorder.ClipKind? expectKind = null, bool turned = false)
        {
            bool droppedOutline = stats.ActiveClip != IslandBorder.ClipKind.Outline;
            bool modeOk = (expectNoOutline is null || droppedOutline == expectNoOutline.Value)
                && (expectKind is null || stats.ActiveClip == expectKind.Value);
            // A rotated or reflected stage keeps a rectangular geometry instead of a pixel clip.
            bool layerOk = !droppedOutline || stats.HasNoWpfClipLayer == !turned;
            // Outside-outline pixels must strictly match (0 diff). Interior child pixels allow at most 1/255
            // for WPF's intermediate clip-layer vs direct-render rounding (e.g. MonitorView's 1 LSB scanline).
            bool pixOk = (!expectZeroAll || stats.MaxDiffAll == 0)
                && (!expectZeroEmpty || stats.MaxDiffEmptyIsland == 0)
                && stats.MaxDiffChild <= 1 && stats.MaxDiffOutside == 0;
            bool ok = modeOk && layerOk && pixOk;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: {label} | clip={stats.ActiveClip} noLayer={stats.HasNoWpfClipLayer} | maxDiff(all={stats.MaxDiffAll}, empty={stats.MaxDiffEmptyIsland}, child={stats.MaxDiffChild}, out={stats.MaxDiffOutside}) diffPx(all={stats.DiffPixelsAll}, child={stats.DiffPixelsChild}, out={stats.DiffPixelsOutside})");
            if (!ok) failures++;
        }

        var rig = new PanelRig();

        // ---- 1. Every page at rest (default theme, 150% DPI, docked top) ----
        Console.WriteLine("=== 1. Pages at rest (default theme, 150% DPI, docked top) ===");
        rig.ApplyTheme(defaultLook, 1.5);

        rig.ConfigureFrame(ScreenEdge.Top, 744, 320, 1, floating: false);
        FillUsage(rig, bottom: 16, side: 6); rig.ShowOnly(rig.UsageContent);
        Report("Usage (default 744x320)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 520, 140, 1, floating: false);
        FillUsage(rig, bottom: 10, side: 6); rig.ShowOnly(rig.UsageContent);
        Report("Usage (tiny 520x140)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 520, 140, 1, floating: false);
        FillUsage(rig, bottom: 8, side: 10); rig.ShowOnly(rig.UsageContent);
        Report("Usage ModelDetails (tiny 520x140)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 600, 360, 1, floating: false);
        FillMusic(rig, 600, 360); rig.ShowOnly(rig.MusicContent);
        Report("Music (600x360)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 754, 386, 1, floating: false);
        FillMonitor(rig, defaultLook, 754, 386); rig.ShowOnly(rig.MonitorContent);
        Report("Monitor (754x386)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 812, 336, 1, floating: false);
        FillShelf(rig, 812, 336, stacked: false); rig.ShowOnly(rig.ShelfContent);
        Report("Clipboard/Shelf side-by-side (812x336)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 520, 170, 1, floating: false);
        FillShelf(rig, 520, 170, stacked: true); rig.ShowOnly(rig.ShelfContent);
        Report("Clipboard/Shelf stacked compact (520x170)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);
        rig.ShelfStackedOutset = 0;

        rig.ConfigureFrame(ScreenEdge.Top, 798, 370, 1, floating: false);
        FillDevices(rig, defaultLook, 798, 370); rig.ShowOnly(rig.DevicesContent);
        Report("Devices (798x370)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 768, 380, 1, floating: false);
        FillAgenda(rig, 380); rig.ShowOnly(rig.AgendaContent);
        Report("Agenda (768x380)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);

        rig.ConfigureFrame(ScreenEdge.Top, 760, 350, 1, floating: false);
        FillWeather(rig, 350, classicGlow: true); rig.ShowOnly(rig.WeatherContent);
        Report("Weather Classic docked tall (760x350)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.Bounds);

        rig.ConfigureFrame(ScreenEdge.Top, 760, 220, 1, floating: false);
        FillWeather(rig, 220, classicGlow: true); rig.ShowOnly(rig.WeatherContent);
        Report("Weather Classic docked short (760x220 -> fallback)", Compare(rig, 1.5), expectNoOutline: false, expectZeroAll: true);

        rig.ConfigureFrame(ScreenEdge.Top, 760, 350, 1, floating: true);
        FillWeather(rig, 350, classicGlow: true); rig.ShowOnly(rig.WeatherContent);
        Report("Weather Classic floating (760x350 -> fallback)", Compare(rig, 1.5), expectNoOutline: false, expectZeroAll: true);

        rig.ConfigureFrame(ScreenEdge.Top, 650, 250, 1, floating: false);
        FillWeather(rig, 250, classicGlow: false); rig.ShowOnly(rig.WeatherContent);
        Report("Weather DotMatrix (650x250)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.None);
        rig.WeatherHasClassicGlow = false;

        rig.ConfigureFrame(ScreenEdge.Top, 760, 320, 1, floating: false);
        FillNotices(rig, 320, withGlow: true); rig.ShowOnly(rig.NoticesContent);
        Report("Notices docked tall (760x320)", Compare(rig, 1.5), expectNoOutline: true, expectKind: IslandBorder.ClipKind.Bounds);

        rig.ConfigureFrame(ScreenEdge.Top, 460, 280, 1, floating: false);
        FillNotices(rig, 280, withGlow: true); rig.ShowOnly(rig.NoticesContent);
        Report("Notices docked short (460x280 -> fallback)", Compare(rig, 1.5), expectNoOutline: false, expectZeroAll: true);
        rig.NoticesHasGlow = false;

        // Active GestureLayer -> fallback
        rig.ConfigureFrame(ScreenEdge.Top, 600, 360, 1, floating: false);
        FillMusic(rig, 600, 360); rig.ShowOnly(rig.MusicContent);
        var gestureBlock = new Border { Width = 80, Height = 30, Background = Brushes.Magenta };
        Canvas.SetLeft(gestureBlock, 4); Canvas.SetTop(gestureBlock, 326);
        rig.GestureLayer.Children.Add(gestureBlock);
        Report("Music with active GestureLayer (-> fallback)", Compare(rig, 1.5), expectNoOutline: false, expectZeroAll: true);
        rig.GestureLayer.Children.Clear();

        // ---- 2. Page switch frames between different sizes ----
        Console.WriteLine("=== 2. Page transitions (growing & shrinking) ===");
        // Shrinking: Monitor (760x380) -> Music (600x320)
        rig.ConfigureFrame(ScreenEdge.Top, 760, 380, 1, floating: false);
        FillMonitor(rig, defaultLook, 760, 380);
        FillMusic(rig, 600, 320);
        rig.ShowOnly(rig.MusicContent);
        rig.MonitorContent.Visibility = Visibility.Visible;
        rig.PageHost.Freeze(rig.MonitorContent, 760, 380 - 40);
        foreach (double t in new[] { 0.10, 0.35, 0.65, 0.90 })
        {
            double islandP = Soft.InOut.Ease(t);
            double iw = Math.Round((760 + (600 - 760) * islandP) * 1.5) / 1.5;
            double ih = 380 + (320 - 380) * islandP;
            double leaveP = Curves.Follow(Math.Min(1, t * 360.0 / 200.0));
            double fit = Math.Min(600.0 / 760.0, (320 - 36.0) / (380 - 40.0));
            double sc = 1 + (fit - 1) * leaveP;
            rig.MonitorContent.Opacity = Math.Max(0, 1 - leaveP);
            rig.MonitorContent.RenderTransformOrigin = new Point(0.5, 0);
            rig.MonitorContent.RenderTransform = new TransformGroup { Children = { new ScaleTransform(sc, sc), new TranslateTransform(-16 * leaveP, 0) } };
            double arriveP = Curves.Follow(Math.Min(1, t * 360.0 / 240.0));
            rig.MusicContent.Opacity = arriveP;
            rig.MusicContent.RenderTransform = new TranslateTransform(16 * (1 - arriveP), 0);
            rig.ConfigureFrame(ScreenEdge.Top, 600, 320, 1, floating: false, islandWOverride: iw, islandHOverride: ih);
            Report($"Switch shrink Monitor->Music t={t:0.00} ({iw:0.#}x{ih:0.#})", Compare(rig, 1.5), expectNoOutline: true);
        }
        rig.PageHost.Unfreeze(rig.MonitorContent);

        // Growing: Music (600x320) -> Monitor (760x380)
        rig.ShowOnly(rig.MonitorContent);
        rig.MusicContent.Visibility = Visibility.Visible;
        rig.PageHost.Freeze(rig.MusicContent, 600, 320 - 36);
        foreach (double t in new[] { 0.10, 0.35, 0.65, 0.90 })
        {
            double islandP = Soft.InOut.Ease(t);
            double iw = Math.Round((600 + (760 - 600) * islandP) * 1.5) / 1.5;
            double ih = 320 + (380 - 320) * islandP;
            double leaveP = Curves.Follow(Math.Min(1, t * 360.0 / 200.0));
            rig.MusicContent.Opacity = Math.Max(0, 1 - leaveP);
            rig.MusicContent.RenderTransformOrigin = new Point(0.5, 0);
            rig.MusicContent.RenderTransform = new TranslateTransform(-16 * leaveP, 0);
            double arriveP = Curves.Follow(Math.Min(1, t * 360.0 / 240.0));
            rig.MonitorContent.Opacity = arriveP;
            rig.MonitorContent.RenderTransform = new TranslateTransform(16 * (1 - arriveP), 0);
            rig.ConfigureFrame(ScreenEdge.Top, 760, 380, 1, floating: false, islandWOverride: iw, islandHOverride: ih);
            Report($"Switch grow Music->Monitor t={t:0.00} ({iw:0.#}x{ih:0.#})", Compare(rig, 1.5), expectNoOutline: null);
        }
        rig.PageHost.Unfreeze(rig.MusicContent);
        rig.MusicContent.RenderTransform = Transform.Identity;
        rig.MonitorContent.RenderTransform = Transform.Identity;
        rig.MonitorContent.Opacity = 1;
        rig.MusicContent.Opacity = 1;

        // ---- 3. Opening and closing frames ----
        Console.WriteLine("=== 3. Opening & closing frames (Notch and Capsule) ===");
        FillUsage(rig, bottom: 16, side: 6);
        rig.ShowOnly(rig.UsageContent);
        foreach (bool fromNotch in new[] { true, false })
        {
            string kind = fromNotch ? "Notch" : "Capsule";
            // Opening
            foreach (double t in new[] { 0.05, 0.12, 0.25, 0.50, 0.80, 1.00 })
            {
                double sp = Curves.Bounce(t);
                double cp = Soft.Out.Ease(t);
                double iw = Math.Round((238 + (744 - 238) * sp) * 1.5) / 1.5;
                double ih = 32 + (320 - 32) * sp;
                double sh = fromNotch ? 16 * (1 - cp) : 0;
                double r = (fromNotch ? 12 : 16) + (24 - (fromNotch ? 12 : 16)) * cp;
                bool compactVis = t < 0.15;
                rig.Compact.Visibility = compactVis ? Visibility.Visible : Visibility.Hidden;
                rig.Compact.Opacity = compactVis ? 1 - Soft.Out.Ease(t / 0.15) : 0;
                rig.ExpandedContent.Visibility = Visibility.Visible;
                rig.ExpandedContent.Opacity = t <= 0.12 ? 0 : Soft.Out.Ease(Math.Min(1, (t - 0.12) / 0.68));
                rig.ConfigureFrame(ScreenEdge.Top, 744, 320, 1, floating: !fromNotch, cornerOverride: r, islandWOverride: iw, islandHOverride: ih, shoulder: sh);
                Report($"Open from {kind} t={t:0.00} (compact={compactVis}, sh={sh:0.##}, {iw:0}x{ih:0})", Compare(rig, 1.5), expectNoOutline: compactVis ? false : null);
            }
            // Closing
            foreach (double t in new[] { 0.05, 0.20, 0.35, 0.55, 0.70, 0.90 })
            {
                double surfT = Math.Clamp((t - 0.12) / 0.88, 0, 1);
                double sp = Soft.Drawer.Ease(surfT);
                double iw = Math.Round((744 + (238 - 744) * sp) * 1.5) / 1.5;
                double ih = 320 + (32 - 320) * sp;
                double sh = fromNotch ? 16 * sp : 0;
                double r = 24 + ((fromNotch ? 12 : 16) - 24) * sp;
                bool expVis = t < 0.30;
                rig.ExpandedContent.Visibility = expVis ? Visibility.Visible : Visibility.Hidden;
                rig.ExpandedContent.Opacity = expVis ? 1 - Soft.Out.Ease(t / 0.30) : 0;
                bool compactVis = t >= 0.62;
                rig.Compact.Visibility = compactVis ? Visibility.Visible : Visibility.Hidden;
                rig.Compact.Opacity = compactVis ? Soft.Out.Ease((t - 0.62) / 0.38) : 0;
                rig.ConfigureFrame(ScreenEdge.Top, 744, 320, 1, floating: !fromNotch, cornerOverride: r, islandWOverride: iw, islandHOverride: ih, shoulder: sh);
                bool? expect = compactVis ? false : (!expVis ? true : null);
                Report($"Close to {kind} t={t:0.00} (exp={expVis}, compact={compactVis}, sh={sh:0.##}, {iw:0}x{ih:0})", Compare(rig, 1.5), expectNoOutline: expect);
            }
        }
        rig.Compact.Visibility = Visibility.Hidden; rig.Compact.Opacity = 0;
        rig.ExpandedContent.Visibility = Visibility.Visible; rig.ExpandedContent.Opacity = 1;

        // ---- 4. DPI scales (100%, 125%, 150%, 200%), PanelScale (100%, 150%), themes (default & pixel), corner radii, edges ----
        Console.WriteLine("=== 4. Scales, pixel themes, corner radii, edges ===");
        FillMonitor(rig, defaultLook, 754, 386);
        rig.ShowOnly(rig.MonitorContent);

        foreach (double dpi in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            rig.ApplyTheme(defaultLook, dpi);
            rig.ConfigureFrame(ScreenEdge.Top, 754, 386, 1, floating: false);
            Report($"Default theme Monitor @ {dpi * 100:0}% DPI", Compare(rig, dpi), expectNoOutline: true);

            rig.ConfigureFrame(ScreenEdge.Top, 754, 386, 1.5, floating: true);
            Report($"Default theme Monitor floating PanelScale=150% (R=36) @ {dpi * 100:0}% DPI", Compare(rig, dpi), expectNoOutline: true);
        }

        // Pixel themes (stepped corners) across all 4 DPIs:
        // Whole-pixel panel size (756x388 is whole device pixels at 100%, 125%, 150%, and 200% DPI) gives 0 empty-island diff;
        // fractional 125% size (754x386 -> 942.5x482.5 px) also verifies 0 child/outside diff with no edge truncation.
        foreach (double dpi in new[] { 1.0, 1.25, 1.5, 2.0 })
        {
            rig.ApplyTheme(pixelLook, dpi);
            FillMonitor(rig, defaultLook, 756, 388);
            rig.ShowOnly(rig.MonitorContent);
            rig.ConfigureFrame(ScreenEdge.Top, 756, 388, 1, floating: false);
            Report($"Pixel theme ({PanelThemes.PixelBlocks}, Pixel={rig.Island.Pixel:0}) Monitor whole-px (756x388) @ {dpi * 100:0}% DPI", Compare(rig, dpi), expectNoOutline: true, expectZeroEmpty: true);

            if (Math.Abs(dpi - 1.25) < 1e-6)
            {
                FillMonitor(rig, defaultLook, 754, 386);
                rig.ConfigureFrame(ScreenEdge.Top, 754, 386, 1, floating: false);
                Report($"Pixel theme ({PanelThemes.PixelBlocks}, Pixel={rig.Island.Pixel:0}) Monitor frac-px (754x386) @ 125% DPI", Compare(rig, dpi), expectNoOutline: true);
            }

            // Pixel=3 at 125% on Usage Tiny (6, 10) where stair step 0 is 6.4x12.8 -> must catch & fall back!
            rig.Island.Pixel = 3;
            FillUsage(rig, bottom: 10, side: 6);
            rig.ShowOnly(rig.UsageContent);
            rig.ConfigureFrame(ScreenEdge.Top, 520, 140, 1, floating: false);
            Report($"Pixel theme (Pixel=3) Usage Tiny @ {dpi * 100:0}% DPI", Compare(rig, dpi), expectNoOutline: null, expectZeroAll: true);

            // Pixel=4 without bevel (uses Ring for rim); floating adds headerExtra=6 DIP so 386+6=392 is whole px at all 4 DPIs
            rig.Island.Pixel = 4;
            rig.Island.BevelBrush = null;
            FillMonitor(rig, defaultLook, 756, 386);
            rig.ShowOnly(rig.MonitorContent);
            rig.ConfigureFrame(ScreenEdge.Top, 756, 386, 1, floating: true);
            Report($"Pixel theme (Pixel=4, no bevel) Monitor floating (756x392) @ {dpi * 100:0}% DPI", Compare(rig, dpi), expectNoOutline: true, expectZeroEmpty: true);
        }

        // Reset to default smooth theme for corner radii & edge checks
        rig.ApplyTheme(defaultLook, 1.5);
        FillMonitor(rig, defaultLook, 754, 386);
        rig.ShowOnly(rig.MonitorContent);

        foreach (double radius in new[] { 0d, 12d, 24d, 36d, 48d })
        {
            rig.ConfigureFrame(ScreenEdge.Top, 754, 386, 1, floating: false, cornerOverride: radius);
            Report($"Corner radius R={radius:0} Monitor docked top @ 150%", Compare(rig, 1.5), expectNoOutline: radius <= 36 ? true : null, expectZeroEmpty: radius == 0);
        }

        // All 4 edges (Top docked, Bottom, Left, Right)
        foreach (var edge in new[] { ScreenEdge.Top, ScreenEdge.Bottom, ScreenEdge.Left, ScreenEdge.Right })
        {
            rig.ConfigureFrame(edge, 754, 386, 1, floating: false);
            Report($"Edge={edge} Monitor docked @ 150%", Compare(rig, 1.5), expectNoOutline: true);
        }

        // ---- 5. Deliberate spill blocks in each bottom corner and against each side ----
        Console.WriteLine("=== 5. Deliberate spill probes (detector proof + safety fallback proof) ===");
        rig.ConfigureFrame(ScreenEdge.Top, 760, 320, 1, floating: false);
        FillUsage(rig, bottom: 16, side: 6);
        rig.ShowOnly(rig.UsageContent);

        var probes = new (string Name, Rect Box, IslandBorder.ClipKind ForcedClipThatSpills, IslandBorder.ClipKind ExpectedGuardedClip)[]
        {
            ("bottom-left corner", new Rect(0, 296, 24, 24), IslandBorder.ClipKind.Bounds, IslandBorder.ClipKind.Outline),
            ("bottom-right corner", new Rect(736, 296, 24, 24), IslandBorder.ClipKind.Bounds, IslandBorder.ClipKind.Outline),
            ("left side (mid)", new Rect(-10, 120, 20, 60), IslandBorder.ClipKind.None, IslandBorder.ClipKind.Bounds),
            ("right side (mid)", new Rect(750, 120, 20, 60), IslandBorder.ClipKind.None, IslandBorder.ClipKind.Bounds),
            ("top side (mid)", new Rect(300, -10, 80, 20), IslandBorder.ClipKind.None, IslandBorder.ClipKind.Bounds),
            ("bottom side (mid)", new Rect(300, 310, 80, 20), IslandBorder.ClipKind.None, IslandBorder.ClipKind.Bounds)
        };

        var realRule = rig.Island.RectClipMode;
        foreach (var (name, box, spillClip, expectedClip) in probes)
        {
            var block = new Border
            {
                Width = box.Width, Height = box.Height,
                Background = Brushes.Magenta,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(
                    box.Left,
                    box.Top,
                    Math.Min(0, rig.ContentCanvas.Width - box.Right),
                    Math.Min(0, rig.ContentCanvas.Height - box.Bottom))
            };
            Grid.SetRow(block, 0); Grid.SetRowSpan(block, 2);
            rig.ContentCanvas.Children.Add(block);

            // (a) Forced unsafe clip: proves our pixel comparison catches every corner and side spill!
            rig.Island.RectClipMode = _ => spillClip == IslandBorder.ClipKind.Bounds
                ? IslandBorder.ClipSpec.Bounds(0x0F)
                : IslandBorder.ClipSpec.None;
            var forced = Compare(rig, 1.5);
            bool detectorOk = forced.MaxDiffOutside >= 200 && forced.DiffPixelsOutside > 50;
            Console.WriteLine($"{(detectorOk ? "PASS" : "FAIL")}: Spill probe [{name}] forced-{spillClip} | maxOut={forced.MaxDiffOutside} outPx={forced.DiffPixelsOutside} maxChild={forced.MaxDiffChild}");
            if (!detectorOk) failures++;

            // (b) Real safety rule: corners fall back to Outline (0 diff); straight sides use Bounds (PixelClip, 0 child diff)!
            rig.Island.RectClipMode = realRule;
            var guarded = Compare(rig, 1.5);
            Report($"Spill probe [{name}] guarded", guarded, expectNoOutline: expectedClip != IslandBorder.ClipKind.Outline, expectZeroAll: expectedClip == IslandBorder.ClipKind.Outline, expectKind: expectedClip);

            rig.ContentCanvas.Children.Remove(block);
        }

        // Fractional-pixel root edge with a left-side spill at 125% DPI: must fall back to Outline with 0 diff!
        {
            var block = new Border
            {
                Width = 20, Height = 60, Background = Brushes.Magenta,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-10, 120, 0, 0)
            };
            Grid.SetRow(block, 0); Grid.SetRowSpan(block, 2);
            rig.ContentCanvas.Children.Add(block);
            rig.ApplyTheme(defaultLook, 1.25);
            rig.ConfigureFrame(ScreenEdge.Top, 760, 320, 1, floating: false);
            var fractional = Compare(rig, 1.25, extraLeft: 0.4);
            Report("Spill probe [left side fractional root edge @ 125% -> fallback]", fractional, expectNoOutline: false, expectZeroAll: true);
            rig.ContentCanvas.Children.Remove(block);
        }

        // Side spill probe on Bottom and Left edges (reflected and 90-degree rotated Stage.LayoutTransform)
        rig.ApplyTheme(defaultLook, 1.5);
        foreach (var edge in new[] { ScreenEdge.Bottom, ScreenEdge.Left })
        {
            rig.ConfigureFrame(edge, 760, 320, 1, floating: false);
            var block = new Border
            {
                Width = 20, Height = 60, Background = Brushes.Magenta,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-10, 120, 0, 0)
            };
            Grid.SetRow(block, 0); Grid.SetRowSpan(block, 2);
            rig.ContentCanvas.Children.Add(block);
            var guarded = Compare(rig, 1.5);
            Report($"Spill probe [left side on Edge={edge}] guarded", guarded, expectNoOutline: true, expectKind: IslandBorder.ClipKind.Bounds, turned: true);
            rig.ContentCanvas.Children.Remove(block);
        }

        IslandBorder.AlwaysOutlineClip = false;
        Console.WriteLine(failures == 0 ? "ALL ISLAND OUTLINE CHECKS PASSED." : $"ISLAND OUTLINE CHECKS FAILED: {failures} failure(s).");
        return failures == 0 ? 0 : 1;
    }
}
