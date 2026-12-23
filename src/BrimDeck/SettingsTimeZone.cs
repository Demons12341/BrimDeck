using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// "时区" on the general page: the zone BrimDeck shows times in (DeckTime). It follows Windows unless another is chosen.
public sealed partial class SettingsWindow
{
    // The zones as named in a language. Reading them takes a moment, so it begins with the page and off the UI thread.
    private static (string Language, Task<TimeZoneList> List)? _timeZones;
    private static Task<TimeZoneList> TimeZones()
    {
        if (_timeZones is { } kept && kept.Language == Loc.Language && !kept.List.IsFaulted) return kept.List;
        var culture = Loc.Culture;
        var reading = Task.Run(() => TimeZoneList.Read(culture));
        _timeZones = (Loc.Language, reading);
        return reading;
    }

    // Off-peak hours are Windows' own; said beside them while the times are shown in another zone.
    private static string WindowsZoneNote => DeckTime.Zone.Id == TimeZoneInfo.Local.Id ? "" : Loc.T("按 Windows 时区计算。", " In Windows' time zone.");

    private FrameworkElement TimeZoneRow()
    {
        string title = Loc.T("时区", "Time zone"), follow = Loc.T("跟随 Windows", "Follow Windows");
        var zones = TimeZones();
        string Label() => S.TimeZone.Length == 0 ? follow : TimeZoneList.Label(S.TimeZone, Loc.Culture, DateTimeOffset.UtcNow) ?? follow;
        string shown = Label();
        // Drawn as the other boxes of the group are (SettingsCombo), with the searchable list of the quota sources.
        var select = new DropDownButton { Style = (Style)FindResource("SettingsButton"), Value = () => shown, Width = 220, Height = 31, Padding = new Thickness(9, 0, 10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = UI.Brush(_palette.Input), BorderBrush = UI.Brush(_palette.InputBorder) };
        var content = new DockPanel();
        var arrow = new Path { Data = Geometry.Parse("M0.5,0.5 L4.5,4.5 L8.5,0.5"), Width = 9, Height = 5, StrokeThickness = 1.25, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, Stroke = UI.Brush(TextSecondary), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 1, 0, 0) };
        DockPanel.SetDock(arrow, Dock.Right); content.Children.Add(arrow);
        var words = TextLine(shown, 12, TextPrimary); words.VerticalAlignment = VerticalAlignment.Center; words.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(words);
        select.Content = content;
        AutomationProperties.SetName(select, title); AutomationProperties.SetAutomationId(select, "time-zone");
        void Show() { shown = Label(); words.Text = shown; }
        select.Click += async (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            var list = await zones;
            if (!select.IsLoaded || select.CloseMenu is not null) return;
            // Built each time: the offsets are those of the moment, and the choice made last is the one marked.
            using (OwnFonts()) TimeZoneMenu(select, list, follow, Show)();
        };
        return Row(title, select, help: () => Loc.T("时钟、日程、提醒、通知和用量统计按这里的时区显示。日程的时间不会换算：8:00 的日程换时区后仍是 8:00。\n天气仍按城市的当地时间显示；AI 工具的低峰时间和主题的昼夜切换仍按 Windows 的时区。",
            "The clock, events, reminders, notices and usage statistics are shown in this time zone. Events are not converted: one at 8:00 stays at 8:00 in the new zone.\nWeather stays in the city's own time; AI tools' off-peak hours and a theme's day and night stay in Windows' time zone."));
    }

    private Action TimeZoneMenu(DropDownButton select, TimeZoneList list, string follow, Action chosen)
    {
        var now = DateTimeOffset.UtcNow;
        var items = new StackPanel();
        var options = new Dictionary<string, Button>(StringComparer.Ordinal);
        Button? current = null;
        Button Add(string id, string text)
        {
            bool selected = id == S.TimeZone;
            var item = MenuEntry(text, "", true, selected);
            if (((DockPanel)item.Content).Children[0] is FrameworkElement label)
            {
                if (label is TextBlock line) line.TextTrimming = TextTrimming.CharacterEllipsis;
                // A name cut short is given in full.
                label.SizeChanged += (_, _) =>
                {
                    label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    item.ToolTip = label.DesiredSize.Width > label.ActualWidth + 0.5 ? text : null;
                };
            }
            AutomationProperties.SetName(item, text);
            item.Click += (_, _) =>
            {
                select.CloseMenu?.Invoke();
                if (id == S.TimeZone) return;
                PopupMotion.AfterClose(() => { Change(s => s.TimeZone = id); chosen(); });
            };
            if (selected) current = item;
            items.Children.Add(item);
            return item;
        }
        var own = Add("", follow);
        items.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider), Margin = new Thickness(4, 4, 4, 4) });
        foreach (var zone in list.All(now)) options[zone.Id] = Add(zone.Id, zone.Label(now));
        return SearchMenu(select, Loc.T("搜索城市、地区或时差", "Search a city, region or offset"), 320, items, current,
            text => (follow.Contains(text.Trim(), StringComparison.OrdinalIgnoreCase) ? new[] { own } : []).Concat(list.Find(text, now).Select(zone => options[zone.Id])));
    }
}
