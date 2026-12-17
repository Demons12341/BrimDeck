using System.IO;
using System.Diagnostics;
using System.Xml.Linq;
using BrimDeck.Native;

// Settings › 启动与资源占用: the 优先启动 task (StartupRegistration) and how fast BrimDeck runs (ProcessSpeed).
internal static class StartupChecks
{
    public static void Run(Action<string, bool> check, bool scheduler)
    {
        TaskSettings(check);
        Speed(check);
        if (scheduler) Scheduler(check);
    }

    // Every default that would stop BrimDeck is written out (Task Scheduler schema: no start on battery, stopped on battery and after
    // 72 hours, below normal priority), and the task starts it for this account only, without elevation.
    private static void TaskSettings(Action<string, bool> check)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var task = XDocument.Parse(StartupRegistration.TaskXml(@"C:\Program Files\BrimDeck\BrimDeck.exe", @"PC\user", "S-1-5-21-1-2-3-1001")).Root!;
        string? Value(params string[] path) => path.Aggregate<string, XElement?>(task, (at, name) => at?.Element(ns + name))?.Value;
        check("startup task: starts on battery", Value("Settings", "DisallowStartIfOnBatteries") == "false");
        check("startup task: keeps running on battery", Value("Settings", "StopIfGoingOnBatteries") == "false");
        check("startup task: no time limit", Value("Settings", "ExecutionTimeLimit") == "PT0S");
        check("startup task: normal priority", Value("Settings", "Priority") == "4");
        check("startup task: one instance", Value("Settings", "MultipleInstancesPolicy") == "IgnoreNew");
        check("startup task: at this account's sign-in", Value("Triggers", "LogonTrigger", "UserId") == @"PC\user");
        check("startup task: without elevation", Value("Principals", "Principal", "RunLevel") == "LeastPrivilege"
            && Value("Principals", "Principal", "LogonType") == "InteractiveToken");
        check("startup task: starts the EXE in its folder, marked as a start with Windows", Value("Actions", "Exec", "Command") == @"C:\Program Files\BrimDeck\BrimDeck.exe"
            && Value("Actions", "Exec", "Arguments") == StartupRegistration.AutostartSwitch
            && Value("Actions", "Exec", "WorkingDirectory") == @"C:\Program Files\BrimDeck");
        // Task Manager › Startup apps: first byte 02 or 06 on, 03 or 07 off, no value on.
        check("startup: Task Manager's switch is read", !StartupRegistration.SwitchedOff(null)
            && !StartupRegistration.SwitchedOff(new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }) && !StartupRegistration.SwitchedOff(new byte[] { 6 })
            && StartupRegistration.SwitchedOff(new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }) && StartupRegistration.SwitchedOff(new byte[] { 7 })
            && !StartupRegistration.SwitchedOff(Array.Empty<byte>()) && !StartupRegistration.SwitchedOff("text"));
        // The Run value carries the switch too, so that the later of the two starts ends quietly.
        using var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\BrimDeck.WindowsTests\Run-" + Guid.NewGuid().ToString("N"));
        try
        {
            StartupRegistration.SetEnabled(run, true, @"C:\Program Files\BrimDeck\BrimDeck.exe");
            check("startup: the Run value is marked as a start with Windows", run.GetValue("BrimDeck") as string == "\"C:\\Program Files\\BrimDeck\\BrimDeck.exe\" " + StartupRegistration.AutostartSwitch);
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\BrimDeck.WindowsTests", false); }
    }

    private static void Speed(Action<string, bool> check)
    {
        using var self = Process.GetCurrentProcess();
        var before = self.PriorityClass;
        try
        {
            ProcessSpeed.UseAboveNormalPriority();
            self.Refresh();
            check("process speed: priority above normal", self.PriorityClass == ProcessPriorityClass.AboveNormal);
            // A program BrimDeck starts runs at normal priority, not above.
            using var child = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "ping.exe"), "-n 3 127.0.0.1")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
            check("process speed: a started program gets normal priority", child.PriorityClass == ProcessPriorityClass.Normal);
            child.Kill(); child.WaitForExit();
        }
        finally { self.PriorityClass = before; }
        check("process speed: full speed asked", ProcessSpeed.UseFullSpeed(true) && ProcessSpeed.AsksFullSpeed());
        check("process speed: left to Windows again", ProcessSpeed.UseFullSpeed(false) && !ProcessSpeed.AsksFullSpeed());
    }

    // Registers, reads and deletes a task of a test name, without administrator rights.
    private static void Scheduler(Action<string, bool> check)
    {
        var name = StartupRegistration.TaskName;
        StartupRegistration.TaskName = "BrimDeck Startup Test " + Guid.NewGuid().ToString("N");
        try
        {
            var exe = Path.Combine(Path.GetTempPath(), "BrimDeck Test", "BrimDeck.exe");
            check("startup task: missing reads as none", StartupRegistration.TaskCommand() is null);
            StartupRegistration.WriteTask(exe);
            check("startup task: registered and read back", string.Equals(StartupRegistration.TaskCommand(), exe, StringComparison.OrdinalIgnoreCase));
            check("startup task: the uninstaller leaves another folder's task", StartupRegistration.RemoveTask(@"C:\Elsewhere") == 0
                && StartupRegistration.TaskCommand() is not null);
            check("startup task: the uninstaller removes its folder's task", StartupRegistration.RemoveTask(Path.GetDirectoryName(exe)!) == 0
                && StartupRegistration.TaskCommand() is null);
            StartupRegistration.DeleteTask();
            check("startup task: deleting a missing task is no error", StartupRegistration.TaskCommand() is null);
        }
        finally
        {
            try { StartupRegistration.DeleteTask(); } catch (IOException) { }
            StartupRegistration.TaskName = name;
        }
    }
}
