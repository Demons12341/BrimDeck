using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

public partial class MainWindow
{
    // Keep the spinner's centre on the actual ink, independent of the font's line box.
    private FrameworkElement MailLoading(bool rich)
    {
        string text = rich ? Loc.T("正在加载富文本…", "Loading rich text…") : Loc.T("正在读取全文…", "Loading message…");
        var line = new DockPanel { Height = 20, HorizontalAlignment = HorizontalAlignment.Right };
        var label = new InkCentredText(new BrowserLabel
        {
            Text = text, FontFamily = UI.PanelFont, FontSize = 11.5, Foreground = UI.Brush(WorkColor),
            TextTrimming = TextTrimming.CharacterEllipsis
        }) { Band = 20, VerticalAlignment = VerticalAlignment.Top };
        var lift = new TranslateTransform();
        var mark = new Grid
        {
            Width = 12, Height = 12, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
            UseLayoutRounding = false, RenderTransform = lift
        };
        var turn = new RotateTransform();
        var arc = new Path
        {
            Data = CachedGeometry("M 1,6 A 5,5 0 1 1 9.5355,9.5355"), Stroke = UI.Brush(WorkColor), StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            RenderTransformOrigin = new Point(.5, .5), RenderTransform = turn
        };
        mark.Children.Add(new Ellipse { Stroke = UI.Brush(AgendaDraw.Tint(WorkColor, .25)), StrokeThickness = 1.5, Margin = new Thickness(.25) });
        mark.Children.Add(arc);
        line.Children.Add(mark);
        line.Children.Add(label);
        // LayoutUpdated is raised after every layout of the window: listened to only while the line is shown.
        EventHandler align = (_, _) =>
        {
            if (!line.IsVisible || !mark.IsArrangeValid || !label.IsArrangeValid) return;
            double shift = label.LetterMiddleIn(mark) - mark.Height / 2;
            if (Math.Abs(shift) > .01) lift.Y += shift;
        };
        line.Loaded += (_, _) => line.LayoutUpdated += align;
        line.Unloaded += (_, _) => line.LayoutUpdated -= align;
        line.IsVisibleChanged += (_, _) =>
            turn.BeginAnimation(RotateTransform.AngleProperty, line.IsVisible && Animates
                ? new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(850)) { RepeatBehavior = RepeatBehavior.Forever } : null);
        AutomationProperties.SetName(line, text);
        return line;
    }

    private static FrameworkElement MailResult(string text, Action? retry = null)
    {
        var label = AgendaDraw.Label(text, 11.5, retry == null ? UI.Tertiary : WorkColor);
        label.HorizontalAlignment = HorizontalAlignment.Right;
        if (retry == null) return label;
        var button = new Button
        {
            Content = label, Template = NoticeButtonTemplate, Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Right,
            FocusVisualStyle = (Style)Application.Current.FindResource("PanelKeyboardFocus"), Height = 20
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => retry();
        return button;
    }

    private void BindMailBody(FrameworkElement column, ViewportStack words, TextBox body, Notice notice, MailCenter.Reader reader,
        bool hideCodes, Action<MailRichView> displayed, Action<Action?> offerRich, Action<FrameworkElement?> status)
    {
        var show = MailRichView.Bind(this, words, body);
        var plain = MailRichView.Plain(body);
        show(plain);
        bool wantRich = Settings.MailPreferRichText;
        bool havePlain = reader.Whole, complete = false;
        CancellationTokenSource? pending = null;
        if (!wantRich) offerRich(RequestRich);
        column.IsVisibleChanged += (_, _) =>
        {
            if (!column.IsVisible)
            {
                pending?.Cancel();
                pending = null;
            }
            else if (!complete && (wantRich || !havePlain)) Read();
        };

        void RequestRich()
        {
            wantRich = true;
            pending?.Cancel();
            pending = null;
            Read();
        }

        void SetPlain(string text, string spoken)
        {
            body.Text = text;
            body.FlowDirection = NoticeText.RightToLeft(text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            AutomationProperties.SetName(body, spoken);
            plain = MailRichView.Plain(body);
            havePlain = true;
        }

        async void Read()
        {
            if (pending != null || !column.IsVisible) return;
            using var request = new CancellationTokenSource();
            pending = request;
            if (wantRich) offerRich(null);
            try
            {
                var read = reader.Read(wantRich, request.Token);
                if (!read.IsCompleted) status(MailLoading(wantRich));
                var result = await read;
                if (request.IsCancellationRequested) return;
                if (result == null)
                {
                    status(MailResult(Loc.T("收件箱中未找到邮件", "Message not in inbox")));
                    offerRich(RequestRich);
                    return;
                }
                string subject = notice.Body.Split('\n', 2)[0];
                if (result.Rich is { } rich && MailRichView.Create(notice.Title, subject, rich, hideCodes) is { } view)
                {
                    if (!havePlain) SetPlain(view.Text, view.Spoken);
                    view.Toggle = () => show(view.Showing ? plain : view);
                    show(view);
                    displayed(view);
                    status(null);
                }
                else
                {
                    if (!havePlain && !string.IsNullOrWhiteSpace(result.Text))
                    {
                        string full = subject + "\n" + result.Text;
                        var masked = hideCodes ? NoticeCodes.Words(notice.Title, full) : null;
                        SetPlain(masked?.Body ?? full, masked?.HasCode == true ? masked.SpokenBody : "");
                        show(plain);
                    }
                    if (!result.HasHtml) offerRich(null);
                    if (!wantRich) status(null);
                    else if (!result.HasHtml) status(MailResult(Loc.T("此邮件仅有纯文本", "Plain text only")));
                    else status(MailResult(Loc.T("无法显示富文本", "Rich text unavailable")));
                }
                complete = true;
            }
            catch (Exception) when (request.IsCancellationRequested) { }
            catch (Exception)
            {
                offerRich(RequestRich);
                status(MailResult(Loc.T("加载失败，点击重试", "Load failed. Retry"), Read));
            }
            finally { if (pending == request) pending = null; }
        }
    }
}
