namespace BrimDeck.Core.Agents;

// How a desktop client reaches BrimDeck when its settings hold no hooks BrimDeck could write.
public enum DesktopAgentKind
{
    // A plugin kept in the user's account and synced by the client (Doubao): uploaded once through the client's own window.
    AccountPlugin,
    // Read-only local records the client writes as it works (its logs or its database); nothing of the client is changed.
    LocalRecords
}

// A desktop client listed in the Agent settings' table beside the tools with hooks, with its own switch (DeckSettings.AgentDesktopOn).
// Approvals and Questions: what the island shows of them, as the table's columns say.
public sealed class DesktopAgent(string id, Func<string> name, Func<string> components, DesktopAgentKind kind,
    AgentAnswer approvals, AgentAnswer questions) : IAgentTool
{
    public string Id => id;
    public string Name => name();
    public string Components => components();
    public DesktopAgentKind Kind => kind;
    public AgentAnswer Approvals => approvals;
    public AgentAnswer Questions => questions;
}

public static class DesktopAgents
{
    public const string Doubao = "doubao", DoubaoWork = "doubaowork";

    public static readonly IReadOnlyList<DesktopAgent> All =
    [
        Extension("cline", "Cline"),
        Extension("roo-code", "Roo Code"),
        Extension("kilo-code", "Kilo Code"),
        new("continue", () => "Continue", () => Loc.T("编辑器扩展 · 近期会话", "Editor extension · Recent sessions"),
            DesktopAgentKind.LocalRecords, AgentAnswer.None, AgentAnswer.None),
        // One plugin in the account serves both clients (their plugin folders hold the same copy); its hook tells them apart by the
        // chat's folder (AgentHook), and Doubao Work's sessions report as "doubaowork".
        new(Doubao, () => Loc.T("豆包", "Doubao"), () => Loc.T("豆包、豆包工作 · 工作模式", "Doubao, Doubao Work · Work mode"),
            DesktopAgentKind.AccountPlugin, AgentAnswer.None, AgentAnswer.None),
        new("dola", () => "Dola", () => Loc.T("桌面版 · 工作模式", "Desktop app · Work mode"),
            DesktopAgentKind.LocalRecords, AgentAnswer.None, AgentAnswer.Notice),
        new("grokbot", () => "Grok Bot", () => Loc.T("桌面版", "Desktop app"),
            DesktopAgentKind.LocalRecords, AgentAnswer.None, AgentAnswer.None),
        new("mimo-desktop", () => Loc.T("小米 MiMo", "Xiaomi MiMo"), () => Loc.T("桌面版", "Desktop app"),
            DesktopAgentKind.LocalRecords, AgentAnswer.Notice, AgentAnswer.Notice),
    ];

    private static DesktopAgent Extension(string id, string name) => new(id, () => name,
        () => Loc.T("编辑器扩展", "Editor extension"), DesktopAgentKind.LocalRecords, AgentAnswer.Notice, AgentAnswer.Notice);

    public static bool IsExtension(string id) => id is "cline" or "roo-code" or "kilo-code" or "continue";
    public static DesktopAgent? Find(string? id) => All.FirstOrDefault(tool => tool.Id == id);

    // The listed tool a session's harness belongs to (Doubao Work's sessions are Doubao's), or null for any other.
    public static string? Owner(string? harness) => harness == DoubaoWork ? Doubao : Find(harness)?.Id;

    public static bool ReadsRecords(string? harness) => Find(harness)?.Kind == DesktopAgentKind.LocalRecords;

    // Whether the client is on this PC: its own data folder, without starting or reading it.
    public static bool Detected(DesktopAgent tool, AgentPaths paths)
    {
        try
        {
            if (IsExtension(tool.Id)) return LocalState.LocalAgentStateReader.Detected(tool.Id, paths);
            if (tool.Id == Doubao) return DoubaoPlugin.Clients(paths).Any();
            if (tool.Id == "mimo-desktop")
                return Directory.Exists(MiMoFolder(paths)) &&
                       DesktopAgentLog.Sources(paths).FirstOrDefault(s => s.Id == tool.Id) is { } db && File.Exists(Path.Combine(db.DirectoryPath, db.Pattern));
            return DesktopAgentLog.Sources(paths).FirstOrDefault(s => s.Id == tool.Id) is { } source && Directory.Exists(source.DirectoryPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    // Each client's records follow the folder it runs with. Dola (Cici) and Xiaomi MiMo keep theirs in their data folder, which
    // a shortcut's --user-data-dir can move; MiMo's database follows MIMOCODE_HOME and MIMOCODE_DB (DesktopAgentLog.Sources).
    public static string DolaLogs(AgentPaths paths) =>
        Path.Combine(paths.AppFolder("Cici", Path.Combine(paths.Local, "Cici", "User Data")), "sdk_storage", "log");

    // Doubao's and Doubao Work's frontend logs (DoubaoLogTurns), each under the data folder its client runs with; harness: the
    // client's own (doubao, doubaowork), as its plugin's reports name it.
    public static IReadOnlyList<DesktopAgentLog> DoubaoLogs(AgentPaths paths)
    {
        string Folder(string app) => Path.Combine(paths.AppFolder(app, Path.Combine(paths.Local, app, "User Data")), "sdk_storage", "log");
        return [.. new[] { ("Doubao", Doubao), ("DoubaoWork", DoubaoWork) }.Select(client =>
            new DesktopAgentLog(client.Item2, client.Item1, Folder(client.Item1), "saman_frontend_*.log") { Locate = () => Folder(client.Item1) })];
    }

    public static string MiMoFolder(AgentPaths paths) => paths.AppFolder("Xiaomi MiMo", Path.Combine(paths.Roaming, "Xiaomi MiMo"));

    // Grok Bot's agent host keeps its log in ~\.grok\agent-host-daemon, or under GROK_HOME, which the app also looks in
    // (Grok Bot 1.3, its credential stores' "grok-home" base). Of the two, the log written last.
    public static string GrokDaemon(AgentPaths paths)
    {
        string home = Path.Combine(paths.Home, ".grok", "agent-host-daemon");
        if (DataLocations.AbsolutePath(paths.Variable("GROK_HOME")) is not { } set) return home;
        string moved = Path.Combine(set, "agent-host-daemon");
        DateTime Written(string folder) => File.GetLastWriteTimeUtc(Path.Combine(folder, "daemon.log"));
        try { return Written(moved) >= Written(home) && Directory.Exists(moved) ? moved : home; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return home; }
    }
}
