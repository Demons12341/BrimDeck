using BrimDeck.Core.Notices;
using static BrimDeck.Core.Notices.NoticeEmptyPart;

// The empty notices page at every height it can have: 98 DIP (the lowest page) to 346 (the highest).
static class NoticeEmptyFitTests
{
    // Bell, title, small title, hint, state, buttons; the English hint takes two lines at the narrowest page.
    private static readonly double[] Chinese = [36, 26, 22, 16, 16, 32], English = [36, 26, 22, 33, 16, 33];

    public static void Run(Action<string, bool> check)
    {
        bool inside = true, kept = true, ordered = true, grows = true;
        foreach (var heights in new[] { Chinese, English })
        {
            int before = 0;
            for (double height = 98; height <= 346; height += .5)
            {
                var tops = NoticeEmptyFit.Tops(height, heights);
                var shown = Enumerable.Range(0, tops.Length).Where(i => tops[i] is not null).OrderBy(i => tops[i]).ToList();
                inside &= shown.All(i => tops[i] >= NoticeEmptyFit.Above && tops[i] + heights[i] <= height);
                kept &= tops[(int)State] is not null && tops[(int)Buttons] is not null && tops[(int)Title] is null != tops[(int)SmallTitle] is null;
                ordered &= shown.SequenceEqual(shown.Order())
                    && shown.Zip(shown.Skip(1)).All(pair => tops[pair.Second] - tops[pair.First] - heights[pair.First] >= NoticeEmptyFit.Between);
                grows &= shown.Count >= before; before = shown.Count;
            }
        }
        check("The empty notices page never cuts a part, and always shows its state and buttons", inside && kept);
        check("The empty notices page keeps its parts in order and apart, and a higher page never shows fewer", ordered && grows);

        double?[] At(double height) => NoticeEmptyFit.Tops(height, Chinese);
        // 172: 6 above, the parts' 126 and the least spaces, 40. 118: 6, 90 and 22.
        check("The empty notices page drops the bell, then the hint, where the least spaces no longer fit",
            At(172)[(int)Bell] is not null && At(171.5)[(int)Bell] is null && At(171.5)[(int)Hint] is not null
            && At(118)[(int)Hint] is not null && At(117.5)[(int)Hint] is null && At(117.5)[(int)SmallTitle] is not null);
        check("The empty notices page has its full spaces at the default size, a little above the middle",
            At(230).SequenceEqual([18, 70, null, 101, 131, 165]));
        Motion(check);
    }

    // The page while its height changes, a frame at a time: dragged slowly, fast and back, and in one step, across both limits.
    private static void Motion(Action<string, bool> check)
    {
        const double Frame = 1 / 60.0;
        static IEnumerable<double> Line(double from, double to, int frames) => Enumerable.Range(1, frames).Select(i => from + (to - from) * i / frames);
        double[][] drags =
        [
            [.. Line(230, 98, 60)], [.. Line(230, 98, 8)], [.. Line(230, 98, 3)], [98], [.. Line(98, 230, 8)], [230],
            [.. Line(230, 165, 3), .. Line(165, 230, 3), .. Line(230, 98, 4), .. Line(98, 180, 4)],
            // Turned back before the last change has ended.
            [.. Enumerable.Repeat(180.0, 8), 164, 148, 132], [.. Enumerable.Repeat(171.0, 3), 116, 106, 116]
        ];
        // And a hand that goes up and down as it likes, the same each run.
        var random = new Random(20261225);
        drags = [.. drags, .. Enumerable.Range(0, 200).Select(_ => Enumerable.Range(0, 24).Select(_ => 98 + random.NextDouble() * 132).ToArray())];
        bool inside = true, clear = true, smooth = true, steady = true, rests = true;
        foreach (var heights in new[] { Chinese, English })
            foreach (var drag in drags)
            {
                var motion = new NoticeEmptyMotion();
                double time = 0, height = drag[0] == 98 || drag[^1] == 98 ? 230 : 98;
                var last = motion.At(height, heights, time, animate: false).ToArray();
                foreach (double next in drag.Concat(Enumerable.Repeat(drag[^1], 12)))
                {
                    time += Frame;
                    var now = motion.At(next, heights, time, animate: true).ToArray();
                    for (int i = 0; i < now.Length; i++)
                    {
                        // What is to be shown only comes, and what is not only goes: nothing blinks.
                        bool stays = NoticeEmptyFit.Tops(next, heights)[i] is not null;
                        steady &= stays ? now[i].Opacity >= last[i].Opacity - 1e-9 : now[i].Opacity <= last[i].Opacity + 1e-9;
                        if (now[i].Opacity == 0) continue;
                        inside &= now[i].Y >= 0 && now[i].Y + heights[i] <= next + .01;
                        // Two parts never lie on each other where both can be read; the titles change places.
                        for (int j = i + 1; j < now.Length; j++)
                            if (now[j].Opacity > 0 && (i, j) != ((int)Title, (int)SmallTitle))
                                clear &= Math.Min(now[i].Y + heights[i], now[j].Y + heights[j]) - Math.Max(now[i].Y, now[j].Y) <= Math.Min(heights[i], heights[j]) / 2 + .01;
                    }
                    // With the height still, nothing jumps: the buttons cross their whole range (about 107) in no less than three frames.
                    if (next == height) smooth &= Math.Abs(now[(int)Buttons].Y - last[(int)Buttons].Y) <= 36;
                    last = now; height = next;
                }
                var still = new NoticeEmptyMotion().At(height, heights, 0, animate: false);
                rests &= !motion.Moving && last.SequenceEqual(still);
            }
        check("The empty notices page's parts stay inside the page and off each other on every frame of a drag", inside && clear);
        check("The empty notices page's parts never blink, also when a drag turns back before a change has ended", steady);
        check("The empty notices page's parts move without a jump and come to rest where a new page has them", smooth && rests);

        var hidden = new NoticeEmptyMotion();
        hidden.At(230, Chinese, 0, animate: false); hidden.At(160, Chinese, .01, animate: true);
        bool moving = hidden.Moving;
        hidden.Finish();
        check("An empty notices page hidden while it moves is in place when it shows again",
            moving && !hidden.Moving && hidden.At(160, Chinese, .02, animate: true).SequenceEqual(new NoticeEmptyMotion().At(160, Chinese, 0, animate: false)));
    }
}
