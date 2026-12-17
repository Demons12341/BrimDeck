using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Bodian Music's own lyrics, from the Kuwo lyric service it asks itself, by the song's Kuwo ID its log gives (BodianLog). The
// reply needs no sign-in and no other field (measured 2026-12-17: the ID alone gives the same lyric as Bodian's own request
// with the title and artist).
public sealed partial class LyricsService
{
    public const string BodianSource = "波点音乐";

    private async Task<Lyrics> FindBodian(string kuwoId, double duration, CancellationToken token)
    {
        string query = Convert.ToBase64String(Encoding.UTF8.GetBytes($"type=lyric&req=2&lrcx=1&rid={kuwoId}&corp=kuwo&fromchannel=bodian"));
        var data = await Get("https://mlyric.kuwo.cn/mobi.s?f=bodian&q=" + Uri.EscapeDataString(query), token);
        if (data is not { ValueKind: JsonValueKind.Object } root || !root.TryGetProperty("data", out var body) || body.ValueKind != JsonValueKind.Object) return Lyrics.Empty;
        string encoded = Str(body, "content");
        if (encoded.Length == 0) return Lyrics.Empty;
        string content;
        try { content = Encoding.UTF8.GetString(Convert.FromBase64String(encoded)); }
        catch (FormatException) { return Lyrics.Empty; }
        return ParseKuwo(content, duration);
    }

    // Kuwo's lyric is LRC. A word-timed one ("lrcx") names a key in its header, [kuwo:031], an octal number whose decimal tens and
    // units (here 25: 2 and 5) hide each word's time: a word is written <a,b>, sung (a + b) / (2 × tens) milliseconds after its
    // line's start for (a − b) / (2 × units) milliseconds. (Measured on several songs: every word then starts where the one before
    // it ends, or after a pause.) A translated song follows each line with its translation, stamped with the next line's time and
    // every word written <0,0>; such a row is left out when a sung line shares its time. The words are put on the song's clock
    // and read as NetEase's yrc. A lyric without the key is plain LRC.
    internal static Lyrics ParseKuwo(string lrc, double duration)
    {
        var key = KuwoKeyRegex().Match(lrc);
        if (!key.Success) return Lyrics.Parse(lrc, lrc, duration, BodianSource);
        int value = Convert.ToInt32(key.Groups[1].Value, 8);
        int tens = value / 10, units = value % 10;
        if (tens == 0 || units == 0) return Lyrics.Parse(lrc, lrc, duration, BodianSource);
        var rows = lrc.Split('\n');
        // The times of rows with sung words: a <0,0> row at one of them is a translation.
        var sung = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
            if (KuwoRowRegex().Match(row) is { Success: true } head && KuwoWordRegex().Matches(row).Any(w => w.Groups[1].Value != "0" || w.Groups[2].Value != "0"))
                sung.Add(head.Groups[1].Value);
        var yrc = new StringBuilder(lrc.Length);
        foreach (var row in rows)
        {
            var head = KuwoRowRegex().Match(row);
            if (!head.Success) { yrc.Append(row).Append('\n'); continue; }
            var words = KuwoWordRegex().Matches(row, head.Length);
            bool timed = words.Any(w => w.Groups[1].Value != "0" || w.Groups[2].Value != "0");
            if (!timed && sung.Contains(head.Groups[1].Value)) continue;
            if (!timed)
            {
                // A line without word times: its text alone, as LRC.
                yrc.Append(row, 0, head.Length).Append(KuwoWordRegex().Replace(row[head.Length..], "")).Append('\n');
                continue;
            }
            long start = (long)Math.Round(LrcSeconds(head) * 1000);
            var line = new StringBuilder();
            long end = start;
            for (int i = 0; i < words.Count; i++)
            {
                long a = long.Parse(words[i].Groups[1].Value, CultureInfo.InvariantCulture), b = long.Parse(words[i].Groups[2].Value, CultureInfo.InvariantCulture);
                long at = start + Math.Max(0, (a + b) / (2 * tens)), length = Math.Max(0, (a - b) / (2 * units));
                int from = words[i].Index + words[i].Length, to = i + 1 < words.Count ? words[i + 1].Index : row.Length;
                line.Append('(').Append(at).Append(',').Append(length).Append(",0)").Append(row, from, to - from);
                end = Math.Max(end, at + length);
            }
            yrc.Append('[').Append(start).Append(',').Append(end - start).Append(']').Append(line.ToString().TrimEnd('\r')).Append('\n');
        }
        return Lyrics.ParseYrc(yrc.ToString(), duration, BodianSource);
    }

    private static double LrcSeconds(Match head) =>
        int.Parse(head.Groups[2].Value, CultureInfo.InvariantCulture) * 60 + double.Parse(head.Groups[3].Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^\s*\[kuwo:([0-7]{1,4})\]\s*$", RegexOptions.Multiline)] private static partial Regex KuwoKeyRegex();
    [GeneratedRegex(@"\A\[((\d{1,3}):(\d{1,2}(?:\.\d{1,3})?))\]")] private static partial Regex KuwoRowRegex();
    [GeneratedRegex(@"<(-?\d{1,9}),(-?\d{1,9})>")] private static partial Regex KuwoWordRegex();
}
