using System.Globalization;
using System.Text;
using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads model response speed for QwenWork CN (千问办公 2.5.2, flash-cli OpenCode engine 0.48.2; checked on this PC, 2026-12-16).
//
// The schema is the tool's own and promised by nobody:
// - QwenWork CN's hooks report an internal subChatId as session_id and pass ~/.qwenworkcn/logs/hooks/<sha256>.jsonl as
//   transcript_path. The hook transcript's first user line carries promptId ("msg_..."), which is the primary key of that prompt
//   in ~/.qwenworkcn/.harness/<engine>/qwenwork/qwenwork.db's message table, resolving the OpenCode session_id ("ses_...") in one
//   primary-key lookup (falling back to a "prt_..." part id or a direct "ses_..." session id).
// - Each model response is a row of message with role "assistant", time.created and time.completed (ms), and tokens
//   {input, output, reasoning, cache: {read, write}} (input excludes cache; reasoning is added to output, as in QwenWorkUsage).
// - Because OpenCode marks message.time.completed only after any tool calls in that step finish, the merged union of tool part
//   execution intervals [state.time.start, state.time.end] is subtracted from [created, completed] so tool and user-wait time is
//   excluded from model speed.
// - All queries use indexes (message primary key, message_session_time_created_id_idx, part_message_id_id_idx) and extract only
//   scalar fields. Sub-agents run in separate session rows (parent_id set) and are automatically excluded by session_id.
public static class QwenWorkSpeed
{
    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        var databases = QwenWorkUsage.Databases(places.Data.QwenWorkCnHome);
        if (databases.Count == 0) return null;
        bool hasDirectSession = IsSafeId(target.Session) && target.Session.StartsWith("ses_", StringComparison.Ordinal);
        bool hasTranscript = AgentSpeedFeeds.IsLocalDrivePath(target.Transcript);
        if (!hasDirectSession && !hasTranscript) return null;
        return new QwenWorkSpeedFeed(databases, target, places.Desktop);
    }

    internal static bool IsSafeId(string? id) => SessionIds.IsSafe(id, 4);

    // Primary-key lookup for a prompt message id or part id.
    internal static string ResolveByMessageQuery(string messageId)
        => $"SELECT session_id FROM message WHERE id = '{messageId}' LIMIT 1";

    internal static string ResolveByPartQuery(string partId)
        => $"SELECT session_id FROM part WHERE id = '{partId}' LIMIT 1";

    internal static string ResolveSessionQuery(string sessionId)
        => $"SELECT id FROM session WHERE id = '{sessionId}' LIMIT 1";

    // Indexed on message_session_time_created_id_idx (session_id, time_created, id). Extracts only scalar fields.
    internal static string MessagesQuery(string sessionId, long sinceMs)
        => "SELECT id, time_created, json_extract(data, '$.time.created'), json_extract(data, '$.time.completed'), " +
           "json_extract(data, '$.tokens.input'), json_extract(data, '$.tokens.cache.write'), json_extract(data, '$.tokens.cache.read'), " +
           "json_extract(data, '$.tokens.output'), json_extract(data, '$.tokens.reasoning'), json_extract(data, '$.error') " +
           $"FROM message WHERE session_id = '{sessionId}' AND time_created >= {sinceMs.ToString(CultureInfo.InvariantCulture)} " +
           "AND json_extract(data, '$.role') = 'assistant' ORDER BY time_created ASC, id ASC";

    // Indexed on part_message_id_id_idx (message_id, id). Extracts only tool execution start/end timestamps.
    internal static string ToolPartsQuery(IEnumerable<string> messageIds)
        => "SELECT message_id, json_extract(data, '$.state.time.start'), json_extract(data, '$.state.time.end') " +
           $"FROM part WHERE message_id IN ({string.Join(',', messageIds.Select(id => "'" + id + "'"))}) AND json_extract(data, '$.type') = 'tool'";
}

internal sealed class QwenWorkSpeedFeed : ISpeedFeed
{
    private const int TranscriptPeek = 256 << 10;
    private const int PartBatch = 64;

    private readonly IReadOnlyList<string> _databases;
    private readonly SpeedTarget _target;
    private readonly IDesktopSources _desktop;
    private readonly List<(string Id, TimedResponse Response)> _responses = [];
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);
    private string? _database;
    private string? _sessionId;
    private long _cursorMs;
    // When the session was first and last looked for. A session not in the databases yet is looked for again at each read for
    // its first minute (a short turn's rows come within seconds, and the turn is read only shortly after it ends), then every
    // half minute: each look queries every database and reads the transcript's head.
    private DateTimeOffset _firstLook = DateTimeOffset.MinValue, _lookedAt = DateTimeOffset.MinValue;
    private static readonly TimeSpan LookOften = TimeSpan.FromMinutes(1), LookAgain = TimeSpan.FromSeconds(30);

    public string Source { get; }

    public QwenWorkSpeedFeed(IReadOnlyList<string> databases, SpeedTarget target, IDesktopSources desktop)
    {
        _databases = databases;
        _target = target;
        _desktop = desktop;
        _cursorMs = (target.TurnStarted - TimeSpan.FromMinutes(1)).ToUnixTimeMilliseconds();
        Source = string.Join('|', databases) + "|" + (target.Transcript ?? target.Session);
    }

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        if (_database is null || _sessionId is null)
        {
            if (_firstLook == DateTimeOffset.MinValue) _firstLook = now;
            if (now - _firstLook < LookOften || now - _lookedAt >= LookAgain) { _lookedAt = now; Resolve(); }
        }
        if (_database is null || _sessionId is null) return _responses.Select(x => x.Response);

        var rows = _desktop.QueryDatabase(_database, QwenWorkSpeed.MessagesQuery(_sessionId, _cursorMs));
        if (rows is null || rows.Count == 0) return _responses.Select(x => x.Response);

        var fresh = new List<(string Id, long StartMs, long EndMs, long Input, long Write, long Read, long Output, long? Thinking, bool NoWrite, bool NoRead)>();
        long? earliestPending = null;
        long? latestCompleted = null;

        foreach (var row in rows)
        {
            if (row.Length < 10 || !QwenWorkSpeed.IsSafeId(row[0])) continue;
            string id = row[0]!;
            long createdCol = ParseLong(row[1]);
            long startMs = ParseLong(row[2]);
            if (startMs <= 0) startMs = createdCol;
            long completedMs = ParseLong(row[3]);

            if (completedMs <= 0)
            {
                if (createdCol > 0 && (earliestPending is null || createdCol < earliestPending)) earliestPending = createdCol;
                continue;
            }
            if (createdCol > 0 && (latestCompleted is null || createdCol > latestCompleted)) latestCompleted = createdCol;
            if (_done.Contains(id)) continue;

            // Skip error messages and empty/aborted messages without tokens.
            if (!string.IsNullOrEmpty(row[9])) { _done.Add(id); continue; }
            long input = OpenCodeSqliteReader.ParseCount(row[4]);
            long write = OpenCodeSqliteReader.ParseCount(row[5]);
            long read = OpenCodeSqliteReader.ParseCount(row[6]);
            long output = OpenCodeSqliteReader.ParseCount(row[7]) + OpenCodeSqliteReader.ParseCount(row[8]);
            if (input == 0 && write == 0 && read == 0 && output == 0) { _done.Add(id); continue; }

            if (startMs > 0 && completedMs >= startMs)
                fresh.Add((id, startMs, completedMs, input, write, read, output, row[8] is null ? null : OpenCodeSqliteReader.ParseCount(row[8]), row[5] is null, row[6] is null));
            else
                _done.Add(id);
        }

        if (fresh.Count > 0)
        {
            var toolIntervals = new Dictionary<string, List<(long Start, long End)>>(StringComparer.Ordinal);
            bool partsOk = true;
            for (int i = 0; i < fresh.Count; i += PartBatch)
            {
                var batch = fresh.Skip(i).Take(PartBatch).Select(x => x.Id).ToList();
                var partRows = _desktop.QueryDatabase(_database, QwenWorkSpeed.ToolPartsQuery(batch));
                if (partRows is null) { partsOk = false; break; }
                foreach (var prow in partRows)
                {
                    if (prow.Length < 3 || string.IsNullOrEmpty(prow[0])) continue;
                    long ts = ParseLong(prow[1]), te = ParseLong(prow[2]);
                    if (ts > 0 && te > ts)
                    {
                        if (!toolIntervals.TryGetValue(prow[0]!, out var list)) toolIntervals[prow[0]!] = list = [];
                        list.Add((ts, te));
                    }
                }
            }
            if (partsOk)
            {
                foreach (var m in fresh)
                {
                    _done.Add(m.Id);
                    long toolMs = toolIntervals.TryGetValue(m.Id, out var intervals) ? MergedOverlap(intervals, m.StartMs, m.EndMs) : 0;
                    long modelMs = Math.Max(0, (m.EndMs - m.StartMs) - toolMs);
                    if (modelMs > (long)TranscriptSpeed.Longest.TotalMilliseconds) continue;
                    try
                    {
                        var start = DateTimeOffset.FromUnixTimeMilliseconds(m.StartMs);
                        var end = start + TimeSpan.FromMilliseconds(modelMs);
                        _responses.Add((m.Id, new TimedResponse(start, end, m.Input, m.Write, m.Read, m.Output) { ThinkingTokens = m.Thinking, NoCacheWrite = m.NoWrite, NoCacheRead = m.NoRead }));
                    }
                    catch (ArgumentOutOfRangeException) { }
                }
                if (_responses.Count > TranscriptSpeed.Kept)
                {
                    int drop = _responses.Count - TranscriptSpeed.Kept;
                    for (int i = 0; i < drop; i++) _done.Remove(_responses[i].Id);
                    _responses.RemoveRange(0, drop);
                }
                AdvanceCursor(earliestPending, latestCompleted);
            }
        }
        else
        {
            AdvanceCursor(earliestPending, latestCompleted);
        }

        return _responses.Select(x => x.Response);
    }

    private void AdvanceCursor(long? earliestPending, long? latestCompleted)
    {
        if (earliestPending is { } pending)
        {
            if (pending > _cursorMs) _cursorMs = pending;
        }
        else if (latestCompleted is { } completed && completed > _cursorMs)
        {
            _cursorMs = completed;
        }
    }

    private void Resolve()
    {
        if (QwenWorkSpeed.IsSafeId(_target.Session) && _target.Session.StartsWith("ses_", StringComparison.Ordinal))
        {
            foreach (var db in _databases)
                if (_desktop.QueryDatabase(db, QwenWorkSpeed.ResolveSessionQuery(_target.Session)) is { Count: > 0 })
                { _database = db; _sessionId = _target.Session; return; }
        }
        var (promptId, partId) = PeekTranscript(_target.Transcript);
        if (promptId is not null)
        {
            foreach (var db in _databases)
                if (FirstId(_desktop.QueryDatabase(db, QwenWorkSpeed.ResolveByMessageQuery(promptId))) is { } sid)
                { _database = db; _sessionId = sid; return; }
        }
        if (partId is not null)
        {
            foreach (var db in _databases)
                if (FirstId(_desktop.QueryDatabase(db, QwenWorkSpeed.ResolveByPartQuery(partId))) is { } sid)
                { _database = db; _sessionId = sid; return; }
        }
    }

    private static string? FirstId(IReadOnlyList<string?[]>? rows)
        => rows is { Count: > 0 } && rows[0].Length > 0 && QwenWorkSpeed.IsSafeId(rows[0][0]) ? rows[0][0] : null;

    private static (string? PromptId, string? PartId) PeekTranscript(string? path)
    {
        if (!AgentSpeedFeeds.IsLocalDrivePath(path)) return (null, null);
        string? promptId = null, partId = null;
        try
        {
            using var stream = new FileStream(path!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int take = (int)Math.Min(TranscriptPeek, stream.Length);
            if (take <= 0) return (null, null);
            var bytes = new byte[take];
            int read = 0;
            while (read < take && stream.Read(bytes, read, take - read) is > 0 and var n) read += n;
            foreach (var line in Encoding.UTF8.GetString(bytes, 0, read).Split('\n'))
            {
                if (!line.StartsWith('{')) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (promptId is null && root.TryGetProperty("promptId", out var pid) && pid.ValueKind == JsonValueKind.String
                        && pid.GetString() is { } p && p.StartsWith("msg_", StringComparison.Ordinal) && QwenWorkSpeed.IsSafeId(p))
                        promptId = p;
                    if (partId is null && root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object
                        && msg.TryGetProperty("id", out var mid) && mid.ValueKind == JsonValueKind.String
                        && mid.GetString() is { } prt && prt.StartsWith("prt_", StringComparison.Ordinal) && QwenWorkSpeed.IsSafeId(prt))
                        partId = prt;
                    if (promptId is not null) return (promptId, partId);
                }
                catch (JsonException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        return (promptId, partId);
    }

    internal static long MergedOverlap(List<(long Start, long End)> intervals, long clipStart, long clipEnd)
    {
        var clipped = new List<(long Start, long End)>(intervals.Count);
        foreach (var (s, e) in intervals)
        {
            long a = Math.Max(clipStart, s), b = Math.Min(clipEnd, e);
            if (b > a) clipped.Add((a, b));
        }
        if (clipped.Count == 0) return 0;
        clipped.Sort((x, y) => x.Start.CompareTo(y.Start));
        long total = 0, curStart = clipped[0].Start, curEnd = clipped[0].End;
        for (int i = 1; i < clipped.Count; i++)
        {
            var (a, b) = clipped[i];
            if (a <= curEnd) curEnd = Math.Max(curEnd, b);
            else { total += curEnd - curStart; curStart = a; curEnd = b; }
        }
        return total + (curEnd - curStart);
    }

    private static long ParseLong(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value > 0
            ? (long)Math.Clamp(Math.Round(value), 0, 253_402_300_799_999) : 0;
}
