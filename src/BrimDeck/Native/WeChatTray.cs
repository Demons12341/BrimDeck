using System.Runtime.InteropServices;
using System.Text;

namespace BrimDeck.Native;

// Brings one of several running WeChats forward, on the desktop or closed to the tray. WeChat's own address (ChatRestore) cannot
// name an account and always reaches the same WeChat. A window closed to the tray cannot be shown from outside either: it stays
// blank and WeChat goes on taking it for hidden. So that WeChat is told what Windows tells it when its tray icon is clicked:
// each WeChat has a hidden window of its own for that. Tried on WeChat 4.2.1.11 with two accounts (2026-12-24): a window in the
// tray, minimized or already shown is shown afterwards, and the other WeChat stays as it is.
internal static class WeChatTray
{
    // The message WeChat asks Windows to send for its tray icon, in the form of NOTIFYICON_VERSION_4 (lParam: NIN_SELECT, icon 0).
    // A WeChat of another version that uses another number ignores this one; the caller sees that no window came.
    internal const uint IconMessage = 0x8385;
    internal const nint IconSelected = 0x0400;
    internal const string WindowClass = "WxTrayIconMessageWindowClass";
    private static readonly TimeSpan FrontWait = TimeSpan.FromMilliseconds(180), ShowWait = TimeSpan.FromSeconds(1);

    // True once the window is in front. Called within the click that asked for it, on the UI thread: until the first await
    // BrimDeck may set the foreground (AppWindowSystem.Foreground).
    public static async Task<bool> RaiseAsync(WeChatReader.Window own)
    {
        var system = new AppWindowSystem();
        // The foreground may change only a moment after it was asked for.
        if (own.Visible && (system.Foreground(own.Handle, !WeChatReader.Shown(own.Handle)) || await Until(FrontWait, () => InFront(own)))) return true;
        if (!Click(own.Pid) || !await Until(ShowWait, () => WeChatReader.Shown(own.Handle))) return false;
        return await Until(FrontWait, () => InFront(own)) || system.Foreground(own.Handle, false) || await Until(FrontWait, () => InFront(own));
    }

    // Tells the WeChat of a process that its tray icon was clicked, and lets it take the foreground. False when it has no such window.
    internal static bool Click(int pid)
    {
        nint tray = 0;
        var name = new StringBuilder(128);
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint owner);
            if (owner != (uint)pid) return true;
            name.Clear(); GetClassName(window, name, name.Capacity);
            if (!name.ToString().EndsWith(WindowClass, StringComparison.Ordinal)) return true;
            tray = window;
            return false;
        }, 0);
        if (tray == 0) return false;
        AllowSetForegroundWindow((uint)pid);
        return PostMessage(tray, IconMessage, 0, IconSelected);
    }

    private static bool InFront(WeChatReader.Window own) => WeChatReader.Shown(own.Handle) && WeChatReader.InFront(own.Pid);

    private static async Task<bool> Until(TimeSpan limit, Func<bool> done)
    {
        long start = Environment.TickCount64;
        while (!done())
        {
            if (Environment.TickCount64 - start >= limit.TotalMilliseconds) return false;
            await Task.Delay(20);
        }
        return true;
    }

    private delegate bool EnumWindowsProc(nint window, nint parameter);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(uint processId);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
