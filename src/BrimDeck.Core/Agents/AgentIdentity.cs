using System.Text.RegularExpressions;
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

// Privacy redaction for runtime display and sanitized diagnostics export.
public static partial class AgentPrivacy
{
    [GeneratedRegex(@"(?i)(bearer\s+[A-Za-z0-9._\-~+/]+=*|sk-[A-Za-z0-9_\-]{12,}|gh[pousr]_[A-Za-z0-9_]{16,}|AIza[0-9A-Za-z\-_]{20,}|(?:api[_-]?key|token|secret|password)\s*[=:]\s*[^\s""'`,;]+)", RegexOptions.CultureInvariant)]
    private static partial Regex SecretPattern();

    [GeneratedRegex(@"(?i)([A-Za-z]:\\Users\\|/home/|/Users/)[^\\/\s""']+", RegexOptions.CultureInvariant)]
    private static partial Regex UserPathPattern();

    public static string RedactSecrets(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return SecretPattern().Replace(text, "[REDACTED]");
    }

    public static string RedactPaths(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        return UserPathPattern().Replace(text, "$1<user>");
    }

    public static string SanitizeForDiagnostics(string? text) => RedactPaths(RedactSecrets(text));

    public static string MaskIfPrivate(string? text, bool privacyMode, string fallback = "")
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;
        string cleaned = RedactSecrets(text);
        return privacyMode ? fallback : cleaned;
    }

    // Safe project/title display helpers under privacy mode: a workspace at C:\Users\alice derives Project="alice",
    // so privacy mode suppresses Project and falls back to the generic tool name instead.
    public static string SafeProject(string? project, bool privacyMode)
        => privacyMode || string.IsNullOrWhiteSpace(project) ? "" : SanitizeForDiagnostics(project);

    public static string SafeSessionTitle(string? shown, string fallbackName, string? project, bool privacyMode)
    {
        if (privacyMode) return fallbackName;
        string fallback = !string.IsNullOrWhiteSpace(project) ? SanitizeForDiagnostics(project) : fallbackName;
        return MaskIfPrivate(shown, false, fallback);
    }

    // Token-boundary match between a window title and a session's workspace/project name so "app" matches
    // "app - Visual Studio Code" or "[app]" without false-matching "app-test" or "myapp".
    public static bool TitleMatchesWorkspace(string? title, string? project, string? workspacePath)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        if (!string.IsNullOrWhiteSpace(project) && ContainsToken(title, project.Trim())) return true;
        if (!string.IsNullOrWhiteSpace(workspacePath))
        {
            string trimmed = workspacePath.Trim().TrimEnd('/', '\\');
            if (trimmed.Length > 0 && ContainsToken(title, trimmed)) return true;
            int cut = trimmed.LastIndexOfAny(['/', '\\']);
            string leaf = cut >= 0 ? trimmed[(cut + 1)..] : trimmed;
            if (leaf.Length > 0 && !string.Equals(leaf, project?.Trim(), StringComparison.OrdinalIgnoreCase) && ContainsToken(title, leaf))
                return true;
        }
        return false;
    }

    private static bool ContainsToken(string haystack, string needle)
    {
        if (needle.Length == 0) return false;
        int pos = 0;
        while ((pos = haystack.IndexOf(needle, pos, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool leftOk = pos == 0 || !IsTokenChar(haystack[pos - 1]);
            int end = pos + needle.Length;
            bool rightOk = end >= haystack.Length || !IsTokenChar(haystack[end]);
            if (leftOk && rightOk) return true;
            pos++;
        }
        return false;
    }

    private static bool IsTokenChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '-';
}
