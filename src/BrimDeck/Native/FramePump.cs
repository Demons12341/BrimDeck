using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Threading;

namespace BrimDeck.Native;

// Paces WPF's frames with the display while something moves.
// Drawn without Direct3D (Direct3D9Block), WPF has no vertical blank to wait for: between two frames of an animation it waits on a
// DispatcherTimer (MediaContext._promoteRenderOpToInput after its fixed 10 ms, or _estimatedNextVSyncTimer), and a dispatcher
// timer is a window timer, which Windows fires on its 15.6 ms clock tick. The frames of every animation then come 15 to 16 ms
// apart, sometimes 31, whatever the display's rate. The pump waits for the desktop compositor's own frames on a thread of its
// own (DwmFlush) and, at each, does what those timers would do later: the frame WPF has waiting is drawn at once.
// It runs only while WPF waits for such a timer and stops a few frames after the last one. Should WPF's internals not be found
// (another version), it does nothing and WPF paces itself as before.
internal static class FramePump
{
    private static Dispatcher? _dispatcher;
    private static object? _context;
    private static FieldInfo? _renderOp, _toInput, _toRender, _vsyncTimer;
    private static MethodInfo? _vsyncExpired;
    private static FieldInfo? _smoothing;
    private static Action? _kick;
    // The running pump's number, 0 when none runs. Stop clears it at once, but the old thread may still be waiting in DwmFlush
    // when the next Start comes: it ends as soon as it finds its own number gone, so two pumps never run together.
    private static int _running, _pending, _idle, _pumps;
    private static bool _timerRaised;

    // 0 off, 1 the pump, 2 the pump and a 1 ms system timer while it runs, 3 the 1 ms timer alone (trial comparison),
    // 4 the pump without WPF's interlocked presentation. Interlocked, WPF waits for the composition thread to report each frame
    // presented, and each time an animation starts after a rest it enters that mode again and waits, on the interface thread,
    // until the composition thread has drawn all it has (MediaContext.NotifySyncModeStatus, Channel.SyncFlush): 20 to 35 ms
    // on an idle machine and 60 to 170 ms on a busy one, a few frames into every opening, closing and notice. Without it the
    // interface thread hands each frame over and goes on.
    // 5 as 4, but not on every frame of a fast display: on every second frame at 120 to 165 Hz, every third at 240 Hz, so that
    // frames come 60 to 100 times a second, evenly spaced (Every). At 60 to 100 Hz that is every frame: every second one there
    // would be 30 a second, with WPF's own late timers filling in between.
    public static int Mode { get; private set; }
    // Milliseconds between the compositor's frames, as the pump last measured them; 0 before it has.
    private static double _period;
    // A second switch can start while the first is moving. A deadline also expires if
    // the control is unloaded or its animation is replaced before it completes.
    private static long _switchUntil;
    internal static void FollowSwitch(int milliseconds) => Volatile.Write(ref _switchUntil, Environment.TickCount64 + milliseconds);
    internal static int Every(double period)
    {
        bool fast = WheelGlide.NeedsFullRate || Environment.TickCount64 < Volatile.Read(ref _switchUntil);
        return period > 0 ? Math.Max(1, (int)Math.Floor((fast ? 6.25 : 12.5) / period + .55)) : 1;
    }
    public static bool Found => _context is not null && _renderOp is not null && _toInput is not null && _toRender is not null;

    public static void Install(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        try
        {
            var type = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaContext");
            const BindingFlags inside = BindingFlags.Instance | BindingFlags.NonPublic, shared = BindingFlags.Static | BindingFlags.NonPublic;
            _context = type?.GetMethod("From", shared, [typeof(Dispatcher)])?.Invoke(null, [dispatcher]);
            _renderOp = type?.GetField("_currentRenderOp", inside);
            _toInput = type?.GetField("_promoteRenderOpToInput", inside);
            _toRender = type?.GetField("_promoteRenderOpToRender", inside);
            _vsyncTimer = type?.GetField("_estimatedNextVSyncTimer", inside);
            _vsyncExpired = type?.GetMethod("EstimatedNextVSyncTimeExpired", inside);
            _smoothing = typeof(Visual).Assembly.GetType("System.Windows.Media.MediaSystem")?.GetField("s_animationSmoothing", shared);
        }
        catch (Exception ex) when (ex is TargetInvocationException or AmbiguousMatchException or ArgumentException) { _context = null; }
        _kick = Kick;
        // Every render pass is a dispatcher operation: after each, see whether WPF now waits for one of its timers.
        dispatcher.Hooks.OperationCompleted += (_, _) => { if (Mode is 1 or 2 or 4 or 5 && _running == 0 && Waiting()) Start(); };
    }

    public static void Use(int mode)
    {
        Mode = Found ? mode : 0;
        if (Mode is 4 or 5 && _smoothing is null) Mode = 1;
        try { _smoothing?.SetValue(null, Mode is not (4 or 5)); } catch (Exception ex) when (ex is FieldAccessException or ArgumentException) { }
        Raise(Mode == 3);
    }

    private static bool Waiting()
    {
        if (_context is null) return false;
        return _renderOp!.GetValue(_context) is DispatcherOperation && ((DispatcherTimer)_toInput!.GetValue(_context)!).IsEnabled
            || _vsyncTimer?.GetValue(_context) is DispatcherTimer { IsEnabled: true };
    }

    private static void Start()
    {
        int pump = Interlocked.Increment(ref _pumps);
        if (pump == 0) pump = Interlocked.Increment(ref _pumps);
        if (Interlocked.CompareExchange(ref _running, pump, 0) != 0) return;
        _idle = 0;
        if (Mode == 2) Raise(true);
        var thread = new Thread(() => Run(pump)) { IsBackground = true, Name = "Frame pump", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    private static void Run(int pump)
    {
        try
        {
            var dispatcher = _dispatcher!;
            long stuck = 0, last = 0;
            int frame = 0;
            while (Volatile.Read(ref _running) == pump && !dispatcher.HasShutdownStarted)
            {
                // Returns at the compositor's next frame. Failing, or returning at once (composition paused), sleep a frame instead.
                long before = System.Diagnostics.Stopwatch.GetTimestamp();
                int result = DwmFlush();
                if (result != 0 || System.Diagnostics.Stopwatch.GetElapsedTime(before).TotalMilliseconds < 0.5) { Thread.Sleep(4); last = 0; }
                else
                {
                    // The display's rate, from the frames themselves: the panel can be on another display than the last time.
                    long now = System.Diagnostics.Stopwatch.GetTimestamp();
                    if (last != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(last, now).TotalMilliseconds is > 2 and < 40 and var apart)
                        _period = _period == 0 ? apart : _period + (apart - _period) * .25;
                    last = now;
                }
                if (Mode == 5 && ++frame % Every(_period) != 0) continue;
                // At most one kick outstanding; an interface thread that takes none for two seconds is left alone.
                if (Interlocked.Exchange(ref _pending, 1) == 0) { stuck = 0; dispatcher.BeginInvoke(DispatcherPriority.Render, _kick!); }
                else if (stuck == 0) stuck = Environment.TickCount64;
                else if (Environment.TickCount64 - stuck > 2000) break;
            }
        }
        finally { Interlocked.CompareExchange(ref _running, 0, pump); }
    }

    // On the interface thread, once for each of the compositor's frames while the pump runs.
    private static void Kick()
    {
        try
        {
            if (_context is null || Mode is not (1 or 2 or 4 or 5)) { Stop(); return; }
            bool did = false;
            if (_renderOp!.GetValue(_context) is DispatcherOperation op && ((DispatcherTimer)_toInput!.GetValue(_context)!) is { IsEnabled: true } toInput)
            {
                // What MediaContext.PostRender does for a frame asked for at once.
                op.Priority = DispatcherPriority.Render;
                toInput.Stop(); ((DispatcherTimer)_toRender!.GetValue(_context)!).Stop();
                did = true;
            }
            else if (_vsyncTimer?.GetValue(_context) is DispatcherTimer { IsEnabled: true } vsync && _vsyncExpired is not null)
            {
                // The vertical blank WPF was estimating has just passed: commit now instead of on the timer's late tick.
                vsync.Tag = null;
                _vsyncExpired.Invoke(_context, [vsync, EventArgs.Empty]);
                did = true;
            }
            if (did) _idle = 0;
            else if (++_idle > 40) Stop();
        }
        catch (Exception ex) when (ex is TargetInvocationException or InvalidOperationException or InvalidCastException) { _context = null; Stop(); }
        finally { Volatile.Write(ref _pending, 0); }
    }

    private static void Stop()
    {
        Volatile.Write(ref _running, 0);
        if (Mode == 2) Raise(false);
    }

    private static void Raise(bool on)
    {
        if (on == _timerRaised) return;
        _timerRaised = on;
        if (on) timeBeginPeriod(1); else timeEndPeriod(1);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);
}
