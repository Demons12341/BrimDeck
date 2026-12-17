namespace BrimDeck.Core.Notices;

// Previous index of each new row (-1 for an arrival). Rows outside the longest surviving
// ordered run change rank themselves, while the run slides to make room.
public readonly record struct NoticeRowOrder(int From, bool Lift)
{
    public static NoticeRowOrder[] Match(IReadOnlyList<string> before, IReadOnlyList<string> after, Func<int, int, bool> changed)
    {
        var indices = new Dictionary<string, int>(before.Count, StringComparer.Ordinal);
        for (int i = 0; i < before.Count; i++) indices[before[i]] = i;
        var rows = new NoticeRowOrder[after.Count];
        bool ordered = true;
        int last = -1;
        for (int i = 0; i < rows.Length; i++)
        {
            int from = indices.GetValueOrDefault(after[i], -1);
            rows[i] = new(from, false);
            if (from < 0) continue;
            if (from < last) ordered = false;
            last = from;
        }
        if (ordered) return rows;

        // For a swap either row could be the mover. Prefer to keep the unchanged one.
        var scores = new long[rows.Length];
        var previous = new int[rows.Length];
        int best = -1;
        for (int i = 0; i < rows.Length; i++)
        {
            int from = rows[i].From;
            if (from < 0) continue;
            int prior = -1;
            for (int j = 0; j < i; j++)
                if (rows[j].From >= 0 && rows[j].From < from && (prior < 0 || scores[j] > scores[prior])) prior = j;
            previous[i] = prior;
            scores[i] = (prior < 0 ? 0 : scores[prior]) + rows.Length + (changed(from, i) ? 0L : 1L);
            rows[i] = new(from, from != i);
            if (best < 0 || scores[i] > scores[best]) best = i;
        }
        for (; best >= 0; best = previous[best]) rows[best] = new(rows[best].From, false);
        return rows;
    }
}
