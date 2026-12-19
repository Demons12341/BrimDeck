using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// The host is a window, not a conversation or a terminal tab. Never run a command from
// a report or start another copy of an app when its original window has gone away.
public static class AgentWindows
{
    public static string? Host(AgentSession session)
    {
        if (DesktopAgents.IsExtension(session.Harness))
            return session.HostApp is { } editor && ProcessAncestry.IsKnownHost(editor) ? editor : null;
        if (session.HostApp is { Length: > 0 } app && ProcessAncestry.IsKnownHost(app)
            && (session.HostPid is > 0 || session.HostHwnd is > 0 ||
                (session.HostSourceKind == AgentSourceKinds.Extension && session.Project.Length > 0))) return app;
        // Desktop-only readers don't have a hook process to trace.
        return session.Identity.IsDefaultLocal && DesktopAgents.Owner(session.Harness) is not null ? session.Harness : null;
    }

    public static bool TryFocus(AgentSession session, IAppWindowSystem system, Func<nint, string> title)
    {
        if (Host(session) is not { } host) return false;
        bool Matches(int pid) => string.Equals(ProcessAncestry.ClassifyExecutable(Path.GetFileName(system.ImagePath(pid))),
            host, StringComparison.OrdinalIgnoreCase);
        bool Eligible(AppWindowInfo? info) => NoticeAppWindows.Usable(info, Environment.ProcessId)
            && (session.HostPid is not > 0 || info!.Pid == session.HostPid);
        var candidates = new List<(nint Handle, int Pid)>();
        foreach (var handle in system.TopLevelWindows())
        {
            var info = system.Inspect(handle);
            if (!Eligible(info) || !Matches(info!.Pid)) continue;
            candidates.Add((handle, info.Pid));
        }

        // An extension can identify a specific editor window. A hook sees only the
        // process tree, so a second window opened since its report needs disambiguation.
        bool extension = session.HostSourceKind == AgentSourceKinds.Extension;
        if (session.HostHwnd is > 0 && (extension || candidates.Count <= 1))
            candidates.RemoveAll(c => c.Handle.ToInt64() != session.HostHwnd);
        else if (candidates.Count > 1 || (session.HostPid is not > 0 && extension))
            candidates.RemoveAll(c => !HasProject(title(c.Handle), session.Project));

        if (candidates.Count != 1) return false;
        var (window, pid) = candidates[0];
        var again = system.Inspect(window);
        return Eligible(again) && again!.Pid == pid && Matches(pid) && system.Foreground(window, again.Minimized);
    }

    private static bool HasProject(string title, string project)
    {
        if (string.IsNullOrWhiteSpace(project)) return false;
        // VS Code uses spaced separators between the file, workspace and editor name.
        // A substring match would also pick "repo-old" or "myrepo" for "repo".
        return title.Split([" - ", " — ", " – ", " · ", " | "], StringSplitOptions.TrimEntries)
            .Contains(project, StringComparer.OrdinalIgnoreCase);
    }
}
