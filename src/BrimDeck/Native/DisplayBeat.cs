using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace BrimDeck.Native;

// The refreshes of the display, from the desktop compositor, for motion drawn frame by frame. WPF raises Rendering whenever it draws,
// not once for each refresh: measured on a 60 Hz display (2026-12-25), a scrolled list was drawn about 110 times a second, 2 to
// 20 ms apart, and what each refresh showed was moved by uneven times. Motion that moves once a refresh, by the time between
// refreshes, is even.
internal static unsafe class DisplayBeat
{
    // The last refresh and the time between two, in Stopwatch ticks. False when the compositor does not say.
    public static bool Last(out long at, out long period)
    {
        // DWM_TIMING_INFO is packed to the byte and 292 bytes long: its size, then at 12 qpcRefreshPeriod and at 28 qpcVBlank.
        byte* info = stackalloc byte[292];
        *(uint*)info = 292;
        at = period = 0;
        if (DwmGetCompositionTimingInfo(IntPtr.Zero, info) != 0) return false;
        period = *(long*)(info + 12);
        long blank = *(long*)(info + 28);
        if (period < Stopwatch.Frequency / 1000 || period > Stopwatch.Frequency / 20 || blank <= 0) return false;
        // The one it tells can be some refreshes back, or the coming one.
        at = blank + (long)Math.Floor((Stopwatch.GetTimestamp() - blank) / (double)period) * period;
        return true;
    }

    // Whether the display an element is on refreshes no faster than the compositor tells (it tells one display's rate): on a
    // faster one, motion in step with it would be held to the slower display's rate.
    public static bool Fits(Visual element)
    {
        if (!Last(out _, out long period) || PresentationSource.FromVisual(element) is not HwndSource source) return false;
        var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
        if (!GetMonitorInfo(MonitorFromWindow(source.Handle, 2 /* MONITOR_DEFAULTTONEAREST */), &info)) return false;
        // DEVMODEW: 220 bytes, its size at 68, dmDisplayFrequency at 184. 0 and 1 stand for the hardware's default.
        byte* mode = stackalloc byte[220];
        new Span<byte>(mode, 220).Clear();
        *(ushort*)(mode + 68) = 220;
        if (!EnumDisplaySettings(info.Device, -1 /* ENUM_CURRENT_SETTINGS */, mode)) return false;
        uint rate = *(uint*)(mode + 184);
        return rate > 1 && rate <= Stopwatch.Frequency / (double)period * 1.1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
        public fixed char Device[32];
    }
    [DllImport("dwmapi.dll")] private static extern int DwmGetCompositionTimingInfo(IntPtr window, byte* info);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(IntPtr monitor, MonitorInfo* info);
    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW")] private static extern bool EnumDisplaySettings(char* device, int mode, byte* settings);
}
