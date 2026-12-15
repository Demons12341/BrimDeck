using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace BrimDeck.Core.Agents;

// The two Windows clients sync a personal plugin through the user's account. The unpacked
// directory is a cache, not an installation target. The client owns activation and removal.
public sealed record DoubaoPlugin(string Id, string Name, string Program, string Plugins) : IAgentTool
{
    public static IEnumerable<DoubaoPlugin> Clients(AgentPaths paths)
    {
        foreach (string app in new[] { "DoubaoWork", "Doubao" })
        {
            string id = app.ToLowerInvariant();
            var profile = Path.Combine(paths.AppFolder(app, Path.Combine(paths.Local, app, "User Data")), "Default", "." + id);
            if (Directory.Exists(profile)) yield return new(id, app == "DoubaoWork" ? Loc.T("豆包工作", app) : Loc.T("豆包", app),
                app, Path.Combine(profile, "agent_mode", "workspace", "plugins"));
        }
    }

    // The same client found again: started from a shortcut with its own data folder, it may keep its plugins elsewhere.
    public DoubaoPlugin Again(AgentPaths paths) => Clients(paths).FirstOrDefault(client => client.Id == Id) ?? this;

    public const string FileName = "brimdeck-status.zip";
    private const string Command = "brim hook claude --id doubao --name Doubao";
    private const string Manifest = """
        {
          "name": "brimdeck-status",
          "description": "在 BrimDeck 中显示豆包工作模式的会话状态：每轮的提示词和最后一条回复交给本机 BrimDeck。Shows Doubao Work mode sessions in BrimDeck: each turn’s prompt and last reply go to BrimDeck on this PC.",
          "extensions": { "com.doubao": { "displayName": { "zh": "BrimDeck 会话状态", "en": "BrimDeck session status" } } }
        }
        """;

    public static byte[] Package()
    {
        static object[] Event(bool background) => [new { hooks = new[] { new { type = "command", command = "true",
            commandWindows = Command, timeout = 10, @async = background } } }];
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Write(string path, string text)
            {
                var entry = zip.CreateEntry(path);
                entry.LastWriteTime = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
                using var file = entry.Open();
                file.Write(Encoding.UTF8.GetBytes(text));
            }
            Write("plugin.json", Manifest);
            Write("com.doubao/hooks/hooks.json", JsonSerializer.Serialize(new { hooks = new { UserPromptSubmit = Event(false), Stop = Event(true) } }));
        }
        return stream.ToArray();
    }

    // Whether the account holds the plugin, as far as this PC can tell: by the copy of the client whose plugin folder changed
    // last. Each client keeps its own copy and syncs it at its own time: after the plugin was removed in Doubao (2026-12-15),
    // Doubao's folder lost it at once while Doubao Work's kept it for hours, though its own manager no longer listed it.
    public static bool InAccount(AgentPaths paths)
    {
        try
        {
            return Clients(paths).Where(client => Directory.Exists(client.Plugins))
                .OrderByDescending(client => Directory.GetLastWriteTimeUtc(client.Plugins)).FirstOrDefault()?.HasCopy() == true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // When the client's plugin folder last changed (an upload or a removal adds or takes away a folder in it).
    public DateTime PluginsChanged() => Directory.Exists(Plugins) ? Directory.GetLastWriteTimeUtc(Plugins) : DateTime.MinValue;

    // A disabled plugin can still have a copy on disk. Never infer that it is enabled.
    public bool HasCopy()
    {
        try
        {
            if (!Directory.Exists(Plugins)) return false;
            foreach (var folder in Directory.EnumerateDirectories(Plugins))
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                var path = Path.Combine(folder, "plugin.json");
                if (new FileInfo(path) is not { Exists: true, Length: < 65536 }) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                    if (doc.RootElement.Get("name").Text() == "brimdeck-status" &&
                        File.Exists(Path.Combine(folder, "com.doubao", "hooks", "hooks.json"))) return true;
                }
                catch (JsonException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return false;
    }
}
