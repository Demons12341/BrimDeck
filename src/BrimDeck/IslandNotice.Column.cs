using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BrimDeck;

// A notice on a notch at a side edge. The island is laid out along the edge (EdgeFrame), but its words stand upright, as the
// collapsed column's do (MainWindow.CompactColumn.cs): the icon on top, the title and the words under it, wrapped across the
// island's depth and centred, then the trailing words (a call's time, what an agent waits for) and the buttons one below the
// other. The group is centred along the island; words that do not fit in its length end in an ellipsis.
internal sealed partial class IslandNotice
{
    // At most this many buttons stand one below the other; a question with more options shows the button that opens the page.
    private const int ColumnButtons = 3;
    // The title takes at most this many lines.
    private const int ColumnTitleLines = 3;
    // The buttons BuildButtons made for the column, placed by BuildColumnContent.
    private StackPanel? _columnButtons;

    private double BuildColumnContent(double layoutWidth)
    {
        _ringTime = null;
        _ringClock?.Stop();
        _columnButtons = null;
        double scale = _shape.Scale, across = _island.Height, along = _island.Width;
        double side = Math.Round(10 * scale), room = Math.Max(0, across - 2 * side), gap = Math.Round(6 * scale);
        // The words keep clear of the island's ends as the collapsed column's content does (CompactContentWidth): the notch's
        // inset, or its shoulder and corner where they reach further, so that no line runs into the curves.
        double end = Math.Max(_shape.Inset, _shape.Style == BrimDeck.Core.CompactStyle.Notch ? _shape.Shoulder + _shape.BottomRadius : 0);
        double length = Math.Max(0, along - 2 * end);
        // The column's own frame: across x along, turned so that it reads upright on the screen.
        var turn = Upright(_frame);
        var words = new Canvas { Width = across, Height = along };
        PixelClip.SetLayout(words, turn);
        var group = new StackPanel { Width = room };

        if (OwnLooks(_item) || Notice?.HideIcon != true)
        {
            double plate = Math.Round(24 * scale);
            var icon = Plate(plate);
            var box = new Grid { Width = plate, Height = plate, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, gap) };
            box.Children.Add(icon);
            group.Children.Add(box);
        }
        var (title, summary) = Texts();
        double titleSize = 12.5 * scale, summarySize = 12 * scale;
        double titleLine = Math.Ceiling(UI.LineBox(titleSize)), summaryLine = Math.Ceiling(UI.LineBox(summarySize));
        // The trailing words (a call's time, what an agent waits for) under the words, one line.
        BrowserLabel? trailing = null;
        if (TrailingWords() is var (notice, text, color, _))
        {
            trailing = new BrowserLabel
            {
                Text = text, FontFamily = UI.PanelFont, FontSize = 12 * scale, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(color),
                TextWrapping = TextWrapping.NoWrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, gap, 0, 0)
            };
            if (notice.Call && notice.SourcePresent)
            {
                _ringTime = trailing;
                _ringClock ??= RingClock();
                _ringClock.Start();
            }
        }
        double buttons = BuildButtons(scale, 0, room);
        if (_columnButtons is not null) buttons += gap;
        // The title in at most ColumnTitleLines lines, and the words in the whole lines that the icon, the title, the trailing words
        // and the buttons leave of the island's length. Each line is drawn as the collapsed column's are (CompactColumnText): as wide
        // as it is drawn and exactly one line tall, so the group is as tall as it is measured. A wrapped TextBlock was laid out with
        // WPF's lines but drawn with DirectWrite's taller ones (BrowserLabel), and outgrew the island.
        var heading = CompactColumnText.Wrap(title, titleSize, FontWeights.SemiBold, TitleInk(), room, ColumnTitleLines, titleLine);
        foreach (var line in heading) Add(line, 0);
        double used = group.Children.OfType<FrameworkElement>().Sum(child => child.Height + child.Margin.Top + child.Margin.Bottom);
        double after = (trailing is null ? 0 : gap + Math.Ceiling(UI.LineBox(12 * scale))) + buttons;
        int bodyLines = (int)Math.Floor((length - used - after - Math.Round(3 * scale)) / summaryLine);
        if (summary.Length > 0 && bodyLines > 0)
        {
            var body = CompactColumnText.Wrap(summary, summarySize, FontWeights.Normal, _look.Secondary, room, bodyLines, summaryLine);
            for (int i = 0; i < body.Count; i++) Add(body[i], i == 0 ? Math.Round(3 * scale) : 0);
        }
        if (trailing is not null) group.Children.Add(trailing);
        group.Measure(new Size(room, double.PositiveInfinity));
        double height = group.DesiredSize.Height + buttons;
        double top = Math.Max(0, Math.Round((along - height) / 2));
        Canvas.SetLeft(group, side); Canvas.SetTop(group, top);
        words.Children.Add(group);
        _content.Children.Add(words);

        if (_columnButtons is { } list)
        {
            var pressable = new Canvas { Width = across, Height = along };
            PixelClip.SetLayout(pressable, turn);
            list.Width = room;
            Canvas.SetLeft(list, side); Canvas.SetTop(list, top + group.DesiredSize.Height + gap);
            pressable.Children.Add(list);
            _buttons.Children.Add(pressable);
        }

        // What a screen reader says once as the notice arrives: an element of no size of its own, as the lines are drawn words.
        var (said, saidSummary) = Settings.CodesHidden ? Texts(spoken: true) : (title, summary);
        string spoken = (Notice?.AppName is { Length: > 0 } app ? app + ": " : "") + (saidSummary.Length > 0 ? said + ", " + saidSummary : said);
        var announced = new TextBlock { Text = spoken, Width = 0, Height = 0, Opacity = 0 };
        words.Children.Add(announced);
        AutomationProperties.SetName(announced, spoken);
        AutomationProperties.SetLiveSetting(announced, AutomationLiveSetting.Polite);
        _announced = announced;
        return layoutWidth;

        void Add(CompactWords line, double before)
        {
            line.HorizontalAlignment = HorizontalAlignment.Center;
            line.Margin = new Thickness(0, before, 0, 0);
            group.Children.Add(line);
        }
    }

    // The column's turn: the frame's upright mapping, then the content's own mirroring undone (Layout sets _content's), so that
    // the column, drawn through both and the stage's frame, reads upright on the screen.
    private static Transform Upright(BrimDeck.Core.EdgeFrame frame)
    {
        var (m11, m12, m21, m22) = frame.Upright;
        // Mirrored frames flip the content's y (FlipY): the turn is the upright mapping followed by that flip, its own inverse.
        if (Mirrors(frame)) (m12, m22) = (-m12, -m22);
        var transform = new MatrixTransform(new Matrix(m11, m12, m21, m22, 0, 0));
        transform.Freeze();
        return transform;
    }
}
