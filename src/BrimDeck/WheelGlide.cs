using System.Runtime;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The wheel on a scrolling list (the clipboard and file transfer page, the notice page). Two kinds of wheel input are told apart:
// - A notch of a mouse wheel (a delta of whole notches, 120 each) adds `step` to where the list is going, and the list is drawn
//   there as by a spring that never swings (critically damped). From a standstill it starts at once with the speed that makes it
//   slow down evenly on the way (an ease-out: half the way in 35 ms, most of it in a tenth of a second), so the
//   list answers the notch in the very next frame. A further notch only moves the place it is drawn to and the speed carries on, so
//   steps made in a row read as one motion. (Each step once began an eased move of its own from a standstill; steps made in a row
//   then went quick and slow in turn, which read as a stutter. A spring started from rest also gathered speed first, which read as
//   the list lagging behind the wheel.)
// - A touchpad's two-finger scroll, or a wheel that turns freely, sends deltas of parts of a notch: the list follows them closely,
//   `step` for 120, drawn by the same spring but a much harder one (FinePull). The parts do not come in step with the display:
//   every 5 to 12 ms while the fingers move and every 10 to 25 ms as the scroll coasts (HorizontalSwipe), so at 60 Hz one frame
//   gets none and the next gets two. Moved by each part as it came, the list went unevenly from frame to frame. The spring spreads
//   the parts over the frames, about a sixtieth of a second behind the fingers; while the scroll coasts, with no finger to keep up
//   with, a softer one (CoastPull) spreads them further.
//   Every delta within HorizontalSwipe.Quiet of a part of a notch counts as the touchpad's, so a delta of a whole notch by chance
//   in the middle of a swipe does not start a notch's slower glide.
// - The scroll bar's handle, dragged: the list follows it as it follows a touchpad.
// The list moves once for each refresh of the display, by the time between refreshes (DisplayBeat), whenever WPF draws.
// It stops at the place and never passes it, nothing springs back, and the list is not moved again to line an entry up. Without
// animations the list jumps. A list with nothing to scroll leaves the wheel alone (the panel's own wheel then takes it:
// MainWindow.PassWheel), and so does a list whose wheel lands in a list or text inside it that can scroll itself. across: the list
// is the one row that scrolls sideways (FileView.Row).
// (A bare ScrollViewer moves 48 DIP for each wheel message in one frame, whatever its delta: a notch jumped, and a touchpad's many
// small deltas each jumped 48 DIP, far ahead of the fingers.)
internal sealed class WheelGlide
{
    // How hard the list is drawn, a second: a single notch covers half its way in 35 ms, nine tenths in about 115 ms, and the list
    // rests in about a quarter of a second.
    public const double Pull = 20;
    // The same for a touchpad's parts of a notch. Simulated with the pace of the parts above, at 60 Hz: the unevenness from frame to
    // frame falls to about 40 % of what it is without the spring. 60 lags half as much again; 140 leaves about 60 %.
    public const double FinePull = 80;
    // The same while the scroll coasts, told by parts that come more than CoastGap apart: about 40 % more even than FinePull there.
    public const double CoastPull = 40;
    private static readonly TimeSpan CoastGap = TimeSpan.FromMilliseconds(12.5);
    // A notch on a list of rows of many heights (the notices): what a bare ScrollViewer moved, kept so a notch goes as far as before.
    public const double Notch = 48;

    private readonly ScrollViewer _viewer;
    private readonly bool _across;
    private readonly bool _fullRate;
    private static int _fullRateGlides;
    internal static bool NeedsFullRate => Volatile.Read(ref _fullRateGlides) > 0;
    private double _target, _at, _speed, _pull = Pull;
    private bool _moving;
    private TimeSpan _frame;
    // Whether the list moves in step with the display's refreshes, when that was last looked up, and the refresh it moved at last.
    private bool _inStep;
    private long _stepChecked = long.MinValue / 2, _beat;
    // Where the list was put last, unrounded (_exact) and as given to the viewer (_shown, on whole pixels of the display). The
    // touchpad's small deltas add up in _exact: rounded each time, a delta under half a pixel would never move the list.
    private double _exact, _shown;
    private long _fineUntil;
    // How hard the touchpad's swipe under way draws, and when its last part came (Stopwatch).
    private double _finePull = FinePull;
    private long _partAt;
    // The list whose scroll bar is being dragged, and when any list was last scrolled by hand.
    private static WheelGlide? _dragged;
    private static long _scrolledAt = long.MinValue / 2;
    // A list is being scrolled: work that would hold up its frames and can wait a moment waits (MainWindow.NoticesChanged). A
    // touchpad's last parts come apart, so the scroll counts a little beyond each.
    internal static bool Busy => _dragged is not null || Recent;
    private static bool Recent => Environment.TickCount64 - _scrolledAt < 200;

    // A full garbage collection stops the list for 14 to 46 ms, and one came in about every second or third swipe (2026-12-25): the
    // runtime is asked to leave them until the list has been still for a moment. It still collects when memory runs short.
    private static System.Windows.Threading.DispatcherTimer? _collectLater;
    private static GCLatencyMode _latency;
    private static void Scrolled()
    {
        _scrolledAt = Environment.TickCount64;
        if (_collectLater is null)
        {
            _collectLater = new() { Interval = TimeSpan.FromMilliseconds(250) };
            _collectLater.Tick += (_, _) => { if (Recent) return; _collectLater.Stop(); GCSettings.LatencyMode = _latency; };
        }
        if (_collectLater.IsEnabled) return;
        _latency = GCSettings.LatencyMode;
        GCSettings.LatencyMode = GCLatencyMode.LowLatency;
        _collectLater.Start();
    }

    public WheelGlide(ScrollViewer viewer, double step, bool across = false, bool fullRate = false)
    {
        _viewer = viewer; _across = across; _fullRate = fullRate;
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (Room < 1 || e.Delta == 0 || InnerTakes(e.OriginalSource as DependencyObject)) return;
            e.Handled = true;
            Scrolled();
            To(Place - e.Delta / 120.0 * step, Fine(e.Delta) ? PartPull() : Pull);
        };
        // While its handle is dragged the bar sends a command for each move, with the place wanted, and one more as the handle is
        // let go, with where the list stands: the list is then still on its way to where the handle was put, and goes on there.
        viewer.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((_, e) => { if (IsOwnHandle(e.OriginalSource)) _dragged = this; }), true);
        viewer.AddHandler(Thumb.DragCompletedEvent, new DragCompletedEventHandler((_, e) => { if (IsOwnHandle(e.OriginalSource) && ReferenceEquals(_dragged, this)) _dragged = null; }), true);
        CommandManager.AddPreviewExecutedHandler(viewer, (_, e) =>
        {
            if (!ReferenceEquals(_dragged, this) || e.Parameter is not double to || !IsOwnCommand(e)) return;
            e.Handled = true;
            if (_moving && Math.Abs(to - Offset) < .01) return;
            Scrolled();
            To(to, FinePull);
        });
        viewer.ScrollChanged += Moved;
        viewer.Unloaded += (_, _) => { Rest(); if (ReferenceEquals(_dragged, this)) _dragged = null; };
    }

    private double Room => _across ? _viewer.ScrollableWidth : _viewer.ScrollableHeight;
    private double Offset => _across ? _viewer.HorizontalOffset : _viewer.VerticalOffset;
    // Where the list stands, or where it is going while it moves.
    public double Place => _moving ? _target : _exact;

    private bool Fine(int delta)
    {
        long now = Environment.TickCount64;
        if (delta % Mouse.MouseWheelDeltaForOneLine != 0) _fineUntil = now + (long)HorizontalSwipe.Quiet.TotalMilliseconds;
        return now < _fineUntil;
    }

    // A new swipe follows the fingers; as its parts come further apart it coasts, and draws softer over a few of them.
    private double PartPull()
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        var gap = System.Diagnostics.Stopwatch.GetElapsedTime(_partAt, now);
        _partAt = now;
        return _finePull = gap >= HorizontalSwipe.Quiet ? FinePull : _finePull + ((gap > CoastGap ? CoastPull : FinePull) - _finePull) / 4;
    }

    // The handle and the commands of this list's own scroll bar, the one along the way it scrolls: a list inside this one keeps its own.
    private bool IsOwnHandle(object source) => source is Thumb { TemplatedParent: ScrollBar bar } && ReferenceEquals(bar.TemplatedParent, _viewer)
        && bar.Orientation == (_across ? Orientation.Horizontal : Orientation.Vertical);
    private bool IsOwnCommand(ExecutedRoutedEventArgs e) => ReferenceEquals(e.OriginalSource, _viewer) && (_across
        ? e.Command == ScrollBar.ScrollToHorizontalOffsetCommand || e.Command == ScrollBar.DeferScrollToHorizontalOffsetCommand
        : e.Command == ScrollBar.ScrollToVerticalOffsetCommand || e.Command == ScrollBar.DeferScrollToVerticalOffsetCommand);

    // A list or text inside this one that can scroll the same way, under the pointer, takes the wheel itself (a text box, a
    // message's own scroll). The wheel reaches this list first (PreviewMouseWheel goes from the outside in), so it looks.
    private bool InnerTakes(DependencyObject? node)
    {
        for (; node is not null && !ReferenceEquals(node, _viewer); node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is ScrollViewer inner && (_across ? inner.ScrollableWidth : inner.ScrollableHeight) >= 1) return true;
        return false;
    }

    // The list was moved by something else: the page going to a row, the rows above the view growing (ViewportStack), the list
    // growing shorter. A glide on the way goes on from there by what it had left.
    private void Moved(object sender, ScrollChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, _viewer)) return;
        double change = Offset - _shown;
        if (Math.Abs(change) < .01) return;
        _shown = _exact = Offset;
        if (_moving) { _at += change; _target += change; }
    }

    // On whole pixels of the display: between them the text would be drawn soft in one frame and sharp in the next.
    private void Set(double offset)
    {
        double scale = VisualTreeHelper.GetDpi(_viewer).DpiScaleX;
        _exact = offset;
        double shown = Math.Round(offset * scale) / scale;
        if (_shown == shown) return;
        _shown = shown;
        if (_across) _viewer.ScrollToHorizontalOffset(_shown); else _viewer.ScrollToVerticalOffset(_shown);
    }
    private void Rest()
    {
        if (!_moving) return;
        _moving = false; _speed = 0;
        if (_fullRate) Interlocked.Decrement(ref _fullRateGlides);
        CompositionTarget.Rendering -= Frame;
    }
    public void To(double target, double pull = Pull)
    {
        target = Math.Clamp(target, 0, Room);
        if (!_moving && target == _exact) return;
        if (!Soft.At(_viewer)) { Rest(); Set(target); return; }
        // Of the last input: a touchpad's part during a notch's glide hurries it, and a notch after a swipe glides on at its speed.
        _pull = pull;
        if (!_moving)
        {
            // The list's place is kept here while it moves: the viewer takes a new offset only at its next layout, and would answer
            // with the old one meanwhile. The speed toward the place, the pull times the way left, makes the spring an even slowing down
            // from the first frame (Drawn: `turn` is then 0).
            _at = _exact; _speed = pull * (target - _at); _moving = true; _frame = TimeSpan.MinValue;
            long now = Environment.TickCount64;
            if (now - _stepChecked > 5000) { _stepChecked = now; _inStep = DisplayBeat.Fits(_viewer); }
            if (_fullRate) Interlocked.Increment(ref _fullRateGlides);
            CompositionTarget.Rendering += Frame;
        }
        _target = target;
    }
    private void Frame(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs rendering ? rendering.RenderingTime : TimeSpan.Zero;
        // The event comes more than once for a frame at times.
        if (now == _frame) return;
        double passed = _frame == TimeSpan.MinValue ? 1.0 / 120 : Math.Clamp((now - _frame).TotalSeconds, 0, .05);
        if (_inStep && DisplayBeat.Last(out long beat, out long period))
        {
            // WPF draws more than once for a refresh at times: the list has moved for this one.
            if (_frame != TimeSpan.MinValue && beat - _beat < period / 2) return;
            passed = Math.Clamp((_frame == TimeSpan.MinValue ? period : beat - _beat) / (double)System.Diagnostics.Stopwatch.Frequency, 0, .05);
            _beat = beat;
        }
        _frame = now;
        _target = Math.Clamp(_target, 0, Room);
        double away = _at - _target;
        (double at, double speed) = Drawn(away, _speed, passed, _pull);
        double pixel = 1 / VisualTreeHelper.GetDpi(_viewer).DpiScaleY;
        // On a fast display the spring's last few pixels can each take five or six frames.
        // Once decelerating toward the target, cover at least half a pixel per frame. Not for a touchpad: its spring is hard enough
        // to have no such end, and a slow swipe, always within these pixels, would be hurried on and wait in turn.
        if (_fullRate && _pull == Pull && Math.Abs(away) <= 5 * pixel && away * speed < 0 && Math.Abs(speed) <= Math.Abs(_speed))
        {
            double remaining = Math.Max(0, Math.Abs(away) - .51 * pixel);
            if (Math.Abs(at) > remaining) at = Math.CopySign(remaining, at);
        }
        // Arrived, or about to pass the place (a step back made at speed): it stops there. Within a pixel of the display and slow, it
        // has arrived: the list is drawn on whole pixels, and the last pixel came three or four frames after the one before it.
        // A touchpad's parts can be under a pixel each: its list arrives only where it is drawn on the same pixel.
        if (Math.Abs(at) <= (_pull == Pull ? pixel : pixel / 2) + .01 && Math.Abs(speed) < 60 || at == 0 || away * at < 0) { _at = _target; Rest(); }
        else { _at = _target + at; _speed = speed; }
        Set(_at);
    }
    // A critically damped spring after `seconds`: `away` from where it rests and moving at `speed` at the start.
    internal static (double Away, double Speed) Drawn(double away, double speed, double seconds, double pull = Pull)
    {
        double fall = Math.Exp(-pull * seconds), turn = speed + pull * away;
        return ((away + turn * seconds) * fall, (speed - turn * pull * seconds) * fall);
    }

    // The horizontal wheel over the one row (a touchpad's two-finger sideways swipe): the row moves with the fingers, half a DIP
    // for each unit of the wheel. Reaches: whether the row has anywhere to go that way.
    public bool Reaches(int delta) => Room >= 1 && Math.Abs(Math.Clamp(Place + delta * .5, 0, Room) - Place) >= .5;
    public void Swipe(int delta)
    {
        double to = Math.Clamp(Place + delta * .5, 0, Room);
        Rest(); Set(to);
    }
}
