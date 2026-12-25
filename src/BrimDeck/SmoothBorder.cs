using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace BrimDeck;

// Rounded rectangles inside the open panel whose corners are those of the panel's own outline (CornerCurve), for what draws
// itself; elements use SmoothBorder. A rectangle drawn a second time over another (a hover fill, a clip) has to be drawn with
// the same corners, or the difference shows along the edge.
internal static class SmoothCorners
{
    // Smaller corners stay quarter circles: the curve does not show on a check box, a thumbnail or a thin bar, and it would thin
    // the box's edge at its corners.
    internal const double Least = 5;

    // The straight part a side has to have between its corners. A capsule or a circle has none by design, and up to this much once
    // it is laid out: its height is rounded to device pixels (half of one) and InkCentredText may add one to centre its words.
    private const double Straight = 1.5;

    // Whether a rectangle of this size is drawn with the curve. Where two corners fill a side, as a capsule's and a circle's do,
    // there is nothing to take the curve from, and WPF's own drawing also fits corners that are larger than their side.
    internal static bool Shown(double width, double height, CornerRadius corners)
        => Math.Max(Math.Max(corners.TopLeft, corners.TopRight), Math.Max(corners.BottomLeft, corners.BottomRight)) >= Least
            && corners.TopLeft + corners.TopRight + Straight < width && corners.BottomLeft + corners.BottomRight + Straight < width
            && corners.TopLeft + corners.BottomLeft + Straight < height && corners.TopRight + corners.BottomRight + Straight < height;

    // The rectangle's frozen outline. keep: whether it is kept for others of the same size and place; not for one that moves or
    // changes its size from frame to frame, whose outlines are of no use to anyone again.
    internal static Geometry Outline(Rect rect, double radius, bool keep = true)
        => Shown(rect.Width, rect.Height, new CornerRadius(radius)) ? StreamedGeometry.SmoothRect(rect, new CornerRadius(radius), keep) : Plain(rect, radius);

    private static RectangleGeometry Plain(Rect rect, double radius)
    {
        var plain = new RectangleGeometry(rect, radius, radius);
        plain.Freeze();
        return plain;
    }

    // DrawRoundedRectangle with the curve.
    internal static void DrawSmoothRectangle(this DrawingContext drawing, Brush? fill, Pen? pen, Rect rect, double radius, bool keep = true)
    {
        if (Shown(rect.Width, rect.Height, new CornerRadius(radius))) drawing.DrawGeometry(fill, pen, StreamedGeometry.SmoothRect(rect, new CornerRadius(radius), keep));
        else drawing.DrawRoundedRectangle(fill, pen, rect, radius, radius);
    }
}

// A Border with the panel's corners. Everything else is where Border draws it: the edge along the middle of its thickness, the
// fill inside the edge, both rounded to device pixels as the layout is. Border itself still draws what has no curve
// (SmoothCorners.Shown) and an edge that is not the same on all four sides.
internal class SmoothBorder : Border
{
    // The outlines are kept with the element, so a new color (hover, press, selection) makes none. Its first ones are shared with
    // the elements of the same size (a list's rows, a button's layers); once it changes size it may be changing it on every frame,
    // and the later ones are its own.
    private (Size Size, CornerRadius Corners, double Edge, double Line)? _key;
    private bool _shared;
    private Geometry? _fill, _edge;
    private Pen? _pen;

    // The edge's thickness as it is drawn.
    private double Line
    {
        get
        {
            double line = BorderThickness.Left;
            if (!UseLayoutRounding) return line;
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            return Math.Round(line * scale) / scale;
        }
    }

    // Whether it is drawn with the curve as it is laid out now: what is drawn over it (InteractionFx) goes by this.
    internal bool Curved => IsCurved(Line);
    private bool IsCurved(double line)
    {
        var edge = BorderThickness;
        return edge.Top == edge.Left && edge.Right == edge.Left && edge.Bottom == edge.Left && SmoothCorners.Shown(RenderSize.Width - line, RenderSize.Height - line, CornerRadius);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var (edge, corners, size, line) = (BorderThickness, CornerRadius, RenderSize, Line);
        if (!IsCurved(line))
        {
            base.OnRender(drawing);
            return;
        }
        var key = (size, corners, edge.Left, line);
        if (_key != key) { _shared = _key is null; _key = key; _fill = _edge = null; }

        if (line > 0 && BorderBrush is { } stroke)
        {
            if (_pen is null || _pen.Brush != stroke || _pen.Thickness != line)
            {
                _pen = new Pen(stroke, line);
                // Freezing the pen freezes its brush too, which its owner may still mean to change.
                if (stroke.IsFrozen) _pen.Freeze();
            }
            _edge ??= StreamedGeometry.SmoothRect(new Rect(line / 2, line / 2, size.Width - line, size.Height - line), corners, _shared);
            drawing.DrawGeometry(null, _pen, _edge);
        }
        if (Background is { } fill && size.Width > 2 * line && size.Height > 2 * line)
        {
            _fill ??= StreamedGeometry.SmoothRect(new Rect(line, line, size.Width - 2 * line, size.Height - 2 * line), Inside(corners, edge.Left, line), _shared);
            drawing.DrawGeometry(fill, null, _fill);
        }
    }

    // The fill's corners, as Border works them out: less half the edge, the edge as it was given where the four corners are alike
    // and as it is rounded where they are not.
    private static CornerRadius Inside(CornerRadius c, double edge, double line)
    {
        double less = (c.TopLeft == c.TopRight && c.TopLeft == c.BottomRight && c.TopLeft == c.BottomLeft ? edge : line) / 2;
        return new(Math.Max(0, c.TopLeft - less), Math.Max(0, c.TopRight - less), Math.Max(0, c.BottomRight - less), Math.Max(0, c.BottomLeft - less));
    }
}

// SmoothBorder with ClipBorder's clip.
internal sealed class SmoothClipBorder : SmoothBorder
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

// A Rectangle with the panel's corners, for an edge Border cannot draw (dashes).
internal sealed class SmoothRectangle : Shape
{
    private Size _size;
    public double Radius { get; init; }

    protected override Size MeasureOverride(Size available) => new(StrokeThickness, StrokeThickness);
    protected override Size ArrangeOverride(Size final) { _size = final; return base.ArrangeOverride(final); }
    protected override Geometry DefiningGeometry
    {
        get
        {
            double line = StrokeThickness;
            return _size.Width > line && _size.Height > line ? SmoothCorners.Outline(new Rect(line / 2, line / 2, _size.Width - line, _size.Height - line), Radius) : Geometry.Empty;
        }
    }
}
