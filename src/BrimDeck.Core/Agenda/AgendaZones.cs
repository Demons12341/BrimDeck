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
    public int Shift => DateOnly.FromDateTime(At(First)).DayNumber - First.DayNumber;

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
    // "every weekday" stays the weekdays here, so its days are then counted here.
    public AgendaZones? Moved(DateTime start)
    {
        var moved = this with { Start = Convert(start, Local, Rule) };
        return Shift == 0 && moved.Shift != 0 ? null : moved;
    }

    // A wall time of one zone in another. One the clock skips (moving forward) is taken as an hour later.
    public static DateTime Convert(DateTime wall, TimeZoneInfo from, TimeZoneInfo to)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (from.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return DateTime.SpecifyKind(TimeZoneInfo.ConvertTime(wall, from, to), DateTimeKind.Unspecified);
    }
}
