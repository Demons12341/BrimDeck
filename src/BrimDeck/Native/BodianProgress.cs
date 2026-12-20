using System.Runtime.InteropServices;
using System.Text;
using Accessibility;

namespace BrimDeck.Native;

// Bodian Music's progress bar, read through the accessibility tree its Flutter view builds once a client asks for it (MSAA,
// OBJID_CLIENT on the FLUTTERVIEW window; the first ask finds the tree empty, a later one full). The bar is the slider along the
// bottom of the window, valued in whole percent ("54%"), and Flutter raises EVENT_OBJECT_VALUECHANGE each time the value changes
// (measured 2026-12-17 on 1.1.7: once a percent while it plays, and on a seek), so the value is read once and then waited for, not
// polled. Building the tree costs the player nothing that could be measured: playing, it used 46% of a core before and 33% after.
// The hook runs out of context on a thread of its own, which pumps the messages that deliver it.
// The bar takes no value through the tree (its sliders only report one), but it takes a click: a left click posted to the view at a
// point of the bar moves the song there, as a click of the mouse does, without moving the pointer or bringing the window up
// (measured 2026-12-17 on 1.1.7: clicks at 25%, 60% and 80% of the bar moved it to 25%, 60% and 80%, and from a click at 50% the
// bar reached 51% 1.2 seconds into playing, within 0.2 seconds of where it should; it worked playing and paused, with the window
// covered, hidden in the tray and minimized, where the tree is not updated until it is shown again but the song moves at once).
internal sealed class BodianProgress : IDisposable
{
    private const uint ObjectValueChange = 0x800E, OutOfContext = 0, ClientObject = 0xFFFFFFFC;
    private const int RoleSlider = 51, MaxNodes = 3000, WmQuit = 0x0012, WmSeek = 0x8001;
    private const int WmMouseMove = 0x0200, WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmMouseLeave = 0x02A3, LeftButton = 1;
    private static Guid _accessible = typeof(IAccessible).GUID;

    private readonly int _pid;
    private readonly Action<int, DateTimeOffset> _changed;
    private readonly WinEventProc _callback;
    private readonly Thread _thread;
    private volatile bool _stop;
    private uint _threadId;
    // Seeks asked for, done on the thread that owns the tree: the share of the song, and whether the click was posted.
    private readonly System.Collections.Concurrent.ConcurrentQueue<(double Fraction, TaskCompletionSource<bool> Done)> _seeks = new();

    public BodianProgress(int pid, Action<int, DateTimeOffset> changed)
    {
        _pid = pid; _changed = changed; _callback = OnEvent;
        _thread = new Thread(Run) { IsBackground = true, Name = "Bodian progress" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        nint hook = SetWinEventHook(ObjectValueChange, ObjectValueChange, 0, _callback, (uint)_pid, 0, OutOfContext);
        try
        {
            // The tree is built a moment after it is first asked for: the bar is looked for for a few seconds.
            for (int attempt = 0; attempt < 20 && !_stop; attempt++)
            {
                // The tree belongs to the player: a call into it that fails while it is being built is asked again.
                int? percent = null;
                try { percent = ReadBar(); } catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException) { }
                if (percent is { } read) { _changed(read, DateTimeOffset.UtcNow); break; }
                for (long until = Environment.TickCount64 + 250; Environment.TickCount64 < until && !_stop;)
                {
                    while (PeekMessage(out var pending, 0, 0, 0, 1)) { if (pending.Message == WmQuit) return; DispatchMessage(ref pending); }
                    Seek();
                    Thread.Sleep(25);
                }
            }
            while (!_stop)
            {
                Seek();
                if (GetMessage(out var message, 0, 0, 0) <= 0) break;
                DispatchMessage(ref message);
            }
        }
        catch { }
        finally
        {
            if (hook != 0) UnhookWinEvent(hook);
            _ended = true;
            Refuse();
        }
    }

    // Moves the song to the share fraction of it; false when the bar or its window was not found or the click could not be posted
    // (a player run as administrator refuses it).
    public Task<bool> SeekAsync(double fraction)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_stop) { done.SetResult(false); return done.Task; }
        _seeks.Enqueue((Math.Clamp(fraction, 0, 1), done));
        // The thread has ended (the player closed, or a call into it failed): nobody is left to take the seek.
        if (_ended) Refuse();
        else if (_threadId != 0) PostThreadMessage(_threadId, WmSeek, 0, 0);
        return done.Task;
    }

    private volatile bool _ended;
    private void Refuse() { while (_seeks.TryDequeue(out var left)) left.Done.TrySetResult(false); }

    private void Seek()
    {
        while (_seeks.TryDequeue(out var seek))
        {
            bool sent = false;
            try { sent = Click(seek.Fraction); } catch { }
            seek.Done.TrySetResult(sent);
        }
    }

    // A click at the point of the bar for the share: pressed and let go where the pointer is said to be, which then leaves the
    // view again, so the player shows no pointer over its bar.
    private bool Click(double fraction)
    {
        if (Locate() is not (var view, var bar)) return false;
        bar.accLocation(out int left, out int y, out int width, out int height, 0);
        var point = new Point { X = left + Math.Clamp((int)Math.Round(width * fraction), 0, width - 1), Y = y + height / 2 };
        if (!ScreenToClient(view, ref point)) return false;
        nint at = (nint)(((point.Y & 0xFFFF) << 16) | (point.X & 0xFFFF));
        return PostMessage(view, WmMouseMove, 0, at) && PostMessage(view, WmLButtonDown, LeftButton, at) && PostMessage(view, WmLButtonUp, 0, at)
            && PostMessage(view, WmMouseLeave, 0, 0);
    }

    private void OnEvent(nint hook, uint ev, nint window, int objectId, int childId, uint thread, uint time)
    {
        try
        {
            if (AccessibleObjectFromEvent(window, objectId, childId, out var accessible, out var child) != 0 || accessible is not IAccessible element) return;
            if (Bar(element, child) is { } percent) _changed(percent, DateTimeOffset.UtcNow);
        }
        catch { }
    }

    // The bar's percent, or null for another element: the progress bar is the slider as wide as the player bar, which a volume
    // slider is not.
    private static int? Bar(IAccessible element, object child)
    {
        if (element.get_accRole(child) is not int role || role != RoleSlider) return null;
        element.accLocation(out _, out _, out int width, out int height, child);
        if (width < 200 || width < height * 8) return null;
        return element.get_accValue(child) is string value && value.EndsWith('%') && int.TryParse(value.AsSpan(0, value.Length - 1), out int percent)
            && percent is >= 0 and <= 100 ? percent : null;
    }

    private int? ReadBar() => Locate() is (_, var bar) ? Bar(bar, 0) : null;

    // The bar and the view it is in: the player's windows other than the main one (its desktop lyric) have none.
    private (nint View, IAccessible Bar)? Locate()
    {
        foreach (var view in Views())
        {
            if (AccessibleObjectFromWindow(view, ClientObject, ref _accessible, out var root) != 0 || root is not IAccessible top) continue;
            int nodes = 0;
            if (FindBar(top, 0, ref nodes) is { } bar) return (view, bar);
        }
        return null;
    }

    // The bar sits near the end of the tree, so children are searched last first.
    private static IAccessible? FindBar(IAccessible parent, int depth, ref int nodes)
    {
        if (depth > 40 || nodes > MaxNodes) return null;
        int count = parent.accChildCount;
        if (count <= 0) return null;
        var children = new object[count];
        if (AccessibleChildren(parent, 0, count, children, out int got) != 0) return null;
        for (int i = got - 1; i >= 0; i--)
        {
            nodes++;
            if (children[i] is not IAccessible element) continue;
            try
            {
                if (Bar(element, 0) is not null) return element;
                if (FindBar(element, depth + 1, ref nodes) is { } found) return found;
            }
            catch (COMException) { }
        }
        return null;
    }

    // The FLUTTERVIEW children of the player's windows.
    private List<nint> Views()
    {
        var found = new List<nint>();
        var name = new StringBuilder(64);
        EnumWindows((window, _) =>
        {
            if (GetWindowThreadProcessId(window, out int owner) == 0 || owner != _pid) return true;
            EnumChildWindows(window, (child, _) =>
            {
                name.Clear();
                if (GetClassName(child, name, name.Capacity) > 0 && name.ToString() == "FLUTTERVIEW") found.Add(child);
                return true;
            }, 0);
            return true;
        }, 0);
        return found;
    }

    public void Dispose()
    {
        _stop = true;
        if (_threadId != 0) PostThreadMessage(_threadId, WmQuit, 0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Msg { public nint Window; public int Message; public nint WParam, LParam; public uint Time; public int X, Y; }
    private delegate void WinEventProc(nint hook, uint ev, nint window, int objectId, int childId, uint thread, uint time);
    private delegate bool EnumProc(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint min, uint max, nint module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] private static extern int GetMessage(out Msg message, nint window, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out Msg message, nint window, uint min, uint max, uint remove);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref Msg message);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, int message, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref Point point);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint window, int message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, EnumProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromWindow(nint window, uint objectId, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object accessible);
    [DllImport("oleacc.dll")] private static extern int AccessibleObjectFromEvent(nint window, int objectId, int childId, [MarshalAs(UnmanagedType.Interface)] out object accessible, [MarshalAs(UnmanagedType.Struct)] out object child);
    [DllImport("oleacc.dll")] private static extern int AccessibleChildren(IAccessible parent, int start, int count, [Out] object[] children, out int obtained);
}
