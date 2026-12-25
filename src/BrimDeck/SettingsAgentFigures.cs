using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agents;

namespace BrimDeck;

// "会话用量", the last part of the Agent page: how a session's figures are laid out on the notices page, and which are shown.
public sealed partial class SettingsWindow
{
    private void AgentFiguresSection()
    {
        SectionTitle(Loc.T("会话用量", "Session figures"), null, () => Loc.T(
            "在通知页打开一个会话时，标题下方显示本轮的用量。已选择但工具没有记录的项目显示“—”；一个项目都不选时，不显示用量。",
            "Opening a session on the notices page shows the turn's figures under its title. A chosen item the tool does not record shows \"—\"; with none chosen, no figures are shown."));

        string layout = Loc.T("布局", "Layout");
        var cards = new UniformGrid { Columns = 2, Margin = new Thickness(-6, 6, -6, 0) };
        foreach (bool table in new[] { false, true })
        {
            string name = table ? Loc.T("表格", "Table") : Loc.T("分格", "Cells");
            var card = new RadioButton
            {
                Style = (Style)FindResource("SettingsChoice"), Content = FiguresPreview(table), Margin = new Thickness(6, 3, 6, 0),
                Tag = name, GroupName = "AgentFiguresLayout", IsChecked = S.AgentFiguresTable == table
            };
            AutomationProperties.SetName(card, layout + " " + name);
            card.Checked += (_, _) => { if (S.AgentFiguresTable != table) Change(s => s.AgentFiguresTable = table); };
            cards.Children.Add(card);
        }

        string items = Loc.T("显示的项目", "Items shown");
        var shown = new StackPanel { Margin = new Thickness(0, 12, 0, 12), Children = { SettingLabel(items) } };
        foreach (var (kind, figures) in AgentFigures.Kinds)
        {
            // The kind stands left of its chips, level with their first line.
            var line = new Grid { Margin = new Thickness(0, shown.Children.Count == 1 ? 10 : 6, 0, 0) };
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Loc.IsEnglish ? 72 : 56) });
            line.ColumnDefinitions.Add(new ColumnDefinition());
            var title = TextLine(AgentFigures.KindName(kind), 12, TextSecondary);
            title.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(new Border { Height = 32, VerticalAlignment = VerticalAlignment.Top, Child = title });
            var chips = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, -8, -2) };
            foreach (var figure in figures) chips.Children.Add(FigureChip(figure, items));
            Grid.SetColumn(chips, 1); line.Children.Add(chips);
            shown.Children.Add(line);
        }
        Group(new StackPanel { Margin = new Thickness(0, 12, 0, 12), Children = { SettingLabel(layout), cards } }, shown);
    }

    private ToggleButton FigureChip(AgentFigure figure, string title)
    {
        string name = AgentFigures.Name(figure);
        var chip = new ToggleButton
        {
            Style = (Style)FindResource("SettingsPickChip"), Content = new BrowserLabel { Text = name, VerticalAlignment = VerticalAlignment.Center },
            IsChecked = S.AgentFiguresShown.Contains(figure), Margin = new Thickness(0, 0, 8, 8)
        };
        AutomationProperties.SetName(chip, title + Loc.T("：", ": ") + name);
        void Choose(bool on) => Change(s => s.AgentFiguresShown = AgentFigures.Normalize(on ? s.AgentFiguresShown.Append(figure) : s.AgentFiguresShown.Where(other => other != figure)));
        chip.Checked += (_, _) => Choose(true); chip.Unchecked += (_, _) => Choose(false);
        return chip;
    }

    // The diagram on a layout's card: bars stand for names and numbers. Fixed, as the other pages' diagrams are (NoticeLayoutPreview).
    private Viewbox FiguresPreview(bool table)
    {
        const double width = 360, height = 84;
        var (ground, number, name) = _palette.Dark ? ("#151517", "#5E5E67", "#3A3A41") : ("#ECEDF2", "#B4B8C2", "#D0D3DB");
        var canvas = new Canvas { Width = width, Height = height, Background = UI.Brush(ground), IsHitTestVisible = false, Clip = new RectangleGeometry(new Rect(0, 0, width, height), 6, 6) };
        void Bar(double x, double y, double w, double h, string color)
        {
            var bar = new Rectangle { Width = w, Height = h, RadiusX = h / 2, RadiusY = h / 2, Fill = UI.Brush(color) };
            Canvas.SetLeft(bar, x); Canvas.SetTop(bar, y); canvas.Children.Add(bar);
        }
        (double Name, double Number)[] bars = [(44, 30), (20, 12), (32, 32), (32, 56), (38, 36), (20, 34), (20, 42), (32, 16)];
        for (int i = 0; i < bars.Length; i++)
            if (table)
            {
                double x = i < 4 ? 24 : 192, y = 15 + i % 4 * 16;
                Bar(x, y, bars[i].Name, 5, name); Bar(x + 144 - bars[i].Number, y, bars[i].Number, 5, number);
            }
            else
            {
                double x = 24 + i % 4 * 82, y = 15 + i / 4 * 32;
                Bar(x, y, bars[i].Name, 5, name); Bar(x, y + 11, bars[i].Number, 8, number);
            }
        return new Viewbox { Child = canvas, Stretch = Stretch.Uniform };
    }
}
