using System.Globalization;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reads one ZCode session's model responses from its SQLite database (cli\db\db.sqlite, following ZCODE_HOME,
// ZCODE_SESSION_DB_PATH, ZCODE_SESSION_DB and cli\config.json's storage.sessionDbPath via ZCodeUsage.SessionDatabase).
// The format is ZCode's own and promised by nobody (checked against ZCode 4.0.0 on this PC, 2026-12-16):
//   - model_usage holds one row per model API request: started_at (UTC ms) to completed_at (UTC ms, written before tools run).
//   - query_source = 'main_turn' keeps only the main agent's turn responses, leaving out subagents ('subagent', 'workflow_child')
//     and auxiliary calls ('session_title', 'compact'). status = 'completed' leaves out running, cancelled and failed requests.
//   - input_tokens includes cached reads and cache writes, and output_tokens already includes reasoning tokens (ZCodeUsage).
//   - Unary '+' on session_id and query_source keeps Windows' winsqlite3 from choosing model_usage_query_source_idx (which would
//     scan every main_turn row in the database) and directs it onto model_usage_started_model_idx (started_at >= ...) in order.
public sealed class ZCodeSpeed : ISpeedFeed
{
    private static readonly TimeSpan Lead = TimeSpan.FromMinutes(1);
    private const int PageSize = 256, MaxPages = 16;
    private const long MaxTokens = 1_000_000_000_000;

    private readonly string _database, _session;
    private readonly IDesktopSources _desktop;
    private bool _hasModel, _hasTiming, _hasThinking;
    private long _sinceMs;
    private readonly List<(string Id, TimedResponse Response)> _responses = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    public string Source { get; }

    private ZCodeSpeed(string database, string session, IDesktopSources desktop, DateTimeOffset since)
    {
        _database = database;
        _session = session;
        _desktop = desktop;
        _sinceMs = Math.Max(0, since.ToUnixTimeMilliseconds());
        Source = "zcode:" + database + ":" + session;
    }

    public static ISpeedFeed? Open(SpeedTarget target, SpeedPlaces places, DateTimeOffset now)
    {
        if (!ValidSession(target.Session)) return null;
        string database = ZCodeUsage.SessionDatabase(places.Data.ZCodeHome, places.Data.ZCodeSessionDatabase);
        if (!AgentSpeedFeeds.IsLocalDrivePath(database) || !File.Exists(database)) return null;
        var hasTable = places.Desktop.QueryDatabase(database,
            "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'model_usage' LIMIT 1");
        if (hasTable is not { Count: > 0 }) return null;
        var columns = places.Desktop.QueryDatabase(database, "SELECT name FROM pragma_table_info('model_usage') WHERE name IN ('model_id','time_to_first_token_ms','reasoning_tokens')");
        return new ZCodeSpeed(database, target.Session, places.Desktop, target.TurnStarted - Lead)
        {
            _hasModel = columns?.Any(row => row is ["model_id"]) == true,
            _hasTiming = columns?.Any(row => row is ["time_to_first_token_ms"]) == true,
            _hasThinking = columns?.Any(row => row is ["reasoning_tokens"]) == true
        };
    }

    internal static string Query(string session, long sinceMs, bool hasModel = false, bool hasTiming = false, bool hasThinking = false)
    {
        var culture = CultureInfo.InvariantCulture;
        return "SELECT id, status, started_at, completed_at, "
            + "input_tokens, cache_creation_input_tokens, cache_read_input_tokens, output_tokens " + (hasModel ? ", model_id " : ", NULL ")
            + (hasTiming ? ", time_to_first_token_ms " : ", NULL ") + (hasThinking ? ", reasoning_tokens " : "")
            + "FROM model_usage "
            + $"WHERE started_at >= {sinceMs.ToString(culture)} AND +session_id = '{session}' AND +query_source = 'main_turn' "
            + "ORDER BY started_at LIMIT " + PageSize.ToString(culture);
    }

    public IEnumerable<TimedResponse> Read(DateTimeOffset now)
    {
        for (int page = 0; page < MaxPages; page++)
        {
            var rows = _desktop.QueryDatabase(_database, Query(_session, _sinceMs, _hasModel, _hasTiming, _hasThinking));
            if (rows is not { Count: > 0 }) break;
            long nextSince = _sinceMs;
            bool blocked = false;
            foreach (var row in rows)
            {
                if (row.Length < 8 || string.IsNullOrEmpty(row[0]) || !long.TryParse(row[2], CultureInfo.InvariantCulture, out long startedMs)) continue;
                string status = row[1] ?? "";
                if (status == "running")
                {
                    if (!blocked && startedMs > nextSince) nextSince = startedMs;
                    blocked = true;
                    continue;
                }
                if (!blocked && startedMs > nextSince) nextSince = startedMs;
                if (status != "completed") continue;
                if (!_seen.Add(row[0]!)) continue;
                if (!long.TryParse(row[3], CultureInfo.InvariantCulture, out long completedMs)) continue;
                long elapsed = completedMs - startedMs;
                if (elapsed < 0 || elapsed > (long)TranscriptSpeed.Longest.TotalMilliseconds) continue;
                DateTimeOffset start, end;
                try
                {
                    start = DateTimeOffset.FromUnixTimeMilliseconds(startedMs);
                    end = DateTimeOffset.FromUnixTimeMilliseconds(completedMs);
                }
                catch (ArgumentOutOfRangeException) { continue; }
                long totalInput = Tokens(row[4]);
                long cacheRead = Math.Min(totalInput, Tokens(row[6]));
                long cacheWrite = Math.Min(totalInput - cacheRead, Tokens(row[5]));
                long input = totalInput - cacheRead - cacheWrite;
                Keep(row[0]!, new TimedResponse(start, end, input, cacheWrite, cacheRead, Tokens(row[7]))
                {
                    Model = row.ElementAtOrDefault(8),
                    ThinkingTokens = row.ElementAtOrDefault(10) is null ? null : Tokens(row[10]),
                    NoCacheWrite = row[5] is null, NoCacheRead = row[6] is null,
                    Timing = long.TryParse(row.ElementAtOrDefault(9), CultureInfo.InvariantCulture, out long first)
                        ? AgentTiming.From(first, elapsed) : null
                });
            }
            bool advanced = nextSince > _sinceMs;
            if (advanced) _sinceMs = nextSince;
            if (rows.Count < PageSize || !advanced) break;
        }
        return _responses.Select(entry => entry.Response);
    }

    private void Keep(string id, TimedResponse response)
    {
        _responses.Add((id, response));
        if (_responses.Count > TranscriptSpeed.Kept)
        {
            int drop = _responses.Count - TranscriptSpeed.Kept;
            for (int i = 0; i < drop; i++) _seen.Remove(_responses[i].Id);
            _responses.RemoveRange(0, drop);
        }
    }

    private static bool ValidSession(string session) => SessionIds.IsSafe(session);

    private static long Tokens(string? text)
        => long.TryParse(text, CultureInfo.InvariantCulture, out long value) ? Math.Clamp(value, 0, MaxTokens) : 0;
}
