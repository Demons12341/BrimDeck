using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

// Lyrics KuGou keeps for the songs it played: a KRC file each in its lyric folder, the LyricPath in KuGou.ini (UTF-16, in
// %APPDATA%\KuGou8; measured: D:\KuGou\Lyric), named "Artist - Title-<hash>-<number>-<hex>.krc". The hash is the song's own
// (measured: the hash KuGou's song search lists for it), the one KuGou's full control reports; a song with it takes the file of
// that hash whatever its name says (measured: "DYvine - 琵琶曲" holds the lyrics of "琵琶曲 (1.1Xdj氛围版)"). A song without it
// takes a file named with its title and artist. The lyrics are KuGou's own, timed to the recording KuGou plays.
public sealed partial class LyricsService
{
    public const string KugouLocalSource = "酷狗音乐（本机）";
    private const int MaxKrcBytes = 2 * 1024 * 1024;
    // A KRC file is "krc1", then zlib data XORed with this key, repeated.
    private static readonly byte[] KrcKey = [0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47, 0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69];
    [GeneratedRegex(@"\A(?<artist>.+?) - (?<title>.+)-(?<hash>[0-9a-fA-F]{32})-[0-9]+-[0-9a-fA-F]+\z")] private static partial Regex KrcFileNameRegex();
    [GeneratedRegex(@"^\[total:(\d{1,9})\]", RegexOptions.Multiline)] private static partial Regex KrcTotalRegex();
    [GeneratedRegex(@"\A\[offset:([+-]?\d+)\]\z", RegexOptions.IgnoreCase)] private static partial Regex KrcOffsetRegex();
    [GeneratedRegex(@"\A\[(\d{1,9}),(\d{1,9})\](.*)\z")] private static partial Regex KrcTimedRegex();
    [GeneratedRegex(@"<(\d+),(\d+),\d+>")] private static partial Regex KrcWordTagRegex();
    [GeneratedRegex(@"\A\[language:([A-Za-z0-9+/=_-]+)\]\z")] private static partial Regex KrcLanguageRegex();
    private readonly Func<string?> _kugouLyricFolder;
    private FileSystemWatcher? _kugouWatcher;
    // Raised on a worker thread when KuGou writes a lyric file, which it may do after the song has started.
    public event Action? KugouLyricsWritten;

    // KuGou's lyric folder as its settings name it; null when KuGou is not set up or the folder is gone.
    public static string? KugouLyricFolder()
    {
        try
        {
            var ini = new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KuGou8", "KuGou.ini"));
            if (!ini.Exists || ini.Length > 1024 * 1024) return null;
            using var reader = new StreamReader(ini.FullName, Encoding.Unicode, detectEncodingFromByteOrderMarks: true);
            for (string? line; (line = reader.ReadLine()) is not null;)
            {
                int equals = line.IndexOf('=');
                if (equals < 0 || !line[..equals].Trim().Equals("LyricPath", StringComparison.OrdinalIgnoreCase)) continue;
                string folder = line[(equals + 1)..].Trim().Trim('"');
                return folder.Length > 0 && Path.IsPathFullyQualified(folder) && Directory.Exists(folder) ? folder : null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return null;
    }

    private Lyrics FindKugouLocal(MediaTrack track)
    {
        if (_kugouLyricFolder() is not { } folder) return Lyrics.Empty;
        WatchKugouFolder(folder);
        string hash = track.SongId.StartsWith("kugou:", StringComparison.Ordinal) ? track.SongId[6..] : "";
        (FileInfo File, Match Name)[] named;
        try
        {
            named = [.. new DirectoryInfo(folder).EnumerateFiles("*.krc").Where(file => file.Length <= MaxKrcBytes).OrderByDescending(file => file.LastWriteTimeUtc)
                .Select(file => (file, KrcFileNameRegex().Match(Path.GetFileNameWithoutExtension(file.Name)))).Where(row => row.Item2.Success)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Lyrics.Empty; }
        // Without the hash a file's name is all there is to go by, and a name may leave out the version (see above): only the
        // title itself is taken, and the length the file records, when it records one (most do not, measured).
        var files = hash.Length > 0
            ? named.Where(row => row.Name.Groups["hash"].Value.Equals(hash, StringComparison.OrdinalIgnoreCase))
            : named.Where(row => FitOf(track, row.Name.Groups["title"].Value, row.Name.Groups["artist"].Value, track.Duration.TotalSeconds) is { Title: 0 });
        foreach (var (file, _) in files)
        {
            string? krc;
            try { krc = DecodeKrc(File.ReadAllBytes(file.FullName)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (krc is null || hash.Length == 0 && track.Duration > TimeSpan.Zero && KrcLength(krc) is { } length && Math.Abs(length - track.Duration.TotalSeconds) > 2) continue;
            var lyrics = ParseKrc(krc, track.Duration.TotalSeconds);
            if (lyrics.Lines.Count > 0 || lyrics.Instrumental) return lyrics;
        }
        return Lyrics.Empty;
    }

    // The KRC text, or null for a file that is not one.
    internal static string? DecodeKrc(byte[] data)
    {
        if (data.Length < 4 || data.Length > MaxKrcBytes || !data.AsSpan(0, 4).SequenceEqual("krc1"u8)) return null;
        var body = new byte[data.Length - 4];
        for (int i = 0; i < body.Length; i++) body[i] = (byte)(data[i + 4] ^ KrcKey[i % KrcKey.Length]);
        try
        {
            using var zlib = new ZLibStream(new MemoryStream(body), CompressionMode.Decompress);
            using var text = new MemoryStream();
            var chunk = new byte[16384];
            for (int read; (read = zlib.Read(chunk)) > 0;)
            {
                if (text.Length + read > MaxKrcBytes) return null;
                text.Write(chunk, 0, read);
            }
            return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length).TrimStart('\uFEFF');
        }
        catch (InvalidDataException) { return null; }
    }

    // The song's length in seconds as the KRC's [total:] records it; null when it records none (0).
    private static double? KrcLength(string krc) =>
        KrcTotalRegex().Match(krc) is { Success: true } total && long.Parse(total.Groups[1].Value, CultureInfo.InvariantCulture) is > 0 and var ms
            ? ms / 1000.0 : null;

    // A KRC line is "[start,length]" in milliseconds, then its words, each after a "<offset,length,0>" tag whose offset is
    // from the line's start and whose length is how long the word is sung. The words are kept so the line can light up as it
    // is sung (Karaoke), and so is the file's [language:] field: its type 1 entry holds a translation of each timed row, row
    // for row (type 0 is the song's pronunciation, not shown). A blank line marks a line that ends before the next one starts;
    // FromLines keeps the blank only for a pause of Lyrics.Gap or longer. The [offset:] header shifts every time as in Parse.
    internal static Lyrics ParseKrc(string krc, double duration)
    {
        double offset = 0;
        List<string> translations = [];
        var rows = new List<(long Start, long End, string Tail, int Order)>();
        foreach (string raw in krc.Split('\n'))
        {
            string line = raw.Trim();
            if (KrcOffsetRegex().Match(line) is { Success: true } offsetMatch)
            {
                if (int.TryParse(offsetMatch.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int ms)) offset = ms / 1000.0;
                continue;
            }
            if (KrcLanguageRegex().Match(line) is { Success: true } language) { translations = ParseKrcTranslations(language.Groups[1].Value); continue; }
            var timed = KrcTimedRegex().Match(line);
            if (!timed.Success) continue;
            long start = long.Parse(timed.Groups[1].Value, CultureInfo.InvariantCulture), length = long.Parse(timed.Groups[2].Value, CultureInfo.InvariantCulture);
            rows.Add((start, start + length, timed.Groups[3].Value, rows.Count));
        }
        rows.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : a.Order.CompareTo(b.Order));
        bool aligned = translations.Count == rows.Count;
        var lines = new List<LyricLine>(rows.Count + 4);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            double start = Math.Max(0, row.Start / 1000.0 + offset), end = Math.Max(start, row.End / 1000.0 + offset);
            string translation = aligned ? translations[row.Order] : "";
            var (text, words) = ParseKrcWords(row.Tail, row.Start / 1000.0 + offset);
            if (text.Length == 0 || translation == text || translation == "//") translation = "";
            lines.Add(new LyricLine(start, text, words, translation));
            if (row.End > row.Start && (i + 1 == rows.Count || rows[i + 1].Start > row.End)) lines.Add(new LyricLine(end, ""));
        }
        return Lyrics.FromLines(lines, KugouLocalSource) with { RecordingSeconds = KrcLength(krc) ?? 0 };
    }
    // The words of one KRC row: each tag gives the word's offset from the line's start and how long it is sung, and the
    // fragment after it is the word. A tag with no text closes the word before it. As in Lyrics' word-timed LRC, text
    // before the first tag rides on the first word and whitespace trimmed off the line comes off its edge words, so the
    // words always cover exactly the shown text.
    private static (string Text, IReadOnlyList<LyricWord>? Words) ParseKrcWords(string tail, double lineStartSeconds)
    {
        var matches = KrcWordTagRegex().Matches(tail);
        if (matches.Count == 0) return (tail.Trim(), null);
        var words = new List<LyricWord>();
        var builder = new StringBuilder();
        int lead = matches[0].Index;
        builder.Append(tail, 0, lead);
        for (int i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            string fragment = tail[(match.Index + match.Length)..(i + 1 < matches.Count ? matches[i + 1].Index : tail.Length)];
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int offsetMs) ||
                !int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int lengthMs))
                return (KrcWordTagRegex().Replace(tail, "").Trim(), null);
            double time = lineStartSeconds + offsetMs / 1000.0;
            if (fragment.Length == 0)
            {
                if (words.Count > 0 && words[^1].Duration <= 0 && time > words[^1].Time)
                    words[^1] = words[^1] with { Duration = time - words[^1].Time };
                continue;
            }
            words.Add(new LyricWord(time, fragment.Length + lead, Math.Max(0, lengthMs / 1000.0)));
            lead = 0;
            builder.Append(fragment);
        }
        string text = builder.ToString().Trim();
        if (words.Count > 0 && text.Length < builder.Length)
        {
            int droppedLead = 0;
            while (droppedLead < builder.Length && char.IsWhiteSpace(builder[droppedLead])) droppedLead++;
            int droppedTrail = 0;
            while (droppedTrail < builder.Length - droppedLead && char.IsWhiteSpace(builder[^(1 + droppedTrail)])) droppedTrail++;
            for (int i = 0; i < words.Count && droppedLead > 0; i++)
            {
                int drop = Math.Min(words[i].Count, droppedLead);
                words[i] = words[i] with { Count = words[i].Count - drop };
                droppedLead -= drop;
            }
            for (int i = words.Count - 1; i >= 0 && droppedTrail > 0; i--)
            {
                int drop = Math.Min(words[i].Count, droppedTrail);
                words[i] = words[i] with { Count = words[i].Count - drop };
                droppedTrail -= drop;
            }
            words.RemoveAll(word => word.Count == 0);
        }
        return (text, words.Count > 0 ? words : null);
    }
    // The translation rows of a KRC's [language:] field: a base64 JSON object whose "content" holds entries with a "type"
    // and a "lyricContent" of rows (each row a string or a list of fragments). Type 1 is the translation; each row lines up
    // with the timed row of the same index.
    private static List<string> ParseKrcTranslations(string encoded)
    {
        try
        {
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) return [];
            foreach (var entry in content.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object ||
                    !entry.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.Number ||
                    !type.TryGetInt32(out int kind) || kind != 1 ||
                    !entry.TryGetProperty("lyricContent", out var rows) || rows.ValueKind != JsonValueKind.Array) continue;
                var result = new List<string>();
                foreach (var row in rows.EnumerateArray())
                {
                    string text = row.ValueKind switch
                    {
                        JsonValueKind.String => row.GetString() ?? "",
                        JsonValueKind.Array => string.Concat(row.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.String).Select(part => part.GetString() ?? "")),
                        _ => ""
                    };
                    result.Add(text.Trim());
                }
                return result;
            }
        }
        catch (Exception ex) when (ex is FormatException or JsonException or ArgumentException) { }
        return [];
    }

    // The lyric folder is watched from the first lookup until Rest(), disposal, or until KuGou names another folder.
    private void WatchKugouFolder(string folder)
    {
        lock (_cacheGate)
        {
            if (_kugouWatcher?.Path == folder) return;
            _kugouWatcher?.Dispose(); _kugouWatcher = null;
        }
        try
        {
            var watcher = new FileSystemWatcher(folder, "*.krc") { NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite };
            watcher.Created += (_, _) => KugouLyricsWritten?.Invoke();
            watcher.Changed += (_, _) => KugouLyricsWritten?.Invoke();
            watcher.Renamed += (_, _) => KugouLyricsWritten?.Invoke();
            watcher.EnableRaisingEvents = true;
            lock (_cacheGate)
            {
                _kugouWatcher?.Dispose();
                _kugouWatcher = watcher;
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException) { }
    }
}
