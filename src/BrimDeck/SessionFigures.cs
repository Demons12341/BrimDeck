using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// A turn's figures in a session's focus (AgentFigures), in the layout chosen in the settings and always in the figures' one order.
// Cells: the name over the number, four to a row (two on a narrow column), row by row. Table: the name at the left and the number
// at the right, in one to three columns whose lengths differ by one line at most, column by column.
internal sealed class SessionFigures : Panel
{
    private const double CellHeight = 34, CellGap = 8, CellMost = 128, FourCells = 320;
    private const double LineHeight = 20, ColumnGap = 24, ColumnLeast = 140, ColumnMost = 204;
    private readonly bool _table;
    private int _columns = 1;
    private double _column;

    // Null when there is nothing to show. below: under the words it follows, rather than over them.
    public static SessionFigures? Create(IReadOnlyList<AgentFigureValue> values, bool table, bool below = false)
        => values.Count == 0 ? null : new(values, table) { Margin = below ? new Thickness(0, 14, 0, 0) : new Thickness(0, 0, 0, 14) };

    private SessionFigures(IReadOnlyList<AgentFigureValue> values, bool table)
    {
        _table = table;
        foreach (var value in values)
        {
            var item = table ? Line(value) : Cell(value);
            AutomationProperties.SetName(item, value.Name + " " + value.Text);
            Children.Add(item);
        }
    }

    // A figure the tool does not give is a dash as quiet as the names.
    private static string Color(AgentFigureValue value) => value.Number is null ? UI.Tertiary : UI.Primary;

    private static FrameworkElement Line(AgentFigureValue value)
    {
        var number = UI.Fixed(value.Text, 12, LineHeight, Color(value));
        number.Margin = new Thickness(6, 0, 0, 0);
        // The number keeps its room; a name too long for what is left is cut short.
        var line = new Grid { Height = LineHeight, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } }, Children = { UI.Fixed(value.Name, 11.5, LineHeight, UI.Tertiary), number } };
        Grid.SetColumn(number, 1);
        return line;
    }

    private static FrameworkElement Cell(AgentFigureValue value)
    {
        var number = new BrowserLabel
        {
            FontFamily = UI.PanelFont, FontSize = 13, LineHeight = 18, Margin = new Thickness(0, 1, 0, 0), Foreground = UI.Brush(Color(value)), TextWrapping = TextWrapping.NoWrap
        };
        // A unit written apart from its number is smaller and quieter ("104 tok/s"); one written on to it is a part of it ("99.7%").
        bool apart = value.Number is not null && value.Unit.StartsWith(' ');
        number.Inlines.Add(new Run(apart ? value.Number : value.Text));
        if (apart) number.Inlines.Add(new Run(value.Unit) { FontSize = 11, Foreground = UI.Brush(UI.Secondary) });
        return new StackPanel { Children = { UI.Fixed(value.Name, 11, 15, UI.Tertiary), number } };
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsFinite(available.Width) ? available.Width : 4 * CellMost;
        if (_table)
        {
            _columns = Math.Clamp((int)((width + ColumnGap) / (ColumnLeast + ColumnGap)), 1, 3);
            _column = _columns == 1 ? width : Math.Min(ColumnMost, (width - (_columns - 1) * ColumnGap) / _columns);
        }
        else
        {
            _columns = width >= FourCells ? 4 : 2;
            _column = Math.Min(CellMost, width / _columns);
        }
        foreach (UIElement child in InternalChildren) child.Measure(new Size(_column, _table ? LineHeight : CellHeight));
        int rows = (InternalChildren.Count + _columns - 1) / _columns;
        return new Size(0, _table ? rows * LineHeight : rows * CellHeight + (rows - 1) * CellGap);
    }

    protected override Size ArrangeOverride(Size final)
    {
        int count = InternalChildren.Count;
        for (int i = 0; i < count; i++)
        {
            var (column, row) = _table ? TablePlace(i, count, _columns) : (i % _columns, i / _columns);
            InternalChildren[i].Arrange(_table ? new Rect(column * (_column + ColumnGap), row * LineHeight, _column, LineHeight)
                : new Rect(column * _column, row * (CellHeight + CellGap), _column, CellHeight));
        }
        return final;
    }

    // Where a line goes among the columns: shared out evenly, the first columns taking one more each where they do not divide.
    internal static (int Column, int Row) TablePlace(int index, int count, int columns)
    {
        int least = count / columns, longer = count % columns, inLonger = longer * (least + 1);
        return index < inLonger ? (index / (least + 1), index % (least + 1)) : (longer + (index - inLonger) / least, (index - inLonger) % least);
    }
}
