using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit.Text;

namespace BrimDeck.Core.Mail;

public enum MailBlockKind { Paragraph, Heading, ListItem, Pre, Rule, Image }

[Flags]
public enum MailStyle { None = 0, Bold = 1, Italic = 2, Underline = 4, Strike = 8, Mono = 16, Alternative = 32 }

public sealed record MailSpan(string Text, MailStyle Style = MailStyle.None, string? Link = null);

// A run of adjacent images in one paragraph or table row. Dimensions are CSS pixels.
public sealed record MailImageLayout(int Row, bool Center, double Padding, double Width, double Height, double WidthPercent);

public sealed record MailBlock(MailBlockKind Kind, IReadOnlyList<MailSpan> Spans, int Quote = 0, int Heading = 0,
    int Indent = 0, string Marker = "", string? Source = null, string? Link = null, MailImageLayout? Layout = null, bool Center = false)
{
    public string Text => Marker + string.Concat(Spans.Select(s => s.Text));
}

public sealed record MailRichText(IReadOnlyList<MailBlock> Blocks)
{
    public string Text { get; } = string.Join('\n', Blocks.Select(b => b.Text).Where(t => t.Length > 0));

    // Parse the displayed (already masked) text. Keep the original characters and offsets for
    // selection, even when punctuation is outside a link or a www address needs a scheme.
    private static readonly Regex Address = new(
        """(?<![a-z0-9_@./-])(?:https?://|mailto:|www\.)[^\s<>"'，。；！？、“”‘’（）【】]+""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static IReadOnlyList<MailSpan> PlainSpans(string text)
    {
        var spans = new List<MailSpan>();
        int at = 0;
        foreach (Match match in Address.Matches(text))
        {
            string value = match.Value.TrimEnd('.', ',', ';', ':', '!', '?');
            if (value.Contains('•') || value.EndsWith('…') || value.Any(char.IsControl)) continue;
            int round = 0, square = 0;
            foreach (char c in value)
            {
                if (c == '(') round++;
                if (c == ')') round--;
                if (c == '[') square++;
                if (c == ']') square--;
            }
            int end = value.Length;
            while (end > 0)
            {
                if (value[end - 1] == ')' && round < 0) round++;
                else if (value[end - 1] == ']' && square < 0) square++;
                else break;
                end--;
            }
            value = value[..end];
            string url = value.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + value : value;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https" or "mailto")
                || uri.Host.Length == 0 || uri.Scheme == "mailto" && uri.UserInfo.Length == 0) continue;
            if (match.Index > at) spans.Add(new(text[at..match.Index]));
            spans.Add(new(value, Link: url));
            at = match.Index + value.Length;
        }
        if (at < text.Length) spans.Add(new(text[at..]));
        return spans;
    }

    public static MailRichText Parse(string html)
    {
        if (html.Length > MailWatch.MaxDownload) return new([]);
        try { return new Parser().Read(html); }
        // Keep the original plain notice if even the tokenizer cannot recover.
        catch (Exception) { return new([]); }
    }

    private sealed class Frame(string name)
    {
        public string Name => name;
        public MailStyle Style;
        public string? Link;
        public bool Hidden, Preserve, Pre, Boundary;
        // Text written directly at font-size 0 is invisible, but templates (MJML and the like) set it on every layout container to
        // close the gaps between inline-block columns and give the text inside its own size again: only the words are dropped.
        public bool ZeroFont;
        public int Heading, Quote, Depth;
        public int Next;
        public string Marker = "";
        public int Start;
        public bool HasImage;
        public bool Center, Spaced;
        public double Padding;
        public bool Simple = true;
    }

    private sealed class Parser
    {
        private readonly List<Frame> _stack = [new("")];
        private readonly List<MailBlock> _blocks = [];
        private readonly List<MailSpan> _spans = [];
        private readonly StringBuilder _buffer = new();
        private Frame Current => _stack[^1];
        private int _length, _images;
        private int _imageRow;
        private bool _space, _cut;
        private MailStyle _style;
        private string? _link;

        public MailRichText Read(string html)
        {
            using var reader = new StringReader(html);
            var tokens = new HtmlTokenizer(reader) { DecodeCharacterReferences = true };
            while (!_cut && tokens.ReadNextToken(out var token))
            {
                if (token is HtmlTagToken tag)
                {
                    string name = tag.Name.ToLowerInvariant();
                    if (tag.IsEndTag) Close(name);
                    else if (_stack.Count >= 256) break;
                    else Open(name, tag);
                }
                else if (!Current.Hidden && token is HtmlDataToken { Kind: HtmlTokenKind.Data } data)
                    Words(data.Data);
            }
            while (_stack.Count > 1) Pop();
            Flush();
            return new(_blocks);
        }

        private void Close(string name, params ReadOnlySpan<string> stop)
        {
            for (int i = _stack.Count - 1; i > 0; i--)
            {
                if (stop.Contains(_stack[i].Name)) break;
                if (_stack[i].Name != name) continue;
                while (_stack.Count > i) Pop();
                return;
            }
        }

        private void Open(string name, HtmlTagToken tag)
        {
            if (name is "input" or "embed" or "meta" or "base" or "area" or "col" or "link" or "param" or "source" or "track" or "wbr") return;
            if (name == "li") Close("li", "ol", "ul");
            if (name == "tr") Close("tr", "table");
            if (name is "td" or "th") { Close("td", "tr", "table"); Close("th", "tr", "table"); }
            if (name == "body") Close("head");
            var parent = Current;
            var f = new Frame(name)
            {
                Hidden = parent.Hidden || name is "head" or "title" or "style" or "script" or "noscript" or "template" or "svg"
                    or "math" or "iframe" or "object" or "button" or "select" or "textarea" or "datalist",
                Style = parent.Style, Link = parent.Link, Preserve = parent.Preserve, Pre = parent.Pre,
                Quote = parent.Quote, Depth = parent.Depth, Heading = parent.Heading, ZeroFont = parent.ZeroFont
            };
            string Attr(string key) => tag.Attributes.FirstOrDefault(a => a.Name.Equals(key, StringComparison.OrdinalIgnoreCase))?.Value?.Trim() ?? "";
            var css = new Dictionary<string, string>();
            foreach (var rule in Attr("style").ToLowerInvariant().Split(';'))
            {
                int colon = rule.IndexOf(':');
                if (colon > 0) css[rule[..colon].Trim()] = rule[(colon + 1)..].Split('!')[0].Trim();
            }
            string Css(string key) => css.GetValueOrDefault(key, "");
            f.Hidden |= tag.Attributes.Any(a => a.Name.Equals("hidden", StringComparison.OrdinalIgnoreCase))
                || Css("display") == "none" || Css("visibility") == "hidden" || Css("mso-hide") == "all"
                || Number(Css("max-height")) == 0 && Css("overflow") == "hidden"
                || Number(Css("opacity")) == 0;
            if (Css("font-size") is { Length: > 0 } size) f.ZeroFont = Number(size) == 0;
            var align = Css("text-align") is { Length: > 0 } alignment ? alignment : Attr("align").ToLowerInvariant();
            f.Center = name == "center" || align == "center" || align == "" && parent.Center
                || name is ("table" or "img") && Css("margin") is ("auto" or "0 auto" or "0px auto");
            f.Padding = parent.Padding;
            if (!f.Hidden && name is ("td" or "th" or "span"))
            {
                var padding = Css("padding").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                double horizontal = Pixels(padding.ElementAtOrDefault(1) ?? padding.FirstOrDefault() ?? "");
                if (name != "span") f.Padding = Math.Min(24, horizontal);
                // Some templates separate inline words entirely with horizontal padding.
                else if (horizontal > 0 && !parent.Preserve) { f.Spaced = true; Words(" "); }
            }
            if (name is "br" or "hr" or "img")
            {
                if (name == "img" && parent.Link != null && _stack.FindLast(x => x.Name == "a") is { } anchor)
                    anchor.HasImage = true;
                if (f.Hidden) return;
                if (name == "br") { _imageRow++; _space = false; Append('\n', parent.Style, parent.Link); }
                else if (name == "hr") { Flush(); Add(new(MailBlockKind.Rule, [], f.Quote)); }
                else if (!(Number(Attr("width")) <= 2 || Number(Attr("height")) <= 2 || Number(Css("width")) <= 2 || Number(Css("height")) <= 2))
                {
                    // A fluid template often has width:100% inside a fixed-width cell and puts
                    // the intended size on the image's width attribute.
                    double width = Pixels(Css("width"), Pixels(Attr("width")));
                    double height = Pixels(Css("height"), Pixels(Attr("height")));
                    double max = Pixels(Css("max-width"));
                    if (max > 0) width = width > 0 ? Math.Min(width, max) : max;
                    string relative = Css("width") is { Length: > 0 } cssWidth ? cssWidth : Attr("width");
                    double percent = relative.EndsWith('%') && Number(relative) is > 0 and <= 100 ? Number(relative) : 0;
                    bool separate = Css("display") == "block" && !_stack.Any(frame => frame.Name == "tr");
                    if (separate) _imageRow++;
                    Image(Attr("src"), Attr("alt"), new(_imageRow, f.Center, f.Padding, width, height, percent));
                    if (separate) _imageRow++;
                }
                return;
            }
            if (!f.Hidden)
            {
                f.Boundary = name is "p" or "div" or "tr" or "th" or "td" or "table" or "li" or "ol" or "ul" or "blockquote"
                    or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "pre" or "section" or "article" or "header" or "footer"
                    or "address" or "main" or "dl" or "dt" or "dd" or "figure" or "figcaption" or "center";
                if (f.Boundary)
                {
                    Flush();
                    if (name is not ("td" or "th")) _imageRow++;
                    if (name is not ("td" or "th") && _stack.FindLast(x => x.Name == "tr") is { } row) row.Simple = false;
                }
                f.Start = _length + _blocks.Count;
                if (name == "tr") f.Start = _blocks.Count;
                if (name == "blockquote") f.Quote++;
                if (name is "ul" or "ol") { f.Depth++; f.Next = int.TryParse(Attr("start"), out int n) ? n : 1; }
                if (name == "li")
                {
                    var list = _stack.FindLast(x => x.Name is "ol" or "ul");
                    f.Marker = list?.Name == "ol" ? $"{list.Next++}. " : "• ";
                    f.Depth = Math.Max(f.Depth, 1);
                }
                if (name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6") f.Heading = Math.Min(3, name[1] - '0');
                f.Pre |= name == "pre";
                f.Preserve |= f.Pre || Css("white-space").StartsWith("pre", StringComparison.Ordinal);
                if (name is "b" or "strong" || Css("font-weight") == "bold" || Number(Css("font-weight")) >= 600) f.Style |= MailStyle.Bold;
                if (name is "i" or "em" || Css("font-style") == "italic") f.Style |= MailStyle.Italic;
                if (name == "u") f.Style |= MailStyle.Underline;
                if (name is "s" or "strike" or "del") f.Style |= MailStyle.Strike;
                if (name is "code" or "kbd" or "samp" or "tt" or "pre") f.Style |= MailStyle.Mono;
                if (name == "a")
                {
                    string href = Attr("href");
                    f.Link = Uri.TryCreate(href, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" or "mailto"
                        && !href.Any(char.IsControl) ? href : null;
                }
            }
            _stack.Add(f);
            if (tag.IsEmptyElement) Pop();
        }

        private static double Number(string value)
        {
            var digits = value.AsSpan().TrimEnd("abcdefghijklmnopqrstuvwxyz%".AsSpan());
            return double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n) ? n : double.NaN;
        }

        private static double Pixels(string value, double fallback = 0)
        {
            var digits = value.EndsWith("px", StringComparison.OrdinalIgnoreCase) ? value.AsSpan(0, value.Length - 2) : value.AsSpan();
            return double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)
                && n is > 0 and <= 8192 ? n : fallback;
        }

        private void Pop()
        {
            var f = Current;
            if (!f.Hidden)
            {
                if (f.Name == "a" && !f.HasImage && f.Link != null && _length + _blocks.Count == f.Start) Words(f.Link);
                if (f.Spaced) Words(" ");
                if (f.Boundary) Flush();
                if (f.Boundary && f.Name is not ("td" or "th")) _imageRow++;
                if (f.Name == "tr" && f.Simple && _blocks.Count > f.Start + 1) JoinCells(f.Start);
            }
            _stack.RemoveAt(_stack.Count - 1);
        }

        // Keep cells separate until the last one: a nested block anywhere makes this a layout row.
        private void JoinCells(int start)
        {
            var cells = _blocks.GetRange(start, _blocks.Count - start);
            if (cells.Any(c => c.Kind != MailBlockKind.Paragraph) || _length + cells.Count - 1 > MailNotices.MaxText) return;
            var spans = new List<MailSpan>();
            foreach (var cell in cells)
            {
                if (spans.Count > 0) { spans.Add(new("  ")); _length++; }
                spans.AddRange(cell.Spans);
            }
            _blocks.RemoveRange(start, cells.Count);
            _blocks.Add(cells[0] with { Spans = spans });
        }

        private void Image(string source, string alt, MailImageLayout layout)
        {
            bool cid = source.StartsWith("cid:", StringComparison.OrdinalIgnoreCase) && source.Length > 4;
            int comma = source.IndexOf(',');
            bool data = source.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase) && comma > 11
                && source[11..comma].ToLowerInvariant() is "png;base64" or "jpeg;base64" or "gif;base64" or "webp;base64" or "bmp;base64";
            if (source.StartsWith("//", StringComparison.Ordinal)) source = "https:" + source;
            bool remote = MailImages.RemoteUri(source) != null;
            if (!cid && !data && !remote)
            {
                if (alt.Length > 0) Words(alt, MailStyle.Alternative);
                return;
            }
            if (_images++ >= 30) return;
            Flush();
            var caption = Loc.T("[图片]", "[Image]");
            if (alt.Length > 0) caption += " " + (alt.Length <= 160 ? alt : alt[..(char.IsHighSurrogate(alt[159]) ? 159 : 160)] + "…");
            if (_length + caption.Length > MailNotices.MaxText) return;
            _length += caption.Length + 1;
            Add(new(MailBlockKind.Image, [new(caption, MailStyle.Alternative, Current.Link)], Current.Quote, Source: source, Link: Current.Link, Layout: layout));
        }

        private void Words(string text, MailStyle extra = MailStyle.None)
        {
            var f = Current;
            if (f.ZeroFont) return;
            foreach (char raw in text.ReplaceLineEndings("\n"))
            {
                if (_cut) break;
                if (raw is '\u200B' or '\u200C' or '\u200D' or '\uFEFF' or '\u034F' or '\u00AD') continue;
                char ch = raw == '\u00A0' ? ' ' : raw;
                if (!f.Preserve && ch is ' ' or '\t' or '\n' or '\f')
                {
                    if (_buffer.Length > 0 && _buffer[^1] != '\n') _space = true;
                    continue;
                }
                if (_space) Append(' ', _style & f.Style, _link == f.Link ? _link : null);
                _space = false;
                Append(ch, f.Style | extra, f.Link);
            }
        }

        private void Append(char ch, MailStyle style, string? link)
        {
            if (_cut) return;
            if (_buffer.Length == 0 && _spans.Count == 0)
                _length += _stack.FindLast(x => x.Name == "li")?.Marker.Length ?? 0;
            if (_length >= MailNotices.MaxText)
            {
                _cut = true;
                // A new paragraph or list marker can itself cross the limit.
                int last = _blocks.FindLastIndex(b => b.Spans.Count > 0);
                if (_buffer.Length == 0 && _spans.Count == 0 && last >= 0)
                {
                    var tail = _blocks[last];
                    _blocks[last] = tail with { Spans = [.. tail.Spans, new("…")] };
                    return;
                }
                if (_buffer.Length > 0 && char.IsHighSurrogate(_buffer[^1])) _buffer.Length--;
                _buffer.Append('…');
                return;
            }
            if (_style != style || _link != link) FinishSpan();
            _style = style;
            _link = link;
            _buffer.Append(ch);
            _length++;
        }

        private void FinishSpan()
        {
            if (_buffer.Length == 0) return;
            _spans.Add(new(_buffer.ToString(), _style, _link));
            _buffer.Clear();
        }

        private void Flush()
        {
            _space = false;
            FinishSpan();
            if (_spans.Count == 0) return;
            var f = Current;
            if (f.Pre || _spans.Any(s => !string.IsNullOrWhiteSpace(s.Text)))
            {
                var item = _stack.FindLast(x => x.Name == "li");
                string marker = item?.Marker ?? "";
                if (item != null) item.Marker = "";
                var kind = marker.Length > 0 ? MailBlockKind.ListItem : f.Heading > 0 ? MailBlockKind.Heading
                    : f.Pre ? MailBlockKind.Pre : MailBlockKind.Paragraph;
                Add(new(kind, _spans.ToArray(), f.Quote, f.Heading, f.Depth, marker, Center: f.Center && f.Depth == 0 && !f.Pre));
                _length++;
            }
            _spans.Clear();
        }

        private void Add(MailBlock block)
        {
            if (_blocks.Count < 2000) _blocks.Add(block);
            else _cut = true;
        }
    }
}
