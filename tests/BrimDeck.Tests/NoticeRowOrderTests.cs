using BrimDeck.Core.Notices;

internal static class NoticeRowOrderTests
{
    public static void Run(Action<string, bool> check)
    {
        NoticeRowOrder[] Match(string next, string changed = "") => NoticeRowOrder.Match(
            ["a", "b", "c", "d"], next.Select(c => c.ToString()).ToArray(), (_, i) => changed.Contains(next[i]));
        check("A burst shifts the retained rows once", Match("xyzabcd").SequenceEqual(
            [new(-1, false), new(-1, false), new(-1, false), new(0, false), new(1, false), new(2, false), new(3, false)]));
        check("Removing the second row slides the rest", Match("acd").SequenceEqual([new(0, false), new(2, false), new(3, false)]));
        check("Only the fourth chat lifts", Match("dabc").SequenceEqual([new(3, true), new(0, false), new(1, false), new(2, false)]));
        check("A session drops to the foot", Match("bcda").SequenceEqual([new(1, false), new(2, false), new(3, false), new(0, true)]));
        check("The changed session lifts in either direction", Match("bacd", "a")[1].Lift && Match("bacd", "b")[0].Lift);
        check("An arrival and removal can accompany a lift", Match("xdac").SequenceEqual([new(-1, false), new(3, true), new(0, false), new(2, false)]));
        check("A new preview alone does not lift", Match("abcd", "a").All(r => !r.Lift));
    }
}
