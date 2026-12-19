using BrimDeck.Core.Mail;

internal static class MailRichTextTests
{
    public static void Run(Action<string, bool> check)
    {
        static MailRichText Read(string html) => MailRichText.Parse(html);
        static string Plain(string html) => Read(html).Text;
        check("Mail HTML: metadata, active content, form controls and comments are omitted",
            Plain("<head><title>T</title></head><body><style>CSS</style><script>x()</script><noscript>y</noscript>"
                + "<template>T</template><svg>V</svg><math>M</math><iframe>I</iframe><object>O</object><embed>"
                + "<form><input><textarea>A</textarea><select><option>B</option></select><button>C</button>ok</form><!--hidden--><o:p>!</o:p></body>") == "ok!");
        foreach (string style in new[] { "display: NONE !important", "visibility:hidden", "mso-hide:all", "opacity:0.0", "overflow:hidden; max-height:0em" })
            check("Mail HTML: skips subtree with " + style, Plain($"a<span style='{style}'><b>secret</b></span>b") == "ab");
        check("Mail HTML: font-size 0 drops only the words written at that size",
            Plain("<div style='font-size:0px'>gap<div style='font-size:14px'><p>A</p><span style='font-size:0'>x</span>B</div>"
                + "<table><tr><td style='font-size:0'><div style='font-size:0.6em'>C</div></td></tr></table></div>") == "A\nB\nC");
        check("Mail HTML: hidden and padding", Plain("<div hidden>x</div>a\u200B\u200C\u200D\uFEFF\u034F\u00ADb") == "ab");
        check("Mail HTML: entities, collapsed spaces, breaks and empty paragraphs",
            Plain("   A&nbsp; \n <i>B</i>  &amp; &#67; <br>  D<p> </p><div>E</div>") == "A B & C\nD\nE");
        check("Mail HTML: preformatted spaces", Read("<pre>a   b\n c</pre><span style='white-space:pre-wrap'> a   b </span>") is
            { Text: "a   b\n c\n a   b ", Blocks: [{ Kind: MailBlockKind.Pre, Spans: [{ Style: MailStyle.Mono }] }, _] });
        check("Mail HTML: headings", Read("<h1>A</h1><h2>B</h2><h3>C</h3><h4>D</h4><h5>E</h5><h6>F</h6>").Blocks.Select(b => b.Heading).SequenceEqual([1, 2, 3, 3, 3, 3]));
        check("Mail HTML: nested lists and exported markers", Read("<ol><li>A<ul><li>B</li></ul></li><li>C</li></ol>") is
            { Text: "1. A\n• B\n2. C", Blocks: [{ Indent: 1 }, { Indent: 2 }, { Indent: 1 }] });
        check("Mail HTML: quotes and rule", Read("<blockquote>A<blockquote>B</blockquote>C</blockquote><hr>").Blocks is
            [{ Quote: 1 }, { Quote: 2 }, { Quote: 1 }, { Kind: MailBlockKind.Rule }]);
        check("Mail HTML: simple and layout tables", Plain("<table><tr><th>A</th><td><b>B</b></td></tr><tr><td>X</td><td><p>Y</p>"
            + "<table><tr><td>Z</td><td>W</td></tr></table></td></tr></table>") == "A  B\nX\nY\nZ  W");
        check("Mail HTML: inline formatting", Read("<strong><em>A</em></strong><u>B</u><del>C</del><kbd>D</kbd>"
            + "<span style='font-weight:600;font-style:italic;color:red'>E</span>").Blocks.Single().Spans is
            [{ Style: MailStyle.Bold | MailStyle.Italic }, { Style: MailStyle.Underline }, { Style: MailStyle.Strike }, { Style: MailStyle.Mono }, { Style: MailStyle.Bold | MailStyle.Italic }]);
        foreach (string link in new[] { "https://example.com", "http://example.com", "mailto:a@example.com" })
            check("Mail HTML: empty link " + link, Read($"<a href='{link}'></a>").Blocks.Single().Spans.Single() == new MailSpan(link, Link: link));
        foreach (string link in new[] { "javascript:alert(1)", "file:///x", "data:text/plain,x", "/x", "//example.com" })
            check("Mail HTML: unsafe link " + link, Read($"<a href='{link}'>X</a>").Blocks.Single().Spans.Single() == new MailSpan("X"));
        check("Mail HTML: remote images and tracking pixels", Read("<img src='https://example.com'><img src='http://example.com' alt='Caption'>"
            + "<img src='cid:x' width='2'><img src='cid:y' style='height:1px' alt='track'>").Blocks is [{ Spans: [{ Text: "Caption", Style: MailStyle.Alternative }] }]);
        check("Mail HTML: linked cid and data images", Read("<a href='https://example.com'><img src='cid:x'></a><img src='data:image/png;base64,QQ=='><img src='data:image/svg+xml;base64,QQ=='>").Blocks is
            [{ Source: "cid:x", Link: "https://example.com" }, { Source: "data:image/png;base64,QQ==" }]);
        check("Mail HTML: no fallback URL for a remote graphic or a tracking pixel",
            Plain("<a href='https://example.com'><img src='https://example.com/x'></a><a href='https://example.com'><img height='2' src='cid:p'></a>") == "");
        check("Mail HTML: emphasis and fixed-width aliases",
            Read("<b>A</b><i>B</i><s>C</s><strike>D</strike><code>E</code><tt>F</tt><samp>G</samp><span style='font-weight:bold'>H</span>").Blocks.Single().Spans is
            [{ Style: MailStyle.Bold }, { Style: MailStyle.Italic }, { Style: MailStyle.Strike, Text: "CD" }, { Style: MailStyle.Mono, Text: "EFG" }, { Style: MailStyle.Bold }]);
        check("Mail HTML: data image formats", new[] { "png", "jpeg", "gif", "webp", "bmp" }.All(format =>
            Read($"<img src='data:image/{format};base64,QQ=='>").Blocks is [{ Kind: MailBlockKind.Image }]));
        check("Mail HTML: image count", Read(string.Concat(Enumerable.Repeat("<img src='cid:x'>", 40))).Blocks.Count == 30);
        check("Mail HTML: block count", Read(string.Concat(Enumerable.Repeat("<p>X</p>", 2100))).Blocks.Count == 2000);
        check("Mail HTML: truncation", Plain(new string('a', MailNotices.MaxText + 1)) == new string('a', MailNotices.MaxText) + "…"
            && Plain(new string('a', MailWatch.MaxDownload + 1)) == "");
        check("Mail HTML: truncation includes markers and avoids splitting surrogate pairs",
            Plain("<ul><li>" + new string('a', 20000) + "</li></ul>").Length == 20001
            && Plain(new string('a', 19999) + "🌙").EndsWith("a…", StringComparison.Ordinal)
            && Plain("<p>" + new string('a', 20000) + "</p><p>b</p>").Length == 20001);
        check("Mail HTML: malformed tags and repeated attributes", Plain("<div><b><i>X</b>Y</i><a href='x' href='y'>Z").Contains("XYZ")
            && Read(string.Concat(Enumerable.Repeat("<div>", 3000))).Blocks.Count == 0);
    }
}
