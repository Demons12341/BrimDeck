using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace BrimDeck;

// TextBlock measures, wraps and arranges the inlines, inline controls and hit-test positions.
// Replace its retained text drawing after layout, including WPF's synthetic ellipsis.
public sealed class BrowserLabel : TextBlock
{
    // In Smooth mode while active, hidden labels keep their retained text bitmaps across collapse/re-expand
    // so re-expanding a panel needs zero re-rasterization. Released on Unloaded or Smooth deep idle release.
    internal static bool KeepDrawingsWhenHidden { get; set; }

    internal bool Silent { get; set; }
    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => Silent ? null! : base.OnCreateAutomationPeer();

    private bool _painted;
    private bool _dirty = true;
    private bool _subscribed;
    private bool _queued;
    private bool _deferred;
    private bool _suppressed;
    private DrawingGroup? _lastDrawing;
    private SettledLayout? _layout;
    private PixelGrid _grid;
    private Color? _ground;
    private TextGlow.Map? _glow;
    // The DirectWrite bitmap includes transparent padding. Keep the original
    // drawing bounds for sibling checks, including any inline decorations.
    private Rect _textBounds;
    // Drawn for a known opaque ground (ClearType) rather than in grayscale (PopupFadeChecks).
    internal bool OnGround => _painted && _ground != null;
    // The glow these words were drawn for, where it lay then (TextPlacementChecks).
    internal TextGlow.Map? OverGlow => _painted ? _glow : null;
    internal bool IsPainted => _painted;
    internal bool IsRevealing => _lastDrawing is { HasAnimatedProperties: true };
    internal Rect? TextBounds
    {
        get
        {
            if (!_painted || VisualTreeHelper.GetChildrenCount(this) != 0) return null;
            // A queued layout can leave our bitmap on screen until a later paint slice.
            // Ignore its transparent padding, but never reuse its ink bounds for new WPF text.
            if (!_dirty || VisualTreeHelper.GetDrawing(this) is { Children.Count: 1 } drawing &&
                drawing.Children[0] == _lastDrawing) return _textBounds;
            return null;
        }
    }

    private ScrollContentPresenter? _viewport;
    private ScrollViewer? _scroller;
    private UIElement? _clipHost;
    private bool _checkedViewport;

    private sealed class ScrolledLabels
    {
        internal readonly HashSet<BrowserLabel> Labels = [];

        internal ScrolledLabels(ScrollViewer scroll)
        {
            bool masked = scroll.OpacityMask != null;
            scroll.ScrollChanged += (sender, e) =>
            {
                if (e.OriginalSource != sender) return;
                bool checkEdges = masked || scroll.OpacityMask != null;
                masked = scroll.OpacityMask != null;
                if (!checkEdges && e.HorizontalChange == 0 && e.VerticalChange == 0 &&
                    e.ViewportWidthChange <= 0 && e.ViewportHeightChange <= 0) return;
                foreach (var label in Labels)
                    if ((label._dirty || checkEdges) && !label._subscribed && label.IsVisible) label.Refresh(scrolling: true);
            };
        }
    }

    private static readonly ConditionalWeakTable<ScrollViewer, ScrolledLabels> Scrollers = new();

    private void TrackViewport(bool listen)
    {
        _checkedViewport = true;
        for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (_clipHost == null && node != this && node is UIElement clipped && ClipHosts.TryGetValue(clipped, out _))
                _clipHost = clipped;
            if (node is ScrollContentPresenter presenter) _viewport ??= presenter;
            if (node is not ScrollViewer scroll || _viewport == null) continue;
            _scroller = scroll;
            if (listen) Scrollers.GetValue(scroll, static item => new ScrolledLabels(item)).Labels.Add(this);
            break;
        }
    }

    // TextBlock seals OnRender. This is the same retained drawing context UIElement opens
    // for OnRender in .NET 10 WPF. Closing the context replaces only this visual's content.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "RenderOpen")]
    private static extern DrawingContext OpenDrawing(UIElement element);

    // Recheck ancestor-only movement and background changes once layout has rested.
    // Unchanged labels need no work while a sibling is being resized or scrolled.
    private sealed class SettledLayout
    {
        private readonly UIElement _listener = new();
        private readonly DispatcherTimer _timer = new(DispatcherPriority.Background);
        private long _changed;
        private long _layoutStamp;
        private long _boundsStamp;
        private int _refreshing;
        private bool _batchPosted;
        private bool _inPaint;
        internal readonly HashSet<BrowserLabel> Labels = [];
        // Preserves WPF Arrange document order so earlier siblings paint before later siblings ask for their bounds,
        // preventing repeated sibling-bounds cache evictions.
        private List<BrowserLabel> _pending = [], _painting = [];
        private int _paintIndex;
        private readonly Dictionary<Visual, Rect> _bounds = [];
        private const double FirstSliceMs = 3.0;
        private const double FollowSliceMs = 3.0;

        internal string? PendingWork => _timer.IsEnabled || _inPaint || _refreshing > 0 ||
            _pending.Count > 0 || _paintIndex < _painting.Count || _batchPosted
            ? $"pending={_pending.Count}, remaining={_painting.Count - _paintIndex}, refreshing={_refreshing}, " +
              $"painting={_inPaint}, batchPosted={_batchPosted}, timer={_timer.IsEnabled}"
            : null;

        internal void Queue(BrowserLabel label)
        {
            if (label._queued) return;
            label._queued = true;
            _pending.Add(label);
        }
        internal void Forget(BrowserLabel label) { }

        internal void ScheduleSlice()
        {
            if (_batchPosted || (_pending.Count == 0 && _paintIndex >= _painting.Count)) return;
            _batchPosted = true;
            _listener.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _batchPosted = false;
                if (_pending.Count > 0) MergePending();
                PaintSlice(budgetMs: FollowSliceMs);
            });
        }

        private void MergePending()
        {
            if (_paintIndex >= _painting.Count)
            {
                _painting.Clear();
                (_pending, _painting) = (_painting, _pending);
                _paintIndex = 0;
            }
            else if (_pending.Count > 0)
            {
                _painting.AddRange(_pending);
                _pending.Clear();
            }
            PrioritizeRemaining();
        }

        // Paint visible, in-viewport labels first in top-to-bottom order (breaking ties by Arrange order so earlier siblings
        // still populate the bounds cache first). Off-viewport labels are skipped cheaply without consuming slice budget and
        // have any pending native TextBlock drawing cleared so WPF glyphs never appear.
        private void PrioritizeRemaining()
        {
            int count = _painting.Count - _paintIndex;
            if (count <= 1) return;
            var entries = new List<(BrowserLabel Label, double Y, int Order)>(count);
            for (int i = _paintIndex; i < _painting.Count; i++)
            {
                var label = _painting[i];
                if (label._layout != this || !label._subscribed || !label.IsVisible ||
                    label.RenderSize.Width <= 0 || label.RenderSize.Height <= 0)
                {
                    label._queued = false;
                    label._subscribed = false;
                    continue;
                }
                if (label.ViewportOrder(out bool outside, out double y))
                {
                    if (outside)
                    {
                        label.SuppressNativeOffViewport();
                        label._queued = false;
                        label._subscribed = false;
                        continue;
                    }
                    entries.Add((label, y, i));
                }
                else
                {
                    entries.Add((label, y, i));
                }
            }
            entries.Sort(static (a, b) =>
            {
                int cmp = a.Y.CompareTo(b.Y);
                return cmp != 0 ? cmp : a.Order.CompareTo(b.Order);
            });
            _painting.RemoveRange(_paintIndex, count);
            for (int i = 0; i < entries.Count; i++) _painting.Add(entries[i].Label);
        }

        internal SettledLayout()
        {
            _timer.Interval = TimeSpan.FromMilliseconds(120);
            _listener.LayoutUpdated += (_, _) =>
            {
                _changed = Environment.TickCount64;
                _layoutStamp++;
                _bounds.Clear();
                if (Labels.Count != 0 && !_timer.IsEnabled) _timer.Start();
                if (_inPaint || (_pending.Count == 0 && _paintIndex >= _painting.Count)) return;
                MergePending();
                PaintSlice(budgetMs: FirstSliceMs);
            };
            _timer.Tick += (_, _) =>
            {
                if (_refreshing != 0 || Environment.TickCount64 - _changed < 100) return;
                if (_pending.Count > 0 || _paintIndex < _painting.Count)
                {
                    ScheduleSlice();
                    return;
                }
                _timer.Stop();
                _refreshing++;
                _bounds.Clear();
                _boundsStamp = _layoutStamp;
                RefreshSettled(Labels.ToArray(), 0);
            };
        }

        private void PaintSlice(double budgetMs)
        {
            if (_inPaint) return;
            _inPaint = true;
            try
            {
                if (_boundsStamp != _layoutStamp) { _bounds.Clear(); _boundsStamp = _layoutStamp; }
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                while (_paintIndex < _painting.Count)
                {
                    var label = _painting[_paintIndex++];
                    label._queued = false;
                    if (label._layout != this || !label._subscribed) continue;
                    label._subscribed = false;
                    if (label.IsVisible) label.Refresh(_bounds, fadeIn: label._deferred);
                    if (_paintIndex < _painting.Count && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= budgetMs)
                    {
                        // Suppress WPF's native TextBlock.OnRender on every deferred label before this frame renders:
                        // keep existing DirectWrite bitmaps and defer new labels unless replacing visible text during resize.
                        for (int i = _paintIndex; i < _painting.Count; i++)
                            _painting[i].SuppressNativeWhileDeferred();
                        if (!_batchPosted)
                        {
                            _batchPosted = true;
                            _listener.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
                            {
                                _batchPosted = false;
                                if (_pending.Count > 0) MergePending();
                                PaintSlice(budgetMs: FollowSliceMs);
                            });
                        }
                        return;
                    }
                }
                _painting.Clear();
                _paintIndex = 0;
                if (_pending.Count > 0) ScheduleSlice();
                else if (_refreshing == 0) _bounds.Clear();
            }
            finally { _inPaint = false; }
        }

        // Every painted label under root is looked at again as at rest (a glow behind them changed its color).
        internal void Resettle(Visual root)
        {
            var pending = Labels.Where(label => label._painted && label.IsVisible && root.IsAncestorOf(label)).ToArray();
            if (pending.Length == 0) return;
            _refreshing++;
            _bounds.Clear();
            _boundsStamp = _layoutStamp;
            RefreshSettled(pending, 0);
        }

        internal void AfterFade(Visual root)
        {
            var pending = Labels.Where(label => label._painted && label._ground == null && label.IsVisible &&
                root.IsAncestorOf(label)).ToArray();
            if (pending.Length == 0) return;
            _refreshing++;
            _bounds.Clear();
            _boundsStamp = _layoutStamp;
            RefreshSettled(pending, 0);
        }

        // A settings window and the panels on several monitors share this dispatcher.
        // Give pointer and render messages a turn between batches of settled labels.
        private void RefreshSettled(BrowserLabel[] labels, int index)
        {
            if (_boundsStamp != _layoutStamp) { _bounds.Clear(); _boundsStamp = _layoutStamp; }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            while (index < labels.Length)
            {
                var label = labels[index++];
                if (label.IsLoaded && label.IsVisible) label.Refresh(_bounds, settled: true);
                if (index < labels.Length && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2)
                {
                    _listener.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => RefreshSettled(labels, index));
                    return;
                }
            }
            if (--_refreshing <= 0) { _refreshing = 0; _bounds.Clear(); }
        }
    }

    private static readonly ConditionalWeakTable<Dispatcher, SettledLayout> Layouts = new();

    // TextBlock seals OnPropertyChanged. Revisit the clip when the layout transform changes.
    static BrowserLabel()
    {
        LayoutTransformProperty.OverrideMetadata(typeof(BrowserLabel), new FrameworkPropertyMetadata(PixelClip.Changed));
    }

    public BrowserLabel()
    {
        SetResourceReference(StyleProperty, typeof(TextBlock));
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                if (!_painted || _dirty)
                {
                    if (!_painted) using (OpenDrawing(this)) { }
                    WatchArrange();
                    if (IsArrangeValid) _layout?.ScheduleSlice();
                }
            }
            else if (!KeepDrawingsWhenHidden) ReleaseDrawing();
        };
        Loaded += (_, _) =>
        {
            StopWatching();
            _layout = Layouts.GetValue(Dispatcher, static _ => new SettledLayout());
            _layout.Labels.Add(this);
            TrackViewport(listen: true);
            WatchArrange();
            if (IsArrangeValid) _layout.ScheduleSlice();
        };
        Unloaded += (_, _) =>
        {
            _layout?.Labels.Remove(this);
            StopWatching();
            _layout = null;
            if (_scroller != null && Scrollers.TryGetValue(_scroller, out var tracked)) tracked.Labels.Remove(this);
            _viewport = null;
            _scroller = null;
            _clipHost = null;
            _checkedViewport = false;
            ReleaseDrawing();
        };
    }

    internal static string? PendingTextWork(Dispatcher dispatcher)
        => Layouts.TryGetValue(dispatcher, out var layout) ? layout.PendingWork : null;

    internal static void ReleaseHiddenDrawings(Dispatcher dispatcher)
    {
        if (!Layouts.TryGetValue(dispatcher, out var layout)) return;
        foreach (var label in layout.Labels)
            if (!label.IsVisible) label.ReleaseDrawing();
    }

    // Hosts whose rectangular clip shows a window over a long moving strip (the weather timelines). Labels under one are painted
    // only once inside or near the window; whatever moves the strip calls RefreshClipped. Other clips (a filter bar narrowed to
    // fit, an animated reveal) are not hosts: their labels are painted whatever the clip, as nothing repaints them when it widens.
    private static readonly ConditionalWeakTable<UIElement, object> ClipHosts = new();
    internal static void SkipClipped(UIElement host) => ClipHosts.AddOrUpdate(host, host);

    // The strip under container is about to move by `travel` DIPs horizontally (0 once it has settled): paint the labels that
    // are in the window now, will be at the end, or pass through it on the way.
    private static double _travel;
    internal static void RefreshClipped(Visual container, double travel = 0)
    {
        if (!Layouts.TryGetValue(container.Dispatcher, out var layout)) return;
        _travel = travel;
        try
        {
            foreach (var label in layout.Labels)
                if (label._dirty && !label._subscribed && label.IsVisible && container.IsAncestorOf(label))
                    label.Refresh();
        }
        finally { _travel = 0; }
    }

    internal static void PrewarmLabels(Dispatcher dispatcher, Visual root, Action? completed = null)
    {
        if (!Layouts.TryGetValue(dispatcher, out var layout)) { completed?.Invoke(); return; }
        var candidates = new List<BrowserLabel>();
        foreach (var label in layout.Labels)
        {
            if (!label.IsLoaded || label._painted && !label._dirty) continue;
            if (label.Visibility != Visibility.Visible || label.RenderSize.Width <= 0 || label.RenderSize.Height <= 0) continue;
            if (root.IsAncestorOf(label)) candidates.Add(label);
        }
        if (candidates.Count == 0) { completed?.Invoke(); return; }
        var bounds = new Dictionary<Visual, Rect>();
        int index = 0;
        void Step()
        {
            if (!KeepDrawingsWhenHidden) { completed?.Invoke(); return; }
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                while (index < candidates.Count)
                {
                    var label = candidates[index++];
                    if (label.IsLoaded && (!label._painted || label._dirty) && label.RenderSize.Width > 0 && label.RenderSize.Height > 0)
                        label.Refresh(bounds);
                    if (index < candidates.Count && System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds >= 2)
                    {
                        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Step);
                        return;
                    }
                }
                completed?.Invoke();
            }
            finally { bounds.Clear(); }
        }
        dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, Step);
    }

    private void ReleaseDrawing()
    {
        if (!_painted && _lastDrawing is null) return;
        _lastDrawing?.BeginAnimation(DrawingGroup.OpacityProperty, null);
        _lastDrawing = null;
        using (OpenDrawing(this)) { }
        _painted = false;
        _deferred = false;
        _suppressed = false;
        _grid = default;
        _dirty = true;
    }

    private void SuppressNativeWhileDeferred()
    {
        if (!IsVisible) return;
        if (!_painted)
        {
            // Size changes replace visible rows faster than a reveal can finish. Give a new
            // row its DirectWrite drawing now, without walking the background of every sibling.
            // The normal slice can refine it for ClearType without first blanking the row.
            if (Window.GetWindow(this) is MainWindow { ResizingPage: true })
            {
                Refresh(resizePreview: true);
                if (_painted) return;
            }
            _deferred = true;
            using (OpenDrawing(this)) { }
        }
        else if (_lastDrawing is not null)
        {
            _suppressed = true;
            using var dc = OpenDrawing(this);
            dc.DrawDrawing(_lastDrawing);
        }
    }

    private void SuppressNativeOffViewport()
    {
        if (!_painted) using (OpenDrawing(this)) { }
        else if (_lastDrawing is not null)
        {
            _suppressed = true;
            using var dc = OpenDrawing(this);
            dc.DrawDrawing(_lastDrawing);
        }
    }

    protected override Geometry? GetLayoutClip(Size slot)
    {
        // WPF rebuilds a TextBlock's native drawing during arrange, including after an
        // inline brush or its text changes without changing the element's size.
        WatchArrange();
        return PixelClip.Take(this, base.GetLayoutClip(slot));
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _grid = default;
        _dirty = true;
        InvalidateVisual();
    }

    private void WatchArrange()
    {
        _dirty = true;
        if (_subscribed) return;
        _subscribed = true;
        _layout ??= Layouts.GetValue(Dispatcher, static _ => new SettledLayout());
        _layout.Queue(this);
    }

    private void StopWatching()
    {
        if (!_subscribed) return;
        if (_layout != null) _layout.Forget(this);
        _subscribed = false;
    }

    private static bool HasGlyphs(Drawing drawing) => drawing is GlyphRunDrawing ||
        drawing is DrawingGroup group && group.Children.Any(HasGlyphs);

    private static bool HasBitmap(Drawing drawing) => drawing is ImageDrawing ||
        drawing is DrawingGroup group && group.Children.Any(HasBitmap);

    // Batch a whole page's arrival like a settled layout, so a long list
    // does not hold up the next interaction on the last frame of a fade.
    internal static void Resettle(Visual root)
    {
        if (Layouts.TryGetValue(root.Dispatcher, out var layout)) layout.Resettle(root);
    }

    internal static void RefreshAfterFade(Visual root)
    {
        if (Layouts.TryGetValue(root.Dispatcher, out var layout)) layout.AfterFade(root);
    }

    // Text painted while something above it fades in has no known ground and is drawn in grayscale (TextSurface.Fading). Nothing
    // else drew it again once the fade was over, so tooltips, menus and drop-down lists kept grayscale text over their opaque
    // surface and looked blurred (2026-12-18). Each such surface is looked at on every frame until it is opaque and stays so, then
    // its text is drawn again. One still see-through after a second (a pulse, a fade that stops half way, one fading out) is let go,
    // so no frame is asked for longer than a fade takes.
    private sealed class Fade(UIElement surface)
    {
        public readonly WeakReference<UIElement> Surface = new(surface);
        public readonly long Since = Environment.TickCount64;
        public int Opaque;
    }
    private static readonly List<Fade> Fades = [];

    internal static void AwaitOpaque(UIElement surface)
    {
        foreach (var fade in Fades) if (fade.Surface.TryGetTarget(out var watched) && watched == surface) return;
        Fades.Add(new Fade(surface));
        if (Fades.Count == 1) CompositionTarget.Rendering += WatchFades;
    }

    private static void WatchFades(object? sender, EventArgs e)
    {
        for (int i = Fades.Count - 1; i >= 0; i--)
        {
            var fade = Fades[i];
            if (!fade.Surface.TryGetTarget(out var surface) || !surface.IsVisible || Environment.TickCount64 - fade.Since > 1000) { Fades.RemoveAt(i); continue; }
            if (surface.Opacity < 1) { fade.Opaque = 0; continue; }
            // Opaque at its end: an animation that holds its last value (WPF's pop-up fade) is still running there, so it counts as
            // over once a second frame finds it opaque.
            if (DependencyPropertyHelper.GetValueSource(surface, UIElement.OpacityProperty).IsAnimated && ++fade.Opaque < 2) continue;
            Fades.RemoveAt(i);
            RefreshAfterFade(surface);
            InvalidateRasterText(surface);
        }
        if (Fades.Count == 0) CompositionTarget.Rendering -= WatchFades;
    }

    // DirectWrite custom-drawn elements (MonitorDraw.On) paint in grayscale while an ancestor fades; repaint them once it settles at 1.
    internal static void InvalidateRasterText(Visual root)
    {
        if (root is UIElement { IsVisible: false }) return;
        if (root is RasterTextElement raster) { raster.InvalidateVisual(); return; }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (VisualTreeHelper.GetChild(root, i) is Visual child) InvalidateRasterText(child);
    }

    // A small control changed only its backdrop. Recheck its own labels without
    // waiting for the dispatcher's settled-layout pass or repainting other rows.
    internal static void RefreshBackground(Visual root)
    {
        if (root is UIElement { IsVisible: false }) return;
        if (root is BrowserLabel label)
        {
            if (label.IsLoaded && label._painted) label.Refresh();
            return;
        }
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (VisualTreeHelper.GetChild(root, i) is Visual child) RefreshBackground(child);
    }

    private void Refresh(Dictionary<Visual, Rect>? siblingBounds = null, bool scrolling = false, bool fadeIn = false, bool settled = false, bool resizePreview = false)
    {
        if (RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        // WPF also arranges off-viewport rows in non-virtualized lists. Convert their
        // glyphs when scrolling exposes them, or when their viewport grows to include them.
        if (!_checkedViewport) TrackViewport(listen: false);
        if (_viewport is { } viewport && OutsideViewport(viewport)) return;
        if (scrolling && !_dirty && _scroller != null && TextSurface.Masked(this, _scroller) == (_ground == null)) return;
        if (_clipHost is { } host && PixelClip.GetWindow(host) is { } clip && OutsideClip(host, clip.Rect)) return;
        var grid = PixelGrid.Of(this, VisualTreeHelper.GetDpi(this).PixelsPerDip, _grid);
        TextGlow.Map? glow = null;
        var ground = resizePreview ? null : TextSurface.ForLabel(this, siblingBounds, out glow);
        // A glow's share in each edge pixel depends on where the text lies in the glow, so text drawn for a glow is rasterized
        // again at every new place. Not while things move (a list scrolling under the glow, the column changing its width, a
        // page arriving): text that has its bitmap keeps it over the few pixels it moves, new or changed text is drawn in
        // grayscale, which serves at any place, and all of it is drawn for the glow once the layout has rested (SettledLayout).
        if (glow is not null && !settled && !(_painted && _glow == glow))
        {
            if (_painted && !_dirty && _glow is not null && _grid == grid && _ground == ground) return;
            ground = null; glow = null;
        }
        bool same = _grid == grid && _ground == ground && _glow == glow;
        if (!_dirty && same) return;
        var native = VisualTreeHelper.GetDrawing(this);
        if (native == null || !HasGlyphs(native))
        {
            if (_painted && !_suppressed && native != null && HasBitmap(native) && same)
            { _dirty = false; _deferred = false; return; }
            // WPF already retains the text layout. Recreate its glyph drawing only
            // when repainting a bitmap at another phase or against a new background.
            native = new DrawingGroup();
            using var layout = native.Open();
            base.OnRender(layout);
        }
        bool shouldFade = fadeIn && !_painted && Soft.At(this);
        double carryOpacity = !shouldFade && _lastDrawing is { HasAnimatedProperties: true, Opacity: < .99 } prev ? prev.Opacity : 1;
        _dirty = false;
        _deferred = false;
        _suppressed = false;
        _painted = true;
        _grid = grid;
        _ground = ground;
        _glow = glow;
        _textBounds = native.Bounds;
#if MEM_BENCH
        long benchT0 = System.Diagnostics.Stopwatch.GetTimestamp();
#endif
        // Premultiplied LCD bitmaps (BrowserRaster.Lcd) blend linearly with the known opaque ground as DrawingGroup.Opacity
        // moves from 0 to 1, reaching the exact ClearType pixels at 1 with no post-fade repaint and without touching UIElement.Opacity.
        var group = new DrawingGroup();
        using (var gdc = group.Open())
            GlyphPaint.Copy(gdc, native, grid, new Point(), ground, false, glow: glow);
        _lastDrawing?.BeginAnimation(DrawingGroup.OpacityProperty, null);
        _lastDrawing = group;
        using (var dc = OpenDrawing(this))
            dc.DrawDrawing(group);
        if (shouldFade || carryOpacity < .99)
        {
            double from = shouldFade ? 0 : carryOpacity;
            int ms = shouldFade ? Soft.Quick : Math.Max(40, (int)Math.Round(Soft.Quick * (1 - carryOpacity)));
            var anim = Soft.FadeOpacity(from, 1, ms, Soft.Follow);
            anim.FillBehavior = FillBehavior.Stop;
            group.BeginAnimation(DrawingGroup.OpacityProperty, anim);
        }
#if MEM_BENCH
        MemBench.RecordLabel(System.Diagnostics.Stopwatch.GetElapsedTime(benchT0).TotalMilliseconds);
#endif
        // The next label in this layout pass can overlap the one just painted.
        // Keep only sibling bounds that this drawing could not have changed.
        if (siblingBounds is { Count: > 0 })
            for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
                siblingBounds.Remove(node);
    }

    private bool ViewportOrder(out bool outside, out double y)
    {
        if (!_checkedViewport) TrackViewport(listen: false);
        if (_clipHost is { } host && PixelClip.GetWindow(host) is { } clip && OutsideClip(host, clip.Rect))
        {
            outside = true;
            y = double.PositiveInfinity;
            return true;
        }
        double x = 0, ty = 0;
        for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node == _viewport)
            {
                outside = x + RenderSize.Width < 0 || ty + RenderSize.Height < 0 ||
                    x > _viewport.RenderSize.Width || ty > _viewport.RenderSize.Height;
                y = ty;
                return true;
            }
            if (VisualTreeHelper.GetTransform(node) is { Value.IsIdentity: false } || VisualTreeHelper.GetEffect(node) != null)
            {
                if (_viewport is { } vp && vp.IsAncestorOf(this))
                {
                    var box = PixelClip.ToAncestor(this, vp).TransformBounds(new Rect(RenderSize));
                    outside = !box.IntersectsWith(new Rect(vp.RenderSize));
                    y = box.Top;
                    return true;
                }
                outside = false;
                y = ty;
                return false;
            }
            var offset = PixelClip.Offset(node);
            x += offset.X;
            ty += offset.Y;
        }
        outside = false;
        y = ty;
        return false;
    }

    private bool OutsideViewport(ScrollContentPresenter viewport)
    {
        // Ordinary list rows only translate. Avoid allocating a WPF transform and
        // walking the same ancestor chain twice for every offscreen label on scroll.
        double x = 0, y = 0;
        for (Visual? node = this; node != null; node = VisualTreeHelper.GetParent(node) as Visual)
        {
            if (node == viewport)
                return x + RenderSize.Width < 0 || y + RenderSize.Height < 0 ||
                    x > viewport.RenderSize.Width || y > viewport.RenderSize.Height;
            if (VisualTreeHelper.GetTransform(node) is { Value.IsIdentity: false } || VisualTreeHelper.GetEffect(node) != null)
                return viewport.IsAncestorOf(this) &&
                    !PixelClip.ToAncestor(this, viewport).TransformBounds(new Rect(RenderSize)).IntersectsWith(new Rect(viewport.RenderSize));
            var offset = PixelClip.Offset(node);
            x += offset.X;
            y += offset.Y;
        }
        return false;
    }

    private bool OutsideClip(UIElement host, Rect clipRect)
    {
        if (!host.IsAncestorOf(this)) return false;
        var rect = clipRect;
        if (_travel != 0) rect.Union(new Rect(rect.X - _travel, rect.Y, rect.Width, rect.Height));
        rect.Inflate(80, 40);
        return !PixelClip.ToAncestor(this, host).TransformBounds(new Rect(RenderSize)).IntersectsWith(rect);
    }
}
