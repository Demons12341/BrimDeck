using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// "节日" and "月历" of the planner's settings: the festivals shown and of which countries, and the month's calendars and first day of a
// week. Each follows the country of the chosen time zone unless another is chosen, and says what that comes to (AgendaLocale).
public sealed partial class SettingsWindow
{
    private static string RegionName(string code, IReadOnlyList<HolidayCalendar.Region> regions) => regions.FirstOrDefault(region => region.Code == code)?.Name ?? code;

    private void AgendaHolidaySection()
    {
        SectionTitle(Loc.T("节日", "Holidays"));
        var regions = HolidayCalendar.Regions();
        // The rows under the switch turn off with it in place, so the switch keeps its animation.
        var chips = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, MaxWidth = 460, Margin = new Thickness(0, 4, 0, 4) };
        void Fill()
        {
            chips.Children.Clear();
            foreach (var code in S.AgendaHolidayRegions)
                chips.Children.Add(RegionChip(code.Length == 0 ? FollowZone(regions) : RegionName(code, regions), () => { Change(s => s.AgendaHolidayRegions.Remove(code)); Fill(); }));
            chips.Children.Add(AddRegionButton(regions, Fill));
        }
        Fill();
        var where = Row(Loc.T("国家或地区", "Countries or regions"), chips, help: () => Loc.T("“跟随时区”随“常规 › 时区”变化，也可以添加其他国家或地区。同一天有多个节日时，按这里的顺序显示。",
            "\"Follow time zone\" changes with General › Time zone. Other countries or regions can be added. A day's holidays are listed in this order."));
        var which = MusicChoice(Loc.T("显示范围", "Show"), S.AgendaDaysOffOnly,
            [(false, Loc.T("全部节日", "All holidays")), (true, Loc.T("仅放假的节日", "Days off only"))],
            value => Change(s => s.AgendaDaysOffOnly = value), width: 240);
        where.IsEnabled = which.IsEnabled = S.AgendaHolidays;
        Group(Toggle(Loc.T("显示节日", "Show holidays"), S.AgendaHolidays, value => { Change(s => s.AgendaHolidays = value); where.IsEnabled = which.IsEnabled = value; },
            help: Loc.T("在月历的日期下方显示节日名称。中国的放假和补班日期另外标出“休”和“班”。数据随软件更新，不需要联网。",
                "Names the holidays under the month's dates. China's days off and make-up workdays are also marked 休 and 班. The data comes with BrimDeck's updates; nothing is downloaded.")), where, which);
    }

    // "跟随时区：中国"; without a country for the zone, "跟随时区".
    private static string FollowZone(IReadOnlyList<HolidayCalendar.Region> regions)
    {
        string country = AgendaLocale.Current.Country;
        return Loc.T("跟随时区", "Follow time zone") + (country.Length == 0 ? "" : Loc.T("：", ": ") + RegionName(country, regions));
    }

    private FrameworkElement RegionChip(string name, Action remove)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        var words = TextLine(name, 12, TextPrimary); words.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(words);
        var cross = ActionButton("", remove);
        cross.Content = new Path { Data = Geometry.Parse("M0,0 L7,7 M7,0 L0,7"), Width = 7, Height = 7, StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, Stroke = UI.Brush(TextSecondary) };
        cross.Width = cross.Height = 20; cross.MinWidth = cross.MinHeight = 0; cross.Padding = new Thickness(0); cross.Margin = new Thickness(4, 0, 0, 0);
        cross.Background = cross.BorderBrush = Brushes.Transparent;
        AutomationProperties.SetName(cross, Loc.T("移除 ", "Remove ") + name);
        line.Children.Add(cross);
        return new Border { Child = line, Height = 31, CornerRadius = new CornerRadius(6), Background = UI.Brush(Inset), Padding = new Thickness(10, 0, 5, 0), Margin = new Thickness(0, 3, 6, 3) };
    }

    // "添加": the regions not chosen yet, searched by either name or by code.
    private Button AddRegionButton(IReadOnlyList<HolidayCalendar.Region> regions, Action changed)
    {
        string add = Loc.T("添加", "Add");
        var select = new DropDownButton { Style = (Style)FindResource("SettingsButton"), Content = add, Value = () => "", Height = 31, Margin = new Thickness(0, 3, 0, 3) };
        AutomationProperties.SetName(select, Loc.T("添加国家或地区", "Add a country or region")); AutomationProperties.SetAutomationId(select, "holiday-region-add");
        select.Click += (_, _) =>
        {
            if (select.CloseMenu is { } close) { close(); return; }
            using (OwnFonts()) RegionMenu(select, regions, changed)();
        };
        return select;
    }

    private Action RegionMenu(DropDownButton select, IReadOnlyList<HolidayCalendar.Region> regions, Action changed)
    {
        var items = new StackPanel();
        var options = new List<(string[] Terms, Button Item)>();
        void Add(string code, string name, params string[] terms)
        {
            if (S.AgendaHolidayRegions.Contains(code)) return;
            var item = MenuEntry(name, "", true, false);
            AutomationProperties.SetName(item, name);
            item.Click += (_, _) =>
            {
                select.CloseMenu?.Invoke();
                PopupMotion.AfterClose(() => { Change(s => { if (!s.AgendaHolidayRegions.Contains(code)) s.AgendaHolidayRegions.Add(code); }); changed(); });
            };
            items.Children.Add(item);
            options.Add((terms, item));
        }
        Add("", FollowZone(regions), FollowZone(regions));
        foreach (var region in regions) Add(region.Code, region.Name, region.Chinese, region.English, region.Code);
        // Names that begin with the words come first.
        return SearchMenu(select, Loc.T("搜索国家或地区", "Search countries or regions"), 260, items, null, text =>
        {
            string query = text.Trim();
            return options.Select(option => (option.Item, Rank: option.Terms.Min(term => term.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 0 : term.Contains(query, StringComparison.OrdinalIgnoreCase) ? 1 : 2)))
                .Where(option => option.Rank < 2).OrderBy(option => option.Rank).Select(option => option.Item);
        });
    }

    private void AgendaMonthSection()
    {
        SectionTitle(Loc.T("月历", "Month"));
        double width = Loc.IsEnglish ? 250 : 200;
        string country = AgendaLocale.Current.Country;
        static string Follow(string now) => Loc.T($"跟随地区（{now}）", $"Follow region ({now})");
        static string Day(DayOfWeek day) => AgendaText.Weekday(day);

        AgendaWeekStart[] days = [AgendaWeekStart.Region, AgendaWeekStart.Monday, AgendaWeekStart.Sunday, AgendaWeekStart.Saturday];
        string week = Loc.T("每周第一天", "Week starts on");
        var weekRow = Row(week, ProfileCombo(week, [.. days.Select(day => day == AgendaWeekStart.Region ? Follow(Day(AgendaLocale.WeekStartOf(day, country))) : Day(AgendaLocale.WeekStartOf(day, country)))],
            Array.IndexOf(days, S.AgendaWeekStart), index => Change(s => s.AgendaWeekStart = days[index]), width));

        // What stands under the dates by region depends on the month's calendar, so its list is made again with each choice of that.
        AgendaSecondCalendar[] seconds = [.. Enum.GetValues<AgendaSecondCalendar>()];
        string none = Loc.T("不显示", "None"), second = Loc.T("日期下方显示", "Under the dates");
        var secondHost = new Border();
        void FillSecond()
        {
            var main = AgendaLocale.MainOf(S.AgendaMainCalendar, country);
            string Name(AgendaSecondCalendar choice) => choice == AgendaSecondCalendar.None ? none
                : choice == AgendaSecondCalendar.Region ? Follow(AgendaLocale.SecondOf(choice, country, main) is { } own ? CalendarSystems.Name(own) : none)
                : CalendarSystems.Name(Enum.Parse<CalendarSystem>(choice.ToString()));
            secondHost.Child = ProfileCombo(second, [.. seconds.Select(Name)], Array.IndexOf(seconds, S.AgendaSecondCalendar), index => Change(s => s.AgendaSecondCalendar = seconds[index]), width);
        }
        FillSecond();

        AgendaMainCalendar[] mains = [.. Enum.GetValues<AgendaMainCalendar>()];
        string calendar = Loc.T("历法", "Calendar");
        Group(weekRow,
            Row(calendar, ProfileCombo(calendar, [.. mains.Select(choice => choice == AgendaMainCalendar.Region ? Follow(CalendarSystems.Name(AgendaLocale.MainOf(choice, country))) : CalendarSystems.Name(AgendaLocale.MainOf(choice, country)))],
                    Array.IndexOf(mains, S.AgendaMainCalendar), index => { Change(s => s.AgendaMainCalendar = mains[index]); FillSecond(); }, width),
                help: () => Loc.T("决定计划页和时钟旁日期的年份、月份和日期。可选公历、波斯历、佛历。已添加的日程不受影响，重复日程仍按公历计算。",
                    "The years, months and days of the planner and of the date beside the clock: Gregorian, Persian or Buddhist. Events already added are not changed, and repeating events still follow the Gregorian calendar.")),
            Row(second, secondHost, help: () => Loc.T("用小字同时显示另一种历法，也可以不显示。选择农历时同时显示节气。伊斯兰历可能与当地公布的日期相差一天。",
                "Another calendar's dates in small letters, or none. With the Chinese lunar calendar the solar terms show too. Islamic dates may differ from those announced locally by a day.")));
    }
}
