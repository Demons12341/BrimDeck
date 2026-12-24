using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

internal static class NoticeRenderingChecks
{
    // Reuse the retained slice brushes through a fade, hide and replay. This window
    // has no live notification or clipboard source.
    internal static void CheckBackdrop(IslandNotice window, MainWindow deck, BrimDeck.Core.CollapsedShape shape)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        void Set(string field, object value) => typeof(IslandNotice).GetField(field, flags)!.SetValue(window, value);
        var layer = (FrameworkElement)typeof(IslandNotice).GetField("_reboundBackdrop", flags)!.GetValue(window)!;
        deck.IslandShadow = new CompactShadowView();
        Set("_shape", shape);
        Set("_restIsland", new Rect(40, 24, 520, 32));
        Set("_cx", 300d);
        Set("_drawnWidth", 520d);
        Set("_k", 1d);
        Set("_sliceDpi", 1d);
        typeof(IslandNotice).GetMethod("DressReboundVisuals", flags)!.Invoke(window, null);
        layer.Visibility = Visibility.Visible;
        layer.Width = 600;
        layer.Height = 80;
        layer.Measure(new Size(600, 80));
        layer.Arrange(new Rect(0, 0, 600, 80));
        var target = new RenderTargetBitmap(600, 80, 96, 96, PixelFormats.Pbgra32);
        uint[] Draw(double opacity)
        {
            window.SetGlowForSnapshot(opacity);
            target.Clear();
            target.Render(layer);
            var pixels = new uint[600 * 80];
            target.CopyPixels(pixels, 600 * 4, 0);
            return pixels;
        }
        var rest = Draw(0);
        var half = Draw(.5);
        var full = Draw(1);
        if (rest.SequenceEqual(half) || half.SequenceEqual(full) || !rest.SequenceEqual(Draw(0)) || !half.SequenceEqual(Draw(.5)))
            throw new InvalidOperationException("A notice backdrop lost its fade or retained stale light on replay.");
        Console.WriteLine("PASS: retained backdrop fades and replays without residual light");
    }

    public static void Run()
    {
        CheckSessionStatus();
        bool near = false;
        int entries = 0;
        foreach (int distance in new[] { 400, 240, 200, 0, 0, 241, 239, 280, 239 })
        {
            bool next = MainWindow.NearRow(near, distance * distance);
            if (!near && next) entries++;
            near = next;
        }
        if (entries != 2) throw new InvalidOperationException("Repeated prefetch without a new pointer approach.");
        var fade = new System.Windows.Media.Animation.DoubleAnimation();
        IslandNotice.LimitFrames(fade);
        int? fps = System.Windows.Media.Animation.Timeline.GetDesiredFrameRate(fade);
        if (fps != (Motion.FrameRate > 120 ? 120 : (int?)null))
            throw new InvalidOperationException($"Unexpected notice clock rate {fps} on {Motion.FrameRate} Hz");

        double due = 0;
        for (int i = 0; i < 1200; i++) due = NoticeFrameClock.Next(due, due + .0005);
        if (Math.Abs(due - 10) > 1e-6 || NoticeFrameClock.Next(due, 11) <= 11)
            throw new InvalidOperationException("Frame deadlines drifted or queued a catch-up frame.");

        var shadow = new CompactShadowView();
        var first = shadow.TryGetReboundSlice(32, 1, out _, out _);
        if (first is null || !ReferenceEquals(first, shadow.TryGetReboundSlice(32, 1, out _, out _))
            || ReferenceEquals(first, shadow.TryGetReboundSlice(32, 1.25, out _, out _)))
            throw new InvalidOperationException("The rebound must reuse shadow images only at the same DPI.");
        if (shadow.TryGetReboundSlice(64, 1.5, out _, out _) is null || shadow.TryGetReboundSlice(160, 1.5, out _, out _) is null)
            throw new InvalidOperationException("A tall island loses its shadow under a notice.");

        foreach (var form in new[] { IslandForm.Notch, IslandForm.Capsule })
            foreach (var dpi in new[] { 1, 1.25, 1.5, 2 })
                CheckOverlay(form, dpi);
        foreach (var form in new[] { IslandForm.Notch, IslandForm.Capsule })
            foreach (var dpi in new[] { 1, 1.25, 1.5, 1.75, 2 })
                // The built-in theme, then other heights, other pixels and a rim in one see-through color.
                foreach (var (height, pixel, plain) in new[] { (32, 2, false), (40, 2, true), (64, 2, false), (32, 3, false), (24, 4, true) })
                    CheckPixels(form, dpi, height, pixel, plain);
        foreach (var dpi in new[] { 1, 1.1, 1.1875, 1.25, 1.5, 1.75, 2 })
        {
            CheckPixelBody(dpi);
            CheckPixelCorners(dpi);
            CheckPixelShrink(dpi);
        }
        foreach (var dpi in new[] { 1, 1.25, 1.5, 1.75, 2 })
            foreach (var thickness in new[] { 3, 4, 8 }) CheckPixelLine(thickness, dpi);
        CheckPixelRoom();
        foreach (var dpi in new[] { 1, 1.5, 2 })
            foreach (var rim in new[] { 0, 1, 3 }) CheckNarrowNotch(dpi, rim);
        Console.WriteLine("PASS: a pixel theme's notice is the island's own picture at rest, before and after it plays");
        Console.WriteLine("PASS: notification frame pacing, shadow reuse and liquid frames at four display scales");
    }

    private static void CheckSessionStatus()
    {
        string language = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            foreach (var (seconds, text) in new[] { (-1, "刚刚更新"), (59, "刚刚更新"), (60, "1 分钟前更新"),
                (3599, "59 分钟前更新"), (3600, "1 小时前更新"), (86400, "1 天前更新") })
                if (MainWindow.SessionUpdated(TimeSpan.FromSeconds(seconds)) != text)
                    throw new InvalidOperationException($"Wrong session update age at {seconds} seconds.");

            // The figures' table: the columns' lengths differ by one line at most, the first ones the longer.
            foreach (var (count, columns, lengths) in new[] { (8, 3, "3,3,2"), (14, 3, "5,5,4"), (7, 3, "3,2,2"), (8, 2, "4,4"), (1, 3, "1"), (2, 3, "1,1"), (3, 1, "3") })
            {
                var places = Enumerable.Range(0, count).Select(i => SessionFigures.TablePlace(i, count, columns)).ToList();
                if (string.Join(',', places.GroupBy(place => place.Column).Select(column => column.Count())) != lengths
                    || !places.SequenceEqual(places.OrderBy(place => place.Column).ThenBy(place => place.Row)) || places.Distinct().Count() != count)
                    throw new InvalidOperationException($"Wrong columns for {count} figures in {columns}.");
            }
            // The line over a session's name: an effort only beside the one model it was asked of.
            var sessions = new BrimDeck.Core.Agents.AgentSessions();
            sessions.Apply(new NoticeMessage { Type = NoticeTypes.Agent, AppId = "claude", AppName = "Claude Code", Session = "s", State = "working", Context = "BrimDeck", Model = "kept" }, DateTimeOffset.UtcNow);
            var one = new AgentSpeed(1, 0, 0, 1, 1000, 1) { Model = "opus", Effort = "high" };
            if (MainWindow.SessionSource(sessions.All[0], one) != "Claude Code · opus high · BrimDeck"
                || MainWindow.SessionSource(sessions.All[0], one with { Model = "opus / gpt" }) != "Claude Code · opus / gpt · BrimDeck"
                || MainWindow.SessionSource(sessions.All[0], null) != "Claude Code · kept · BrimDeck" || MainWindow.SessionSource(sessions.All[0], null, past: true) != "Claude Code · BrimDeck")
                throw new InvalidOperationException("Wrong words over a session's name.");
            Loc.Use(Loc.English);
            if (MainWindow.SessionUpdated(TimeSpan.FromMinutes(120)) != "Updated 2 h ago")
                throw new InvalidOperationException("Wrong English session update age.");
        }
        finally { Loc.Use(language); }
        Console.WriteLine("PASS: session update ages, the figures' columns and the words over a session's name");
    }

    // A pixel theme's notice draws the island itself (IslandNotice.PixelSurface): at rest every pixel is the one the island shows,
    // or the island would jump as a notice comes and goes.
    private static void CheckPixels(IslandForm form, double dpi, int height, int pixel, bool plain)
    {
        var look = new PanelLook(null);
        var palette = plain
            ? PanelThemes.Build("plain", new PanelThemeFile { Base = PanelThemes.PixelBlocks, Colors = new() { ["rim"] = "#80FFFFFF" }, Effects = new() { Pixel = pixel, RimWidth = 1, RimGradient = [] } })
            : PanelThemes.Build("pixel", new PanelThemeFile { Base = PanelThemes.PixelBlocks, Effects = new() { Pixel = pixel } });
        if (look.BevelBrush(palette) is null != plain) throw new InvalidOperationException("The check's own theme has the wrong rim.");
        int w = (int)Math.Round(240 * dpi) / 2 * 2, h = (int)Math.Round(height * dpi);
        double shoulder = form == IslandForm.Notch ? CollapsedLimits.NotchShoulder : 0;
        var corners = form == IslandForm.Notch ? new CornerRadius(0, 0, 12, 12) : new CornerRadius(Math.Min(16, height / 2.0));
        var surface = PanelTheme.ToColor(palette["surface"]);
        var border = new IslandBorder { Width = w / dpi, Height = h / dpi, ShoulderRadius = shoulder, CornerRadius = corners, Background = new SolidColorBrush(surface), MaterialOpacity = 1 };
        look.Dress(border, palette, dpi);
        var host = new Canvas { Children = { border } };
        VisualTreeHelper.SetRootDpi(host, new DpiScale(dpi, dpi));
        host.Measure(new Size(w / dpi, h / dpi)); host.Arrange(new Rect(0, 0, w / dpi, h / dpi)); host.UpdateLayout();
        var shown = new RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
        shown.Render(host);
        var island = new uint[w * h];
        shown.CopyPixels(island, w * 4, 0);

        int cell = (int)Math.Round(PixelStairs.Step(palette.Effects.Pixel, dpi) * dpi), at = PixelNoticeGrid.Pad * cell;
        var outline = IslandBorder.StepPoints(w / dpi, h / dpi, shoulder, corners, palette.Effects.Pixel, dpi).Select(p => (p.X * dpi, p.Y * dpi)).ToList();
        var notice = new IslandNotice.PixelSurface(new PixelNoticeGrid(form, outline, w, h, cell), dpi, surface, null, look.Texture(palette, dpi) as DrawingBrush, 1, (int)Math.Round(PixelStairs.Step(border.RimWidth, dpi) * dpi),
            ((SolidColorBrush)look.RimBrush(palette)).Color, ((SolidColorBrush)(look.BevelBrush(palette) ?? look.RimBrush(palette))).Color);
        var rest = new IslandNotice.PixelSurface.State(at, at, w, at, w + 2 * at, h + 2 * at, 0, false, Colors.Orange, default, default);
        uint[] Draw(IslandNotice.PixelSurface.State state, double? time)
        {
            notice.Paint(state, time, force: false);
            var image = notice.Image!;
            var pixels = new uint[image.PixelWidth * image.PixelHeight];
            image.CopyPixels(pixels, image.PixelWidth * 4, 0);
            var box = new uint[(w + 2 * at) * (h + 2 * at)];
            for (int y = 0; y < image.PixelHeight; y++)
                for (int x = 0; x < image.PixelWidth; x++)
                    if (x + notice.X < w + 2 * at) box[(y + notice.Y) * (w + 2 * at) + x + notice.X] = pixels[y * image.PixelWidth + x];
            return box;
        }
        bool Rests(uint[] box)
        {
            for (int y = 0; y < h + 2 * at; y++)
                for (int x = 0; x < w + 2 * at; x++)
                {
                    bool inside = x >= at && x < at + w && y >= at && y < at + h;
                    if (!Near(box[y * (w + 2 * at) + x], inside ? island[(y - at) * w + x - at] : 0)) return false;
                }
            return true;
        }
        if (!Rests(Draw(rest, null))) throw new InvalidOperationException($"The pixel notice is not the island's picture on {form} {height} high at {dpi} with pixels of {pixel}.");
        // The ripples alone lift the outline, and the light alone lies round the outline at rest: each shows without the other.
        int Solid(uint[] box) => box.Count(shows => shows >> 24 == 255);
        if (Solid(Draw(rest, .3)) <= Solid(Draw(rest, null))) throw new InvalidOperationException($"No ripple on the pixel {form} at {dpi}.");
        var glow = Draw(rest with { Flash = 4, Rings = true }, null);
        if (Solid(glow) != Solid(Draw(rest, null)) || glow.Count(shows => (shows >> 24) is > 0 and < 255) < 100) throw new InvalidOperationException($"No light round the pixel {form} at {dpi}.");
        var lit = Draw(rest with { Flash = 4, Rings = true }, .3);
        if (Rests(lit) || lit.Count(pixel => (pixel >> 24) is > 0 and < 255) < 100) throw new InvalidOperationException($"No ripple or light on the pixel {form} at {dpi}.");
        Draw(rest with { Left = at - 2 * cell, Width = w + 4 * cell }, null);
        if (!Rests(Draw(rest, null)) || !lit.SequenceEqual(Draw(rest with { Flash = 4, Rings = true }, .3))) throw new InvalidOperationException($"The pixel notice left a trace on {form} at {dpi}.");
    }

    // The indicator at rest: the notice's outline is the one the island has, however thick it is. Playing, it is drawn again only
    // when a block or a row has moved (a ripple's place may lie past the ends, so a few times more than it changes), not on all
    // of the 231 frames.
    private static void CheckPixelLine(int thickness, double dpi)
    {
        int w = (int)Math.Round(56 * dpi) / 2 * 2, h = (int)Math.Round(thickness * dpi), cell = (int)Math.Round(PixelStairs.Step(2, dpi) * dpi), at = 8 * cell;
        var steps = IslandBorder.StepPoints(w / dpi, h / dpi, 0, new CornerRadius(thickness / 2.0), 2, dpi).Select(p => (X: p.X * dpi, Y: p.Y * dpi)).ToList();
        var surface = new IslandNotice.PixelSurface(new PixelNoticeGrid(IslandForm.Line, steps, w, h, cell), dpi, Colors.Black, null, null, 1, 0, default, default);
        var rest = new IslandNotice.PixelSurface.State(at, at, w, at, w + 2 * at, h + 2 * at, 0, false, Colors.Orange, Colors.White, Colors.Orange);
        uint[] Draw(double? time)
        {
            surface.Paint(rest, time, force: false);
            var pixels = new uint[surface.Image!.PixelWidth * surface.Image.PixelHeight];
            surface.Image.CopyPixels(pixels, surface.Image.PixelWidth * 4, 0);
            return pixels;
        }
        var shown = Draw(null);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double top = double.PositiveInfinity, foot = double.NegativeInfinity;
                for (int i = 0; i < steps.Count; i++)
                {
                    var (a, b) = (steps[i], steps[(i + 1) % steps.Count]);
                    if (a.X <= x + .5 != b.X <= x + .5) { top = Math.Min(top, a.Y); foot = Math.Max(foot, a.Y); }
                }
                if (y + .5 > top && y + .5 < foot != shown[(y + at - surface.Y) * surface.Image!.PixelWidth + x + at - surface.X] > 0)
                    throw new InvalidOperationException($"The pixel notice is not the indicator's own shape, {thickness} thick at {dpi}.");
            }
        int drawn = surface.Draws, changed = 0;
        for (int i = 0; i <= 230; i++) { var now = Draw(i / 120.0); if (!now.SequenceEqual(shown)) changed++; shown = now; }
        if (changed < 10 || surface.Draws - drawn < changed || surface.Draws - drawn > 2 * changed) throw new InvalidOperationException($"The indicator was drawn {surface.Draws - drawn} times for {changed} changes at {dpi}.");
    }

    // The notch as it opens from the indicator and goes back to it is, at rest, the island's own outline.
    private static void CheckPixelBody(double dpi)
    {
        const double shoulder = CollapsedLimits.NotchShoulder;
        foreach (int height in new[] { 24, 32, 64 })
        {
            var corners = new CornerRadius(0, 0, 12, 12);
            double w = Math.Round(240 * dpi) / dpi, h = Math.Round(height * dpi) / dpi;
            var island = IslandBorder.SteppedOutline(w, h, shoulder, corners, 2, 2, dpi).Outline;
            double stands = island.Bounds.X;
            var body = IslandBorder.SteppedBody(w - 2 * stands, h, shoulder, IslandBorder.StepSide(shoulder, w, h, dpi) - stands, corners, 2, 2, dpi).Outline.Clone();
            body.Transform = new TranslateTransform(stands, 0);
            if (Geometry.Combine(island, body, GeometryCombineMode.Xor, null).GetArea() > .01)
                throw new InvalidOperationException($"The notch jumps as it opens, {height} high at {dpi}.");
        }
    }

    // A pixel notch's corners keep the blocks they were designed with, whatever shoulders the other themes' notches have: how far
    // the lower left one's steps lie from the side and from the bottom, in device pixels, and how wide the body is.
    private static void CheckPixelCorners(double dpi)
    {
        (int Width, string Steps)? designed = dpi switch
        {
            1 => (208, "4,0 4,4 0,4"), 1.1875 => (246, "4,0 4,4 0,4"), 1.25 => (264, "6,0 6,12 0,12"), 1.5 => (312, "6,0 6,6 0,6"),
            1.75 => (372, "16,0 16,8 8,8 8,24 0,24"), 2 => (416, "8,0 8,8 0,8"), _ => null
        };
        if (designed is not { } expected) return;
        double box = (expected.Width + 2 * Math.Round(CollapsedLimits.NotchShoulder * dpi)) / dpi;
        if (dpi is 1.25 or 1.75) box = 208 + 2 * CollapsedLimits.NotchShoulder;
        var steps = IslandBorder.StepPoints(box, 32, CollapsedLimits.NotchShoulder, new CornerRadius(0, 0, 12, 12), 2, dpi);
        double left = steps.Min(p => p.X), width = (steps.Max(p => p.X) - left) * dpi;
        string corner = string.Join(" ", steps.Where(p => p.X < left + 14 && p.Y > 0).Select(p => $"{Math.Round((p.X - left) * dpi)},{Math.Round((32 - p.Y) * dpi)}"));
        if (Math.Abs(width - expected.Width) > .01 || corner != expected.Steps)
            throw new InvalidOperationException($"The pixel notch is {width} wide with the corner {corner} at {dpi}, not {expected.Width} with {expected.Steps}.");
    }

    // While the notch opens into the panel its shoulders shrink away and its corners grow: the steps stay on the surface and
    // mirror each other all the way, and on notches of every height.
    private static void CheckPixelShrink(double dpi)
    {
        void Check(double w, double h, double shoulder, double radius, double pixel)
        {
            var points = IslandBorder.StepPoints(w, h, shoulder, new CornerRadius(0, 0, radius, radius), pixel, dpi);
            if (points.Count == 0) return;
            string at = $"{w:0.##} x {h:0.##} with shoulders of {shoulder:0.##} and pixels of {pixel} at {dpi}";
            if (points.Min(p => p.X) < -1e-3 || points.Max(p => p.X) > w + 1e-3) throw new InvalidOperationException($"The pixel notch leaves its surface, {at}.");
            if (points.Any(p => !points.Any(q => Math.Abs(w - p.X - q.X) < 1e-3 && Math.Abs(p.Y - q.Y) < 1e-3))) throw new InvalidOperationException($"The pixel notch is lopsided, {at}.");
        }
        foreach (double pixel in new[] { 1, 2, 4 })
        {
            foreach (double width in new[] { 56, 224, 320 })
                for (int height = 24; height <= 64; height++) Check(Math.Round(width * dpi) / dpi, Math.Round(height * dpi) / dpi, CollapsedLimits.NotchShoulder, 12, pixel);
            foreach (double height in new[] { 4, 32, 300 })
                for (int i = 0; i <= 100; i++) Check(Math.Round(600 * dpi) / dpi, Math.Round(height * dpi) / dpi, CollapsedLimits.NotchShoulder * (1 - i / 100.0), 12 + i * .12, pixel);
        }
    }

    // The same color but for rounding.
    private static bool Near(uint a, uint b) => Enumerable.Range(0, 4).All(i => Math.Abs((int)(a >> 8 * i & 255) - (int)(b >> 8 * i & 255)) <= 1);

    // The narrowest notch has no room for both of a notice's caps: they are cut in the middle, not squeezed, which moved its
    // sides and corners by whole pixels as a notice came and went. Its halves are the ends of a wide one.
    private static void CheckNarrowNotch(double dpi, double rim)
    {
        const double h = 32, shoulder = CollapsedLimits.NotchShoulder;
        int height = (int)(h * dpi), narrow = (int)(CollapsedLimits.NotchWidthMin * dpi), wide = (int)(300 * dpi);
        var layer = new IslandNotice.ReboundBackdrop.BodyVisualLayer();
        var body = ReboundSlices.TryGetBody(IslandForm.Notch, h, shoulder, new CornerRadius(0, 0, 12, 12), dpi, rim, 0, Colors.Black, null, Brushes.White, 1, 1);
        uint[] Draw(int width)
        {
            layer.Place(body, 0, 0, width / dpi, h, dpi, null, (_, _, _, _, _) => { });
            var bitmap = new RenderTargetBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            bitmap.Render(layer.Root);
            var pixels = new uint[width * height];
            bitmap.CopyPixels(pixels, width * 4, 0);
            return pixels;
        }
        // The wide one twice: a cut made for the narrow one must not stay.
        uint[] before = Draw(wide), small = Draw(narrow), after = Draw(wide);
        if (!before.Zip(after).All(pair => Near(pair.First, pair.Second))) throw new InvalidOperationException($"A notch that was narrow keeps its cut at {dpi} with a rim of {rim}.");
        for (int y = 0; y < height; y++)
            for (int x = 0; x < narrow; x++)
                if (!Near(small[y * narrow + x], before[y * wide + (x < narrow / 2 ? x : x + wide - narrow)]))
                    throw new InvalidOperationException($"A notice on the narrowest notch is not shaped like it at {dpi} with a rim of {rim}, first at {x}, {y}.");
    }

    // A rebound from a long island to a short notice and back: one picture on each way, and none much too wide once it stands.
    private static void CheckPixelRoom()
    {
        const int dpi = 2, cell = 4, h = 64, around = PixelNoticeGrid.Pad * cell, most = 2 * 1380;
        var outline = IslandBorder.StepPoints(1340, 32, 0, new CornerRadius(16), 2, dpi).Select(p => (p.X * dpi, p.Y * dpi)).ToList();
        var surface = new IslandNotice.PixelSurface(new PixelNoticeGrid(IslandForm.Capsule, outline, 2680, h, cell), dpi, Colors.Black, null, null, 1, 0, default, default);
        var pictures = new HashSet<System.Windows.Media.Imaging.WriteableBitmap>();
        void Paint(int w)
        {
            surface.Paint(new(around + (most - w) / 2, around, w, around + (most - 2680) / 2, most + 2 * around, h + 2 * around, 0, false, default, default, default), null, force: false);
            pictures.Add(surface.Image!);
        }
        Paint(2680);
        surface.Room = 2680;
        for (int w = 2680; w >= 552; w -= 16) Paint(w);
        surface.Room = 0; Paint(552);
        if (pictures.Count != 2 || surface.Image!.PixelWidth > 1000) throw new InvalidOperationException($"{pictures.Count} pictures for an island that narrows, the last {surface.Image!.PixelWidth} wide.");
        surface.Room = 2744;
        for (int w = 552; w <= 2744; w += 16) Paint(w);
        surface.Room = 0; Paint(2680);
        if (pictures.Count != 3) throw new InvalidOperationException($"{pictures.Count - 2} pictures for an island that widens again.");
        surface.Release();
        if (surface.Image is not null) throw new InvalidOperationException("The picture outlives its notice.");
    }

    private static void CheckOverlay(IslandForm form, double dpi)
    {
        var model = new IslandLiquid(form, 520, 32);
        var overlay = new IslandNotice.LiquidOverlay(new(model, dpi, 1, 16, Colors.Black, Colors.White, .1, 1, Colors.Orange));
        var heights = new double[model.OutlinePoints.Length];
        var beads = new List<IslandLiquid.Circle>();
        var group = new DrawingGroup();
        using (var dc = group.Open()) overlay.Draw(dc, new Rect(0, 0, 520, 32));
        var bitmap = (BitmapSource)((ImageDrawing)group.Children.Single()).ImageSource;
        var pixels = new uint[bitmap.PixelWidth * bitmap.PixelHeight];
        void Draw(double t)
        {
            model.EdgeOuts(t, heights);
            model.Beads(t, beads);
            overlay.Paint(heights, IslandLiquid.GlowAt(t), beads);
            bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        }
        Draw(.42);
        if (!pixels.Any(pixel => (pixel >> 24) == 255) || !pixels.Any(pixel => (pixel & 0xff0000) > 0x500000))
            throw new InvalidOperationException($"Missing ripple or light on {form} at {dpi}");
        uint[] lit = (uint[])pixels.Clone();
        Draw(.96);
        if (pixels.SequenceEqual(lit) || pixels.All(pixel => pixel == 0))
            throw new InvalidOperationException("Ripples should continue after the flash.");
        Draw(model.Total + 1);
        if (pixels.Any(pixel => pixel != 0)) throw new InvalidOperationException("Liquid left a stale frame.");
        Draw(.42);
        if (!pixels.SequenceEqual(lit)) throw new InvalidOperationException("The replay depends on earlier frames.");
    }
}
