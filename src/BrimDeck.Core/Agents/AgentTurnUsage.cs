using BrimDeck.Protocol;

namespace BrimDeck.Core.Agents;

public static class AgentTurnUsage
{
    // A new prompt may arrive between the final response and the next poll. The previous
    // turn has its own id, so late records can still be applied to it. Cap the window at
    // its end: the normal settling allowance would also pick up the next turn's responses.
    public static AgentSpeed? CatchUp(IEnumerable<TimedResponse> timed, AgentTurn previous, DateTimeOffset? before,
        DateTimeOffset now, Pricing prices, string harness)
    {
        if (previous.EndedAt is not { } end || now - end >= TranscriptSpeed.TurnSettle
            || previous.SpeedSource is not (null or AgentSourceKinds.Transcript)) return null;
        var old = previous.Speed;
        var updated = Measure(timed.Where(r => r.End <= end), previous, before, now, prices, harness);
        if (updated is null || old is null) return updated;
        // A restarted reader may see only the tail of a long transcript.
        if (updated.Output < old.Output || updated.Responses < old.Responses) return null;
        return updated.Responses > old.Responses || updated.Output > old.Output
            || (updated.Timing?.Samples ?? 0) > (old.Timing?.Samples ?? 0)
            || old.Timing?.StreamMs is null && updated.Timing?.StreamMs is not null ? updated : null;
    }

    // Price the same requests as the speed counter, separately for tiers, model changes and off-peak prices.
    // Never present a partial sum as the price of the whole turn.
    public static AgentSpeed? Measure(IEnumerable<TimedResponse> timed, AgentTurn turn, DateTimeOffset? before,
        DateTimeOffset now, Pricing prices, string harness)
    {
        var rows = TranscriptSpeed.InTurn(timed, turn.StartedAt, turn.EndedAt, before, now).ToList();
        if (TranscriptSpeed.Of(rows) is not { } speed) return null;
        decimal? total = 0;
        foreach (var r in rows)
        {
            try { total += Estimate(r, prices, harness); }
            catch (OverflowException) { total = null; }
            if (total is null) break;
        }
        return speed with { CostUsd = total };
    }

    // Never apply per-request pricing tiers to the aggregate of multiple responses.
    public static decimal? ReportCost(NoticeTurnSpeed wire, DateTimeOffset now, Pricing prices, string harness)
    {
        if (wire.CostUsd is not null) return wire.CostUsd;
        if (wire.Responses != 1 || wire.Model is not { Length: > 0 } model || model.Contains(" / ", StringComparison.Ordinal)) return null;
        var end = wire.Request?.End ?? now;
        return Estimate(new TimedResponse(end, end, wire.Input ?? 0, wire.CacheWrite ?? 0, wire.CacheRead ?? 0, wire.Output)
            { Model = model, CacheWriteHour = wire.Request?.CacheWriteHour ?? 0, Fast = wire.Request?.Fast ?? false }, prices, harness);
    }

    private static decimal? Estimate(TimedResponse r, Pricing prices, string harness)
    {
        if (r.ReportedCostUsd is >= 0) return r.ReportedCostUsd;
        if (r.Model?.Trim() is not { Length: > 0 } model) return null;
        // Codex includes cache writes in input, and also reports them separately.
        long input = harness == "codex" ? Math.Max(0, r.Input - r.CacheWrite) : r.Input;
        return prices.Estimate(new TokenEntry("", r.End, model, input, r.CacheRead, r.CacheWrite - r.CacheWriteHour,
            r.CacheWriteHour, r.Output) { Fast = r.Fast });
    }
}
