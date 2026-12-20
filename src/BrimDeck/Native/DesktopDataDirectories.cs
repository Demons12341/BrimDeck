using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using BrimDeck.Core.Agents;

namespace BrimDeck.Native;

// Electron passes the resolved profile to renderers even when the main process got it from
// its own environment. Inspect only the requested product in this Windows session. Cache
// paths, never command lines. A restart invalidates the cache on the next refresh.
internal sealed class DesktopDataDirectories
{
    private readonly ConcurrentDictionary<string, (int[] Pids, string? Folder)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly int Session = CurrentSession();

    // The desktop agents (DesktopAgents) read their clients' folders while the clients may be closed: the folder a client last
    // ran with in this run of BrimDeck stands until it runs again. Doubao, Doubao Work and Dola build on Chromium, where only
    // the crash handler carries --user-data-dir (checked 2026-12-15); a shortcut can give them any folder.
    private static readonly string[] Remembered = ["Doubao", "DoubaoWork", "Cici", "Xiaomi MiMo"];
    private static readonly ConcurrentDictionary<string, string> s_last = new(StringComparer.OrdinalIgnoreCase);
    internal static readonly DesktopDataDirectories Shared = new();

    // The folders of the desktop agents' clients: the running client's own, otherwise the default (AgentPaths.AppData).
    internal static AgentPaths Paths() => AgentPaths.Current() with { AppData = Shared.Find };

    private static int CurrentSession()
    {
        using var process = Process.GetCurrentProcess();
        return process.SessionId;
    }

    public string? Find(string application)
    {
        if (application is not ("Code" or "Code - Insiders" or "Trae" or "Trae CN" or "TRAE SOLO" or "TRAE SOLO CN" or "Cursor" or "Grok Bot" or "QwenWork" or "QwenWorkCN"
            or "Doubao" or "DoubaoWork" or "Cici" or "Xiaomi MiMo" or "Qoder" or "QoderCN")) return null;
        var found = Running(application);
        if (!Remembered.Contains(application)) return found;
        if (found is not null) s_last[application] = found;
        return found ?? s_last.GetValueOrDefault(application);
    }

    private string? Running(string application)
    {
        try
        {
            var processes = Process.GetProcessesByName(application);
            int[] pids;
            try { pids = processes.Where(p => p.SessionId == Session).Select(p => p.Id).Order().ToArray(); }
            finally { foreach (var process in processes) process.Dispose(); }
            if (pids.Length == 0) { _cache.TryRemove(application, out _); return null; }
            if (_cache.TryGetValue(application, out var previous) && previous.Pids.SequenceEqual(pids)) return previous.Folder;

            // Qoder IDE 1.44.1 starts its backend with --workDir. The desktop app can have the same executable name.
            bool qoder = application is "Qoder" or "QoderCN";
            using var query = new ManagementObjectSearcher(
                $"SELECT ProcessId, ExecutablePath, CommandLine FROM Win32_Process WHERE SessionId={Session} AND Name='{application}.exe'");
            query.Options.Timeout = TimeSpan.FromSeconds(2);
            using var results = query.Get();
            IEnumerable<string> Lines()
            {
                foreach (ManagementObject row in results)
                {
                    using (row)
                        if (row["ProcessId"] is uint pid && pids.Contains((int)pid) && row["CommandLine"] is string line
                            && (!qoder || row["ExecutablePath"] is string path && IsQoderBackend(path, application)))
                            yield return line;
                }
            }
            var selected = SelectFolder(Lines(), qoder ? "--workDir" : "--user-data-dir");
            _cache[application] = (pids, selected);
            return selected;
        }
        catch (Exception ex) when (ex is ManagementException or COMException or UnauthorizedAccessException
            or InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or IOException or TimeoutException)
        { return null; }
    }

    internal static bool IsQoderBackend(string path, string application)
        => AgentSpeedFeeds.IsLocalDrivePath(path) && path.EndsWith(
            $@"\resources\app\resources\bin\x86_64_windows\{application}.exe", StringComparison.OrdinalIgnoreCase);

    internal static string? SelectFolder(IEnumerable<string> lines, string option = "--user-data-dir")
    {
        // Renderers first (the resolved folder), then the main process, then the crash handler (all a Chromium client shows).
        var found = new[] { new HashSet<string>(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase), new(StringComparer.OrdinalIgnoreCase) };
        foreach (var line in lines)
            if (Parse(line, option, out int rank) is { } folder) found[rank].Add(folder);
        // Never choose an arbitrary account when several profiles are open.
        var candidates = found.FirstOrDefault(set => set.Count > 0);
        return candidates?.Count == 1 ? candidates.Single() : null;
    }

    private static string? Parse(string line, string option, out int rank)
    {
        rank = 1;
        if (!line.Contains(option, StringComparison.Ordinal)) return null;
        nint args = CommandLineToArgvW(line, out int count);
        if (args == 0) return null;
        try
        {
            string Arg(int i) => Marshal.PtrToStringUni(Marshal.ReadIntPtr(args, i * IntPtr.Size)) ?? "";
            string? path = null;
            for (int i = 1; i < count; i++)
            {
                string arg = Arg(i);
                if (arg == "--") break;
                if (arg == "--type=renderer") rank = 0;
                else if (arg == "--type=crashpad-handler") rank = 2;
                else if (arg.StartsWith("--type=", StringComparison.Ordinal)) return null;
                else if (arg == option && i + 1 < count) path = Arg(++i);
                else if (arg.StartsWith(option + "=", StringComparison.Ordinal)) path = arg[(option.Length + 1)..];
            }
            // Relative paths belong to the other process's working directory. Never probe a
            // network share or device path supplied on a command line.
            if (path is not { Length: >= 3 } || !char.IsAsciiLetter(path[0]) || path[1] != ':' || !Path.IsPathFullyQualified(path)) return null;
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        finally { LocalFree(args); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] private static extern nint LocalFree(nint memory);
}
