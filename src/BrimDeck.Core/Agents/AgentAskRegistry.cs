using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

public enum AgentAskKind { Approval, Question }

public enum AgentAskStatus
{
    Pending,
    Answered,
    HandedBack,
    NativeHandled,
    Dismissed,
    Expired,
    Superseded,
    Disconnected
}

// One pending or settled interactive request bound to a single (SessionKey, RequestId) pair.
public sealed record AgentPendingAsk(
    string RequestId,
    string SessionKey,
    string ReplaceKey,
    string Harness,
    string SessionId,
    AgentAskKind Kind,
    string Title,
    string Summary,
    string? ToolName,
    string? CallStamp,
    bool Holds,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt)
{
    public AgentAskStatus Status { get; init; } = AgentAskStatus.Pending;
    public string? ActionKey { get; init; }
    public DateTimeOffset? ResolvedAt { get; init; }
    public bool IsPending => Status == AgentAskStatus.Pending;
}

// Concurrent multi-request registry enforcing atomic single-winner settlement per approval/question request.
// Multiple parallel tool approvals or subagent requests within the same session coexist without overwriting each other.
public sealed class AgentAskRegistry
{
    private const int MaxSettledHistory = 128;
    public const int MaxPendingAsks = 128;
    private readonly object _gate = new();
    // Keyed by (SessionKey, ReplaceKey) so Windows, WSL distros and SSH hosts sharing a ReplaceKey never collide.
    private readonly Dictionary<string, AgentPendingAsk> _entries = new(StringComparer.Ordinal);
    private readonly Queue<string> _settledOrder = new();

    private static string CompositeKey(string sessionKey, string replaceKey) => sessionKey + "\u0002" + replaceKey;

    // An ask still open in the tool: waiting for an answer here, or handed back to the tool ("在 … 中处理"), which then asks in its
    // own window until the call's end (or the session's leaving the wait) closes it.
    private static bool Open(AgentPendingAsk ask) => ask.IsPending || ask.Status == AgentAskStatus.HandedBack;

    public AgentPendingAsk Register(
        string sessionKey,
        string replaceKey,
        string harness,
        string sessionId,
        string requestId,
        AgentAskKind kind,
        string title,
        string summary,
        string? toolName,
        string? callStamp,
        bool holds,
        DateTimeOffset now,
        TimeSpan timeout)
    {
        string reqId = string.IsNullOrWhiteSpace(requestId) ? Guid.NewGuid().ToString("N")[..12] : requestId.Trim();
        var ask = new AgentPendingAsk(reqId, sessionKey, replaceKey, harness, sessionId, kind, title, summary, toolName, callStamp, holds, now, now + timeout);
        string entryKey = CompositeKey(sessionKey, replaceKey);
        lock (_gate)
        {
            if (_entries.TryGetValue(entryKey, out var existing) && existing.IsPending)
                _entries[entryKey] = existing with { Status = AgentAskStatus.Superseded, ResolvedAt = now };
            _entries[entryKey] = ask;
            EnforcePendingCapLocked(now);
            PruneSettledLocked();
            return ask;
        }
    }

    // Atomic single-winner transition out of Pending scoped by (SessionKey, ReplaceKey). Returns true only for the winning decision.
    public bool TrySettle(string sessionKey, string replaceKey, AgentAskStatus status, string? actionKey, DateTimeOffset now, out AgentPendingAsk? settled)
    {
        settled = null;
        if (status == AgentAskStatus.Pending) return false;
        string entryKey = CompositeKey(sessionKey, replaceKey);
        lock (_gate)
        {
            if (!_entries.TryGetValue(entryKey, out var ask) || !ask.IsPending) return false;
            settled = ask with { Status = status, ActionKey = actionKey, ResolvedAt = now };
            _entries[entryKey] = settled;
            _settledOrder.Enqueue(entryKey);
            PruneSettledLocked();
            return true;
        }
    }

    public bool TryHandBack(string sessionKey, string replaceKey, DateTimeOffset now, out AgentPendingAsk? handed)
        => TrySettle(sessionKey, replaceKey, AgentAskStatus.HandedBack, AgentHook.Terminal, now, out handed);

    public bool TrySettleByRequestId(string sessionKey, string? requestId, AgentAskStatus status, DateTimeOffset now, out AgentPendingAsk? settled)
    {
        settled = null;
        if (status == AgentAskStatus.Pending || string.IsNullOrWhiteSpace(requestId)) return false;
        string reqId = requestId.Trim();
        lock (_gate)
        {
            foreach (var (key, ask) in _entries.ToList())
            {
                if (!Open(ask)
                    || !string.Equals(ask.SessionKey, sessionKey, StringComparison.Ordinal)
                    || !string.Equals(ask.RequestId, reqId, StringComparison.Ordinal))
                    continue;
                settled = ask with { Status = status, ResolvedAt = now };
                _entries[key] = settled;
                _settledOrder.Enqueue(key);
                PruneSettledLocked();
                return true;
            }
            return false;
        }
    }

    public List<AgentPendingAsk> SettleByCall(string sessionKey, string? callStamp, AgentAskStatus status, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(callStamp)) return [];
        lock (_gate)
        {
            // Without RequestId, settle only when callStamp uniquely identifies one pending ask so identical concurrent calls never cross-close.
            List<(string Key, AgentPendingAsk Ask)> matches = [];
            foreach (var (key, ask) in _entries)
            {
                if (!Open(ask) || !string.Equals(ask.SessionKey, sessionKey, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(ask.CallStamp) && string.Equals(ask.CallStamp, callStamp, StringComparison.Ordinal))
                    matches.Add((key, ask));
            }
            if (matches.Count != 1) return [];
            var (matchKey, matchAsk) = matches[0];
            var updated = matchAsk with { Status = status, ResolvedAt = now };
            _entries[matchKey] = updated;
            _settledOrder.Enqueue(matchKey);
            PruneSettledLocked();
            return [updated];
        }
    }

    public List<AgentPendingAsk> CloseSession(string sessionKey, AgentAskStatus status, DateTimeOffset now)
        => SettleMatching(sessionKey, null, status, now);

    private List<AgentPendingAsk> SettleMatching(string sessionKey, string? callStamp, AgentAskStatus status, DateTimeOffset now)
    {
        var changed = new List<AgentPendingAsk>();
        lock (_gate)
        {
            foreach (var (key, ask) in _entries.ToList())
            {
                if (!Open(ask) || !string.Equals(ask.SessionKey, sessionKey, StringComparison.Ordinal)) continue;
                if (!string.IsNullOrEmpty(callStamp)
                    && (string.IsNullOrEmpty(ask.CallStamp) || !string.Equals(ask.CallStamp, callStamp, StringComparison.Ordinal)))
                    continue;
                var updated = ask with { Status = status, ResolvedAt = now };
                _entries[key] = updated;
                _settledOrder.Enqueue(key);
                changed.Add(updated);
            }
            PruneSettledLocked();
        }
        return changed;
    }

    public List<AgentPendingAsk> PruneExpired(DateTimeOffset now)
    {
        var expired = new List<AgentPendingAsk>();
        lock (_gate)
        {
            foreach (var (key, ask) in _entries.ToList())
            {
                if (!ask.IsPending || ask.ExpiresAt > now) continue;
                var updated = ask with { Status = AgentAskStatus.Expired, ResolvedAt = now };
                _entries[key] = updated;
                _settledOrder.Enqueue(key);
                expired.Add(updated);
            }
            PruneSettledLocked();
        }
        return expired;
    }

    public AgentPendingAsk? Find(string sessionKey, string replaceKey)
    {
        lock (_gate) return _entries.GetValueOrDefault(CompositeKey(sessionKey, replaceKey));
    }

    public IReadOnlyList<AgentPendingAsk> PendingFor(string sessionKey)
    {
        lock (_gate)
            return [.. _entries.Values.Where(a => a.IsPending && string.Equals(a.SessionKey, sessionKey, StringComparison.Ordinal)).OrderBy(a => a.CreatedAt)];
    }

    public IReadOnlyList<AgentPendingAsk> AllPending()
    {
        lock (_gate)
            return [.. _entries.Values.Where(a => a.IsPending).OrderBy(a => a.CreatedAt)];
    }

    // The session's asks handed back to the tool and not ended yet (Open).
    public int HandedBackCount(string sessionKey)
    {
        lock (_gate)
            return _entries.Values.Count(a => a.Status == AgentAskStatus.HandedBack && string.Equals(a.SessionKey, sessionKey, StringComparison.Ordinal));
    }

    public int PendingCount(string sessionKey)
    {
        lock (_gate)
            return _entries.Values.Count(a => a.IsPending && string.Equals(a.SessionKey, sessionKey, StringComparison.Ordinal));
    }

    public void Clear()
    {
        lock (_gate) { _entries.Clear(); _settledOrder.Clear(); }
    }

    private void EnforcePendingCapLocked(DateTimeOffset now)
    {
        var pending = _entries.Where(p => p.Value.IsPending).OrderBy(p => p.Value.CreatedAt).ToList();
        int excess = pending.Count - MaxPendingAsks;
        for (int i = 0; i < excess; i++)
        {
            var (key, old) = pending[i];
            _entries[key] = old with { Status = AgentAskStatus.Expired, ResolvedAt = now };
            _settledOrder.Enqueue(key);
        }
    }

    private void PruneSettledLocked()
    {
        while (_settledOrder.Count > MaxSettledHistory)
        {
            var old = _settledOrder.Dequeue();
            if (_entries.TryGetValue(old, out var ask) && !Open(ask)) _entries.Remove(old);
        }
    }
}
