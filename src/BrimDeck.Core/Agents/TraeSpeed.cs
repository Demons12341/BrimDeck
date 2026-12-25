using System.Globalization;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// How fast the model wrote in a TRAE or TRAE CN session, read from its encrypted SQLite database (TraeUsage.Database, via
// IDesktopSources.QueryTraeDatabase, which decrypts only the pages SQLite reads and skips reopening while the files stay as they
// were). The tables and fields are TRAE's own and promised by nobody (checked on this PC, 2026-12-16, on TRAE 3.6.24 and TRAE CN
// 3.4.33):
//
// - Each hook carries session_id, which matches history_v2.session_id (and chat_session.session_id).
// - history_v2 holds one row per user message, assistant response and tool result, with created_at in Unix seconds, indexed by
//   session_id. Joining server_history_info on client_history_id = history_v2_id gives each completed assistant response's exact
//   token counts (exact_prompt_tokens_v1, exact_output_tokens_v1, exact_reasoning_tokens_v1, exact_total_tokens_v1).
// - A user or tool row is written right before the next model request and its following assistant row once the response ended,
//   so each response is timed from its immediately preceding user/tool row to its assistant row.
// - Sub-agent calls run via the Task tool are not written into the parent session's history_v2; joining agent_run also excludes
//   any row belonging to a child agent run (parent_run_id set).
// - The SQL string is fixed per session so DesktopSources.QueryTraeDatabase reuses one cache slot and its fast stamp check skips
//   reopening the database while it has not changed.
public sealed class TraeSpeed : ISpeedFeed
{
    // Rows read at most per session: enough for TranscriptSpeed.Kept responses (each paired with its preceding input row).
    public const int RowLimit = TranscriptSpeed.Kept * 2;
    private static readonly TimeSpan Lookback = TimeSpan.FromMinutes(2);

    private readonly IDesktopSources _desktop;
    private readonly string _database, _sql;
    private IReadOnlyList<string?[]>? _lastRows;
    private List<TimedResponse> _timed = [];

    public string Source { get; }

    private TraeSpeed(IDesktopSources desktop, string database, string session, long minUnixSeconds)
    {
        _desktop = desktop;
        _database = database;
        _sql = BuildQuery(session, minUnixSeconds);
        Source = database + "|" + session;
    }

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        var edition = target.Harness switch
        {
            "trae" => TraeUsage.International,
            "trae-cn" => TraeUsage.China,
            _ => null
        };
        if (edition is null || !IsValidSession(target.Session)) return null;
        var databases = Databases(TraeUsage.DataFolders(places.Data, places.Desktop, edition));
        if (databases.Count == 0) return null;
        string? database = databases.Count == 1 ? databases[0] : FindDatabase(places.Desktop, databases, target.Session);
        if (database is null) return null;
        long minUnixSeconds = Math.Max(0, (target.TurnStarted - Lookback).ToUnixTimeSeconds());
        return new TraeSpeed(places.Desktop, database, target.Session, minUnixSeconds);
    }

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        var rows = _desktop.QueryTraeDatabase(_database, _sql);
        if (rows is null) return _timed;
        if (ReferenceEquals(rows, _lastRows)) return _timed;
        _timed = Parse(rows);
        _lastRows = rows;
        return _timed;
    }

    internal static bool IsValidSession(string session) => SessionIds.IsSafe(session);

    internal static string SessionProbeQuery(string session)
        => $"SELECT 1 FROM chat_session WHERE session_id = '{session}' LIMIT 1";

    // Indexed lookup on history_v2(session_id) -> server_history_info(client_history_id) -> agent_run(agent_run_id); extracts
    // only scalar fields so large message payloads never leave SQLite.
    internal static string BuildQuery(string session, long minUnixSeconds) =>
        "SELECT h.id, h.created_at, " +
        "COALESCE(CASE WHEN json_valid(h.messages) THEN json_extract(h.messages, '$.raw_messages[0].role') END, " +
        "CASE WHEN json_valid(s.messages) THEN json_extract(s.messages, '$.raw_messages[0].role') END), " +
        "CASE WHEN json_valid(s.extra_info) THEN json_extract(s.extra_info, '$.exact_prompt_tokens_v1') END, " +
        "CASE WHEN json_valid(s.extra_info) THEN json_extract(s.extra_info, '$.exact_output_tokens_v1') END, " +
        "CASE WHEN json_valid(s.extra_info) THEN json_extract(s.extra_info, '$.exact_reasoning_tokens_v1') END, " +
        "CASE WHEN json_valid(s.extra_info) THEN json_extract(s.extra_info, '$.exact_total_tokens_v1') END, " +
        "CASE WHEN json_valid(s.extra_info) THEN json_extract(s.extra_info, '$.exact_cache_read_input_tokens_v1') END, " +
        "CASE WHEN json_valid(s.extra_info) THEN json_extract(s.extra_info, '$.exact_cache_creation_input_tokens_v1') END, " +
        "ar.parent_run_id " +
        "FROM history_v2 h " +
        "LEFT JOIN server_history_info s ON s.client_history_id = h.history_v2_id AND COALESCE(s.is_deleted, 0) = 0 " +
        "LEFT JOIN agent_run ar ON ar.agent_run_id = h.agent_run_id " +
        $"WHERE h.session_id = '{session}' AND h.deleted_at = 0 AND h.created_at >= {minUnixSeconds.ToString(CultureInfo.InvariantCulture)} " +
        $"ORDER BY h.id DESC LIMIT {RowLimit.ToString(CultureInfo.InvariantCulture)}";

    internal static List<TimedResponse> Parse(IReadOnlyList<string?[]> rows)
    {
        var timed = new List<TimedResponse>();
        if (rows.Count == 0) return timed;
        bool descending = rows.Count > 1 && TryId(rows[0], out var first) && TryId(rows[^1], out var last) && first > last;
        DateTimeOffset? pending = null;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[descending ? rows.Count - 1 - i : i];
            if (row.Length < 10) continue;
            // A child agent run belongs to a sub-agent, not the main session.
            if (!string.IsNullOrEmpty(row[9])) continue;
            if (!TryTimestamp(row[1], out var time)) continue;
            var role = row[2];
            if (role is "user" or "tool")
            {
                pending = time;
                continue;
            }
            if (role != "assistant") continue;
            var start = pending;
            pending = null;
            if (start is not { } began || time < began || time - began > TranscriptSpeed.Longest) continue;
            long? rawOutput = Count(row[4]);
            if (rawOutput is null) continue;
            long rawInput = Count(row[3]) ?? 0;
            long reasoning = Count(row[5]) ?? 0;
            long? total = Count(row[6]);
            long cacheRead = Count(row[7]) ?? 0;
            long cacheWrite = Count(row[8]) ?? 0;
            long input = rawInput, output = rawOutput.Value;
            if (total is > 0 and var t)
            {
                if (rawInput + output == t)
                {
                    if (cacheRead + cacheWrite <= rawInput) input = rawInput - cacheRead - cacheWrite;
                    else if (cacheRead <= rawInput) { input = rawInput - cacheRead; cacheWrite = 0; }
                }
                else if (reasoning > 0 && rawInput + output + reasoning == t)
                {
                    output += reasoning;
                    if (cacheRead + cacheWrite <= rawInput) input = rawInput - cacheRead - cacheWrite;
                }
                else if (reasoning > 0 && rawInput + cacheRead + cacheWrite + output + reasoning == t)
                {
                    output += reasoning;
                }
            }
            else if (cacheRead + cacheWrite <= rawInput)
            {
                input = rawInput - cacheRead - cacheWrite;
            }
            if (input == 0 && cacheRead == 0 && cacheWrite == 0 && output == 0) continue;
            timed.Add(new TimedResponse(began, time, Math.Max(0, input), Math.Max(0, cacheWrite), Math.Max(0, cacheRead), Math.Max(0, output))
                { ThinkingTokens = Count(row[5]), NoCacheRead = Count(row[7]) is null, NoCacheWrite = Count(row[8]) is null });
        }
        if (timed.Count > TranscriptSpeed.Kept)
            timed.RemoveRange(0, timed.Count - TranscriptSpeed.Kept);
        return timed;
    }

    private static List<string> Databases(IReadOnlyList<string> folders)
    {
        var list = new List<string>();
        foreach (var folder in folders)
        {
            foreach (var module in new[] { "ai-agent", "ai-chat" })
            {
                var candidate = Path.Combine(folder, "ModularData", module, "database.db");
                if (AgentSpeedFeeds.IsLocalDrivePath(candidate) && File.Exists(candidate))
                {
                    list.Add(candidate);
                    break;
                }
            }
        }
        return list;
    }

    private static string? FindDatabase(IDesktopSources desktop, IReadOnlyList<string> databases, string session)
    {
        var probe = SessionProbeQuery(session);
        foreach (var database in databases)
            if (desktop.QueryTraeDatabase(database, probe) is { Count: > 0 }) return database;
        return null;
    }

    private static bool TryId(string?[] row, out long id)
    {
        id = 0;
        return row.Length > 0 && long.TryParse(row[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
    }

    private static long? Count(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) && value >= 0
            ? (long)Math.Clamp(value, 0, 1_000_000_000_000d) : null;

    private static bool TryTimestamp(string? text, out DateTimeOffset time)
    {
        time = default;
        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num) || num <= 0) return false;
        try
        {
            time = num >= 1_000_000_000_000L
                ? DateTimeOffset.FromUnixTimeMilliseconds(num)
                : DateTimeOffset.FromUnixTimeSeconds(num);
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
    }
}
