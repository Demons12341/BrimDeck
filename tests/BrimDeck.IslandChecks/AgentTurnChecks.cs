using BrimDeck;
using BrimDeck.Core;

// The time the agents' rings are at (CompactStacks.MotionCycle): it goes on when the icons are built again, stands while a still
// picture of the row is on show, and does not catch up after a stall. A pulse begins anew after a long pause; a ring does not.
internal static class AgentTurnChecks
{
    public static int Run()
    {
        int failures = 0;
        void Check(string what, double got, double wanted)
        {
            bool ok = Math.Abs(got - wanted) < 1e-9;
            if (!ok) failures++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}: {what}: {got:0.###}, expected {wanted:0.###}");
        }
        // A stall counts as one frame, however many a second the memory mode shows.
        var plan = RowFrames.Plan;
        foreach (var mode in new[] { MemoryPlan.Saver, MemoryPlan.Balanced, MemoryPlan.Smooth })
        {
            RowFrames.Use(mode);
            var stalled = new CompactStacks.MotionCycle(rests: false);
            stalled.At(0);
            Check($"a stall at {mode.AgentFrames} frames a second", stalled.At(1), 1d / mode.AgentFrames);
        }
        RowFrames.Use(MemoryPlan.Balanced);
        bool held = false;
        var turning = new CompactStacks.MotionCycle(rests: false, () => held);
        Check("a motion starts at 0", turning.At(10), 0);
        Check("it follows the time", turning.At(10.05), .05);
        Check("a new ring in the same frame, or asked with an earlier frame's time, is at the same place", turning.At(10.04), .05);
        Check("a stall counts as one frame", turning.At(10.55), .05 + 1 / 30d);
        held = true;
        Check("it stands while a picture is on show", turning.At(10.6), .05 + 1 / 30d);
        turning.At(13);
        held = false;
        Check("and goes on from there", turning.At(13.05), .1 + 1 / 30d);
        Check("a ring goes on after a long pause", turning.At(20), .1 + 2 / 30d);
        var waiting = new CompactStacks.MotionCycle(rests: true);
        waiting.At(0); waiting.At(.05);
        Check("a pulse goes on when its icon is built again", waiting.At(.1), .1);
        Check("a pulse begins anew after a long pause", waiting.At(5), 0);
        // Over the island for longer than that pause, with the icons built again meanwhile.
        bool covered = false;
        var pulse = new CompactStacks.MotionCycle(rests: true, () => covered);
        pulse.At(0); pulse.At(.05);
        covered = true; pulse.At(.1); pulse.At(3);
        covered = false;
        Check("a pulse goes on from where the picture showed it", pulse.At(3.05), .1);
        RowFrames.Use(plan);
        return failures == 0 ? 0 : 1;
    }
}
