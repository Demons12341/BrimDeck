using System.Globalization;

namespace BrimDeck.Core.Agenda;

// What a rule does in a year or month without the day it names (RFC 7529 §4.1): no time, the day before it, the day after it.
public enum AgendaSkip { Omit, Backward, Forward }

// Repeating by the months and days of another calendar (RFC 7529): "RSCALE=CHINESE;FREQ=YEARLY;BYMONTH=8;BYMONTHDAY=15;SKIP=BACKWARD" is
// the Mid-Autumn Festival. All dates of the event stay Gregorian; only the rule is read in the calendar. The planner offers and follows
// every month and every year, on a day or on the month's last; other rules by a calendar are not read as one (see AgendaRule).
//
// The planner's own rules go back to the 29th in a month without a 30th. One on a leap month falls in the month of the same number
// in a year without it, which is the month before it (the Hebrew calendar's Adar I is kept in Adar, the month after it: SKIP=FORWARD, which
// would put its 30th on the first of the next month, so that day is written as the last of the month).
public sealed partial record AgendaRule
{
    public CalendarSystem Calendar { get; init; } = CalendarSystem.Gregorian;
    // Whether the month in Months is the leap one that follows the month of that number ("6L").
    public bool LeapMonth { get; init; }
    public AgendaSkip Skip { get; init; }
    public bool ByCalendar => Calendar != CalendarSystem.Gregorian;
    public bool OnLastDay => MonthDays is [-1];

    // The calendars' names in a rule: the CLDR's (RFC 7529 §5). The Islamic one is the table the planner shows (CalendarSystems).
    private static readonly Dictionary<CalendarSystem, string> Scales = new()
    {
        [CalendarSystem.Chinese] = "CHINESE", [CalendarSystem.Korean] = "DANGI", [CalendarSystem.Persian] = "PERSIAN",
        [CalendarSystem.Islamic] = "ISLAMIC-UMALQURA", [CalendarSystem.Hebrew] = "HEBREW"
    };

    // The rule of a series that starts on first and repeats every month or year on that day of the calendar, or on the last day of its month.
    // Null for a calendar without rules of its own (the Buddhist one's months and days are the Gregorian ones) and a day outside its table.
    public static AgendaRule? By(CalendarSystem system, AgendaFrequency frequency, DateOnly first, bool lastDay = false)
    {
        if (!Scales.TryGetValue(system, out var scale) || frequency is not (AgendaFrequency.Monthly or AgendaFrequency.Yearly) || CalendarSystems.Numbered(first, system) is not { } date) return null;
        bool yearly = frequency == AgendaFrequency.Yearly, adar = yearly && date.Leap && system == CalendarSystem.Hebrew;
        lastDay |= adar && date.Day == 30;
        string month = yearly ? $";BYMONTH={date.Month}{(date.Leap ? "L" : "")}" : "";
        string skip = adar ? "FORWARD" : "BACKWARD";
        return Parse($"RSCALE={scale};FREQ={(yearly ? "YEARLY" : "MONTHLY")}{month};BYMONTHDAY={(lastDay ? -1 : date.Day)};SKIP={skip}")?.Rule;
    }

    // The rules offered for a series that starts on first: every month and every year on its day, and the last day of the month every year
    // where that is the 29th now and may be the 30th in another year (Chinese New Year's Eve).
    public static IEnumerable<AgendaRule> Offered(CalendarSystem system, DateOnly first)
    {
        if (By(system, AgendaFrequency.Monthly, first) is not { } monthly || By(system, AgendaFrequency.Yearly, first) is not { } yearly) yield break;
        yield return monthly;
        yield return yearly;
        if (CalendarSystems.Numbered(first, system) is { Day: 29 } date && CalendarSystems.IsMonthEnd(first, system)
            && (system != CalendarSystem.Hebrew || date.Month is 2 or 3) && By(system, AgendaFrequency.Yearly, first, lastDay: true) is { } last) yield return last;
    }

    // The same way of repeating for a series that now starts on first; null when the calendar's table does not reach that day.
    public AgendaRule? From(DateOnly first) => By(Calendar, Frequency, first, OnLastDay && CalendarSystems.IsMonthEnd(first, Calendar));

    // Whether other, for a series that starts on first, gives the same times, though it may be written otherwise. SKIP matters only for a day or
    // a month that some years do not have.
    public bool SameAs(AgendaRule other, DateOnly first)
    {
        if (Text == other.Text) return true;
        if (!ByCalendar || Calendar != other.Calendar || Frequency != other.Frequency || CalendarSystems.Numbered(first, Calendar) is not { } from) return false;
        var (mine, theirs) = (Named(from), other.Named(from));
        return mine == theirs && (Skip == other.Skip || mine is { Leap: false, Day: < 30 });
    }

    // The month and day a rule by a calendar names, or those of the first time where it names none; no month in a monthly one.
    internal (int Month, bool Leap, int Day) Named(CalendarDate from)
    {
        var (month, leap) = Frequency == AgendaFrequency.Monthly ? (0, false) : Months.Count > 0 ? (Months[0], LeapMonth) : (from.Month, from.Leap);
        return (month, leap, MonthDays.Count > 0 ? MonthDays[0] : from.Day);
    }

    // A rule with an RSCALE other than the Gregorian calendar, its UNTIL and COUNT left to Parse; null for one the planner cannot follow.
    private static AgendaRule? ParseCalendar(IReadOnlyList<(string Key, string Value)> parts, string text)
    {
        string? Get(string key) => parts.FirstOrDefault(each => each.Key == key).Value;
        var system = Scales.FirstOrDefault(pair => pair.Value == Get("RSCALE")).Key;
        if (system == CalendarSystem.Gregorian || Get("INTERVAL") is not (null or "1") || Get("BYDAY") is not null || Get("BYSETPOS") is not null) return null;
        AgendaSkip skip;
        switch (Get("SKIP"))
        {
            case null or "OMIT": skip = AgendaSkip.Omit; break;
            case "BACKWARD": skip = AgendaSkip.Backward; break;
            case "FORWARD": skip = AgendaSkip.Forward; break;
            default: return null;
        }
        bool yearly = Get("FREQ") == "YEARLY";
        if (!yearly && Get("FREQ") != "MONTHLY") return null;
        string? monthText = Get("BYMONTH"), dayText = Get("BYMONTHDAY");
        // Without a month, a yearly rule's day is that of every month; the first time gives the month only when neither is named.
        if (yearly ? monthText is null && dayText is not null : monthText is not null) return null;
        int month = 0, day = 0;
        bool leap = monthText?.EndsWith('L') == true;
        if (monthText is not null && (!int.TryParse(leap ? monthText[..^1] : monthText, NumberStyles.None, CultureInfo.InvariantCulture, out month) || month is < 1 or > 12)) return null;
        if (leap && !(system is CalendarSystem.Chinese or CalendarSystem.Korean || system == CalendarSystem.Hebrew && month == 5)) return null;
        if (dayText is not null && (!int.TryParse(dayText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out day) || day is not (-1 or >= 1 and <= 31))) return null;
        return new AgendaRule
        {
            Text = text, Frequency = yearly ? AgendaFrequency.Yearly : AgendaFrequency.Monthly, Calendar = system, Skip = skip, LeapMonth = leap,
            Months = monthText is null ? [] : [month], MonthDays = dayText is null ? [] : [day]
        };
    }

    private bool MatchesCalendar(DateOnly first, DateOnly day)
    {
        if (CalendarSystems.Numbered(first, Calendar) is not { } from || CalendarSystems.Numbered(day, Calendar) is not { } at) return false;
        var (month, leap, wanted) = Named(from);
        if (InCalendarMonth(month, leap, at))
        {
            if (at.Day == wanted) return true;
            if (wanted == -1 || Skip == AgendaSkip.Backward && wanted > at.Day) return CalendarSystems.IsMonthEnd(day, Calendar);
        }
        // The first of a month stands for a day the month before it does not have.
        return Skip == AgendaSkip.Forward && at.Day == 1 && day > DateOnly.MinValue && CalendarSystems.Numbered(day.AddDays(-1), Calendar) is { } before
            && before.Day < wanted && InCalendarMonth(month, leap, before);
    }

    // Whether the rule, for the month it names, has a time in the month of at.
    private bool InCalendarMonth(int month, bool leap, CalendarDate at)
    {
        if (Frequency == AgendaFrequency.Monthly) return true;
        if (at.Month == month && at.Leap == leap) return true;
        if (!leap || at.Leap || Skip == AgendaSkip.Omit || CalendarSystems.HasLeapMonth(at.Year, month, Calendar)) return false;
        return at.Month == (Skip == AgendaSkip.Backward ? month : month % 12 + 1);
    }
}
