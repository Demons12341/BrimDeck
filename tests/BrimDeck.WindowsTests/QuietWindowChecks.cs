using System.Runtime.InteropServices;
using System.Windows.Threading;
using BrimDeck.Native;

// A minimized window of another thread, put on the desktop unseen and minimized again (QuietWindow), as a reply to WeChat does.
internal static class QuietWindowChecks
{
    public static void Run(Action<string, bool> check)
    {
        nint handle = 0; Dispatcher? owner = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            // A plain window: WPF's own takes the layered style off again.
            handle = CreateWindowEx(0, "Static", "", 0x00CF0000, 100, 100, 420, 320, 0, 0, 0, 0);
            ShowWindow(handle, 7);
            owner = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
            DestroyWindow(handle);
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if (!ready.Wait(5000)) { check("quiet window: the test window opens", false); return; }
        try
        {
            nint style = GetWindowLongPtr(handle, -20);
            using (var quiet = QuietWindow.Show(handle, TimeSpan.FromSeconds(3)))
            {
                bool clear = GetLayeredWindowAttributes(handle, out _, out byte alpha, out _) && alpha == 0;
                check("quiet window: a minimized window is shown, transparent and not in front", quiet is not null && !IsIconic(handle) && clear && GetForegroundWindow() != handle);
                check("quiet window: a window that is not minimized is left alone", QuietWindow.Show(handle, TimeSpan.FromSeconds(1)) is null && !IsIconic(handle));
            }
            check("quiet window: it is minimized and as it was afterwards", IsIconic(handle) && GetWindowLongPtr(handle, -20) == style && GetForegroundWindow() != handle);
            SetWindowLongPtr(handle, -20, style | 0x80020); SetLayeredWindowAttributes(handle, 0, 0, 2);
            QuietWindow.Mend(handle);
            check("quiet window: one left transparent is made visible again", GetWindowLongPtr(handle, -20) == style);
        }
        finally { owner?.InvokeShutdown(); thread.Join(3000); }
    }

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int ex, string kind, string title, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);
}
