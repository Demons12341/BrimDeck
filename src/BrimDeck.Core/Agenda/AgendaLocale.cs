using System.Globalization;

namespace BrimDeck.Core.Agenda;

// What stands under a date of the planner's month: a festival, a solar term, or the day in another calendar.
public enum AgendaUnderKind { Festival, Term, Date }
public readonly record struct AgendaUnder(string Text, AgendaUnderKind Kind);

// The calendars, the first day of a week and the festivals the planner shows, as the settings say or as is usual in the country of the
// time zone BrimDeck shows. Use takes the settings after DeckTime.Use; everything that writes a date of the planner reads Current.
//
// The country is a guess from the time zone (a zone is not a country), so each of the three can be chosen in the settings; the
// festivals' countries are a choice of their own, which the calendars and the week do not follow.
public sealed class AgendaLocale
{
    // The country of the time zone, a two-letter code; "" where it has none.
    public string Country { get; private init; } = "";
    public DayOfWeek WeekStart { get; private init; } = DayOfWeek.Monday;
    // The calendar months are laid out and dates are written in, and the one whose dates stand under them (null for none).
    public CalendarSystem Main { get; private init; }
    public CalendarSystem? Second { get; private init; }
    // The festivals; null while they are off.
    public HolidayCalendar? Holidays { get; private init; }
    // Tells one locale from the one before it, for what is drawn from it.
    public int Generation { get; private init; }

    // Until Use is called: Gregorian weeks from Monday, with nothing under the dates.
    private static volatile AgendaLocale _current = new();
    private static string _key = "";
    public static AgendaLocale Current => _current;

    // Takes the settings. windowsRegion: the country or region set in Windows, which decides between the countries of one time zone.
    public static void Use(DeckSettings settings, string windowsRegion)
    {
        string country = CountryOf(DeckTime.Zone, windowsRegion);
        var codes = settings.AgendaHolidayRegions.Select(code => code.Length == 0 ? country : code).Where(code => code.Length > 0).Distinct().ToList();
        string key = string.Join('|', country, settings.AgendaWeekStart, settings.AgendaMainCalendar, settings.AgendaSecondCalendar, settings.AgendaHolidays, string.Join(',', codes));
        if (key == _key) return;
        _key = key;
        var main = MainOf(settings.AgendaMainCalendar, country);
        _current = new AgendaLocale
        {
            Country = country, WeekStart = WeekStartOf(settings.AgendaWeekStart, country), Main = main, Second = SecondOf(settings.AgendaSecondCalendar, country, main),
            Holidays = settings.AgendaHolidays && codes.Count > 0 ? HolidayCalendar.Read(codes) : null, Generation = _current.Generation + 1
        };
    }

    // ---- What is usual in a country ----

    // The country a time zone stands for. Zones are shared (China Standard Time is Hong Kong's too, Eastern Standard Time Canada's), so
    // the region set in Windows decides where the zone is used there; otherwise it is the zone's first country, and the region
    // for a zone of no country, such as UTC.
    public static string CountryOf(TimeZoneInfo zone, string windowsRegion)
    {
        string id = zone.HasIanaId && TimeZoneInfo.TryConvertIanaIdToWindowsId(zone.Id, out var windows) ? windows : zone.Id;
        bool known = windowsRegion.Length == 2 && windowsRegion.All(char.IsAsciiLetterUpper);
        // A region where the zone has a city of its own gives that city, any other region the zone's first one.
        if (known && TimeZoneInfo.TryConvertWindowsIdToIanaId(id, windowsRegion, out var own) && TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var first) && own != first) return windowsRegion;
        return HolidayCalendar.ZoneCountry(id) ?? (known ? windowsRegion : "");
    }

    public static DayOfWeek WeekStartOf(AgendaWeekStart choice, string country)
    {
        switch (choice)
        {
            case AgendaWeekStart.Monday: return DayOfWeek.Monday;
            case AgendaWeekStart.Sunday: return DayOfWeek.Sunday;
            case AgendaWeekStart.Saturday: return DayOfWeek.Saturday;
        }
        // The CLDR's first day for the country; Monday is its own for the world.
        try { return country.Length == 0 ? DayOfWeek.Monday : new CultureInfo("en-" + country, false).DateTimeFormat.FirstDayOfWeek; }
        catch (CultureNotFoundException) { return DayOfWeek.Monday; }
    }

    // The countries whose first calendar is not the Gregorian one in the CLDR.
    public static CalendarSystem MainOf(AgendaMainCalendar choice, string country) => choice switch
    {
        AgendaMainCalendar.Gregorian => CalendarSystem.Gregorian,
        AgendaMainCalendar.Persian => CalendarSystem.Persian,
        AgendaMainCalendar.Buddhist => CalendarSystem.Buddhist,
        _ => country switch { "IR" or "AF" => CalendarSystem.Persian, "TH" => CalendarSystem.Buddhist, _ => CalendarSystem.Gregorian }
    };

    // Under the dates: the calendar the country's own festivals go by. A month in the Persian calendar has the Gregorian dates under it,
    // and where that is the country's calendar but not the month's, the other way round. One the month already shows is none.
    public static CalendarSystem? SecondOf(AgendaSecondCalendar choice, string country, CalendarSystem main)
    {
        CalendarSystem? second = choice switch
        {
            AgendaSecondCalendar.None => null,
            AgendaSecondCalendar.Gregorian => CalendarSystem.Gregorian,
            AgendaSecondCalendar.Chinese => CalendarSystem.Chinese,
            AgendaSecondCalendar.Korean => CalendarSystem.Korean,
            AgendaSecondCalendar.Islamic => CalendarSystem.Islamic,
            AgendaSecondCalendar.Hebrew => CalendarSystem.Hebrew,
            AgendaSecondCalendar.Persian => CalendarSystem.Persian,
            _ => country switch
            {
                "CN" or "HK" or "MO" or "TW" => CalendarSystem.Chinese,
                "KR" => CalendarSystem.Korean,
                "SA" or "AE" or "BH" or "KW" or "QA" => CalendarSystem.Islamic,
                "IL" => CalendarSystem.Hebrew,
                "IR" or "AF" when main != CalendarSystem.Persian => CalendarSystem.Persian,
                _ => main == CalendarSystem.Persian ? CalendarSystem.Gregorian : null
            }
        };
        // The Buddhist calendar's months and days are the Gregorian ones, so the two under each other would say the same.
        return second == main || second == CalendarSystem.Gregorian && main == CalendarSystem.Buddhist ? null : second;
    }

    // The calendars the month shows, other than the Gregorian one, whose months and days an event may repeat by (AgendaRule.Offered).
    public IEnumerable<CalendarSystem> RepeatCalendars => new[] { Main, Second ?? Main }.Distinct().Where(system => system is not (CalendarSystem.Gregorian or CalendarSystem.Buddhist));

    // ---- The month ----

    // Whether anything stands under the dates, which the month makes room for.
    public bool HasUnder => Second is not null || Holidays is not null;

    public DateOnly MonthStart(DateOnly day) => CalendarSystems.MonthStart(day, Main);
    public DateOnly AddMonths(DateOnly first, int count) => CalendarSystems.AddMonths(first, count, Main);
    public CalendarDate Date(DateOnly day) => CalendarSystems.Of(day, Main) ?? new(day.Year, day.Month, day.Day);

    // What stands under a day; null for nothing. first: the first day shown.
    public AgendaUnder? Under(DateOnly day, bool first)
    {
        if (Holidays?.On(day) is [var festival, ..]) return new(festival.Name, AgendaUnderKind.Festival);
        if (Second is not { } second) return null;
        if (second == CalendarSystem.Chinese && SolarTerms.Name(day) is { } term) return new(term, AgendaUnderKind.Term);
        return CalendarSystems.Under(day, second, first) is { } text ? new(text, AgendaUnderKind.Date) : null;
    }

    // The day's festivals in one line: "中秋节、国庆节"; "补班" for a day worked instead of a day off. Null for none.
    public string? Festivals(DateOnly day)
    {
        var names = (Holidays?.On(day) ?? []).Select(festival => festival.Name).ToList();
        if (Holidays?.Break(day) is { Off: false }) names.Add(Loc.T("补班", "Make-up workday"));
        return names.Count == 0 ? null : string.Join(Loc.T("、", ", "), names);
    }

    // Everything there is to say of a day, a line each: its festivals, its place in a break, its date in the other calendar.
    public string? Details(DateOnly day)
    {
        var lines = new List<string>();
        if (Festivals(day) is { } festivals) lines.Add(festivals);
        if (Holidays?.Break(day) is { } days) lines.Add(days.Note());
        if (Second is { } second && CalendarSystems.Full(day, second) is { } full)
            lines.Add(second == CalendarSystem.Chinese && SolarTerms.Name(day) is { } term ? full + Loc.T("，", ", ") + term : full);
        foreach (var festival in Holidays?.On(day) ?? [])
        {
            if (festival.InParts.Count == 0) continue;
            string where = string.Join(Loc.T("、", ", "), festival.InParts.Select(region => region.Name));
            lines.Add(Holidays!.Several ? Loc.T($"{festival.Name}：{where}仅部分地区", $"{festival.Name}: only in parts of the country ({where})")
                : Loc.T($"{festival.Name}：仅部分地区", $"{festival.Name}: only in parts of the country"));
        }
        if (Holidays?.On(day).Any(festival => festival.Estimated) == true) lines.Add(Loc.T("日期为推算，实际可能相差一天", "Estimated; the actual date may differ by a day"));
        return lines.Count == 0 ? null : string.Join('\n', lines);
    }
}
