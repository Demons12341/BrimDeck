using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BrimDeck.Core;

public enum LocalLyricKind : byte { Plain, Line, Word }

// What a lyric file says about its song. "" when unknown; Seconds 0 when unknown.
public sealed record LocalLyricInfo(string Title, string Artist, string Album, double Seconds, LocalLyricKind Kind);

// Reads local lyric files (.lrc, .krc, .qrc, .ttml) and embedded lyrics in music files (.mp3, .flac, .m4a).
// Describe walks only headers and text frames so scanning a large music library skips covers and audio data.
public static partial class LocalLyricFiles
{
    public const int MaxBytes = 2 * 1024 * 1024;   // larger lyric files are skipped

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly string[] SiblingAudioExtensions = [".mp3", ".flac", ".m4a"];
    // GB18030 is not among .NET's own encodings: its provider is registered once, before the encoding is first asked for, also
    // when two threads (the library's and a lookup's) meet such a file at the same time.
    private static readonly Lazy<Encoding> Gb18030 = new(() => { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); return Encoding.GetEncoding(54936); });

    // By name only (no disk access): .lrc .krc .qrc .ttml, and music files .mp3 .flac .m4a. A .qrc whose name ends in
    // "_qmts.qrc" (translation) or "_qmroma.qrc" (romaji) is NOT a candidate.
    public static bool IsCandidate(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        if (ext.Equals(".lrc", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".krc", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".ttml", StringComparison.OrdinalIgnoreCase))
            return true;
        if (ext.Equals(".qrc", StringComparison.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(path);
            return !name.EndsWith("_qmts.qrc", StringComparison.OrdinalIgnoreCase)
                && !name.EndsWith("_qmroma.qrc", StringComparison.OrdinalIgnoreCase);
        }
        return IsMusicExtension(ext);
    }

    public static bool IsMusicFile(string path) => !string.IsNullOrWhiteSpace(path) && IsMusicExtension(Path.GetExtension(path));

    private static bool IsMusicExtension(string ext) =>
        ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".flac", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".m4a", StringComparison.OrdinalIgnoreCase);

    // Reads the file. null: the file holds no lyrics (or is not a format we read / is damaged / too big).
    // IOException / UnauthorizedAccessException propagate to the caller (transient errors are handled there).
    public static LocalLyricInfo? Describe(string path)
    {
        if (!IsCandidate(path)) return null;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".lrc" => DescribeLrc(path),
            ".krc" => DescribeKrc(path),
            ".qrc" => DescribeQrc(path),
            ".ttml" => DescribeTtml(path),
            ".mp3" or ".flac" or ".m4a" => DescribeMusic(path, ext),
            _ => null,
        };
    }

    // Reads and parses the lyrics. duration: the playing track's length in seconds (0 if unknown). source: goes into Lyrics.Source.
    // null when the file holds no lyrics. Same exception rule as Describe.
    public static Lyrics? Load(string path, double duration, string source)
    {
        if (!IsCandidate(path)) return null;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".lrc" => LoadLrc(path, duration, source),
            ".krc" => LoadKrc(path, duration, source),
            ".qrc" => LoadQrc(path, duration, source),
            ".ttml" => LoadTtml(path, duration, source),
            ".mp3" or ".flac" or ".m4a" => LoadMusic(path, ext, duration, source),
            _ => null,
        };
    }

    private static LocalLyricInfo? DescribeLrc(string path)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        string text = DecodeText(bytes);
        if (ClassifyLrcText(text) is not { } kind) return null;
        var (title, artist, album, seconds) = ParseLrcHeader(text);
        return FinalizeInfo(path, ".lrc", title, artist, album, seconds, kind, checkSiblingAudio: true);
    }

    private static Lyrics? LoadLrc(string path, double duration, string source)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        return ParseLrcOrPlain(DecodeText(bytes), duration, source);
    }

    private static LocalLyricInfo? DescribeKrc(string path)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        if (LyricsService.DecodeKrc(bytes) is not { } krc) return null;
        var parsed = LyricsService.ParseKrc(krc, 0);
        if (parsed.Lines.Count == 0 && !parsed.Instrumental) return null;
        var (title, artist, album, seconds) = ParseLrcHeader(krc);
        return FinalizeInfo(path, ".krc", title, artist, album, seconds, LocalLyricKind.Word, checkSiblingAudio: false);
    }

    private static Lyrics? LoadKrc(string path, double duration, string source)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        if (LyricsService.DecodeKrc(bytes) is not { } krc) return null;
        var lyrics = LyricsService.ParseKrc(krc, duration) with { Source = source };
        return lyrics.Lines.Count > 0 || lyrics.Instrumental ? lyrics : null;
    }

    // Reads a lyric file up to MaxBytes. Returns null when empty or larger than MaxBytes; IO errors propagate.
    internal static byte[]? ReadBoundedBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.CanSeek)
        {
            long length = stream.Length;
            if (length <= 0 || length > MaxBytes) return null;
        }
        using var buffer = new MemoryStream();
        var chunk = new byte[16384];
        for (int read; (read = stream.Read(chunk)) > 0;)
        {
            if (buffer.Length + read > MaxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.Length == 0 ? null : buffer.ToArray();
    }

    // Detects UTF-8 BOM, UTF-16 LE/BE BOM, strict UTF-8 without BOM, and falls back to GB18030 (Kuwo writes GBK without BOM).
    internal static string DecodeText(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        try
        {
            return StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return Gb18030.Value.GetString(bytes).TrimStart('\uFEFF');
        }
    }

    internal static (string Title, string Artist, string Album, double Seconds) ParseLrcHeader(string text)
    {
        string title = "", artist = "", album = "";
        double seconds = 0;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length < 5 || line[0] != '[' || line[^1] != ']') continue;
            int colon = line.IndexOf(':');
            if (colon <= 1) continue;
            string tag = line[1..colon].Trim();
            string value = line[(colon + 1)..^1].Trim();
            if (value.Length == 0) continue;
            if (tag.Equals("ti", StringComparison.OrdinalIgnoreCase) && title.Length == 0) title = value;
            else if (tag.Equals("ar", StringComparison.OrdinalIgnoreCase) && artist.Length == 0) artist = value;
            else if (tag.Equals("al", StringComparison.OrdinalIgnoreCase) && album.Length == 0) album = value;
            else if (tag.Equals("length", StringComparison.OrdinalIgnoreCase) && seconds <= 0 && TryParseClockLength(value, out double parsed)) seconds = parsed;
            else if (tag.Equals("total", StringComparison.OrdinalIgnoreCase) && seconds <= 0
                && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long ms) && ms > 0) seconds = ms / 1000.0;
        }
        return (title, artist, album, seconds);
    }

    internal static LocalLyricKind? ClassifyLrcText(string text)
    {
        bool hasTimed = false, hasWord = false, hasPlain = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            var stamps = Lyrics.StampRegex().Matches(line);
            if (stamps.Count > 0)
            {
                string body = line[(stamps[^1].Index + stamps[^1].Length)..];
                if (Lyrics.WordTagRegex().IsMatch(body))
                {
                    if (!string.IsNullOrWhiteSpace(Lyrics.WordTagRegex().Replace(body, "")))
                    {
                        hasTimed = true;
                        hasWord = true;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(body))
                {
                    hasTimed = true;
                }
                continue;
            }
            if (line[0] == '{' && line[^1] == '}' && line.Contains("\"tx\"", StringComparison.Ordinal))
            {
                hasTimed = true;
                continue;
            }
            if (!IsLrcMetadataTag(line)) hasPlain = true;
        }
        if (hasWord) return LocalLyricKind.Word;
        if (hasTimed) return LocalLyricKind.Line;
        return hasPlain ? LocalLyricKind.Plain : null;
    }

    internal static Lyrics? ParseLrcOrPlain(string text, double duration, string source)
    {
        if (ClassifyLrcText(text) is not { } kind) return null;
        Lyrics lyrics;
        if (kind is LocalLyricKind.Word or LocalLyricKind.Line)
        {
            lyrics = Lyrics.Parse(text, null, duration, source);
        }
        else
        {
            // Strip recognized LRC header tags so metadata-only lines are not shown as plain lyrics.
            var plain = new StringBuilder(text.Length);
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || IsLrcMetadataTag(line)) continue;
                plain.Append(line).Append('\n');
            }
            lyrics = Lyrics.Parse(null, plain.ToString(), duration, source);
        }
        return lyrics.Lines.Count > 0 || lyrics.Instrumental ? lyrics : null;
    }

    private static bool IsLrcMetadataTag(string trimmedLine)
    {
        if (trimmedLine.Length < 4 || trimmedLine[0] != '[' || trimmedLine[^1] != ']') return false;
        int colon = trimmedLine.IndexOf(':');
        if (colon <= 1) return false;
        string tag = trimmedLine[1..colon].Trim();
        return tag.Equals("ti", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("ar", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("al", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("au", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("by", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("offset", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("length", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("re", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("ve", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("ver", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("id", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("hash", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("sign", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("qq", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("total", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("language", StringComparison.OrdinalIgnoreCase)
            || tag.Equals("lr", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseClockLength(string value, out double seconds)
    {
        seconds = 0;
        var parts = value.Split(':');
        if (parts.Length is < 2 or > 3) return false;
        double total = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (part.Length == 0) return false;
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(part, style, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number) || number < 0)
                return false;
            total = total * 60 + number;
        }
        if (total <= 0) return false;
        seconds = total;
        return true;
    }

    internal static LocalLyricInfo FinalizeInfo(string path, string ext, string title, string artist, string album, double seconds, LocalLyricKind kind, bool checkSiblingAudio)
    {
        title = title.Trim();
        artist = artist.Trim();
        album = album.Trim();
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;

        if (checkSiblingAudio && (title.Length == 0 || artist.Length == 0))
        {
            if (ReadSiblingAudioTags(path) is { } sibling)
            {
                if (title.Length == 0) title = sibling.Title;
                if (artist.Length == 0) artist = sibling.Artist;
                if (album.Length == 0) album = sibling.Album;
                if (seconds <= 0 && sibling.Seconds > 0) seconds = sibling.Seconds;
            }
        }

        if (title.Length == 0 || artist.Length == 0 || (ext == ".qrc" && (album.Length == 0 || seconds <= 0)))
        {
            var fallback = ParseFileName(path, ext);
            if (title.Length == 0) title = fallback.Title;
            if (artist.Length == 0) artist = fallback.Artist;
            if (album.Length == 0) album = fallback.Album;
            if (seconds <= 0 && fallback.Seconds > 0) seconds = fallback.Seconds;
        }

        return new LocalLyricInfo(title.Trim(), artist.Trim(), album.Trim(), seconds > 0 ? seconds : 0, kind);
    }

    private static AudioMeta? ReadSiblingAudioTags(string lyricPath)
    {
        string? dir = Path.GetDirectoryName(lyricPath);
        string stem = Path.GetFileNameWithoutExtension(lyricPath);
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(stem)) return null;
        foreach (string ext in SiblingAudioExtensions)
        {
            string candidate = Path.Combine(dir, stem + ext);
            if (!File.Exists(candidate)) continue;
            try
            {
                var meta = ReadAudioMeta(candidate, ext, needLyrics: false);
                if (meta is not null && (meta.Title.Length > 0 || meta.Artist.Length > 0 || meta.Album.Length > 0))
                    return meta;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    internal static (string Title, string Artist, string Album, double Seconds) ParseFileName(string path, string ext)
    {
        string stem = Path.GetFileNameWithoutExtension(path).Trim();
        if (stem.Length == 0) return ("", "", "", 0);

        if (ext == ".krc")
        {
            var match = KugouNameRegex().Match(stem);
            if (match.Success)
                return (match.Groups["title"].Value.Trim(), match.Groups["artist"].Value.Trim(), "", 0);
        }

        if (ext == ".qrc")
        {
            string qrcStem = stem.EndsWith("_qm", StringComparison.OrdinalIgnoreCase) ? stem[..^3].TrimEnd() : stem;
            var match = QqNameRegex().Match(qrcStem);
            if (match.Success)
            {
                double secs = double.TryParse(match.Groups["seconds"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double s) && s > 0 ? s : 0;
                return (match.Groups["title"].Value.Trim(), match.Groups["artist"].Value.Trim(), match.Groups["album"].Value.Trim(), secs);
            }
            stem = qrcStem;
        }

        int spaced = stem.IndexOf(" - ", StringComparison.Ordinal);
        if (spaced > 0)
        {
            string artist = stem[..spaced].Trim();
            string title = stem[(spaced + 3)..].Trim();
            if (artist.Length > 0 && title.Length > 0) return (title, artist, "", 0);
        }
        else
        {
            int dash = stem.IndexOf('-');
            if (dash > 0)
            {
                string artist = stem[..dash].Trim();
                string title = stem[(dash + 1)..].Trim();
                if (artist.Length > 0 && title.Length > 0) return (title, artist, "", 0);
            }
        }

        return (stem, "", "", 0);
    }

    // Drops the blanks at the end of a word-timed line and takes them off its last words, so the words still cover the text.
    internal static string TrimTrailing(string text, List<LyricWord> words, params char[] blanks)
    {
        int drop = text.Length - (blanks.Length == 0 ? text.TrimEnd() : text.TrimEnd(blanks)).Length;
        if (drop == 0) return text;
        text = text[..^drop];
        while (drop > 0 && words.Count > 0)
        {
            if (words[^1].Count <= drop) { drop -= words[^1].Count; words.RemoveAt(words.Count - 1); }
            else { words[^1] = words[^1] with { Count = words[^1].Count - drop }; drop = 0; }
        }
        return text;
    }

    // Inflates a zlib stream of UTF-8 text (QRC, KRC), giving up past max bytes; throws InvalidDataException on bad data.
    internal static string? Inflate(Stream compressed, int max)
    {
        using var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionMode.Decompress);
        using var text = new MemoryStream();
        var chunk = new byte[16384];
        for (int read; (read = zlib.Read(chunk)) > 0;)
        {
            if (text.Length + read > max) return null;
            text.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length).TrimStart('\uFEFF');
    }

    [GeneratedRegex(@"\A(?<artist>.+?) - (?<title>.+)-[0-9a-fA-F]{32}-[0-9]+-[0-9a-fA-F]+\z")] private static partial Regex KugouNameRegex();
    [GeneratedRegex(@"\A(?<artist>.+?) - (?<title>.+) - (?<seconds>\d+(?:\.\d+)?) - (?<album>.*)\z")] private static partial Regex QqNameRegex();
}
