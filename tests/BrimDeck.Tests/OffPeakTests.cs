using BrimDeck.Core;

internal static class OffPeakTests
{
    public static void Run(string root, Action<string, bool> check)
    {
        check("OffPeakPeriod formats HH:mm", OffPeakPeriod.Format(65) == "01:05" && OffPeakPeriod.Format(23 * 60 + 59) == "23:59");

        var day = new DateTime(2026, 10, 27); // a Tuesday
        var morning = new OffPeakPeriod { Start = 30, End = 8 * 60 + 30 };
        var night = new OffPeakPeriod { Start = 22 * 60, End = 6 * 60 };
        check("OffPeakPeriod handles half-open ranges, midnight wrap, and whole-day equal bounds",
            morning.Contains(day.AddMinutes(30)) && !morning.Contains(day.AddMinutes(8 * 60 + 30)) && !morning.Contains(day.AddMinutes(29))
            && night.Contains(day.AddHours(23)) && night.Contains(day.AddHours(2)) && !night.Contains(day.AddHours(6))
            && new OffPeakPeriod { Start = 720, End = 720 }.Contains(day.AddHours(1)));

        // Days are counted from Monday; a period past midnight belongs to the day it starts on.
        var weekdays = new OffPeakPeriod { Start = 18 * 60, End = 9 * 60, Days = 0b001_1111 };
        var weekend = new OffPeakPeriod { Start = 0, End = 0, Days = 0b110_0000 };
        var saturday = new DateTime(2026, 10, 31);
        check("OffPeakPeriod applies only on its days, past midnight on the day after its start",
            OffPeakWeek.DayOf(day) == 1 && OffPeakWeek.DayOf(saturday) == 5 && OffPeakWeek.DayOf(saturday.AddDays(1)) == 6
            && weekdays.Contains(day.AddHours(20)) && weekdays.Contains(day.AddHours(3)) && !weekdays.Contains(day.AddHours(12))
            && weekdays.Contains(saturday.AddHours(3)) && !weekdays.Contains(saturday.AddHours(20)) && !weekdays.Contains(saturday.AddDays(2).AddHours(3))
            && weekend.Contains(saturday.AddHours(12)) && weekend.Contains(saturday.AddDays(1).AddHours(23)) && !weekend.Contains(day.AddHours(12)));

        var entry = new AppEntry { QuotaSource = ProviderId.Codex, OffPeak = [morning, night] };
        var joined = new AppEntry { QuotaSource = ProviderId.Codex, OffPeak = [new OffPeakPeriod { Start = 0, End = 120 }, new OffPeakPeriod { Start = 60, End = 180 }] };
        check("IsOffPeak and NextOffPeakChange merge adjacent/overlapping periods and return null for empty or whole-day",
            entry.IsOffPeak(day.AddHours(3)) && !entry.IsOffPeak(day.AddHours(12))
            && entry.NextOffPeakChange(day.AddHours(3)) == day.AddMinutes(8 * 60 + 30)
            && entry.NextOffPeakChange(day.AddHours(12)) == day.AddHours(22)
            && entry.NextOffPeakChange(day.AddHours(23)) == day.AddDays(1).AddMinutes(8 * 60 + 30)
            && joined.NextOffPeakChange(day.AddMinutes(30)) == day.AddHours(3)
            && new AppEntry().NextOffPeakChange(day) is null
            && new AppEntry { OffPeak = [new OffPeakPeriod { Start = 720, End = 720 }] }.NextOffPeakChange(day) is null);

        // DeepSeek's hours: peak 9:00–12:00 and 14:00–18:00 on weekdays, the rest and the whole weekend off-peak.
        var deepSeek = new AppEntry { OffPeak = [
            new OffPeakPeriod { Start = 0, End = 9 * 60, Days = 0b001_1111 }, new OffPeakPeriod { Start = 12 * 60, End = 14 * 60, Days = 0b001_1111 },
            new OffPeakPeriod { Start = 18 * 60, End = 0, Days = 0b001_1111 }, new OffPeakPeriod { Start = 0, End = 0, Days = 0b110_0000 }] };
        var friday = new DateTime(2026, 10, 30);
        check("NextOffPeakChange follows the days: Friday evening runs into the weekend, Sunday night ends at Monday 9:00",
            deepSeek.IsOffPeak(friday.AddHours(20)) && !deepSeek.IsOffPeak(friday.AddHours(10))
            && deepSeek.NextOffPeakChange(friday.AddHours(20)) == friday.AddDays(3).AddHours(9)
            && deepSeek.NextOffPeakChange(friday.AddHours(10)) == friday.AddHours(12)
            && deepSeek.NextOffPeakChange(saturday.AddHours(12)) == friday.AddDays(3).AddHours(9));

        // The settings' week: periods to minutes and back, days with the same runs sharing a period.
        var painted = OffPeakWeek.From(deepSeek.OffPeak);
        var back = painted.ToPeriods();
        check("OffPeakWeek reads periods and writes them back grouped by days",
            painted.IsOff(0, 0) && !painted.IsOff(0, 9 * 60) && painted.IsOff(4, 23 * 60 + 59) && painted.IsOff(5, 12 * 60)
            && back.Count == 4 && back.Take(3).All(period => period.Days == 0b001_1111) && back[2] is { Start: 18 * 60, End: 0 }
            && back[3] is { Start: 0, End: 0, Days: 0b110_0000 }
            && OffPeakWeek.From(back).ToPeriods().Select(period => (period.Start, period.End, period.Days)).SequenceEqual(back.Select(period => (period.Start, period.End, period.Days))));

        var nights = OffPeakWeek.From([night]);
        nights.Set(5, 6, 0, OffPeakWeek.Day, true);
        nights.Set(0, 0, 0, 6 * 60, false);
        check("OffPeakWeek paints days and half hours, and splits a night at midnight into its two days",
            !nights.IsOff(0, 60) && nights.IsOff(0, 22 * 60) && nights.IsOff(1, 60) && nights.AllOff(5, 0, OffPeakWeek.Day) && !nights.AllOff(0, 0, 60)
            && nights.Runs(1).SequenceEqual([(0, 6 * 60), (22 * 60, OffPeakWeek.Day)])
            && !OffPeakWeek.From([]).Any && OffPeakWeek.From([]).ToPeriods().Count == 0);

        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        bool chinese = painted.Describe().Replace("\u2060", "") == "工作日 00:00–09:00、12:00–14:00、18:00–24:00；周末全天"
            && OffPeakWeek.DaysText(0b000_1111) == "周一至周四" && OffPeakWeek.DaysText(0b010_0101) == "周一、周三、周六"
            && OffPeakWeek.From([morning]).Describe().Replace("\u2060", "") == "每天 00:30–08:30" && OffPeakWeek.From([]).Describe() == "";
        Loc.Use(Loc.English);
        bool english = painted.Describe().Replace("\u2060", "") == "Weekdays 00:00–09:00, 12:00–14:00, 18:00–24:00; Weekends all day" && OffPeakWeek.DaysText(0b000_1111) == "Mon–Thu";
        Loc.Use(language);
        check("OffPeakWeek describes its time by days", chinese && english);

        var copy = entry.Copy(); copy.OffPeak[0].Start = 0; copy.OffPeak.Add(new OffPeakPeriod());
        var levels = new AppEntry { QuotaSource = ProviderId.Codex, OffPeakWarningColor = "123abc", OffPeakCriticalColor = "nope" };
        levels.Normalize();
        check("Off-peak periods isolate Copy and normalize valid/invalid colors",
            entry.OffPeak.Count == 2 && entry.OffPeak[0].Start == 30 && levels.OffPeakWarningColor == "#123ABC" && levels.OffPeakCriticalColor == "");

        var store = new SettingsStore(Path.Combine(root, "off-peak"), "0.1.0");
        var settings = new DeckSettings();
        var first = settings.Apps[0];
        first.OffPeak = [new OffPeakPeriod { Start = 22 * 60, End = 6 * 60, Days = 0b010_1010 }]; first.OffPeakColor = "7fd1c4";
        store.Save(settings);
        var loaded = store.Load().Entry(first.InstanceId)!;
        var old = SettingsMigrations.Read("""{"AppVersion":"0.1.0","Apps":[{"QuotaSource":"Codex","OffPeak":null},{"QuotaSource":"Claude","OffPeak":[{"Start":-5,"End":5000},{"Start":0,"End":60,"Days":0},{"Start":0,"End":60,"Days":511}]}]}""", new Version(0, 1, 0), out _);
        check("Off-peak settings round-trip; files without days mean every day; empty days drop and stray bits clear",
            loaded.OffPeak.Count == 1 && loaded.OffPeak[0].Start == 22 * 60 && loaded.OffPeak[0].End == 6 * 60 && loaded.OffPeak[0].Days == 0b010_1010 && loaded.OffPeakColor == "#7FD1C4"
            && old.Apps[0].OffPeak.Count == 0 && old.Apps[1].OffPeak.Count == 2 && old.Apps[1].OffPeak[0].Start == 0 && old.Apps[1].OffPeak[0].End == OffPeakPeriod.Day - 1
            && old.Apps[1].OffPeak[0].Days == OffPeakPeriod.EveryDay && old.Apps[1].OffPeak[1].Days == OffPeakPeriod.EveryDay);
    }
}
