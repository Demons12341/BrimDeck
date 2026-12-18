using System.Globalization;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Qoder and Qoder CN CLI 1.1.114 and desktop 0.6.9 write usage in projects/<project>/<session>.jsonl.
// Request starts and tool/Stop boundaries are in logs/sessions/<project>/<session>/segments instead.
// IDE 1.44.1 writes projects/<project>/transcript/<session>.jsonl without usage (see IdeFeed).
internal sealed class QoderSpeed : ISpeedFeed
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
        if (!ide) return new QoderSpeed(path, Path.Combine(root.FullName, "logs", "sessions", project.Name, session, "segments"), session);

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

    private readonly string _folder, _session;
    private readonly TranscriptFeed _main;
    private readonly Dictionary<string, TranscriptFeed> _segments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Message> _messages = [];
    private readonly Queue<string> _ids = [];
    private readonly Dictionary<(string File, long Seq), Event> _events = [];
    private readonly Queue<(string File, long Seq)> _keys = [];
    private List<TimedResponse>? _timed;

    private QoderSpeed(string path, string folder, string session)
    {
        _folder = folder;
        _session = session;
        _main = new TranscriptFeed(path, new Lines(AddMessage));
    }

    public string Source => _main.Source;

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        _main.Read(now);
        try
        {
            foreach (var file in new DirectoryInfo(_folder).EnumerateFiles("*.jsonl").OrderBy(f => f.LastWriteTimeUtc))
            {
                string path = file.FullName;
                if (!_segments.TryGetValue(path, out var feed))
                    _segments[path] = feed = new TranscriptFeed(path, new Lines(row => AddEvent(path, row)));
                // On NTFS the directory entry can keep the old length while Qoder appends to an open segment.
                else if (feed.Position == AgentTranscripts.Length(path)) continue;
                feed.Read(now);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return _timed ??= Match().ToList();
    }

    private sealed class Lines(Action<JsonElement> accept) : ILineSpeed
    {
        public void Add(string line)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                accept(doc.RootElement);
            }
            catch (JsonException) { }
        }

        public IEnumerable<TimedResponse> Timed() => [];
    }

    private sealed class Message(string id)
    {
        public readonly string Id = id;
        public readonly HashSet<string> Tools = [];
        public string Reason = "";
        public TimedResponse? Usage;
    }

    private void AddMessage(JsonElement row)
    {
        if (row.Get("type").Text() != "assistant" || row.Get("sessionId").Text() != _session
            || row.Get("isSidechain").ValueKind == JsonValueKind.True || row.Get("timestamp").Date() is not { } time) return;
        var message = row.Get("message");
        var usage = message.Get("usage");
        string id = row.Get("requestTokenAnchor").Get("requestId").Text();
        if (id.Length == 0) id = usage.Get("request_id").Text();
        if (id.Length == 0) id = message.Get("id").Text();
        if (id.Length == 0 || message.Get("model").Text() == "<synthetic>"
            || usage.Get("request_id").Text() is { Length: > 0 } request && request != id) return;

        if (!_messages.TryGetValue(id, out var item))
        {
            _messages[id] = item = new Message(id);
            _ids.Enqueue(id);
            if (_ids.Count > TranscriptSpeed.Kept) { _messages.Remove(_ids.Dequeue()); _timed = null; }
        }
        foreach (var part in message.Get("content").Items())
            if (part.Get("type").Text() == "tool_use" && part.Get("id").Text() is { Length: > 0 } call && item.Tools.Add(call))
                _timed = null;

        string reason = message.Get("stop_reason").Text();
        long output = usage.Get("output_tokens").Count();
        if (reason is not ("tool_use" or "end_turn") || output == 0) return;
        item.Reason = reason;
        item.Usage = new TimedResponse(default, time, usage.Get("input_tokens").Count(), usage.Get("cache_creation_input_tokens").Count(),
            usage.Get("cache_read_input_tokens").Count(), output);
        _timed = null;
    }

    private sealed record Event(string Type, DateTimeOffset Time, string Turn, string Loop, long Index, string Tool, string Request, string Reason);

    private void AddEvent(string file, JsonElement row)
    {
        string type = row.Get("type").Text();
        if (type is not ("turn.started" or "turn.finished" or "loop.iteration.started" or "loop.iteration.finished" or "tool.requested" or "hook.started")
            || row.Get("ts").Date() is not { } time || row.Get("turn_id").Text() is not { Length: > 0 } turn
            || row.Get("seq") is not { ValueKind: JsonValueKind.Number } seq || !seq.TryGetInt64(out long n)) return;
        var data = row.Get("data");
        if (type == "turn.started" && data.Get("is_subagent").ValueKind != JsonValueKind.False) return;
        if (type == "hook.started" && (data.Get("hook_event_name").Text() != "Stop"
            || data.Get("hook_input").Get("session_id").Text() is { Length: > 0 } session && session != _session)) return;
        var key = (file, n);
        if (!_events.TryAdd(key, new Event(type, time, turn, row.Get("loop_id").Text(), data.Get("request_index").Count(),
            row.Get("tool_call_id").Text(), data.Get("client_request_id").Text(), data.Get("reason").Text()))) return;
        _keys.Enqueue(key);
        if (_keys.Count > TranscriptSpeed.Kept * 6) _events.Remove(_keys.Dequeue());
        _timed = null;
    }

    private sealed class Loop(Event start, string segment)
    {
        public readonly Event Start = start;
        public readonly string Segment = segment;
        public readonly HashSet<string> Tools = [];
        public DateTimeOffset? Tool, Stop, Finished;
        public string Request = "", Reason = "";
        public bool Ambiguous;

        public bool Accepts(Message message)
        {
            if (Ambiguous || message.Usage is not { } usage || usage.End < Start.Time || usage.End > Finished) return false;
            if (message.Reason == "tool_use")
                return (Tool is not null || Reason == "continue_after_tool_results") && (Tools.Count == 0 || Tools.IsSubsetOf(message.Tools));
            return Tool is null && (Stop is not null || Reason == "end_turn") && (Request.Length == 0 || Request == message.Id);
        }
    }

    // Stop is logged under the session id, even though the iteration is logged under the main turn id.
    private List<Loop> Loops()
    {
        List<Loop> loops = [];
        var current = new Dictionary<string, Loop?>();
        var indices = new Dictionary<(string Turn, long Index), Loop>();
        foreach (var entry in _events.OrderBy(e => e.Value.Time).ThenBy(e => e.Key.Seq))
        {
            var e = entry.Value;
            if (e.Type == "turn.started") { current[e.Turn] = null; continue; }
            if (e.Type == "hook.started")
            {
                var open = current.Values.Where(l => l is { Finished: null, Stop: null, Tool: null } && l.Segment == entry.Key.File
                    && (e.Turn == _session || e.Turn == l.Start.Turn)).Take(2).ToArray();
                if (open is [ { } active ]) active.Stop ??= e.Time;
                continue;
            }
            if (!current.TryGetValue(e.Turn, out var loop)) continue;
            if (e.Type == "loop.iteration.started")
            {
                if (e.Loop.Length == 0 || e.Index <= 0) continue;
                var next = new Loop(e, entry.Key.File);
                if (!indices.TryAdd((e.Turn, e.Index), next))
                    next.Ambiguous = indices[(e.Turn, e.Index)].Ambiguous = true;
                if (loop is not null && (loop.Start.Loop == e.Loop || loop.Start.Time == e.Time))
                    loop.Ambiguous = next.Ambiguous = true;
                current[e.Turn] = next;
                loops.Add(next);
                continue;
            }
            if (e.Type == "turn.finished")
            {
                current.Remove(e.Turn);
                if (loop is null) continue;
                loop.Finished ??= e.Time;
                loop.Request = e.Request;
                if (e.Reason == "end_turn") loop.Reason = e.Reason;
                continue;
            }
            if (loop is null || loop.Start.Loop != e.Loop || loop.Finished is not null) continue;
            if (e.Type == "tool.requested")
            {
                loop.Tool ??= e.Time;
                if (e.Tool.Length > 0) loop.Tools.Add(e.Tool);
            }
            if (e.Type == "loop.iteration.finished")
            {
                if (e.Index > 0 && e.Index != loop.Start.Index) loop.Ambiguous = true;
                loop.Finished = e.Time;
                loop.Reason = e.Reason;
            }
        }
        return loops;
    }

    private IEnumerable<TimedResponse> Match()
    {
        var loops = Loops();
        var messages = _messages.Values.Where(m => m.Usage.HasValue).OrderBy(m => m.Usage!.Value.End).ToArray();
        int at = 0;
        for (int i = 0; i < loops.Count; i++)
        {
            var loop = loops[i];
            var until = i + 1 < loops.Count ? loops[i + 1].Start.Time : DateTimeOffset.MaxValue;
            Message? matched = null;
            while (at < messages.Length && messages[at].Usage!.Value.End < until)
            {
                var message = messages[at++];
                if (!loop.Accepts(message)) continue;
                if (matched is not null) { matched = null; break; }
                matched = message;
            }
            if (matched?.Usage is not { } usage) continue;
            var end = usage.End;
            if (loop.Tool is { } tool && tool < end) end = tool;
            if (loop.Stop is { } stop && stop < end) end = stop;
            if (end - loop.Start.Time <= TranscriptSpeed.Longest)
                yield return usage with { Start = loop.Start.Time, End = end };
        }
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
                return output > 0 ? new TimedResponse(default, DateTimeOffset.FromUnixTimeMilliseconds(time), prompt - cached, 0, cached, output) : null;
            }
            catch (JsonException) { return null; }
        }
    }
}
