using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// A diagram for the cards that choose the side the notices page's list stands on ("列表位置"): the list and the notice in front as
// two named blocks with the line between them, in the settings' own colors. Fixed, always at the default share and unfolded, as
// the clipboard page's diagrams are (ShelfArrangementPreview): it says what the choice is, not how the page is set.
internal static class NoticeLayoutPreview
{
    private const double Width = 372, Height = 136, Edge = 14, Top = 16, Tall = 104, Gap = 16;
    private const string ListIcon = "M 8,6 H 21 M 8,12 H 21 M 8,18 H 21 M 3,6 H 3.01 M 3,12 H 3.01 M 3,18 H 3.01";
    private const string NoticeIcon = "M 21,15 A 2,2 0 0 1 19,17 H 7 L 3,21 V 5 A 2,2 0 0 1 5,3 H 19 A 2,2 0 0 1 21,5 Z";

    // Ground: the diagram's background. Plain: a column. Line and Strong: what stands for words, icons and buttons. Chosen: the
    // list's selected row. Rule: the line between the columns.
    private sealed record Tones(string Ground, string Plain, string Line, string Strong, string Chosen, string Rule, string Primary, string List, string Notice)
    {
        public static Tones For(SettingsPalette palette) => palette.Dark
            ? new("#151517", "#222226", "#45454D", "#6A6A74", "#323238", "#5A5A63", palette.Primary, "#7FB2FF", "#E8BE6A")
            : new("#ECEDF2", "#E0E2E9", "#CFD2DA", "#A9ADB9", "#CDD1DB", "#B9BCC6", palette.Primary, "#2F74DA", "#B9820F");
    }

    public static FrameworkElement Create(bool listLeft, SettingsPalette palette)
    {
        var tones = Tones.For(palette);
        double room = Width - 2 * Edge - Gap, list = Math.Round(room * NoticeColumns.DefaultShare / 100), notice = room - list;
        var (first, second) = listLeft ? (ListBlock(list, tones), NoticeBlock(notice, tones)) : (NoticeBlock(notice, tones), ListBlock(list, tones));
        double line = Edge + first.Width + Gap / 2;
        var canvas = new Canvas { Width = Width, Height = Height };
        Place(canvas, first, Edge, Top);
        Place(canvas, second, line + Gap / 2, Top);
        Place(canvas, new Rectangle { Width = 1, Height = Tall - 8, Fill = UI.Brush(tones.Rule) }, line - .5, Top + 4);
        var scene = new Grid
        {
            Width = Width, Height = Height, Background = UI.Brush(tones.Ground), IsHitTestVisible = false,
            Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), 9, 9), UseLayoutRounding = false, SnapsToDevicePixels = false, Children = { canvas }
        };
        // Drawn small and enlarged: ideal text layout keeps the names sharp (CompactStylePreview).
        TextOptions.SetTextFormattingMode(scene, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(scene, TextRenderingMode.Grayscale);
        return new Viewbox { Child = scene, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Stretch };
    }

    // Three rows of an icon and two lines, the first one selected.
    private static Canvas ListBlock(double width, Tones tones)
    {
        var block = Block(width, Loc.T("通知列表", "List"), ListIcon, tones.List, tones);
        double words = width - 38;
        (double Title, double Text)[] rows = [(.5, .75), (.36, .84), (.43, .6)];
        for (int i = 0; i < rows.Length; i++)
        {
            double y = 29 + i * 23;
            if (i == 0) Place(block, Bar(width - 10, 22, tones.Chosen), 5, y);
            Place(block, new Ellipse { Width = 12, Height = 12, Fill = UI.Brush(tones.Strong) }, 10, y + 5);
            Place(block, Bar(words * rows[i].Title, 4, tones.Strong), 28, y + 5);
            Place(block, Bar(words * rows[i].Text, 4, i == 0 ? tones.Strong : tones.Line), 28, y + 13);
        }
        return block;
    }

    // The notice in front: its picture and title, two lines of text and two buttons.
    private static Canvas NoticeBlock(double width, Tones tones)
    {
        var block = Block(width, Loc.T("通知内容", "Notice"), NoticeIcon, tones.Notice, tones);
        Place(block, Bar(24, 24, tones.Strong), 10, 32);
        Place(block, Bar(72, 5, tones.Strong), 41, 36);
        Place(block, Bar(44, 4, tones.Line), 41, 47);
        Place(block, Bar(width - 34, 4, tones.Line), 10, 65);
        Place(block, Bar(width - 74, 4, tones.Line), 10, 74);
        Place(block, Bar(40, 11, tones.Strong), 10, 86);
        Place(block, Bar(40, 11, tones.Line), 55, 86);
        return block;
    }

    // A column with its icon, of a 24 unit grid in a fixed box, and its name at the top.
    private static Canvas Block(double width, string name, string icon, string color, Tones tones)
    {
        var block = new Canvas { Width = width, Height = Tall };
        Place(block, new Rectangle { Width = width, Height = Tall, RadiusX = 6, RadiusY = 6, Fill = UI.Brush(tones.Plain) }, 0, 0);
        var mark = new Path { Data = Geometry.Parse(icon), Stroke = UI.Brush(color), StrokeThickness = 2.2, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
        Place(block, new Viewbox { Width = 13, Height = 13, Child = new Canvas { Width = 24, Height = 24, Children = { mark } } }, 9, 9);
        Place(block, new BrowserLabel { Text = name, FontFamily = UI.PanelFont, FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = UI.Brush(tones.Primary) }, 27, 8);
        return block;
    }

    private static Rectangle Bar(double width, double height, string fill)
        => new() { Width = width, Height = height, RadiusX = Math.Min(height / 2, 6), RadiusY = Math.Min(height / 2, 6), Fill = UI.Brush(fill) };

    private static void Place(Canvas canvas, UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left); Canvas.SetTop(element, top);
        canvas.Children.Add(element);
    }
}
