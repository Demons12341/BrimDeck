using System.Windows;
using System.Windows.Media.Animation;
using BrimDeck.Core;

namespace BrimDeck;

// The collapsed surface taking its content's new width (a lyric line of another length): the surface, both sides of the row
// and the lyric's clip move together.
// The memory mode sets the pace (MemoryPlan.ResizeFrames): Saver 30, Balanced 60 a second, Smooth every frame of the display
// (at most 120, IslandNotice.FrameLimit), as the panel's opening and page changes move. Limited to 30 a second by
// Timeline.DesiredFrameRate the parts changed in clumps at times that did not fall on the display's refreshes, so on screen the
// steps stood 16 and 50 ms by turns and the move went in jerks (2026-12-16, a 60 fps recording).
// At 30 and 60 the parts hang on one paused timeline that the row clock (RowFrames) seeks, so they all change in the same frame
// as the equalizer and on evenly spaced ticks. Those ticks still do not fall on the refreshes, so on a display whose rate they
// do not divide the steps on screen stand one refresh longer now and then.
internal sealed class CompactResize(int duration, int rate)
{
    private readonly ParallelTimeline _timeline = new();
    private readonly List<(IAnimatable Target, DependencyProperty Property)> _targets = [];

    // The pace the current memory mode gives the move.
    public static CompactResize For(int duration) => new(duration, RowFrames.Plan.ResizeFrames);

    public void Add(IAnimatable target, DependencyProperty property, AnimationTimeline animation)
    {
        if (rate <= 0)
        {
            IslandNotice.LimitFrames(animation);
            target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
            return;
        }
        _timeline.Children.Add(animation);
        _targets.Add((target, property));
    }

    public void Start()
    {
        if (_targets.Count == 0) return;
        var group = _timeline.CreateClock();
        var controller = group.Controller!;
        controller.Pause();
        // A part a later move takes over is replaced on its own (SnapshotAndReplace); the rest finish on this clock.
        for (int i = 0; i < _targets.Count; i++)
        {
            var (target, property) = _targets[i];
            target.ApplyAnimationClock(property, (AnimationClock)group.Children[i]);
        }
        // The first step shows with the new line rather than a tick later: on the next tick the surface first moved some 30 ms
        // after the words had changed. At most a tenth of the move, so a short move still starts on the gentle part of its curve.
        double lead = Math.Min(1000d / rate, duration * .1);
        double start = Eased.Now;
        int pace = rate;
        controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(lead), TimeSeekOrigin.BeginTime);
        RowFrames.Start(this, now =>
        {
            double elapsed = Math.Clamp((now - start) * 1000 + lead, 0, duration);
            controller.SeekAlignedToLastTick(TimeSpan.FromMilliseconds(elapsed), TimeSeekOrigin.BeginTime);
            return elapsed < duration;
        }, plan => plan.ResizeFrames > 0 ? plan.ResizeFrames : pace);
    }
}
