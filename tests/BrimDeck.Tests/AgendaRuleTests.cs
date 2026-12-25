using System.Globalization;
using System.Text;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

// Repeat rules of other calendar applications (AgendaRule) and times changed alone there (AgendaChange): shown, reminded,
// deleted one at a time or from a day on, and written back.
static class AgendaRuleTests
{
    private static DateTime T(string text) => DateTime.ParseExact(text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    private static DateOnly D(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static readonly DateTime UtcNow = T("2026-12-09 02:30");
    private static readonly TimeZoneInfo China = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n"));

    public static void Run(Action<string, bool> check)
    {
        var language = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            Rules(check);
            Words(check);
            Files(check);
            Calendars(check);
            CalendarWords(check);
            CalendarFiles(check);
            CalendarEdges(check);
            OtherFiles(check);
            Zones(check);
            ZoneClocks(check);
            ZoneEdits(check);
            Kept(check);
            KeptFiles(check);
        }
        finally { Loc.Use(language); }
    }

    // The days of the times of a series from first that start on any day from first to last.
    private static List<DateOnly> Days(string rule, string first, string last)
    {
        var parsed = AgendaRule.Parse(rule)!.Value.Rule;
        var item = AgendaBook.Shape("r", "r", D(first).ToDateTime(new TimeOnly(9, 0)), D(first).ToDateTime(new TimeOnly(10, 0)), false, null, null, T("2026-12-01 00:00"), rule: parsed)!;
        return item.Occurrences(D(first), D(last)).Select(time => time.FirstDay).ToList();
    }

    private static void Rules(Action<string, bool> check)
    {
        check("Agenda rules: every other week on Monday and Wednesday, the second Tuesday, the last weekday, the last day, the second Sunday of March",
            Days("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE", "2026-12-07", "2026-12-31").SequenceEqual([D("2026-12-07"), D("2026-12-09"), D("2026-12-21"), D("2026-12-23")])
            && Days("FREQ=MONTHLY;BYDAY=2TU", "2026-12-08", "2027-02-28").SequenceEqual([D("2026-12-08"), D("2027-01-12"), D("2027-02-09")])
            && Days("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", "2026-12-31", "2027-02-28").SequenceEqual([D("2026-12-31"), D("2027-01-29"), D("2027-02-26")])
            && Days("FREQ=MONTHLY;BYMONTHDAY=-1", "2026-11-30", "2027-02-28").SequenceEqual([D("2026-11-30"), D("2026-12-31"), D("2027-01-31"), D("2027-02-28")])
            && Days("FREQ=YEARLY;BYMONTH=3;BYDAY=2SU", "2027-03-14", "2028-12-31").SequenceEqual([D("2027-03-14"), D("2028-03-12")])
            && Days("FREQ=DAILY;INTERVAL=3", "2026-12-01", "2026-12-10").SequenceEqual([D("2026-12-01"), D("2026-12-04"), D("2026-12-07"), D("2026-12-10")]));

        var counted = AgendaRule.Parse("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE;COUNT=3")!.Value;
        check("Agenda rules: COUNT gives the last day, parts the planner cannot follow are not read as a rule",
            counted.Count == 3 && counted.Rule.CountedUntil(D("2026-12-07"), 3) == D("2026-12-21") && counted.Rule.Text == "FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE"
            && AgendaRule.Parse("FREQ=YEARLY;BYWEEKNO=1") is null && AgendaRule.Parse("FREQ=HOURLY") is null && AgendaRule.Parse("FREQ=WEEKLY;BYDAY=2MO") is null
            && AgendaRule.Parse("FREQ=DAILY;COUNT=2;UNTIL=20261231") is null && AgendaRule.Parse("FREQ=DAILY;INTERVAL=0") is null);
    }

    private static string Says(string rule, string first) => AgendaText.Rule(AgendaRule.Parse(rule)!.Value.Rule, D(first));

    private static void Words(Action<string, bool> check)
    {
        bool chinese = Says("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE,FR", "2026-12-07") == "每两周的周一、三、五"
            && Says("FREQ=WEEKLY;BYDAY=WE,MO", "2026-12-07") == "每周一、三"
            && Says("FREQ=MONTHLY;BYDAY=2TU", "2026-12-08") == "每月第二个周二"
            && Says("FREQ=MONTHLY;BYDAY=-1FR", "2026-12-25") == "每月最后一个周五"
            && Says("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", "2026-12-31") == "每月最后一个工作日"
            && Says("FREQ=MONTHLY;BYMONTHDAY=1,15", "2026-12-01") == "每月 1、15 日"
            && Says("FREQ=MONTHLY;BYMONTHDAY=-1", "2026-11-30") == "每月最后一天"
            && Says("FREQ=MONTHLY;INTERVAL=3", "2026-12-08") == "每 3 个月的 8 日"
            && Says("FREQ=YEARLY;BYMONTH=3;BYDAY=2SU", "2027-03-14") == "每年 3月第二个周日"
            && Says("FREQ=DAILY;INTERVAL=2", "2026-12-08") == "每两天"
            && Says("FREQ=MONTHLY;BYMONTHDAY=1;BYSETPOS=1;BYDAY=MO", "2026-12-08") == "按自定义规则重复";
        Loc.Use(Loc.English);
        bool english = Says("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO,WE", "2026-12-07") == "Every 2 weeks on Mon, Wed"
            && Says("FREQ=MONTHLY;BYDAY=2TU", "2026-12-08") == "Monthly on the 2nd Tue"
            && Says("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", "2026-12-31") == "Monthly on the last weekday"
            && Says("FREQ=YEARLY;BYMONTH=3;BYDAY=2SU", "2027-03-14") == "Yearly on the 2nd Sun of Mar";
        Loc.Use(Loc.Chinese);
        check("Agenda rules: the row says how a rule of another application repeats", chinese && english);
    }

    // A monthly series on the second Tuesday, with 12 January deleted alone and 9 February moved to 10 February 14:00.
    private const string Monthly = """
        BEGIN:VCALENDAR
        VERSION:2.0
        PRODID:-//Other//Calendar//EN
        BEGIN:VEVENT
        UID:monthly@example.com
        DTSTART:20261208T100000
        DTEND:20261208T110000
        RRULE:FREQ=MONTHLY;BYDAY=2TU;COUNT=6
        EXDATE:20270112T100000
        SUMMARY:月度复盘
        BEGIN:VALARM
        ACTION:DISPLAY
        TRIGGER:-PT15M
        END:VALARM
        END:VEVENT
        BEGIN:VEVENT
        UID:monthly@example.com
        RECURRENCE-ID:20270209T100000
        DTSTART:20270210T140000
        DTEND:20270210T153000
        SUMMARY:月度复盘（改到周三）
        END:VEVENT
        BEGIN:VEVENT
        UID:monthly@example.com
        RECURRENCE-ID:20270309T100000
        STATUS:CANCELLED
        DTSTART:20270309T100000
        DTEND:20270309T110000
        END:VEVENT
        END:VCALENDAR
        """;

    private static void Files(Action<string, bool> check)
    {
        var bytes = Bytes(Monthly);
        var read = AgendaIcsItems.Read(bytes, China, "f")!.Event!;
        var times = read.Occurrences(D("2026-12-01"), D("2027-06-30")).ToList();
        // Six times by COUNT: 8 Dec, 12 Jan (deleted), 9 Feb (moved to the 10th), 9 Mar (cancelled), 13 Apr, 11 May.
        bool shown = read is { Repeat: AgendaRepeat.None, Rule.Text: "FREQ=MONTHLY;BYDAY=2TU" } && read.Until == D("2027-05-11")
            && times.Select(time => time.Start).SequenceEqual([T("2026-12-08 10:00"), T("2027-02-10 14:00"), T("2027-04-13 10:00"), T("2027-05-11 10:00")])
            && times[1] is { Title: "月度复盘（改到周三）", Remind: 15, Rule: not null } && times[1].End == T("2027-02-10 15:30")
            && read.Skipped.Order().SequenceEqual([D("2027-01-12"), D("2027-03-09")])
            && AgendaQuery.Counts(new AgendaData { Events = { read } }, D("2027-02-09"), D("2026-12-09")).Events == 0
            && AgendaQuery.Counts(new AgendaData { Events = { read } }, D("2027-02-10"), D("2026-12-09")).Events == 1
            && AgendaQuery.Segments([read], D("2027-02-10")).Single().Event.Title == "月度复盘（改到周三）";
        var due = AgendaReminders.Due([read], T("2027-02-01 00:00"), T("2027-02-28 00:00"));
        bool reminded = due.Count == 1 && due[0].At == T("2027-02-10 13:45") && AgendaReminders.Find(read, T("2027-02-10 14:00"))?.Title == "月度复盘（改到周三）";

        // The index keeps the rule and the changed time.
        var indexed = AgendaStore.Event(AgendaStore.Node(read))!;
        bool index = indexed.Rule?.Text == read.Rule!.Text && indexed.Until == read.Until && indexed.Changes.SequenceEqual(read.Changes)
            && indexed.Occurrences(D("2026-12-01"), D("2027-06-30")).Select(time => time.Start).SequenceEqual(times.Select(time => time.Start));

        // Editing the series keeps its rule and the time changed alone, as they were written.
        var book = new AgendaBook(new AgendaData { Events = { read } });
        var renamed = book.UpdateEvent(read.Id, "月度复盘会", read.Start, read.End, false, null, AgendaRepeat.None, 15)!;
        var written = AgendaIcsItems.Write(AgendaFileItem.Of(renamed), bytes, China, UtcNow);
        bool edited = renamed.Rule == read.Rule && renamed.Changes.SequenceEqual(read.Changes)
            && written.Contains("RRULE:FREQ=MONTHLY;BYDAY=2TU;COUNT=6\r\n") && written.Contains("RECURRENCE-ID:20270209T100000\r\n")
            && written.Contains("SUMMARY:月度复盘（改到周三）\r\n") && written.Contains("SUMMARY:月度复盘会\r\n");

        // Deleting the moved time alone skips the day it was due on and removes its change from the file.
        var skipped = book.SkipOccurrence(read.Id, D("2027-02-10"))!;
        var afterSkip = AgendaIcsItems.Write(AgendaFileItem.Of(skipped), Bytes(written), China, UtcNow);
        bool skip = skipped.Skipped.Contains(D("2027-02-09")) && skipped.Changes.Count == 0 && !afterSkip.Contains("RECURRENCE-ID:20270209")
            && afterSkip.Contains("EXDATE:20270209T100000\r\n") && afterSkip.Contains("RRULE:FREQ=MONTHLY;BYDAY=2TU;COUNT=6\r\n")
            && AgendaIcsItems.Read(Bytes(afterSkip), China, "f")!.Event!.Occurrences(D("2027-02-01"), D("2027-02-28")).Count() == 0;

        // Deleting from 13 April on ends the rule there: UNTIL takes COUNT's place, the rule's parts stay.
        var ended = book.EndBefore(read.Id, D("2027-04-13"))!;
        var afterEnd = AgendaIcsItems.Write(AgendaFileItem.Of(ended), Bytes(afterSkip), China, UtcNow);
        var again = AgendaIcsItems.Read(Bytes(afterEnd), China, "f")!.Event!;
        bool end = ended.Until == D("2027-04-12") && afterEnd.Contains("RRULE:FREQ=MONTHLY;BYDAY=2TU;UNTIL=20270412T235959\r\n") && !afterEnd.Contains("COUNT=")
            && again.Occurrences(D("2026-12-01"), D("2027-12-31")).Select(time => time.FirstDay).SequenceEqual([D("2026-12-08")]);

        // Export and import keep the rule and the changed time, as a RECURRENCE-ID of its own.
        var exported = AgendaIcsItems.Export(new AgendaData { Events = { read } }, China, UtcNow);
        var imported = AgendaIcsItems.Import(Encoding.UTF8.GetBytes(exported), China).Events.Single();
        bool export = exported.Contains("RRULE:FREQ=MONTHLY;BYDAY=2TU;UNTIL=20270511T235959\r\n") && exported.Contains("RECURRENCE-ID:20270209T100000\r\n")
            && imported.Rule?.Text == read.Rule.Text && imported.Until == read.Until && imported.Changes.SequenceEqual(read.Changes)
            && imported.Skipped.Order().SequenceEqual(read.Skipped.Order());

        check("Agenda rules: a rule of another application and its times changed alone show, remind, keep through the index, edits, deletions and export",
            shown && reminded && index && edited && skip && end && export);
    }

    // The days in years from the first's on of a rule the planner offers.
    private static List<DateOnly> Offered(CalendarSystem system, AgendaFrequency frequency, string first, string last, bool lastDay = false)
        => Days(AgendaRule.By(system, frequency, D(first), lastDay)!.Text, first, last);

    private static void Calendars(Action<string, bool> check)
    {
        // 2025 has a leap sixth month, 2028 a leap fifth and 2036 a leap sixth; the twelfth month has 30 days in 2029 and 29 in the years before.
        check("Agenda rules by the Chinese calendar: every year once, in the ordinary month of a leap pair; a leap month's day in the ordinary month of other years",
            Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2026-09-25", "2030-12-31").SequenceEqual([D("2026-09-25"), D("2027-09-15"), D("2028-10-03"), D("2029-09-22"), D("2030-09-12")])
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2024-07-08", "2026-12-31").SequenceEqual([D("2024-07-08"), D("2025-06-27"), D("2026-07-16")])
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2025-07-27", "2027-12-31").SequenceEqual([D("2025-07-27"), D("2026-07-16"), D("2027-07-06")])
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2025-07-27", "2036-12-31").Last() == D("2036-07-25")
            // Without SKIP a leap month's day has no time in a year without that month.
            && Days("RSCALE=CHINESE;FREQ=YEARLY;BYMONTH=6L;BYMONTHDAY=3", "2025-07-27", "2030-12-31").SequenceEqual([D("2025-07-27")]));
        check("Agenda rules by the Chinese calendar: the 30th goes back to the 29th, the 29th stays, the last day is either; every month, leap ones too",
            Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2030-02-02", "2033-12-31").SequenceEqual([D("2030-02-02"), D("2031-01-22"), D("2032-02-10"), D("2033-01-30")])
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2029-02-12", "2030-12-31").SequenceEqual([D("2029-02-12"), D("2030-02-01")])
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2029-02-12", "2030-12-31", lastDay: true).SequenceEqual([D("2029-02-12"), D("2030-02-02")])
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Monthly, "2025-06-25", "2025-09-30").SequenceEqual([D("2025-06-25"), D("2025-07-25"), D("2025-08-23"), D("2025-09-22")])
            // The calendar's table ends early in 2101: no times after it, and no rule from there.
            && Offered(CalendarSystem.Chinese, AgendaFrequency.Monthly, "2100-12-31", "2102-12-31").All(day => day < D("2101-01-29")) && AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2101-06-01")) is null);

        // 5784 and 5787 are leap Hebrew years: 14 Adar is Purim, in Adar II there. 30 Esfand is only in the Persian leap year 1403.
        check("Agenda rules by the other calendars: Adar in Adar II, Adar I in Adar, 30 Esfand on the 29th, Nowruz, Ramadan and the Korean calendar; none for the Buddhist",
            Offered(CalendarSystem.Hebrew, AgendaFrequency.Yearly, "2023-03-07", "2027-12-31").SequenceEqual([D("2023-03-07"), D("2024-03-24"), D("2025-03-14"), D("2026-03-03"), D("2027-03-23")])
            && Offered(CalendarSystem.Hebrew, AgendaFrequency.Yearly, "2024-02-23", "2027-12-31").SequenceEqual([D("2024-02-23"), D("2025-03-14"), D("2026-03-03"), D("2027-02-21")])
            && Offered(CalendarSystem.Persian, AgendaFrequency.Yearly, "2025-03-20", "2026-12-31").SequenceEqual([D("2025-03-20"), D("2026-03-20")])
            && Offered(CalendarSystem.Persian, AgendaFrequency.Yearly, "2025-03-21", "2028-12-31").SequenceEqual([D("2025-03-21"), D("2026-03-21"), D("2027-03-21"), D("2028-03-20")])
            && Offered(CalendarSystem.Islamic, AgendaFrequency.Yearly, "2025-03-01", "2027-12-31").SequenceEqual([D("2025-03-01"), D("2026-02-18"), D("2027-02-08")])
            && Offered(CalendarSystem.Korean, AgendaFrequency.Yearly, "2026-09-25", "2027-12-31").SequenceEqual([D("2026-09-25"), D("2027-09-15")])
            && AgendaRule.By(CalendarSystem.Buddhist, AgendaFrequency.Yearly, D("2026-09-25")) is null);

        AgendaRule? Read(string text) => AgendaRule.Parse(text)?.Rule;
        check("Agenda rules by a calendar: SKIP needs RSCALE, a leap month one the calendar has; the Gregorian scale reads as none, other calendars and parts not at all",
            Read("RSCALE=CHINESE;FREQ=YEARLY") is { ByCalendar: true, Skip: AgendaSkip.Omit } && Read("RSCALE=GREGORIAN;FREQ=YEARLY;SKIP=OMIT") is { ByCalendar: false }
            && AgendaRule.Parse("RSCALE=DANGI;FREQ=MONTHLY;BYMONTHDAY=1;COUNT=3") is { Count: 3, Rule.Text: "RSCALE=DANGI;FREQ=MONTHLY;BYMONTHDAY=1" }
            && new[] { "FREQ=YEARLY;SKIP=BACKWARD", "RSCALE=GREGORIAN;FREQ=MONTHLY;SKIP=BACKWARD", "RSCALE=PERSIAN;FREQ=YEARLY;BYMONTH=6L", "RSCALE=HEBREW;FREQ=YEARLY;BYMONTH=6L", "RSCALE=CHINESE;FREQ=YEARLY;BYMONTH=13",
                "RSCALE=CHINESE;FREQ=YEARLY;BYMONTHDAY=1", "RSCALE=CHINESE;FREQ=YEARLY;INTERVAL=2", "RSCALE=CHINESE;FREQ=WEEKLY", "RSCALE=CHINESE;FREQ=MONTHLY;BYMONTHDAY=0", "RSCALE=ETHIOPIC;FREQ=YEARLY",
                "RSCALE=CHINESE;FREQ=YEARLY;SKIP=NEXT" }.All(text => Read(text) is null));
    }

    private static void CalendarWords(Action<string, bool> check)
    {
        static string Menu(CalendarSystem system, string first) => string.Join("|", AgendaRule.Offered(system, D(first)).Select(rule => AgendaText.Rule(rule, D(first))));
        bool chinese = Menu(CalendarSystem.Chinese, "2026-12-25") == "每月 农历十七|每年 农历冬月十七"
            && Menu(CalendarSystem.Chinese, "2027-02-05") == "每月 农历廿九|每年 农历腊月廿九|每年 农历腊月最后一天"
            && Menu(CalendarSystem.Chinese, "2030-02-02") == "每月 农历三十|每年 农历腊月三十"
            && Menu(CalendarSystem.Chinese, "2025-07-27") == "每月 农历初三|每年 农历闰六月初三"
            && Menu(CalendarSystem.Persian, "2026-12-25") == "每月 波斯历4日|每年 波斯历10月4日"
            && Menu(CalendarSystem.Hebrew, "2024-02-23") == "每月 希伯来历14日|每年 希伯来历亚达一月14日"
            && Says("RSCALE=CHINESE;FREQ=YEARLY", "2026-12-25") == "每年 农历冬月十七"
            // A time that falls on another day than the rule names is still told by the rule: the 29th for the 30th, the sixth month for its leap one.
            && Says(AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2030-02-02"))!.Text, "2031-01-22") == "每年 农历腊月三十"
            && Says(AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2025-07-27"))!.Text, "2026-07-16") == "每年 农历闰六月初三";
        Loc.Use(Loc.English);
        bool english = Menu(CalendarSystem.Chinese, "2027-02-05") == "Monthly on day 29 (Chinese lunar)|Yearly on month 12, day 29 (Chinese lunar)|Yearly on the last day of month 12 (Chinese lunar)"
            && Menu(CalendarSystem.Persian, "2026-12-25") == "Monthly on day 4 (Persian)|Yearly on 4 Dey (Persian)";
        Loc.Use(Loc.Chinese);
        // A series moved to another first day keeps its way of repeating; the last day of a month only where the new day is one.
        var eve = AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2027-02-05"), lastDay: true)!;
        check("Agenda rules by a calendar: the choices' words in both languages, and the rule of a series moved to another day",
            chinese && english && AgendaText.Rule(eve.From(D("2027-03-07"))!, D("2027-03-07")) == "每年 农历正月最后一天" && AgendaText.Rule(eve.From(D("2027-09-15"))!, D("2027-09-15")) == "每年 农历八月十五");
    }

    private static void CalendarFiles(Action<string, bool> check)
    {
        var rule = AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2026-09-25"))!;
        var book = new AgendaBook(new AgendaData());
        var made = book.AddEvent("生日", T("2026-09-25 00:00"), null, true, T("2026-09-01 08:00"), remind: -540, rule: rule)!;
        var due = AgendaReminders.Due([made], T("2027-09-01 00:00"), T("2027-09-30 00:00"));
        var exported = AgendaIcsItems.Export(new AgendaData { Events = { made } }, China, UtcNow);
        var imported = AgendaIcsItems.Import(Encoding.UTF8.GetBytes(exported), China).Events.Single();
        var indexed = AgendaStore.Event(AgendaStore.Node(made))!;
        bool kept = made is { Repeat: AgendaRepeat.None, Repeats: true } && due.Single().At == T("2027-09-15 09:00")
            && exported.Contains("DTSTART;VALUE=DATE:20260925\r\n") && exported.Replace("\r\n ", "").Contains("RRULE:RSCALE=CHINESE;FREQ=YEARLY;BYMONTH=8;BYMONTHDAY=15;SKIP=BACKWARD\r\n")
            && imported.Rule?.Text == rule.Text && indexed.Rule?.Text == rule.Text && imported.Occurs(D("2027-09-15"));

        // An edit that leaves the rule raises no change; a deletion of one time stays through an edit; "不重复" ends the rule, a rule in its place takes over.
        int raised = 0;
        book.Changed += () => raised++;
        var same = book.UpdateEvent(made.Id, "生日", made.Start, made.End, true, null, AgendaRepeat.None, -540, AgendaRule.Parse(rule.Text)!.Value.Rule);
        bool quiet = raised == 0 && ReferenceEquals(same?.Rule, rule);
        book.SkipOccurrence(made.Id, D("2027-09-15"));
        var titled = book.UpdateEvent(made.Id, "妈妈生日", made.Start, made.End, true, null)!;
        bool skipped = titled.Rule == rule && !titled.Occurs(D("2027-09-15")) && titled.Occurs(D("2028-10-03"));
        bool replaced = book.UpdateEvent(made.Id, "妈妈生日", made.Start, made.End, true, null, AgendaRepeat.None, null, rule with { Text = "x" })?.Rule?.Text == "x";
        var once = book.UpdateEvent(made.Id, "妈妈生日", made.Start, made.End, true, null, AgendaRepeat.None, null)!;
        check("Agenda rules by a calendar: added, reminded, exported, imported and indexed; edits keep, change or end the rule",
            kept && quiet && skipped && replaced && once is { Repeats: false, Rule: null });
    }

    // The days at the end of the calendars' tables, a COUNT that goes past it, Adar I's 30th, the Persian calendar by .NET's, and one rule written two ways.
    private static void CalendarEdges(Action<string, bool> check)
    {
        check("Agenda rules by a calendar: the last day of its table is the last of its month, and a COUNT past the table keeps the times before",
            Offered(CalendarSystem.Chinese, AgendaFrequency.Yearly, "2027-02-05", "2102-12-31", lastDay: true).Last() == D("2101-01-28")
            && CalendarSystems.IsMonthEnd(D("2077-11-16"), CalendarSystem.Islamic) && !CalendarSystems.IsMonthEnd(D("2077-11-15"), CalendarSystem.Islamic) && !CalendarSystems.IsMonthEnd(D("2101-01-29"), CalendarSystem.Chinese)
            && AgendaRule.Parse("RSCALE=DANGI;FREQ=YEARLY;BYMONTH=8;BYMONTHDAY=15")!.Value.Rule is var korean && korean.CountedUntil(D("2026-09-25"), 25) == D("2050-09-30") && korean.CountedUntil(D("2026-09-25"), 26) == D("2050-09-30"));
        check("Agenda rules by the Hebrew calendar: the 30th of Adar I is the last of Adar in an ordinary year",
            Offered(CalendarSystem.Hebrew, AgendaFrequency.Yearly, "2024-03-10", "2027-12-31").SequenceEqual([D("2024-03-10"), D("2025-03-29"), D("2026-03-18"), D("2027-03-09")]));

        var persian = new PersianCalendar();
        bool Same(DateOnly day) => day.ToDateTime(TimeOnly.MinValue) is var time && CalendarSystems.Of(day, CalendarSystem.Persian) == new CalendarDate(persian.GetYear(time), persian.GetMonth(time), persian.GetDayOfMonth(time));
        // Both sides of every new year, and the ends of the calendar.
        check("Planner calendars: Persian dates are .NET's",
            Enumerable.Range(1900, 201).All(year => Enumerable.Range(18, 5).All(day => Same(new DateOnly(year, 3, day))) && Same(new DateOnly(year, 9, 22)) && Same(new DateOnly(year, 9, 23)))
            && Same(D("0622-03-22")) && Same(D("9999-12-31")) && CalendarSystems.Of(D("0622-03-21"), CalendarSystem.Persian) is null);

        AgendaRule Read(string text) => AgendaRule.Parse(text)!.Value.Rule;
        var first = D("2026-09-25");
        var own = AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, first)!;
        check("Agenda rules by a calendar: one rule written two ways is the same, except where SKIP, the day or the calendar differ",
            own.SameAs(Read("FREQ=YEARLY;RSCALE=CHINESE"), first) && !own.SameAs(Read("RSCALE=DANGI;FREQ=YEARLY"), first) && !own.SameAs(Read("RSCALE=CHINESE;FREQ=YEARLY;BYMONTH=8;BYMONTHDAY=16"), first)
            && !AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2030-02-02"))!.SameAs(Read("RSCALE=CHINESE;FREQ=YEARLY"), D("2030-02-02")));
    }

    // A rule the planner cannot follow and the time changed alone with it stay in the file through an edit; and an index of before rules by a
    // calendar were followed is not taken for what the file says.
    private static void OtherFiles(Action<string, bool> check)
    {
        var bytes = Bytes(Monthly.Replace("FREQ=MONTHLY;BYDAY=2TU;COUNT=6", "RSCALE=CHINESE;FREQ=YEARLY;INTERVAL=2"));
        var read = AgendaIcsItems.Read(bytes, China, "f")!.Event!;
        var written = AgendaIcsItems.Write(AgendaFileItem.Of(read with { Title = "改名" }), bytes, China, UtcNow);
        check("Agenda rules: a rule the planner cannot follow shows once, and stays in the file with its changed times through an edit",
            !read.Repeats && written.Contains("RRULE:RSCALE=CHINESE;FREQ=YEARLY;INTERVAL=2\r\n") && written.Contains("RECURRENCE-ID:20270209T100000\r\n") && written.Contains("SUMMARY:改名\r\n"));

        var home = Path.Combine(Path.GetTempPath(), "BrimDeck.AgendaRuleTests." + Guid.NewGuid().ToString("N"));
        try
        {
            var rule = AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2026-09-25"))!;
            var item = AgendaBook.Shape("birthday", "生日", T("2026-09-25 00:00"), null, true, null, null, T("2026-09-01 08:00"), rule: rule)!;
            var folder = new AgendaFolder(home);
            Directory.CreateDirectory(Path.Combine(folder.RootPath, AgendaFolder.Events));
            File.WriteAllText(Path.Combine(folder.RootPath, AgendaFolder.Events, "birthday.ics"), AgendaIcsItems.Write(AgendaFileItem.Of(item), null, China, UtcNow));
            var ledger = new AgendaLedger();
            ledger.Load(folder.Open(T("2026-12-09 10:30"), China, UtcNow));
            folder.WriteIndex(ledger.Index(), China);
            var index = Path.Combine(folder.RootPath, AgendaFolder.Meta, "index.json");
            var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(index))!;
            old["format"] = 5;
            var kept = old["files"]![0]!["event"]!.AsObject();
            foreach (var key in new[] { "repeat", "rule", "until", "skipped" }) kept.Remove(key);
            File.WriteAllText(index, old.ToJsonString());
            var again = new AgendaLedger().Load(new AgendaFolder(home).Open(T("2026-12-09 10:30"), China, UtcNow));
            check("Agenda rules by a calendar: the index of a version that did not follow them is read again from the files", again.Events.Single().Rule?.Text == rule.Text);
        }
        finally { try { Directory.Delete(home, true); } catch (IOException) { } }

        // Nothing within four weeks and a day, but a reminder to come: looked for again from there. None for a series that ended or an event gone by.
        AgendaEvent Yearly(string? until) => AgendaBook.Shape("y", "y", T("2026-09-25 09:00"), null, false, null, null, T("2026-09-01 08:00"), until: until is null ? null : D(until), remind: 0,
            rule: AgendaRule.By(CalendarSystem.Chinese, AgendaFrequency.Yearly, D("2026-09-25")))!;
        var after = T("2026-12-09 10:30");
        var once = Yearly(null) with { Rule = null };
        check("Agenda reminders: a reminder further off than the days looked through is waited for",
            AgendaReminders.Next([Yearly(null)], after) == after.AddDays(29) && AgendaReminders.Next([once with { Start = T("2027-09-25 09:00"), End = T("2027-09-25 10:00") }], after) == after.AddDays(29)
            && AgendaReminders.Next([Yearly("2026-12-01"), once], after) is null);
    }

    private static readonly TimeZoneInfo NewYork = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static string Event(string lines, string zones = "")
        => $"BEGIN:VCALENDAR\nVERSION:2.0\nPRODID:x\n{zones}BEGIN:VEVENT\nUID:z\nSUMMARY:例会\n{lines}\nEND:VEVENT\nEND:VCALENDAR\n";
    private static AgendaEvent Import(string text) => AgendaIcsItems.Import(Bytes(text), China).Events.Single();
    private static string New(AgendaEvent item) => AgendaIcsItems.Write(AgendaFileItem.Of(item), null, China, UtcNow).Replace("\r\n ", "");
    private static List<DateTime> Starts(AgendaEvent item, string first, string last) => item.Occurrences(D(first), D(last)).Select(time => time.Start).ToList();

    // Series whose zone has other days than here: the rule, the times deleted or changed alone and the last day count in that zone.
    private static void Zones(Action<string, bool> check)
    {
        // 18:00 UTC is 02:00 of the next day in China: 26 Sep, 26 Oct (changed), 26 Nov (deleted), 26 Dec; UNTIL leaves out 26 Jan.
        var bytes = Bytes(Event("DTSTART:20260925T180000Z\nDTEND:20260925T190000Z\nRRULE:FREQ=MONTHLY;BYMONTHDAY=25;UNTIL=20270125T175959Z\nEXDATE:20261125T180000Z\nBEGIN:VALARM\nACTION:DISPLAY\nTRIGGER:-PT3H\nEND:VALARM")
            .Replace("END:VCALENDAR", "BEGIN:VEVENT\nUID:z\nSUMMARY:改期\nRECURRENCE-ID:20261025T180000Z\nDTSTART:20261027T060000Z\nDTEND:20261027T070000Z\nEND:VEVENT\nEND:VCALENDAR"));
        List<DateTime> expected = [T("2026-09-26 02:00"), T("2026-10-27 14:00"), T("2026-12-26 02:00")];
        bool Same(AgendaEvent item) => Starts(item, "2026-09-01", "2027-12-31").SequenceEqual(expected);
        var read = AgendaIcsItems.Read(bytes, China, "f")!.Event!;
        var due = AgendaReminders.Due([read], T("2026-11-01 00:00"), T("2027-12-31 00:00"));
        var indexed = AgendaStore.Event(AgendaStore.Node(read), China)!;
        var written = AgendaIcsItems.Write(AgendaFileItem.Of(read with { Title = "改名" }), bytes, China, UtcNow);
        var exported = AgendaIcsItems.Export(new AgendaData { Events = { read } }, China, UtcNow);
        check("Agenda zones: a rule by another zone's days shows, reminds and keeps its deleted and changed times through the index, an edit and an export",
            Same(read) && AgendaText.Repeat(read) == "每月 26 日" && due.Single().At == T("2026-12-25 23:00") && Same(indexed) && indexed.Zones == read.Zones
            && Same(AgendaIcsItems.Read(Bytes(written), China, "f")!.Event!) && written.Contains("DTSTART:20260925T180000Z\r\n") && Same(Import(exported)));

        // By the day it shows on here, a time is deleted, and the series ended.
        var book = new AgendaBook(new AgendaData { Events = { read } });
        bool first = !read.OccursBefore(D("2026-09-26")) && read.OccursBefore(D("2026-10-27"));
        var skipped = book.SkipOccurrence("z", D("2026-10-27"))!;
        var ended = book.EndBefore("z", D("2026-12-26"))!;
        var after = AgendaIcsItems.Read(Bytes(AgendaIcsItems.Write(AgendaFileItem.Of(ended), bytes, China, UtcNow)), China, "f")!.Event!;
        check("Agenda zones: deleting one time or those from a day on takes the day shown here",
            first && Starts(skipped, "2026-09-01", "2027-12-31").SequenceEqual([expected[0], expected[2]]) && Starts(after, "2026-09-01", "2027-12-31").SequenceEqual([expected[0]]));

        // 11:30 on Thursdays in New York is 23:30 here in summer and 00:30 on Friday from 1 November; COUNT ends on the fourth.
        var summer = Import(Event("DTSTART;TZID=America/New_York:20261022T113000\nDURATION:PT1H\nRRULE:FREQ=WEEKLY;BYDAY=TH;COUNT=4"));
        List<DateTime> weeks = [T("2026-10-22 23:30"), T("2026-10-29 23:30"), T("2026-11-06 00:30"), T("2026-11-13 00:30")];
        // Here the clocks change and in the file's zone, UTC, they do not.
        var utc = AgendaIcsItems.Read(Bytes(Event("DTSTART:20261031T140000Z\nRRULE:FREQ=DAILY;COUNT=2")), NewYork, "f")!.Event!;
        // The lunar calendar's 15th is 25 September there, 26 September here.
        var lunar = Import(Event("DTSTART:20260925T180000Z\nRRULE:RSCALE=CHINESE;FREQ=YEARLY"));
        // The 31st there is the 1st here, only after the months that have one.
        var ends = Import(Event("DTSTART:20261031T180000Z\nRRULE:FREQ=MONTHLY"));
        var weekdays = Import(Event("DTSTART:20261207T180000Z\nRRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR"));
        check("Agenda zones: clocks that change there or here, a lunar rule, the end of a month and Monday to Friday",
            Starts(summer, "2026-10-01", "2026-12-31").SequenceEqual(weeks) && Starts(summer, "2026-11-06", "2026-11-06").Count == 1 && Starts(summer, "2026-11-05", "2026-11-05").Count == 0
            && AgendaReminders.Due([summer with { Remind = 0 }], T("2026-10-29 23:30"), T("2026-11-13 00:30")).Select(each => each.At).SequenceEqual(weeks[2..])
            && Starts(utc, "2026-10-31", "2026-11-30").SequenceEqual([T("2026-10-31 10:00"), T("2026-11-01 09:00")])
            && Starts(lunar, "2026-09-01", "2027-12-31").SequenceEqual([T("2026-09-26 02:00"), T("2027-09-16 02:00")])
            && Starts(ends, "2026-11-01", "2027-02-28").SequenceEqual([T("2026-11-01 02:00"), T("2027-01-01 02:00"), T("2027-02-01 02:00")])
            && Starts(weekdays, "2026-12-07", "2026-12-14").Select(time => time.Day).SequenceEqual([8, 9, 10, 11, 12]) && AgendaText.Repeat(weekdays) == "每周二、三、四、五、六");

        // A way to repeat chosen here, or a time moved over midnight there, is meant by the days here: the file then names no zone.
        AgendaEvent Edited(string lines, string start, AgendaRepeat repeat)
        {
            var file = Bytes(Event(lines));
            var edits = new AgendaBook(new AgendaData { Events = { AgendaIcsItems.Read(file, China, "f")!.Event! } });
            var made = edits.UpdateEvent("z", "例会", T(start), T(start).AddHours(1), false, null, repeat, null)!;
            var again = AgendaIcsItems.Read(Bytes(AgendaIcsItems.Write(AgendaFileItem.Of(made), file, China, UtcNow)), China, "f")!.Event!;
            return Starts(made, "2026-12-01", "2027-01-31").SequenceEqual(Starts(again, "2026-12-01", "2027-01-31")) ? again : throw new InvalidOperationException("the file says otherwise");
        }
        bool Weekdays(AgendaEvent item) => Starts(item, "2026-12-07", "2026-12-14").Select(time => time.Day).SequenceEqual([7, 8, 9, 10, 11, 14]);
        var later = Edited("DTSTART:20260925T180000Z\nRRULE:FREQ=MONTHLY", "2026-09-27 02:00", AgendaRepeat.Monthly);
        check("Agenda zones: an edit keeps the zone's days, a new way to repeat or a time moved over midnight there counts the days here",
            Weekdays(Edited("DTSTART:20261206T180000Z\nRRULE:FREQ=MONTHLY", "2026-12-07 02:00", AgendaRepeat.Weekdays))
            && Weekdays(Edited("DTSTART;TZID=America/New_York:20261207T090000\nRRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", "2026-12-07 02:00", AgendaRepeat.Weekdays))
            && later.Zones is not null && Starts(later, "2026-12-01", "2027-01-31").SequenceEqual([T("2026-12-27 02:00"), T("2027-01-27 02:00")]));
    }

    // A rule the planner cannot follow: the event shows once, and a file made for it (an import, an export) has the rule, its deleted, added and
    // changed times and the zones they name.
    private static void Kept(Action<string, bool> check)
    {
        static string Zone(string offset) => $"BEGIN:VTIMEZONE\nTZID:Office\nBEGIN:STANDARD\nDTSTART:19700101T000000\nTZOFFSETFROM:{offset}\nTZOFFSETTO:{offset}\nEND:STANDARD\nEND:VTIMEZONE\n";
        const string rule = "RRULE:FREQ=YEARLY;BYWEEKNO=1", dates = "RDATE;TZID=Office:20270301T090000,20270401T090000", gone = "EXDATE;TZID=Office:20280103T090000";
        string Series(string offset) => Event($"DTSTART;TZID=Office:20270104T090000\nDTEND;TZID=Office:20270104T100000\n{rule}\n{dates}\n{gone}", Zone(offset))
            .Replace("END:VCALENDAR", "BEGIN:VEVENT\nUID:z\nRECURRENCE-ID;TZID=Office:20290101T090000\nDTSTART;TZID=Office:20290102T090000\nSUMMARY:改期\nLOCATION:三楼\nEND:VEVENT\nEND:VCALENDAR");
        bool Whole(string text) => new[] { rule, dates, gone, "TZID:Office", "TZOFFSETTO:+0300", "RECURRENCE-ID;TZID=Office:20290101T090000", "LOCATION:三楼", "DTSTART;TZID=Office:20270104T090000" }.All(line => text.Contains(line + "\r\n"));

        var item = Import(Series("+0300"));
        var book = new AgendaBook(new AgendaData());
        book.Import(new AgendaData { Events = { item } });
        var titled = book.UpdateEvent("z", "改名", item.Start, item.End, false, null, AgendaRepeat.None, 15)!;
        var file = New(titled);
        var indexed = AgendaStore.Event(AgendaStore.Node(AgendaIcsItems.Read(Bytes(file), China, "f")!.Event!), China)!;
        var export = AgendaIcsItems.Export(new AgendaData { Events = { indexed } }, China, UtcNow).Replace("\r\n ", "");
        check("Agenda rules: one the planner cannot follow shows once and goes whole into a new file, by import, edit, index and export",
            !item.Repeats && item.Start == T("2027-01-04 14:00") && Whole(New(item)) && Whole(file) && file.Contains("SUMMARY:改名\r\n") && file.Contains("TRIGGER:-PT15M\r\n") && Whole(export)
            && New(Import(Event("DTSTART:20260925T180000Z\nRRULE:RSCALE=CHINESE;FREQ=YEARLY;INTERVAL=2"))).Contains("RRULE:RSCALE=CHINESE;FREQ=YEARLY;INTERVAL=2\r\n"));

        // Another way to repeat takes the rule's place, in a new file and in the file it was read from.
        var weekly = book.UpdateEvent("z", "改名", item.Start, item.End, false, null, AgendaRepeat.Weekly, 15)!;
        bool Replaced(string text) => text.Contains("RRULE:FREQ=WEEKLY\r\n") && new[] { "BYWEEKNO", "RDATE", "EXDATE", "RECURRENCE-ID" }.All(part => !text.Contains(part))
            && AgendaIcsItems.Read(Bytes(text), China, "f")!.Event!.Repeat == AgendaRepeat.Weekly;
        // Two files' zones of one name and other hours stay two in an export.
        var other = Import(Series("+0500").Replace("UID:z", "UID:y"));
        var both = AgendaIcsItems.Import(Encoding.UTF8.GetBytes(AgendaIcsItems.Export(new AgendaData { Events = { item, other } }, China, UtcNow)), China).Events;
        check("Agenda rules: a new way to repeat replaces one the planner cannot follow, and zones of one name stay apart in an export",
            Replaced(New(weekly)) && Replaced(AgendaIcsItems.Write(AgendaFileItem.Of(weekly), Bytes(file), China, UtcNow))
            && both.Select(each => each.Start).SequenceEqual([T("2027-01-04 14:00"), T("2027-01-04 12:00")]));
    }

    private static AgendaEvent Read(string text, TimeZoneInfo zone) => AgendaIcsItems.Read(Bytes(text), zone, "f")!.Event!;
    private static string Alone(string series, string lines) => series.Replace("END:VCALENDAR", $"BEGIN:VEVENT\nUID:z\n{lines}\nEND:VEVENT\nEND:VCALENDAR");
    private const string Before15 = "\nBEGIN:VALARM\nACTION:DISPLAY\nTRIGGER:-PT15M\nEND:VALARM";

    // The hours clocks show twice or skip, there and here, and reminders far off or of a time changed alone.
    private static void ZoneClocks(Action<string, bool> check)
    {
        // 01:30 on 1 November is twice in New York, 02:30 on 8 March not at all; Lord Howe skips half an hour from 02:00 on 4 October.
        const string twice = "DTSTART;TZID=America/New_York:20261031T013000\nRRULE:FREQ=DAILY;", none = "DTSTART;TZID=America/New_York:20260307T023000\nRRULE:FREQ=DAILY;";
        var fold = Import(Event(twice + "COUNT=3" + Before15));
        check("Agenda zones: a time shown twice is the first, one skipped is as long after as before, and UNTIL is compared as a moment",
            Starts(fold, "2026-10-31", "2026-11-02").SequenceEqual([T("2026-10-31 13:30"), T("2026-11-01 13:30"), T("2026-11-02 14:30")])
            && AgendaReminders.Due([fold], T("2026-11-01 00:00"), T("2026-11-02 00:00")).Single().At == T("2026-11-01 13:15")
            && Starts(Import(Event(twice + "UNTIL=20261101T061500Z")), "2026-10-31", "2026-11-30").Count == 2
            && Starts(Import(Event(none + "UNTIL=20260308T073000Z")), "2026-03-07", "2026-03-31").SequenceEqual([T("2026-03-07 15:30"), T("2026-03-08 15:30")])
            && Starts(Import(Event(none + "UNTIL=20260308T072959Z")), "2026-03-07", "2026-03-31").Count == 1
            && Starts(Import(Event("DTSTART;TZID=Australia/Lord_Howe:20261003T021500\nRRULE:FREQ=DAILY;COUNT=3")), "2026-10-01", "2026-10-31").SequenceEqual([T("2026-10-02 23:45"), T("2026-10-03 23:45"), T("2026-10-04 23:15")]));

        // The second 01:30, a time changed alone, stays the second in a new file; UNTIL is compared to the second.
        var second = Import(Alone(Event("DTSTART;TZID=America/New_York:20261025T100000\nDURATION:PT1H\nRRULE:FREQ=WEEKLY;COUNT=3"), "RECURRENCE-ID;TZID=America/New_York:20261101T100000\nDTSTART:20261101T063000Z\nDTEND:20261101T073000Z"));
        check("Agenda zones: a changed time in the hour shown twice keeps its moment in a new file, and UNTIL leaves out a time seconds later",
            Starts(second, "2026-11-01", "2026-11-01").SequenceEqual([T("2026-11-01 14:30")]) && Starts(Import(New(second)), "2026-11-01", "2026-11-01").SequenceEqual([T("2026-11-01 14:30")])
            && Starts(Import(Event("DTSTART:20260925T180037Z\nRRULE:FREQ=DAILY;UNTIL=20260926T180000Z")), "2026-09-26", "2026-10-31").Count == 1);

        // An hour before 03:30 on the day the clock here goes from 02:00 to 03:00 is 01:30.
        var skipped = Read(Event("DTSTART:20260307T073000Z\nRRULE:FREQ=DAILY;COUNT=3\nBEGIN:VALARM\nACTION:DISPLAY\nTRIGGER:-PT1H\nEND:VALARM"), NewYork);
        // The last time, due 25 October there, is moved to 24 November; in the second series only that one reminds.
        string moved = Alone(Event("DTSTART:20260925T180000Z\nRRULE:FREQ=MONTHLY;COUNT=2" + Before15), "RECURRENCE-ID:20261025T180000Z\nDTSTART:20261124T060000Z\nDTEND:20261124T070000Z" + Before15);
        var late = Import(moved);
        var only = Import(moved.Replace("COUNT=2" + Before15, "COUNT=2"));
        var far = Import(Event("DTSTART:99991230T180000Z\nDURATION:PT1H\nRRULE:FREQ=DAILY" + Before15));
        var after = T("2026-10-26 00:00");
        check("Agenda zones: a reminder in an hour skipped here, of the last time moved far off, of a time changed alone only, and in the year 9999",
            AgendaReminders.Next([skipped], T("2026-03-07 12:00")) == T("2026-03-08 01:30") && AgendaReminders.Next([skipped with { Remind = 120 }], T("2026-03-07 12:00")) == T("2026-03-08 00:30")
            && AgendaReminders.Next([skipped with { Remind = 1440 }], T("2026-03-07 00:00")) == T("2026-03-07 03:30") && AgendaReminders.Due([skipped], T("2026-03-08 01:00"), T("2026-03-08 01:45")).Count == 1
            && AgendaReminders.Next([late], after) == after.AddDays(29) && AgendaReminders.Next([only], after) == after.AddDays(29) && AgendaReminders.Next([late, only], T("2026-11-24 13:45")) is null
            && only.Remind is null && AgendaReminders.Due([only], after, T("2026-12-31 00:00")).Single().At == T("2026-11-24 13:45")
            && AgendaReminders.Next([far], after) == after.AddDays(29));

        // 23:30 on 4 November in New York, a time of a series that started in summer, is 12:30 the next day in China: not its first one's 12 hours.
        const string daily = "DTSTART:20261029T043000Z\nRRULE:FREQ=DAILY;COUNT=10";
        check("Agenda zones: a time of a series is found again at its moment in another zone",
            Starts(Read(Event(daily), NewYork), "2026-11-04", "2026-11-04").Contains(T("2026-11-04 23:30"))
            && Read(Event(daily), China).Moved(Read(Event(daily), NewYork), T("2026-11-04 23:30")) == T("2026-11-05 12:30"));
        // One time made all-day alone stays on its day, where the others move, and reminds by the clock; deleting it deletes that one. A changed
        // time that names its moment moves though its series does not.
        var bogota = TimeZoneInfo.FindSystemTimeZoneById("SA Pacific Standard Time");
        string day = Alone(Event("DTSTART:20260306T150000Z\nRRULE:FREQ=DAILY;COUNT=14"), "RECURRENCE-ID:20260308T150000Z\nDTSTART;VALUE=DATE:20260308\nBEGIN:VALARM\nACTION:DISPLAY\nTRIGGER:PT9H\nEND:VALARM");
        string own = Alone(Event("DTSTART:20260925T020000\nDURATION:PT1H\nRRULE:FREQ=WEEKLY;COUNT=5"), "RECURRENCE-ID:20261009T020000\nDTSTART:20261009T070000Z");
        var there = Read(day, bogota);
        check("Agenda zones: a time made all-day alone stays on its day in another zone, and one changed alone to a moment moves with it",
            there.Moved(Read(day, NewYork), T("2026-03-08 00:00")) == T("2026-03-08 00:00") && there.DueDay(D("2026-03-08"), T("2026-03-08 00:00")) == D("2026-03-08")
            && AgendaReminders.Next([Read(day, NewYork)], T("2026-03-08 00:00")) == T("2026-03-08 09:00")
            && Read(own, bogota).Moved(Read(own, China), T("2026-10-09 15:00")) == T("2026-10-09 02:00") && Read(own, bogota).Moved(Read(own, China), T("2026-10-02 02:00")) == T("2026-10-02 02:00"));

        // 11:30 in New York shows at 00:30 and 23:30 on the day after its clock goes forward, 14 March 2027 there.
        var twiceADay = Import(Event("DTSTART;TZID=America/New_York:20270312T113000\nRRULE:FREQ=DAILY;COUNT=5"));
        var pair = Starts(twiceADay, "2027-03-14", "2027-03-14");
        check("Agenda zones: of two times on one day the one that starts then is deleted", pair.SequenceEqual([T("2027-03-14 00:30"), T("2027-03-14 23:30")])
            && Starts(new AgendaBook(new AgendaData { Events = { twiceADay } }).SkipOccurrence("z", D("2027-03-14"), pair[1])!, "2027-03-14", "2027-03-14").SequenceEqual([pair[0]]));

        string Says(string lines, TimeZoneInfo zone) => AgendaText.Repeat(Read(Event(lines), zone).Occurrences(D("2026-08-01"), D("2026-12-31")).Last())!;
        check("Agenda zones: a day of the month or week that is not one day here is a custom repeat",
            Says("DTSTART:20260901T190000Z\nRRULE:FREQ=MONTHLY;COUNT=4", China) == "每月 2 日" && Says("DTSTART:20260928T190000Z\nRRULE:FREQ=MONTHLY;COUNT=2", China) == "按自定义规则重复"
            && Says("DTSTART;TZID=America/New_York:20261029T113000\nRRULE:FREQ=WEEKLY;BYDAY=TH,FR;COUNT=4", China) == "按自定义规则重复" && Says("DTSTART;TZID=America/New_York:20261029T113000\nRRULE:FREQ=DAILY;COUNT=4", China) == "每天"
            // New York's and London's clocks change some weeks apart.
            && Says("DTSTART;TZID=America/New_York:20260105T193000\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE", TimeZoneInfo.FindSystemTimeZoneById("Europe/London")) == "按自定义规则重复");
    }

    // An edit leaves the book and its file saying the same, whether the file is written over or made anew.
    private static void ZoneEdits(Action<string, bool> check)
    {
        (AgendaEvent Item, string File) Edit(string text, TimeZoneInfo zone, string? start = null, AgendaRepeat? repeat = null)
        {
            var read = Read(text, zone);
            var at = start is null ? read.Start : T(start);
            var made = new AgendaBook(new AgendaData { Events = { read } }).UpdateEvent("z", "改名", at, at + (read.End - read.Start), false, null, repeat ?? read.Repeat, null, repeat is null ? read.Rule : null)!;
            var file = AgendaIcsItems.Write(AgendaFileItem.Of(made), Bytes(text), zone, UtcNow);
            string Times(AgendaEvent item) => string.Join("|", item.Occurrences(D("2026-09-01"), D("2027-12-31")).Select(time => $"{time.Start:s} {time.End:s} {time.Title}"));
            foreach (var each in new[] { file, AgendaIcsItems.Write(AgendaFileItem.Of(made), null, zone, UtcNow) })
                if (Times(Read(each, zone)) != Times(made)) throw new InvalidOperationException($"the file says otherwise: {Times(made)} / {Times(Read(each, zone))}");
            return (made, file);
        }

        // A yearly rule with a day and no month is that day of every month.
        var yearly = Edit(Event("DTSTART:20260925T180000Z\nRRULE:FREQ=YEARLY;BYMONTHDAY=25;COUNT=4"), China);
        check("Agenda zones: a yearly rule by the day of the month alone is every month's, and an edit keeps it",
            Starts(yearly.Item, "2026-09-01", "2027-12-31").Select(time => time.Month).SequenceEqual([9, 10, 11, 12]) && yearly.File.Contains("RRULE:FREQ=YEARLY;BYMONTHDAY=25;COUNT=4\r\n"));

        // Moved over midnight there, a series counts the days here: its changed times keep theirs, and COUNT and UNTIL give the same last time.
        const string changes = "RECURRENCE-ID;TZID=America/New_York:20261102T113000\nSUMMARY:A\nX-OTHER:keep\nDTSTART:20261102T030000Z\nEND:VEVENT\nBEGIN:VEVENT\nUID:z\nRECURRENCE-ID;TZID=America/New_York:20261103T113000\nSUMMARY:B\nDTSTART:20261103T040000Z";
        var both = Edit(Alone(Event("DTSTART;TZID=America/New_York:20261029T113000\nRRULE:FREQ=DAILY;COUNT=8"), changes), China, "2026-10-29 02:00");
        var until = Edit(Event("DTSTART:20261022T120000Z\nRRULE:FREQ=WEEKLY;BYDAY=TH,FR;UNTIL=20261030T120000Z"), NewYork, "2026-10-22 22:00");
        var other = Edit(Event("DTSTART;TZID=America/New_York:20261207T090000\nRRULE:FREQ=WEEKLY;INTERVAL=2;BYDAY=MO;UNTIL=20261220T235959Z"), China, "2026-12-07 02:00");
        var count = Edit(Event("DTSTART;TZID=America/New_York:20261022T113000\nRRULE:FREQ=WEEKLY;BYDAY=TH,FR;COUNT=4"), China, "2026-10-23 02:00");
        check("Agenda zones: a series moved over midnight there keeps each changed time and its last time, in the book and in the file",
            both.Item.Occurrences(D("2026-10-01"), D("2026-12-31")).Where(time => time.Title is "A" or "B").Select(time => time.Title + time.Start.Day).SequenceEqual(["A2", "B3"])
            && both.File.Contains("RECURRENCE-ID:20261102T020000\r\n") && both.File.Contains("RECURRENCE-ID:20261103T020000\r\n") && both.File.Contains("X-OTHER:keep\r\n")
            && Starts(until.Item, "2026-10-01", "2026-12-31").Last() == T("2026-10-30 22:00") && Starts(other.Item, "2026-12-01", "2026-12-31").Count == 1 && count.File.Contains("UNTIL=") && !count.File.Contains("COUNT="));

        // A series at one time a day apart there, moved over midnight, is still told apart from its changed time in a third zone.
        var hawaii = Edit(Alone(Event("DTSTART:20260925T090000Z\nDURATION:PT1H\nRRULE:FREQ=DAILY;COUNT=5"), "RECURRENCE-ID:20260927T090000Z\nDTSTART:20260927T120000Z\nSUMMARY:A"), China, "2026-09-25 02:00");
        // 14:30 on 1 November is the second 01:30 in New York.
        var again = Edit(Event("DTSTART;TZID=America/New_York:20261101T100000\nDURATION:PT1H\nRRULE:FREQ=WEEKLY;COUNT=4"), China, "2026-11-01 14:30");
        check("Agenda zones: a series that takes the days here has its changed times' days written so too, and one moved to a time shown twice there keeps it",
            hawaii.File.Contains("RECURRENCE-ID:20260927T020000\r\n") && Read(hawaii.File, TimeZoneInfo.FindSystemTimeZoneById("Hawaiian Standard Time")).Changes.Single().Day == D("2026-09-27")
            && Starts(again.Item, "2026-11-01", "2026-11-08").SequenceEqual([T("2026-11-01 14:30"), T("2026-11-08 14:30")])
            && Starts(Edit(Event("DTSTART;TZID=America/New_York:20261031T200000\nDURATION:PT1H\nRRULE:FREQ=WEEKLY"), China, "2026-11-01 14:30").Item, "2026-11-01", "2026-11-08").SequenceEqual([T("2026-11-01 14:30"), T("2026-11-08 14:30")]));

        // "不重复" chosen ends a rule the editor does not show, and only then.
        var hidden = Import(Event("DTSTART:20260921T180000Z\nRRULE:FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR;COUNT=5"));
        AgendaEvent None(bool chosen) => new AgendaBook(new AgendaData { Events = { hidden } }).UpdateEvent("z", "改名", hidden.Start, hidden.End, false, null, AgendaRepeat.None, null, null, chosen)!;
        check("Agenda zones: an edit keeps a rule the editor does not show unless no repeat is chosen", None(false).Rule == hidden.Rule && None(true) is { Repeats: false, Zones: null, Kept: null });

        // Another way to repeat keeps the deleted day and the last one as they showed here, each by the clocks of its own day.
        var changed = Edit(Event("DTSTART;TZID=America/New_York:20261029T113000\nRRULE:FREQ=WEEKLY;BYDAY=TH,FR;COUNT=4\nEXDATE:20261105T163000Z"), China, repeat: AgendaRepeat.Daily).Item;
        var endless = Edit(Event("DTSTART:20260925T180000Z\nRRULE:FREQ=MONTHLY;UNTIL=99991231T235959Z"), China, repeat: AgendaRepeat.Weekly).Item;
        check("Agenda zones: a new way to repeat keeps the deleted and last days as they showed here, up to the last there is",
            changed.Skipped.Single() == D("2026-11-06") && changed.Until == D("2026-11-07") && endless.Until == DateOnly.MaxValue && Starts(endless, "2026-10-01", "2026-10-10").SequenceEqual([T("2026-10-03 02:00"), T("2026-10-10 02:00")])
            && new AgendaBook(new AgendaData { Events = { endless } }).SkipOccurrence("z", D("2026-10-03"))?.Skipped.Single() == D("2026-10-03"));

        var node = AgendaStore.Node(yearly.Item);
        node["kept"] = "BEGIN:VCALENDAR";
        check("Agenda zones: an indexed event whose zone cannot be read is not taken from the index", AgendaStore.Event(node, China) is null);
    }

    // What a new file has of the old one, to the second, and its zones in an export.
    private static void KeptFiles(Action<string, bool> check)
    {
        // 05:30 UTC is the first 01:30 of 1 November in New York.
        string[] hourly = ["DTSTART:20261101T053000Z", "DTEND:20261101T073000Z", "RRULE:FREQ=HOURLY;COUNT=6", "EXDATE:20261101T063000Z"];
        string[] seconds = ["DTSTART:20270104T090037Z", "DURATION:PT1H", "RRULE:FREQ=YEARLY;BYWEEKNO=1", "EXDATE:20280103T090037Z"];
        bool Same(string[] lines, TimeZoneInfo zone) => AgendaIcsItems.Write(AgendaFileItem.Of(Read(Event(string.Join("\n", lines)), zone)), null, zone, UtcNow) is var file && lines.All(line => file.Contains(line + "\r\n"));
        var blank = Import(Event("DTSTART:20270104T090000Z\nRRULE:FREQ=YEARLY;BYWEEKNO=1").Replace("UID:z", "UID:"));
        check("Agenda rules: a new file has the start its deleted times go by, to the second, and the Id given to an event without one",
            Same(hourly, NewYork) && Same(seconds, China) && Same([hourly[0], "DTEND:20261101T054530Z", hourly[2]], NewYork) && Same(["DTSTART:20261101T054500Z", "DTEND:20261101T061500Z", hourly[2]], NewYork)
            && Same([seconds[0], "DURATION:PT30S", seconds[2]], China) && Import(New(blank)).Id == blank.Id && blank.Id.Length > 0);

        static string Zone(string name, string offset) => $"BEGIN:VTIMEZONE\nTZID:{name}\nBEGIN:STANDARD\nDTSTART:19700101T000000\nTZOFFSETFROM:{offset}\nTZOFFSETTO:{offset}\nEND:STANDARD\nEND:VTIMEZONE\n";
        const string rule = "DTSTART;TZID=Office:20270104T090000\nRRULE:FREQ=YEARLY;BYWEEKNO=1";
        AgendaEvent Named(string id, string text) => Import(text.Replace("UID:z", "UID:" + id));
        // The second file has an "Office 2" of its own; the third has the second's "Office".
        List<AgendaEvent> items = [Named("a", Event(rule, Zone("Office", "+0300"))),
            Named("b", Event(rule + "\nRDATE;TZID=Office 2:20270201T090000", Zone("Office", "+0500") + Zone("Office 2", "+0700"))), Named("c", Event(rule, Zone("Office", "+0500")))];
        var export = AgendaIcsItems.Export(new AgendaData { Events = [.. items] }, China, UtcNow);
        check("Agenda rules: an export has each zone once under a name of its own, and each time in its zone",
            AgendaIcsItems.Import(Encoding.UTF8.GetBytes(export), China).Events.Select(each => each.Start).SequenceEqual(items.Select(each => each.Start))
            && export.Split("BEGIN:VTIMEZONE").Length == 4 && export.Contains("DTSTART;TZID=Office 3:20270104T090000\r\n") && export.Contains("RDATE;TZID=Office 2:20270201T090000\r\n"));
    }
}
