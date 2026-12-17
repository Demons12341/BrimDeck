using System.IO;
using Microsoft.Win32;

namespace BrimDeck.Startup;

// What BrimDeck (Native.StartupService) and the startup service agree on. Compiled into both.
// - HKLM\SOFTWARE\BrimDeck\Startup\Users: one value per account that picked high priority, named by its SID, holding BrimDeck.exe's
//   path at that time. Written only by the elevated BrimDeck and changed only by administrators; the service starts BrimDeck only
//   for the accounts listed here.
// - HKCU\Software\BrimDeck\Startup › Path: where BrimDeck.exe is now, written by BrimDeck at every start, so that a copy moved or
//   replaced (an installed copy replacing the old EXE, another trial version) is the one started, without asking for approval again.
//   The service reads it from the account's own hive and runs it as that account: it gives the account nothing the account could
//   not run by itself.
internal static class StartupKeys
{
    public const string ServiceName = "BrimDeckStartup", ExeName = "BrimDeck.Startup.exe", FolderName = "BrimDeck Startup";
    public const string UsersKey = @"SOFTWARE\BrimDeck\Startup\Users", UserKey = @"Software\BrimDeck\Startup", PathValue = "Path";
    // BrimDeck started with it ends quietly when it already runs in the session.
    public const string AutostartSwitch = "--autostart";

    public static RegistryKey Machine() => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

    public static bool Registered(string sid)
    {
        using var machine = Machine();
        using var users = machine.OpenSubKey(UsersKey);
        return users?.GetValue(sid) is string;
    }

    // The BrimDeck.exe the service starts for this account, or null when the account did not pick high priority. The account's own
    // path is used while it names a BrimDeck.exe that exists; its hive may not be loaded yet, and then the registered path is.
    public static string? ExecutableFor(string sid)
    {
        using var machine = Machine();
        using var users = machine.OpenSubKey(UsersKey);
        if (users?.GetValue(sid) is not string registered) return null;
        string? own = null;
        try { using var key = Registry.Users.OpenSubKey(sid + "\\" + UserKey); own = key?.GetValue(PathValue) as string; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return own is not null && Usable(own) ? own : Usable(registered) ? registered : null;
    }

    public static bool Usable(string path) => Path.IsPathFullyQualified(path) && File.Exists(path)
        && string.Equals(Path.GetFileName(path), "BrimDeck.exe", StringComparison.OrdinalIgnoreCase);
}
