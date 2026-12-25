using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The notices list folded into a strip (DeckSettings.NoticeListCollapsed, MainWindow.NoticeColumns.cs): each row is its icon with
// the unread dot, where the row's icon stands unfolded, so that folding and unfolding leave the icons in place; a click shows the
// notice in the focus. Over the rows, in the header's place, how many of them are unread (or how many there are, while the list
// shows them all), as the header pairs its title and its count.
public partial class MainWindow
{
    // The rows' icons sit 8 into their fill, which reaches 8 out of the column's padding: the fill is the icon and 8 on each side.
    private const double RailRowWidth = 8 + 24 + 8;
    private const int RailCountMost = 999;
    // The strip's number and word sit this far over the title's line, the rows staying where they are, so that the word stays
    // clear of the first row's fill.
    private const double RailHeadLift = 6;

    private (Grid Head, TextBlock Number, TextBlock Word) RailHead(NoticeCenter center, bool moving = false)
    {
        // The number on the title's line (a little over it: RailHeadLift), the word smaller under it in the gap the header leaves over
        // the list (NoticeListGap), which the strip's list does without: the rows start where they do unfolded.
        var count = UI.Fixed("", 13, NoticeLines.HeadLine, UI.Primary, FontWeights.SemiBold);
        // Under the number, what it counts: the unread ones while only those are listed, else everything the list covers (PageShown).
        bool unreadOnly = NoticeUnread;
        string what = unreadOnly ? Loc.T("未读", "unread") : _noticeFamily == NoticeFamily.Agents ? Loc.T("会话", "sessions") : Loc.T("通知", "notices");
        var word = UI.InkCentered(what, 10, NoticeListGap, UI.Tertiary);
        // Raised 2 into the number's line, close under the number's ink.
        word.Margin = new Thickness(0, word.Margin.Top - 2, 0, 0);
        count.HorizontalAlignment = word.HorizontalAlignment = HorizontalAlignment.Center;
        count.TextAlignment = word.TextAlignment = TextAlignment.Center;
        var line = new StackPanel { Height = NoticeLines.HeadLine + NoticeListGap, Margin = new Thickness(0, -RailHeadLift, 0, RailHeadLift), Children = { count, word } };
        // Centered over the icons, which begin where the column's content does: the head reaches 8 out on both sides, as the rows'
        // fill does, so that a count wider than the icons is not cut in a strip no wider than they are (at the page's left).
        var head = new Grid { Width = RailRowWidth, Margin = new Thickness(-8, 0, -8, 0), HorizontalAlignment = HorizontalAlignment.Left, Children = { line } };
        void Refresh(int shown)
        {
            // From a thousand on, 999+; the name says the whole count. Shown at 0 too: "0 未读".
            count.Text = shown > RailCountMost ? RailCountMost.ToString(System.Globalization.CultureInfo.CurrentCulture) + "+" : shown.ToString(System.Globalization.CultureInfo.CurrentCulture);
            if (moving) return;
            string name = unreadOnly ? Loc.T($"{shown} 条未读", $"{shown} unread")
                : _noticeFamily == NoticeFamily.Agents ? Loc.T($"共 {shown} 个会话", Loc.Count(shown, "session", "sessions"))
                : Loc.T($"共 {shown} 条通知", Loc.Count(shown, "notice", "notices"));
            AutomationProperties.SetName(head, name);
        }
        Refresh(PageShown(center));
        if (moving)
        {
            ((BrowserLabel)count).Silent = ((BrowserLabel)word).Silent = true;
            return (head, count, word);
        }
        // Brought up to date with the header's "mark all read" (built, not shown), as a notice is read on the page.
        var allRead = _refreshAllRead;
        _refreshAllRead = unread => { allRead?.Invoke(unread); Refresh(unreadOnly ? unread : PageTotal(center)); };
        return (head, count, word);
    }

    // A row of the strip: what Row does, without the words and the bin.
    private (FrameworkElement Row, Action<bool> Select, Action<DateTimeOffset> Retime) CompactRow(Notice notice, DateTimeOffset now, bool selected)
    {
        // As high as a row unfolded (its padding and its two lines), its icon in the same place.
        double rowHeight = 7 + NoticeLines.RowTitleLine + NoticeLines.RowGap + NoticeLines.RowPreviewLine + 7;
        var row = new SmoothBorder
        {
            CornerRadius = new CornerRadius(PanelTheme.Corner(10)), Width = RailRowWidth, Height = rowHeight, Padding = new Thickness(8, (rowHeight - 24) / 2, 8, 0),
            HorizontalAlignment = HorizontalAlignment.Left, Cursor = Cursors.Hand
        };
        var icon = new Grid { Width = 24, Height = 24, VerticalAlignment = VerticalAlignment.Top };
        icon.Children.Add(NoticePlate(notice, 24));
        Ellipse? dot = null;
        var (_, fresh) = ConversationOf(notice);
        if (fresh)
            icon.Children.Add(dot = new Ellipse { Width = 9, Height = 9, Fill = UI.Brush(notice.Call ? CallColor : UnreadColor), StrokeThickness = 2,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -3, -3, 0), IsHitTestVisible = false });
        row.Child = icon;

        // No tip: a click shows the notice whole in the focus.
        var codeWords = NoticeCodes.Words(notice, Settings.CodesHidden);

        bool over = false, down = false;
        ContextMenu? heldBy = null;
        void Paint()
        {
            string? fill = down ? "pressed" : selected ? "fillSelected" : over ? "hover" : null;
            row.Background = UI.Brush(fill is null ? "Transparent" : PanelTheme.Hex(fill));
            dot?.Stroke = UI.Brush(RowGround(fill));
        }
        Paint();
        row.MouseEnter += (_, _) => { over = true; Paint(); };
        row.MouseLeave += (_, _) => { over = heldBy is not null; down = false; Paint(); };
        row.PreviewMouseLeftButtonDown += (_, _) => { down = true; Paint(); };
        row.MouseLeftButtonUp += (_, e) => { down = false; Paint(); PickNotice(notice); e.Handled = true; };
        row.Focusable = true;
        row.FocusVisualStyle = (Style)Application.Current.FindResource("PanelRowKeyboardFocus");
        row.GotKeyboardFocus += (_, e) => { if (e.NewFocus == row) _focusedNotice = notice.Id; };
        void OpenRowMenu(bool atPointer)
        {
            if (RowMenu(notice) is not { } menu) return;
            heldBy = menu; over = true; Paint();
            menu.Closed += (_, _) =>
            {
                if (!ReferenceEquals(heldBy, menu)) return;
                heldBy = null; over = row.IsMouseOver; Paint();
            };
            OpenMenu(menu, row, atPointer);
        }
        row.MouseRightButtonUp += (_, e) => { e.Handled = true; OpenRowMenu(atPointer: true); };
        row.KeyDown += (_, e) =>
        {
            if (e.OriginalSource != row) return;
            if (e.Key == Key.Apps || e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift || e.Key == Key.System && e.SystemKey == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)
            { OpenRowMenu(atPointer: false); e.Handled = true; return; }
            if (e.Key is not (Key.Enter or Key.Space)) return;
            PickNotice(notice); e.Handled = true;
        };
        void Name(DateTimeOffset at) => AutomationProperties.SetName(row, notice.AppName + ", " + codeWords.SpokenTitle + ", " + NoticeText.Relative(notice.ReceivedAt, at));
        Name(now);
        return (row, on => { if (selected == on) return; selected = on; Paint(); }, Name);
    }
}
