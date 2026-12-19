using System.IO;
using Microsoft.Win32;
using BrimDeck.Core;

namespace BrimDeck.Native;

// 开机自启动 (Settings › 启动与资源占用), DeckSettings.StartupMode: Off; On, the value under HKCU\...\Run that Explorer and Task Manager ›
// Startup apps know; HighPriority, the startup service (StartupService). What Windows holds is what counts: App reads it into the
// settings at every start.
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static StartupMode Mode() => StartupService.Registered() ? StartupMode.HighPriority : IsEnabled() ? StartupMode.On : StartupMode.Off;

    // Moves to the mode picked in the settings. Taking or leaving high priority asks for administrator approval; the startup entry
    // changes only after that is done, so a refused prompt leaves the earlier mode as it was.
    public static async Task SetModeAsync(StartupMode mode)
    {
        var current = Mode();
        if (mode == StartupMode.HighPriority)
        {
            if (current != StartupMode.HighPriority) await StartupService.InstallAsync(Executable());
            SetEnabled(false);
            return;
        }
        if (current == StartupMode.HighPriority) await StartupService.RemoveAsync();
        SetEnabled(mode == StartupMode.On);
    }

    // At every start: the startup entry, or the path the service starts for this account, follows the EXE to where it is now (an
    // installed copy replacing the old EXE).
    public static StartupMode Refresh()
    {
        var mode = Mode();
        if (mode == StartupMode.On) SetEnabled(true);
        else if (mode == StartupMode.HighPriority) StartupService.KeepPath(Executable());
        return mode;
    }

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key is not null && IsEnabled(key);
    }
    internal static bool IsEnabled(RegistryKey key) => key.GetValue("BrimDeck") is string value && value.Length > 0;
    public static void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, true);
        SetEnabled(key, enabled, enabled ? Executable() : null);
    }
    internal static void SetEnabled(RegistryKey key, bool enabled, string? executable)
    {
        if (!enabled) { key.DeleteValue("BrimDeck", false); return; }
        if (executable is null) throw new IOException(Loc.T("无法确定应用位置。", "The application location could not be determined."));
        var command = '"' + executable + '"';
        if (command.Length > 260) throw new IOException(Loc.T("应用路径过长，无法注册自启动。", "The application path is too long to register for startup."));
        key.SetValue("BrimDeck", command, RegistryValueKind.String);
    }

    private static string Executable()
    {
        var executable = Environment.ProcessPath;
        if (executable is null) throw new IOException(Loc.T("无法确定应用位置。", "The application location could not be determined."));
        if (!string.Equals(Path.GetFileNameWithoutExtension(executable), "BrimDeck", StringComparison.OrdinalIgnoreCase))
            throw new IOException(Loc.T("请从 BrimDeck.exe 启动应用后设置自启动。", "Start the app from BrimDeck.exe before setting it to start with Windows."));
        return executable;
    }
}
