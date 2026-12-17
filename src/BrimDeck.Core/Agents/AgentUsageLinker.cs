using System.Text.Json;
using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

// Reliable correlation between an AgentSession and its token/cost/model/provider-quota telemetry.
// Strictly follows Invariant #6: only populates session tokens/cost when the session's own transcript or native session
// record matches with certainty; leaves fields null rather than guessing when data is insufficient.
public sealed record AgentSessionUsage(
    string? Model,
    long? TokenInput,
    long? TokenOutput,
    double? CostUsd,
    double? QuotaRemainingPercent,
    string? QuotaLabel);

public static class AgentUsageLinker
{
    // Cap full-file transcript scan to guard memory/CPU on pathological logs; beyond this size,
    // return null rather than fabricating a partial tail subtotal as cumulative session usage.
    private const long MaxTranscriptBytes = 64L * 1024 * 1024;

    // Maps an AgentHarness ID to BrimDeck's UsageService ProviderId when a 1:1 provider quota correspondence exists.
    public static ProviderId? ProviderForHarness(string? harness) => (harness ?? "").Trim().ToLowerInvariant() switch
    {
        "claude" => ProviderId.Claude,
        "codex" => ProviderId.Codex,
        "cursor" => ProviderId.Cursor,
        "antigravity" => ProviderId.Antigravity,
        "opencode" => ProviderId.OpenCode,
        "kimi" => ProviderId.Kimi,
        "codeagent" => ProviderId.CodeAgent,
        "qoder" => ProviderId.Qoder,
        "qoder-cn" => ProviderId.QoderCn,
        "workbuddy" => ProviderId.WorkBuddy,
        "workbuddy-ai" => ProviderId.WorkBuddyAi,
        "trae" => ProviderId.Trae,
        "trae-cn" => ProviderId.TraeCn,
        "zcode" => ProviderId.ZCode,
        "mimo" => ProviderId.MiMo,
        "commandcode" => ProviderId.CommandCode,
        "dsh" => ProviderId.Dsh,
        _ => null
    };

    // Extracts exact cumulative token/model telemetry from a Claude-format session transcript (JSONL) when local.
    // Scans the complete file (never a partial tail subtotal) and keeps the final usage record per message.id so
    // streamed updates (e.g., output_tokens 10 -> 40) report the final message total.
    public static AgentSessionUsage? ReadTranscriptUsage(AgentSession session)
    {
        if (string.IsNullOrWhiteSpace(session.Transcript)) return null;
        string file = session.Transcript;
        if (!(file.Length > 3 && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is '\\' or '/')) return null;

        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= 0 || stream.Length > MaxTranscriptBytes) return null;

            var byMsgId = new Dictionary<string, (long In, long Out)>(StringComparer.Ordinal);
            long anonInput = 0, anonOutput = 0;
            string? model = null;
            bool found = false;

            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                if (!line.Contains("\"usage\"", StringComparison.Ordinal)) continue;
                using var record = AgentTranscripts.Record(line);
                if (record is null) continue;
                var root = record.RootElement;
                if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) continue;
                if (!msg.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) continue;

                if (msg.TryGetProperty("model", out var mProp) && mProp.ValueKind == JsonValueKind.String && mProp.GetString() is { Length: > 0 } m)
                    model = m;

                long inTok = ReadLong(usage, "input_tokens") + ReadLong(usage, "cache_creation_input_tokens") + ReadLong(usage, "cache_read_input_tokens");
                long outTok = ReadLong(usage, "output_tokens");
                if (inTok <= 0 && outTok <= 0) continue;

                found = true;
                if (msg.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                    && idProp.GetString() is { Length: > 0 } msgId)
                {
                    byMsgId[msgId] = (inTok, outTok);
                }
                else
                {
                    anonInput += inTok;
                    anonOutput += outTok;
                }
            }

            if (!found) return null;
            long inputTokens = anonInput, outputTokens = anonOutput;
            foreach (var (i, o) in byMsgId.Values)
            {
                inputTokens += i;
                outputTokens += o;
            }
            return new AgentSessionUsage(model, inputTokens, outputTokens, null, null, null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Correlates a session with the latest UsageService snapshots using the same source selection rules as DashboardUsage:
    // uses the configured dashboard entry's quota source when settings are provided, and otherwise excludes LocalQuota
    // snapshots so online rows never silently fall back to local snapshots.
    public static (double? RemainingPercent, string? Label) MatchProviderQuota(
        AgentSession session, IReadOnlyList<ProviderSnapshot>? snapshots, DeckSettings? settings = null)
    {
        if (snapshots is null || snapshots.Count == 0 || ProviderForHarness(session.Harness) is not { } provider)
            return (null, null);

        ProviderSnapshot? snap;
        var entry = settings?.EnabledApps.FirstOrDefault(e => e.QuotaSource == provider);
        if (entry is not null)
        {
            var matched = DashboardUsage.Quota(entry, snapshots);
            snap = matched.Metrics.Count > 0 ? matched : null;
        }
        else
        {
            snap = snapshots.FirstOrDefault(s => s.Id == provider && !s.Configurations.Contains(ProviderCatalog.LocalQuota) && s.Metrics.Count > 0);
        }
        if (snap is null) return (null, null);
        var metric = snap.Metrics.FirstOrDefault(m => m.UsedPercent is >= 0 and <= 100);
        if (metric?.UsedPercent is not { } used) return (null, null);
        return (Math.Clamp(100 - used, 0, 100), metric.Label);
    }

    public static string FormatTokens(long? input, long? output)
    {
        long total = (input ?? 0) + (output ?? 0);
        if (total <= 0) return "";
        if (total >= 1_000_000) return $"{total / 1_000_000.0:0.0}M tok";
        if (total >= 1_000) return $"{total / 1_000.0:0.0}k tok";
        return $"{total} tok";
    }

    private static long ReadLong(JsonElement obj, string key)
        => obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt64(out long n) && n > 0 ? n : 0;
}

// Monotonic per-session read-token gate for async usage enrichment: tokens never reset or reuse after
// Forget/Clear, so a suspended pre-Forget read can never overwrite a recreated session sharing the same key.
public sealed class AgentUsageGate
{
    private long _nextToken;
    private readonly Dictionary<string, long> _active = new(StringComparer.Ordinal);

    public long Begin(string sessionKey)
    {
        long token = ++_nextToken;
        _active[sessionKey] = token;
        return token;
    }

    public bool TryAccept(string sessionKey, long token)
        => token > 0 && _active.TryGetValue(sessionKey, out long current) && current == token;

    public void Invalidate(string sessionKey) => _active.Remove(sessionKey);

    public void Prune(Func<string, bool> exists)
    {
        foreach (var key in _active.Keys.Where(k => !exists(k)).ToList())
            _active.Remove(key);
    }

    public void Clear() => _active.Clear();
}
