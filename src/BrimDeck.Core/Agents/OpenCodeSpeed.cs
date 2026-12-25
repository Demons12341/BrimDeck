using System.Globalization;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads one OpenCode 2.x session's model responses from its SQLite database (opencode.db, via OpenCodeUsage / DataLocations).
// The format is OpenCode's own and promised by nobody (checked against OpenCode 2.5.1 CLI and desktop app on this PC, 2026-12-16):
//   - Each assistant row of session_message is one model request, keyed by (session_id, seq).
//   - time_created (also data.time.created, UTC ms) is when the step started (before the first token); data.time.streamed is when
//     the model finished streaming, before any tools run or wait for the user; data.time.completed and data.finish are written
//     once the step's tools finished as well, together with data.tokens.
//   - data.tokens.input excludes the cache; data.tokens.reasoning is separate from data.tokens.output and counted in Output here
//     as in OpenCodeUsage. Failed or interrupted steps carry data.error (or finish = "error") and are left out.
//   - Sub-agents run in sessions of their own (session_v2.parent_id), so querying by session_id never mixes them in.
//   - OpenCode 1.x wrote to a separate message table without time.streamed; its database has no session_message table and is left
//     untimed rather than counting tool execution and approval waits as model time.
public sealed class OpenCodeSpeed : ISpeedFeed
{
    private static readonly TimeSpan Lead = TimeSpan.FromMinutes(1);
    private const int PageSize = 256, MaxPages = 16;
    private const long MaxTokens = 1_000_000_000_000;

    private readonly string _database, _session;
    private readonly IDesktopSources _desktop;
    private readonly long _sinceMs;
    private long? _afterSeq;
    private readonly List<(long Seq, TimedResponse Response)> _responses = [];
    private readonly HashSet<long> _seen = [];

    public string Source { get; }

    private OpenCodeSpeed(string database, string session, IDesktopSources desktop, DateTimeOffset since)
    {
        _database = database;
        _session = session;
        _desktop = desktop;
        _sinceMs = Math.Max(0, since.ToUnixTimeMilliseconds());
        Source = "opencode:" + database + ":" + session;
    }

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (!ValidSession(target.Session)) return null;
        string database = places.Data.OpenCodeDatabase;
        if (!AgentSpeedFeeds.IsLocalDrivePath(database) || !File.Exists(database)) return null;
        var hasTable = places.Desktop.QueryDatabase(database,
            "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'session_message' LIMIT 1");
        if (hasTable is not { Count: > 0 }) return null;
        return new OpenCodeSpeed(database, target.Session, places.Desktop, target.TurnStarted - Lead);
    }

    // Initial scan uses session_message_session_time_created_id_idx (session_id, time_created, id); once a finalized seq is seen,
    // subsequent scans use session_message_session_type_seq_idx (session_id, type, seq) with no temporary sort.
    internal static string Query(string session, long? afterSeq, long sinceMs)
    {
        var culture = CultureInfo.InvariantCulture;
        string range = afterSeq is { } seq
            ? "seq > " + seq.ToString(culture)
            : "time_created >= " + sinceMs.ToString(culture);
        return "SELECT seq, time_created, "
            + "json_extract(data, '$.time.streamed'), json_extract(data, '$.time.completed'), "
            + "json_extract(data, '$.finish'), json_extract(data, '$.error'), "
            + "json_extract(data, '$.tokens.input'), json_extract(data, '$.tokens.cache.write'), "
            + "json_extract(data, '$.tokens.cache.read'), json_extract(data, '$.tokens.output'), "
            + "json_extract(data, '$.tokens.reasoning'), coalesce(json_extract(data, '$.model.id'), json_extract(data, '$.modelID')), json_extract(data, '$.cost'), json_extract(data, '$.time.firstToken') "
            + $"FROM session_message WHERE session_id = '{session}' AND type = 'assistant' AND {range} "
            + "ORDER BY seq LIMIT " + PageSize.ToString(culture);
    }

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        for (int page = 0; page < MaxPages; page++)
        {
            var rows = _desktop.QueryDatabase(_database, Query(_session, _afterSeq, _sinceMs));
            if (rows is not { Count: > 0 }) break;
            long? nextAfter = _afterSeq;
            bool blocked = false;
            foreach (var row in rows)
            {
                if (row.Length < 11 || !long.TryParse(row[0], CultureInfo.InvariantCulture, out long seq)) continue;
                bool finished = !string.IsNullOrEmpty(row[3]) || !string.IsNullOrEmpty(row[4]);
                if (!finished) { blocked = true; continue; }
                if (!blocked) nextAfter = nextAfter is { } prev ? Math.Max(prev, seq) : seq;
                if (!_seen.Add(seq)) continue;
                if (!string.IsNullOrEmpty(row[5]) || row[4] == "error") continue;
                if (row[9] is null && row[10] is null) continue;
                if (!TryMillis(row[1], out long createdMs) || !TryMillis(row[2], out long streamedMs)) continue;
                long elapsed = streamedMs - createdMs;
                if (elapsed < 0 || elapsed > (long)TranscriptSpeed.Longest.TotalMilliseconds) continue;
                DateTimeOffset start, end;
                try
                {
                    start = DateTimeOffset.FromUnixTimeMilliseconds(createdMs);
                    end = DateTimeOffset.FromUnixTimeMilliseconds(streamedMs);
                }
                catch (ArgumentOutOfRangeException) { continue; }
                long output = Math.Min(MaxTokens, Tokens(row[9]) + Tokens(row[10]));
                Keep(seq, new TimedResponse(start, end, Tokens(row[6]), Tokens(row[7]), Tokens(row[8]), output)
                {
                    Model = row.ElementAtOrDefault(11),
                    ThinkingTokens = row[10] is null ? null : Tokens(row[10]),
                    NoCacheWrite = row[7] is null, NoCacheRead = row[8] is null,
                    Timing = TryMillis(row.ElementAtOrDefault(13), out long first) && first >= createdMs
                        ? AgentTiming.From(first - createdMs, elapsed) : null,
                    ReportedCostUsd = decimal.TryParse(row.ElementAtOrDefault(12), NumberStyles.Float, CultureInfo.InvariantCulture, out var cost) && cost >= 0 ? cost : null
                });
            }
            bool advanced = nextAfter is { } n && (_afterSeq is null || n > _afterSeq.Value);
            if (advanced) _afterSeq = nextAfter;
            if (rows.Count < PageSize || !advanced) break;
        }
        return _responses.Select(entry => entry.Response);
    }

    private void Keep(long seq, TimedResponse response)
    {
        _responses.Add((seq, response));
        if (_responses.Count > TranscriptSpeed.Kept)
        {
            int drop = _responses.Count - TranscriptSpeed.Kept;
            for (int i = 0; i < drop; i++) _seen.Remove(_responses[i].Seq);
            _responses.RemoveRange(0, drop);
        }
    }

    private static bool ValidSession(string session) => SessionIds.IsSafe(session);

    private static bool TryMillis(string? text, out long millis)
        => long.TryParse(text, CultureInfo.InvariantCulture, out millis);

    private static long Tokens(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? (long)Math.Clamp(value, 0, MaxTokens) : 0;
}
