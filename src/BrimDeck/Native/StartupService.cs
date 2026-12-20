using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using BrimDeck.Core;
using BrimDeck.Startup;
using Microsoft.Win32;

namespace BrimDeck.Native;

// 开机自启动 › 高优先级: the startup service (src/BrimDeck.Startup), which Windows starts with itself and which starts BrimDeck as soon
// as a registered account signs in. BrimDeck sets it up with one administrator prompt (BrimDeck started elevated with ElevatedSwitch)
// and takes it down with another. The service runs as SYSTEM, so it is copied from beside BrimDeck.exe to Program Files, which only
// administrators may change: BrimDeck itself sits in the user's own folders, where anything the user runs could replace it.
// Each account that picks high priority is listed by its SID (StartupKeys); the service is removed with the last of them.
internal static class StartupService
{
    internal const string ElevatedSwitch = "--startup-service";
    // The uninstaller, run as the user: takes this account off the service, with the administrator prompt, when it is on it.
    internal const string UninstallSwitch = "--remove-startup-service";

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), StartupKeys.FolderName);
    public static string ServiceExe => Path.Combine(Folder, StartupKeys.ExeName);

    private static string Sid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User?.Value ?? throw new IOException(Loc.T("无法确定当前 Windows 账户。", "The current Windows account could not be determined."));
    }

    public static bool Registered()
    {
        try { return StartupKeys.Registered(Sid()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    // Where BrimDeck.exe is now, for the service to start (StartupKeys.ExecutableFor). Needs no approval.
    public static void KeepPath(string executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(StartupKeys.UserKey, true);
        key.SetValue(StartupKeys.PathValue, executable, RegistryValueKind.String);
    }

    public static async Task InstallAsync(string executable)
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, StartupKeys.ExeName)))
            throw new IOException(Loc.T("BrimDeck 目录中没有 BrimDeck.Startup.exe", "BrimDeck.Startup.exe is missing from the BrimDeck folder"));
        KeepPath(executable);
        await RunElevatedAsync(["install", Sid(), executable, Loc.T("BrimDeck 启动服务", "BrimDeck Startup Service"),
            Loc.T("登录 Windows 时立即启动 BrimDeck（BrimDeck 设置 › 开机自启动 › 高优先级）。",
                "Starts BrimDeck as soon as you sign in to Windows (BrimDeck Settings › Start with Windows › High priority).")]);
    }

    public static async Task RemoveAsync()
    {
        await RunElevatedAsync(["remove", Sid()]);
        Registry.CurrentUser.DeleteSubKeyTree(StartupKeys.UserKey, false);
    }

    // UninstallSwitch. Exit codes: 0 nothing left of this account, 1 the prompt refused or the removal failed.
    public static int RemoveForUninstall()
    {
        if (!Registered()) return 0;
        try { RemoveAsync().GetAwaiter().GetResult(); return 0; }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException) { return 1; }
    }

    private static async Task RunElevatedAsync(string[] arguments)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" };
        info.ArgumentList.Add(ElevatedSwitch);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        Process? process;
        try { process = Process.Start(info); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new InvalidOperationException(Loc.T("未取得管理员权限", "Administrator rights were not given")); }
        using (process)
        {
            if (process is null) throw new InvalidOperationException(Loc.T("无法以管理员身份运行", "Could not run as administrator"));
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            // Callers take InvalidOperationException as "not done"; a prompt left open past the time is one.
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { throw new InvalidOperationException(Loc.T("无法完成设置", "Could not finish the setup")); }
            if (process.ExitCode != 0) throw new InvalidOperationException(process.ExitCode switch
            {
                3 => Loc.T("BrimDeck 目录中没有 BrimDeck.Startup.exe", "BrimDeck.Startup.exe is missing from the BrimDeck folder"),
                5 => Loc.T("无法注册服务", "Could not register the service"),
                _ => Loc.T("无法完成设置", "Could not finish the setup")
            });
        }
    }

    // The elevated instance: "install <SID> <BrimDeck.exe> <display name> <description>" or "remove <SID>". The SID is the account
    // that asked: a standard account's prompt is answered by an administrator, and the elevated BrimDeck then runs as that one.
    // Exit codes: 0 done, 2 bad arguments, 3 no service beside BrimDeck.exe, 5 the service manager refused, 1 anything else.
    public static int RunElevated(string[] arguments)
    {
        try
        {
            switch (arguments)
            {
                case ["install", var sid, var exe, var display, var description] when IsSid(sid) && StartupKeys.Usable(exe):
                    return Install(sid, exe, display, description);
                case ["remove", var sid] when IsSid(sid): Remove(sid); return 0;
                default: return 2;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException or System.Security.SecurityException)
        {
            Debug.WriteLine(ex);
            return ex is Win32Exception ? 5 : 1;
        }
    }

    private static bool IsSid(string text)
    {
        try { _ = new SecurityIdentifier(text); return true; }
        catch (ArgumentException) { return false; }
    }

    private static int Install(string sid, string exe, string display, string description)
    {
        string source = Path.Combine(AppContext.BaseDirectory, StartupKeys.ExeName);
        if (!File.Exists(source)) return 3;
        StopService();
        Directory.CreateDirectory(Folder);
        string copy = ServiceExe + ".new";
        File.Copy(source, copy, true);
        File.Move(copy, ServiceExe, true);
        using (var machine = StartupKeys.Machine())
        using (var users = machine.CreateSubKey(StartupKeys.UsersKey, true))
            users.SetValue(sid, exe, RegistryValueKind.String);
        Register(display, description);
        // Started now, so that it is running before the next sign-in without a restart. It looks at the sessions signed in already,
        // and this account's BrimDeck, which runs, ends the second start quietly.
        using var service = new ServiceController(StartupKeys.ServiceName);
        service.Start();
        service.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
        return 0;
    }

    private static void Remove(string sid)
    {
        using var machine = StartupKeys.Machine();
        using (var users = machine.OpenSubKey(StartupKeys.UsersKey, true))
        {
            users?.DeleteValue(sid, false);
            if (users is not null && users.ValueCount > 0) return;
        }
        StopService();
        IntPtr manager = OpenSCManagerW(null, null, ScManagerAll);
        if (manager == IntPtr.Zero) throw new Win32Exception();
        try
        {
            IntPtr service = OpenServiceW(manager, StartupKeys.ServiceName, Delete);
            if (service != IntPtr.Zero) { DeleteService(service); CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
        for (int attempt = 0; attempt < 10 && Directory.Exists(Folder); attempt++)
        {
            try { Directory.Delete(Folder, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Thread.Sleep(300); }
        }
        machine.DeleteSubKeyTree(Path.GetDirectoryName(StartupKeys.UsersKey)!, false);
        using var brimDeck = machine.OpenSubKey(@"SOFTWARE\BrimDeck");
        if (brimDeck is { SubKeyCount: 0, ValueCount: 0 }) { brimDeck.Dispose(); machine.DeleteSubKey(@"SOFTWARE\BrimDeck", false); }
    }

    private static void StopService()
    {
        try
        {
            using var service = new ServiceController(StartupKeys.ServiceName);
            if (service.Status != ServiceControllerStatus.Stopped) { service.Stop(); service.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or System.ServiceProcess.TimeoutException) { }
    }

    // Its own process, started with Windows (not delayed), as LocalSystem, which alone may take a signed-in account's token.
    private static void Register(string display, string description)
    {
        IntPtr manager = OpenSCManagerW(null, null, ScManagerAll);
        if (manager == IntPtr.Zero) throw new Win32Exception();
        try
        {
            string command = "\"" + ServiceExe + "\"";
            IntPtr service = OpenServiceW(manager, StartupKeys.ServiceName, ServiceAll);
            bool made = service == IntPtr.Zero;
            if (made) service = CreateServiceW(manager, StartupKeys.ServiceName, display, ServiceAll, OwnProcess, AutoStart, ErrorNormal, command, null, IntPtr.Zero, null, null, null);
            if (service == IntPtr.Zero) throw new Win32Exception();
            try
            {
                if (!made && !ChangeServiceConfigW(service, OwnProcess, AutoStart, ErrorNormal, command, null, IntPtr.Zero, null, null, null, display))
                    throw new Win32Exception();
                var text = new ServiceDescription { Description = Marshal.StringToHGlobalUni(description) };
                try { ChangeServiceConfig2W(service, ServiceConfigDescription, ref text); }
                finally { Marshal.FreeHGlobal(text.Description); }
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(manager); }
    }

    private const uint ScManagerAll = 0xF003F, ServiceAll = 0xF01FF, Delete = 0x10000, OwnProcess = 0x10, AutoStart = 2, ErrorNormal = 1, ServiceConfigDescription = 1;
    [StructLayout(LayoutKind.Sequential)] private struct ServiceDescription { public IntPtr Description; }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManagerW(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenServiceW(IntPtr manager, string name, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateServiceW(IntPtr manager, string name, string display, uint access, uint type, uint start, uint error, string command,
        string? group, IntPtr tag, string? dependencies, string? account, string? password);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfigW(IntPtr service, uint type, uint start, uint error, string command, string? group, IntPtr tag,
        string? dependencies, string? account, string? password, string display);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool ChangeServiceConfig2W(IntPtr service, uint level, ref ServiceDescription information);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool CloseServiceHandle(IntPtr handle);
}
