using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Protocol;

namespace BrimDeck.Native;

// Accurate jump-to-source activator for Agent sessions:
// 1. Verified HostHwnd (only if window is alive and still owned by HostPid)
// 2. HostPid top-level visible window
// 3. Window belonging to the same HostApp process whose title matches the session's Project / Workspace name
// 4. Safe IDE URI scheme fallback (vscode://file/..., cursor://file/..., windsurf://file/...) for local workspaces
// Never silently activates an unrelated window; returns explicit failure details for UI fallback messaging.
internal static class AgentWindowActivator
{
    public readonly record struct JumpResult(bool Activated, string? TargetLabel, string? FailureReason);

    public static JumpResult TryJump(AgentSession session)
    {
        string targetLabel = ProcessAncestry.DisplayName(session.HostApp);
        if (string.IsNullOrEmpty(targetLabel)) targetLabel = session.Name;

        bool hasWorkspaceHint = !string.IsNullOrWhiteSpace(session.Project) || !string.IsNullOrWhiteSpace(session.WorkspacePath);
        bool hwndAuthoritative = string.Equals(session.HostHwndSourceKind, AgentSourceKinds.Extension, StringComparison.Ordinal);

        // 1. Verified HWND (check alive + PID ownership when HostPid is known to prevent HWND reuse hijacking;
        //    for inferred hook/process-ancestry handles, also verify workspace match when workspace hints exist so
        //    multi-window IDEs do not silently activate a different project's window).
        if (session.HostHwnd is > 0)
        {
            nint hwnd = new(session.HostHwnd.Value);
            if (IsWindow(hwnd) && IsWindowVisible(hwnd))
            {
                _ = GetWindowThreadProcessId(hwnd, out uint ownerPid);
                bool pidOk = session.HostPid is null || (int)ownerPid == session.HostPid.Value;
                bool wsOk = !hasWorkspaceHint || hwndAuthoritative
                    || AgentPrivacy.TitleMatchesWorkspace(WindowTitle(hwnd), session.Project, session.WorkspacePath);
                if (pidOk && wsOk && BringToFront(hwnd)) return new(true, targetLabel, null);
            }
        }

        // 2. HostPid top-level window (must match workspace when workspace hints exist; only fall back to an
        //    unmatched PID window when the session carries no workspace hint at all).
        if (session.HostPid is > 0)
        {
            nint byPid = FindWindowByPid(session.HostPid.Value, session.Project, session.WorkspacePath);
            if (byPid != 0 && BringToFront(byPid)) return new(true, targetLabel, null);
        }

        // 3. Same HostApp process with window title token-matching session.Project / WorkspacePath.
        if (!string.IsNullOrWhiteSpace(session.HostApp) && hasWorkspaceHint)
        {
            nint byTitle = FindWindowByHostAndProject(session.HostApp, session.Project, session.WorkspacePath);
            if (byTitle != 0 && BringToFront(byTitle)) return new(true, targetLabel, null);
        }

        // 4. Safe URI scheme fallback for known VS Code family IDEs when a verified local workspace path exists.
        if (TryOpenWorkspaceUri(session))
            return new(true, targetLabel, null);

        string reason = !string.IsNullOrWhiteSpace(session.HostApp)
            ? Loc.T($"未找到正在运行的 {targetLabel} 窗口，原窗口可能已关闭。", $"Could not find a running {targetLabel} window; it may have been closed.")
            : Loc.T("该会话未提供宿主窗口或工作区路径，无法自动跳转。", "This session did not report a host window or workspace path to jump to.");
        return new(false, targetLabel, reason);
    }

    private static bool TryOpenWorkspaceUri(AgentSession session)
    {
        if (session.Environment != AgentEnvironments.Windows || string.IsNullOrWhiteSpace(session.WorkspacePath))
            return false;
        string ws = session.WorkspacePath;
        if (!(ws.Length > 3 && char.IsAsciiLetter(ws[0]) && ws[1] == ':' && ws[2] is '\\' or '/') || !Directory.Exists(ws))
            return false;
        string? scheme = (session.HostApp ?? "").ToLowerInvariant() switch
        {
            "vscode" => "vscode",
            "vscode-insiders" => "vscode-insiders",
            "vscodium" => "vscodium",
            "cursor" => "cursor",
            "windsurf" => "windsurf",
            "antigravity" => "antigravity",
            "trae" => "trae",
            "trae-cn" => "trae",
            _ => null
        };
        if (scheme is null) return false;
        string encoded = Uri.EscapeDataString(ws.Replace('\\', '/')).Replace("%2F", "/", StringComparison.Ordinal).Replace("%3A", ":", StringComparison.Ordinal);
        string uri = $"{scheme}://file/{encoded}";
        try
        {
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static nint FindWindowByPid(int pid, string? projectHint, string? workspaceHint)
    {
        bool requireWorkspace = !string.IsNullOrWhiteSpace(projectHint) || !string.IsNullOrWhiteSpace(workspaceHint);
        nint fallback = 0, exact = 0;
        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != 0) return true;
            _ = GetWindowThreadProcessId(hwnd, out uint wpid);
            if ((int)wpid != pid) return true;
            if (!requireWorkspace && fallback == 0) fallback = hwnd;
            if (requireWorkspace && AgentPrivacy.TitleMatchesWorkspace(WindowTitle(hwnd), projectHint, workspaceHint))
            {
                exact = hwnd;
                return false;
            }
            return true;
        }, 0);
        return exact != 0 ? exact : fallback;
    }

    private static nint FindWindowByHostAndProject(string hostApp, string? project, string? workspacePath)
    {
        nint matched = 0;
        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd) || GetWindow(hwnd, 4 /* GW_OWNER */) != 0) return true;
            string title = WindowTitle(hwnd);
            if (!AgentPrivacy.TitleMatchesWorkspace(title, project, workspacePath)) return true;
            _ = GetWindowThreadProcessId(hwnd, out uint wpid);
            try
            {
                using var proc = Process.GetProcessById((int)wpid);
                if (string.Equals(ProcessAncestry.ClassifyExecutable(proc.ProcessName), hostApp, StringComparison.OrdinalIgnoreCase))
                {
                    matched = hwnd;
                    return false;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            return true;
        }, 0);
        return matched;
    }

    private static bool BringToFront(nint hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
        return SetForegroundWindow(hwnd) || BringWindowToTop(hwnd);
    }

    private static string WindowTitle(nint hwnd)
    {
        int len = GetWindowTextLengthW(hwnd);
        if (len <= 0) return "";
        var sb = new StringBuilder(Math.Min(len + 1, 512));
        _ = GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")] private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int cmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(nint hwnd);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint hwnd, StringBuilder buffer, int maxCount);
}
