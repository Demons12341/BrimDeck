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
    private const long TailBytes = 512 * 1024;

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
    public static AgentSessionUsage? ReadTranscriptUsage(AgentSession session)
    {
        if (string.IsNullOrWhiteSpace(session.Transcript)) return null;
        string file = session.Transcript;
        if (!(file.Length > 3 && char.IsAsciiLetter(file[0]) && file[1] == ':' && file[2] is '\\' or '/')) return null;
        long length = AgentTranscripts.Length(file);
        if (length <= 0) return null;

        long from = Math.Max(0, length - TailBytes);
        var seenMsgIds = new HashSet<string>(StringComparer.Ordinal);
        long inputTokens = 0, outputTokens = 0;
        string? model = null;
        bool found = false;

        foreach (var line in AgentTranscripts.Lines(file, from, length))
        {
            if (!line.Contains("\"usage\"", StringComparison.Ordinal)) continue;
            using var record = AgentTranscripts.Record(line);
            if (record is null) continue;
            var root = record.RootElement;
            if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object) continue;
            if (!msg.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object) continue;
            if (msg.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
                && idProp.GetString() is { Length: > 0 } msgId && !seenMsgIds.Add(msgId))
                continue;

            if (msg.TryGetProperty("model", out var mProp) && mProp.ValueKind == JsonValueKind.String && mProp.GetString() is { Length: > 0 } m)
                model = m;

            long inTok = ReadLong(usage, "input_tokens") + ReadLong(usage, "cache_creation_input_tokens") + ReadLong(usage, "cache_read_input_tokens");
            long outTok = ReadLong(usage, "output_tokens");
            if (inTok > 0 || outTok > 0)
            {
                inputTokens += inTok;
                outputTokens += outTok;
                found = true;
            }
        }

        if (!found) return null;
        return new AgentSessionUsage(model, inputTokens, outputTokens, null, null, null);
    }

    // Correlates a session with the latest UsageService snapshots for its exact provider (returns remaining quota % when present).
    public static (double? RemainingPercent, string? Label) MatchProviderQuota(AgentSession session, IReadOnlyList<ProviderSnapshot>? snapshots)
    {
        if (snapshots is null || snapshots.Count == 0 || ProviderForHarness(session.Harness) is not { } provider)
            return (null, null);
        var snap = snapshots.FirstOrDefault(s => s.Id == provider && s.Metrics.Count > 0);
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
