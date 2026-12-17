using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
using BrimDeck.Core;

namespace BrimDeck.Native;

// 开机自启动 (Settings › 启动与资源占用) registers BrimDeck twice:
// - a value under HKCU\...\Run, the startup entry Windows and Task Manager › Startup apps know. Explorer runs those entries one at a
//   time after sign-in and waits for each, so slow programs ahead of BrimDeck delay it (2026-12-16 on the developer's PC: 77 seconds
//   after Explorer started);
// - a Task Scheduler task with a logon trigger for the current account, which starts BrimDeck as the user signs in without waiting.
//   A task for one's own account needs no administrator rights; it runs without elevation (LeastPrivilege).
// The Run value is the setting: the task is only a faster start, kept in step in the background at every start and never reported
// when it cannot be made. Both start BrimDeck with AutostartSwitch: such a start ends quietly when BrimDeck already runs (the later
// of the two), and when the Run value is gone or switched off in Task Manager (so that switching it off there stops the task too).
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    // Task Manager › Startup apps keeps its switch here, a binary value of the Run value's name. Not documented by Microsoft; the
    // first byte is 02 (or 06) when on and 03 (or 07) when off, and no value counts as on. On the developer's PC (2026-12-16) the
    // four entries with 03 were not run at sign-in and every other one was.
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "BrimDeck";
    internal const string AutostartSwitch = "--autostart";
    // One task per Windows account: tasks share one folder for the whole PC. The uninstaller removes it through RemoveTask.
    // The Windows tests use a name of their own, so that they never touch the user's task.
    internal static string TaskName { get; set; } = "BrimDeck Startup (" + Environment.UserName + ")";
    internal const string RemoveTaskSwitch = "--remove-startup-task";
    private const int TaskCreateOrUpdate = 6, TaskLogonInteractiveToken = 3;
    // HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND): no task of that name (raised as a FileNotFoundException by the late-bound call).
    private const int TaskMissing = unchecked((int)0x80070002);
    private static readonly object TaskLock = new();

    // On: the Run value is there and not switched off in Task Manager.
    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        if (key is null || !IsEnabled(key)) return false;
        using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey);
        return !SwitchedOff(approved?.GetValue(ValueName));
    }
    internal static bool IsEnabled(RegistryKey key) => key.GetValue(ValueName) is string value && value.Length > 0;
    internal static bool SwitchedOff(object? approved) => approved is byte[] { Length: > 0 } bytes && (bytes[0] & 1) == 1;

    public static void SetEnabled(bool enabled)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(RunKey, true))
            SetEnabled(key, enabled, enabled ? Executable() : null);
        // Task Manager's switch is cleared either way: off there would keep Windows from running the value turned on here.
        using (var approved = Registry.CurrentUser.OpenSubKey(ApprovedKey, true)) approved?.DeleteValue(ValueName, false);
        KeepTask();
    }

    // At every start: an enabled Run value follows the EXE to where it is now (an installed copy replacing the old EXE), and the
    // task is made, moved or removed to match, in the background.
    public static void Refresh()
    {
        if (IsEnabled())
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey, true)) SetEnabled(key, true, Executable());
        KeepTask();
    }

    internal static void SetEnabled(RegistryKey key, bool enabled, string? executable)
    {
        if (!enabled) { key.DeleteValue(ValueName, false); return; }
        if (executable is null) throw new IOException(Loc.T("无法确定应用位置。", "The application location could not be determined."));
        var command = '"' + executable + "\" " + AutostartSwitch;
        if (command.Length > 260) throw new IOException(Loc.T("应用路径过长，无法注册自启动。", "The application path is too long to register for startup."));
        key.SetValue(ValueName, command, RegistryValueKind.String);
    }

    private static string Executable()
    {
        var executable = Environment.ProcessPath;
        if (executable is null) throw new IOException(Loc.T("无法确定应用位置。", "The application location could not be determined."));
        if (!string.Equals(Path.GetFileNameWithoutExtension(executable), "BrimDeck", StringComparison.OrdinalIgnoreCase))
            throw new IOException(Loc.T("请从 BrimDeck.exe 启动应用后设置自启动。", "Start the app from BrimDeck.exe before setting it to start with Windows."));
        return executable;
    }

    // The task follows the setting as it is when the work runs, so quick switching ends in the last choice. Any failure is let go:
    // the Run value still starts BrimDeck, only later.
    private static void KeepTask() => ThreadPool.QueueUserWorkItem(_ =>
    {
        lock (TaskLock)
        {
            try
            {
                var command = TaskCommand();
                if (!IsEnabled()) { if (command is not null) DeleteTask(); }
                else if (!string.Equals(command, Executable(), StringComparison.OrdinalIgnoreCase)) WriteTask(Executable());
            }
            catch (Exception) { }
        }
    });

    // The task's XML (Task Scheduler schema 1.2). Every setting whose default would stop BrimDeck is written out: by default a task
    // does not start on battery, is stopped when the PC goes on battery and after 72 hours, and runs below normal priority (7).
    internal static string TaskXml(string executable, string user, string sid) =>
        new System.Xml.Linq.XDocument(new System.Xml.Linq.XElement(Ns + "Task", new System.Xml.Linq.XAttribute("version", "1.2"),
            new System.Xml.Linq.XElement(Ns + "RegistrationInfo",
                new System.Xml.Linq.XElement(Ns + "Author", "BrimDeck"),
                new System.Xml.Linq.XElement(Ns + "Description", Loc.T("登录 Windows 时启动 BrimDeck（BrimDeck 设置 › 开机自启动）。",
                    "Starts BrimDeck when you sign in to Windows (BrimDeck Settings › Start with Windows)."))),
            new System.Xml.Linq.XElement(Ns + "Triggers", new System.Xml.Linq.XElement(Ns + "LogonTrigger",
                new System.Xml.Linq.XElement(Ns + "Enabled", "true"), new System.Xml.Linq.XElement(Ns + "UserId", user))),
            new System.Xml.Linq.XElement(Ns + "Principals", new System.Xml.Linq.XElement(Ns + "Principal", new System.Xml.Linq.XAttribute("id", "Author"),
                new System.Xml.Linq.XElement(Ns + "UserId", sid),
                new System.Xml.Linq.XElement(Ns + "LogonType", "InteractiveToken"),
                new System.Xml.Linq.XElement(Ns + "RunLevel", "LeastPrivilege"))),
            new System.Xml.Linq.XElement(Ns + "Settings",
                new System.Xml.Linq.XElement(Ns + "MultipleInstancesPolicy", "IgnoreNew"),
                new System.Xml.Linq.XElement(Ns + "DisallowStartIfOnBatteries", "false"),
                new System.Xml.Linq.XElement(Ns + "StopIfGoingOnBatteries", "false"),
                new System.Xml.Linq.XElement(Ns + "StartWhenAvailable", "false"),
                new System.Xml.Linq.XElement(Ns + "IdleSettings",
                    new System.Xml.Linq.XElement(Ns + "StopOnIdleEnd", "false"), new System.Xml.Linq.XElement(Ns + "RestartOnIdle", "false")),
                new System.Xml.Linq.XElement(Ns + "Enabled", "true"),
                new System.Xml.Linq.XElement(Ns + "ExecutionTimeLimit", "PT0S"),
                new System.Xml.Linq.XElement(Ns + "Priority", "4")),
            new System.Xml.Linq.XElement(Ns + "Actions", new System.Xml.Linq.XAttribute("Context", "Author"),
                new System.Xml.Linq.XElement(Ns + "Exec",
                    new System.Xml.Linq.XElement(Ns + "Command", executable),
                    new System.Xml.Linq.XElement(Ns + "Arguments", AutostartSwitch),
                    new System.Xml.Linq.XElement(Ns + "WorkingDirectory", Path.GetDirectoryName(executable) ?? "")))))
            .ToString();
    private static readonly System.Xml.Linq.XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    internal static void WriteTask(string executable)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new IOException(Loc.T("无法确定当前 Windows 账户。", "The current Windows account could not be determined."));
        var xml = TaskXml(executable, identity.Name, sid);
        Scheduler(folder => { folder.RegisterTask(TaskName, xml, TaskCreateOrUpdate, null, null, TaskLogonInteractiveToken, null); return 0; });
    }

    internal static void DeleteTask() => Scheduler(folder =>
    {
        try { folder.DeleteTask(TaskName, 0); }
        catch (Exception ex) when (ex.HResult == TaskMissing) { }
        return 0;
    });

    // The program the task starts, or null without a task.
    internal static string? TaskCommand() => Scheduler<string?>(folder =>
    {
        try
        {
            dynamic task = folder.GetTask(TaskName);
            foreach (dynamic action in task.Definition.Actions) return (string)action.Path;
            return null;
        }
        catch (Exception ex) when (ex.HResult == TaskMissing) { return null; }
    });

    private static T Scheduler<T>(Func<dynamic, T> work)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new IOException(Loc.T("无法连接任务计划程序。", "Task Scheduler could not be reached."));
        dynamic service = Activator.CreateInstance(type)!;
        try
        {
            service.Connect();
            return work(service.GetFolder("\\"));
        }
        // The late-bound calls turn a failing HRESULT into the matching .NET exception (FileNotFoundException for a missing task,
        // UnauthorizedAccessException for access denied) or a COMException for the rest.
        catch (COMException ex)
        {
            throw new IOException(Loc.T("任务计划程序拒绝了这次操作：", "Task Scheduler refused: ") + ex.Message, ex);
        }
        finally { Marshal.FinalReleaseComObject(service); }
    }

    // The uninstaller (installer\BrimDeck.iss) removes the task only when it starts a BrimDeck.exe in the folder being uninstalled,
    // as it does with the Run value.
    internal static int RemoveTask(string folder)
    {
        try
        {
            if (TaskCommand() is { } command && command.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                DeleteTask();
            return 0;
        }
        catch (Exception ex) when (ex is IOException or COMException or UnauthorizedAccessException or SecurityException) { return 1; }
    }
}
