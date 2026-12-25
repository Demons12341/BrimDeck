using System.Globalization;
using System.Text;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;
using BrimDeck.Core.Notices;
using BrimDeck.Protocol;

// The time zone chosen in the settings (DeckTime): the setting itself, what is shown and counted by it, the planner's files read
// again in it, and the settings' list of zones.
static class TimeZoneTests
{
    private const string Tokyo = "Tokyo Standard Time", Hawaii = "Hawaiian Standard Time", Pacific = "Pacific Standard Time";
    // 23 December 23:30 in Tokyo and 04:30 the same day in Hawaii: the days differ after half an hour.
    private static readonly DateTimeOffset Evening = new(2026, 12, 23, 14, 30, 0, TimeSpan.Zero);

    public static void Run(string root, Action<string, bool> check)
    {
        string language = Loc.Language;
        Loc.Use(Loc.Chinese);
        try
        {
            Setting(check);
            Times(check);
            Days(check);
            LastSeen(root, check);
            Words(check);
            Planner(Path.Combine(root, "agenda-zone"), check);
            Unwritten(Path.Combine(root, "agenda-zone-unwritten"), check);
            Reminders(check);
            List(check);
        }
        finally { DeckTime.Use(""); Loc.Use(language); }
    }

    private static void Setting(Action<string, bool> check)
    {
        var old = SettingsMigrations.Read("""{"AppVersion":"1.3.1"}""");
        var chosen = new DeckSettings { TimeZone = Tokyo };
        check("Time zone setting: follows Windows by default and for an unknown or blank id, round-trips, and is shared across profiles",
            old.TimeZone == "" && SettingsMigrations.Read(JsonSerializer.Serialize(chosen)).TimeZone == Tokyo
            && SettingsMigrations.Read("""{"AppVersion":"1.3.1","TimeZone":"Nowhere Standard Time"}""").TimeZone == ""
            && SettingsMigrations.Read("""{"AppVersion":"1.3.1","TimeZone":null}""").TimeZone == "" && DeckTime.Normalize("  ") == ""
            && !Profiles.IsProfileKey(nameof(DeckSettings.TimeZone)));
    }

    private static void Times(Action<string, bool> check)
    {
        DeckTime.Use("Nowhere Standard Time");
        bool follows = DeckTime.Zone.Id == TimeZoneInfo.Local.Id && Evening.Wall() == Evening.LocalDateTime;
        DeckTime.Use(Tokyo);
        bool tokyo = Evening.Wall() == new DateTime(2026, 12, 23, 23, 30, 0) && Evening.Here() == Evening && DeckTime.Moment(Evening.Wall()) == Evening;
        DeckTime.Use(Pacific);
        // 8 March 2026: 02:00 to 03:00 is skipped. 1 November: 01:30 comes twice.
        var skipped = DeckTime.Moment(new DateTime(2026, 3, 8, 2, 30, 0));
        var twice = DeckTime.Moment(new DateTime(2026, 11, 1, 1, 30, 0));
        check("Time zone: an unknown id follows Windows, a chosen one converts both ways, and a skipped hour gives the next and a repeated one its first moment",
            follows && tokyo && skipped == new DateTimeOffset(2026, 3, 8, 3, 30, 0, TimeSpan.FromHours(-7)) && twice == new DateTimeOffset(2026, 11, 1, 1, 30, 0, TimeSpan.FromHours(-7)));
    }

    private static void Days(Action<string, bool> check)
    {
        TokenEntry Entry(DateTimeOffset time) => new("k" + time.Ticks, time, "m", 1, 0, 0, 0, 0);
        var entries = new[] { Entry(Evening), Entry(Evening.AddHours(1)) };
        var day = new DateTime(2026, 12, 23);
        long[] Count() => [.. UsageTrend.Days(entries, new UsageDateRange(day, day.AddDays(1)), _ => new CostSummary(0, 0, 0, 0)).Select(point => point.Tokens)];
        DeckTime.Use(Tokyo);
        var tokyo = Count();
        bool today = TrafficPeriods.Start(TrafficPeriod.Today, Evening.AddHours(1)) == new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.FromHours(9));
        DeckTime.Use(Hawaii);
        check("Time zone: usage by day and today's traffic are split at the chosen zone's midnight",
            tokyo is [1, 1] && Count() is [2, 0] && today
            && TrafficPeriods.Start(TrafficPeriod.Today, Evening.AddHours(1)) == new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.FromHours(-10)));
    }

    // In Cuba midnight of 1 November 2026 comes twice: at 04:00 and 05:00 UTC.
    private static void LastSeen(string root, Action<string, bool> check)
    {
        var night = new DateTimeOffset(2026, 11, 1, 4, 30, 0, TimeSpan.Zero);
        var cuba = TimeZoneInfo.FindSystemTimeZoneById("Cuba Standard Time");
        var midnight = new DateTimeOffset(2026, 11, 1, 4, 0, 0, TimeSpan.Zero);
        check("Time zone: a day whose midnight comes twice starts at the first one",
            DeckTime.Moment(new DateTime(2026, 11, 1), cuba) == midnight && TrafficPeriods.Start(TrafficPeriod.Today, night, cuba) == midnight
            && TrafficPeriods.Start(TrafficPeriod.Today, night.AddHours(1), cuba) == midnight);

        var path = Path.Combine(root, "last-seen-zone.json");
        var settings = new DeckSettings { Apps = [new AppEntry { QuotaSource = ProviderId.Claude, UsageSource = ProviderId.Claude }] };
        settings.Normalize();
        ProviderSnapshot Read(bool usage) => new(ProviderId.Claude)
        {
            LiveQuota = true, UsageAvailable = usage, Metrics = [new UsageMetric(MetricKind.Percent, "5h") { Id = "five", Percent = 40 }],
            Entries = usage ? [new TokenEntry("k", Evening, "m", 1, 0, 0, 0, 0)] : []
        };
        UsageLastSeen Store() => new(path, () => Evening.AddHours(1));
        bool Has(UsageLastSeen store, bool usage) => store.Load(settings) is [{ Metrics.Count: 1 } only] && only.UsageAvailable == usage && only.Entries.Count == (usage ? 1 : 0);
        DeckTime.Use(Tokyo);
        var running = Store();
        running.Save([Read(true)], settings);
        bool same = Has(Store(), true);
        DeckTime.Use(Hawaii);
        bool other = Has(Store(), false);
        // The totals could not be read after the change: the ones kept in the old zone are not carried on.
        running.Save([Read(false)], settings);
        bool carried = Has(Store(), false);
        // A file of an earlier version was split in Windows' zone.
        DeckTime.Use("");
        Store().Save([Read(true)], settings);
        File.WriteAllText(path, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path), @",""Zone"":""[^""]*""|""Zone"":""[^""]*"",", ""));
        bool old = !File.ReadAllText(path).Contains("Zone") && Has(Store(), true);
        DeckTime.Use(TimeZoneInfo.Local.Id == Hawaii ? Tokyo : Hawaii);
        check("Time zone: the kept usage by day is dropped in another zone, its quotas stay, and an older file counts as Windows' zone",
            same && other && carried && old && Has(Store(), false));
    }

    private static void Words(Action<string, bool> check)
    {
        var later = Evening.AddHours(2);
        DeckTime.Use(Tokyo);
        bool tokyo = NoticeText.Relative(Evening, later) == "昨天 23:30" && Shelf.When(Evening, later) == "昨天";
        var message = new NoticeMessage { Type = NoticeTypes.Notify, Kind = NoticeTimes.Event, Title = "开会", At = "08:00" };
        var start = NoticeIntake.FromPipe(message, Evening).Timing?.StartsAt;
        DeckTime.Use(Hawaii);
        bool hawaii = NoticeText.Relative(Evening, later) == "04:30" && Shelf.When(Evening, later) == "04:30";
        check("Time zone: row times and a sender's clock time are in the chosen zone",
            tokyo && hawaii && start == new DateTimeOffset(2026, 12, 24, 8, 0, 0, TimeSpan.FromHours(9))
            && NoticeIntake.FromPipe(message, Evening).Timing?.StartsAt == new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.FromHours(-10)));

        // A calendar program words its reminder in Windows' zone; a chat's times are taken as said.
        var china = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); var tokyoZone = TimeZoneInfo.FindSystemTimeZoneById(Tokyo);
        Notice Made(NoticeTiming? timing) => new()
        { Origin = NoticeOrigin.Windows, AppKey = "windows:Outlook", AppName = "Outlook", Title = "评审会", Body = "12月24日 15:00", CreatedAt = Evening, ReceivedAt = Evening, Timing = timing };
        var reminder = NoticeAgenda.Read(Made(new NoticeTiming { Kind = NoticeTimeKind.Event, StartsAt = new DateTimeOffset(2026, 12, 24, 15, 0, 0, TimeSpan.FromHours(8)) }), tokyoZone, system: china);
        var said = NoticeAgenda.Read(Made(null), tokyoZone, system: china);
        check("Time zone: a calendar reminder is offered once, converted; a time in a message stays as written",
            reminder.Times is [{ FromReminder: true, Moment.Start: var converted }] && converted == new DateTime(2026, 12, 24, 16, 0, 0)
            && said.Times is [{ Moment.Start: var written }] && written == new DateTime(2026, 12, 24, 15, 0, 0));
    }

    private static void Planner(string data, Action<string, bool> check)
    {
        var china = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); var tokyo = TimeZoneInfo.FindSystemTimeZoneById(Tokyo);
        var now = new DateTime(2026, 12, 23, 10, 0, 0);
        var folder = new AgendaFolder(data);
        var ledger = new AgendaLedger();
        var book = new AgendaBook();
        book.MergeLoaded(ledger.Load(folder.Open(now, china, now)));
        var own = book.AddEvent("站会", new DateTime(2026, 12, 24, 8, 0, 0), new DateTime(2026, 12, 24, 8, 30, 0), false, now)!;
        var ops = ledger.Plan(book.Snapshot()).Ops;
        ledger.Done(ops, folder.Apply(ops, null, china, now));
        Directory.CreateDirectory(Path.Combine(folder.RootPath, "work"));
        void Put(string name, string start) => File.WriteAllText(Path.Combine(folder.RootPath, "work", name + ".ics"),
            $"BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:x\r\nBEGIN:VEVENT\r\nUID:{name}\r\nSUMMARY:{name}\r\nDTSTART{start}\r\nDURATION:PT1H\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n", new UTF8Encoding(false));
        Put("utc", ":20261224T000000Z"); Put("zoned", ";TZID=Asia/Shanghai:20261224T233000");
        ledger.Merge(folder.Scan(china), book);
        DateTime Start(string id) => book.FindEvent(id)!.Start;
        bool before = Start("utc") == new DateTime(2026, 12, 24, 8, 0, 0) && Start("zoned") == new DateTime(2026, 12, 24, 23, 30, 0);
        bool plain = folder.Scan(tokyo).Changed.Count == 0;
        ledger.Merge(folder.Scan(tokyo, all: true), book);
        bool after = Start("utc") == new DateTime(2026, 12, 24, 9, 0, 0) && Start("zoned") == new DateTime(2026, 12, 25, 0, 30, 0) && Start(own.Id) == own.Start;
        // Edited in the new zone, another program's event keeps its moment.
        var edited = book.FindEvent("zoned")!;
        book.UpdateEvent("zoned", "改名", edited.Start, edited.End, false, null);
        ops = ledger.Plan(book.Snapshot()).Ops;
        folder.Apply(ops, null, tokyo, now);
        string file = File.ReadAllText(Path.Combine(folder.RootPath, "work", "zoned.ics"));
        check("Time zone: the planner's own times stay, other programs' are converted once all files are read again, and an edit keeps their moment",
            before && plain && after && ops.Count == 1 && file.Contains("SUMMARY:改名") && file.Contains("DTSTART;TZID=Asia/Shanghai:20261224T233000"));
    }

    // An event changed here whose file cannot be written.
    private static void Unwritten(string data, Action<string, bool> check)
    {
        var china = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time");
        var now = new DateTime(2026, 12, 23, 10, 0, 0);
        var folder = new AgendaFolder(data);
        var ledger = new AgendaLedger();
        var book = new AgendaBook();
        book.MergeLoaded(ledger.Load(folder.Open(now, china, now)));
        var item = book.AddEvent("站会", new DateTime(2026, 12, 24, 8, 0, 0), null, false, now)!;
        bool added = ledger.Unwritten(book);
        var ops = ledger.Plan(book.Snapshot()).Ops;
        bool underWay = ledger.Unwritten(book);
        ledger.Done(ops, folder.Apply(ops, null, china, now));
        bool written = !ledger.Unwritten(book);
        var file = Path.Combine(folder.RootPath, ops[0].Path);
        File.SetAttributes(file, FileAttributes.ReadOnly);
        book.UpdateEvent(item.Id, "改名", item.Start, item.End, false, null);
        ops = ledger.Plan(book.Snapshot()).Ops;
        ledger.Done(ops, folder.Apply(ops, null, china, now));
        File.SetAttributes(file, FileAttributes.Normal);
        bool failed = ledger.Unwritten(book);
        ops = ledger.Plan(book.Snapshot()).Ops;
        ledger.Done(ops, folder.Apply(ops, null, china, now));
        bool after = !ledger.Unwritten(book);
        book.RemoveEvent(item.Id);
        check("Time zone: the planner knows a change that is not written, under way, failed or a removal",
            added && underWay && written && failed && after && ledger.Unwritten(book));
        // A file in use while all are read again is read by the next scan.
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None)) check("Time zone: a file in use as all are read again is tried again", folder.Scan(china, all: true) is { Retry: true, Changed.Count: 0 });
        check("Time zone: the next scan reads it", folder.Scan(china) is { Retry: false, Changed.Count: 1 });
    }

    // A notice given in China for 24 December 08:00, looked up after a change to Tokyo.
    private static void Reminders(Action<string, bool> check)
    {
        var china = TimeZoneInfo.FindSystemTimeZoneById("China Standard Time"); var tokyo = TimeZoneInfo.FindSystemTimeZoneById(Tokyo);
        var start = new DateTime(2026, 12, 24, 8, 0, 0);
        var given = DeckTime.Moment(start, china);
        var book = new AgendaBook();
        var item = book.AddEvent("站会", start, null, false, start)!;
        DateTime? Found(DateTime now, TimeZoneInfo zone, DateTimeOffset? startsAt) => AgendaReminders.Find(book.UpdateEvent(item.Id, "站会", now, now.AddHours(1), false, null), start, startsAt, zone)?.Start;
        check("Time zone: a reminder's notice finds its event where it stayed, where it moved with its moment, and not where the user moved it",
            Found(start, tokyo, given) == start && Found(start.AddHours(1), tokyo, given) == start.AddHours(1) && Found(start.AddHours(1), china, given) is null
            && Found(start.AddHours(4), tokyo, given) is null && Found(start.AddHours(1), tokyo, null) is null && AgendaReminders.Find(null, start, given, tokyo) is null);
    }

    private static void List(Action<string, bool> check)
    {
        var chinese = TimeZoneList.Read(CultureInfo.GetCultureInfo(Loc.Chinese));
        var all = chinese.All(Evening);
        string[] Ids(string text) => [.. chinese.Find(text, Evening).Select(entry => entry.Id)];
        check("Time zone list: ordered by the offset at present, and found by city, id and offset",
            all.Zip(all.Skip(1)).All(pair => pair.First.Offset(Evening) <= pair.Second.Offset(Evening)) && all.All(entry => entry.Name.Length > 0 && !entry.Name.StartsWith("(UTC"))
            && Ids("纽约") is ["Eastern Standard Time"] && Ids(" new york ") is ["Eastern Standard Time"] && Ids("上海") is ["China Standard Time"] && Ids("tokyo")[0] == Tokyo
            && Ids("+9").Contains(Tokyo) && chinese.Find("+9", Evening).All(entry => entry.Offset(Evening) == TimeSpan.FromHours(9)) && Ids("没有这个地方").Length == 0 && Ids("").Length == all.Count
            && TimeZoneList.Label(Tokyo, CultureInfo.GetCultureInfo(Loc.English), Evening)!.StartsWith("UTC+09:00") && TimeZoneList.Label("Nowhere", CultureInfo.InvariantCulture, Evening) is null);
        check("Time zone offset: signed hours, minutes and prefixes are read; unsigned, too large and broken ones are not",
            TimeZoneList.ParseOffset("+9") == TimeSpan.FromHours(9) && TimeZoneList.ParseOffset("utc -5") == TimeSpan.FromHours(-5) && TimeZoneList.ParseOffset("GMT+5:30") == new TimeSpan(5, 30, 0)
            && TimeZoneList.ParseOffset("-0330") == -new TimeSpan(3, 30, 0) && TimeZoneList.ParseOffset("+14") == TimeSpan.FromHours(14)
            && new[] { "", "9", "+", "+15", "+5:3", "+5:60", "+1:2:3", "北京" }.All(text => TimeZoneList.ParseOffset(text) is null)
            && TimeZoneList.OffsetText(-new TimeSpan(3, 30, 0)) == "UTC-03:30" && TimeZoneList.OffsetText(TimeSpan.Zero) == "UTC+00:00");
    }
}
