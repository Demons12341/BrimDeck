using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BrimDeck;

// A rectangular clip that costs nothing to draw. The panel's window is transparent, and in a transparent window WPF's software
// renderer cannot clip in place (CSwRenderTargetSurface::BeginLayerInternal refuses a target with alpha): for every element
// with a clip it makes a surface the size of the clipped part, draws the element into that, and then copies the surface onto
// the window through the clip, on every frame in which the part is drawn again (CDrawingContext::PushLayer). A panel with
// eight clips and fades inside one another drew its area eight times over on each frame of a page change.
// The one clip applied in place is the rectangle WPF keeps for scrolled content (Visual.VisualScrollableAreaClip): whole device
// pixels, given in the coordinates of the element's parent, and used for the element's bounds and hit testing as a clip is. In
// a transparent window WPF never blits by it, but it still floors the visual's position in device pixels. Only hand over
// a plain rectangle when the whole path to the window keeps the element on whole pixels.
internal static class PixelClip
{
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_VisualScrollableAreaClip")]
    private static extern void Set(Visual visual, Rect? clip);
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_VisualScrollableAreaClip")]
    private static extern Rect? Get(Visual visual);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_VisualOffset")]
    private static extern void SetOffset(Visual visual, Vector offset);

    public static readonly DependencyProperty WholeProperty = DependencyProperty.RegisterAttached("Whole", typeof(bool),
        typeof(PixelClip), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits,
            (sender, _) => { if (sender is FrameworkElement element) Revisit(element); }));

    public static void SetWhole(FrameworkElement element, bool value)
    {
        element.SetValue(WholeProperty, value);
        if (value) Transformed(element);
    }
    public static bool GetWhole(FrameworkElement element) => (bool)element.GetValue(WholeProperty);

    private static bool _registered;
    public static void Register()
    {
        if (_registered) return;
        UIElement.RenderTransformProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata((sender, change) =>
            {
                var element = (FrameworkElement)sender;
                Transformed(element);
                // A translation assigned before attachment may have been measured at another monitor's DPI.
                if (!ReferenceEquals(change.OldValue, change.NewValue) && !element.IsLoaded &&
                    element.RenderTransform is { Value: { OffsetX: not 0 } or { OffsetY: not 0 } })
                {
                    element.Loaded -= Attached;
                    element.Loaded += Attached;
                }
            }));
        // A popup can inherit from its placement target across the boundary of its own window.
        WholeProperty.OverrideMetadata(typeof(Popup), new FrameworkPropertyMetadata(false, null, (_, _) => false));
        _registered = true;
    }

    private static void Attached(object sender, RoutedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        element.Loaded -= Attached;
        Transformed(element);
    }

    public static void Enable(Window window)
    {
        if (!window.AllowsTransparency) return;
        SetWhole(window, true);
        window.DpiChanged += (_, change) =>
        {
            if (ReferenceEquals(change.OriginalSource, window)) CheckDpi(window);
        };
    }

    // A stationary translation can become fractional on another display without a transform change.
    private static void CheckDpi(Visual visual)
    {
        if (visual is FrameworkElement element && (element.RenderTransform is { Value.IsIdentity: false } ||
            element.LayoutTransform is { Value.IsIdentity: false })) Transformed(element);
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
            if (VisualTreeHelper.GetChild(visual, i) is Visual child) CheckDpi(child);
    }

    private static void Revisit(FrameworkElement element)
    {
        if (Get(element) != null || VisualTreeHelper.GetClip(element) != null) element.InvalidateArrange();
    }

    private static bool Whole(double pixels) => Math.Abs(pixels - Math.Round(pixels)) <= 1d / 128;

    // Without an allowance even a translation just short of a pixel can be floored to the previous one.
    private static bool Translation(double value, double scale) =>
        double.IsPow2(scale) ? value * scale == Math.Round(value * scale) : Whole(value * scale);

    private static bool Whole(Matrix m, DpiScale dpi) =>
        m.M11 == 1 && m.M22 == 1 && m.M12 == 0 && m.M21 == 0 &&
        Translation(m.OffsetX, dpi.DpiScaleX) && Translation(m.OffsetY, dpi.DpiScaleY);

    // A private box distinguishes our local false from an explicit opt-out. The same transform can report
    // changes every frame. Only a change between the two kinds of placement needs to reach the children.
    private static readonly object Blocked = false;
    private static readonly object BlockedRoot = false;

    private static void Transformed(FrameworkElement element)
    {
        var dpi = VisualTreeHelper.GetDpi(element);
        bool blocked = element.RenderTransform is { } render && !Whole(render.Value, dpi) ||
            element.LayoutTransform is { } layout && !Whole(layout.Value, dpi);
        if (element.TemplatedParent is FrameworkElement owner)
        {
            if (blocked) Parts.GetValue(owner, static control => new TemplateParts(control)).Add(element);
            else if (Parts.TryGetValue(owner, out var parts)) parts.Remove(element);
        }
        var local = element.ReadLocalValue(WholeProperty);
        if (blocked || Parts.TryGetValue(element, out _))
        {
            if (local == DependencyProperty.UnsetValue) element.SetValue(WholeProperty, Blocked);
            else if (local is true) element.SetValue(WholeProperty, BlockedRoot);
        }
        else if (ReferenceEquals(local, Blocked)) element.ClearValue(WholeProperty);
        else if (ReferenceEquals(local, BlockedRoot)) element.SetValue(WholeProperty, true);
        // A pixel rectangle follows even a whole translation. Whole's callback handles taking it back.
        if (Get(element) != null) element.InvalidateArrange();
    }

    // Logical content inherits from the control, skipping the template parts above it in the visual tree.
    private static readonly ConditionalWeakTable<FrameworkElement, TemplateParts> Parts = new();
    private sealed class TemplateParts(FrameworkElement owner)
    {
        private readonly HashSet<FrameworkElement> _moving = [];

        public void Add(FrameworkElement part)
        {
            if (!_moving.Add(part)) return;
            part.Unloaded += Unloaded;
            if (_moving.Count != 1) return;
            owner.LayoutUpdated += CheckTemplate;
            Transformed(owner);
        }

        public void Remove(FrameworkElement part)
        {
            if (!_moving.Remove(part)) return;
            part.Unloaded -= Unloaded;
            if (_moving.Count != 0) return;
            owner.LayoutUpdated -= CheckTemplate;
            Parts.Remove(owner);
            Transformed(owner);
        }

        private void Unloaded(object sender, RoutedEventArgs args)
        {
            var part = (FrameworkElement)sender;
            Remove(part);
            part.Loaded -= Attached;
            part.Loaded += Attached;
        }

        // A template can be replaced before the control was ever loaded.
        private void CheckTemplate(object? sender, EventArgs args)
        {
            foreach (var part in _moving)
                if (part.TemplatedParent != owner) Remove(part);
        }
    }

    public static void SetLayout(FrameworkElement element, Transform transform)
    {
        element.LayoutTransform = transform;
        Transformed(element);
    }

    // Every clip is left to WPF as before: what the checks compare the pixel clips against.
    internal static bool Off = false;

    // ScrollContentPresenter is sealed. Keep the template part and its scrolling logic intact and take the
    // layout clip after arrange. Scrolling can arrange the presenter without arranging its parent.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_VisualClip")]
    private static extern void SetGeometry(Visual visual, Geometry? clip);

    private static readonly ConditionalWeakTable<ScrollContentPresenter, EventHandler> Viewports = new();
    public static readonly DependencyProperty ViewportProperty = DependencyProperty.RegisterAttached("Viewport", typeof(bool),
        typeof(PixelClip), new PropertyMetadata(false, (sender, e) =>
        {
            var presenter = (ScrollContentPresenter)sender;
            if ((bool)e.NewValue)
            {
                EventHandler update = (_, _) => UpdateViewport(presenter);
                Viewports.Add(presenter, update);
                presenter.LayoutUpdated += update;
            }
            else if (Viewports.Remove(presenter, out var update))
            {
                presenter.LayoutUpdated -= update;
                Clear(presenter);
                presenter.InvalidateArrange();
            }
        }));

    private static void UpdateViewport(ScrollContentPresenter presenter)
    {
        if (!presenter.IsArrangeValid) return;
        var clip = VisualTreeHelper.GetClip(presenter);
        // A fresh arrange supplies the rectangle again. Most layout passes concern other elements.
        if (clip is null) return;
        if (presenter.Clip is not null)
        {
            Clear(presenter);
            return;
        }
        if (Take(presenter, clip) is null) SetGeometry(presenter, null);
    }

    public static void SetViewport(ScrollContentPresenter presenter, bool value) => presenter.SetValue(ViewportProperty, value);
    public static bool GetViewport(ScrollContentPresenter presenter) => (bool)presenter.GetValue(ViewportProperty);

    // A changing rectangle (a reveal, for instance) belongs to layout too. Setting UIElement.Clip would make WPF
    // apply it a second time after GetLayoutClip. AffectsArrange follows changes to the geometry as well as replacements.
    private static readonly DependencyProperty WindowProperty = DependencyProperty.RegisterAttached("Window", typeof(RectangleGeometry),
        typeof(PixelClip), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsArrange));

    public static void SetWindow(FrameworkElement element, RectangleGeometry? rectangle) => element.SetValue(WindowProperty, rectangle);
    public static RectangleGeometry? GetWindow(UIElement element) => (RectangleGeometry?)element.GetValue(WindowProperty);

    private sealed class Place
    {
        public Rect Local;
        public Vector Layout, Nudged;
    }
    private static readonly ConditionalWeakTable<Visual, Place> Places = new();

    // Layout and text placement must not see the allowance made for the compositor.
    public static Rect? Local(Visual visual) => Get(visual) != null && Places.TryGetValue(visual, out var place) ? place.Local : null;

    public static Vector Offset(Visual visual)
    {
        var offset = VisualTreeHelper.GetOffset(visual);
        return Get(visual) != null && Places.TryGetValue(visual, out var place) && offset == place.Nudged ? place.Layout : offset;
    }

    // Read the pointer once in window coordinates. Subtracting the allowances there also works
    // when the element under the pointer has its own scale or rotation.
    public static Point Position(UIElement target)
    {
        var root = InputRoot(target);
        return FromAncestor(target, root, Mouse.GetPosition(root));
    }

    public static Point Position(MouseEventArgs mouse, UIElement target)
    {
        var root = InputRoot(target);
        return FromAncestor(target, root, mouse.GetPosition(root));
    }

    public static Point Position(DragEventArgs drag, UIElement target)
    {
        var root = InputRoot(target);
        return FromAncestor(target, root, drag.GetPosition(root));
    }

    private static UIElement InputRoot(UIElement target)
    {
        var dpi = VisualTreeHelper.GetDpi(target);
        if (double.IsPow2(dpi.DpiScaleX) && double.IsPow2(dpi.DpiScaleY)) return target;
        return PresentationSource.FromVisual(target)?.RootVisual as UIElement ?? target;
    }

    public static Point FromAncestor(Visual target, Visual ancestor, Point point) =>
        target == ancestor ? point : ToAncestor(target, ancestor).Inverse?.Transform(point) ?? default;

    // TransformToAncestor includes the allowance in every clipped offset. Those offsets are all
    // above any scaling or rotation, so their corrections add directly in the ancestor's coordinates.
    public static GeneralTransform ToAncestor(Visual visual, Visual ancestor)
    {
        var transform = visual.TransformToAncestor(ancestor);
        Vector correction = default;
        for (Visual? node = visual; node != null && node != ancestor; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (Get(node) != null && Places.TryGetValue(node, out var place) && VisualTreeHelper.GetOffset(node) == place.Nudged)
                correction += place.Layout - place.Nudged;
        }
        if (correction == default) return transform;
        if (transform is Transform affine)
        {
            var matrix = affine.Value;
            matrix.Translate(correction.X, correction.Y);
            return new MatrixTransform(matrix);
        }
        return new GeneralTransformGroup { Children = { transform, new TranslateTransform(correction.X, correction.Y) } };
    }

    private static void Clear(Visual visual)
    {
        if (Get(visual) == null) return;
        Set(visual, null);
        // ArrangeCore normally restored the offset already. A viewport can give up its clip outside arrange.
        if (Places.TryGetValue(visual, out var place) && VisualTreeHelper.GetOffset(visual) == place.Nudged)
            SetOffset(visual, place.Layout);
    }

    public static Rect? Bounds(Visual visual)
    {
        var bounds = VisualTreeHelper.GetClip(visual)?.Bounds;
        if (Local(visual) is not { } rect) return bounds;
        return bounds is { } box ? Rect.Intersect(rect, box) : rect;
    }

    private static bool Plain(Geometry? clip) => clip is RectangleGeometry { RadiusX: 0, RadiusY: 0, Transform: null or { Value.IsIdentity: true } };

    // Called from GetLayoutClip with the clip the layout asks for. Returns what is left for WPF to apply: nothing when the
    // rectangle was taken over.
    public static Geometry? Take(FrameworkElement element, Geometry? clip)
    {
        if (GetWindow(element) is { } window)
        {
            if (clip is null) clip = window;
            else if (Plain(clip) && Plain(window))
                clip = new RectangleGeometry(Rect.Intersect(((RectangleGeometry)clip).Rect, window.Rect));
            else clip = new CombinedGeometry(GeometryCombineMode.Intersect, clip, window);
        }
        if (!Off && clip is RectangleGeometry box && Plain(box) && !box.Rect.IsEmpty &&
            element.UseLayoutRounding && GetWhole(element) && Window.GetWindow(element) is not { AllowsTransparency: false })
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            var transform = VisualTreeHelper.GetTransform(element)?.Value ?? Matrix.Identity;
            var offset = VisualTreeHelper.GetOffset(element);
            double x = offset.X * dpi.DpiScaleX, y = offset.Y * dpi.DpiScaleY;
            if (Whole(transform, dpi) && Whole(x) && Whole(y))
            {
                // WPF floors the world offset and rounds the clip inwards, both in single precision.
                // Leave room for roundoff on either side of every intended pixel boundary.
                // Powers of two and their inverses are exact. Even 300% needs the allowance.
                static double Pad(double scale) => double.IsPow2(scale) ? 0 : 1d / 64 / scale;
                var pad = new Vector(Pad(dpi.DpiScaleX), Pad(dpi.DpiScaleY));
                var place = Places.GetOrCreateValue(element);
                place.Local = box.Rect;
                place.Layout = new Vector(Math.Round(x) / dpi.DpiScaleX, Math.Round(y) / dpi.DpiScaleY);
                place.Nudged = place.Layout + pad;
                var rect = place.Local;
                rect.Offset(place.Layout + new Vector(transform.OffsetX, transform.OffsetY));
                rect.Inflate(pad.X, pad.Y);
                SetOffset(element, place.Nudged);
                Set(element, rect);
                return null;
            }
        }
        Clear(element);
        return clip;
    }

    public static void Changed(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (e.Property == FrameworkElement.LayoutTransformProperty) Transformed((FrameworkElement)element);
    }
}

internal sealed class ClipImage : Image
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

internal sealed class ClipDockPanel : DockPanel
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

internal sealed class ClipScrollViewer : ScrollViewer
{
    public ClipScrollViewer() => SetResourceReference(StyleProperty, typeof(ScrollViewer));

    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

internal class ClipGrid : Grid
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

internal class ClipCanvas : Canvas
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

internal class ClipStack : StackPanel
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}

internal class ClipBorder : Border
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }
}
