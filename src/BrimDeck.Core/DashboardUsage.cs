namespace BrimDeck.Core;

// Keep the two original snapshots separate: quota failures must not replace valid usage data.
public sealed record DashboardColumn(AppEntry Entry, ProviderSnapshot Quota, ProviderSnapshot Usage)
{
    public bool ShowUsage { get; init; } = true;
}

public static class DashboardUsage
{
    public static IReadOnlyList<DashboardColumn> Columns(DeckSettings settings, IReadOnlyList<ProviderSnapshot> snapshots)
    {
        var columns = new List<DashboardColumn>();
        foreach (var entry in settings.EnabledApps)
        {
            var quota = Quota(entry, snapshots);
            var usage = Find(snapshots, entry.UsageSource);
            if (quota.AccountQuotas.Count == 0) columns.Add(new(entry, quota, usage));
            foreach (var account in quota.AccountQuotas)
            {
                // Each identity has its own page and animation state. Never add these display
                // rows to settings or to the list of sources used for token statistics.
                var row = entry.Copy();
                var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{entry.InstanceId:N}/{account.AccountKey}"));
                row.InstanceId = new Guid(hash.AsSpan(0, 16));
                row.DisplayName = account.AccountTitle + " · " + entry.Name;
                columns.Add(new(row, account, usage) { ShowUsage = account == quota.AccountQuotas[0] });
            }
        }
        return columns;
    }

    // Reusing an application on several dashboard columns does not multiply its model totals.
    public static IReadOnlyList<ProviderSnapshot> Statistics(DeckSettings settings, IReadOnlyList<ProviderSnapshot> snapshots)
        => settings.StatisticsProviders.Select(id => Find(snapshots, id)).ToList();

    // The local Claude snapshot serves only the rows that chose it; statistics and online rows use the main snapshot.
    private static ProviderSnapshot Find(IReadOnlyList<ProviderSnapshot> snapshots, ProviderId id)
        => snapshots.FirstOrDefault(snapshot => snapshot.Id == id && snapshot.UsageAvailable && !snapshot.Configurations.Contains(ProviderCatalog.LocalQuota))
            ?? snapshots.FirstOrDefault(snapshot => snapshot.Id == id && !snapshot.Configurations.Contains(ProviderCatalog.LocalQuota)) ?? new ProviderSnapshot(id);

    public static ProviderSnapshot Quota(AppEntry entry, IReadOnlyList<ProviderSnapshot> snapshots) => WithBalanceTarget(entry, Find(entry, snapshots));

    // The row's target balance becomes the total of its account balance, and each other target (AppEntry.QuotaTargets) the total
    // of its balance or amount spent, so the rings, the panel and the level notices read them as used shares. Several rows can
    // share one snapshot, so the snapshot itself is left unchanged.
    private static ProviderSnapshot WithBalanceTarget(AppEntry entry, ProviderSnapshot snapshot)
    {
        decimal? account = entry.BalanceTarget is { } balance && ProviderCatalog.HasAccountBalance(entry.QuotaSource) ? balance : null;
        var targets = entry.QuotaTargets ?? [];
        decimal? Target(UsageMetric metric) => ProviderCatalog.IsAccountBalance(metric) ? account
            : QuotaRing.TakesTarget(metric) && targets.TryGetValue(metric.Id, out var target) ? target : null;
        if (!snapshot.Metrics.Any(metric => Target(metric) is not null)) return snapshot;
        var copy = snapshot.Copy();
        copy.Metrics = [.. snapshot.Metrics.Select(metric => Target(metric) is { } target ? metric with { Total = target, TotalIsTarget = true } : metric)];
        return copy;
    }

    private static ProviderSnapshot Find(AppEntry entry, IReadOnlyList<ProviderSnapshot> snapshots)
        => ProviderCatalog.ReadsLocalQuota(entry)
            ? snapshots.FirstOrDefault(snapshot => snapshot.Id == entry.QuotaSource && snapshot.Configurations.Contains(ProviderCatalog.LocalQuota)) ?? new ProviderSnapshot(entry.QuotaSource)
            : ProviderCatalog.IsBuiltIn(entry.QuotaSource) && ProviderCatalog.HasLogin(entry.QuotaSource)
                ? snapshots.FirstOrDefault(snapshot => snapshot.Id == entry.QuotaSource && snapshot.LoginKey == entry.LoginKey) ?? new ProviderSnapshot(entry.QuotaSource)
            : ProviderCatalog.IsBuiltIn(entry.QuotaSource) ? Find(snapshots, entry.QuotaSource)
            : snapshots.FirstOrDefault(snapshot => snapshot.Id == entry.QuotaSource && snapshot.Configurations.Contains(entry.ConfigurationKey))
                ?? new ProviderSnapshot(entry.QuotaSource);
}
