using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Native;

// The wheel on a list that glides (WheelGlide), on a real ScrollViewer in a window off screen, frame by frame:
// - a notch of a mouse wheel moves the list over several frames, from the first frame after it, never back, and stops at the step;
// - notches in a row make one motion: the list does not stop between them;
// - a touchpad's deltas move the list at once by their part of a step, and deltas under half a pixel add up;
// - a list inside the list that can scroll keeps the wheel;
// - the list moved by something else during a glide goes on from there.
//   exit code 0: all hold; 1: one does not (printed).
internal static class WheelGlideChecks
{
    private const double Step = WheelGlide.Notch;

    public static int Run()
    {
        var inner = new ScrollViewer { Height = 60, Content = new Border { Height = 400 } };
        var body = new StackPanel();
        body.Children.Add(inner);
        body.Children.Add(new Border { Height = 4000 });
        var viewer = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        var window = new Window { Content = viewer, Width = 300, Height = 300, Left = -12000, Top = -12000, ShowActivated = false, ShowInTaskbar = false, WindowStyle = WindowStyle.None };
        _ = new WheelGlide(viewer, Step, fullRate: true);
        int failures = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what); if (!ok) failures++; }
        try
        {
            window.Show();
            window.UpdateLayout();
            double scale = VisualTreeHelper.GetDpi(viewer).DpiScaleX;
            double pixel = 1 / scale;
            var below = (Border)body.Children[1];

            // One notch down.
            const double refresh = 1000.0 / 165;
            Wheel(below, 120);
            Check(FramePump.Every(refresh) == 2, "scrolling past the top leaves the frame pump at rest");
            Wheel(below, -120);
            Check(FramePump.Every(refresh) == 1 && FramePump.Every(1000.0 / 240) == 2, "a list glide follows 165 Hz and halves 240 Hz");
            var notch = Frames(viewer, 40);
            Check(FramePump.Every(refresh) == 2, "a settled glide releases the faster cadence");
            Check(notch[0] > 0 && notch[0] < Step, $"a notch moves the list in the first frame, not all the way ({notch[0]:0.##})");
            Check(notch.Zip(notch.Skip(1)).All(p => p.Second >= p.First), "a notch never moves the list back");
            Check(notch.Distinct().Count(d => d > 0 && d < Step - pixel) >= 4, $"a notch passes through several frames ({string.Join(", ", notch.Take(12).Select(d => d.ToString("0.#")))})");
            Check(Math.Abs(notch[^1] - Step) <= pixel / 2, $"a notch stops at its step ({notch[^1]:0.##})");

            // Three notches, one a frame.
            double start = viewer.VerticalOffset;
            var row = new List<double>();
            for (int i = 0; i < 3; i++) { Wheel(below, -120); row.AddRange(Frames(viewer, 1)); }
            row.AddRange(Frames(viewer, 50));
            int last = row.FindLastIndex(d => Math.Abs(d - (start + 3 * Step)) > pixel / 2);
            var moving = row.Take(last + 1).ToList();
            // Never back, and no stop on the way: a frame that comes a fraction of a millisecond after the last (an off-screen
            // window's frames are not even) may move the list less than a pixel, but not three frames in a row.
            bool stopped = Enumerable.Range(2, Math.Max(0, moving.Count - 2)).Any(i => moving[i] == moving[i - 1] && moving[i - 1] == moving[i - 2]);
            Check(moving.Zip(moving.Skip(1)).All(p => p.Second >= p.First) && !stopped, $"notches in a row make one motion ({string.Join(", ", moving.Select(d => (d - start).ToString("0.#")))})");
            Check(Math.Abs(row[^1] - (start + 3 * Step)) <= pixel / 2, $"three notches end three steps on ({row[^1] - start:0.##})");

            // A touchpad: parts of a notch follow at once.
            start = viewer.VerticalOffset;
            Wheel(below, -30); viewer.UpdateLayout();
            Check(!WheelGlide.NeedsFullRate, "precision input does not start a frame request");
            Check(Math.Abs(viewer.VerticalOffset - (start + Step / 4)) <= pixel / 2, $"a touchpad's delta moves the list at once ({viewer.VerticalOffset - start:0.##})");
            var after = Frames(viewer, 5);
            Check(after.All(d => Math.Abs(d - after[0]) < .01), "a touchpad's delta starts no motion of its own");
            start = viewer.VerticalOffset;
            for (int i = 0; i < 10; i++) { Wheel(below, -1); viewer.UpdateLayout(); }
            Check(Math.Abs(viewer.VerticalOffset - (start + 10 * Step / 120)) <= pixel / 2, $"deltas under half a pixel add up ({viewer.VerticalOffset - start:0.##})");
            // A whole notch in the middle of a swipe is the swipe's.
            start = viewer.VerticalOffset;
            Wheel(below, -120); viewer.UpdateLayout();
            Check(Math.Abs(viewer.VerticalOffset - (start + Step)) <= pixel / 2, "a whole notch amid a swipe follows at once");
            Thread.Sleep(350);

            // A list inside keeps the wheel.
            viewer.ScrollToVerticalOffset(0); viewer.UpdateLayout();
            Frames(viewer, 2);
            var held = Wheel((Border)inner.Content, -120);
            var still = Frames(viewer, 10);
            Check(!held && still.All(d => d == 0), "a list inside that can scroll keeps the wheel");

            // Moved by something else during a glide.
            Wheel(below, -120);
            Frames(viewer, 2);
            double before = viewer.VerticalOffset;
            viewer.ScrollToVerticalOffset(1000); viewer.UpdateLayout();
            var moved = Frames(viewer, 40);
            Check(moved[^1] > 1000 && moved[^1] <= 1000 + Step - before + pixel, $"a glide goes on from where something else put the list ({moved[^1]:0.##})");

            Wheel(below, -120);
            window.Content = null;
            Frames(viewer, 2);
            Check(!WheelGlide.NeedsFullRate, "unloading a moving list releases its frame request");
        }
        finally { window.Close(); }
        Console.WriteLine(failures == 0 ? "wheel glide: all pass" : $"wheel glide: {failures} failed");
        return failures == 0 ? 0 : 1;
    }

    // Sends a wheel message to `target` as WPF does: the preview from the window in, then the wheel from the target out. Whether
    // the outer list took it.
    private static bool Wheel(UIElement target, int delta)
    {
        int time = Environment.TickCount;
        var preview = new MouseWheelEventArgs(Mouse.PrimaryDevice, time, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent };
        target.RaiseEvent(preview);
        return preview.Handled;
    }

    // The list's offset after each of the next `count` frames: frames, not Rendering events (one frame raises it more than once
    // at times, and the next call must not count the frame the last one ended in again).
    private static TimeSpan seen = TimeSpan.MinValue;
    private static List<double> Frames(ScrollViewer viewer, int count)
    {
        var offsets = new List<double>();
        var frame = new DispatcherFrame();
        void Rendered(object? s, EventArgs e)
        {
            var at = ((RenderingEventArgs)e).RenderingTime;
            if (at == seen) return;
            seen = at;
            // After the glide's own Rendering handler: the layout that takes its offset comes after every Rendering handler.
            viewer.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                viewer.UpdateLayout();
                offsets.Add(viewer.VerticalOffset);
                if (offsets.Count >= count) { CompositionTarget.Rendering -= Rendered; frame.Continue = false; }
            });
        }
        CompositionTarget.Rendering += Rendered;
        Dispatcher.PushFrame(frame);
        return offsets;
    }
}
