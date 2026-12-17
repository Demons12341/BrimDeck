using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BrimDeck.Protocol;

// Lightweight parent-process ancestry walk for host IDE / terminal attribution and main window HWND discovery.
// Runs in <2 ms using Win32 Toolhelp32 snapshot (zero WMI, zero managed Process.GetProcesses() allocations, AOT-safe).
// Weak signal: enriches HostApp/HostPid/HostHwnd for jump-to-window ONLY; never creates sessions or grants approval rights.
public readonly record struct HostAttribution(string HostApp, int HostPid, long? HostHwnd);

public static class ProcessAncestry
{
    private const int MaxWalkDepth = 12;

    // Known IDE and terminal executables mapped to canonical HostApp identifiers.
    private static readonly Dictionary<string, string> KnownHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Code"] = "vscode",
        ["Code - Insiders"] = "vscode-insiders",
        ["VSCodium"] = "vscodium",
        ["Cursor"] = "cursor",
        ["Windsurf"] = "windsurf",
        ["Antigravity"] = "antigravity",
        ["Trae"] = "trae",
        ["Trae CN"] = "trae-cn",
        ["Positron"] = "positron",
        ["idea64"] = "idea",
        ["idea"] = "idea",
        ["pycharm64"] = "pycharm",
        ["pycharm"] = "pycharm",
        ["webstorm64"] = "webstorm",
        ["webstorm"] = "webstorm",
        ["goland64"] = "goland",
        ["goland"] = "goland",
        ["rider64"] = "rider",
        ["rider"] = "rider",
        ["clion64"] = "clion",
        ["clion"] = "clion",
        ["rustrover64"] = "rustrover",
        ["rustrover"] = "rustrover",
        ["studio64"] = "android-studio",
        ["devenv"] = "visualstudio",
        ["zed"] = "zed",
        ["nvim"] = "neovim",
        ["nvim-qt"] = "neovim",
        ["WindowsTerminal"] = "windows-terminal",
        ["wezterm-gui"] = "wezterm",
        ["alacritty"] = "alacritty",
        ["warp"] = "warp",
        ["Claude"] = "claude-desktop",
        ["Codex"] = "codex-desktop"
    };

    public static string? ClassifyExecutable(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return null;
        string name = processName.Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        return KnownHosts.TryGetValue(name, out var host) ? host : null;
    }

    public static string DisplayName(string? hostApp) => (hostApp ?? "").Trim().ToLowerInvariant() switch
    {
        "vscode" => "VS Code",
        "vscode-insiders" => "VS Code Insiders",
        "vscodium" => "VSCodium",
        "cursor" => "Cursor",
        "windsurf" => "Windsurf",
        "antigravity" => "Antigravity",
        "trae" => "TRAE",
        "trae-cn" => "TRAE CN",
        "positron" => "Positron",
        "idea" => "IntelliJ IDEA",
        "pycharm" => "PyCharm",
        "webstorm" => "WebStorm",
        "goland" => "GoLand",
        "rider" => "Rider",
        "clion" => "CLion",
        "rustrover" => "RustRover",
        "android-studio" => "Android Studio",
        "visualstudio" => "Visual Studio",
        "zed" => "Zed",
        "neovim" => "Neovim",
        "windows-terminal" => "Windows Terminal",
        "wezterm" => "WezTerm",
        "alacritty" => "Alacritty",
        "warp" => "Warp",
        "claude-desktop" => "Claude",
        "codex-desktop" => "Codex",
        _ => hostApp ?? ""
    };

    public static HostAttribution? DetectCurrent()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var table = SnapshotProcesses();
            if (table.Count == 0) return null;
            int current = Environment.ProcessId;
            var visited = new HashSet<int> { current };
            HostAttribution? terminalFallback = null;
            int cursor = current;
            for (int depth = 0; depth < MaxWalkDepth; depth++)
            {
                if (!table.TryGetValue(cursor, out var info)) break;
                int parent = info.ParentPid;
                if (parent <= 0 || !visited.Add(parent) || !table.TryGetValue(parent, out var pinfo)) break;
                if (ClassifyExecutable(pinfo.Name) is { } host)
                {
                    // Prefer IDE over terminal emulator if an IDE spawned an integrated terminal.
                    bool isTerminal = host is "windows-terminal" or "wezterm" or "alacritty" or "warp";
                    long? hwnd = FindMainWindow(parent);
                    var found = new HostAttribution(host, parent, hwnd);
                    if (!isTerminal) return found;
                    terminalFallback ??= found;
                }
                cursor = parent;
            }
            return terminalFallback;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static Dictionary<int, (int ParentPid, string Name)> SnapshotProcesses()
    {
        var map = new Dictionary<int, (int, string)>(256);
        nint snap = CreateToolhelp32Snapshot(0x00000002, 0);
        if (snap == -1 || snap == 0) return map;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (!Process32FirstW(snap, ref entry)) return map;
            do
            {
                map[(int)entry.th32ProcessID] = ((int)entry.th32ParentProcessID, entry.szExeFile ?? "");
            } while (Process32NextW(snap, ref entry));
        }
        finally { CloseHandle(snap); }
        return map;
    }

    private static long? FindMainWindow(int pid)
    {
        nint best = 0;
        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            _ = GetWindowThreadProcessId(hwnd, out uint wpid);
            if ((int)wpid != pid) return true;
            if (GetWindow(hwnd, 4 /* GW_OWNER */) != 0) return true;
            best = hwnd;
            return false;
        }, 0);
        return best != 0 ? best.ToInt64() : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public nuint th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("kernel32.dll", SetLastError = true)] private static extern nint CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32FirstW(nint snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool Process32NextW(nint snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint cmd);
}
