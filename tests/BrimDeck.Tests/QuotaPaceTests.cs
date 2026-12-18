using System.Text.Json;
using BrimDeck.Core;

// Even-pace line position and tooltip formatting for quotas with a known period.
internal static class QuotaPaceTests
{
    private const string HoursJson = """
        {"busy_period":{"coefficient":"3x","weekday_coeff":[{"min":10,"max":12,"value":3}],"weekend_coeff":[]},
         "normal_period":{"coefficient":"1x","weekday_coeff":[],"weekend_coeff":[]},
         "idle_period":{"coefficient":"0.2x","weekday_coeff":[{"min":0,"max":10,"value":0.2},{"min":12,"max":24,"value":0.2}],"weekend_coeff":[]}}
        """;

    internal static void Run(Action<string, bool> check)
    {
        static bool Near(double? actual, double expected, double tolerance = 1e-9) =>
            actual is { } value && Math.Abs(value - expected) <= tolerance;

        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.FromHours(8));

        // Typical 5-hour and weekly quotas.
        var fiveHour = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 14, Window = 300, ResetAt = now.AddMinutes(180) };
        var weekly = new UsageMetric(MetricKind.Percent, "每周额度") { Percent = 49, Window = 10080, ResetAt = now.AddMinutes(4233.6) };
        check("Quota pace: computes elapsed share for 5-hour and weekly quotas",
            Near(fiveHour.Pace(now), 0.4) && Near(weekly.Pace(now), 0.58));

        // Near the start and end of a period, including the exact start boundary.
        var atStart = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 0, Window = 300, ResetAt = now.AddMinutes(300) };
        var justStarted = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 0, Window = 300, ResetAt = now.AddMinutes(299) };
        var nearEnd = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 95, Window = 300, ResetAt = now.AddMinutes(1) };
        check("Quota pace: handles start and end of period near 0 and 1",
            Near(atStart.Pace(now), 0.0)
            && Near(justStarted.Pace(now), 1.0 / 300.0)
            && Near(nearEnd.Pace(now), 299.0 / 300.0));

        // Missing or invalid period inputs.
        var noReset = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 20, Window = 300 };
        var noWindow = new UsageMetric(MetricKind.Percent, "每月额度") { Percent = 20, ResetAt = now.AddDays(5) };
        var zeroWindow = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 20, Window = 0, ResetAt = now.AddHours(2) };
        var negativeWindow = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 20, Window = -60, ResetAt = now.AddHours(2) };
        var noPercent = new UsageMetric(MetricKind.Percent, "5 小时额度") { Window = 300, ResetAt = now.AddHours(2) };
        var nanPercent = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = double.NaN, Window = 300, ResetAt = now.AddHours(2) };
        check("Quota pace: returns null when reset, window or finite share is missing or non-positive",
            noReset.Pace(now) is null && noWindow.Pace(now) is null && zeroWindow.Pace(now) is null
            && negativeWindow.Pace(now) is null && noPercent.Pace(now) is null && nanPercent.Pace(now) is null);

        // Stale readings (reset passed or due now) and readings before the period starts.
        var passed = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 80, Window = 300, ResetAt = now.AddMinutes(-1) };
        var dueNow = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 80, Window = 300, ResetAt = now };
        var beforeStart = new UsageMetric(MetricKind.Percent, "5 小时额度") { Percent = 0, Window = 300, ResetAt = now.AddMinutes(301) };
        check("Quota pace: returns null when reset has passed or period has not started",
            passed.Pace(now) is null && dueNow.Pace(now) is null && beforeStart.Pace(now) is null);

        // Balances and spending with a total and a known period have a pace; text items and busy/idle hour-restricted quotas do not.
        var balance = new UsageMetric(MetricKind.Balance, "账户余额") { Amount = 40m, Total = 100m, Window = 1440, ResetAt = now.AddHours(6) };
        var spend = new UsageMetric(MetricKind.Spend, "今日扣费") { Amount = 4m, Total = 10m, Window = 1440, ResetAt = now.AddHours(6) };
        var text = new UsageMetric(MetricKind.Text, "Custom") { Percent = 40, Window = 300, ResetAt = now.AddHours(2) };
        var hours = CreditHours.Parse(JsonDocument.Parse(HoursJson).RootElement)!;
        var timed = new UsageMetric(MetricKind.Percent, "忙时每日额度") { Percent = 20, Window = 1440, ResetAt = now.AddHours(6), Hours = hours, Period = CreditPeriod.Busy };
        var openBalance = new UsageMetric(MetricKind.Balance, "账户余额") { Amount = 40m, Window = 1440, ResetAt = now.AddHours(6) };
        check("Quota pace: covers balances and spending with a total, skips text, totalless balances and hour-restricted quotas",
            Near(balance.Pace(now), 0.75) && Near(spend.Pace(now), 0.75) && openBalance.Pace(now) is null && text.Pace(now) is null && timed.Pace(now) is null);

        // Count quotas with Used and Total have a pace; incomplete count quotas do not.
        var count = new UsageMetric(MetricKind.Count, "套餐积分") { Used = 1200m, Total = 3000m, Window = 1440, ResetAt = now.AddHours(6) };
        var countMissingUsed = new UsageMetric(MetricKind.Count, "套餐积分") { Total = 3000m, Window = 1440, ResetAt = now.AddHours(6) };
        var countZeroTotal = new UsageMetric(MetricKind.Count, "套餐积分") { Used = 10m, Total = 0m, Window = 1440, ResetAt = now.AddHours(6) };
        check("Quota pace: supports count quotas with positive total and used amount",
            Near(count.Pace(now), 0.75) && countMissingUsed.Pace(now) is null && countZeroTotal.Pace(now) is null);

        // Explicit Start overrides Window (including rejecting Start >= ResetAt even if Window is set).
        var febReset = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var startOverWindow = new UsageMetric(MetricKind.Percent, "每月额度")
        {
            Percent = 50, Window = 43200, Start = febReset.AddMonths(-1), ResetAt = febReset
        };
        var midFeb = new DateTimeOffset(2026, 2, 15, 0, 0, 0, TimeSpan.Zero); // 14 of 28 days = 0.5 (not 14/30)
        var equalStart = new UsageMetric(MetricKind.Percent, "每月额度") { Percent = 20, Window = 43200, Start = febReset, ResetAt = febReset };
        var afterResetStart = new UsageMetric(MetricKind.Percent, "每月额度") { Percent = 20, Window = 43200, Start = febReset.AddHours(1), ResetAt = febReset };
        var beforeExplicitStart = new UsageMetric(MetricKind.Percent, "每月额度") { Percent = 0, Start = midFeb.AddDays(1), ResetAt = febReset };
        check("Quota pace: prefers Start over Window and returns null when Start >= ResetAt or before Start",
            Near(startOverWindow.Pace(midFeb), 0.5)
            && equalStart.Pace(midFeb) is null && afterResetStart.Pace(midFeb) is null && beforeExplicitStart.Pace(midFeb) is null);

        // Cross-month AddMonths(-1) periods: 31-day, 28-day, leap 29-day, and Quota -> UsageMetric.FromQuota propagation.
        var mar31Reset = new DateTimeOffset(2026, 3, 31, 0, 0, 0, TimeSpan.Zero);
        var mar31Start = mar31Reset.AddMonths(-1); // 2026-02-28T00:00:00Z (31 days)
        var mar31Metric = UsageMetric.FromQuota(new Quota("每月额度", 40, mar31Reset, null, mar31Start));
        var mar1Reset = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var mar1Start = mar1Reset.AddMonths(-1); // 2026-02-01T00:00:00Z (28 days)
        var mar1Metric = UsageMetric.FromQuota(new Quota("每月额度", 40, mar1Reset, null, mar1Start));
        var leapMar1Reset = new DateTimeOffset(2028, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var leapMar1Start = leapMar1Reset.AddMonths(-1); // 2028-02-01T00:00:00Z (29 days)
        var leapMar1Metric = UsageMetric.FromQuota(new Quota("每月额度", 40, leapMar1Reset, null, leapMar1Start));
        check("Quota pace: handles cross-month periods (Mar 31, Mar 1, leap year) and carries Start through FromQuota",
            mar31Start == new DateTimeOffset(2026, 2, 28, 0, 0, 0, TimeSpan.Zero)
            && mar31Metric.Start == mar31Start && Near(mar31Metric.Pace(new DateTimeOffset(2026, 3, 15, 12, 0, 0, TimeSpan.Zero)), 15.5 / 31.0)
            && mar1Start == new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)
            && mar1Metric.Start == mar1Start && Near(mar1Metric.Pace(new DateTimeOffset(2026, 2, 8, 0, 0, 0, TimeSpan.Zero)), 7.0 / 28.0)
            && leapMar1Start == new DateTimeOffset(2028, 2, 1, 0, 0, 0, TimeSpan.Zero)
            && Near(leapMar1Metric.Pace(new DateTimeOffset(2028, 2, 15, 12, 0, 0, TimeSpan.Zero)), 14.5 / 29.0));

        // Tooltip row formatting: same-day clock vs cross-day date, used vs remaining, Chinese and English.
        var todayLocal = new DateTime(2026, 12, 18, 12, 0, 0);
        var sameDayReset = new DateTime(2026, 12, 18, 15, 51, 0);
        var laterDayReset = new DateTime(2026, 12, 21, 20, 0, 0);
        string savedLang = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            var zhUsedCrossDay = UsageMetric.PaceRows(49, 0.58, laterDayReset, todayLocal, "2 天 23 时后", left: false);
            var zhLeftSameDay = UsageMetric.PaceRows(49, 0.58, sameDayReset, todayLocal, "3 时 51 分后", left: true);
            var zhNoCountdown = UsageMetric.PaceRows(14.5, 0.23, sameDayReset, todayLocal, "", left: false);
            check("Quota pace tooltip (zh-CN): formats same-day clock, cross-day date, used and remaining",
                zhUsedCrossDay.SequenceEqual([("已用", "49%"), ("重置时间", "12-21 20:00 · 2 天 23 时后"), ("匀速进度", "此时应已用 58%")])
                && zhLeftSameDay.SequenceEqual([("剩余", "51%"), ("重置时间", "15:51 · 3 时 51 分后"), ("匀速进度", "此时应剩余 42%")])
                && zhNoCountdown.SequenceEqual([("已用", "14.5%"), ("重置时间", "15:51"), ("匀速进度", "此时应已用 23%")]));

            Loc.Use(Loc.English);
            var enUsedCrossDay = UsageMetric.PaceRows(49, 0.58, laterDayReset, todayLocal, "in 2d 23h", left: false);
            var enLeftSameDay = UsageMetric.PaceRows(49, 0.58, sameDayReset, todayLocal, "in 3h 51m", left: true);
            check("Quota pace tooltip (en-US): formats same-day clock, cross-day date, used and remaining",
                enUsedCrossDay.SequenceEqual([("Used", "49%"), ("Resets", "12-21 20:00 · in 2d 23h"), ("Even pace", "58% used by now")])
                && enLeftSameDay.SequenceEqual([("Left", "51%"), ("Resets", "15:51 · in 3h 51m"), ("Even pace", "42% left by now")]));
        }
        finally { Loc.Use(savedLang); }
    }
}
