using System.Globalization;
using System.Text.Json;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

// The planner month's calendars, festivals, breaks and first day of a week, and what each follows from the time zone's country.
static class AgendaLocaleTests
{
    private static DateOnly D(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static void Run(Action<string, bool> check)
    {
        string language = Loc.Language;
        try
        {
            Loc.Use(Loc.Chinese);
            Calendars(check);
            Festivals(check);
            Countries(check);
            Settings(check);
            Shown(check);
        }
        finally
        {
            // The locale is one for the whole process: back to a Gregorian month from Monday with nothing under it.
            AgendaLocale.Use(new DeckSettings { AgendaWeekStart = AgendaWeekStart.Monday, AgendaMainCalendar = AgendaMainCalendar.Gregorian, AgendaSecondCalendar = AgendaSecondCalendar.None, AgendaHolidays = false }, "");
            Loc.Use(language);
        }
    }

    private static void Calendars(Action<string, bool> check)
    {
        check("Planner calendars: lunar leap month and the month after it, Persian new year, Buddhist year, Hebrew leap year's second Adar, and dates outside a calendar's tables",
            CalendarSystems.Of(D("2025-07-25"), CalendarSystem.Chinese) == new CalendarDate(2025, 6, 1, true) && CalendarSystems.Of(D("2025-08-23"), CalendarSystem.Chinese) == new CalendarDate(2025, 7, 1)
            && CalendarSystems.Of(D("2027-03-20"), CalendarSystem.Persian) == new CalendarDate(1405, 12, 29) && CalendarSystems.Of(D("2027-03-21"), CalendarSystem.Persian) == new CalendarDate(1406, 1, 1)
            && CalendarSystems.Of(D("2026-11-11"), CalendarSystem.Buddhist) == new CalendarDate(2569, 11, 11)
            && CalendarSystems.Full(D("2027-03-23"), CalendarSystem.Hebrew) == "希伯来历5787年亚达二月14日"
            // A month .NET's table begins a day late, on both sides of each end.
            && CalendarSystems.Of(D("2057-09-27"), CalendarSystem.Chinese) == new CalendarDate(2057, 8, 29) && CalendarSystems.Of(D("2057-09-28"), CalendarSystem.Chinese) == new CalendarDate(2057, 9, 1)
            && CalendarSystems.Of(D("2057-10-27"), CalendarSystem.Chinese) == new CalendarDate(2057, 9, 30) && CalendarSystems.Of(D("2057-10-28"), CalendarSystem.Chinese) == new CalendarDate(2057, 10, 1)
            && CalendarSystems.Of(new DateOnly(2101, 12, 31), CalendarSystem.Chinese) is null && CalendarSystems.Of(new DateOnly(2100, 1, 1), CalendarSystem.Islamic) is null);
        check("Planner calendars: Persian months step across the year, and both ends of the range stay in place",
            CalendarSystems.MonthStart(D("2027-03-20"), CalendarSystem.Persian) == D("2027-02-20") && CalendarSystems.AddMonths(D("2027-02-20"), 1, CalendarSystem.Persian) == D("2027-03-21")
            && CalendarSystems.AddMonths(D("2027-03-21"), -1, CalendarSystem.Persian) == D("2027-02-20")
            && CalendarSystems.AddMonths(new DateOnly(9999, 12, 1), 1, CalendarSystem.Gregorian) == new DateOnly(9999, 12, 1)
            && CalendarSystems.MonthStart(DateOnly.MinValue, CalendarSystem.Persian) == DateOnly.MinValue);
        check("Planner calendars: a month by its year and number, and none past either end of the years to choose from",
            CalendarSystems.MonthFirst(1900, 1, CalendarSystem.Gregorian) == new DateOnly(1900, 1, 1) && CalendarSystems.MonthFirst(2100, 12, CalendarSystem.Gregorian) == new DateOnly(2100, 12, 1)
            && CalendarSystems.MonthFirst(1899, 12, CalendarSystem.Gregorian) is null && CalendarSystems.MonthFirst(2101, 1, CalendarSystem.Gregorian) is null
            && CalendarSystems.MonthFirst(2570, 2, CalendarSystem.Buddhist) == D("2027-02-01") && CalendarSystems.MonthFirst(1406, 1, CalendarSystem.Persian) == D("2027-03-21")
            && CalendarSystems.MonthFirst(1278, 1, CalendarSystem.Persian) is null && CalendarSystems.MonthFirst(1278, 12, CalendarSystem.Persian)?.Year == 1900
            && CalendarSystems.MonthFirst(9999, 1, CalendarSystem.Persian) is null);
        check("Planner calendars: what stands under a date names the month on its first day, and the first day shown for Gregorian dates",
            CalendarSystems.Under(D("2025-07-25"), CalendarSystem.Chinese, false) == "闰六月" && CalendarSystems.Under(D("2025-08-13"), CalendarSystem.Chinese, false) == "二十"
            && CalendarSystems.Under(D("2025-08-14"), CalendarSystem.Chinese, false) == "廿一"
            && CalendarSystems.Under(D("2027-03-20"), CalendarSystem.Gregorian, true) == "3/20" && CalendarSystems.Under(D("2027-03-20"), CalendarSystem.Gregorian, false) == "20");
        // The spring equinox of 2026 is at 22:46 in China and the winter solstice of 2027 at 10:42. Minor Heat of 2045 is minutes after
        // midnight and the spring equinox of 2051 minutes before it.
        check("Solar terms: on the day in China's time and only on that day, near midnight too",
            SolarTerms.Name(D("2045-07-06")) is null && SolarTerms.Name(D("2045-07-07")) == "小暑" && SolarTerms.Name(D("2051-03-20")) == "春分" && SolarTerms.Name(D("2051-03-21")) is null &&
            SolarTerms.Name(D("2026-03-20")) == "春分" && SolarTerms.Name(D("2026-03-21")) is null && SolarTerms.Name(D("2026-04-05")) == "清明" && SolarTerms.Name(D("2027-12-22")) == "冬至");
    }

    private static void Festivals(Action<string, bool> check)
    {
        var china = HolidayCalendar.Read(["CN"]);
        string Names(HolidayCalendar calendar, string day) => string.Join("、", calendar.On(D(day)).Select(festival => festival.Name));
        check("Festivals: China's eve, new year and Qingming, two on one day, and a day without any",
            Names(china, "2026-02-16") == "除夕" && Names(china, "2026-02-17") == "春节" && Names(china, "2026-04-05").StartsWith("清明", StringComparison.Ordinal)
            && Names(china, "2031-10-01") is "中秋节、国庆节" or "国庆节、中秋节" && Names(china, "2026-02-24").Length == 0);
        check("Festivals: breaks count from the first day off, make-up workdays are not part of them, and a year without a notice has none",
            china.Break(D("2026-02-14")) is { Off: false, Festival: "春节" } && china.Break(D("2026-02-15")) is { Off: true, Index: 1, Count: 9 } && china.Break(D("2026-02-23")) is { Off: true, Index: 9, Count: 9 }
            && china.Break(D("2020-01-19")) is { Off: false } && china.Break(D("2020-02-02")) is { Off: true, Index: 10 } && china.Break(D("2020-02-03")) is null
            && china.Break(D("2026-02-24")) is null && china.Break(D("2031-10-01")) is null);
        var far = HolidayCalendar.Read(["US"]);
        check("Festivals: the first and last years of the file and none outside it, China's in any year",
            Names(far, "2020-11-26") == "感恩节" && Names(far, "2050-12-25") == "圣诞节" && Names(far, "2019-12-25").Length == 0 && Names(far, "2051-12-25").Length == 0
            && Names(china, "2060-10-01").Contains("国庆节") && china.Break(D("2020-01-24")) is { Off: true, Index: 1 });
        var britain = HolidayCalendar.Read(["GB"]);
        check("Festivals: one that only parts of a country keep is there and marked, one of the whole country is not marked",
            britain.On(D("2026-04-06")) is [{ Chinese: "复活节星期一", InParts: [{ Code: "GB" }] }] && britain.On(D("2026-04-03")) is [{ InParts: [] }] && Names(HolidayCalendar.Read(["MY"]), "2026-11-08").Contains("排灯节")
            // Every state of Australia keeps the first; half of Switzerland's cantons, its cities not counted, keep the second.
            && HolidayCalendar.Read(["AU"]).On(D("2025-01-27")) is [{ Chinese: "澳大利亚日", InParts: [] }] && HolidayCalendar.Read(["CH"]).On(D("2026-11-01")) is [{ Chinese: "诸圣节", InParts: [{ Code: "CH" }] }]);
        var taiwan = HolidayCalendar.Read(["TW"]);
        check("Festivals: Taiwan's two days before the new year and the day off in lieu of whichever was on a weekend; Hong Kong's day in lieu is named once",
            Names(taiwan, "2026-02-15") == "小年夜" && Names(taiwan, "2026-02-16") == "除夕" && Names(taiwan, "2026-02-20") == "小年夜补休" && Names(taiwan, "2030-02-06") == "除夕补休"
            && Names(taiwan, "2033-02-03") == "小年夜补休" && Names(taiwan, "2033-02-04") == "除夕补休" && Names(taiwan, "2025-01-28") == "除夕" && Names(HolidayCalendar.Read(["HK"]), "2028-10-02") == "国庆日补休");
        var both = HolidayCalendar.Read(["CN", "US"]);
        check("Festivals: several regions, a festival of both named once, unknown codes, and no China breaks without China",
            Names(both, "2026-11-26") == "感恩节" && Names(both, "2026-01-01") == "元旦" && Names(both, "2026-02-14") == "情人节"
            && HolidayCalendar.Read(["ZZ"]).On(D("2026-01-01")).Count == 0 && HolidayCalendar.Read(["US"]).Break(D("2026-02-17")) is null);
    }

    private static void Countries(Action<string, bool> check)
    {
        static string Country(string zone, string region) => AgendaLocale.CountryOf(TimeZoneInfo.FindSystemTimeZoneById(zone), region);
        check("Planner country: the zone's own, the Windows region where the zone is used there, and the region for a zone of no country",
            Country("China Standard Time", "CN") == "CN" && Country("China Standard Time", "HK") == "HK" && Country("China Standard Time", "US") == "CN" && Country("China Standard Time", "") == "CN"
            && Country("Eastern Standard Time", "CA") == "CA" && Country("Iran Standard Time", "CN") == "IR" && Country("UTC", "DE") == "DE" && Country("UTC", "") == ""
            // Zones Windows knows by a city's old name.
            && Country("India Standard Time", "") == "IN" && Country("Nepal Standard Time", "") == "NP" && Country("FLE Standard Time", "") == "UA");
        check("Planner country: first day of a week, month calendar and the calendar under the dates; the same calendar twice shows once",
            AgendaLocale.WeekStartOf(AgendaWeekStart.Region, "CN") == DayOfWeek.Monday && AgendaLocale.WeekStartOf(AgendaWeekStart.Region, "US") == DayOfWeek.Sunday
            && AgendaLocale.WeekStartOf(AgendaWeekStart.Region, "IR") == DayOfWeek.Saturday && AgendaLocale.WeekStartOf(AgendaWeekStart.Region, "") == DayOfWeek.Monday && AgendaLocale.WeekStartOf(AgendaWeekStart.Sunday, "IR") == DayOfWeek.Sunday
            && AgendaLocale.MainOf(AgendaMainCalendar.Region, "IR") == CalendarSystem.Persian && AgendaLocale.MainOf(AgendaMainCalendar.Region, "TH") == CalendarSystem.Buddhist && AgendaLocale.MainOf(AgendaMainCalendar.Gregorian, "IR") == CalendarSystem.Gregorian
            && AgendaLocale.SecondOf(AgendaSecondCalendar.Region, "CN", CalendarSystem.Gregorian) == CalendarSystem.Chinese && AgendaLocale.SecondOf(AgendaSecondCalendar.Region, "US", CalendarSystem.Gregorian) is null
            && AgendaLocale.SecondOf(AgendaSecondCalendar.Region, "IR", CalendarSystem.Persian) == CalendarSystem.Gregorian && AgendaLocale.SecondOf(AgendaSecondCalendar.Region, "IR", CalendarSystem.Gregorian) == CalendarSystem.Persian
            && AgendaLocale.SecondOf(AgendaSecondCalendar.Persian, "IR", CalendarSystem.Persian) is null && AgendaLocale.SecondOf(AgendaSecondCalendar.None, "CN", CalendarSystem.Gregorian) is null);
    }

    private static void Settings(Action<string, bool> check)
    {
        var defaults = new DeckSettings();
        var older = SettingsMigrations.Read("""{"AppVersion":"1.4.0"}""");
        var sunday = SettingsMigrations.Read("""{"AppVersion":"1.4.0","AgendaWeekStart":1}""");
        var saved = new DeckSettings { AgendaMainCalendar = AgendaMainCalendar.Persian, AgendaSecondCalendar = AgendaSecondCalendar.None, AgendaHolidays = false, AgendaHolidayRegions = [] };
        var back = SettingsMigrations.Read(JsonSerializer.Serialize(saved));
        var odd = new DeckSettings { AgendaMainCalendar = (AgendaMainCalendar)9, AgendaSecondCalendar = (AgendaSecondCalendar)99, AgendaHolidayRegions = ["us", "US", "", "abc", null!] };
        odd.Normalize();
        var copy = odd.Copy(); copy.AgendaHolidayRegions.Clear();
        check("Planner calendar settings: new users follow the region, earlier users keep Gregorian weeks as they were, round trip with no region, normalize, and an independent copy",
            defaults is { AgendaMainCalendar: AgendaMainCalendar.Region, AgendaSecondCalendar: AgendaSecondCalendar.Region, AgendaHolidays: true, AgendaHolidayRegions: [""] }
            && older is { AgendaMainCalendar: AgendaMainCalendar.Gregorian, AgendaWeekStart: AgendaWeekStart.Monday, AgendaHolidays: true, AgendaHolidayRegions: [""] } && sunday.AgendaWeekStart == AgendaWeekStart.Sunday
            && back is { AgendaMainCalendar: AgendaMainCalendar.Persian, AgendaSecondCalendar: AgendaSecondCalendar.None, AgendaHolidays: false, AgendaHolidayRegions: [], AgendaWeekStart: AgendaWeekStart.Region }
            && odd is { AgendaMainCalendar: AgendaMainCalendar.Region, AgendaSecondCalendar: AgendaSecondCalendar.Region, AgendaHolidayRegions: ["US", ""] }
            && !Profiles.IsProfileKey(nameof(DeckSettings.AgendaMainCalendar)) && !Profiles.IsProfileKey(nameof(DeckSettings.AgendaHolidayRegions)));
    }

    private static void Shown(Action<string, bool> check)
    {
        AgendaLocale.Use(new DeckSettings { AgendaMainCalendar = AgendaMainCalendar.Gregorian, AgendaSecondCalendar = AgendaSecondCalendar.Chinese, AgendaHolidayRegions = ["CN"] }, "");
        var china = AgendaLocale.Current;
        check("Planner month: a festival goes before a solar term, a term before the lunar day; the title names a make-up workday",
            china.Under(D("2026-02-17"), false) == new AgendaUnder("春节", AgendaUnderKind.Festival) && china.Under(D("2026-02-18"), false) == new AgendaUnder("雨水", AgendaUnderKind.Term)
            && china.Under(D("2026-02-19"), false) == new AgendaUnder("初三", AgendaUnderKind.Date) && china.Festivals(D("2026-02-28")) == "补班" && china.Festivals(D("2026-02-19")) is null);

        // Easter Monday is all of Germany's and parts of the United Kingdom's.
        string Told(params string[] regions)
        {
            AgendaLocale.Use(new DeckSettings { AgendaMainCalendar = AgendaMainCalendar.Gregorian, AgendaSecondCalendar = AgendaSecondCalendar.None, AgendaHolidayRegions = [.. regions] }, "");
            return AgendaLocale.Current.Details(D("2026-04-06")) ?? "";
        }
        check("Planner day's details: what only parts of a country keep is said of that country, whichever region comes first",
            Told("GB") == "复活节星期一\n复活节星期一：仅部分地区" && Told("DE") == "复活节星期一" && Told("GB", "DE") == "复活节星期一\n复活节星期一：英国仅部分地区" && Told("DE", "GB") == Told("GB", "DE"));

        AgendaLocale.Use(new DeckSettings { AgendaMainCalendar = AgendaMainCalendar.Persian, AgendaSecondCalendar = AgendaSecondCalendar.None, AgendaHolidays = false }, "");
        var persian = AgendaLocale.Current;
        string words = AgendaText.Month(D("2027-03-21")) + "|" + AgendaText.Date(D("2027-03-21"), D("2027-03-22")) + "|" + AgendaText.Date(D("2027-03-21"), D("2027-03-20"))
            + "|" + ClockDates.Text(new DateTime(2027, 3, 21), ClockDateFormat.YearDash, ClockWeekday.Hidden, false);
        Loc.Use(Loc.English);
        string english = AgendaText.Month(D("2027-03-21")) + "|" + AgendaText.Date(D("2027-03-21"), D("2027-03-20")) + "|" + ClockDates.Text(new DateTime(2027, 3, 21), ClockDateFormat.MonthDayWords, ClockWeekday.Hidden, true);
        Loc.Use(Loc.Chinese);
        check("Planner dates in the Persian calendar: month, day with and without the year, the clock's date; nothing under the dates and a new generation",
            words == "1406年1月|1月1日|1406年1月1日|1406-01-01" && english == "Farvardin 1406|1 Farvardin 1406|1 Farvardin" && !persian.HasUnder && china.HasUnder && persian.Generation > china.Generation);

        check("Planner month's room: wider only with something under the dates, and a higher week only where the page is high enough",
            AgendaCalendar.WideColumns(760, true).Month == 294 && AgendaCalendar.WideColumns(760).Month == 238 && AgendaCalendar.WideColumns(AgendaCalendar.WideWidth, true) == AgendaCalendar.WideColumns(AgendaCalendar.WideWidth)
            && AgendaCalendar.WeekHeightFor(1000, true) == AgendaCalendar.UnderWeekHeight && AgendaCalendar.WeekHeightFor(1000, false) == AgendaCalendar.WeekHeight && AgendaCalendar.WeekHeightFor(AgendaCalendar.NarrowHeight, true) == AgendaCalendar.WeekHeight);
    }
}
