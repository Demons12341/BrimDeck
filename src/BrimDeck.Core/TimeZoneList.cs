using System.Globalization;

namespace BrimDeck.Core;

// The time zones of the settings' list (DeckSettings.TimeZone), as Windows names them, with the offset each has at present:
// Windows' own names give the winter one all year. Windows often names a zone by a region ("东部时间"), so large cities it leaves
// out can be searched for as well (Cities).
public sealed class TimeZoneList
{
    public sealed record Entry(TimeZoneInfo Zone, string Name, string[] Terms)
    {
        public string Id => Zone.Id;
        public TimeSpan Offset(DateTimeOffset now) => Zone.GetUtcOffset(now);
        public string Label(DateTimeOffset now) => OffsetText(Offset(now)) + "  " + Name;
    }

    private static readonly Dictionary<string, string[]> Cities = new(StringComparer.Ordinal)
    {
        ["China Standard Time"] = ["上海", "Shanghai", "深圳", "Shenzhen", "广州", "Guangzhou", "成都", "Chengdu", "杭州", "Hangzhou", "武汉", "西安", "澳门", "Macau"],
        ["Eastern Standard Time"] = ["纽约", "New York", "华盛顿", "Washington", "波士顿", "Boston", "迈阿密", "Miami", "亚特兰大", "Atlanta", "多伦多", "Toronto", "蒙特利尔", "Montreal"],
        ["Central Standard Time"] = ["芝加哥", "Chicago", "休斯敦", "休斯顿", "Houston", "达拉斯", "Dallas", "奥斯汀", "Austin"],
        ["Mountain Standard Time"] = ["丹佛", "Denver", "盐湖城", "Salt Lake City"],
        ["US Mountain Standard Time"] = ["凤凰城", "Phoenix"],
        ["Pacific Standard Time"] = ["洛杉矶", "Los Angeles", "旧金山", "San Francisco", "硅谷", "西雅图", "Seattle", "圣迭戈", "San Diego", "拉斯维加斯", "Las Vegas"],
        ["British Columbia Standard Time"] = ["温哥华", "Vancouver"],
        ["Alberta Standard Time"] = ["卡尔加里", "Calgary", "埃德蒙顿", "Edmonton"],
        ["Manitoba Standard Time"] = ["温尼伯", "Winnipeg", "马尼托巴"],
        ["Hawaiian Standard Time"] = ["檀香山", "火奴鲁鲁", "Honolulu"],
        ["E. South America Standard Time"] = ["圣保罗", "Sao Paulo", "里约热内卢", "Rio de Janeiro"],
        ["W. Europe Standard Time"] = ["法兰克福", "Frankfurt", "慕尼黑", "Munich", "苏黎世", "Zurich", "日内瓦", "Geneva", "米兰", "Milan"],
        ["Romance Standard Time"] = ["巴塞罗那", "Barcelona"],
        ["Arabian Standard Time"] = ["迪拜", "Dubai"],
        ["Pakistan Standard Time"] = ["拉合尔", "Lahore"],
        ["India Standard Time"] = ["班加罗尔", "Bangalore", "Bengaluru", "海得拉巴", "Hyderabad"],
        ["SE Asia Standard Time"] = ["胡志明市", "Ho Chi Minh"],
        ["Singapore Standard Time"] = ["马尼拉", "Manila"],
        ["Korea Standard Time"] = ["釜山", "Busan"],
        ["Tokyo Standard Time"] = ["京都", "Kyoto", "名古屋", "Nagoya"]
    };

    private readonly IReadOnlyList<Entry> _entries;
    private TimeZoneList(IReadOnlyList<Entry> entries) => _entries = entries;

    // Reads Windows' zones with their names in the language of culture. It takes about a third of a second, so off the UI thread.
    public static TimeZoneList Read(CultureInfo culture)
        => InLanguage(culture, () => new TimeZoneList([.. TimeZoneInfo.GetSystemTimeZones().Select(zone =>
        {
            string name = NameOf(zone);
            return new Entry(zone, name, [.. new[] { name, zone.StandardName, zone.Id }.Concat(Cities.GetValueOrDefault(zone.Id) ?? []).Select(Fold).Distinct()]);
        })]));

    // One zone's label, for the box while the list is closed; null for a zone this PC does not have.
    public static string? Label(string id, CultureInfo culture, DateTimeOffset now)
        => InLanguage(culture, () => TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? new Entry(zone, NameOf(zone), []).Label(now) : null);

    // From west to east as the offsets are now, in Windows' order where they are the same.
    public IReadOnlyList<Entry> All(DateTimeOffset now) => [.. _entries.OrderBy(entry => entry.Offset(now))];

    // The zones whose name or city holds text, those that begin with it first; for an offset ("+9", "utc-5") the zones at it now.
    public IReadOnlyList<Entry> Find(string text, DateTimeOffset now)
    {
        string query = Fold(text);
        if (query.Length == 0) return All(now);
        if (ParseOffset(text) is { } offset) return [.. All(now).Where(entry => entry.Offset(now) == offset)];
        return [.. All(now).Select(entry => (Entry: entry, Rank: entry.Terms.Min(Rank)))
            .Where(found => found.Rank < 3).OrderBy(found => found.Rank).Select(found => found.Entry)];
        int Rank(string term) => term == query ? 0 : term.StartsWith(query, StringComparison.Ordinal) ? 1 : term.Contains(query, StringComparison.Ordinal) ? 2 : 3;
    }

    public static string OffsetText(TimeSpan offset) => "UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.ToString("hh\\:mm", CultureInfo.InvariantCulture);

    // "+9", "-5", "utc+8", "GMT+5:30", "+0530". Null without a sign, so a plain number is only looked for in the names.
    public static TimeSpan? ParseOffset(string text)
    {
        string body = text.Replace(" ", "", StringComparison.Ordinal).Replace('：', ':').Replace('＋', '+').Replace('−', '-').ToUpperInvariant();
        if (body.StartsWith("UTC", StringComparison.Ordinal) || body.StartsWith("GMT", StringComparison.Ordinal)) body = body[3..];
        if (body.Length is < 2 or > 6 || body[0] is not ('+' or '-')) return null;
        string[] parts = body[1..].Split(':');
        if (parts is [{ Length: 3 or 4 } joined]) parts = [joined[..^2], joined[^2..]];
        if (parts.Length > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int hours) || hours > 14) return null;
        int minutes = 0;
        if (parts.Length == 2 && (parts[1].Length != 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minutes) || minutes > 59)) return null;
        var offset = new TimeSpan(hours, minutes, 0);
        return body[0] == '-' ? -offset : offset;
    }

    // Windows writes "(UTC+09:00) 大阪，札幌，东京".
    private static string NameOf(TimeZoneInfo zone)
    {
        string name = zone.DisplayName;
        int end = name.StartsWith('(') ? name.IndexOf(") ", StringComparison.Ordinal) : -1;
        return end > 0 ? name[(end + 2)..] : name;
    }

    private static string Fold(string text) => new([.. text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant)]);

    // .NET names the zones in the language of the thread that first reads them, and keeps those names.
    private static T InLanguage<T>(CultureInfo culture, Func<T> read)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture;
            TimeZoneInfo.ClearCachedData();
            return read();
        }
        finally { CultureInfo.CurrentUICulture = before; }
    }
}
