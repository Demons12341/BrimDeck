using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace BrimDeck.Core;

public static partial class LocalLyricFiles
{
    private static readonly XNamespace TtmNamespace = "http://www.w3.org/ns/ttml#metadata";

    private sealed record TtmlSegment(string Text, double? Begin, double? End);
    private sealed record TtmlParsed(string Title, string Artist, string Album, double Seconds, LocalLyricKind Kind, Lyrics Lyrics);

    private static LocalLyricInfo? DescribeTtml(string path)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        if (ParseTtml(DecodeText(bytes), "") is not { } parsed) return null;
        return FinalizeInfo(path, ".ttml", parsed.Title, parsed.Artist, parsed.Album, parsed.Seconds, parsed.Kind, checkSiblingAudio: true);
    }

    private static Lyrics? LoadTtml(string path, double duration, string source)
    {
        if (ReadBoundedBytes(path) is not { } bytes) return null;
        return ParseTtml(DecodeText(bytes), source)?.Lyrics;
    }

    private static TtmlParsed? ParseTtml(string ttml, string source)
    {
        XDocument doc;
        try
        {
            using var reader = XmlReader.Create(new StringReader(ttml), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = MaxBytes,
            });
            doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException) { return null; }

        if (doc.Root is not { Name.LocalName: "tt" } root) return null;
        XNamespace ns = root.Name.Namespace;
        var body = root.Element(ns + "body");
        if (body is null) return null;

        string title = "", album = "";
        var artists = new List<string>();
        if (root.Element(ns + "head") is { } head)
        {
            foreach (var metadata in head.Elements().Where(e => e.Name.LocalName == "metadata"))
            {
                foreach (var child in metadata.Elements())
                {
                    if (child.Name == TtmNamespace + "title" || child.Name.LocalName == "title")
                    {
                        string value = child.Value.Trim();
                        if (title.Length == 0 && value.Length > 0) title = value;
                    }
                    else if (child.Name.LocalName == "meta")
                    {
                        string key = ((string?)child.Attribute("key") ?? "").Trim();
                        string value = ((string?)child.Attribute("value") ?? "").Trim();
                        if (key.Length == 0 || value.Length == 0) continue;
                        if (key.Equals("musicName", StringComparison.OrdinalIgnoreCase) && title.Length == 0) title = value;
                        else if (key.Equals("artists", StringComparison.OrdinalIgnoreCase) || key.Equals("artist", StringComparison.OrdinalIgnoreCase)) artists.Add(value);
                        else if (key.Equals("album", StringComparison.OrdinalIgnoreCase) && album.Length == 0) album = value;
                    }
                }
            }
        }

        double seconds = TryParseTtmlTime((string?)body.Attribute("dur"), out double bodyDur) ? bodyDur : 0;

        var rows = new List<(double? Start, string Text, IReadOnlyList<LyricWord>? Words)>();
        bool hasWords = false, hasTimedLines = false;

        foreach (var p in body.Descendants(ns + "p"))
        {
            if (IsSkippedTtmlElement(p)) continue;
            var segments = new List<TtmlSegment>();
            CollectTtmlSegments(p, ns, segments);
            if (segments.Count == 0) continue;

            double? pBegin = TryParseTtmlTime((string?)p.Attribute("begin"), out double pb) ? pb : null;
            bool lineHasTimedSpans = segments.Any(s => s.Begin.HasValue);
            if (lineHasTimedSpans)
            {
                if (BuildWordTimedTtmlLine(segments, out string text, out var words))
                {
                    double start = pBegin ?? words[0].Time;
                    rows.Add((start, text, words));
                    hasWords = true;
                    hasTimedLines = true;
                }
            }
            else
            {
                string text = JoinPlainTtmlSegments(segments);
                if (text.Length == 0) continue;
                rows.Add((pBegin, text, null));
                if (pBegin.HasValue) hasTimedLines = true;
            }
        }

        if (rows.Count == 0) return null;

        Lyrics lyrics;
        LocalLyricKind kind;
        if (!hasTimedLines)
        {
            kind = LocalLyricKind.Plain;
            lyrics = Lyrics.InstrumentalNotice(rows.Select(r => r.Text))
                ? new Lyrics([], true, source, Instrumental: true)
                : new Lyrics(rows.Select(r => new LyricLine(0, r.Text)).ToArray(), false, source);
        }
        else
        {
            kind = hasWords ? LocalLyricKind.Word : LocalLyricKind.Line;
            var timed = rows.Where(r => r.Start.HasValue)
                .OrderBy(r => r.Start!.Value)
                .Select(r => new LyricLine(r.Start!.Value, r.Text, r.Words))
                .ToList();
            if (timed.Count == 0) return null;
            lyrics = Lyrics.InstrumentalNotice(timed.Select(l => l.Text))
                ? new Lyrics([], true, source, Instrumental: true)
                : new Lyrics(Lyrics.WithoutShortGaps(timed), true, source);
        }

        string artist = string.Join(" / ", artists);
        return new TtmlParsed(title, artist, album, seconds, kind, lyrics);
    }

    private static bool IsSkippedTtmlElement(XElement element)
    {
        string? role = (string?)element.Attribute(TtmNamespace + "role") ?? (string?)element.Attribute("role");
        if (string.IsNullOrEmpty(role)) return false;
        return role.Equals("x-bg", StringComparison.OrdinalIgnoreCase)
            || role.Equals("x-translation", StringComparison.OrdinalIgnoreCase)
            || role.Equals("x-roman", StringComparison.OrdinalIgnoreCase);
    }

    private static void CollectTtmlSegments(XElement container, XNamespace ns, List<TtmlSegment> segments)
    {
        foreach (var node in container.Nodes())
        {
            if (node is XText text)
            {
                if (text.Value.Length > 0) segments.Add(new TtmlSegment(text.Value, null, null));
                continue;
            }
            if (node is not XElement child) continue;
            if (child.Name == ns + "br")
            {
                segments.Add(new TtmlSegment("\n", null, null));
                continue;
            }
            if (IsSkippedTtmlElement(child)) continue;
            if (child.Name == ns + "span")
            {
                // If a span carries timing and has no nested timed spans, treat it as a single word unit.
                bool hasBegin = TryParseTtmlTime((string?)child.Attribute("begin"), out double begin);
                bool hasNestedTimed = child.Descendants(ns + "span").Any(s => !IsSkippedTtmlElement(s) && TryParseTtmlTime((string?)s.Attribute("begin"), out _));
                if (hasBegin && !hasNestedTimed)
                {
                    string inner = ExtractSpanText(child, ns);
                    if (inner.Length > 0)
                    {
                        double? end = TryParseTtmlTime((string?)child.Attribute("end"), out double e) ? e : null;
                        segments.Add(new TtmlSegment(inner, begin, end));
                    }
                    continue;
                }
            }
            CollectTtmlSegments(child, ns, segments);
        }
    }

    private static string ExtractSpanText(XElement span, XNamespace ns)
    {
        var sb = new StringBuilder();
        foreach (var node in span.Nodes())
        {
            if (node is XText text) sb.Append(text.Value);
            else if (node is XElement child)
            {
                if (child.Name == ns + "br") sb.Append('\n');
                else if (!IsSkippedTtmlElement(child)) sb.Append(ExtractSpanText(child, ns));
            }
        }
        return sb.ToString();
    }

    private static bool BuildWordTimedTtmlLine(List<TtmlSegment> segments, out string text, out List<LyricWord> words)
    {
        words = [];
        var builder = new StringBuilder();
        var pendingLead = new StringBuilder();

        for (int i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.Begin is { } begin)
            {
                string piece = seg.Text;
                if (builder.Length == 0 && pendingLead.Length == 0)
                    piece = piece.TrimStart();
                if (piece.Length == 0 && pendingLead.Length == 0) continue;

                double dur = seg.End is { } end && end > begin ? end - begin : 0;
                int count = pendingLead.Length + piece.Length;
                if (pendingLead.Length > 0)
                {
                    builder.Append(pendingLead);
                    pendingLead.Clear();
                }
                builder.Append(piece);
                words.Add(new LyricWord(begin, count, dur));
            }
            else
            {
                // Pure newline/indentation whitespace between spans from pretty-printed XML is dropped unless needed to separate ASCII words.
                string gap = seg.Text;
                if (string.IsNullOrWhiteSpace(gap))
                {
                    if (builder.Length == 0 && pendingLead.Length == 0) continue;
                    bool hasMoreText = false;
                    char nextChar = '\0';
                    for (int j = i + 1; j < segments.Count; j++)
                    {
                        string t = segments[j].Text.TrimStart();
                        if (t.Length > 0) { hasMoreText = true; nextChar = t[0]; break; }
                    }
                    if (!hasMoreText) continue;
                    if (gap.IndexOfAny(['\r', '\n']) >= 0)
                    {
                        char prevChar = builder.Length > 0 ? builder[^1] : '\0';
                        gap = IsAsciiWordChar(prevChar) && IsAsciiWordChar(nextChar) ? " " : "";
                    }
                }
                if (gap.Length == 0) continue;
                if (words.Count > 0)
                {
                    builder.Append(gap);
                    words[^1] = words[^1] with { Count = words[^1].Count + gap.Length };
                }
                else
                {
                    string trimmed = gap.TrimStart();
                    if (trimmed.Length > 0) pendingLead.Append(trimmed);
                }
            }
        }

        text = builder.ToString();
        int trailing = text.Length - text.TrimEnd().Length;
        if (trailing > 0)
        {
            text = text[..^trailing];
            int drop = trailing;
            while (drop > 0 && words.Count > 0)
            {
                if (words[^1].Count <= drop) { drop -= words[^1].Count; words.RemoveAt(words.Count - 1); }
                else { words[^1] = words[^1] with { Count = words[^1].Count - drop }; drop = 0; }
            }
        }
        return text.Length > 0 && words.Count > 0;
    }

    private static bool IsAsciiWordChar(char c) => (c is >= 'a' and <= 'z') || (c is >= 'A' and <= 'Z') || (c is >= '0' and <= '9');

    private static string JoinPlainTtmlSegments(List<TtmlSegment> segments)
    {
        var sb = new StringBuilder();
        foreach (var seg in segments) sb.Append(seg.Text);
        return sb.ToString().Trim();
    }

    // Parses TTML clock times: "12.345", "12.345s", "12345ms", "1:02.3", "01:02:03.456".
    internal static bool TryParseTtmlTime(string? value, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;
        string s = value.Trim();
        if (s.EndsWith("ms", StringComparison.OrdinalIgnoreCase))
        {
            if (!double.TryParse(s[..^2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double ms) || !double.IsFinite(ms) || ms < 0)
                return false;
            seconds = ms / 1000.0;
            return true;
        }
        if (s.EndsWith('s') || s.EndsWith('S'))
        {
            s = s[..^1];
            if (s.IndexOf(':') < 0)
            {
                if (!double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double sec) || !double.IsFinite(sec) || sec < 0)
                    return false;
                seconds = sec;
                return true;
            }
        }
        else if (s.EndsWith('m') || s.EndsWith('M'))
        {
            if (!double.TryParse(s[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double mins) || !double.IsFinite(mins) || mins < 0)
                return false;
            seconds = mins * 60.0;
            return true;
        }
        else if (s.EndsWith('h') || s.EndsWith('H'))
        {
            if (!double.TryParse(s[..^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double hrs) || !double.IsFinite(hrs) || hrs < 0)
                return false;
            seconds = hrs * 3600.0;
            return true;
        }

        var parts = s.Split(':');
        if (parts.Length is < 1 or > 3) return false;
        double total = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], style, CultureInfo.InvariantCulture, out double num) || !double.IsFinite(num) || num < 0)
                return false;
            total = total * 60.0 + num;
        }
        seconds = total;
        return true;
    }
}
