using System.Globalization;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Qoder and Qoder CN CLI 1.1.114 and desktop 0.6.9 write usage in projects/<project>/<session>.jsonl.
// Request starts and tool/Stop boundaries are in logs/sessions/<project>/<session>/segments instead.
// IDE 1.44.1 writes projects/<project>/transcript/<session>.jsonl without usage (see IdeFeed).
internal static class QoderSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        string session = target.Session;
        if (!CodeBuddySpeed.IsSafeSessionId(session)) return null;
        bool china = target.Harness == "qoder-cn";
        string? file = target.Transcript;
        if (string.IsNullOrEmpty(file))
        {
            string home = china ? places.Paths.Under("QODERCN_CONFIG_DIR", ".qoder-cn") : places.Paths.Under("QODER_CONFIG_DIR", ".qoder");
            file = Find(home, session);
        }
        if (!AgentSpeedFeeds.IsLocalDrivePath(file) || DataLocations.AbsolutePath(file) is not { } path
            || !Path.GetFileName(path).Equals(session + ".jsonl", StringComparison.OrdinalIgnoreCase)) return null;
        var folder = new FileInfo(path).Directory;
        bool ide = folder?.Name.Equals("transcript", StringComparison.OrdinalIgnoreCase) == true;
        var project = ide ? folder?.Parent : folder;
        if (project?.Parent is not { Parent: { } root } projects || !projects.Name.Equals("projects", StringComparison.OrdinalIgnoreCase)) return null;
        if (!ide) return new QoderCliFeed(path, Path.Combine(root.FullName, "logs", "sessions", project.Name, session, "segments"), session, AgentSpeedFeeds.IsLocalDrivePath);

        if (session.Length != 36 || !Guid.TryParseExact(session, "D", out var id)
            || !id.ToString("D").Equals(session, StringComparison.OrdinalIgnoreCase)) return null;
        var edition = china ? QoderUsage.China : QoderUsage.Global;
        foreach (string database in Databases(places.Paths, edition).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!AgentSpeedFeeds.IsLocalDrivePath(database) || !File.Exists(database)) continue;
            string sql = $"SELECT 1 FROM chat_session WHERE session_id = '{session}' AND COALESCE(parent_session_id, '') = '' LIMIT 1";
            if (places.Desktop.QueryDatabase(database, sql) is { Count: > 0 })
                return new IdeFeed(database, session, target.TurnStarted, places.Desktop);
        }
        return null;
    }

    private static string? Find(string home, string session)
    {
        if (!AgentSpeedFeeds.IsLocalDrivePath(home)) return null;
        string? found = null;
        try
        {
            foreach (string project in Directory.EnumerateDirectories(Path.Combine(home, "projects")).Take(512))
                foreach (string folder in new[] { project, Path.Combine(project, "transcript") })
                {
                    string file = Path.Combine(folder, session + ".jsonl");
                    if (!File.Exists(file)) continue;
                    if (found is not null) return null;
                    found = file;
                }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        return found;
    }

    private static IEnumerable<string> Databases(AgentPaths paths, QoderUsage.Edition edition)
    {
        if (DataLocations.AbsolutePath(paths.AppData(edition.IdeData)) is { } work)
            yield return Path.Combine(work, "cache", "db", "local.db");
        if (DataLocations.AbsolutePath(paths.Variable("VSCODE_PORTABLE")) is { } portable)
            yield return Path.Combine(portable, "user-data", "SharedClientCache", "cache", "db", "local.db");
        if (DataLocations.AbsolutePath(paths.Variable("VSCODE_APPDATA")) is { } appData)
            yield return QoderUsage.IdeDatabase(appData, edition);
        yield return QoderUsage.IdeDatabase(paths.Roaming, edition);
    }

    // IDE 1.44.1: request_id groups a turn. Each assistant row has its own id and can acquire token_info later.
    private sealed class IdeFeed(string database, string session, DateTimeOffset started, IDesktopSources desktop) : ISpeedFeed
    {
        public string Source => database + "|" + session;
        private long _since = started.ToUnixTimeMilliseconds() - 30_000;
        private readonly Dictionary<string, Row> _rows = [];
        private sealed record Row(string Request, string Role, long Time, long Order, TimedResponse? Usage);

        public IEnumerable<TimedResponse> Read(DateTimeOffset now)
        {
            string sql = "SELECT id, request_id, role, gmt_create, rowid, token_info FROM chat_message INDEXED BY message_session_id_request_id_gmt_create " +
                $"WHERE session_id = '{session}' AND gmt_create >= {_since.ToString(CultureInfo.InvariantCulture)} ORDER BY request_id, gmt_create, rowid";
            if (desktop.QueryDatabase(database, sql) is { Count: > 0 } rows)
            {
                long pendingSince = long.MaxValue, latest = _since;
                foreach (var row in rows)
                {
                    if (row.Length < 6 || row[0] is not { Length: > 0 } id || row[1] is not { Length: > 0 } request
                        || !long.TryParse(row[3], out long time) || time is <= 0 or > 253402300799999 || !long.TryParse(row[4], out long order)) continue;
                    string role = row[2] ?? "";
                    var usage = role == "assistant" ? Tokens(row[5], time) : null;
                    if (role == "assistant" && usage is null) pendingSince = Math.Min(pendingSince, time);
                    _rows[id] = new Row(request, role, time, order, usage);
                    latest = Math.Max(latest, time);
                }
                long overlap = Math.Min(latest - 30_000, pendingSince);
                _since = Math.Max(_since, Math.Max(overlap, latest - (long)TranscriptSpeed.Longest.TotalMilliseconds));
                if (_rows.Count > TranscriptSpeed.Kept * 2)
                    foreach (string id in _rows.OrderBy(x => x.Value.Time).Take(_rows.Count - TranscriptSpeed.Kept * 2).Select(x => x.Key).ToArray())
                        _rows.Remove(id);
            }

            var pending = new Dictionary<string, long>();
            foreach (var row in _rows.Values.OrderBy(r => r.Time).ThenBy(r => r.Order))
            {
                if (row.Role is "user" or "tool") pending[row.Request] = row.Time;
                else if (row.Role == "assistant" && pending.Remove(row.Request, out long start) && row.Usage is { } usage
                    && row.Time > start && row.Time - start <= TranscriptSpeed.Longest.TotalMilliseconds)
                    yield return usage with { Start = DateTimeOffset.FromUnixTimeMilliseconds(start) };
            }
        }

        private static TimedResponse? Tokens(string? json, long time)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var tokens = doc.RootElement;
                long prompt = tokens.Get("prompt_tokens").Count(), cached = Math.Min(prompt, tokens.Get("cached_tokens").Count());
                long output = tokens.Get("completion_tokens").Count();
                return output > 0 ? new TimedResponse(default, DateTimeOffset.FromUnixTimeMilliseconds(time), prompt - cached, 0, cached, output) { NoCacheWrite = true, NoCacheRead = tokens.Get("cached_tokens").ValueKind != JsonValueKind.Number } : null;
            }
            catch (JsonException) { return null; }
        }
    }
}
