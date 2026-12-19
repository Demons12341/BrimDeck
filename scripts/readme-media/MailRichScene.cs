using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Mail;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    // mail-rich only. Seed the same in-memory cache used for a repeat visit. No mailbox is connected.
    private async Task MailRichScene()
    {
        _settings.Animations = false;
        _settings.NoticesPage = _settings.NoticeCodeCopy = _settings.NoticeCodes = true;
        var notices = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", notices);
        var hub = (NoticeHub)Program.GetProperty(notices, "Hub")!;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.MailCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Mail", center);
        var account = new MailAccount { Provider = MailProviders.Custom, Address = "studio@example.com", Host = "imap.example.com" };
        var images = new Dictionary<string, byte[]> { ["wide"] = Landscape(1800, 216), ["small"] = Landscape(48, 32) };
        (string Name, string Subject, string Html)[] samples =
        [
            ("notice", "工作坊报名成功", "<h1>周六见</h1><p>请带好<b>报名凭证</b>，<a href='https://example.com/map'>查看地图</a>。</p><ul><li>北门集合</li></ul><ol><li>签到</li><li>领取材料</li></ol>"),
            ("reply", "回复：改稿时间", "<p>明天下午给你。</p><blockquote>周五可以定稿吗？<blockquote>初稿已发出。<br><i>请查收。</i></blockquote></blockquote>"),
            ("table", "本月书单", "<div style='max-height:0;overflow:hidden'>隐藏预览头</div><table><tr><td><table><tr><td><img src='https://example.com/book' alt='海边书店'></td></tr><tr><td><h2>冬日选书</h2></td></tr><tr><td>散文</td><td>山间小路</td></tr><tr><td>小说</td><td>归航</td></tr></table></td></tr></table><img src='https://example.com/cover'><img src='https://example.com/pixel' width='1' alt='跟踪'>"),
            ("images", "旅行手记", "<p>海湾全景</p><a href='https://example.com/bay'><img src='cid:wide'></a><p>缩略图</p><img src='cid:small'>"),
            ("long", "下载地址", "<a href='https://example.com/" + new string('w', 92) + "'></a>"),
            ("rtl", "موعد الاجتماع", "<p>مرحبًا بكم في اجتماع الفريق.</p><blockquote>هل يناسبكم يوم الخميس؟</blockquote>"),
            ("code", "登录确认", "<p>登录验证码为 <b>482</b><i>913</i>，五分钟内有效。</p><p>请勿向他人透露。</p>"),
            ("selection", "会议记录", "<p>我们将在<b>周五上午</b>讨论初稿。</p><p>请在会前发送修改建议。</p><hr><p><code>Notes</code> · <s>草稿</s> <u>已确认</u></p>")
        ];
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        uint uid = 0;
        _settings.NoticesHeight = 400;
        SelectPage(DeckPage.Notices);
        foreach (var (theme, tag) in new[] { (PanelThemes.Dark, "dark"), (PanelThemes.Light, "light") })
        foreach (int width in new[] { 440, 820 })
        {
            _settings.PanelTheme = theme;
            _settings.NoticesWidth = width;
            look.Invoke(null, [_settings, false, false]);
            foreach (var (name, subject, html) in samples)
            {
                var rich = new MailRichBody(MailRichText.Parse(html), images);
                var at = _now.ToUniversalTime().AddSeconds(++uid);
                var input = MailNotices.Notice(account, new MailMessage(1, uid, "远帆工作室", "news@example.com", subject, "", at, rich.Document.Text, true), at);
                Program.Call(center, "Remember", [typeof(string), typeof(MailRichBody)], input.InstanceKey, rich);
                hub.Receive(input, at);
                Program.SetField(_deck, "_noticeFocus", hub.Notices.First(n => n.InstanceKey == input.InstanceKey).Id);
                Refresh();
                _deck.SetExpanded(true, true);
                Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
                UseScale(2);
                await Settle();
                var scroll = (ScrollViewer)Program.Field(_deck, "_focusScroll")!;
                var words = (Panel)scroll.Content;
                for (int i = 0; i < 50 && words.Tag == null; i++) await Task.Delay(20);
                var view = words.Tag ?? throw new InvalidOperationException("Missing rich text: " + name);
                UseScale(2);
                await Settle();
                string text = (string)Program.GetProperty(view, "Text")!;
                if (!text.StartsWith(subject) || text.Contains("482913")) throw new InvalidOperationException(text);
                if (name == "images")
                {
                    var pictures = Descendants<Border>(words).Where(b => b.Background is ImageBrush).ToList();
                    if (pictures.Count != 2 || pictures[0].ActualWidth > words.ActualWidth || pictures[1].ActualWidth * 2 > 48)
                        throw new InvalidOperationException("Invalid image sizes: " + string.Join(", ", pictures.Select(b => b.ActualWidth)));
                }
                if (name == "selection")
                {
                    int Hit(string prefix, int offset)
                    {
                        var label = Descendants<BrowserLabel>(words).First(l => l.Inlines.FirstInline is Run r && r.Text.StartsWith(prefix));
                        var run = (Run)label.Inlines.FirstInline!;
                        var rect = run.ContentStart.GetPositionAtOffset(offset).GetCharacterRect(LogicalDirection.Forward);
                        var point = label.TranslatePoint(new Point(rect.X, rect.Y + rect.Height / 2), words);
                        return (int)Program.Call(view, "Hit", [words.GetType(), typeof(Point)], words, point)!;
                    }
                    Program.Call(view, "Select", [typeof(int), typeof(int)], Hit("我们", 2), Hit("请在", 6));
                    if ((string)Program.GetProperty(view, "Selected")! != "将在周五上午讨论初稿。\n请在会前发送") throw new InvalidOperationException((string)Program.GetProperty(view, "Selected")!);
                }
                Console.WriteLine($"{width} {name}: {words.ActualWidth} x {words.ActualHeight}, scroll {scroll.ScrollableHeight}");
                await Save($"mail-rich-{name}-{tag}-{width}", 2);
            }
        }
        _deck.SetExpanded(false, true);
        ((IDisposable)center).Dispose();
    }

    private static byte[] Landscape(int width, int height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Colors.CornflowerBlue, Colors.LightCyan, 90), null, new(0, 0, width, height));
            dc.DrawEllipse(Brushes.LemonChiffon, null, new(width * .68, height * .43), height * .24, height * .24);
            dc.DrawRectangle(Brushes.Teal, null, new(0, height * .62, width, height * .38));
            for (int i = 0; i < 6; i++)
                dc.DrawRectangle(Brushes.PaleTurquoise, null, new(width * .68 - height * (.16 - .02 * i), height * (.65 + .05 * i), height * (.32 - .04 * i), height * .014));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        return bytes.ToArray();
    }
}
