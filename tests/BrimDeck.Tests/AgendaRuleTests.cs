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
}
