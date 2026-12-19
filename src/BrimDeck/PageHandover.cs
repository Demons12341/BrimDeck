using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace BrimDeck;

// How a rebuilt page takes over from the one it replaces.
internal enum Handover
{
    // At once, as when nothing about the page's form changed (a reading, the clock).
    None,
    // The same page with other figures (a quota page, a filter, a period): as the monitor page changes a reading in place, the
    // old content goes at once and the new comes up from faint, so old and new figures never overlap.
    Dissolve,
    // The page changed its form (a drag crossed a size step, an app was added): the old layout drops away quickly while the new
    // one fades in, so two layouts of different type sizes overlap only briefly.
    Morph,
    // Deeper and back: the old content leaves toward the side it is left for while the new comes in from the other side, as
    // pages of the page switch do (model details, application pages).
    Forward, Back
}

// The usage and media pages are rebuilt rather than updated, so a change of form used to replace everything in one frame. Hold
// takes the page's elements before a rebuild; Release then lets them leave on a layer above the page (LeavingContent, laid out with
// the margin the page had) while the rebuilt content arrives, or drops them at once when the rebuild changed nothing that shows.
// A rebuild during a hand-over that is still under way keeps that hand-over going and drops only its own old elements, so a
// panel dragged across a size step does not cut its hand-over short 25 times a second. The page switch keeps the old page
// live at its original size and position until it has faded away.
// Each hand-over leaves on its own layer (a batch in the leaving layer), so a switch to another page while the last one is
// still leaving lets that one finish leaving instead of cutting it off (motion-review F17); the page that was still arriving
// leaves from where it was.
internal sealed class PageHandover
{
    internal const double Travel = 16;
    private const double Faint = .3;
    private readonly Grid _layer;
    private readonly List<UIElement> _held = [];
    private Thickness _margin;
    private int _version;
    // The batch waiting for its page to be laid out before it starts to leave.
    private Grid? _waiting;

    public PageHandover(Grid layer) { _layer = layer; _layer.IsHitTestVisible = false; }

    // Where a page's content lies in the layer, which spans the page's rows: its margins, with the top counted from the top of
    // the first row. Taken before the rebuild or switch lays the rows out again.
    public static Thickness Place(FrameworkElement content)
    {
        var slot = LayoutInformation.GetLayoutSlot(content);
        double top = slot.Top + content.Margin.Top;
        if (VisualTreeHelper.GetParent(content) is PageStage stage) top += LayoutInformation.GetLayoutSlot(stage).Top;
        return new Thickness(content.Margin.Left, top, content.Margin.Right, content.Margin.Bottom);
    }

    public void Hold(Panel content, UIElement? keep = null)
    {
        _held.Clear();
        _margin = Place(content);
        for (int i = content.Children.Count - 1; i >= 0; i--)
        {
            var child = content.Children[i];
            if (child == keep) continue;
            content.Children.RemoveAt(i);
            _held.Add(child);
        }
    }

    public void Release(FrameworkElement content, Handover motion)
    {
        if (_held.Count == 0 || motion == Handover.None || !Soft.At(_layer)) { _held.Clear(); return; }
        var leaving = _held.ToList();
        _held.Clear();
        // Hold detaches from the end. Restore stacking order only when the old elements will be shown.
        leaving.Reverse();
        // A rebuild while the page was still arriving (the usage page's own panel is what arrives): its elements leave from the
        // opacity and shift the page had, not from fully in place.
        Begin(leaving, _margin, content, motion, content.Opacity, content.RenderTransform.Value.OffsetX);
    }

    // A picture of a page as it is on screen, to leave in its place; null for a page that is not laid out.
    public static Image? Capture(FrameworkElement page)
    {
        double width = page.ActualWidth, height = page.ActualHeight;
        if (!page.IsVisible || width < 1 || height < 1 || PresentationSource.FromVisual(page) is null) return null;
        // A page still arriving is pictured as it is drawn now: the brush takes the page's own opacity and shift with it
        // (checked: a page at half opacity and moved 10 DIP comes out so), so the picture leaves from where the page was.
        return new Image { Source = Snapshot(page, width, height, VisualTreeHelper.GetDpi(page)), Width = width, Height = height, Stretch = Stretch.None,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
    }

    // A frozen picture of an element's own area at the given scale, drawn one to one (Exactly), so its offset in its parent is
    // not part of it. Its own opacity and render transform are: the brush draws the element as it is drawn.
    public static BitmapSource Snapshot(Visual element, double width, double height, DpiScale dpi)
    {
        // The picture is drawn at the panel's scale (UI.Scale) too, so it is taken at that many more pixels and stays as sharp
        // as the page.
        if (element is DependencyObject owner && UI.GetScale(owner) is var drawn and > 0 and not 1) dpi = new DpiScale(dpi.DpiScaleX * drawn, dpi.DpiScaleY * drawn);
        var picture = new RenderTargetBitmap((int)Math.Ceiling(width * dpi.DpiScaleX), (int)Math.Ceiling(height * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) context.DrawRectangle(Exactly(element, width, height), null, new Rect(0, 0, width, height));
        picture.Render(drawing);
        picture.Freeze();
        return picture;
    }

    // A brush that draws an element's own area one to one, for pictures of it. The view box is the element's area, not the
    // default bounds of what it draws, which a brush stretches to fill: a page drawing less than its area (the media page's one
    // centred line, a short list) left as an enlarged picture of itself. A visual brush draws the element where it lies in its
    // parent, offset included, so the area starts at that offset; from (0, 0) the picture's content came out lower by the
    // page's top (the header row) and leaving pages were seen to drop.
    public static VisualBrush Exactly(Visual element, double width, double height)
    {
        var offset = PixelClip.Offset(element);
        return new(element) { Viewbox = new Rect(offset.X, offset.Y, width, height), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
    }

    // Lets a captured page leave while content arrives. The picture keeps the place the page had (Place, taken before the
    // switch) and is centred as the page was. It stands on a canvas of no size, outside the layout: laid out in the layer, which
    // takes the next page's width at once, a picture of a wider page was clipped to that width on one side. As it leaves it
    // shrinks to the next page's size, so the panel narrowing around it does not cut it off either.
    public void Send(FrameworkElement? picture, Thickness place, FrameworkElement content, Handover motion)
    {
        if (picture is null || motion == Handover.None || !Soft.At(_layer)) return;
        Canvas.SetLeft(picture, -picture.Width / 2);
        var stage = new Canvas { Width = 0, Height = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        stage.Children.Add(picture);
        Begin([stage], new Thickness(0, place.Top, 0, 0), content, motion);
        int version = _version;
        content.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_version != version || content.ActualWidth < 1 || content.ActualHeight < 1) return;
            double fit = Math.Min(1, Math.Min(content.ActualWidth / picture.Width, content.ActualHeight / picture.Height));
            if (fit > .995) return;
            var scale = new ScaleTransform();
            picture.RenderTransformOrigin = new Point(.5, 0); picture.RenderTransform = scale;
            ScaleTo(scale, fit, PageLeave);
        });
    }

    // How long a page left by the page switch takes to go.
    private const int PageLeave = 200;

    // The rebuilt content waiting for its arrival to start; it is held out of sight until then.
    private FrameworkElement? _holding;
    // The page currently running its arrival fade/slide animation, so Drop can settle it back to rest.
    private FrameworkElement? _arriving;
    // The active page currently selected in the panel: never collapsed by a stale leave completion or Drop.
    private FrameworkElement? _active;
    private PageStage? _stage;
    private readonly Dictionary<FrameworkElement, LiveLeave> _liveLeaving = [];
    private FrameworkElement? _waitingLive;
    private int _zOrder;
    private long _leaveOrder;
    private const int MaxConcurrentLiveLeaving = 2;

    internal Action? MotionEnded { get; set; }

    internal readonly record struct Pose(double Opacity, double Scale, double X, double Y)
    {
        public static Pose Read(FrameworkElement page)
        {
            var m = page.RenderTransform.Value;
            return new(page.Opacity, m.M11, m.OffsetX, m.OffsetY);
        }
    }

    private sealed class LiveLeave(long order, Size size, Pose start)
    {
        public readonly long Order = order;
        public readonly Size Size = size;
        public readonly Pose Start = start;
        public readonly TransformGroup Transform = new()
        {
            Children = { new ScaleTransform(start.Scale, start.Scale), new TranslateTransform(start.X, start.Y) }
        };
        public ScaleTransform Scale => (ScaleTransform)Transform.Children[0];
        public TranslateTransform Move => (TranslateTransform)Transform.Children[1];
        public int Version;
    }

    internal readonly record struct LiveSwitch(FrameworkElement Leaving, Pose? Return, Point Anchor);

    internal void SetActive(FrameworkElement page)
    {
        _active = page;
        if (_liveLeaving.ContainsKey(page) || _stage is not null && _stage.IsLeaving(page))
            StopLive(page, collapse: false);
    }

    internal bool IsLeaving(FrameworkElement page) => _liveLeaving.ContainsKey(page);

    // Notices and other pages use Collapsed to recognise an arrival in ShowPage. Keep the actual
    // position and opacity through that rebuild so reversing a leave never restarts the entrance.
    private LiveSwitch Prepare(PageStage stage, FrameworkElement leaving, FrameworkElement to)
    {
        _active = to;
        if (!_liveLeaving.Remove(to, out var state)) return new(leaving, null, default);
        var anchor = stage.Anchor(to);
        var pose = Pose.Read(to);
        to.Visibility = Visibility.Collapsed;
        stage.Unfreeze(to);
        state.Scale.ScaleX = state.Scale.ScaleY = pose.Scale;
        state.Move.X = pose.X;
        state.Move.Y = pose.Y;
        ClearMotion(state.Transform);
        HoldPose(to, state.Transform, pose.Opacity);
        return new(leaving, pose, anchor);
    }

    private static void HoldPose(FrameworkElement page, Transform transform, double opacity)
    {
        page.Opacity = opacity;
        page.BeginAnimation(UIElement.OpacityProperty, null);
        var previous = page.RenderTransform;
        page.RenderTransform = transform;
        if (previous != transform) ClearMotion(previous);
    }

    // Prepares a live page switch before ShowPage runs: cancels any active leave on the destination page (collapsing it so pages
    // like Notices treat it as arriving rather than already visible), reuses a still-waiting leaving page on rapid pre-Loaded
    // wheel steps, and freezes the outgoing page at its pre-switch stage size with zero synchronous bitmap capture.
    internal LiveSwitch? BeginLiveSwitch(PageStage stage, FrameworkElement from, FrameworkElement to, double stageWidth, double stageHeight)
    {
        _stage = stage;
        if (ReferenceEquals(from, to)) { SetActive(to); return null; }

        // Rapid bounce A -> B -> A before B's arrival even started: collapse the never-shown B and keep A right in place.
        if (ReferenceEquals(_holding, from) && from.Opacity == 0 && ReferenceEquals(_waitingLive, to))
        {
            _version++;
            ReleaseHolding(collapse: true);
            _active = to;
            StopLive(to, collapse: false);
            return null;
        }

        // Rapid chain A -> B -> C before B's arrival even started: discard the never-shown B and keep A as the leaving page.
        if (ReferenceEquals(_holding, from) && from.Opacity == 0 && _waitingLive is { } kept)
        {
            ReleaseHolding(collapse: true);
            return Prepare(stage, kept, to);
        }

        var start = Pose.Read(from);
        if (ReferenceEquals(_arriving, from)) _arriving = null;
        if (ReferenceEquals(_holding, from)) _holding = null;
        if (_waitingLive == to) _waitingLive = null;
        Settle();
        if (!from.IsVisible || from.ActualWidth < 1 || from.ActualHeight < 1 || PresentationSource.FromVisual(from) is null
            || start.Opacity <= .01 && !_liveLeaving.ContainsKey(to))
        {
            SettleElement(from);
            SetActive(to);
            return null;
        }
        var change = Prepare(stage, from, to);

        // Cap concurrent live leaving pages so fast multi-page wheeling never accumulates overlapping subtrees.
        while (_liveLeaving.Count >= MaxConcurrentLiveLeaving)
        {
            FrameworkElement? oldest = null;
            long minOrder = long.MaxValue;
            foreach (var (el, st) in _liveLeaving)
            {
                if (ReferenceEquals(el, from)) continue;
                if (st.Order < minOrder) { minOrder = st.Order; oldest = el; }
            }
            if (oldest is null) break;
            StopLive(oldest, collapse: true);
        }

        if (_liveLeaving.ContainsKey(from)) StopLive(from, collapse: false);
        var state = new LiveLeave(++_leaveOrder, new Size(stageWidth, stageHeight), start);
        from.RenderTransformOrigin = new Point(.5, 0);
        HoldPose(from, state.Transform, start.Opacity);
        _liveLeaving[from] = state;
        _waitingLive = from;
        stage.Freeze(from, stageWidth, stageHeight);
        Panel.SetZIndex(from, ++_zOrder);
        return change;
    }

    internal void CancelLeaving(FrameworkElement page, bool collapse = false)
    {
        if (!_liveLeaving.ContainsKey(page) && (_stage is null || !_stage.IsLeaving(page))) return;
        StopLive(page, collapse);
    }


    internal void SendLive(PageStage stage, LiveSwitch live, FrameworkElement arriving, Handover motion)
    {
        _stage = stage;
        _active = arriving;
        var leaving = live.Leaving;
        if (!_liveLeaving.TryGetValue(leaving, out var state) || !stage.IsLeaving(leaving))
            return;
        if (motion == Handover.None || !Soft.At(_layer) || ReferenceEquals(leaving, arriving))
        {
            if (!ReferenceEquals(leaving, arriving)) StopLive(leaving, collapse: true);
            SettleElement(arriving);
            return;
        }
        int version = ++_version;
        state.Version = version;
        double direction = motion == Handover.Back ? -1 : 1;
        var start = live.Return ?? new Pose(0, 1, direction * Travel, 0);
        var shift = new TranslateTransform(start.X, start.Y);
        ScaleTransform? scale = null;
        Transform transform = shift;
        if (live.Return is not null)
        {
            scale = new ScaleTransform(start.Scale, start.Scale);
            transform = new TransformGroup { Children = { scale, shift } };
            stage.ReturnFrom(live.Anchor, shift);
        }
        arriving.RenderTransformOrigin = scale is null ? default : new Point(.5, 0);
        HoldPose(arriving, transform, start.Opacity);
        stage.ArrivalStart = start;
        stage.Arriving = _holding = arriving;

        arriving.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_version != version) return;
            stage.EndHold();
            _holding = null;
            StartArrival(arriving, version, transform, shift, shift.X, start.Opacity, scale);

            if (!_liveLeaving.TryGetValue(leaving, out var current) || current != state || state.Version != version) return;
            if (ReferenceEquals(_waitingLive, leaving)) _waitingLive = null;

            var away = Soft.FadeOpacity(state.Start.Opacity, 0, PageLeave, Soft.Follow);
            away.Completed += (_, _) =>
            {
                if (_liveLeaving.TryGetValue(leaving, out var done) && done == state && done.Version == version
                    && leaving.RenderTransform == state.Transform)
                {
                    StopLive(leaving, collapse: true);
                    MotionEnded?.Invoke();
                }
            };
            leaving.BeginAnimation(UIElement.OpacityProperty, away);
            double x = state.Start.X;
            state.Move.BeginAnimation(TranslateTransform.XProperty, new PixelMove(leaving, x, x - direction * Travel, TimeSpan.FromMilliseconds(PageLeave), Soft.Follow));
            if (stage.ActualWidth >= 1 && stage.ActualHeight >= 1 && state.Size.Width >= 1 && state.Size.Height >= 1)
            {
                double fit = Math.Min(1, Math.Min(stage.ActualWidth / state.Size.Width, stage.ActualHeight / state.Size.Height));
                if (Math.Abs(fit - state.Start.Scale) > .005)
                    ScaleTo(state.Scale, fit, PageLeave);
            }
        });
    }

    private static void ScaleTo(ScaleTransform scale, double to, int duration)
    {
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Soft.Fade(scale.ScaleX, to, duration, Soft.Follow));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Soft.Fade(scale.ScaleY, to, duration, Soft.Follow));
    }

    private void StartArrival(FrameworkElement page, int version, Transform transform, TranslateTransform shift,
        double x, double opacity, ScaleTransform? scale = null)
    {
        _arriving = page;
        if (scale is not null && scale.ScaleX != 1) ScaleTo(scale, 1, Soft.Short);
        shift.BeginAnimation(TranslateTransform.XProperty, new PixelMove(page, x, 0, TimeSpan.FromMilliseconds(Soft.Short), Soft.Follow));
        if (shift.Y != 0)
            shift.BeginAnimation(TranslateTransform.YProperty, new PixelMove(page, shift.Y, 0, TimeSpan.FromMilliseconds(Soft.Short), Soft.Follow, vertical: true));
        var fade = Soft.FadeOpacity(opacity, 1, Soft.Short, Soft.Follow);
        fade.Completed += (_, _) =>
        {
            if (_version != version || _arriving != page || page.RenderTransform != transform) return;
            _arriving = null;
            if (_stage?.Arriving == page) _stage.Arriving = null;
            SettleElement(page);
            BrowserLabel.RefreshAfterFade(page);
            MotionEnded?.Invoke();
        };
        page.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static void ClearMotion(Transform transform)
    {
        if (transform.IsFrozen) return;
        switch (transform)
        {
            case TranslateTransform move:
                move.BeginAnimation(TranslateTransform.XProperty, null);
                move.BeginAnimation(TranslateTransform.YProperty, null);
                break;
            case ScaleTransform scale:
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                break;
            case TransformGroup group:
                foreach (var child in group.Children) ClearMotion(child);
                break;
        }
    }

    private void ReleaseHolding(bool collapse)
    {
        if (_holding is not { } held) return;
        _holding = null;
        if (_stage?.Arriving == held)
        {
            _stage.EndHold();
            _stage.Arriving = null;
        }
        SettleElement(held);
        if (collapse && !ReferenceEquals(held, _active)) held.Visibility = Visibility.Collapsed;
    }

    private static void SettleElement(FrameworkElement element)
    {
        element.Opacity = 1;
        element.BeginAnimation(UIElement.OpacityProperty, null);
        ClearMotion(element.RenderTransform);
        element.RenderTransformOrigin = new Point(0, 0);
        if (element.RenderTransform is TranslateTransform t && !t.IsFrozen)
        {
            t.X = 0;
            t.Y = 0;
        }
        else
        {
            element.RenderTransform = new TranslateTransform();
        }
    }

    private void StopLive(FrameworkElement element, bool collapse)
    {
        _liveLeaving.Remove(element);
        if (ReferenceEquals(_waitingLive, element)) _waitingLive = null;
        SettleElement(element);
        _stage?.Unfreeze(element);
        if (collapse && !ReferenceEquals(element, _active)) element.Visibility = Visibility.Collapsed;
    }

    // The hand-over starts once the rebuilt page has been laid out and drawn: building it takes a frame or two, and a move
    // started at once lost its first part to them and jumped. Until then the old content stays as it was and the new one out
    // of sight. Timing and curve are the system monitor's (Soft.Follow): what leaves goes in about a fifth of a second, what
    // arrives takes the short swap (motion-review C8; it took the monitor's move, 420 ms).
    private void Begin(List<UIElement> leaving, Thickness margin, FrameworkElement content, Handover motion, double opacity = 1, double x = 0)
    {
        // A page switch lets what is still leaving finish; anything else starts afresh (a rebuild while dragging would pile up).
        if (motion is Handover.Forward or Handover.Back) Settle(); else Drop();
        int version = ++_version;
        if (motion is Handover.Forward or Handover.Back && VisualTreeHelper.GetParent(content) is PageStage stage)
        {
            _stage = stage;
            stage.Arriving = content;
            stage.ArrivalStart = new Pose(0, 1, motion == Handover.Back ? -Travel : Travel, 0);
        }
        var shift = content.RenderTransform as TranslateTransform;
        if (shift is null || shift.IsFrozen) content.RenderTransform = shift = new TranslateTransform();
        if (motion == Handover.Dissolve)
        {
            // Nothing leaves; the rebuilt content brightens from faint once it has been laid out.
            _holding = content; content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(Faint, Faint, TimeSpan.Zero));
        }
        else
        {
            var batch = new Grid { Margin = margin, IsHitTestVisible = false, Opacity = opacity, RenderTransform = new TranslateTransform(x, 0) };
            foreach (var child in leaving) batch.Children.Add(child);
            _layer.Children.Add(batch);
            _waiting = batch;
            _holding = content; content.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 0, TimeSpan.Zero));
        }
        content.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_version != version) return;
            _holding = null;
            if (motion == Handover.Dissolve) { FadeIn(content, Faint, Soft.Short); return; }
            if (_waiting is not { } batch) return;
            _waiting = null;
            int leave = motion == Handover.Morph ? Soft.Hover : PageLeave;
            var away = Soft.FadeOpacity(opacity, 0, leave, Soft.Follow);
            away.Completed += (_, _) => Remove(batch);
            batch.BeginAnimation(UIElement.OpacityProperty, away);
            if (motion == Handover.Morph) { FadeIn(content, 0, Soft.Short); return; }
            double direction = motion == Handover.Back ? -1 : 1;
            batch.RenderTransform.BeginAnimation(TranslateTransform.XProperty, new PixelMove(batch, x, x - direction * Travel, TimeSpan.FromMilliseconds(leave), Soft.Follow));
            StartArrival(content, version, shift, shift, direction * Travel, 0);
        });
    }

    // Ends a hand-over at once: the old elements go and the page is in place, also when its arrival had not started yet.
    public void Drop()
    {
        Settle();
        EndLeave();
    }

    // Finish the current arrival and discard any pending leave. Pages already leaving carry on.
    private void Settle()
    {
        if (_stage is not null)
        {
            _stage.EndHold();
            _stage.Arriving = null;
        }
        if (_arriving is { } arriving)
        {
            _arriving = null;
            SettleElement(arriving);
        }
        ReleaseHolding(collapse: false);
        if (_waiting is { } waiting) { Remove(waiting); _waiting = null; }
        if (_waitingLive is { } live) { StopLive(live, collapse: true); _waitingLive = null; }
    }

    // A batch that has gone lets go of its elements too, as the layer did, so none is left with a parent.
    private void Remove(Grid batch)
    {
        ClearMotion(batch.RenderTransform);
        batch.Children.Clear();
        _layer.Children.Remove(batch);
    }

    private void EndLeave()
    {
        _version++;
        _waiting = null;
        _waitingLive = null;
        foreach (var live in _liveLeaving.Keys.ToList()) StopLive(live, collapse: true);
        foreach (var batch in _layer.Children.OfType<Grid>().ToList()) Remove(batch);
        _layer.Children.Clear();
    }

    // Brings a toolbar part that the rebuild showed in with the content: held out of sight with it, and arriving with it once
    // the page has been laid out (Begin).
    public static void Arrive(UIElement element, Handover motion)
    {
        if (motion is not (Handover.Forward or Handover.Back) || element.Visibility != Visibility.Visible) return;
        HoldThenArrive(element, 0, Soft.Choose);
    }

    // Brings one rebuilt part up from faint (a column whose quota page flipped), once the page has been laid out.
    public static void Brighten(UIElement element) => HoldThenArrive(element, Faint, Soft.Short);

    private static void HoldThenArrive(UIElement element, double from, int milliseconds)
    {
        if (!Soft.At(element)) return;
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, from, TimeSpan.Zero));
        element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FadeIn(element, from, milliseconds));
    }

    private static void FadeIn(UIElement element, double from, int milliseconds)
    {
        // Opacity animations do not cause layout. A label painted during the fade
        // otherwise keeps its grayscale bitmap until an unrelated layout change.
        var animation = Soft.FadeOpacity(from, 1, milliseconds, Soft.Follow);
        animation.FillBehavior = FillBehavior.Stop;
        animation.Completed += (_, _) => BrowserLabel.RefreshAfterFade(element);
        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    // Moves an element that the rebuild keeps (a transport button) to its new place: it glides from where it is now, or is set
    // at once. The property keeps the new value; the glide only covers the way there.
    public static void Glide(UIElement element, DependencyProperty property, double to, bool animate, int milliseconds = Soft.Choose)
    {
        double from = (double)element.GetValue(property);
        element.BeginAnimation(property, null);
        element.SetValue(property, to);
        if (!animate || !double.IsFinite(from) || Math.Abs(from - to) < .5) return;
        var animation = Soft.Fade(from, to, milliseconds, Soft.Follow);
        animation.FillBehavior = FillBehavior.Stop;
        // Remove only this glide, even if a later one already owns the same property.
        var clock = animation.CreateClock();
        clock.Completed += (_, _) => clock.Controller!.Remove();
        element.ApplyAnimationClock(property, clock);
    }
}

// Hosts the open panel's pages so a leaving page can animate out live at its pre-switch size without re-measuring,
// reflowing, or clipping overflowing page glows (Notices/Weather) that extend up behind the toolbar; Island keeps the
// rounded outer clip.
public sealed class PageStage : Panel
{
    private sealed class Frozen(Point anchor, Size size)
    {
        public readonly Point Anchor = anchor;
        public Rect Slot = new(new Point(), size);
    }

    private readonly Dictionary<UIElement, Frozen> _leaving = [];
    private Visual? _frame;
    internal FrameworkElement? Arriving { get; set; }
    internal PageHandover.Pose ArrivalStart { get; set; }
    private (Point Anchor, TranslateTransform Move, Vector Shift)? _returning;

    internal bool IsLeaving(UIElement element) => _leaving.ContainsKey(element);

    // The expanded window stays put. The island, its upright content and the header row can all move
    // in the same pass. Keep the stage origin in window coordinates, before the page's own slide.
    internal void Freeze(UIElement element, double width, double height)
    {
        if (_frame is null)
        {
            _frame = this;
            while (VisualTreeHelper.GetParent(_frame) is Visual parent) _frame = parent;
            LayoutUpdated += Placed;
        }
        var anchor = PixelClip.ToAncestor(this, _frame).Transform(new Point());
        _leaving[element] = new Frozen(anchor, new Size(width, height));
        element.IsHitTestVisible = false;
        InvalidateArrange();
    }

    internal Point Anchor(UIElement element) => _leaving[element].Anchor;

    internal void ReturnFrom(Point anchor, TranslateTransform move) =>
        _returning = (anchor, move, new Vector(move.X, move.Y));

    internal void EndHold() => _returning = null;

    // ArrangeOverride still sees the old offsets of the stage and its ancestors. After layout,
    // invert the whole path and arrange again only if a frozen slot actually moved.
    private void Placed(object? sender, EventArgs e)
    {
        if (_frame is null || !IsDescendantOf(_frame) || PixelClip.ToAncestor(this, _frame).Inverse is not { } inverse) return;
        foreach (var frozen in _leaving.Values)
        {
            var place = inverse.Transform(frozen.Anchor);
            if ((place - frozen.Slot.Location).LengthSquared < 1e-10) continue;
            frozen.Slot.Location = place;
            InvalidateArrange();
        }
        if (_returning is { } back)
        {
            var start = inverse.Transform(back.Anchor) + back.Shift;
            if (back.Move.X == start.X && back.Move.Y == start.Y) return;
            back.Move.X = start.X;
            back.Move.Y = start.Y;
            ArrivalStart = ArrivalStart with { X = start.X, Y = start.Y };
            InvalidateArrange();
        }
    }

    internal void Unfreeze(UIElement element)
    {
        if (!_leaving.Remove(element)) return;
        if (_leaving.Count == 0)
        {
            LayoutUpdated -= Placed;
            _frame = null;
        }
        element.IsHitTestVisible = true;
        SetZIndex(element, 0);
        InvalidateMeasure();
    }

    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => null;

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = 0, h = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (_leaving.TryGetValue(child, out var frozen))
            {
                // Keep the pre-switch constraint so WPF reuses the leaving subtree's cached measure/arrange results.
                child.Measure(frozen.Slot.Size);
                continue;
            }
            child.Measure(availableSize);
            if (child.DesiredSize.Width > w) w = child.DesiredSize.Width;
            if (child.DesiredSize.Height > h) h = child.DesiredSize.Height;
        }
        return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : w,
            double.IsFinite(availableSize.Height) ? availableSize.Height : h);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (_leaving.TryGetValue(child, out var frozen))
            {
                child.Arrange(frozen.Slot);
                continue;
            }
            child.Arrange(new Rect(0, 0, finalSize.Width, finalSize.Height));
        }
        return finalSize;
    }
}
