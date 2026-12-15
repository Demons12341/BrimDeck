using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Desktop replaces its plugin directory on startup. Its engine shares MiMo Code's database,
// so use the session's desktop build marker, including for custom providers. The membership
// provider also identifies desktop responses on older builds. Never select content.
// Each scan reads only the messages added since the last one and the few still open, each found by its rowid. One predicate
// that joins the two (an OR, or rowid IN a UNION) made SQLite walk every message of every session, which grows with the user's
// whole history: Windows' own winsqlite3, which BrimDeck uses, does so even where a newer SQLite would not (EXPLAIN QUERY PLAN,
// 2026-12-15). So each arm has a plain rowid condition of its own, and CROSS JOIN keeps message as the outer loop.
public sealed class MiMoDesktopTurns(DesktopAgentLog tool)
{
    private readonly DesktopAgentTurns _turns = new(tool);
    private long? _through;
    private readonly Dictionary<string, long> _open = [];
    // A sub-agent runs in its parent's session (the actor tool): a prompt of its own, then answers to it, while the parent's
    // answer waits on the tool, running until the sub-agent ends (MiMo desktop, 2026-12-15). Its answers belong to the parent's turn, whose end is the
    // turn's end; the turns found so are kept here and passed over.
    private readonly HashSet<string> _nested = [];
    private readonly Dictionary<string, (string Session, bool Calls)> _waiting = [];

    private const string Arm = """
        SELECT m.rowid, m.session_id, json_extract(m.data,'$.parentID'),
               json_extract(m.data,'$.finish'), json_extract(m.data,'$.error.name'),
               coalesce((SELECT min(CASE WHEN json_extract(p.data,'$.tool')='question' THEN 1
                                         ELSE json_extract(p.data,'$.state.time.start') END)
                         FROM part p WHERE p.message_id=m.id
                           AND json_extract(p.data,'$.type')='tool'
                           AND json_extract(p.data,'$.state.status')='running'),0)
        FROM message m CROSS JOIN session s ON s.id=m.session_id
        WHERE {0} AND s.parent_id IS NULL
          AND json_extract(m.data,'$.role')='assistant'
          AND (s.version GLOB 'desktop-?*' OR json_extract(m.data,'$.providerID')='mimo-desktop')
        """;

    // The messages after through, and those of open (rowids at or before it).
    internal static string Query(long through, IReadOnlyCollection<long> open)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        string sql = string.Format(culture, Arm, $"m.rowid > {through.ToString(culture)}");
        if (open.Count > 0) sql += " UNION ALL " + string.Format(culture, Arm, $"m.rowid IN ({string.Join(',', open.Select(id => id.ToString(culture)))})");
        return sql + " ORDER BY 1 LIMIT 256";
    }

    internal bool Scan(Func<string, IReadOnlyList<string?[]>?> query, Action<AgentHookPlan> post,
        IReadOnlyDictionary<string, long>? permissions = null)
    {
        bool initialScan = _through is null;
        if (_through is null)
        {
            var initial = query("SELECT coalesce(max(rowid),0) FROM message");
            if (initial is not [[var high]] || !long.TryParse(high, out var value)) return false;
            _through = value;
            if (permissions is not { Count: > 0 }) return true;
        }
        // Revisit unfinished messages as the engine updates each response in place.
        var open = _open.Values.Where(id => id <= _through.Value).ToList();
        // On restart only recover an outstanding prompt for a still-running tool. Never replay history.
        if (initialScan)
        {
            var sessions = string.Join(',', permissions!.Keys.Where(s => Valid(s, "ses_")).Select(s => $"'{s}'"));
            var last = query($"SELECT max(rowid) FROM message WHERE session_id IN ({sessions}) GROUP BY session_id");
            if (last is null) return false;
            open = [.. last.Select(row => row is [var id, ..] && long.TryParse(id, out long value) ? value : 0).Where(id => id > 0 && id <= _through.Value)];
        }
        var rows = query(Query(_through.Value, open));
        if (rows is null) return false;
        foreach (var row in rows)
        {
            if (row is not [var index, var session, var turn, var finish, var error, var asking]
                || !long.TryParse(index, out long id)) continue;
            if (session is null || turn is null || !Valid(session, "ses_") || !Valid(turn, "msg_"))
            {
                _through = Math.Max(_through.Value, id);
                continue;
            }
            if (_nested.Contains(turn) || !_open.ContainsKey(turn) && _waiting.Any(pair => pair.Key != turn && pair.Value == (session, true)))
            {
                if (_nested.Count >= 64) _nested.Clear();
                _nested.Add(turn);
                _through = Math.Max(_through.Value, id);
                continue;
            }
            bool approval = long.TryParse(asking, out long started) && started > 1 &&
                permissions?.TryGetValue(session, out long requested) == true && requested >= started;
            bool recover = initialScan && id <= _through;
            if (recover && (!approval || error is not null || !string.IsNullOrEmpty(finish))) continue;
            if (!recover && id <= _through && (!_open.TryGetValue(turn, out var current) || id != current)) continue;
            if (recover || id > _through)
            {
                if (!recover) _through = id;
                if (_open.Count >= 64 && !_open.ContainsKey(turn) && _open.MinBy(pair => pair.Value).Key is var oldest)
                { _open.Remove(oldest); _waiting.Remove(oldest); }
                _open[turn] = id;
                if (_turns.Start(turn, session, DateTimeOffset.UtcNow) is { } start) post(start);
            }
            if (error is not null || finish is not (null or "" or "tool-calls" or "unknown"))
            {
                _open.Remove(turn);
                _waiting.Remove(turn);
                if (_turns.Finish(turn, error == "MessageAbortedError", error is not null || finish == "error") is { } end) post(end);
            }
            else
            {
                // Waiting on a tool: one still running (the actor tool while its sub-agent works, before the answer gets its finish;
                // session ses_ffe5d857de587ffenClc36Is0c of 2026-12-16), or an answer that ended on a tool call.
                if (_open.ContainsKey(turn)) _waiting[turn] = (session, finish == "tool-calls" || asking is not (null or "0"));
                var plan = approval ? _turns.Wait(turn, session, AgentSessionStates.Approval)
                    : asking == "1" ? _turns.Question(turn, session) : _turns.Resume(turn);
                if (plan is not null) post(plan);
            }
        }
        return rows.Count < 256;
    }

    private static bool Valid(string id, string prefix) => id.Length is > 4 and <= 128 && id.StartsWith(prefix, StringComparison.Ordinal)
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    // MiMo retains attention records for 24 hours, including requests that have been answered.
    // Match only outstanding permission IDs, never infer approval from a running shell alone.
    internal static Dictionary<string, long> Permissions(string root, Func<string, string, int, IReadOnlyList<string?[]>?> query,
        long now)
    {
        var result = new Dictionary<string, long>(StringComparer.Ordinal);
        try
        {
            var path = Path.Combine(root, "phone-attention", "claims.json");
            if (!File.Exists(path)) return result;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length is 0 or > 1048576) return result;
            using var doc = JsonDocument.Parse(file);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
            var candidates = new Dictionary<string, (string Session, long At)>(StringComparer.Ordinal);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.Get("engineId").Text() != "mimocode" || item.Get("kind").Text() != "permission-pending" ||
                    item.Get("engineSessionId").Text() is not { } session || !Valid(session, "ses_") ||
                    item.Get("pendingRequestId").Text() is not { } request || !Valid(request, "per_") ||
                    item.Get("expiresAt") is not { ValueKind: JsonValueKind.Number } expiry || !expiry.TryGetInt64(out var until) ||
                    until <= now || until > now + 86_400_000) continue;
                candidates[request] = (session, until - 86_400_000);
                if (candidates.Count > 256) return result;
            }
            if (candidates.Count == 0) return result;
            var ids = string.Join(',', candidates.Keys.Select(id => $"'{id}'"));
            var answered = query(Path.Combine(root, "db", "reply-claim.db"),
                $"SELECT request_id FROM reply_claim WHERE kind='permission' AND request_id IN ({ids})", 120);
            if (answered is null) return result;
            foreach (var row in answered)
                if (row is [string request]) candidates.Remove(request);
            foreach (var (session, at) in candidates.Values)
                result[session] = Math.Max(result.GetValueOrDefault(session), at);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return result;
    }

    public static async Task RunAsync(DesktopAgentLog tool, Func<string, string, int, IReadOnlyList<string?[]>?> query,
        Action<AgentHookPlan> post, CancellationToken stop)
    {
        string file = Path.Combine(tool.DirectoryPath, tool.Pattern);
        static (long, long) Stamp(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : default;
        }
        var reader = new MiMoDesktopTurns(tool);
        // MiMo's data folder (tool.Locate: the running app's, which a shortcut can move), looked up again every 15 seconds.
        string Root() => tool.Locate?.Invoke() ?? Path.Combine(AgentPaths.Current().Roaming, "Xiaomi MiMo");
        string root = Root();
        long located = Environment.TickCount64;
        // The attention file (up to 1 MB) is parsed again only when it changed or last named an approval still waiting, whose
        // answer or expiry is then looked for; otherwise its last empty result stands.
        string claims = Path.Combine(root, "phone-attention", "claims.json");
        (long, long) claimsSeen = default;
        bool claimsEmpty = false;
        IReadOnlyDictionary<string, long> Claims()
        {
            if (Environment.TickCount64 - located >= 15000)
            {
                located = Environment.TickCount64;
                if (Root() is var now && !string.Equals(now, root, StringComparison.OrdinalIgnoreCase))
                    (root, claims, claimsSeen, claimsEmpty) = (now, Path.Combine(now, "phone-attention", "claims.json"), default, false);
            }
            var stamp = Stamp(claims);
            if (claimsEmpty && stamp == claimsSeen) return new Dictionary<string, long>();
            var found = Permissions(root, query, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            (claimsSeen, claimsEmpty) = (stamp, found.Count == 0);
            return found;
        }
        int unchanged = 0;
        ((long, long) Db, (long, long) Wal) last = default;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var now = (Stamp(file), Stamp(file + "-wal"));
                // Reused WAL pages can change without a new file length or write timestamp.
                if (now.Item1 != default && (now != last || ++unchanged >= (reader._open.Count > 0 ? 2 : 10))
                    && reader.Scan(sql => query(file, sql, 120), post, Claims()))
                {
                    last = now;
                    unchanged = 0;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            await Task.Delay(1000, stop).ConfigureAwait(false);
        }
    }
}
