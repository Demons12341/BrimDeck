using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BrimDeck.Native;

// Another program's minimized window, put back on the desktop for a moment without being seen or coming to the front, so that
// clicks posted to it work: it is made fully transparent and let through by the pointer, then shown without being activated.
// Dispose minimizes it again and takes the transparency off. When the user has gone to that program meanwhile, its window is
// left open and only becomes visible. Tried on WeChat 4.2.1.11 (2026-12-23): its controls have their places about 250 ms after
// Show, and the window in front stays the same all the while. Made and disposed on a worker thread: it waits.
internal sealed class QuietWindow : IDisposable
{
    // Minimizing is animated; the window stays transparent until that is over.
    private const int AnimationMs = 300;
    private static readonly TimeSpan MinimizeWait = TimeSpan.FromSeconds(1);
    // The one shown now; one reply is sent at a time (WeChatSource).
    private static QuietWindow? s_shown;
    private readonly nint _window;
    private readonly nint _style;
    private WINDOWPLACEMENT _placement;
    private int _disposed;

    private QuietWindow(nint window, nint style, WINDOWPLACEMENT placement) { _window = window; _style = style; _placement = placement; }

    // Null when it cannot be done: the window is not minimized, hangs, is already layered by its own program, or refuses.
    public static QuietWindow? Show(nint window, TimeSpan limit)
    {
        if (!IsIconic(window) || IsHungAppWindow(window)) return null;
        nint style = GetWindowLongPtr(window, GWL_EXSTYLE);
        var placement = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if ((style & WS_EX_LAYERED) != 0 || !GetWindowPlacement(window, ref placement)) return null;
        var quiet = new QuietWindow(window, style, placement);
        Volatile.Write(ref s_shown, quiet);
        SetWindowLongPtr(window, GWL_EXSTYLE, style | Veil);
        // Never shown unless it is transparent by now.
        if (SetLayeredWindowAttributes(window, 0, 0, LWA_ALPHA) && Veiled(window) && ShowWindowAsync(window, SW_SHOWNOACTIVATE))
        {
            var wait = Stopwatch.StartNew();
            while (IsIconic(window) && wait.Elapsed < limit) Thread.Sleep(20);
            if (!IsIconic(window)) return quiet;
        }
        quiet.Dispose();
        return null;
    }

    // Makes a window visible again that a BrimDeck which ended in the middle left transparent.
    public static void Mend(nint window)
    {
        if (Veiled(window)) SetWindowLongPtr(window, GWL_EXSTYLE, GetWindowLongPtr(window, GWL_EXSTYLE) & ~Veil);
    }

    // Ends the one still shown when BrimDeck exits while its worker thread is held up. A window that hangs is left to Mend, as
    // the calls would wait for it.
    public static void EndShown()
    {
        if (Volatile.Read(ref s_shown) is { } quiet && !IsHungAppWindow(quiet._window)) quiet.Dispose();
    }

    private static bool Veiled(nint window)
        => (GetWindowLongPtr(window, GWL_EXSTYLE) & Veil) == Veil && GetLayeredWindowAttributes(window, out _, out byte alpha, out uint flags) && (flags & LWA_ALPHA) != 0 && alpha == 0;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        GetWindowThreadProcessId(_window, out uint own);
        GetWindowThreadProcessId(GetForegroundWindow(), out uint front);
        if (own != front || own == 0)
        {
            // The placement it had also says whether it opens maximized; the call does not wait for the window's thread.
            _placement.Show = SW_SHOWMINNOACTIVE; _placement.Flags |= WPF_ASYNCWINDOWPLACEMENT;
            if (SetWindowPlacement(_window, ref _placement))
            {
                var wait = Stopwatch.StartNew();
                while (!IsIconic(_window) && wait.Elapsed < MinimizeWait) Thread.Sleep(20);
                Thread.Sleep(AnimationMs);
            }
        }
        SetWindowLongPtr(_window, GWL_EXSTYLE, _style);
        Interlocked.CompareExchange(ref s_shown, null, this);
    }

    private const int GWL_EXSTYLE = -20, SW_SHOWNOACTIVATE = 4, SW_SHOWMINNOACTIVE = 7, WPF_ASYNCWINDOWPLACEMENT = 4;
    private const nint WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, Veil = WS_EX_LAYERED | WS_EX_TRANSPARENT;
    private const uint LWA_ALPHA = 2;
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public RECT Normal; }
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool IsHungAppWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint window, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(nint window, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
}
