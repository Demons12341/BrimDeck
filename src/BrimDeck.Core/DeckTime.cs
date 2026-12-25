namespace BrimDeck.Core;

// The time zone BrimDeck shows times in and tells days apart by (DeckSettings.TimeZone): Windows' own, or one the user chose.
// The clock, the planner and its reminders, the notices, the clipboard and the usage statistics all read the time here, so that
// they agree. DateTime.Now, DateTimeOffset.LocalDateTime and ToLocalTime always mean Windows' zone and are kept for what is tied
// to this PC or to a real moment: logs, file names, other programs' logs, a theme's day and night, and off-peak hours. Weather is
// shown in its city's own time (WeatherClock).
//
// A wall time from here is a DateTime of Kind Unspecified. Turn it back into a moment with Moment, never with new DateTimeOffset
// or an implicit conversion, which would read it in Windows' zone.
public static class DeckTime
{
    private static volatile TimeZoneInfo? _chosen;

    // The chosen zone; Windows' own while none is chosen.
    public static TimeZoneInfo Zone => _chosen ?? TimeZoneInfo.Local;
    public static DateTimeOffset Now => DateTimeOffset.UtcNow.Here();
    // The wall time now and the day it is.
    public static DateTime Clock => Now.DateTime;
    public static DateTime Today => Clock.Date;

    // Takes the zone of the settings: an id from Normalize, "" for Windows' own.
    public static void Use(string? id) => _chosen = Find(id);

    // The id as it is kept: "" to follow Windows, also for a zone this PC does not know.
    public static string Normalize(string? id) => Find(id)?.Id ?? "";

    public static DateTimeOffset Here(this DateTimeOffset time) => TimeZoneInfo.ConvertTime(time, Zone);
    public static DateTime Wall(this DateTimeOffset time) => time.Here().DateTime;

    // The moment a wall time names in the zone. One the clock skips is taken as an hour later, and the first of one that comes twice,
    // so a day whose midnight comes twice starts at the first.
    public static DateTimeOffset Moment(DateTime wall) => Moment(wall, Zone);
    public static DateTimeOffset Moment(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);
        return new DateTimeOffset(wall, zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max() : zone.GetUtcOffset(wall));
    }

    private static TimeZoneInfo? Find(string? id)
        => !string.IsNullOrWhiteSpace(id) && TimeZoneInfo.TryFindSystemTimeZoneById(id.Trim(), out var zone) ? zone : null;
}
