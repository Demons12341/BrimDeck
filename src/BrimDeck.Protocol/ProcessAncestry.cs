using System.Diagnostics;
using System.Runtime.InteropServices;

namespace BrimDeck.Protocol;

// Lightweight parent-process ancestry walk for host IDE / terminal attribution and main window HWND discovery.
// Uses a Toolhelp32 snapshot and one window enumeration, including for multi-process editors.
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
        ["Antigravity IDE"] = "antigravity-ide",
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
        ["T3 Code"] = "t3code",
        ["T3 Code (Beta)"] = "t3code",
        ["CodeBuddy"] = "codebuddy",
        ["CodeBuddy CN"] = "codebuddy-cn",
        ["WorkBuddy"] = "workbuddy",
        ["WorkBuddy-app"] = "workbuddy",
        ["WorkBuddyAI"] = "workbuddy-ai",
        ["WorkBuddyAI-app"] = "workbuddy-ai",
        ["Kimi Code"] = "kimi-desktop",
        ["Command Code"] = "commandcode-desktop",
        ["DeepSeek Harness"] = "dsh-desktop",
        ["Qoder"] = "qoder",
        ["Qoder CN"] = "qoder-cn",
        ["Qoder IDE"] = "qoder-ide",
        ["Qoder CN IDE"] = "qoder-cn-ide",
        ["GitHub"] = "github-copilot",
        ["Gemini"] = "gemini-desktop",
        ["mintty"] = "mintty",
        ["Xshell"] = "xshell",
        ["QwenWork"] = "qwenwork",
        ["OpenCode"] = "opencode-desktop",
        ["opencode-desktop"] = "opencode-desktop",
        ["QwenWorkCN"] = "qwenworkcn",
        ["ZCode"] = "zcode",
        ["Doubao"] = "doubao",
        ["DoubaoWork"] = "doubaowork",
        ["Cici"] = "dola",
        ["Grok Bot"] = "grokbot",
        ["Xiaomi MiMo"] = "mimo-desktop",
        ["ChatGPT"] = "codex-desktop",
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

    public static bool IsKnownHost(string hostApp) => KnownHosts.ContainsValue(hostApp);

    public static string DisplayName(string? hostApp) => (hostApp ?? "").Trim().ToLowerInvariant() switch
    {
        "vscode" => "VS Code",
        "vscode-insiders" => "VS Code Insiders",
        "vscodium" => "VSCodium",
        "cursor" => "Grok Build",
        "windsurf" => "Windsurf",
        "antigravity" => "Antigravity",
        "antigravity-ide" => "Antigravity IDE",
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
        "t3code" => "T3 Code",
        "codebuddy" => "CodeBuddy",
        "codebuddy-cn" => "CodeBuddy CN",
        "workbuddy" => "WorkBuddy",
        "workbuddy-ai" => "WorkBuddy AI",
        "kimi-desktop" => "Kimi Code",
        "commandcode-desktop" => "Command Code",
        "dsh-desktop" => "DeepSeek Harness",
        "qoder" => "Qoder",
        "qoder-cn" => "Qoder CN",
        "qoder-ide" => "Qoder IDE",
        "qoder-cn-ide" => "Qoder CN IDE",
        "github-copilot" => "GitHub Copilot",
        "gemini-desktop" => "Gemini",
        "mintty" => "mintty",
        "xshell" => "Xshell",
        "qwenwork" => "Qwen Work",
        "opencode-desktop" => "OpenCode",
        "qwenworkcn" => "千问办公",
        "zcode" => "ZCode",
        "doubao" => "豆包",
        "doubaowork" => "豆包工作",
        "dola" => "Dola",
        "grokbot" => "Grok Bot",
        "mimo-desktop" => "Xiaomi MiMo",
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
            return FindHost(Environment.ProcessId, table, VisibleWindows);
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

    // A CLI binary and a desktop app can both be called claude.exe or codex.exe. Electron
    // worker processes also share the main process's name. Only a window owner can win.
    internal static HostAttribution? FindHost(int current, IReadOnlyDictionary<int, (int ParentPid, string Name)> table,
        Func<HashSet<int>, Dictionary<int, long?>> windows)
    {
        var visited = new HashSet<int> { current };
        var candidates = new List<(int Pid, string Host)>();
        bool copilot = false;
        for (int depth = 0; depth < MaxWalkDepth && table.TryGetValue(current, out var child); depth++)
        {
            current = child.ParentPid;
            if (current <= 0 || !visited.Add(current) || !table.TryGetValue(current, out var parent)) break;
            if (parent.Name.Equals("copilot.exe", StringComparison.OrdinalIgnoreCase) || parent.Name.Equals("copilot-runtime.exe", StringComparison.OrdinalIgnoreCase)) copilot = true;
            // github.exe is also used by unrelated GitHub clients.
            if (ClassifyExecutable(parent.Name) is { } host && (host != "github-copilot" || copilot)) candidates.Add((current, host));
        }
        if (candidates.Count == 0) return null;
        var visible = windows(candidates.Select(c => c.Pid).ToHashSet());
        foreach (var (pid, host) in candidates)
            if (visible.TryGetValue(pid, out var hwnd)) return new(host, pid, hwnd);
        return null;
    }

    // A null handle means multiple windows. Do not bind the session to the first in z-order.
    private static Dictionary<int, long?> VisibleWindows(HashSet<int> candidates)
    {
        var found = new Dictionary<int, long?>();
        EnumWindows((hwnd, lParam) =>
        {
            _ = GetWindowThreadProcessId(hwnd, out uint wpid);
            int pid = (int)wpid;
            if (!candidates.Contains(pid) || !IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != 0) return true;
            if (!found.TryAdd(pid, hwnd.ToInt64())) found[pid] = null;
            return true;
        }, 0);
        return found;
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
