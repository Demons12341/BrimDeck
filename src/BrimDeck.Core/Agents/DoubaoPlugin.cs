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
    private const string Command = "brim.exe hook claude --id doubao --name Doubao";
    private const string HookPath = "com.doubao/hooks/hooks.json";
    private const string Manifest = """
        {
          "name": "brimdeck-status",
          "version": "1.1.0",
          "description": "在 BrimDeck 中显示豆包工作模式的会话状态：每轮的提示词和最后一条回复交给本机 BrimDeck。Shows Doubao Work mode sessions in BrimDeck: each turn’s prompt and last reply go to BrimDeck on this PC.",
          "extensions": { "com.doubao": { "displayName": { "zh": "BrimDeck 会话状态", "en": "BrimDeck session status" } } }
        }
        """;

    private static readonly JsonElement ExpectedManifest = JsonSerializer.Deserialize<JsonElement>(Manifest);
    private static readonly JsonElement ExpectedHooks = Hooks();

    private static JsonElement Hooks()
    {
        static object[] Event(bool background) => [new { hooks = new[] { new { type = "command", command = "true",
            commandWindows = Command, timeout = 10, @async = background } } }];
        return JsonSerializer.SerializeToElement(new { hooks = new { UserPromptSubmit = Event(false), Stop = Event(true) } });
    }

    public static byte[] Package()
    {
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
            Write(HookPath, ExpectedHooks.GetRawText());
        }
        return stream.ToArray();
    }

    // Whether the account holds the plugin, as far as this PC can tell: by the copy of the client whose plugin folder changed
    // last. Each client keeps its own copy and syncs it at its own time: after the plugin was removed in Doubao (2026-12-15),
    // Doubao's folder lost it at once while Doubao Work's kept it for hours, though its own manager no longer listed it.
    public static HookState AccountState(AgentPaths paths)
    {
        try
        {
            return Clients(paths).Where(client => Directory.Exists(client.Plugins))
                .OrderByDescending(client => client.PluginsChanged()).FirstOrDefault()?.State() ?? HookState.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return HookState.Unreadable; }
    }

    // When the client's plugin folder last changed (an upload or a removal adds or takes away a folder in it).
    public DateTime PluginsChanged() => Directory.Exists(Plugins) ? Directory.GetLastWriteTimeUtc(Plugins) : DateTime.MinValue;

    // A disabled plugin can still have a copy on disk. Never infer that it is enabled.
    public HookState State()
    {
        try
        {
            if (!Directory.Exists(Plugins)) return HookState.Missing;
            var state = HookState.Missing;
            foreach (var folder in Directory.EnumerateDirectories(Plugins))
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                var path = Path.Combine(folder, "plugin.json");
                if (!Readable(path)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
                    var manifest = doc.RootElement;
                    if (manifest.Get("name").Text() != "brimdeck-status") continue;
                    // Uploading a namesake replaces it account-wide. Only update our own plugin.
                    if (manifest.Get("extensions").Get("com.doubao").Get("displayName").Get("zh").Text() != "BrimDeck 会话状态")
                        return HookState.Unreadable;
                    // A newer plugin can have been synced by a different PC. Never offer a downgrade.
                    if (Version.TryParse(manifest.Get("version").Text(), out var version) &&
                        version > Version.Parse(ExpectedManifest.Get("version").Text())) return HookState.Installed;
                    state = HookState.Outdated;
                    string hooks = Path.Combine(folder, HookPath);
                    if (!Readable(hooks) || !JsonElement.DeepEquals(manifest, ExpectedManifest)) continue;
                    using var file = JsonDocument.Parse(File.ReadAllBytes(hooks));
                    if (JsonElement.DeepEquals(file.RootElement, ExpectedHooks)) return HookState.Installed;
                }
                catch (JsonException) { }
            }
            return state;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return HookState.Unreadable; }
    }

    private static bool Readable(string path) => new FileInfo(path) is { Exists: true, Length: > 0 and < 65536 } file &&
        !file.Attributes.HasFlag(FileAttributes.ReparsePoint);
}
