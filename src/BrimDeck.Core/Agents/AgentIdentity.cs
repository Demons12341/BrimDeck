using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Canonical session identity unifying harness, execution environment, namespace (WSL distro / remote host / instance)
// and native session id. Preserves backward-compatible "<harness>\u0001<nativeId>" keys for default local Windows sessions
// while strictly isolating Windows, WSL distros, SSH hosts and Dev Containers even when native IDs collide.
public readonly record struct AgentIdentity(string Harness, string Environment, string Namespace, string NativeSessionId)
{
    public const char Separator = '\u0001';

    public bool IsDefaultLocal => string.Equals(Environment, AgentEnvironments.Windows, StringComparison.Ordinal)
        && string.IsNullOrEmpty(Namespace);

    public string CanonicalKey => FormatKey(Harness, Environment, Namespace, NativeSessionId);

    public string EnvironmentBadge => Environment switch
    {
        AgentEnvironments.Wsl => string.IsNullOrEmpty(Namespace) ? "WSL" : "WSL · " + Namespace,
        AgentEnvironments.Ssh => string.IsNullOrEmpty(Namespace) ? "SSH" : "SSH · " + Namespace,
        AgentEnvironments.Container => string.IsNullOrEmpty(Namespace) ? "Container" : "Container · " + Namespace,
        _ => ""
    };

    public static string FormatKey(string harness, string? environment, string? ns, string nativeSessionId)
    {
        string h = (harness ?? "").Trim();
        string id = (nativeSessionId ?? "").Trim();
        string env = AgentEnvironments.Normalize(environment, null);
        string space = (ns ?? "").Trim();
        if (env == AgentEnvironments.Windows && space.Length == 0) return h + Separator + id;
        return h + Separator + env + ":" + space + Separator + id;
    }

    public static AgentIdentity From(NoticeMessage message)
    {
        string harness = (message.AppId ?? "").Trim();
        string id = (message.Session ?? "").Trim();
        string env = AgentEnvironments.Normalize(message.Env, message.Distro);
        string ns = env == AgentEnvironments.Wsl
            ? (message.Distro ?? "").Trim()
            : env is AgentEnvironments.Ssh or AgentEnvironments.Container
                ? (message.RemoteHost ?? message.Distro ?? "").Trim()
                : "";
        return new(harness, env, ns, id);
    }

    public static bool TryParseKey(string? key, out AgentIdentity identity)
    {
        identity = default;
        if (string.IsNullOrEmpty(key)) return false;
        int first = key.IndexOf(Separator);
        if (first <= 0 || first >= key.Length - 1) return false;
        string harness = key[..first];
        int second = key.IndexOf(Separator, first + 1);
        if (second < 0)
        {
            identity = new(harness, AgentEnvironments.Windows, "", key[(first + 1)..]);
            return true;
        }
        if (second >= key.Length - 1) return false;
        string scope = key[(first + 1)..second];
        string id = key[(second + 1)..];
        int colon = scope.IndexOf(':');
        string env = colon >= 0 ? AgentEnvironments.Normalize(scope[..colon], null) : AgentEnvironments.Normalize(scope, null);
        string ns = colon >= 0 ? scope[(colon + 1)..] : "";
        identity = new(harness, env, ns, id);
        return true;
    }
}

// Field-level source authority for multi-source session fusion: weak or read-only sources enrich context/host info
// without downgrading live hook states or granting unauthorized approval capabilities.
public static class AgentSourceAuthority
{
    public static int StateRank(string? sourceKind) => AgentSourceKinds.Normalize(sourceKind) switch
    {
        AgentSourceKinds.Hook => 100,
        AgentSourceKinds.Extension => 85,
        AgentSourceKinds.Transcript => 75,
        AgentSourceKinds.LocalState => 60,
        AgentSourceKinds.System => 30,
        _ => 50
    };

    public static int HostRank(string? sourceKind) => AgentSourceKinds.Normalize(sourceKind) switch
    {
        AgentSourceKinds.Extension => 100,
        AgentSourceKinds.Hook => 80,
        AgentSourceKinds.System => 70,
        AgentSourceKinds.LocalState => 40,
        _ => 20
    };

    // Only protocol-backed Hook sources may originate actionable island approvals/questions.
    public static bool CanAuthorizeActions(string? sourceKind, bool readOnly)
        => !readOnly && AgentSourceKinds.Normalize(sourceKind) == AgentSourceKinds.Hook;

    // A weaker source must never overwrite an active state reported by a stronger source while the stronger source is fresh.
    public static bool MayOverrideState(string? currentSource, string? incomingSource, bool currentActive, DateTimeOffset currentUpdatedAt, DateTimeOffset now)
    {
        int cur = StateRank(currentSource), inc = StateRank(incomingSource);
        if (inc >= cur) return true;
        // Transcript may interrupt a live hook turn when user hits Esc (no hook fires for user interrupt).
        if (AgentSourceKinds.Normalize(incomingSource) == AgentSourceKinds.Transcript) return true;
        return !currentActive || now - currentUpdatedAt > TimeSpan.FromMinutes(2);
    }
}
