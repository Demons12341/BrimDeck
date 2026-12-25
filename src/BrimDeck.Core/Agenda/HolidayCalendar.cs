using System.Globalization;

namespace BrimDeck.Core.Agenda;

// A festival on a day. DayOff: a public holiday where it is kept. InLieu: the day off given for it, not the day itself. Estimated: the
// date depends on sighting the moon and may turn out a day away.
public sealed record Festival(string English, string Chinese, bool DayOff, bool InLieu = false, bool Estimated = false)
{
    public string Name => InLieu ? Loc.T(Base + "补休", English + " (observed)") : Base;
    private string Base => Chinese.Length > 0 ? Loc.T(Chinese, English) : English;
}

// A day of a break as a notice sets it: a day off, the Index-th of Count, or a day worked to make up for one (Off false).
public sealed record HolidayBreak(string Festival, bool Off, int Index, int Count)
{
    // "放假第 3 天，共 9 天", "因春节调休" / "Day 3 of 9 off", "Working day for Spring Festival". Beside the name of the festival the break is
    // for (named), "第 3 天，共 9 天": the day's title is short of room.
    public string Note(bool named = false) => Off
        ? named ? Loc.T($"第 {Index} 天，共 {Count} 天", $"Day {Index} of {Count}") : Loc.T($"放假第 {Index} 天，共 {Count} 天", $"Day {Index} of {Count} off")
        : Loc.T($"因{Festival}调休", $"Working day for {string.Join(", ", Festival.Split('、').Select(ChineseFestivals.English))}");
}

// The festivals of the countries and regions chosen, read from Holidays.txt (scripts/holiday-data/generate.py makes it; its years
// are fixed). China's festivals are worked out here for any year .NET's lunar calendar knows; its days off come from the file, for
// the years whose notice was out.
public sealed class HolidayCalendar
{
    public const string China = "CN";
    public sealed record Region(string Code, string English, string Chinese) { public string Name => Loc.T(Chinese, English); }

    private readonly List<object> _sources = [];
    private readonly Dictionary<DateOnly, HolidayBreak> _breaks = [];
    private readonly bool _daysOffOnly;

    private HolidayCalendar(bool daysOffOnly) => _daysOffOnly = daysOffOnly;

    // codes: the regions in the order their festivals are named on a day. daysOffOnly leaves out what is not a public holiday.
    public static HolidayCalendar Read(IReadOnlyList<string> codes, bool daysOffOnly)
    {
        var calendar = new HolidayCalendar(daysOffOnly);
        var names = new List<string>();
        var regions = new Dictionary<string, Dictionary<DateOnly, List<Festival>>>(StringComparer.Ordinal);
        var origin = DateOnly.MinValue;
        foreach (var (section, line) in Lines())
            switch (section)
            {
                case "names": names.Add(line); break;
                case "regions" when codes.Contains(line[..line.IndexOf('|')]):
                    var parts = line.Split('|');
                    if (parts[0] != China) regions[parts[0]] = Days(parts[3], names, origin);
                    break;
                case "breaks" when codes.Contains(China): calendar.AddBreak(line.Split('|')); break;
                case "": origin = DateOnly.ParseExact(line[^10..], "yyyy-MM-dd", CultureInfo.InvariantCulture); break;
            }
        foreach (var code in codes)
            if (code == China) calendar._sources.Add(China);
            else if (regions.TryGetValue(code, out var days)) calendar._sources.Add(days);
        return calendar;
    }

    // The day's festivals, the main one first; one kept in several of the regions is named once.
    public IReadOnlyList<Festival> On(DateOnly day)
    {
        var found = new List<Festival>();
        foreach (var source in _sources)
            foreach (var festival in source is Dictionary<DateOnly, List<Festival>> days ? days.GetValueOrDefault(day) ?? [] : ChineseFestivals.On(day))
                if ((festival.DayOff || !_daysOffOnly) && !found.Any(other => other.Name == festival.Name)) found.Add(festival);
        return found;
    }

    public HolidayBreak? Break(DateOnly day) => _breaks.GetValueOrDefault(day);

    // Every region with festivals to show, by its name in the interface language.
    public static IReadOnlyList<Region> Regions()
        => [.. Lines().Where(line => line.Section == "regions").Select(line => line.Text.Split('|')).Select(parts => new Region(parts[0], parts[1], parts[2]))
            .OrderBy(region => region.Name, StringComparer.Create(Loc.Culture, true))];

    // The country Windows' name of a time zone stands for first ("China Standard Time" is China's); null for one of no country.
    internal static string? ZoneCountry(string zone)
    {
        foreach (var (section, line) in Lines())
            if (section == "zones" && line.Length == zone.Length + 3 && line.StartsWith(zone, StringComparison.Ordinal) && line[zone.Length] == '|') return line[^2..];
        return null;
    }

    // "4h:107,457": the name's place in the list, h a public holiday, e estimated, o in lieu, then days since origin.
    private static Dictionary<DateOnly, List<Festival>> Days(string entries, List<string> names, DateOnly origin)
    {
        var days = new Dictionary<DateOnly, List<Festival>>();
        foreach (var entry in entries.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = entry.IndexOf(':'), digits = entry.AsSpan(0, colon).IndexOfAnyExceptInRange('0', '9');
            string flags = digits < 0 ? "" : entry[digits..colon];
            var name = names[int.Parse(entry.AsSpan(0, digits < 0 ? colon : digits), CultureInfo.InvariantCulture)].Split('|');
            var festival = new Festival(name[0], name[1], flags.Contains('h'), flags.Contains('o'), flags.Contains('e'));
            foreach (var number in entry[(colon + 1)..].Split(','))
            {
                var day = origin.AddDays(int.Parse(number, CultureInfo.InvariantCulture));
                if (!days.TryGetValue(day, out var list)) days[day] = list = [];
                list.Add(festival);
            }
        }
        return days;
    }

    // "春节|2026-02-15|9|2026-02-14,2026-02-28": the first day off, how many, and the days worked instead.
    private void AddBreak(string[] parts)
    {
        static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        int count = int.Parse(parts[2], CultureInfo.InvariantCulture);
        for (int i = 0; i < count; i++) _breaks[Day(parts[1]).AddDays(i)] = new(parts[0], true, i + 1, count);
        foreach (var worked in parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries)) _breaks[Day(worked)] = new(parts[0], false, 0, 0);
    }

    // The file's lines with the section each is in ("" for the comments over the first).
    private static IEnumerable<(string Section, string Text)> Lines()
    {
        using var stream = typeof(HolidayCalendar).Assembly.GetManifestResourceStream("BrimDeck.Core.Agenda.Holidays.txt")!;
        using var reader = new StreamReader(stream);
        string section = "";
        while (reader.ReadLine() is { } line)
            if (line.StartsWith('@')) section = line[1..].Split(' ')[0];
            else if (line.StartsWith("# name", StringComparison.Ordinal) || section.Length > 0 && line.Length > 0) yield return (section, line);
    }
}

// The festivals China keeps, by the lunar calendar, the sun and the Gregorian calendar.
internal static class ChineseFestivals
{
    private static readonly Dictionary<(int Month, int Day), Festival> Lunar = new()
    {
        [(1, 1)] = new("Spring Festival", "春节", true), [(1, 15)] = new("Lantern Festival", "元宵节", false), [(5, 5)] = new("Dragon Boat Festival", "端午节", true),
        [(7, 7)] = new("Qixi Festival", "七夕", false), [(8, 15)] = new("Mid-Autumn Festival", "中秋节", true), [(9, 9)] = new("Double Ninth Festival", "重阳节", false),
        [(12, 8)] = new("Laba Festival", "腊八节", false), [(12, 23)] = new("Little New Year", "小年", false)
    };
    private static readonly Dictionary<(int Month, int Day), Festival> Solar = new()
    {
        [(1, 1)] = new("New Year's Day", "元旦", true), [(2, 14)] = new("Valentine's Day", "情人节", false), [(3, 8)] = new("Women's Day", "妇女节", false),
        [(3, 12)] = new("Arbor Day", "植树节", false), [(5, 1)] = new("Labor Day", "劳动节", true), [(5, 4)] = new("Youth Day", "青年节", false),
        [(6, 1)] = new("Children's Day", "儿童节", false), [(7, 1)] = new("CPC Founding Day", "建党节", false), [(8, 1)] = new("Army Day", "建军节", false),
        [(9, 10)] = new("Teachers' Day", "教师节", false), [(10, 1)] = new("National Day", "国庆节", true), [(12, 25)] = new("Christmas Day", "圣诞节", false)
    };
    private static readonly Festival Eve = new("Chinese New Year's Eve", "除夕", true), Qingming = new("Qingming Festival", "清明节", true),
        Mothers = new("Mother's Day", "母亲节", false), Fathers = new("Father's Day", "父亲节", false);

    // The English name of one the file of days off names in Chinese.
    public static string English(string chinese)
        => Lunar.Values.Concat(Solar.Values).Append(Eve).Append(Qingming).FirstOrDefault(festival => festival.Chinese == chinese)?.English ?? chinese;

    public static IEnumerable<Festival> On(DateOnly day)
    {
        // The last day of the lunar year, whatever its number.
        if (CalendarSystems.Of(day.AddDays(1), CalendarSystem.Chinese) is { Month: 1, Day: 1, Leap: false }) yield return Eve;
        if (CalendarSystems.Of(day, CalendarSystem.Chinese) is { Leap: false } date && Lunar.TryGetValue((date.Month, date.Day), out var lunar)) yield return lunar;
        if (day.Month == 4 && SolarTerms.On(day) == SolarTerms.Qingming) yield return Qingming;
        if (Solar.TryGetValue((day.Month, day.Day), out var solar)) yield return solar;
        if (day.DayOfWeek != DayOfWeek.Sunday) yield break;
        if (day is { Month: 5, Day: > 7 and <= 14 }) yield return Mothers;
        if (day is { Month: 6, Day: > 14 and <= 21 }) yield return Fathers;
    }
}
