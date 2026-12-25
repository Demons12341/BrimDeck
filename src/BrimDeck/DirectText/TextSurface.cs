using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

// A known radial glow can be composited into LCD glyph edges without painting
// a rectangle behind the text. The visual and the rasterizer share the same
// single tint and alpha stops. Never retain a visual in the glyph cache.
internal sealed class TextGlow : Canvas
{
    private readonly Border _face;
    private Profile _profile;

    internal TextGlow(Rect bounds, Color tint, IReadOnlyList<(double Offset, double Share)> stops)
    {
        IsHitTestVisible = false;
        _face = new Border { Width = bounds.Width, Height = bounds.Height, IsHitTestVisible = false };
        _profile = Paint(tint, stops);
        SetLeft(_face, bounds.Left);
        SetTop(_face, bounds.Top);
        Children.Add(_face);
    }

    // Another tint (the notice page's glow takes its color from a picture that can arrive late). Text already drawn over the
    // glow keeps the old one in its edges until it is drawn again (BrowserLabel.Resettle).
    internal Profile Paint(Color tint, IReadOnlyList<(double Offset, double Share)> stops)
    {
        var colors = stops.Select(stop => new GradientStop(Color.FromArgb(
            (byte)Math.Round(tint.A * stop.Share), tint.R, tint.G, tint.B), stop.Offset)).ToArray();
        var brush = new RadialGradientBrush(new GradientStopCollection(colors));
        brush.Freeze();
        _face.Background = brush;
        return _profile = new Profile(tint, colors.Select(s => (s.Offset, s.Color.A)).ToArray());
    }

    // How wide the glow is; its left edge, top and height stay.
    internal double Breadth { get => _face.Width; set => _face.Width = Math.Max(0, value); }

    internal sealed record Profile(Color Tint, (double Offset, byte Alpha)[] Stops);

    // The see-through fills between the glow and the text (a switch's track and its chosen segment), as the one fill they make.
    internal readonly record struct Veil(double Alpha, double R, double G, double B)
    {
        // A further fill beneath the ones so far.
        internal Veil Beneath(Color fill)
        {
            double share = (1 - Alpha) * fill.A / 255, own = Alpha, alpha = own + share;
            if (alpha <= 0) return this;
            double Mix(double over, byte under) => (over * own + under * share) / alpha;
            return new Veil(alpha, Mix(R, fill.R), Mix(G, fill.G), Mix(B, fill.B));
        }

        internal Color Over(Color back)
        {
            if (Alpha <= 0) return back;
            double alpha = Alpha;
            byte Mix(double front, byte behind) => (byte)Math.Round(behind + (front - behind) * alpha);
            return Color.FromRgb(Mix(R, back.R), Mix(G, back.G), Mix(B, back.B));
        }
    }

    internal sealed record Map(Profile Glow, Rect Bounds, Veil Veil = default)
    {
        internal Map InPixels(Rect bitmap, PixelGrid grid) => this with { Bounds =
            new Rect((Bounds.X - bitmap.X) * grid.X, (Bounds.Y - bitmap.Y) * grid.Y,
                Bounds.Width * grid.X, Bounds.Height * grid.Y) };

        // The color behind the text at a place: the ground, the glow on it, and the veil over both.
        internal Color At(double x, double y, Color ground) => Veil.Over(Lit(x, y, ground));

        private Color Lit(double x, double y, Color ground)
        {
            double dx = (x - Bounds.Left) * 2 / Bounds.Width - 1;
            double dy = (y - Bounds.Top) * 2 / Bounds.Height - 1;
            double radius = Math.Sqrt(dx * dx + dy * dy);
            var stops = Glow.Stops;
            for (int i = 1; i < stops.Length; i++)
            {
                var (end, to) = stops[i];
                if (radius >= end) continue;
                var (start, from) = stops[i - 1];
                double alpha = (from + (to - from) * (radius - start) / (end - start)) / 255;
                byte Mix(byte front, byte back) => (byte)Math.Round(back + (front - back) * alpha);
                var tint = Glow.Tint;
                return Color.FromRgb(Mix(tint.R, ground.R), Mix(tint.G, ground.G), Mix(tint.B, ground.B));
            }
            return ground;
        }
    }

    internal Map? ForLabel(Rect bounds, Matrix placement)
    {
        if (Children.Count != 1 || Children[0] != _face || Background != null || Opacity != 1 ||
            OpacityMask != null || Effect != null || Clip != null || ClipToBounds || !RenderTransform.Value.IsIdentity ||
            placement.M11 != 1 || placement.M22 != 1 || placement.M12 != 0 || placement.M21 != 0) return null;
        bounds.Offset(-placement.OffsetX, -placement.OffsetY);
        return new Map(_profile, bounds);
    }
}

internal interface IDrawnBounds
{
    Rect? DrawnBounds { get; }
}

internal static class TextSurface
{
    // An element that fades over nothing but the panel's own solid surface: its text keeps the drawing made for that surface, whose
    // pixels blend with it at any opacity as they do at rest, instead of turning grayscale on the way and sharp again after it. Of two such
    // beside each other in a panel one gives way to the other and has gone before that shows, so neither counts as drawn behind it.
    private static readonly DependencyProperty FadesOnGroundProperty =
        DependencyProperty.RegisterAttached("FadesOnGround", typeof(bool), typeof(TextSurface), new PropertyMetadata(false));
    internal static void SetFadesOnGround(UIElement element, bool value) => element.SetValue(FadesOnGroundProperty, value);
    private static bool FadesOnGround(DependencyObject element) => (bool)element.GetValue(FadesOnGroundProperty);

    // Lets a detached overlay host (such as the rebound notice's content slot over its self-drawn backdrop) declare the plain
    // opaque surface color drawn directly beneath it without wrapping the slot in a layout-invalidating Border.
    internal static readonly DependencyProperty DeclaredGroundProperty = DependencyProperty.RegisterAttached(
        "DeclaredGround", typeof(Color?), typeof(TextSurface), new PropertyMetadata(null));
    internal static void SetDeclaredGround(DependencyObject target, Color? color) => target.SetValue(DeclaredGroundProperty, color);

    private static void AppendPlacement(ref Matrix matrix, Visual child)
    {
        if (VisualTreeHelper.GetTransform(child) is { } transform) matrix.Append(transform.Value);
        var offset = PixelClip.Offset(child);
        matrix.Translate(offset.X, offset.Y);
    }

    private readonly record struct PathBoundsKey(Geometry Data, bool HasFill, bool HasStroke, double StrokeThickness,
        Stretch Stretch, PenLineJoin Join, PenLineCap StartCap, PenLineCap EndCap, double Width, double Height);
    [ThreadStatic] private static Dictionary<PathBoundsKey, Rect>? _pathBounds;

    private static Rect ContentBounds(Visual visual)
    {
        if (visual is Border { Background: null, BorderBrush: null }) return Rect.Empty;
        if (visual is Panel { Background: null } panel)
        {
            var type = panel.GetType();
            if (type == typeof(StackPanel) || type == typeof(Canvas) || type == typeof(DockPanel) || type == typeof(WrapPanel) ||
                type == typeof(Grid) && !((Grid)panel).ShowGridLines)
                return Rect.Empty;
        }
        if (visual is IDrawnBounds { DrawnBounds: { } drawn }) return drawn;
        if (visual is System.Windows.Shapes.Path path)
        {
            if (path.Data is null || path.Fill is null && path.Stroke is null) return Rect.Empty;
            if (path.Data.IsFrozen && (path.StrokeDashArray is null || path.StrokeDashArray.Count == 0))
            {
                var size = path.RenderSize;
                var key = new PathBoundsKey(path.Data, path.Fill is not null, path.Stroke is not null,
                    path.Stroke is not null ? path.StrokeThickness : 0, path.Stretch,
                    path.StrokeLineJoin, path.StrokeStartLineCap, path.StrokeEndLineCap, size.Width, size.Height);
                var map = _pathBounds ??= [];
                if (map.TryGetValue(key, out var cached)) return cached;
                var rect = VisualTreeHelper.GetContentBounds(path);
                if (map.Count >= 2048) map.Clear();
                map[key] = rect;
                return rect;
            }
        }
        return VisualTreeHelper.GetContentBounds(visual);
    }

    private static Rect Bounds(Visual child, Dictionary<Visual, Rect>? cache)
    {
        if (cache != null && cache.TryGetValue(child, out var bounds)) return bounds;
        bounds = ComputeBounds(child, cache);
        if (cache != null) cache[child] = bounds;
        return bounds;
    }

    // Memoized descendant bounds walk: keeps every intermediate subtree in `cache` and reuses frozen Path geometry bounds,
    // avoiding repeated PathGeometry.GetPathBoundsAsRB walks while preserving exact overlap results for ClearType checks.
    private static Rect ComputeBounds(Visual visual, Dictionary<Visual, Rect>? cache)
    {
        if (visual is BrowserLabel { TextBounds: { } text }) return text;
        if (visual is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 }) return Rect.Empty;
        if (visual is UIElement { Effect: not null })
            return VisualTreeHelper.GetDescendantBounds(visual);
        var result = ContentBounds(visual);
        int count = VisualTreeHelper.GetChildrenCount(visual);
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(visual, i) is not Visual sub) continue;
            if (sub is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 }) continue;
            if (sub is UIElement { Effect: not null }) return VisualTreeHelper.GetDescendantBounds(visual);
            var subBounds = Bounds(sub, cache);
            if (subBounds.IsEmpty) continue;
            var matrix = Matrix.Identity;
            AppendPlacement(ref matrix, sub);
            subBounds.Transform(matrix);
            result.Union(subBounds);
        }
        if (!result.IsEmpty)
        {
            if (PixelClip.Bounds(visual) is { } clip) result.Intersect(clip);
            if (visual is FrameworkElement { ClipToBounds: true } fe) result.Intersect(new Rect(fe.RenderSize));
        }
        return result;
    }

    // Rect.IntersectsWith includes two rows that merely share an edge.
    private static bool Overlaps(Rect a, Rect b) =>
        a.Left < b.Right && b.Left < a.Right && a.Top < b.Bottom && b.Top < a.Bottom;

    // A page's combined bounds can reach the toolbar even where there is no artwork:
    // the glow on the left extends upwards, while the list on the right starts below it.
    // Check those two levels separately, retaining the conservative answer for any
    // actual overlap, effect or painted container.
    private static bool GridClear(Visual visual, Rect area, int depth, Dictionary<Visual, Rect>? cache)
    {
        TextGlow.Map? none = null;
        return GridClear(visual, area, Matrix.Identity, depth, cache, false, ref none);
    }

    // How deep a page's glow lies in what stands beside the header: the page's frame (ContentCanvas), the page, its column.
    private const int GlowDepth = 4;

    // seek: one glow inside may lie behind the text, where nothing on the way fades it or cuts it off within the text's area; it
    // comes back in glow. at: from the text to the space area is given in.
    private static bool GridClear(Visual visual, Rect area, Matrix at, int depth, Dictionary<Visual, Rect>? cache, bool seek, ref TextGlow.Map? glow)
    {
        bool isGrid = visual is Grid { Background: null, Effect: null, ShowGridLines: false } && (visual.GetType() == typeof(Grid) || visual.GetType() == typeof(ClipGrid));
        bool isStage = visual is PageStage { Background: null, Effect: null };
        if (depth == 0 || !isGrid && !isStage || !VisualTreeHelper.GetContentBounds(visual).IsEmpty) return false;
        var placement = Matrix.Identity;
        AppendPlacement(ref placement, visual);
        if (!placement.HasInverse) return false;
        placement.Invert();
        area.Transform(placement);
        at.Append(placement);
        seek &= visual is UIElement { Opacity: 1, OpacityMask: null } && !(PixelClip.Bounds(visual) is { } cut && !cut.Contains(area)) &&
            !(visual is FrameworkElement { ClipToBounds: true } boxed && !new Rect(boxed.RenderSize).Contains(area));
        var stage = visual as PageStage;
        int nextDepth = isStage ? depth : depth - 1;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
        {
            var child = (Visual)VisualTreeHelper.GetChild(visual, i);
            if (child is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 }) continue;
            if (stage is not null && child is UIElement el && stage.IsLeaving(el)) continue;
            if (child is UIElement { Effect: not null }) return false;
            var bounds = Bounds(child, cache);
            if (bounds.IsEmpty) continue;
            var matrix = Matrix.Identity;
            AppendPlacement(ref matrix, child);
            bounds.Transform(matrix);
            if (!Overlaps(area, bounds)) continue;
            if (seek && glow == null && child is TextGlow light && light.ForLabel(bounds, at) is { } map) { glow = map; continue; }
            if (!GridClear(child, area, at, nextDepth, cache, seek, ref glow)) return false;
        }
        return true;
    }

    // A list's edge fade is fully opaque between consecutive opaque stops.
    // Unknown masks, transformed brushes and lines crossing a ramp stay grayscale.
    internal static bool Masked(Visual owner, UIElement host)
    {
        if (host.OpacityMask == null) return false;
        if (host is not ScrollViewer || owner is not FrameworkElement label ||
            host.OpacityMask is not LinearGradientBrush
            {
                Opacity: 1, MappingMode: BrushMappingMode.RelativeToBoundingBox, SpreadMethod: GradientSpreadMethod.Pad,
                HasAnimatedProperties: false, Transform.Value.IsIdentity: true, RelativeTransform.Value.IsIdentity: true,
                StartPoint: { X: 0, Y: 0 }
            } fade || fade.EndPoint is not ({ X: 0, Y: 1 } or { X: 1, Y: 0 })) return true;

        bool horizontal = fade.EndPoint.X == 1;
        double length = horizontal ? host.RenderSize.Width : host.RenderSize.Height;
        double start = 0, end = 0, previous = 0;
        bool opaque = false, finished = false;
        foreach (var stop in fade.GradientStops)
        {
            if (stop.HasAnimatedProperties || !double.IsFinite(stop.Offset) || stop.Offset < previous || stop.Offset > 1) return true;
            previous = stop.Offset;
            if (stop.Color.A != 255) { finished |= opaque; continue; }
            if (finished) return true;
            if (!opaque) start = stop.Offset;
            opaque = true;
            end = stop.Offset;
        }
        if (end <= start || length <= 0) return true;
        var placement = Matrix.Identity;
        for (Visual? node = owner; node != host; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node == null) return true;
            AppendPlacement(ref placement, node);
        }
        var area = Rect.Transform(new Rect(label.RenderSize), placement);
        return horizontal ? area.Left < start * length || area.Right > end * length
                          : area.Top < start * length || area.Bottom > end * length;
    }

    // The siblings' bounds found in this dispatcher operation. Every line of a row asks about the same siblings (the island's
    // outline among them, whose bounds WPF works out from its geometry at each asking), and while the island changes its
    // width every line is drawn again each frame: with a song of short lines that was a quarter of the UI thread's time
    // (2026-12-10). The bounds are forgotten as soon as the operation that asked has ended.
    [ThreadStatic] private static Dictionary<Visual, Rect>? _pass;
    [ThreadStatic] private static bool _passPosted;
    private static Dictionary<Visual, Rect> Pass(Visual owner)
    {
        var pass = _pass ??= [];
        if (!_passPosted)
        {
            _passPosted = true;
            owner.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, static () => { _pass?.Clear(); _passPosted = false; });
        }
        return pass;
    }

    // A previous sibling can paint behind this line (album art, a moving capsule, a chart).
    // Only use LCD coverage when the visual path proves there is a plain opaque fill beneath it.
    internal static Color? Behind(Visual owner, Dictionary<Visual, Rect>? siblingBounds = null)
        => Resolve(owner, siblingBounds, false, out _);

    internal static Color? ForLabel(BrowserLabel label, Dictionary<Visual, Rect>? siblingBounds, out TextGlow.Map? glow)
    {
        var ground = Resolve(label, siblingBounds, true, out glow);
        if (ground == null) glow = null;
        return ground;
    }

    // No ground while surface is see-through. When that is a fade under way (a pop-up's root as WPF fades a tooltip or a menu in,
    // a drop-down's list as Soft.Enter brings it in), the text under it is drawn again once it is opaque (BrowserLabel.AwaitOpaque).
    // WPF lays a fading pop-up out with its root at 0 before it starts the fade, so a root at 0 counts as about to fade in.
    private static Color? Fading(UIElement surface)
    {
        if (surface.Opacity < 1 && (DependencyPropertyHelper.GetValueSource(surface, UIElement.OpacityProperty).IsAnimated
            || surface.Opacity == 0 && VisualTreeHelper.GetParent(surface) is null))
            BrowserLabel.AwaitOpaque(surface);
        return null;
    }

    private static Color? Resolve(Visual owner, Dictionary<Visual, Rect>? siblingBounds, bool allowGlow, out TextGlow.Map? glow)
    {
        glow = null;
        if (TextOptions.GetTextRenderingMode(owner) == TextRenderingMode.Grayscale) return null;
        Color? ground = null;
        Visual? baseLayer = null;
        List<(Visual Node, Color Fill)>? layers = null;
        bool seenWindow = false;
        for (Visual? node = owner; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node is Window w)
            {
                seenWindow = true;
                if (w.Opacity < 1 || w.OpacityMask != null || w.Effect != null) return Fading(w);
            }
            if (node is UIElement surface && (surface.Opacity < 1 && !FadesOnGround(surface) || surface.Effect != null || Masked(owner, surface))) return Fading(surface);
            if (node is IslandBorder island && (island.SurfaceOpacity < 1 || island.MaterialOpacity > 0 &&
                (island.Gradient != null || island.Decor != null || island.Pattern != null))) return null;
            if (ground.HasValue) continue;
            if (node is DependencyObject dObj && dObj.GetValue(DeclaredGroundProperty) is Color declared && declared.A == 255)
            {
                ground = declared; baseLayer = node; continue;
            }
            Brush? background = node switch { Border border => border.Background, Panel panel => panel.Background, TextBlock block => block.Background, Window window => window.Background, _ => null };
            if (background == null || background.Opacity == 0 || background is SolidColorBrush { Color.A: 0 }) continue;
            // The island keeps its brush so it can animate between the indicator and
            // panel. Its ordinary opaque resting color is just as definite as a frozen fill.
            if (background is not SolidColorBrush solid || !solid.IsFrozen &&
                (node is not IslandBorder || solid.HasAnimatedProperties)) return null;
            var color = solid.Color;
            color.A = (byte)Math.Round(color.A * solid.Opacity);
            if (color.A < 255) (layers ??= []).Add((node, color));
            else { ground = color; baseLayer = node; }
        }
        if (!seenWindow && Window.GetWindow(owner) is { } windowOwner &&
            (windowOwner.Opacity < 1 || windowOwner.OpacityMask != null || windowOwner.Effect != null)) return Fading(windowOwner);
        if (ground is not { } result) return null;
        siblingBounds ??= Pass(owner);
        // Only inspect sibling artwork when there is an opaque base to composite on.
        // Transparent panels and unknown surfaces need no geometry walk on resize.
        // A drawing inside an element (MonitorStrip keeps one per reading) has no size of its own: its element's room stands for it.
        while (owner is not FrameworkElement && VisualTreeHelper.GetParent(owner) is Visual holder) owner = holder;
        var localBounds = owner is FrameworkElement elementWithSize ? new Rect(elementWithSize.RenderSize) : Rect.Empty;
        var placement = Matrix.Identity;
        // The fills passed on the way up, from the text: those lie over a glow found beside them, the others beneath it.
        int passed = 0, veils = 0;
        for (Visual? node = owner, child = null; node != null; child = node, node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (child != null) AppendPlacement(ref placement, child);
            if (node is Panel && child != null)
            {
                var area = Rect.Transform(localBounds, placement);
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                {
                    var other = (Visual)VisualTreeHelper.GetChild(node, i);
                    if (other == child) break;
                    if (other is UIElement { Visibility: not Visibility.Visible } or UIElement { Opacity: 0 }) continue;
                    // A leaving page in PageStage renders at a higher ZIndex above the arriving page (just like LeavingContent
                    // stood after the pages in ContentCanvas), so it is never behind the arriving page's labels.
                    if (node is PageStage leavingStage && other is UIElement otherEl && leavingStage.IsLeaving(otherEl)) continue;
                    if (FadesOnGround(child) && FadesOnGround(other)) continue;
                    if (area.IsEmpty) return null;
                    // A sibling clipped by Clip or ClipToBounds with no effect cannot paint outside that box: if our area
                    // does not touch it, skip the descendant bounds walk over its visual subtree.
                    if (other is UIElement { Effect: null })
                    {
                        Rect? clipRect = PixelClip.Bounds(other);
                        if (other is FrameworkElement { ClipToBounds: true } clipped)
                        {
                            var renderBox = new Rect(clipped.RenderSize);
                            if (clipRect is { } existing) { existing.Intersect(renderBox); clipRect = existing; }
                            else clipRect = renderBox;
                        }
                        if (clipRect is { } box)
                        {
                            if (box.IsEmpty) continue;
                            var siblingMatrix = Matrix.Identity;
                            AppendPlacement(ref siblingMatrix, other);
                            if (!Overlaps(area, Rect.Transform(box, siblingMatrix))) continue;
                        }
                    }
                    var bounds = Bounds(other, siblingBounds);
                    if (bounds.IsEmpty) continue;
                    if (other is UIElement { Effect: not null })
                        bounds = PixelClip.ToAncestor(other, node).TransformBounds(bounds);
                    else
                    {
                        var sibling = Matrix.Identity;
                        AppendPlacement(ref sibling, other);
                        bounds = Rect.Transform(bounds, sibling);
                    }
                    if (!Overlaps(area, bounds)) continue;
                    // Words beside or above these: their ink can reach a fraction of a pixel into this box (a letter that leans
                    // past its own box, a width rounded to whole pixels). That is not something drawn behind the text.
                    if (other is BrowserLabel && bounds.Width > 1 && bounds.Height > 1 && !Overlaps(area, Rect.Inflate(bounds, -.5, -.5))) continue;
                    // Only a single known glow over a solid surface, beside the text or inside the page the header stands over.
                    // A second glow, translucent windows and unrelated artwork stay grayscale.
                    bool seek = allowGlow && glow == null;
                    if (seek && other is TextGlow light && light.ForLabel(bounds, placement) is { } map) glow = map;
                    else if (!GridClear(other, area, placement, seek ? GlowDepth : 2, siblingBounds, seek, ref glow)) return null;
                    if (seek && glow != null) veils = passed;
                }
            }
            if (layers != null && passed < layers.Count && layers[passed].Node == node) passed++;
            if (node == baseLayer) break;
        }
        if (layers == null) return ground;
        if (glow != null && veils > 0)
        {
            var veil = default(TextGlow.Veil);
            for (int i = 0; i < veils; i++) veil = veil.Beneath(layers[i].Fill);
            glow = glow with { Veil = veil };
        }
        for (int i = layers.Count - 1; i >= veils; i--)
        {
            var over = layers[i].Fill;
            byte Mix(byte front, byte back) => (byte)((front * over.A + back * (255 - over.A) + 127) / 255);
            result = Color.FromRgb(Mix(over.R, result.R), Mix(over.G, result.G), Mix(over.B, result.B));
        }
        return result;
    }
}
