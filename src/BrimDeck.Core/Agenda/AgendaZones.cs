namespace BrimDeck.Core.Agenda;

// The time zone the rule of a series written elsewhere counts its days in, that of its DTSTART (RFC 5545 §3.3.10), where that is not
// the planner's (Local). Start is the series' first start on that zone's clock. The 25th of every month at 18:00 UTC is the 26th at
// 02:00 in China, whatever the month's length; and 11:30 in New York is 23:30 of the same day there in summer, 00:30 of the next in
// winter. So the days a series is due on (AgendaEvent.Occurs, Skipped, Until, AgendaChange.Day) are this zone's, and each time is turned
// into the planner's on its own.
public sealed record AgendaZones(TimeZoneInfo Rule, TimeZoneInfo Local, DateTime Start)
{
    // How far, in days, a time here may start from the day it is due on: zones are up to 26 hours apart.
    public const int Reach = 2;

    public DateOnly First => DateOnly.FromDateTime(Start);
    // The days from the first due day to the day it starts on here.
    public int Shift => ShiftOn(First);
    // The same when it is that of every time; null where clocks that change make it differ in the year. Two zones' clocks may change some
    // days apart, so every few days are looked at.
    public int? Steady
    {
        get
        {
            int shift = Shift;
            if (Rule.SupportsDaylightSavingTime || Local.SupportsDaylightSavingTime)
                for (int days = 3; days <= 366; days += 3) if (ShiftOn(Plus(First, days)) != shift) return null;
            return shift;
        }
    }
    private int ShiftOn(DateOnly day) => DateOnly.FromDateTime(At(day)).DayNumber - day.DayNumber;

    // When the time due on day starts here.
    public DateTime At(DateOnly day) => Convert(day.ToDateTime(TimeOnly.FromDateTime(Start)), Rule, Local);

    // Null where the days here give the same times: the zones keep the same time, or are always as far apart and the first day is the same.
    public static AgendaZones? Of(TimeZoneInfo rule, TimeZoneInfo local, DateTime start)
    {
        if (rule.HasSameRules(local)) return null;
        var zones = new AgendaZones(rule, local, start);
        return !rule.SupportsDaylightSavingTime && !local.SupportsDaylightSavingTime && zones.Shift == 0 ? null : zones;
    }

    // For the series whose first time now starts at start here. Null when that takes a series due on the days here to other days there:
    // "every weekday" stays the weekdays here, so its days are then counted here. So they are where start is the second of the two times the
    // clock there shows alike, which that zone's clock cannot say. named: the rule names days, which are other ones here when Shift is not 0,
    // so they stay that zone's.
    public AgendaZones? Moved(DateTime start, bool named)
    {
        var moved = this with { Start = Convert(start, Local, Rule) };
        return Shift == 0 && moved.Shift != 0 || (Shift == 0 || !named) && moved.At(moved.First) != start ? null : moved;
    }

    // day and days more, no further than the calendar goes.
    public static DateOnly Plus(DateOnly day, int days) => DateOnly.FromDayNumber(Math.Clamp(day.DayNumber + days, 0, DateOnly.MaxValue.DayNumber));

    // A wall time of one zone in another.
    public static DateTime Convert(DateTime wall, TimeZoneInfo from, TimeZoneInfo to)
        => DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(Utc(wall, from), DateTimeKind.Utc), to), DateTimeKind.Unspecified);

    // A wall time of zone as UTC. One the clock shows twice (moving back) is the first; one it skips (moving forward) is read with the
    // offset before the change (RFC 5545 §3.3.5).
    public static DateTime Utc(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        TimeSpan offset;
        if (zone.IsAmbiguousTime(wall)) offset = zone.GetAmbiguousTimeOffsets(wall).Max();
        else
        {
            var before = wall;
            while (zone.IsInvalidTime(before)) before = before.AddMinutes(-15);
            offset = zone.GetUtcOffset(before);
        }
        return new DateTime(Math.Clamp(wall.Ticks - offset.Ticks, 0, DateTime.MaxValue.Ticks), DateTimeKind.Unspecified);
    }
}
