using System.Collections;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;

// SmoothBorder drawn offscreen beside a Border with the same properties: the panel's own corners and nothing else that differs.
internal static class SmoothBorderChecks
{
    private const int Pad = 2;
    private static readonly double[] Scales = [1, 1.25, 1.5, 1.75];
    private static readonly Brush Fill = Brushes.SteelBlue, Edge = Brushes.Orange;

    public static void Run(Action<string, bool> check)
    {
        // Where there is no curve to draw, the very pixels of a Border.
        foreach (var (name, w, h, corners, edge) in new (string, double, double, CornerRadius, Thickness)[]
        {
            ("a capsule", 60, 22, new(11), new(1)), ("a circle", 28, 28, new(14), new(0)), ("a square one", 60, 22, new(0), new(1)),
            ("corners just too small for the curve", 60, 22, new(4.9), new(1)), ("corners larger than their side", 60, 22, new(40), new(0)),
            ("an edge on one side only", 60, 22, new(6), new(2, 0, 0, 0))
        })
            check($"SmoothBorder: {name} is drawn as Border draws it", Scales.All(scale => Draw(new SmoothBorder(), w, h, corners, edge, scale).SequenceEqual(Draw(new Border(), w, h, corners, edge, scale))));

        // Laid out, a capsule or a circle is up to a pixel and a half higher than its two corners: its height is rounded to device
        // pixels, and InkCentredText may add a pixel.
        foreach (double scale in Scales)
            check($"SmoothBorder: capsules and circles stay so at {scale * 100:0}%, with their height rounded and a pixel added", new[] { (80d, 26d), (22, 22), (18, 18), (60, 24) }.All(size =>
                new[] { 0, 1 / scale }.All(added => Draw(new SmoothBorder(), size.Item1 + added, size.Item2 + added, new(size.Item2 / 2), new(0), scale)
                    .SequenceEqual(Draw(new Border(), size.Item1 + added, size.Item2 + added, new(size.Item2 / 2), new(0), scale)))));

        // The curve is the outline's.
        check("SmoothBorder: a corner of 8 has the curve of the panel's outline", Scales.All(scale =>
            Draw(new SmoothBorder(), 60, 40, new(8), new(0), scale).SequenceEqual(Shape(IslandBorder.BuildOutline(60, 40, 0, new(8)), 60, 40, scale))));

        // With an edge, and with corners that differ (the rows of a joined selection): only the rounded corners differ from a Border's,
        // by no more than the curve takes, and the fill still meets the edge.
        foreach (var (name, corners) in new (string, CornerRadius)[] { ("four corners of 8", new(8)), ("two rounded corners of four", new(6, 6, 0, 0)) })
            foreach (double scale in Scales)
            {
                byte[] smooth = Draw(new SmoothBorder(), 60, 40, corners, new(1), scale), round = Draw(new Border(), 60, 40, corners, new(1), scale);
                int width = Pixels(60, scale), height = Pixels(40, scale), strayed = 0, changed = 0;
                for (int i = 0; i < smooth.Length; i += 4)
                {
                    if (smooth.AsSpan(i, 4).SequenceEqual(round.AsSpan(i, 4))) continue;
                    changed++;
                    double x = (i / 4 % width + .5) / scale - Pad, y = (i / 4 / width + .5) / scale - Pad;
                    double radius = y < 20 ? x < 30 ? corners.TopLeft : corners.TopRight : x < 30 ? corners.BottomLeft : corners.BottomRight;
                    // The curve ends 1.528 radii along a side, measured from the middle of the edge; the pixel it ends in may still differ.
                    double reach = radius * 1.528 + 2 / scale;
                    if (Math.Min(x, 60 - x) > reach || Math.Min(y, 40 - y) > reach) strayed++;
                }
                // The curve is longer than a quarter circle, and so is the antialiased line where the two meet. Half a square pixel is a
                // gap of a hundredth of a pixel along the four corners.
                double seam = Seam(new SmoothBorder(), corners, scale), usual = Seam(new Border(), corners, scale);
                check($"SmoothBorder: {name} with an edge at {scale * 100:0}% differ from a Border at the rounded corners alone ({changed} pixels, {strayed} elsewhere), and the fill meets the edge as a Border's does ({seam:0.00} square pixels between them, a Border's {usual:0.00})",
                    changed > 0 && strayed == 0 && seam <= usual + .5);
            }

        // What it keeps: one outline for elements alike, none for a new color, and none for the sizes an animation passes through.
        StreamedGeometry.ClearCaches();
        var kept = (IDictionary)typeof(StreamedGeometry).GetField("SmoothRects", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var moving = new SmoothBorder();
        Draw(moving, 60, 22, new(8), new(0), 1);
        Draw(new SmoothBorder(), 60, 22, new(8), new(0), 1);
        moving.Background = Edge;
        moving.UpdateLayout();
        int still = kept.Count;
        for (int i = 1; i <= 20; i++) Draw(moving, 60 + i / 3.0, 22, new(8), new(0), 1);
        check($"SmoothBorder: outlines are shared, and not kept for a size that keeps changing ({still}, then {kept.Count})", still == 1 && kept.Count == 1);
        StreamedGeometry.ClearCaches();

        // An edge's brush may be one its owner animates.
        var own = new SolidColorBrush(Colors.Red);
        var bordered = new SmoothBorder { BorderBrush = own };
        Draw(bordered, 60, 22, new(8), new(1), 1);
        check("SmoothBorder: leaves its owner's brush open to change", !own.IsFrozen);
        own.Color = Colors.Lime;
        bordered.UpdateLayout();
        check("SmoothBorder: a color its owner changes shows in the edge", Rendered((Visual)bordered.Parent, 60, 22, 1)
            .SequenceEqual(Draw(new SmoothBorder { BorderBrush = Brushes.Lime }, 60, 22, new(8), new(1), 1)));
    }

    private static int Pixels(double length, double scale) => (int)Math.Ceiling((length + 2 * Pad) * scale);

    private static byte[] Draw(Border border, double width, double height, CornerRadius corners, Thickness edge, double scale, Brush? fill = null)
    {
        border.Width = width; border.Height = height; border.CornerRadius = corners; border.BorderThickness = edge;
        border.Background ??= fill ?? Fill; border.BorderBrush ??= fill ?? Edge; border.UseLayoutRounding = true;
        var host = (border.Parent as Grid) ?? new Grid { UseLayoutRounding = true, Children = { border } };
        border.HorizontalAlignment = HorizontalAlignment.Left; border.VerticalAlignment = VerticalAlignment.Top; border.Margin = new Thickness(Pad);
        VisualTreeHelper.SetRootDpi(host, new DpiScale(scale, scale));
        host.Measure(new Size(200, 200)); host.Arrange(new Rect(0, 0, 200, 200)); host.UpdateLayout();
        return Rendered(host, width, height, scale);
    }

    private static byte[] Shape(Geometry shape, double width, double height, double scale)
    {
        var visual = new DrawingVisual();
        double at = Math.Round(Pad * scale) / scale;
        using (var drawing = visual.RenderOpen())
        {
            drawing.PushTransform(new TranslateTransform(at, at));
            drawing.DrawGeometry(Fill, null, shape);
        }
        return Rendered(visual, width, height, scale);
    }

    private static byte[] Rendered(Visual visual, double width, double height, double scale)
    {
        int w = Pixels(width, scale), h = Pixels(height, scale);
        var bitmap = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels = new byte[w * h * 4];
        bitmap.CopyPixels(pixels, w * 4, 0);
        return pixels;
    }

    // What shows through between the edge and the fill, both in one color, in square device pixels. Laid out at the scale and drawn
    // eight times as large: WPF draws a curve as lines up to a quarter of a pixel off it, which at the scale itself is as much as
    // what is looked for. The edge is then at least eight pixels thick, so what lies four from the island is no outer edge.
    private static double Seam(Border border, CornerRadius corners, double scale)
    {
        const int larger = 8;
        Draw(border, 60, 40, corners, new(1), scale, Brushes.Black);
        var pixels = Rendered((Visual)border.Parent, 60, 40, scale * larger);
        int width = Pixels(60, scale * larger), height = Pixels(40, scale * larger);
        double missing = 0;
        bool Drawn(int x, int y) => pixels[(y * width + x) * 4 + 3] > 0;
        for (int y = 4; y < height - 4; y++)
            for (int x = 4; x < width - 4; x++)
                if (pixels[(y * width + x) * 4 + 3] is var alpha and < 255 && Drawn(x - 4, y) && Drawn(x + 4, y) && Drawn(x, y - 4) && Drawn(x, y + 4)
                    && Drawn(x - 3, y - 3) && Drawn(x + 3, y - 3) && Drawn(x - 3, y + 3) && Drawn(x + 3, y + 3)) missing += (255 - alpha) / 255d;
        return missing / (larger * larger);
    }
}
