using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;

namespace BrimDeck.Startup;

// The service of 开机自启动 › 高优先级, installed by BrimDeck (Native.StartupService). Windows starts it with itself, before anyone
// signs in; when an account listed in StartupKeys signs in, it starts that account's BrimDeck in the new session at once, as the
// account (its own token and environment), with AutostartSwitch. The startup apps Explorer runs come one at a time after the desktop
// is up; this does not wait for them.
// A service hears of a sign-in only when it was running before it (LPHANDLER_FUNCTION_EX, SERVICE_CONTROL_SESSIONCHANGE), so the
// sessions already signed in are looked at once when it starts: an account that signed in early, or the user who just installed it
// (whose BrimDeck runs already and ends the second start quietly).
internal static class Program
{
    public static int Main()
    {
        ServiceBase.Run(new LaunchService());
        return 0;
    }
}

internal sealed class LaunchService : ServiceBase
{
    public LaunchService()
    {
        ServiceName = StartupKeys.ServiceName;
        CanStop = true;
        CanShutdown = true;
        CanHandleSessionChangeEvent = true;
        AutoLog = false;
    }

    protected override void OnStart(string[] args) => ThreadPool.QueueUserWorkItem(_ =>
    {
        foreach (var session in Sessions()) Launcher.Start(session, "started");
    });

    // Handled off the service's control thread, which must answer at once.
    protected override void OnSessionChange(SessionChangeDescription change)
    {
        if (change.Reason != SessionChangeReason.SessionLogon) return;
        int session = change.SessionId;
        ThreadPool.QueueUserWorkItem(_ => Launcher.Start(session, "sign-in"));
    }

    private static List<int> Sessions()
    {
        var sessions = new List<int>();
        if (!Native.WTSEnumerateSessionsW(IntPtr.Zero, 0, 1, out var list, out int count)) return sessions;
        try
        {
            int size = Marshal.SizeOf<Native.SessionInfo>();
            for (int i = 0; i < count; i++)
                if (Marshal.PtrToStructure<Native.SessionInfo>(list + i * size) is { SessionId: > 0 } info) sessions.Add(info.SessionId);
        }
        finally { Native.WTSFreeMemory(list); }
        return sessions;
    }
}

internal static class Launcher
{
    private static readonly object LogLock = new();

    // Starts BrimDeck in the session when its account is registered. A session nobody has signed in to (the sign-in screen) has no
    // token and is passed over.
    public static void Start(int session, string reason)
    {
        if (!Native.WTSQueryUserToken(session, out var user)) return;
        IntPtr token = IntPtr.Zero, environment = IntPtr.Zero, desktop = IntPtr.Zero;
        try
        {
            string? sid;
            using (var identity = new WindowsIdentity(user)) sid = identity.User?.Value;
            if (sid is null || StartupKeys.ExecutableFor(sid) is not { } exe) return;
            if (!Native.DuplicateTokenEx(user, MaximumAllowed, IntPtr.Zero, SecurityImpersonation, TokenPrimary, out token))
            {
                Log(reason, session, "token " + Marshal.GetLastWin32Error());
                return;
            }
            // The account's own variables (LOCALAPPDATA and the rest), not the service's; without them BrimDeck would read SYSTEM's.
            if (!Native.CreateEnvironmentBlock(out environment, token, false))
            {
                Log(reason, session, "environment " + Marshal.GetLastWin32Error());
                return;
            }
            desktop = Marshal.StringToHGlobalUni(@"winsta0\default");
            var startup = new Native.StartupInfo { Size = Marshal.SizeOf<Native.StartupInfo>(), Desktop = desktop };
            // CreateProcessAsUserW may write into the command line, so it gets a buffer of its own rather than a pinned string.
            var command = new System.Text.StringBuilder("\"" + exe + "\" " + StartupKeys.AutostartSwitch);
            bool started = Native.CreateProcessAsUserW(token, exe, command, IntPtr.Zero, IntPtr.Zero, false, CreateUnicodeEnvironment,
                environment, Path.GetDirectoryName(exe), ref startup, out var process);
            if (!started) { Log(reason, session, "start " + Marshal.GetLastWin32Error()); return; }
            Native.CloseHandle(process.Thread);
            Native.CloseHandle(process.Process);
            Log(reason, session, "started " + process.ProcessId + " " + exe);
        }
        finally
        {
            if (desktop != IntPtr.Zero) Marshal.FreeHGlobal(desktop);
            if (environment != IntPtr.Zero) Native.DestroyEnvironmentBlock(environment);
            if (token != IntPtr.Zero) Native.CloseHandle(token);
            Native.CloseHandle(user);
        }
    }

    // launch.log beside the service in Program Files: when each start happened, for a look at how early BrimDeck came. Kept short.
    private static void Log(string reason, int session, string result)
    {
        lock (LogLock)
        {
            try
            {
                string path = Path.Combine(AppContext.BaseDirectory, "launch.log");
                var lines = File.Exists(path) ? File.ReadAllLines(path).TakeLast(49).ToList() : [];
                lines.Add($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {reason} session {session}: {result}");
                File.WriteAllLines(path, lines);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private const uint MaximumAllowed = 0x02000000, CreateUnicodeEnvironment = 0x00000400;
    private const int SecurityImpersonation = 2, TokenPrimary = 1;
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)]
    public struct SessionInfo { public int SessionId; public IntPtr WinStationName; public int State; }

    [StructLayout(LayoutKind.Sequential)]
    public struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved, Desktop, Title;
        public int X, Y, Width, Height, CountX, CountY, FillAttribute, Flags;
        public short ShowWindow, Reserved2;
        public IntPtr Reserved3, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ProcessInformation { public IntPtr Process, Thread; public int ProcessId, ThreadId; }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    public static extern bool WTSEnumerateSessionsW(IntPtr server, int reserved, int version, out IntPtr sessions, out int count);
    [DllImport("wtsapi32.dll")] public static extern void WTSFreeMemory(IntPtr memory);
    [DllImport("wtsapi32.dll", SetLastError = true)] public static extern bool WTSQueryUserToken(int session, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)]
    public static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int level, int type, out IntPtr duplicate);
    [DllImport("userenv.dll", SetLastError = true)] public static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);
    [DllImport("userenv.dll")] public static extern bool DestroyEnvironmentBlock(IntPtr environment);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern bool CreateProcessAsUserW(IntPtr token, string application, System.Text.StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes,
        bool inheritHandles, uint flags, IntPtr environment, string? directory, ref StartupInfo startup, out ProcessInformation information);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
}
