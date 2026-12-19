using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using BrimDeck.Core;

namespace BrimDeck;

// The wheel on a scrolling list (the clipboard and file transfer page, the notice page). Two kinds of wheel input are told apart, as
// browsers do (Chromium animates a wheel's notches and applies a touchpad's precise deltas as they come):
// - A notch of a mouse wheel (a delta of whole notches, 120 each) adds `step` to where the list is going, and the list is drawn
//   there as by a spring that never swings (critically damped). From a standstill it starts at once with the speed that makes it
//   slow down evenly on the way (an ease-out: half the way in 35 ms, most of it in a tenth of a second), so the
//   list answers the notch in the very next frame. A further notch only moves the place it is drawn to and the speed carries on, so
//   steps made in a row read as one motion. (Each step once began an eased move of its own from a standstill; steps made in a row
//   then went quick and slow in turn, which read as a stutter. A spring started from rest also gathered speed first, which read as
//   the list lagging behind the wheel.)
// - A touchpad's two-finger scroll, or a wheel that turns freely, sends deltas of parts of a notch: the list follows them at once,
//   `step` for 120, with no motion of its own, since the system already sends them as the fingers move and as the scroll coasts.
//   Every delta within HorizontalSwipe.Quiet of a part of a notch counts as the touchpad's, so a delta of a whole notch by chance
//   in the middle of a swipe does not start a glide.
// It stops at the place and never passes it, nothing springs back, and the list is not moved again to line an entry up. Without
// animations a notch jumps. A list with nothing to scroll leaves the wheel alone (the panel's own wheel then takes it:
// MainWindow.PassWheel), and so does a list whose wheel lands in a list or text inside it that can scroll itself. across: the list
// is the one row that scrolls sideways (FileView.Row).
// (A bare ScrollViewer moves 48 DIP for each wheel message in one frame, whatever its delta: a notch jumped, and a touchpad's many
// small deltas each jumped 48 DIP, far ahead of the fingers.)
internal sealed class WheelGlide
{
    // How hard the list is drawn, a second: a single notch covers half its way in 35 ms, nine tenths in about 115 ms, and the list
    // rests in about a quarter of a second.
    public const double Pull = 20;
    // A notch on a list of rows of many heights (the notices): what a bare ScrollViewer moved, kept so a notch goes as far as before.
    public const double Notch = 48;

    private readonly ScrollViewer _viewer;
    private readonly bool _across;
    private readonly bool _fullRate;
    private static int _fullRateGlides;
    internal static bool NeedsFullRate => Volatile.Read(ref _fullRateGlides) > 0;
    private double _target, _at, _speed;
    private bool _moving;
    private TimeSpan _frame;
    // Where the list was put last, unrounded (_exact) and as given to the viewer (_shown, on whole pixels of the display). The
    // touchpad's small deltas add up in _exact: rounded each time, a delta under half a pixel would never move the list.
    private double _exact, _shown;
    private long _fineUntil;

    public WheelGlide(ScrollViewer viewer, double step, bool across = false, bool fullRate = false)
    {
        _viewer = viewer; _across = across; _fullRate = fullRate;
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (Room < 1 || e.Delta == 0 || InnerTakes(e.OriginalSource as DependencyObject)) return;
            e.Handled = true;
            double by = -e.Delta / 120.0 * step;
            if (Fine(e.Delta)) Follow(by); else To(Place + by);
        };
        viewer.ScrollChanged += Moved;
        viewer.Unloaded += (_, _) => Rest();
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

    // A list or text inside this one that can scroll the same way, under the pointer, takes the wheel itself (a text box, a
    // message's own scroll). The wheel reaches this list first (PreviewMouseWheel goes from the outside in), so it looks.
    private bool InnerTakes(DependencyObject? node)
    {
        for (; node is not null && !ReferenceEquals(node, _viewer); node = node is Visual or Visual3D ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is ScrollViewer inner && (_across ? inner.ScrollableWidth : inner.ScrollableHeight) >= 1) return true;
        return false;
    }

    // The list was moved by something else: the page going to a row, the rows above the view growing (ViewportStack), the list
    // growing shorter. A glide on the way goes on from there by what it had left; the touchpad's deltas add up from there.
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
    public void To(double target)
    {
        target = Math.Clamp(target, 0, Room);
        if (!_moving && target == _exact) return;
        if (!Soft.At(_viewer)) { Rest(); Set(target); return; }
        if (!_moving)
        {
            // The list's place is kept here while it moves: the viewer takes a new offset only at its next layout, and would answer
            // with the old one meanwhile. The speed toward the place, Pull times the way left, makes the spring an even slowing down
            // from the first frame (Drawn: `turn` is then 0).
            _at = _exact; _speed = Pull * (target - _at); _moving = true; _frame = TimeSpan.MinValue;
            if (_fullRate) Interlocked.Increment(ref _fullRateGlides);
            CompositionTarget.Rendering += Frame;
        }
        _target = target;
    }
    // A touchpad's delta: the list goes there now. During a glide (a notch just before) it only moves the glide's place.
    private void Follow(double by)
    {
        if (_moving) { _target = Math.Clamp(_target + by, 0, Room); return; }
        Set(Math.Clamp(_exact + by, 0, Room));
    }
    private void Frame(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs rendering ? rendering.RenderingTime : TimeSpan.Zero;
        // The event comes more than once for a frame at times.
        if (now == _frame) return;
        double passed = _frame == TimeSpan.MinValue ? 1.0 / 120 : Math.Clamp((now - _frame).TotalSeconds, 0, .05);
        _frame = now;
        _target = Math.Clamp(_target, 0, Room);
        double away = _at - _target;
        (double at, double speed) = Drawn(away, _speed, passed);
        double pixel = 1 / VisualTreeHelper.GetDpi(_viewer).DpiScaleY;
        // On a fast display the spring's last few pixels can each take five or six frames.
        // Once decelerating toward the target, cover at least half a pixel per frame.
        if (_fullRate && Math.Abs(away) <= 5 * pixel && away * speed < 0 && Math.Abs(speed) <= Math.Abs(_speed))
        {
            double remaining = Math.Max(0, Math.Abs(away) - .51 * pixel);
            if (Math.Abs(at) > remaining) at = Math.CopySign(remaining, at);
        }
        // Arrived, or about to pass the place (a step back made at speed): it stops there. Within a pixel of the display and slow, it
        // has arrived: the list is drawn on whole pixels, and the last pixel came three or four frames after the one before it.
        if (Math.Abs(at) <= pixel + .01 && Math.Abs(speed) < 60 || at == 0 || away * at < 0) { _at = _target; Rest(); }
        else { _at = _target + at; _speed = speed; }
        Set(_at);
    }
    // A critically damped spring after `seconds`: `away` from where it rests and moving at `speed` at the start.
    internal static (double Away, double Speed) Drawn(double away, double speed, double seconds)
    {
        double fall = Math.Exp(-Pull * seconds), turn = speed + Pull * away;
        return ((away + turn * seconds) * fall, (speed - turn * Pull * seconds) * fall);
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
