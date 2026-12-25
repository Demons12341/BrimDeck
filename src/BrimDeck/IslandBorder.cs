using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

public sealed class IslandBorder : Border
{
    // A faint inner rim keeps the outline readable over wallpapers of the surface's own tone; the pen is twice the rim width
    // because the layout clip removes the outer half of the stroke.
    private static readonly Brush DefaultRim = CreateRim();
    public static readonly DependencyProperty ShoulderRadiusProperty = DependencyProperty.Register(
        nameof(ShoulderRadius), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty MaterialOpacityProperty = DependencyProperty.Register(
        nameof(MaterialOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    // The surface's own opacity (DeckSettings.CompactSurfaceTransparency, ExpandedSurfaceTransparency): the base color and the
    // theme's layers are drawn this opaque, the rim (RimOpacity) and the content as they are.
    public static readonly DependencyProperty SurfaceOpacityProperty = DependencyProperty.Register(
        nameof(SurfaceOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    // The rim's own opacity (DeckSettings.CompactRimTransparency, ExpandedRimTransparency), apart from the surface's.
    public static readonly DependencyProperty RimOpacityProperty = DependencyProperty.Register(
        nameof(RimOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    // The least a see-through surface is drawn with: Windows lets clicks through the fully transparent pixels of a layered window,
    // and a surface drawn at all keeps catching them, as at any other amount. Two levels in 255 cannot be seen.
    internal const double LeastSurface = 2 / 255d;
    // Opacity of the rim along the top edge (y = 0), from 0 (omitted for a surface docked to a screen edge) to 1 (full rim for
    // a floating surface). NaN (the default) derives 0 or 1 from the shape itself (IsTopDocked), so static previews and tests
    // need not set it while animated transitions in MainWindow can hold it at 0 or fade it cleanly before touching the edge.
    public static readonly DependencyProperty TopRimOpacityProperty = DependencyProperty.Register(
        nameof(TopRimOpacity), typeof(double), typeof(IslandBorder),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));

    // The theme's layers over the base color: a gradient and a pattern (scan lines, or a pixel theme's texture). Like the rim
    // they fade with MaterialOpacity, so the indicator, which has neither, keeps its plain color.
    public static readonly DependencyProperty GradientProperty = DependencyProperty.Register(
        nameof(Gradient), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PatternProperty = DependencyProperty.Register(
        nameof(Pattern), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    // The theme's motifs (IslandDecor), between the gradient and the pattern, fading with the material like them.
    public static readonly DependencyProperty DecorProperty = DependencyProperty.Register(
        nameof(Decor), typeof(IslandDecor), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty RimBrushProperty = DependencyProperty.Register(
        nameof(RimBrush), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(DefaultRim, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((IslandBorder)d)._rim = null));
    // A new width also rebuilds a pixel theme's bevel, which is made with the outline.
    public static readonly DependencyProperty RimWidthProperty = DependencyProperty.Register(
        nameof(RimWidth), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender,
            (d, _) => { var island = (IslandBorder)d; island._rim = null; island._outlineKey = null; }));
    // Draws the outline this far inside the element's bounds, for the copy that casts the island's shadow. The shadow effect
    // also draws the copy itself; lying exactly under the island, its edge would double the coverage of the island's
    // antialiased edge pixels and leave a stepped edge. A shape with shoulders reaches the screen edge at its top, where the
    // shoulders flare out, so it keeps its top edge and moves in at the sides and the bottom only.
    public static readonly DependencyProperty InsetProperty = DependencyProperty.Register(
        nameof(Inset), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    // Pixel art (a theme's "pixel" effect): the outline's curves become steps of this many DIP, rounded to whole device pixels,
    // and with a BevelBrush the rim becomes a bevel: RimBrush lights the edges that face up and left, BevelBrush shades the
    // ones that face down and right. 0 keeps the smooth outline.
    public static readonly DependencyProperty PixelProperty = DependencyProperty.Register(
        nameof(Pixel), typeof(double), typeof(IslandBorder), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));
    public static readonly DependencyProperty BevelBrushProperty = DependencyProperty.Register(
        nameof(BevelBrush), typeof(Brush), typeof(IslandBorder), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    internal enum ClipKind { Outline, Bounds, None }
    internal readonly record struct ClipSpec(ClipKind Kind, byte CrossedEdges = 0)
    {
        internal static readonly ClipSpec Outline = new(ClipKind.Outline);
        internal static readonly ClipSpec None = new(ClipKind.None);
        internal static ClipSpec Bounds(byte edges) => new(ClipKind.Bounds, edges);
    }

    // Comparison switch: when true the island always keeps its outline layout clip unless SettledClip is active,
    // matching the original behavior.
    internal static bool AlwaysOutlineClip = false;

    // Optional owner callback (MainWindow) that checks whether all visible children lie inside the island's outline
    // so the layout clip can drop to PixelClip's rectangular bounds or nothing, with no intermediate surface.
    internal Func<IslandBorder, ClipSpec>? RectClipMode { get; set; }
    internal ClipSpec ActiveClipSpec { get; private set; }
    internal ClipKind ActiveClip => ActiveClipSpec.Kind;

    private Pen? _rim;
    private (Size Size, double Shoulder, CornerRadius Corners, double Inset, double Step, double Rim)? _outlineKey;
    private Geometry _outline = Geometry.Empty;
    private (Geometry Light, Geometry TopLight, Geometry Shade)? _bevel;
    // What the outline was made from, and the rim without its edge at y = 0 with that edge on its own (OpenRim). The open rim is
    // made only for a top rim that is left out or fading, so a surface that draws its whole rim never makes it.
    private (double W, double H, double Shoulder, CornerRadius Corners, double Inset, IReadOnlyList<Point>? Stairs) _made;
    private (Geometry Rim, Geometry Top)? _openRim;

    static IslandBorder() => CornerRadiusProperty.OverrideMetadata(typeof(IslandBorder),
        new FrameworkPropertyMetadata(default(CornerRadius), FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsArrange));

    public double ShoulderRadius
    {
        get => (double)GetValue(ShoulderRadiusProperty);
        set => SetValue(ShoulderRadiusProperty, value);
    }

    public double MaterialOpacity
    {
        get => (double)GetValue(MaterialOpacityProperty);
        set => SetValue(MaterialOpacityProperty, value);
    }
    public double SurfaceOpacity { get => (double)GetValue(SurfaceOpacityProperty); set => SetValue(SurfaceOpacityProperty, value); }
    public double RimOpacity { get => (double)GetValue(RimOpacityProperty); set => SetValue(RimOpacityProperty, value); }
    public double TopRimOpacity { get => (double)GetValue(TopRimOpacityProperty); set => SetValue(TopRimOpacityProperty, value); }
    public Brush? Gradient { get => (Brush?)GetValue(GradientProperty); set => SetValue(GradientProperty, value); }
    public Brush? Pattern { get => (Brush?)GetValue(PatternProperty); set => SetValue(PatternProperty, value); }
    internal IslandDecor? Decor { get => (IslandDecor?)GetValue(DecorProperty); set => SetValue(DecorProperty, value); }
    public Brush RimBrush { get => (Brush)GetValue(RimBrushProperty); set => SetValue(RimBrushProperty, value); }
    public double RimWidth { get => (double)GetValue(RimWidthProperty); set => SetValue(RimWidthProperty, value); }
    public double Inset { get => (double)GetValue(InsetProperty); set => SetValue(InsetProperty, value); }
    public double Pixel { get => (double)GetValue(PixelProperty); set => SetValue(PixelProperty, value); }
    public Brush? BevelBrush { get => (Brush?)GetValue(BevelBrushProperty); set => SetValue(BevelBrushProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var outline = Outline();
        double material = Math.Clamp(MaterialOpacity, 0, 1), surface = Math.Clamp(SurfaceOpacity, LeastSurface, 1), rim = Math.Clamp(RimOpacity, 0, 1);
        // Only a fading material needs the opacity layer; fully shown, the layers draw straight onto the surface.
        bool fading = material < 1;
        if (surface >= 1 && rim >= 1)
        {
            if (_settledClip && !fading && Pixel <= 0 && Gradient is null && Pattern is null && Decor is null
                && Background is SolidColorBrush bg && bg.Color.A == 255 && bg.Opacity >= 1
                && TryDrawSettledSolid(drawingContext, outline))
                return;
            drawingContext.DrawGeometry(Background, null, outline);
            if (material <= 0) return;
            if (fading) drawingContext.PushOpacity(material);
            Layers(drawingContext, outline);
            Rim(drawingContext, outline);
            if (fading) drawingContext.Pop();
            return;
        }
        // See-through: the base color and the layers together take the surface's opacity, and the rim its own, so the outline can
        // stay readable over a clear surface or go with it.
        if (surface < 1) drawingContext.PushOpacity(surface);
        drawingContext.DrawGeometry(Background, null, outline);
        if (material > 0)
        {
            if (fading) drawingContext.PushOpacity(material);
            Layers(drawingContext, outline);
            if (fading) drawingContext.Pop();
        }
        if (surface < 1) drawingContext.Pop();
        double edge = material * rim;
        if (edge <= 0) return;
        if (edge < 1) drawingContext.PushOpacity(edge);
        Rim(drawingContext, outline);
        if (edge < 1) drawingContext.Pop();
    }

    private void Layers(DrawingContext drawingContext, Geometry outline)
    {
        if (Gradient is { } gradient) drawingContext.DrawGeometry(gradient, null, outline);
        Decor?.Draw(drawingContext, RenderSize, outline);
        if (Pattern is { } pattern) drawingContext.DrawGeometry(pattern, null, outline);
    }

    private double EffectiveTopRim()
    {
        double value = TopRimOpacity;
        return double.IsNaN(value) ? (IsTopDocked(ShoulderRadius, CornerRadius) ? 0d : 1d) : Math.Clamp(value, 0, 1);
    }

    private void Rim(DrawingContext drawingContext, Geometry outline)
    {
        if (RimWidth <= 0) return;
        double topRim = EffectiveTopRim();
        if (_bevel is { } bevel)
        {
            // In one color the edges are one shape: drawn one over the other, a see-through color would show twice where they meet.
            var light = bevel.Light;
            if (BevelBrush is null)
            {
                var whole = new GeometryGroup { FillRule = FillRule.Nonzero, Children = { bevel.Light, bevel.Shade } };
                if (topRim >= 1) whole.Children.Add(bevel.TopLight);
                whole.Freeze();
                light = whole;
            }
            drawingContext.DrawGeometry(RimBrush, null, light);
            if (topRim > 0 && !(BevelBrush is null && topRim >= 1) && !bevel.TopLight.IsEmpty())
            {
                if (topRim < 1) drawingContext.PushOpacity(topRim);
                drawingContext.DrawGeometry(RimBrush, null, bevel.TopLight);
                if (topRim < 1) drawingContext.Pop();
            }
            if (BevelBrush is { } shade) drawingContext.DrawGeometry(shade, null, bevel.Shade);
        }
        // Too small for steps: nothing is drawn.
        else if (_made.Stairs is not null) return;
        else if (_usingRectClip)
        {
            if (topRim >= 1) drawingContext.DrawGeometry(RimBrush, null, InnerRing(outline, openTop: false));
            else
            {
                drawingContext.DrawGeometry(RimBrush, null, InnerRing(outline, openTop: true));
                if (topRim > 0)
                {
                    var topStrip = InnerTopRim(outline);
                    if (!topStrip.IsEmpty())
                    {
                        drawingContext.PushOpacity(topRim);
                        drawingContext.DrawGeometry(RimBrush, null, topStrip);
                        drawingContext.Pop();
                    }
                }
            }
        }
        else
        {
            if (_rim is null) { _rim = new Pen(RimBrush, RimWidth * 2); _rim.Freeze(); }
            if (topRim >= 1) drawingContext.DrawGeometry(null, _rim, outline);
            else
            {
                var (open, top) = OpenRim();
                drawingContext.DrawGeometry(null, _rim, open);
                if (topRim > 0 && !top.IsEmpty())
                {
                    drawingContext.PushOpacity(topRim);
                    drawingContext.DrawGeometry(null, _rim, top);
                    drawingContext.Pop();
                }
            }
        }
    }

    private (Geometry Rim, Geometry Top) OpenRim()
    {
        if (_openRim is { } made) return made;
        var (w, h, shoulder, corners, inset, _) = _made;
        var open = (BuildOutline(w, h, shoulder, corners, inset, openTop: true), BuildTopEdge(w, h, shoulder, corners, inset));
        _openRim = open;
        return open;
    }

    // The visible surface owns input; its decorative shadow is a separate, non-interactive sibling.
    // Collapsed at rest (SettledClip) or open when every visible child lies inside the outline (RectClipMode),
    // the island clips to its rectangular bounds in place (PixelClip) or drops the layout clip completely when
    // nothing crosses any straight edge, avoiding any intermediate layer. The surface itself is still drawn as
    // its outline (OnRender).
    protected override Geometry? GetLayoutClip(Size layoutSlotSize)
    {
        ClipSpec spec = _settledClip ? ClipSpec.Bounds(0x0F)
            : AlwaysOutlineClip || RectClipMode is null ? ClipSpec.Outline
            : RectClipMode(this);
        bool useRect = spec.Kind != ClipKind.Outline;
        ActiveClipSpec = spec;
        if (useRect != _usingRectClip)
        {
            _usingRectClip = useRect;
            InvalidateVisual();
        }
        if (spec.Kind == ClipKind.None) return PixelClip.Take(this, null);
        if (spec.Kind == ClipKind.Bounds) return PixelClip.Take(this, _settledClip ? Bounds() : BoundsForRectClip(spec.CrossedEdges));
        return PixelClip.Take(this, Outline());
    }
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
    private bool _settledClip, _usingRectClip;
    // Builds a rectangular clip for ClipKind.Bounds: edges crossed by content stay exact (already verified to lie
    // on whole device pixels in root space), while uncrossed edges expand by one device pixel so VisualScrollableAreaClip
    // never truncates fractional-pixel edges of the island's own outline/rim during animations or at 125% DPI.
    private Geometry BoundsForRectClip(byte crossedEdges)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!(dpi > 0) || !double.IsFinite(dpi)) dpi = 1;
        double pad = 1d / dpi;
        double x0 = (crossedEdges & 1) != 0 ? 0 : -pad;
        double y0 = (crossedEdges & 2) != 0 ? 0 : -pad;
        double x1 = (crossedEdges & 4) != 0 ? w : w + pad;
        double y1 = (crossedEdges & 8) != 0 ? h : h + pad;
        var rect = new Rect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        if (_bounds?.Rect != rect) { _bounds = new RectangleGeometry(rect); _bounds.Freeze(); }
        return _bounds;
    }
    private bool EdgeOnWholePixel(Point a, Point b, double dpi)
    {
        Visual root = this;
        while (VisualTreeHelper.GetParent(root) is Visual parent) root = parent;
        GeneralTransform toRoot;
        try { toRoot = PixelClip.ToAncestor(this, root); }
        catch (InvalidOperationException) { return false; }
        Point ra = toRoot.Transform(a), rb = toRoot.Transform(b);
        static bool Whole(double dip, double scale) => Math.Abs(dip * scale - Math.Round(dip * scale)) < 1e-3;
        if (Math.Abs(ra.X - rb.X) < 1e-6) return Whole(ra.X, dpi);
        if (Math.Abs(ra.Y - rb.Y) < 1e-6) return Whole(ra.Y, dpi);
        return false;
    }
    public bool SettledClip
    {
        get => _settledClip;
        set
        {
            if (_settledClip == value) return;
            _settledClip = value; InvalidateArrange(); InvalidateVisual();
            // The island is about to move: what the row's layer draws goes back to WPF first (RowLayer).
            if (!value && Window.GetWindow(this) is MainWindow window) RowLayer.Check(window);
        }
    }
    // Whether every part of box (in this border's coordinates) inside the rectangular bounds [0, RenderSize] also lies
    // strictly inside the drawn outline (smooth Bezier or pixel stairs), so a rectangular clip produces the same pixels.
    // Records which straight edges of [0, RenderSize] were crossed in crossedEdges (bit 0=L, 1=T, 2=R, 3=B).
    internal bool OutlineContains(Rect box, ref byte crossedEdges)
    {
        if (box.IsEmpty || !(box.Width > 0) || !(box.Height > 0)) return true;
        Outline();
        var (w, h, shoulder, corners, inset, stairs) = _made;
        if (!(w > 0) || !(h > 0)) return false;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!(dpi > 0) || !double.IsFinite(dpi)) dpi = 1;
        // If content actually extends past a straight side of the bounds, PixelClip's whole-device-pixel clip
        // matches Outline() only when that edge itself sits on a whole device pixel in root coordinates.
        if (box.Left < -1e-4) { if (!EdgeOnWholePixel(new Point(0, 0), new Point(0, h), dpi)) return false; crossedEdges |= 1; }
        if (box.Top < -1e-4) { if (!EdgeOnWholePixel(new Point(0, 0), new Point(w, 0), dpi)) return false; crossedEdges |= 2; }
        if (box.Right > w + 1e-4) { if (!EdgeOnWholePixel(new Point(w, 0), new Point(w, h), dpi)) return false; crossedEdges |= 4; }
        if (box.Bottom > h + 1e-4) { if (!EdgeOnWholePixel(new Point(0, h), new Point(w, h), dpi)) return false; crossedEdges |= 8; }
        double x0 = Math.Max(0, box.Left), y0 = Math.Max(0, box.Top);
        double x1 = Math.Min(w, box.Right), y1 = Math.Min(h, box.Bottom);
        if (x1 <= x0 || y1 <= y0) return true;
        if (stairs is not null) return StairsContain(stairs, x0, y0, x1, y1);
        if (OutlineFrame.Of(w, h, shoulder, corners, inset) is not { } f) return false;
        // One device pixel of clearance from curved corners so a child's antialiased edge never crosses the outline curve.
        double aa = 1d / dpi;
        double lx0 = x0 - f.Inset, ly0 = y0 - f.Top, lx1 = x1 - f.Inset, ly1 = y1 - f.Top;
        if (f.Shoulder > 0)
        {
            // With shoulders the vertical side edges stand inward at x = f.Left and x = f.Right.
            if (lx0 < f.Left + aa || lx1 > f.Right - aa || ly0 < 0 || ly1 > f.H) return false;
        }
        else
        {
            if (lx0 < 0 || ly0 < 0 || lx1 > f.W || ly1 > f.H) return false;
            if (!f.TopLeft.Contains(lx0, ly0, aa) || !f.TopRight.Contains(f.W - lx1, ly0, aa)) return false;
        }
        return f.BottomLeft.Contains(lx0 - f.Left, f.H - ly1, aa)
            && f.BottomRight.Contains(f.Right - lx1, f.H - ly1, aa);
    }
    // Exact containment of [x0, y0, x1, y1] inside the clockwise rectilinear polygon produced by PixelStairs.Build.
    private static bool StairsContain(IReadOnlyList<Point> stairs, double x0, double y0, double x1, double y1)
    {
        if (stairs.Count < 3) return false;
        const double eps = 1e-6;
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        for (int i = 0; i < stairs.Count; i++)
        {
            double x = stairs[i].X;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
        }
        if (x0 < minX - eps || x1 > maxX + eps) return false;
        for (int i = 0; i < stairs.Count; i++)
        {
            Point a = stairs[i], b = stairs[(i + 1) % stairs.Count];
            if (Math.Abs(a.Y - b.Y) >= 1e-9) continue;
            if (a.X < b.X)
            {
                if (b.X > x0 + eps && a.X < x1 - eps && y0 < a.Y - eps) return false;
            }
            else if (a.X > b.X)
            {
                if (a.X > x0 + eps && b.X < x1 - eps && y1 > a.Y + eps) return false;
            }
        }
        return true;
    }
    // The rim's inner half as a filled ring, for the outline it was made from. Smooth shoulderless shapes build the ring
    // analytically as a StreamGeometry with no Geometry.Combine so animated open-panel frames stay cheap; shapes with shoulders
    // fall back to Geometry.Combine. Stepped shapes have their bevel instead.
    private Geometry? _ring, _ringOutline;
    private double _ringWidth;
    private bool _ringOpenTop;
    private Geometry InnerRing(Geometry outline, bool openTop)
    {
        if (_ring is not null && ReferenceEquals(_ringOutline, outline) && _ringWidth == RimWidth && _ringOpenTop == openTop) return _ring;
        var (w, h, shoulder, corners, inset, _) = _made;
        Geometry ring;
        if (shoulder <= 0 && (!openTop || corners.TopLeft <= 0 && corners.TopRight <= 0))
            ring = BuildInnerRing(w, h, corners, inset, RimWidth, openTop);
        else
            ring = Ring(outline, openTop ? OpenRim().Rim : outline);
        _ring = ring; _ringOutline = outline; _ringWidth = RimWidth; _ringOpenTop = openTop;
        return ring;
    }
    // Drawn on every frame of the top edge's fade: kept for the shape and outline it was made for (widening and combining the
    // geometry is the costly part).
    private ((double W, double H, double Shoulder, CornerRadius Corners, double Inset, IReadOnlyList<Point>? Stairs) Made, Geometry Outline, Geometry Strip)? _innerTop;
    private Geometry InnerTopRim(Geometry outline)
    {
        if (_innerTop is { } kept && kept.Made == _made && ReferenceEquals(kept.Outline, outline)) return kept.Strip;
        var strip = MakeInnerTopRim(outline);
        _innerTop = (_made, outline, strip);
        return strip;
    }
    private Geometry MakeInnerTopRim(Geometry outline)
    {
        var (w, h, shoulder, corners, inset, _) = _made;
        if (shoulder <= 0 && corners.TopLeft <= 0 && corners.TopRight <= 0
            && OutlineFrame.Of(w, h, 0, corners, inset) is { } f && RimWidth > 0)
        {
            double rw = Math.Min(RimWidth, f.H);
            var rect = new RectangleGeometry(new Rect(f.Inset, f.Top, f.W, rw));
            rect.Freeze();
            return rect;
        }
        var (_, top) = OpenRim();
        return top.IsEmpty() ? Geometry.Empty : TopRing(outline, top);
    }
    private static Geometry BuildInnerRing(double w, double h, CornerRadius corners, double insetBy, double rimWidth, bool openTop)
    {
        if (OutlineFrame.Of(w, h, 0, corners, insetBy) is not { } o || !(rimWidth > 0)) return Geometry.Empty;
        double rw = rimWidth;
        if (rw * 2 >= o.W || (openTop ? rw >= o.H : rw * 2 >= o.H))
            return BuildOutline(w, h, 0, corners, insetBy);
        var geometry = new StreamGeometry();
        if (!openTop)
        {
            geometry.FillRule = FillRule.EvenOdd;
            double iw = o.W - 2 * rw, ih = o.H - 2 * rw, lim = Math.Min(iw, ih) / 2;
            var inner = new OutlineFrame(iw, ih, 0, 0, 0, 0, 0, iw, Math.Clamp(o.Bl - rw, 0, lim), Math.Clamp(o.Br - rw, 0, lim),
                Math.Clamp(o.Tl - rw, 0, lim), Math.Clamp(o.Tr - rw, 0, lim));
            using (var path = geometry.Open())
            {
                WriteRoundedRect(path, 0, 0, o);
                WriteRoundedRect(path, rw, rw, inner);
            }
        }
        else
        {
            double iw = o.W - 2 * rw, ih = o.H - rw, lim = Math.Min(iw / 2, ih);
            var inner = new OutlineFrame(iw, ih, 0, 0, 0, 0, 0, iw, Math.Clamp(o.Bl - rw, 0, lim), Math.Clamp(o.Br - rw, 0, lim), 0, 0);
            Vector up = new(0, -1), left = new(-1, 0), right = new(1, 0);
            using (var path = geometry.Open())
            {
                path.BeginFigure(new Point(o.W, 0), true, true);
                Corner(path, new Point(o.W, o.H), up, left, o.BottomRight);
                Corner(path, new Point(0, o.H), right, up, o.BottomLeft);
                path.LineTo(new Point(0, 0), true, false);
                path.LineTo(new Point(rw, 0), true, false);
                Corner(path, new Point(rw, o.H - rw), up, right, inner.BottomLeft);
                Corner(path, new Point(o.W - rw, o.H - rw), left, up, inner.BottomRight);
                path.LineTo(new Point(o.W - rw, 0), true, false);
            }
        }
        if (o.Inset > 0) geometry.Transform = new TranslateTransform(o.Inset, o.Top);
        geometry.Freeze();
        return geometry;
    }
    // A rounded rectangle with the outline's corners, for what lies inside the panel (StreamedGeometry.SmoothRect keeps them). No
    // two corners may take more than the side they share (SmoothCorners.Shown). Frozen.
    internal static Geometry BuildSmoothRect(Rect at, CornerRadius corners)
    {
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
            WriteRoundedRect(path, at.X, at.Y, new OutlineFrame(at.Width, at.Height, 0, 0, 0, 0, 0, at.Width,
                corners.BottomLeft, corners.BottomRight, corners.TopLeft, corners.TopRight));
        geometry.Freeze();
        return geometry;
    }
    private static void WriteRoundedRect(StreamGeometryContext path, double x, double y, OutlineFrame f)
    {
        Vector up = new(0, -1), down = new(0, 1), left = new(-1, 0), right = new(1, 0);
        path.BeginFigure(new Point(x + f.TopLeft.Reach, y), true, true);
        Corner(path, new Point(x + f.W, y), left, down, f.TopRight);
        Corner(path, new Point(x + f.W, y + f.H), up, left, f.BottomRight);
        Corner(path, new Point(x, y + f.H), right, up, f.BottomLeft);
        Corner(path, new Point(x, y), down, right, f.TopLeft);
    }
    // A line to where the corner at a point leaves its first side, and the corner to where it meets its second. first and second:
    // the directions from the corner along the two sides. there: the path already stands where the corner starts.
    private static void Corner(StreamGeometryContext path, Point at, Vector first, Vector second, CornerCurve curve, bool there = false)
    {
        Point On(double u, double v) => at + first * u + second * v;
        if (!there) path.LineTo(On(curve.Reach, 0), true, false);
        if (curve.Radius <= 0) return;
        if (curve.Turn > 0) path.BezierTo(On(curve.U1, 0), On(curve.U2, 0), On(curve.ArcU, curve.ArcV), true, true);
        var (u, v) = curve.ArcControl;
        path.BezierTo(On(u, v), On(v, u), On(curve.ArcV, curve.ArcU), true, true);
        if (curve.Turn > 0) path.BezierTo(On(0, curve.U2), On(0, curve.U1), On(0, curve.Reach), true, true);
    }
    private Geometry Ring(Geometry outline, Geometry rimOutline)
    {
        var widened = rimOutline.GetWidenedPathGeometry(new Pen(Brushes.Black, RimWidth * 2));
        // As a stream geometry: the island's bounds are worked out again whenever anything in it changes (StreamedGeometry).
        return StreamedGeometry.From(Geometry.Combine(outline, widened, GeometryCombineMode.Intersect, null));
    }
    private Geometry TopRing(Geometry outline, Geometry topEdge)
    {
        var widened = topEdge.GetWidenedPathGeometry(new Pen(Brushes.Black, RimWidth * 2));
        return StreamedGeometry.From(Geometry.Combine(outline, widened, GeometryCombineMode.Intersect, null));
    }
    private RectangleGeometry? _bounds, _leftCapClip, _rightCapClip;
    private (Size Size, double Left, double Right)? _capClipKey;

    // Fast path for a settled solid opaque surface: splits the wide capsule/notch into two small rounded end caps
    // plus an opaque axis-aligned center rectangle (with axis-aligned top/bottom rim rectangles). This eliminates
    // per-frame Bezier StreamGeometry and Ring tessellation across the interior where all the row clock's compact animations
    // live, and lets WPF's opaque-occluder pass skip shadow/hover blending behind the center span.
    private bool TryDrawSettledSolid(DrawingContext dc, Geometry outline)
    {
        double w = RenderSize.Width, h = RenderSize.Height;
        if (w <= 0 || h <= 0 || Inset > 0) return false;
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!(dpi > 0) || !double.IsFinite(dpi)) dpi = 1;
        if (OutlineFrame.Of(w, h, ShoulderRadius, CornerRadius, 0) is not { } f) return false;
        // Each cap must hold every curve of its side. With shoulders the side edge stands at x = Shoulder and the bottom corner
        // curves from there, so the curves reach Shoulder + the corner's reach, not the larger of the two: a cap of only the
        // larger left the rectangle's square corner showing past the rounded bottom corner.
        double capL = f.Left + Math.Max(f.BottomLeft.Reach, f.Shoulder > 0 ? 0 : f.TopLeft.Reach) + Math.Max(0, RimWidth);
        double capR = (f.W - f.Right) + Math.Max(f.BottomRight.Reach, f.Shoulder > 0 ? 0 : f.TopRight.Reach) + Math.Max(0, RimWidth);
        // Snap cap boundaries up to exact whole device pixels so there is zero subpixel seam against the center rect.
        capL = Math.Ceiling(capL * dpi) / dpi;
        capR = Math.Ceiling(capR * dpi) / dpi;
        double midW = w - capL - capR;
        if (midW < 8) return false;

        if (_capClipKey != (RenderSize, capL, capR) || _leftCapClip is null || _rightCapClip is null)
        {
            _capClipKey = (RenderSize, capL, capR);
            _leftCapClip = new RectangleGeometry(new Rect(0, 0, capL, h)); _leftCapClip.Freeze();
            _rightCapClip = new RectangleGeometry(new Rect(w - capR, 0, capR, h)); _rightCapClip.Freeze();
        }

        // Opaque axis-aligned center body + axis-aligned top/bottom rim strips.
        dc.DrawRectangle(Background, null, new Rect(capL, 0, midW, h));
        double topRim = EffectiveTopRim();
        if (RimWidth > 0)
        {
            dc.DrawRectangle(RimBrush, null, new Rect(capL, h - RimWidth, midW, RimWidth));
            if (topRim >= 1) dc.DrawRectangle(RimBrush, null, new Rect(capL, 0, midW, RimWidth));
            else if (topRim > 0)
            {
                dc.PushOpacity(topRim);
                dc.DrawRectangle(RimBrush, null, new Rect(capL, 0, midW, RimWidth));
                dc.Pop();
            }
        }

        // Curved left & right caps (outside the animated interior span).
        dc.PushClip(_leftCapClip);
        dc.DrawGeometry(Background, null, outline);
        Rim(dc, outline);
        dc.Pop();

        dc.PushClip(_rightCapClip);
        dc.DrawGeometry(Background, null, outline);
        Rim(dc, outline);
        dc.Pop();
        return true;
    }

    private Geometry Bounds()
    {
        var rect = new Rect(RenderSize);
        if (_bounds?.Rect != rect) { _bounds = new RectangleGeometry(rect); _bounds.Freeze(); }
        return _bounds;
    }

    // A pixel theme's steps are whole device pixels, so a new scale needs a new outline.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (Pixel > 0) { _outlineKey = null; InvalidateArrange(); InvalidateVisual(); }
    }

    private static Brush CreateRim()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    // The drawn surface shape. Collapsed content uses a cheaper rectangular layout clip at rest (SettledClip); callers that must
    // stay inside the visible island (e.g. the music wash) clip to this instead.
    internal Geometry SurfaceClip() => Outline();
    private Geometry Outline()
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip, step = PixelStairs.Step(Pixel, dpi);
        var key = (RenderSize, ShoulderRadius, CornerRadius, Inset, step, RimWidth);
        if (_outlineKey == key) return _outline;
        _outlineKey = key;
        // Stepped, the inset (the shadow caster's) is whole device pixels too, so its steps stay on them at 125 % or 175 %.
        double inset = step > 0 ? Math.Round(Inset * dpi, MidpointRounding.AwayFromZero) / dpi : Inset;
        (_outline, var stairs, _bevel) = Shape(RenderSize.Width, RenderSize.Height, ShoulderRadius, CornerRadius, inset, step, RimWidth, dpi);
        _made = (RenderSize.Width, RenderSize.Height, ShoulderRadius, CornerRadius, inset, stairs);
        _openRim = null;
        return _outline;
    }

    // A shape with shoulders (the notch) or square top corners (an expanded panel docked to the edge) hangs flush from the
    // screen edge at y = 0 in the edge's frame (EdgeFrame maps every docked edge there), so the rim omits that edge. A notice
    // drawn over the island leaves it out by the same rule (IslandNotice).
    internal static bool IsTopDocked(double shoulder, CornerRadius corners)
        => shoulder > 0 || (corners.TopLeft <= 0 && corners.TopRight <= 0);

    // The outline, stepped for a pixel theme (with its steps), and its bevel split into the edges facing up or left
    // other than the top edge, the top edge (so TopRimOpacity can fade or leave it out) and the edges facing down or right.
    private static (Geometry Outline, IReadOnlyList<Point>? Stairs, (Geometry Light, Geometry TopLight, Geometry Shade)? Bevel) Shape(double w, double h, double shoulder, CornerRadius corners, double inset, double step, double rimWidth, double dpi)
    {
        if (step <= 0) return (BuildOutline(w, h, shoulder, corners, inset), null, null);
        var stairs = BuildStairs(w, h, shoulder, corners, inset, step, dpi);
        return (Polygon(stairs), stairs, BevelOf(stairs, rimWidth, dpi));
    }
    private static (Geometry Light, Geometry TopLight, Geometry Shade)? BevelOf(IReadOnlyList<Point> stairs, double rimWidth, double dpi)
        => rimWidth > 0 && stairs.Count >= 3 ? Bevel(stairs, PixelStairs.Step(rimWidth, dpi)) : null;

    // The stepped outline and its bevel as a pixel theme's island draws them at this size, for a notice drawn over it
    // (IslandNotice) and its shadow (CompactShadowView). pixel: the theme's pixel size.
    internal static IReadOnlyList<Point> StepPoints(double w, double h, double shoulder, CornerRadius corners, double pixel, double dpi)
        => BuildStairs(w, h, shoulder, corners, 0, PixelStairs.Step(pixel, dpi), dpi);
    internal static (Geometry Outline, (Geometry Light, Geometry TopLight, Geometry Shade)? Bevel) SteppedOutline(double w, double h, double shoulder, CornerRadius corners, double pixel, double rimWidth, double dpi)
    {
        var (outline, _, bevel) = Shape(w, h, shoulder, corners, 0, PixelStairs.Step(pixel, dpi), rimWidth, dpi);
        return (outline, bevel);
    }
    // A pixel theme's steps are counted for shoulders twice as wide as the notch has: the size of the blocks and where they lie
    // come from that width, and the shoulders themselves are left out (PixelStairs). How far past either end of the island they
    // are counted from, in whole device pixels, and no further than such shoulders reach in on a low island (OutlineFrame).
    private static double StepFlare(double shoulder, double w, double h, double dpi)
        => shoulder > 0 ? Math.Min(Math.Round(shoulder * dpi), Math.Floor(Math.Min(w, h) / 2 * dpi)) / dpi : 0;
    // How far in from the ends of an island at rest the smooth side lies that its steps are counted for.
    internal static double StepSide(double shoulder, double w, double h, double dpi) => Math.Min(2 * shoulder, h / 2) - StepFlare(shoulder, w, h, dpi);
    // The notch between its shoulders alone, w wide, while a notice opens from the indicator or goes back to it. shoulder: the
    // shoulders' radius now, for the blocks' size; aside: how far inside the steps the smooth side they were counted from lies.
    internal static (Geometry Outline, (Geometry Light, Geometry TopLight, Geometry Shade)? Bevel) SteppedBody(double w, double h, double shoulder, double aside, CornerRadius corners, double pixel, double rimWidth, double dpi)
    {
        var stairs = BuildStairs(w - 2 * aside, h, 0, corners, 0, PixelStairs.Step(pixel, dpi), dpi, aside, 2 * shoulder);
        return (Polygon(stairs), BevelOf(stairs, rimWidth, dpi));
    }

    // The smooth outline flattened into straight edges, turned into steps (PixelStairs.Build). aside: the steps are counted from
    // that far outside it, and lie that far to the right. curveAtLeast: see PixelStairs.Build's curve.
    private static IReadOnlyList<Point> BuildStairs(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy, double step, double dpi, double aside = 0, double curveAtLeast = 0)
    {
        double flare = StepFlare(shoulderRadius, w, h, dpi);
        shoulderRadius *= 2; w += 2 * flare; aside -= flare;
        var smooth = BuildOutline(w, h, shoulderRadius, corners, insetBy, quarterCircles: true);
        if (smooth.IsEmpty()) return [];
        // The flattened copy keeps the inset as its own transform (or has it applied already, leaving none): only that transform
        // is applied, as applying the smooth outline's as well would move the shadow's copy in twice.
        var flat = smooth.GetFlattenedPathGeometry(.02, ToleranceType.Absolute);
        var matrix = flat.Transform?.Value ?? Matrix.Identity;
        matrix.Translate(aside, 0);
        var edges = new List<((double X, double Y) A, (double X, double Y) B)>();
        foreach (var figure in flat.Figures)
        {
            var points = new List<Point> { figure.StartPoint };
            foreach (var segment in figure.Segments)
                if (segment is PolyLineSegment poly) points.AddRange(poly.Points); else if (segment is LineSegment line) points.Add(line.Point);
            for (int i = 0; i < points.Count; i++)
            {
                Point a = matrix.Transform(points[i]), b = matrix.Transform(points[(i + 1) % points.Count]);
                edges.Add(((a.X, a.Y), (b.X, b.Y)));
            }
        }
        var bounds = smooth.Bounds;
        double curve = Math.Max(Math.Max(Math.Max(corners.TopLeft, corners.TopRight), Math.Max(corners.BottomLeft, corners.BottomRight)), Math.Max(shoulderRadius, curveAtLeast));
        double shoulder = OutlineFrame.Of(w, h, shoulderRadius, corners, insetBy)?.Shoulder ?? 0;
        // While the shoulders shrink away the outermost block may start in what was added outside the island; it stops at its ends.
        double left = bounds.Left, right = bounds.Right + 2 * aside;
        bool alike = corners.TopLeft == corners.TopRight && corners.BottomLeft == corners.BottomRight;
        return [.. PixelStairs.Build(edges, left - flare, bounds.Top, right + flare, bounds.Bottom, curve, step, shoulder, alike)
            .Select(p => new Point(Math.Clamp(p.X, left, right), p.Y))];
    }

    private static Geometry Polygon(IReadOnlyList<Point> points)
    {
        if (points.Count < 3) return Geometry.Empty;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(points[0], true, true);
            path.PolyLineTo(points.Skip(1).ToList(), true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    // The bevel of a stepped outline: a band `thickness` DIP wide inside every edge, those facing up or left in one geometry and
    // those facing down or right in the other. The outline runs clockwise, so the inside lies to the right of each edge: an edge
    // running right faces up, one running down faces right, and so on. The top-most horizontal segment (y = top) is kept apart
    // as TopLight so TopRimOpacity can fade or omit it cleanly when docked to a screen edge.
    private static (Geometry Light, Geometry TopLight, Geometry Shade) Bevel(IReadOnlyList<Point> points, double thickness)
    {
        double top = points.Count > 0 ? points.Min(p => p.Y) : double.NaN;
        // Two bands meet in a corner: filled once, not left out (the group's default rule).
        var light = new GeometryGroup { FillRule = FillRule.Nonzero }; var topLight = new GeometryGroup { FillRule = FillRule.Nonzero }; var shade = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int i = 0; i < points.Count; i++)
        {
            Point a = points[i], b = points[(i + 1) % points.Count];
            if (Math.Abs(a.Y - b.Y) < 1e-9)
            {
                if (a.X < b.X)
                    (Math.Abs(a.Y - top) < 1e-6 ? topLight : light).Children.Add(new RectangleGeometry(new Rect(a.X, a.Y, b.X - a.X, thickness)));
                else shade.Children.Add(new RectangleGeometry(new Rect(b.X, a.Y - thickness, a.X - b.X, thickness)));
            }
            else if (a.Y < b.Y) shade.Children.Add(new RectangleGeometry(new Rect(a.X - thickness, a.Y, thickness, b.Y - a.Y)));
            else light.Children.Add(new RectangleGeometry(new Rect(a.X, b.Y, thickness, a.Y - b.Y)));
        }
        light.Freeze(); topLight.Freeze(); shade.Freeze();
        return (light, topLight, shade);
    }

    // The island's smooth outline for a size, shoulder and corners; insetBy draws it that far inside the bounds (Inset). Dynamic
    // notices draw the same outline (IslandNotice), so that they start and end exactly on the island. openTop leaves out the
    // top edge between the shoulders or the top corners, as a line for the rim to be drawn along: it starts where that edge
    // ends and stops where it began (BuildTopEdge gives the edge alone). quarterCircles: with plain round corners and
    // flatter shoulders rather than CornerCurve's, for a pixel theme's steps, which were drawn for them. Frozen.
    internal static Geometry BuildOutline(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy = 0, bool openTop = false,
        bool quarterCircles = false)
    {
        if (OutlineFrame.Of(w, h, shoulderRadius, corners, insetBy) is not { } f) return Geometry.Empty;
        f = f with { QuarterCircles = quarterCircles };
        (w, h) = (f.W, f.H);
        double shoulder = f.Shoulder, shoulderDepth = quarterCircles ? f.Depth * 7 / 16 : f.Depth, left = f.Left, right = f.Right;
        Vector toLeft = new(-1, 0), toRight = new(1, 0), up = new(0, -1), down = new(0, 1);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            if (openTop) path.BeginFigure(new Point(f.TopTo, 0), false, false);
            else
            {
                path.BeginFigure(new Point(f.TopFrom, 0), true, true);
                path.LineTo(new Point(f.TopTo, 0), true, false);
            }
            if (shoulder > 0)
            {
                if (quarterCircles)
                {
                    path.BezierTo(new Point(w - shoulder * .28, 0), new Point(w - shoulder * .64, 0),
                        new Point(w - shoulder * .82, shoulderDepth * .18), true, true);
                    path.BezierTo(new Point(right, shoulderDepth * .36), new Point(right, shoulderDepth * .72),
                        new Point(right, shoulderDepth), true, true);
                }
                // The lower corners' curve, bending outwards from the side to the screen's edge.
                else Corner(path, new Point(right, 0), toRight, down, CornerCurve.OfReach(shoulder), there: true);
            }
            // The path stands where this corner starts, and a square corner has no curve: an open outline would otherwise start
            // on a line or a curve of no length, which gives its end no direction.
            else if (f.Tr > 0) Corner(path, new Point(w, 0), toLeft, down, f.TopRight, there: true);
            Corner(path, new Point(right, h), up, toLeft, f.BottomRight);
            Corner(path, new Point(left, h), toRight, up, f.BottomLeft);
            if (shoulder > 0)
            {
                if (quarterCircles)
                {
                    path.LineTo(new Point(left, shoulderDepth), true, false);
                    path.BezierTo(new Point(left, shoulderDepth * .72), new Point(left, shoulderDepth * .36),
                        new Point(shoulder * .82, shoulderDepth * .18), true, true);
                    path.BezierTo(new Point(shoulder * .64, 0), new Point(shoulder * .28, 0),
                        new Point(0, 0), true, true);
                }
                else Corner(path, new Point(left, 0), down, toLeft, CornerCurve.OfReach(shoulder));
            }
            else if (f.Tl > 0) Corner(path, new Point(0, 0), down, toRight, f.TopLeft);
            else path.LineTo(new Point(0, 0), true, false);
        }
        if (f.Inset > 0) geometry.Transform = new TranslateTransform(f.Inset, f.Top);
        geometry.Freeze();
        return geometry;
    }

    // The top edge that BuildOutline leaves out with openTop, alone; empty when the top corners leave no straight edge. Frozen.
    internal static Geometry BuildTopEdge(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy)
    {
        if (OutlineFrame.Of(w, h, shoulderRadius, corners, insetBy) is not { } f || !(f.TopTo > f.TopFrom)) return Geometry.Empty;
        var line = new LineGeometry(new Point(f.TopFrom, 0), new Point(f.TopTo, 0));
        if (f.Inset > 0) line.Transform = new TranslateTransform(f.Inset, f.Top);
        line.Freeze();
        return line;
    }

    // The measures of the outline: its size inside the inset, the shoulders and the corners as they fit it. The top edge runs from
    // TopFrom to TopTo.
    private readonly record struct OutlineFrame(double W, double H, double Shoulder, double Depth, double Inset, double Top,
        double Left, double Right, double Bl, double Br, double Tl, double Tr)
    {
        public double TopFrom => Shoulder > 0 ? 0 : TopLeft.Reach;
        public double TopTo => Shoulder > 0 ? W : W - TopRight.Reach;

        // The corners' curves. Two corners on one side share it by their radii, so one alone on its side has all of it, and two
        // that fill it, as a capsule's do, have no more than their radii and stay quarter circles.
        public bool QuarterCircles { get; init; }
        public CornerCurve BottomLeft => Curve(Bl, Tl, Br, Right - Left);
        public CornerCurve BottomRight => Curve(Br, Tr, Bl, Right - Left);
        public CornerCurve TopLeft => Curve(Tl, Bl, Tr, W);
        public CornerCurve TopRight => Curve(Tr, Br, Tl, W);
        private CornerCurve Curve(double radius, double onSide, double onEnd, double end) => CornerCurve.For(radius, QuarterCircles ? radius
            : Math.Min((H - Depth) * radius / (radius + (Shoulder > 0 ? 0 : onSide)), end * radius / (radius + onEnd)));

        public static OutlineFrame? Of(double w, double h, double shoulderRadius, CornerRadius corners, double insetBy)
        {
            if (!(w > 0) || !(h > 0)) return null;
            // The shoulders are sized on the full bounds, so an inset outline has the same shoulders moved in by the inset: its
            // curves then lie inside the full outline's. The corners keep their centres and lose the inset from their radii.
            double shoulder = Math.Clamp(shoulderRadius, 0, Math.Min(w / 4, h / 2));
            double depth = shoulder;
            double inset = Math.Clamp(insetBy, 0, Math.Min(w, h) / 4), top = shoulder > 0 ? 0 : inset;
            w -= 2 * inset; h -= top + inset;
            double left = shoulder, right = w - shoulder;
            // With shoulders the bottom corners also stay within half the height, so the limit does not jump when a shoulder
            // shrinking to nothing on a low surface (a notch becoming the line) ends; a notch at rest never reaches either bound.
            double limit = Math.Max(0, Math.Min(shoulder > 0 ? Math.Min(h - depth, h / 2) : h / 2, (right - left) / 2));
            return new(w, h, shoulder, depth, inset, top, left, right,
                Math.Clamp(corners.BottomLeft - inset, 0, limit), Math.Clamp(corners.BottomRight - inset, 0, limit),
                Math.Clamp(corners.TopLeft - inset, 0, Math.Min(w, h) / 2), Math.Clamp(corners.TopRight - inset, 0, Math.Min(w, h) / 2));
        }
    }
}
