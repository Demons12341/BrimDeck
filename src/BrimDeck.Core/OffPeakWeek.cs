namespace BrimDeck.Core;

// A week of off-peak time, minute by minute and Monday first, as the settings paint it. It is read from a row's periods
// (AppEntry.OffPeak) and written back to them: each day's runs of off-peak minutes, with the days whose runs match sharing
// one period. Every minute is either off-peak or peak; there is nothing else.
public sealed class OffPeakWeek
{
    public const int Day = OffPeakPeriod.Day, Minutes = 7 * Day;
    private readonly bool[] _off = new bool[Minutes];

    public static int DayOf(DateTime local) => ((int)local.DayOfWeek + 6) % 7;

    public static OffPeakWeek From(IEnumerable<OffPeakPeriod>? periods)
    {
        var week = new OffPeakWeek();
        foreach (var period in periods ?? [])
            for (int day = 0; day < 7; day++)
            {
                if (!period.On(day)) continue;
                if (period.Start == period.End) week.Set(day, 0, Day, true);
                else if (period.Start < period.End) week.Set(day, period.Start, period.End, true);
                else { week.Set(day, period.Start, Day, true); week.Set((day + 1) % 7, 0, period.End, true); }
            }
        return week;
    }

    public OffPeakWeek Copy() { var copy = new OffPeakWeek(); _off.CopyTo(copy._off, 0); return copy; }
    public bool IsOff(int day, int minute) => _off[day * Day + minute];
    public bool Any => Array.IndexOf(_off, true) >= 0;
    // Whether every minute from From to To of the day is off-peak.
    public bool AllOff(int day, int from, int to)
    {
        for (int minute = from; minute < to; minute++) if (!_off[day * Day + minute]) return false;
        return true;
    }
    // Minutes From to To of each day from First to Last.
    public void Set(int first, int last, int from, int to, bool off)
    {
        for (int day = first; day <= last; day++) Set(day, from, to, off);
    }
    private void Set(int day, int from, int to, bool off) => Array.Fill(_off, off, day * Day + from, Math.Max(0, to - from));

    // The day's runs of off-peak minutes; a run to the end of the day ends at Day.
    public List<(int Start, int End)> Runs(int day)
    {
        var runs = new List<(int, int)>();
        int open = -1;
        for (int minute = 0; minute <= Day; minute++)
        {
            bool off = minute < Day && _off[day * Day + minute];
            if (off && open < 0) open = minute;
            else if (!off && open >= 0) { runs.Add((open, minute)); open = -1; }
        }
        return runs;
    }

    // One period for each run, shared by the days whose runs are the same, in the order of their first day. A run over the
    // whole day ends where it starts; a run to midnight ends at 0, which runs past midnight by nothing.
    public List<OffPeakPeriod> ToPeriods() => [.. Groups().SelectMany(group => group.Runs.Select(run =>
        new OffPeakPeriod { Start = run.Start, End = run.End == Day ? 0 : run.End, Days = group.Days }))];

    private List<(int Days, List<(int Start, int End)> Runs)> Groups()
    {
        var groups = new List<(int Days, List<(int Start, int End)> Runs)>();
        for (int day = 0; day < 7; day++)
        {
            var runs = Runs(day);
            if (runs.Count == 0) continue;
            int index = groups.FindIndex(group => group.Runs.SequenceEqual(runs));
            if (index >= 0) groups[index] = (groups[index].Days | 1 << day, groups[index].Runs);
            else groups.Add((1 << day, runs));
        }
        return groups;
    }

    // The off-peak time in words: "工作日 00:00–09:00、18:00–24:00；周末全天". Empty without any.
    public string Describe() => string.Join(Loc.T("；", "; "), Groups().Select(group =>
        DaysText(group.Days) + (group.Runs is [(0, Day)] ? Loc.T("全天", " all day") : " " + string.Join(Loc.T("、", ", "), group.Runs.Select(run => Span(run.Start, run.End))))));

    // The word joiners keep a wrapping line from breaking at the dash.
    public static string Span(int start, int end) => OffPeakPeriod.Format(start) + "\u2060–\u2060" + (end == Day ? "24:00" : OffPeakPeriod.Format(end));

    // The days of a bit set, Monday first: every day, weekdays, the weekend, a run of three or more as its ends, else a list.
    public static string DaysText(int days)
    {
        string[] names = [Loc.T("周一", "Mon"), Loc.T("周二", "Tue"), Loc.T("周三", "Wed"), Loc.T("周四", "Thu"), Loc.T("周五", "Fri"), Loc.T("周六", "Sat"), Loc.T("周日", "Sun")];
        switch (days & OffPeakPeriod.EveryDay)
        {
            case OffPeakPeriod.EveryDay: return Loc.T("每天", "Every day");
            case 0b001_1111: return Loc.T("工作日", "Weekdays");
            case 0b110_0000: return Loc.T("周末", "Weekends");
        }
        var on = Enumerable.Range(0, 7).Where(day => (days >> day & 1) != 0).ToList();
        if (on.Count >= 3 && on[^1] - on[0] == on.Count - 1) return names[on[0]] + Loc.T("至", "–") + names[on[^1]];
        return string.Join(Loc.T("、", ", "), on.Select(day => names[day]));
    }
}
