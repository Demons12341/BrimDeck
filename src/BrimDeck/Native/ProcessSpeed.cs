using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BrimDeck.Native;

// How fast Windows lets BrimDeck run.
// Priority: always above normal, so that a busy PC still gives the panel processor time before ordinary programs. Not "high": a
// high-priority process takes the processor from every normal one, and BrimDeck draws all the time while music plays. Programs
// BrimDeck starts get normal priority (only idle and below-normal classes pass to a child process).
// Speed (FullSpeed, 提高运行优先级): Windows sets the quality of service of a process with windows from their state: High in focus, Medium
// visible but not in focus (as the panel almost always is), Low hidden; Medium and Low may run at a lower frequency or on efficient
// cores. On, BrimDeck asks for High at all times (HighQoS); off, Windows decides again.
internal static class ProcessSpeed
{
    public static void UseAboveNormalPriority()
    {
        try { using var process = Process.GetCurrentProcess(); process.PriorityClass = ProcessPriorityClass.AboveNormal; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    public static bool UseFullSpeed(bool on)
    {
        var state = new PowerThrottlingState
        {
            Version = 1,
            // ControlMask names the mechanism this process decides; StateMask 0 turns it off. ControlMask 0 leaves it to Windows.
            ControlMask = on ? ExecutionSpeed : 0,
            StateMask = 0,
        };
        return SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>());
    }

    // What this process told Windows, for the tests: true when it asked for full speed.
    internal static bool AsksFullSpeed()
    {
        var state = new PowerThrottlingState { Version = 1 };
        return GetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<PowerThrottlingState>())
            && (state.ControlMask & ExecutionSpeed) != 0 && (state.StateMask & ExecutionSpeed) == 0;
    }

    private const int ProcessPowerThrottling = 4;
    private const uint ExecutionSpeed = 0x1;
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottlingState { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(IntPtr process, int informationClass, ref PowerThrottlingState information, uint size);
}
