namespace BrimDeck.Core;

// The vertical wheel as whole steps, for what moves one at a time (the planner's months, the clipboard page's columns): each notch
// of a mouse wheel is a step, and each swipe of a touchpad's scroll is one, whose parts are no whole notches and go on as the
// scroll coasts (HorizontalSwipe). Every part is counted as a swipe's, so a scroll that begins with a whole notch by chance steps
// once, not again as its parts add up.
public sealed class WheelSteps
{
    private readonly HorizontalSwipe _swipe = new();
    private DateTimeOffset _touchpadUntil = DateTimeOffset.MinValue;

    // Takes one wheel delta and answers the steps it makes, with the delta's sign (positive: the wheel turned up), or 0.
    public int Feed(int delta, DateTimeOffset now)
    {
        int swiped = _swipe.Feed(delta, now);
        if (delta % HorizontalSwipe.Threshold != 0) _touchpadUntil = now + HorizontalSwipe.Quiet;
        return now < _touchpadUntil ? swiped : delta / HorizontalSwipe.Threshold;
    }
}
