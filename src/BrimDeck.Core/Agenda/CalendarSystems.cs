using System.Collections.Concurrent;
using System.Globalization;

namespace BrimDeck.Core.Agenda;

// The calendars a day's date can be written in. The planner's month is laid out in one of the first three (AgendaLocale.Main); any of
// them can stand under its dates (AgendaLocale.Second).
public enum CalendarSystem { Gregorian, Persian, Buddhist, Chinese, Korean, Islamic, Hebrew }

// A day's date in a calendar. Leap: the month is the leap one that follows the month of the same number (Chinese, Korean).
public readonly record struct CalendarDate(int Year, int Month, int Day, bool Leap = false);

// Conversions between days and the calendars' dates, all worked out on this PC. .NET's lunisolar and Islamic calendars are tables of
// a limited span, so a date outside it is null.
public static class CalendarSystems
{
    private static readonly Dictionary<CalendarSystem, Calendar> Calendars = new()
    {
        [CalendarSystem.Persian] = new PersianCalendar(), [CalendarSystem.Chinese] = new ChineseLunisolarCalendar(), [CalendarSystem.Korean] = new KoreanLunisolarCalendar(),
        [CalendarSystem.Islamic] = new UmAlQuraCalendar(), [CalendarSystem.Hebrew] = new HebrewCalendar()
    };
    // The Thai Buddhist year; its months and days are the Gregorian ones.
    private const int BuddhistYears = 543;

    // Months of the Chinese calendar that begin a day earlier than in .NET's table and have 30 days, by the Hong Kong Observatory's
    // tables, which agree with .NET on every other month from 1901 to 2100.
    private static readonly (DateOnly First, int Month)[] LunarMonthsMoved = [(new(2057, 9, 28), 9), (new(2089, 9, 4), 8), (new(2097, 8, 7), 7)];

    public static CalendarDate? Of(DateOnly day, CalendarSystem system)
    {
        if (system == CalendarSystem.Gregorian) return new(day.Year, day.Month, day.Day);
        if (system == CalendarSystem.Buddhist) return new(day.Year + BuddhistYears, day.Month, day.Day);
        var calendar = Calendars[system];
        var time = day.ToDateTime(TimeOnly.MinValue);
        if (time < calendar.MinSupportedDateTime || time > calendar.MaxSupportedDateTime) return null;
        if (system == CalendarSystem.Persian) return PersianOf(day);
        if (system == CalendarSystem.Chinese)
            foreach (var (first, number) in LunarMonthsMoved)
                if (day.DayNumber - first.DayNumber is >= 0 and < 30 and var past) return new(day.Year, number, past + 1);
        int year = calendar.GetYear(time), month = calendar.GetMonth(time);
        bool leap = false;
        // .NET numbers a lunisolar year's months through its leap month: the leap fourth month is 5 and the fifth is 6.
        if (calendar is EastAsianLunisolarCalendar && calendar.GetLeapMonth(year) is > 0 and var at && month >= at) { leap = month == at; month--; }
        return new(year, month, calendar.GetDayOfMonth(time), leap);
    }

    // .NET works out the sun's place again for every Persian date asked for, some ten microseconds each, and a series asks for thousands. Only
    // the year's first day needs that, and it is kept: six months of 31 days, then 30, and the twelfth takes what is left.
    private static readonly ConcurrentDictionary<int, int> PersianYears = new();
    private static CalendarDate PersianOf(DateOnly day)
    {
        static int Begins(int year) => PersianYears.GetOrAdd(year, static each => DateOnly.FromDateTime(Calendars[CalendarSystem.Persian].ToDateTime(each, 1, 1, 0, 0, 0, 0)).DayNumber);
        int year = day.Year - 621;
        if (day.DayNumber < Begins(year)) year--;
        int past = day.DayNumber - Begins(year);
        return past < 186 ? new(year, past / 31 + 1, past % 31 + 1) : new(year, (past - 186) / 30 + 7, (past - 186) % 30 + 1);
    }

    // A day's date with its month numbered as repeat rules number it (AgendaRule.Calendar): the Hebrew calendar's Adar I is the leap month after
    // the fifth, so that Adar, and Adar II in a leap year, is always the sixth and Nisan the seventh.
    public static CalendarDate? Numbered(DateOnly day, CalendarSystem system)
    {
        if (Of(day, system) is not { } date) return null;
        if (system != CalendarSystem.Hebrew || date.Month < 6 || !Calendars[system].IsLeapYear(date.Year)) return date;
        return date with { Month = date.Month - 1, Leap = date.Month == 6 };
    }

    // Whether a year has a leap month after the month of a number (Numbered).
    public static bool HasLeapMonth(int year, int month, CalendarSystem system) => Calendars.GetValueOrDefault(system) switch
    {
        EastAsianLunisolarCalendar calendar => calendar.GetLeapMonth(year) == month + 1,
        HebrewCalendar calendar => month == 5 && calendar.IsLeapYear(year),
        _ => false
    };

    // Whether day is the last of its month. The last day of a calendar's table has none after it to tell by, but the month's length.
    public static bool IsMonthEnd(DateOnly day, CalendarSystem system)
    {
        if (Of(day, system) is not { } date) return false;
        if (day < DateOnly.MaxValue && Of(day.AddDays(1), system) is { } next) return next.Day == 1;
        if (!Calendars.TryGetValue(system, out var calendar)) return date.Day == DateTime.DaysInMonth(day.Year, day.Month);
        var time = day.ToDateTime(TimeOnly.MinValue);
        return calendar.GetDaysInMonth(calendar.GetYear(time), calendar.GetMonth(time)) == date.Day;
    }

    // The name of a month by its number in repeat rules (Numbered): the Hebrew calendar's sixth is Adar in every year.
    public static string NumberedMonthName(int month, bool leap, CalendarSystem system) => system != CalendarSystem.Hebrew ? MonthName(new(0, month, 1, leap), system)
        : leap ? Loc.T("亚达一月", "Adar I") : Loc.T(HebrewMonthsChinese[month - 1], HebrewMonths[month - 1]);

    // The first day of the month day is in. Only for the calendars a month can be laid out in; a day before the Persian calendar
    // begins falls back to the Gregorian month.
    public static DateOnly MonthStart(DateOnly day, CalendarSystem system)
        => day.AddDays(1 - (Of(day, Main(system)) ?? new(0, 0, day.Day)).Day);

    // The first day of a month by its year and number in the calendar (MonthStart's three); null outside the years a month can be chosen
    // from, which are those of the Chinese lunar calendar's table and a little before.
    public const int FirstYear = 1900, LastYear = 2100;
    public static DateOnly? MonthFirst(int year, int month, CalendarSystem system)
    {
        if (Main(system) != CalendarSystem.Persian)
        {
            if (Main(system) == CalendarSystem.Buddhist) year -= BuddhistYears;
            return year is < FirstYear or > LastYear ? null : new DateOnly(year, month, 1);
        }
        if (year is < 1200 or > 1500) return null;
        var first = DateOnly.FromDateTime(Calendars[system].ToDateTime(year, month, 1, 0, 0, 0, 0));
        return first.Year is < FirstYear or > LastYear ? null : first;
    }

    // The first day of the month that is count months from the one first begins; it stays where a calendar or DateOnly ends.
    public static DateOnly AddMonths(DateOnly first, int count, CalendarSystem system)
    {
        try
        {
            return system == CalendarSystem.Persian
                ? DateOnly.FromDateTime(Calendars[system].AddMonths(first.ToDateTime(TimeOnly.MinValue), count))
                : first.AddMonths(count);
        }
        catch (ArgumentException) { return first; }
    }

    // The calendar a month is laid out in for a choice that may name any: the lunar and other calendars are only for under the dates.
    public static CalendarSystem Main(CalendarSystem system) => system is CalendarSystem.Persian or CalendarSystem.Buddhist ? system : CalendarSystem.Gregorian;

    private static readonly string[] EnglishMonths = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    private static readonly string[] PersianMonths = ["Farvardin", "Ordibehesht", "Khordad", "Tir", "Mordad", "Shahrivar", "Mehr", "Aban", "Azar", "Dey", "Bahman", "Esfand"];
    private static readonly string[] IslamicMonths = ["Muharram", "Safar", "Rabi I", "Rabi II", "Jumada I", "Jumada II", "Rajab", "Shaban", "Ramadan", "Shawwal", "Dhu al-Qadah", "Dhu al-Hijjah"];
    private static readonly string[] HebrewMonths = ["Tishri", "Heshvan", "Kislev", "Tevet", "Shevat", "Adar", "Nisan", "Iyar", "Sivan", "Tamuz", "Av", "Elul"];
    private static readonly string[] HebrewMonthsChinese = ["提斯利月", "玛西班月", "基斯流月", "提别月", "细罢特月", "亚达月", "尼散月", "以珥月", "西弯月", "搭模斯月", "埃波月", "以禄月"];
    private static readonly string[] LunarMonths = ["正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月"];
    private const string Digits = "一二三四五六七八九十";

    // A month's name: "11月", "正月", "闰六月" / "November", "Farvardin", "Month 11".
    public static string MonthName(CalendarDate date, CalendarSystem system)
    {
        switch (system)
        {
            case CalendarSystem.Chinese or CalendarSystem.Korean:
                return Loc.T((date.Leap ? "闰" : "") + LunarMonths[date.Month - 1], $"{(date.Leap ? "Leap month" : "Month")} {date.Month}");
            case CalendarSystem.Hebrew:
            {
                // A leap year has a second Adar, which is .NET's seventh month.
                bool longer = Calendars[system].IsLeapYear(date.Year);
                if (longer && date.Month is (6 or 7)) return Loc.T(date.Month == 6 ? "亚达一月" : "亚达二月", date.Month == 6 ? "Adar I" : "Adar II");
                int index = date.Month - (longer && date.Month > 7 ? 2 : 1);
                return Loc.T(HebrewMonthsChinese[index], HebrewMonths[index]);
            }
            default:
                return Loc.T($"{date.Month}月", (system switch { CalendarSystem.Persian => PersianMonths, CalendarSystem.Islamic => IslamicMonths, _ => EnglishMonths })[date.Month - 1]);
        }
    }

    // The calendar's name in the settings.
    public static string Name(CalendarSystem system) => system switch
    {
        CalendarSystem.Persian => Loc.T("波斯历", "Persian"),
        CalendarSystem.Buddhist => Loc.T("佛历", "Buddhist"),
        CalendarSystem.Chinese => Loc.T("农历", "Chinese lunar"),
        CalendarSystem.Korean => Loc.T("韩国阴历", "Korean lunar"),
        CalendarSystem.Islamic => Loc.T("伊斯兰历", "Islamic"),
        CalendarSystem.Hebrew => Loc.T("希伯来历", "Hebrew"),
        _ => Loc.T("公历", "Gregorian")
    };

    // A day as it stands under a date of the month: the day's number, or the month where one begins ("十月", "Rajab"). first: the first day
    // shown, which names a Gregorian month too ("20 Mar"), since it is the only one that tells where the numbers begin.
    public static string? Under(DateOnly day, CalendarSystem system, bool first)
    {
        if (Of(day, system) is not { } date) return null;
        switch (system)
        {
            case CalendarSystem.Chinese or CalendarSystem.Korean:
                if (Loc.IsEnglish) return date.Day == 1 ? $"{date.Month}/1" : date.Day.ToString(CultureInfo.InvariantCulture);
                return date.Day == 1 ? MonthName(date, system) : LunarDay(date.Day);
            case CalendarSystem.Gregorian or CalendarSystem.Buddhist:
                if (!first && date.Day != 1) break;
                return Loc.T($"{date.Month}/{date.Day}", $"{date.Day} {EnglishMonths[date.Month - 1][..3]}");
            default:
                if (date.Day == 1) return MonthName(date, system);
                break;
        }
        return date.Day.ToString(CultureInfo.InvariantCulture);
    }

    // The whole date with its calendar's name: "农历闰六月初三", "伊斯兰历1448年7月5日" / "Chinese lunar: Month 6, day 3", "5 Rajab 1448".
    public static string? Full(DateOnly day, CalendarSystem system)
    {
        if (Of(day, system) is not { } date) return null;
        string month = MonthName(date, system);
        return system is CalendarSystem.Chinese or CalendarSystem.Korean
            ? Loc.T(Name(system) + month + LunarDay(date.Day), $"{Name(system)}: {month}, day {date.Day}")
            : Loc.T($"{Name(system)}{date.Year}年{month}{date.Day}日", $"{date.Day} {month} {date.Year}");
    }

    // "初一", "十五", "二十", "廿三", "三十".
    internal static string LunarDay(int day) => day switch
    {
        <= 10 => "初" + Digits[day - 1],
        < 20 => "十" + Digits[day - 11],
        20 => "二十",
        30 => "三十",
        _ => "廿" + Digits[day - 21]
    };
}

// The 24 solar terms: the days, in China's time, on which the sun reaches each 15 degrees of its yearly path.
public static class SolarTerms
{
    private static readonly (string Chinese, string English)[] Names =
    [
        ("春分", "Spring Equinox"), ("清明", "Pure Brightness"), ("谷雨", "Grain Rain"), ("立夏", "Start of Summer"), ("小满", "Grain Buds"), ("芒种", "Grain in Ear"),
        ("夏至", "Summer Solstice"), ("小暑", "Minor Heat"), ("大暑", "Major Heat"), ("立秋", "Start of Autumn"), ("处暑", "End of Heat"), ("白露", "White Dew"),
        ("秋分", "Autumn Equinox"), ("寒露", "Cold Dew"), ("霜降", "Frost's Descent"), ("立冬", "Start of Winter"), ("小雪", "Minor Snow"), ("大雪", "Major Snow"),
        ("冬至", "Winter Solstice"), ("小寒", "Minor Cold"), ("大寒", "Major Cold"), ("立春", "Start of Spring"), ("雨水", "Rain Water"), ("惊蛰", "Awakening of Insects")
    ];
    internal const int Qingming = 1;

    // The terms within minutes of midnight that the formula below puts on the day before, and on the day after, by the Hong Kong
    // Observatory's tables for 1901 to 2100, which it otherwise agrees with.
    private static readonly HashSet<DateOnly> Later =
    [
        new(1912, 10, 9), new(1912, 11, 23), new(1913, 9, 24), new(1951, 12, 23), new(1978, 11, 23), new(1979, 1, 21), new(2008, 5, 21), new(2014, 3, 6),
        new(2016, 7, 7), new(2045, 7, 7), new(2047, 3, 6), new(2082, 1, 20), new(2084, 6, 5), new(2097, 5, 5)
    ];
    private static readonly HashSet<DateOnly> Earlier = [new(1923, 2, 19), new(1927, 9, 8), new(1928, 6, 21), new(1950, 4, 20), new(2051, 3, 20)];

    // The term's place from the spring equinox on, or null on a day without one.
    public static int? On(DateOnly day)
    {
        if (day == DateOnly.MinValue || day == DateOnly.MaxValue) return null;
        if (Later.Contains(day)) return Reached(day.AddDays(-1));
        if (Earlier.Contains(day)) return Reached(day.AddDays(1));
        return Later.Contains(day.AddDays(1)) || Earlier.Contains(day.AddDays(-1)) ? null : Reached(day);
    }

    private static int? Reached(DateOnly day)
    {
        double midnight = day.DayNumber - 8 / 24.0;
        int before = (int)(Longitude(midnight) / 15), after = (int)(Longitude(midnight + 1) / 15);
        return before == after ? null : after;
    }

    public static string? Name(DateOnly day) => On(day) is { } term ? Loc.T(Names[term].Chinese, Names[term].English) : null;

    // The sun's apparent longitude in degrees, 0 to 360, at a moment in days of UTC since 0001-01-01 (Meeus, Astronomical Algorithms,
    // chapter 25, the lower accuracy: about 0.01 degrees, a quarter of an hour).
    private static double Longitude(double days)
    {
        // 1721425.5 is that day's Julian date; 69 seconds are between UTC and the time the formula runs on.
        double t = (days + 1721425.5 + 69 / 86400.0 - 2451545) / 36525, rad = Math.PI / 180, m = (357.52911 + 35999.05029 * t) * rad;
        double longitude = 280.46646 + 36000.76983 * t + (1.914602 - .004817 * t) * Math.Sin(m) + .019993 * Math.Sin(2 * m) + .000289 * Math.Sin(3 * m)
            - .00569 - .00478 * Math.Sin((125.04 - 1934.136 * t) * rad);
        return (longitude % 360 + 360) % 360;
    }
}
