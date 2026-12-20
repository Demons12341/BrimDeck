using System.Text;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents.LocalState;

// A local observation can remind the user but cannot answer a request.
public sealed record LocalAgentObservation(
    string Harness,
    string Name,
    string SessionId,
    string State,
    string HostApp,
    string? WorkspacePath,
    string? Prompt,
    string? Message,
    string? ActiveTool,
    string? ToolSummary,
    long? TokenInput,
    long? TokenOutput,
    double? CostUsd,
    DateTimeOffset UpdatedAt)
{
    public string? Model { get; init; }
    public NoticeMessage? Alert(bool observedBefore)
    {
        bool approval = State == AgentSessionStates.Approval;
        bool waiting = approval || State == AgentSessionStates.Question;
        bool failed = State == AgentSessionStates.Failed;
        if (!waiting && !(observedBefore && (failed || State == AgentSessionStates.Done))) return null;
        return new NoticeMessage
        {
            AppName = Name, Context = Prompt ?? "",
            ReplaceId = waiting ? AgentKeysWire.For(Harness, SessionId) : AgentKeysWire.Done(Harness, SessionId),
            Category = waiting ? (approval ? "warning" : "info") : failed ? "error" : "success",
            Level = waiting ? "persistent" : null,
            Title = waiting ? (approval ? Loc.T("等待审批", "Waiting for approval") : Loc.T("等待回答", "Waiting for an answer"))
                : failed ? Loc.T("出错停止", "Stopped with an error") : Loc.T("已完成", "Done"),
            Body = waiting ? Loc.T($"请在 {Name} 中处理", $"Continue in {Name}") : ""
        };
    }

    public NoticeMessage ToNoticeMessage() => new()
    {
        Type = NoticeTypes.Agent,
        EventId = SnapshotEventId(),
        AppId = Harness,
        AppName = Name,
        Session = SessionId,
        State = State,
        HostApp = HostApp,
        Workspace = WorkspacePath,
        Context = WorkspacePath is { Length: > 0 } ws ? Path.GetFileName(ws.TrimEnd('/', '\\')) : null,
        Title = Prompt,
        Body = Message,
        ActiveTool = ActiveTool,
        ToolSummary = ToolSummary,
        TokenInput = TokenInput,
        TokenOutput = TokenOutput,
        CostUsd = CostUsd,
        Model = Model,
        SourceKind = AgentSourceKinds.LocalState,
        ReadOnly = true,
        CreatedAt = UpdatedAt
    };

    private string SnapshotEventId()
    {
        string raw = string.Join('\u001F',
            Harness, SessionId, State, HostApp, WorkspacePath ?? "", Prompt ?? "", Message ?? "",
            ActiveTool ?? "", ToolSummary ?? "", TokenInput?.ToString() ?? "", TokenOutput?.ToString() ?? "",
            CostUsd?.ToString("R", System.Globalization.CultureInfo.InvariantCulture) ?? "", UpdatedAt.UtcTicks.ToString());
        return "local:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..20];
    }
}

// Incremental, atomic-replace/truncation/partial-write-safe, bounded read-only reader for VS Code family globalStorage
// task stores (Cline, Roo Code, Kilo Code) and Continue's session index.
public sealed class LocalAgentStateReader(Pricing? prices = null)
{
    private const int MaxTasksPerExtension = 6;
    private const long MaxFullReadBytes = 4L * 1024 * 1024;
    // A task's ui_messages.json holds every message and tool output of the task, and a long task's runs to tens of megabytes. It
    // is read one message at a time, so only one is held at once; past this it is not read at all.
    private const long MaxClineBytes = 128L * 1024 * 1024;
    private static readonly TimeSpan RecentWindow = TimeSpan.FromHours(24);

    public sealed record ExtensionTarget(string Harness, string Name, string ExtensionId);

    public static readonly IReadOnlyList<ExtensionTarget> ClineFamily =
    [
        new("cline", "Cline", "saoudrizwan.claude-dev"),
        new("roo-code", "Roo Code", "rooveterinaryinc.roo-cline"),
        new("kilo-code", "Kilo Code", "kilocode.kilo-code")
    ];

    public static readonly IReadOnlyList<(string Folder, string HostApp)> VsCodeFamilyFolders =
    [
        ("Code", "vscode"),
        ("Code - Insiders", "vscode-insiders"),
        ("VSCodium", "vscodium"),
        ("Cursor", "cursor"),
        ("Windsurf", "windsurf"),
        ("Antigravity", "antigravity"),
        ("Antigravity IDE", "antigravity-ide"),
        ("Qoder IDE", "qoder-ide"),
        ("Qoder CN IDE", "qoder-cn-ide"),
        ("Trae", "trae"),
        ("Trae CN", "trae-cn"),
        ("Positron", "positron")
    ];

    // (FilePath -> (Length, LastWriteUtcTicks, LastObservation)) cache so unchanged files cost zero JSON parsing.
    private readonly Dictionary<string, (long Length, long Ticks, LocalAgentObservation? Obs)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private (string Path, long Length, long Ticks, List<LocalAgentObservation> Obs)? _continueCache;

    public static bool Detected(string id, AgentPaths paths)
    {
        if (id == "continue" && File.Exists(Path.Combine(paths.Home, ".continue", "sessions", "sessions.json"))) return true;
        if (id == "cline" && Directory.Exists(Path.Combine(paths.Home, ".cline", "data", "tasks"))) return true;
        string? extension = id == "continue" ? "continue.continue" : ClineFamily.FirstOrDefault(e => e.Harness == id)?.ExtensionId;
        if (extension is null) return false;
        if (VsCodeFamilyFolders.Any(e => Directory.Exists(Path.Combine(paths.Roaming, e.Folder, "User", "globalStorage", extension)))) return true;
        foreach (var editor in new[] { ".vscode", ".vscode-insiders", ".vscode-oss", ".cursor", ".windsurf", ".antigravity", ".antigravity-ide", ".qoder", ".qoder-cn", ".trae", ".trae-cn", ".positron" })
        {
            string folder = Path.Combine(paths.Home, editor, "extensions");
            try
            {
                if (Directory.Exists(folder) && Directory.EnumerateDirectories(folder, extension + "-*")
                    .Any(d => File.Exists(Path.Combine(d, "package.json")))) return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return false;
    }

    public List<LocalAgentObservation> Scan(string roamingAppData, string userHome, DateTimeOffset now, string? only = null)
    {
        var results = new List<LocalAgentObservation>();
        var cutoff = now - RecentWindow;
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // A shared Cline task store does not identify the editor. Prefer its record to
        // an older copy with the same task ID left in an editor after migration.
        var shared = new HashSet<string>(StringComparer.Ordinal);
        if (only is null or "cline")
            ReadTasks(ClineFamily.First(e => e.Harness == "cline"), "", Path.Combine(userHome, ".cline", "data", "tasks"));
        foreach (var (editorFolder, hostApp) in VsCodeFamilyFolders)
        {
            if (only == "continue") break;
            string storageRoot = Path.Combine(roamingAppData, editorFolder, "User", "globalStorage");
            if (!Directory.Exists(storageRoot)) continue;
            foreach (var ext in ClineFamily)
            {
                if (only is not null && only != ext.Harness) continue;
                ReadTasks(ext, hostApp, Path.Combine(storageRoot, ext.ExtensionId, "tasks"));
            }
        }

        void ReadTasks(ExtensionTarget ext, string hostApp, string tasksDir)
        {
            if (!Directory.Exists(tasksDir)) return;
            var candidates = new List<(string TaskId, FileInfo UiFile)>();
            try
            {
                // Inspect ui_messages.json mtime across all task directories before selecting top candidates,
                // because NTFS does not bump parent directory mtime on in-place file overwrite.
                foreach (string dir in Directory.EnumerateDirectories(tasksDir))
                {
                    try
                    {
                        var uiFile = new FileInfo(Path.Combine(dir, "ui_messages.json"));
                        if (uiFile.Exists && uiFile.LastWriteTimeUtc >= cutoff.UtcDateTime)
                            candidates.Add((Path.GetFileName(dir), uiFile));
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }

            var recentFiles = candidates
                .OrderByDescending(x => x.UiFile.LastWriteTimeUtc)
                .Take(MaxTasksPerExtension)
                .ToList();

            foreach (var (taskId, uiFile) in recentFiles)
            {
                if (ext.Harness == "cline" && shared.Contains(taskId)) continue;
                seenFiles.Add(uiFile.FullName);
                if (ReadClineTaskCached(ext, hostApp, taskId, uiFile, now) is { } obs)
                {
                    if (hostApp.Length == 0) shared.Add(taskId);
                    results.Add(obs);
                }
            }
        }

        // 2. Continue (~/.continue/sessions/sessions.json) read-only index
        string continueSessions = Path.Combine(userHome, ".continue", "sessions", "sessions.json");
        if ((only is null or "continue") && File.Exists(continueSessions))
        {
            seenFiles.Add(continueSessions);
            results.AddRange(ReadContinueSessionsCached(continueSessions, cutoff));
        }

        // Evict stale cache entries for removed files.
        foreach (var key in _cache.Keys.Where(k => !seenFiles.Contains(k)).ToList())
            _cache.Remove(key);

        return results;
    }

    private LocalAgentObservation? ReadClineTaskCached(ExtensionTarget ext, string hostApp, string taskId, FileInfo info, DateTimeOffset now)
    {
        if (!info.Exists || info.Length == 0) return null;
        string uiFile = info.FullName;
        long len = info.Length, ticks = info.LastWriteTimeUtc.Ticks;
        if (_cache.TryGetValue(uiFile, out var cached) && cached.Length == len && cached.Ticks == ticks)
        {
            if (cached.Obs is { } hit && hit.State is AgentSessionStates.Working or AgentSessionStates.Approval or AgentSessionStates.Question
                && now - hit.UpdatedAt > AgentSessions.WorkingSilence)
            {
                var quiet = hit with { State = AgentSessionStates.Idle };
                _cache[uiFile] = (len, ticks, quiet);
                return quiet;
            }
            return cached.Obs;
        }

        if (!TryParseClineUiMessages(ext, hostApp, taskId, uiFile, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), now, out var obs, prices))
            return null;
        _cache[uiFile] = (len, ticks, obs);
        return obs;
    }

    private List<LocalAgentObservation> ReadContinueSessionsCached(string file, DateTimeOffset cutoff)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length == 0) return [];
            long len = info.Length, ticks = info.LastWriteTimeUtc.Ticks;
            if (_continueCache is { } cached && string.Equals(cached.Path, file, StringComparison.OrdinalIgnoreCase)
                && cached.Length == len && cached.Ticks == ticks)
            {
                return [.. cached.Obs.Where(o => o.UpdatedAt >= cutoff)];
            }
            if (!TryReadContinueSessions(file, DateTimeOffset.MinValue, out var parsed))
                return [];
            _continueCache = (file, len, ticks, parsed);
            return [.. parsed.Where(o => o.UpdatedAt >= cutoff)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    // Pure parser testable directly against real temp files (including partial writes, truncation, and oversized files).
    public static LocalAgentObservation? ParseClineUiMessages(
        ExtensionTarget ext, string hostApp, string taskId, string uiFile, DateTimeOffset fileTime, DateTimeOffset now)
        => TryParseClineUiMessages(ext, hostApp, taskId, uiFile, fileTime, now, out var obs) ? obs : null;

    private static bool TryParseClineUiMessages(
        ExtensionTarget ext, string hostApp, string taskId, string uiFile, DateTimeOffset fileTime, DateTimeOffset now, out LocalAgentObservation? obs, Pricing? pricing = null)
    {
        obs = null;
        try
        {
            using var stream = new FileStream(uiFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= 0 || stream.Length > MaxClineBytes) return true;
            // The array's messages one by one, each parsed alone (a whole document would hold the file several times over).
            var items = JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(stream).ToBlockingEnumerable();
            obs = ExtractClineState(ext, hostApp, taskId, items, fileTime, now, pricing);
            return true;
        }
        catch (JsonException)
        {
            // Mid-write (or not an array): never crash or fabricate state; preserve uncertainty.
            obs = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { obs = null; return false; }
    }

    private static LocalAgentObservation? ExtractClineState(
        ExtensionTarget ext, string hostApp, string taskId, IEnumerable<JsonElement> items, DateTimeOffset fileTime, DateTimeOffset now, Pricing? pricing)
    {
        string? firstPrompt = null, lastText = null, activeTool = null, toolSummary = null;
        string state = AgentSessionStates.Idle;
        var usage = new TaskUsage();
        DateTimeOffset latest = fileTime;
        bool any = false;

        foreach (var item in items)
        {
            any = true;
            if (item.ValueKind != JsonValueKind.Object) continue;
            var at = fileTime;
            if (item.TryGetProperty("ts", out var tsProp) && tsProp.ValueKind == JsonValueKind.Number && tsProp.TryGetInt64(out long ms) && TryFromUnixMs(ms, out var t))
            {
                at = t;
                if (t > latest && t <= now) latest = t;
            }
            string? type = Str(item, "type");
            string? say = Str(item, "say");
            string? ask = Str(item, "ask");
            // A request's usage is a short JSON text read whole; any other text only shows its start.
            string? text = say == "api_req_started" ? Str(item, "text") : Str(item, "text", TextHead);
            bool partial = item.TryGetProperty("partial", out var p) && p.ValueKind == JsonValueKind.True;

            if (type == "say" && say == "task" && string.IsNullOrEmpty(firstPrompt) && !string.IsNullOrWhiteSpace(text))
                firstPrompt = ClipLine(text, 200);

            if (type == "say" && say == "api_req_started" && !string.IsNullOrWhiteSpace(text))
            {
                string? model = item.TryGetProperty("modelInfo", out var info) && info.ValueKind == JsonValueKind.Object
                    ? Str(info, "modelId") : null;
                usage.Add(text, at, pricing, model);
                state = AgentSessionStates.Working;
            }
            else if (type == "say")
            {
                if (say == "completion_result") { state = AgentSessionStates.Done; if (!string.IsNullOrWhiteSpace(text)) lastText = ClipLine(text, 300); }
                else if (say == "error") { state = AgentSessionStates.Failed; if (!string.IsNullOrWhiteSpace(text)) lastText = ClipLine(text, 300); }
                else if (say == "tool") { state = AgentSessionStates.Working; activeTool = "Tool"; toolSummary = ClipLine(text ?? "", 160); }
                else if (say is "text" or "reasoning")
                {
                    state = partial ? AgentSessionStates.Working : state;
                    if (!string.IsNullOrWhiteSpace(text)) lastText = ClipLine(text, 300);
                }
            }
            else if (type == "ask")
            {
                if (ask is "tool" or "command" or "browser_action_launch" or "use_mcp_server")
                {
                    state = AgentSessionStates.Approval;
                    activeTool = ask == "command" ? "Command" : "Tool";
                    toolSummary = ClipLine(text ?? "", 160);
                }
                else if (ask == "followup")
                {
                    state = AgentSessionStates.Question;
                    if (!string.IsNullOrWhiteSpace(text)) lastText = ClipLine(text, 300);
                }
                else if (ask == "completion_result")
                {
                    state = AgentSessionStates.Done;
                }
                else if (ask == "api_req_failed")
                {
                    state = AgentSessionStates.Failed;
                    if (!string.IsNullOrWhiteSpace(text)) lastText = ClipLine(text, 300);
                }
            }
        }

        if (!any) return null;
        // If the file hasn't moved for >30 min and was left mid-work, downgrade honestly to Idle.
        if (state is AgentSessionStates.Working or AgentSessionStates.Approval or AgentSessionStates.Question
            && now - latest > AgentSessions.WorkingSilence)
            state = AgentSessionStates.Idle;

        return new LocalAgentObservation(
            ext.Harness, ext.Name, hostApp.Length == 0 ? taskId : hostApp + ":" + taskId, state, hostApp, null,
            firstPrompt, lastText, activeTool, toolSummary,
            usage.Input, usage.Output, usage.Cost, latest) { Model = usage.Model };
    }

    private sealed class TaskUsage
    {
        public long? Input, Output;
        public double? Cost;
        public string? Model;
        private bool _unpriced;

        public void Add(string text, DateTimeOffset at, Pricing? pricing, string? model)
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) return;
                long? Count(string key) => root.TryGetProperty(key, out var n) && n.ValueKind == JsonValueKind.Number
                    && n.TryGetInt64(out long value) && value is >= 0 and <= 1_000_000_000_000 ? value : null;
                var input = Count("tokensIn");
                var output = Count("tokensOut");
                if (input.HasValue) Input = (Input ?? 0) + input;
                if (output.HasValue) Output = (Output ?? 0) + output;
                var name = model ?? Str(root, "modelId") ?? Str(root, "model");
                if (name is { Length: > 0 and <= 128 }) Model = ClipLine(name, 128);
                decimal? amount = null;
                if (root.TryGetProperty("cost", out var c) && c.ValueKind == JsonValueKind.Number
                    && c.TryGetDecimal(out decimal reported) && reported >= 0) amount = reported;
                else if (input.HasValue && output.HasValue && name is { Length: > 0 and <= 128 })
                    amount = pricing?.Estimate(new TokenEntry("", at, name, input.Value, Count("cacheReads") ?? 0,
                        Count("cacheWrites") ?? 0, 0, output.Value));
                if (amount is null && (input.HasValue || output.HasValue)) _unpriced = true;
                if (_unpriced) Cost = null;
                else if (amount.HasValue) Cost = (Cost ?? 0) + (double)amount.Value;
            }
            catch (JsonException) { }
            catch (OverflowException) { _unpriced = true; Cost = null; }
        }
    }

    public static List<LocalAgentObservation> ReadContinueSessions(string file, DateTimeOffset cutoff)
        => TryReadContinueSessions(file, cutoff, out var parsed) ? parsed : [];

    private static bool TryReadContinueSessions(string file, DateTimeOffset cutoff, out List<LocalAgentObservation> results)
    {
        results = [];
        if (!TryReadSafeBounded(file, out string? text)) return false;
        if (string.IsNullOrWhiteSpace(text)) return true;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return true;
            var fileTime = File.Exists(file) ? new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero) : DateTimeOffset.UtcNow;
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                string? id = Str(item, "sessionId");
                if (string.IsNullOrEmpty(id)) continue;
                string? title = Str(item, "title");
                string? workspace = Str(item, "workspaceDirectory");
                var updated = fileTime;
                if (item.TryGetProperty("dateCreated", out var dc))
                {
                    if (dc.ValueKind == JsonValueKind.String && long.TryParse(dc.GetString(), out long ms) && TryFromUnixMs(ms, out var dt1))
                        updated = dt1;
                    else if (dc.ValueKind == JsonValueKind.Number && dc.TryGetInt64(out long ms2) && TryFromUnixMs(ms2, out var dt2))
                        updated = dt2;
                    else
                        continue;
                }
                if (updated < cutoff) continue;
                results.Add(new LocalAgentObservation(
                    "continue", "Continue", id, AgentSessionStates.Idle, "", workspace,
                    title is not null ? ClipLine(title, 200) : null, null, null, null, null, null, null, updated));
            }
        }
        catch (JsonException) { }
        results = [.. results.OrderByDescending(r => r.UpdatedAt).Take(MaxTasksPerExtension)];
        return true;
    }

    private static bool TryFromUnixMs(long ms, out DateTimeOffset value)
    {
        if (ms is <= 0 or > 4_102_444_800_000L) { value = default; return false; }
        value = DateTimeOffset.FromUnixTimeMilliseconds(ms);
        return true;
    }

    // Returns false only on transient I/O or lock errors so callers never cache a transient failure as final.
    private static bool TryReadSafeBounded(string file, out string? text)
    {
        text = null;
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= 0 || stream.Length > MaxFullReadBytes) return true;
            var buf = new byte[stream.Length];
            int read = 0;
            while (read < buf.Length && stream.Read(buf, read, buf.Length - read) is > 0 and var n) read += n;
            text = Encoding.UTF8.GetString(buf, 0, read);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // A string property; with most, only its first that many bytes as written in the file (with their escapes): a tool's output
    // can run to megabytes, of which a line is shown, and is not turned whole into a string. Null when it is not a string or does
    // not decode (bytes that are not UTF-8: the old reader took the file as text and put U+FFFD there, this one skips it).
    private static string? Str(JsonElement obj, string name, int most = int.MaxValue)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return null;
        try
        {
            var raw = System.Runtime.InteropServices.JsonMarshal.GetRawUtf8Value(v);
            if (raw.Length <= most) return v.GetString();
            // Whole escapes only, and not into a character's bytes; then closed with a quote and read as a string of its own.
            int end = 1;
            while (end < most)
            {
                int step = raw[end] != (byte)'\\' ? 1 : raw[end + 1] == (byte)'u' ? 6 : 2;
                if (end + step > most) break;
                end += step;
            }
            while (end > 1 && (raw[end] & 0xC0) == 0x80) end--;
            var head = new byte[end + 1];
            raw[..end].CopyTo(head);
            head[end] = (byte)'"';
            var reader = new Utf8JsonReader(head);
            reader.Read();
            return reader.GetString();
        }
        catch (InvalidOperationException) { return null; }
        catch (JsonException) { return null; }
    }

    // Raw bytes of a shown text read at most: far more than the 300 characters kept (ClipLine).
    private const int TextHead = 16 * 1024;

    private static string ClipLine(string text, int max)
    {
        string clean = NoticeProtocol.Clean(text, singleLine: true).Trim();
        return clean.Length <= max ? clean : clean[..(max - 1)] + "…";
    }
}
