namespace BrimDeck.Core;

// Calendar dates are local to the user. The last date includes the whole day;
// comparing local dates also handles changes in UTC offset across the range.
public sealed record UsageDateRange
{
    public DateTime Start { get; }
    public DateTime End { get; }
    public UsageDateRange(DateTime start, DateTime end)
    {
        if (start.Date > end.Date) throw new ArgumentException(Loc.T("开始日期不能晚于结束日期。", "The start date cannot be later than the end date."));
        Start = start.Date; End = end.Date;
    }
    public bool Contains(DateTimeOffset time) => time.Wall().Date >= Start && time.Wall().Date <= End;
    public static UsageDateRange Recent(int days, DateTime today)
    {
        if (days is not (1 or 7 or 30)) throw new ArgumentOutOfRangeException(nameof(days));
        return new(today.Date.AddDays(1 - days), today.Date);
    }
}

// Fast requests have a row of their own: they are priced at the fast price, which a row mixing them with standard requests could
// not be checked against.
public sealed record ModelUsageRow(ProviderId Provider, string Model, IReadOnlyList<TokenEntry> Entries, bool Fast = false)
{
    public string Name => Fast ? Model + " · Fast" : Model;
}
public sealed record ModelUsageResult(IReadOnlyList<ModelUsageRow> Rows, IReadOnlyList<TokenEntry> Entries, IReadOnlyList<ProviderId> IncompleteProviders);

public static class ModelUsage
{
    // A row's part of the filtered total. A part that is not nothing never reads 0%, and one that is not everything never reads 100%.
    public static string Share(long part, long total)
    {
        if (total <= 0) return "—";
        if (part <= 0) return "0%";
        if (part >= total) return "100%";
        double percent = part * 100d / total;
        return percent < 0.1 ? "<0.1%" : percent > 99.9 ? ">99.9%" : percent.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
    }

    public static ModelUsageResult Filter(IEnumerable<ProviderSnapshot> snapshots, IReadOnlySet<ProviderId> selected, UsageDateRange range)
    {
        var providers = snapshots.Where(s => selected.Contains(s.Id)).ToList();
        var rows = providers.SelectMany(s => s.Entries.Where(t => range.Contains(t.Time)).Select(t => (s.Id, Token: t)))
            .GroupBy(item => (item.Id, item.Token.Model, item.Token.Fast))
            .Select(group => new ModelUsageRow(group.Key.Id, group.Key.Model, group.Select(item => item.Token).ToArray(), group.Key.Fast))
            // A model's Fast row follows its standard row; the pair is placed by their sum.
            .GroupBy(row => (row.Provider, row.Model))
            .OrderByDescending(pair => pair.Sum(row => row.Entries.Sum(t => t.Total))).ThenBy(pair => pair.Key.Provider).ThenBy(pair => pair.Key.Model, StringComparer.Ordinal)
            .SelectMany(pair => pair.OrderBy(row => row.Fast))
            .ToArray();
        // Keep records from different applications, even if their message keys or model names coincide.
        return new(rows, rows.SelectMany(row => row.Entries).ToArray(), providers.Where(s => !s.UsageAvailable || !s.UsageComplete ||
            s.UsageStart is { } start && start.Date > range.Start).Select(s => s.Id).Distinct().ToArray());
    }
}
