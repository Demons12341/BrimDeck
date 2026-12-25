using BrimDeck.Core;
using BrimDeck.Core.Notices;

// A notice's motion in a pixel theme (PixelNotice, PixelNoticeGrid): whole cells and blocks at every scale, the two halves of the
// island alike, and the island's own shape again once it has played.
internal static class PixelNoticeTests
{
    public static void Run(Action<string, bool> check)
    {
        check("Pixel notice: the light's brightness goes in five steps",
            PixelNotice.Level(-1) == 0 && PixelNotice.Level(.124) == 0 && PixelNotice.Level(.125) == 1 && PixelNotice.Level(.874) == 3 && PixelNotice.Level(.875) == 4 && PixelNotice.Level(2) == 4);

        check("Pixel notice: a width moves by whole blocks from the island's own, and the notice's has room for its words within the most",
            PixelNotice.Snap(198, 201.9, 8) == 198 && PixelNotice.Snap(198, 202, 8) == 206 && PixelNotice.Snap(198, 187, 8) == 190 && PixelNotice.Snap(198, 187, 0) == 187
            && PixelNotice.Fit(198, 198, 72, 400, 8) == 198 && PixelNotice.Fit(198, 198.1, 72, 400, 8) == 206 && PixelNotice.Fit(198, 150, 72, 400, 8) == 150 && PixelNotice.Fit(198, 151, 72, 400, 8) == 158
            && PixelNotice.Fit(198, 300, 72, 300, 8) == 294);
        check("Pixel notice: without room for the least width, or for a whole block over it, the island keeps its own",
            PixelNotice.Fit(120, NoticeRebound.TargetWidth(300, 72, 35.7, 120), 72, 35.7, 8) == 120 && PixelNotice.Fit(198, 300, 294, 300, 8) == 294 && PixelNotice.Fit(198, 300, 295, 300, 8) == 198);

        var shake = Enumerable.Range(0, 600).Select(i => PixelNotice.Shake(i / 1000.0)).ToArray();
        check("Pixel notice: a staying notice's ends go out two blocks, then one, and never in",
            shake[0] == 0 && shake[..128].Max() == 2 && shake[128..256].All(b => b == 0) && shake[256..384].Max() == 1 && shake[384..].All(b => b == 0) && shake.Min() == 0
            && shake.Zip(shake.Skip(1)).All(pair => Math.Abs(pair.First - pair.Second) <= 1));

        check("Pixel notice: the rebound goes past its width by a block at least, and not at all without a way to go",
            NoticeRebound.Enter(198, 206, 0, 1, least: 8).Overshoot() == 8 && NoticeRebound.Enter(198, 598, 0, 1, least: 8).Overshoot() == 28
            && NoticeRebound.Enter(300, 200, 0, 1, inward: 5, least: 8).Overshoot() == 5 && NoticeRebound.Enter(198, 198, 0, 1, least: 8).Overshoot() == 0);

        bool rest = true, lifted = true, alike = true, level = true, rings = true, flat = true;
        foreach (var dpi in new[] { 1, 1.25, 1.5, 1.75, 2 })
            foreach (var form in new[] { IslandForm.Capsule, IslandForm.Notch, IslandForm.Line })
                foreach (var width in new[] { 199, 1340 })
                {
                    var grid = Grid(form, width, dpi);
                    int all = grid.RowAt.Length - 1, pad = PixelNoticeGrid.Pad;
                    grid.Move(null);
                    var before = grid.Fill(4).ToArray();
                    int most = 0;
                    for (int i = 1; i < 120; i++)
                    {
                        grid.Move(i / 60.0);
                        var cells = grid.Fill(4);
                        for (int c = 0; c < cells.Length / all; c++)
                        {
                            var column = cells.Slice(c * all, all);
                            int up = 0, down = 0;
                            while (up < pad && column[pad - 1 - up] >= PixelNoticeGrid.Island) up++;
                            while (down < pad && column[pad + grid.Rows + down] >= PixelNoticeGrid.Island) down++;
                            most = Math.Max(most, Math.Max(up, down));
                            // The capsule's and the indicator's upper and lower edges move alike; the notch's upper one is the screen's.
                            alike &= form == IslandForm.Notch ? up == 0 && !column[..pad].ContainsAnyExcept((byte)0) : up == down;
                            flat &= form != IslandForm.Notch || (column[pad] & PixelNoticeGrid.Top) == 0 || column[pad] < PixelNoticeGrid.Island;
                        }
                    }
                    lifted &= most == (form == IslandForm.Line ? 1 : PixelNotice.MostLift);
                    grid.Move(PixelNotice.Settled(form));
                    rest &= grid.Fill(4).SequenceEqual(before);
                    level &= Enumerable.Range(0, all).All(i => grid.RowAt[i + 1] > grid.RowAt[i]) && grid.RowAt[pad] == 0 && grid.RowAt[pad + grid.Rows] == (int)Math.Round((form == IslandForm.Line ? 4 : 32) * dpi);
                    // Beside the middle of its side the island has the four rings of light, next to each other, up to the top of the notch.
                    int row = form == IslandForm.Notch ? pad : pad + grid.Rows / 2;
                    rings &= Enumerable.Range(1, 4).All(ring => before[(pad - ring) * all + row] == ring) && before[pad * all + row] >= PixelNoticeGrid.Island;
                }
        check("Pixel notice: ripples lift the outline by two cells at most, the indicator's by one, at every scale and width", lifted);
        check("Pixel notice: the upper and the lower edge move alike, and the notch's top stays flat against the screen", alike && flat);
        check("Pixel notice: the outline is the island's own again when the ripples have settled", rest);
        check("Pixel notice: the rows fill the island's height without gaps", level);
        check("Pixel notice: the light has its four rings beside the island, up to the screen's edge on the notch", rings);

        var fits = Grid(IslandForm.Capsule, 199, 1);
        int columns = fits.Columns;
        fits.Fit(207);
        check("Pixel notice: a block more of width is two cells more at each end", fits.Columns == columns + 2 && fits.Middle == 3);

        bool square = true;
        foreach (var dpi in new[] { 1, 1.25, 1.5, 1.75, 2 })
            foreach (var pixel in new[] { 1, 2, 3, 4 })
                foreach (var height in new[] { 24, 32, 40, 64 })
                {
                    // Its sides run down to the lower corners, which begin 12 above its foot (rounded to blocks of 4 or so).
                    var steps = Notch(260, height, dpi, pixel);
                    double left = steps.Min(p => p.X);
                    square &= left == steps.Where(p => p.Y == 0).Min(p => p.X) && steps.Where(p => p.X == left).Max(p => p.Y) >= height - 16 && Math.Abs(left - 16) <= 4
                        && steps.All(p => steps.Any(q => Math.Abs(260 - p.X - q.X) < 1e-6 && Math.Abs(p.Y - q.Y) < 1e-6));
                }
        check("Pixel notice: the notch's top meets the screen's edge square at every scale, height and pixel size, without a corner beside it, and its halves are alike", square);

        // 8 DIP at 175 %: 14 pixels in cells of 4, with a step 4 pixels from the top and from the foot.
        var thick = new PixelNoticeGrid(IslandForm.Line, [(4, 0), (94, 0), (94, 4), (98, 4), (98, 10), (94, 10), (94, 14), (4, 14), (4, 10), (0, 10), (0, 4), (4, 4)], 98, 14, 4);
        check("Pixel notice: a thick indicator's rows lie on its own steps",
            thick.RowAt.Slice(PixelNoticeGrid.Pad, thick.Rows + 1).ToArray() is var at && at.Contains(4) && at.Contains(10) && at[0] == 0 && at[^1] == 14);
    }

    private static PixelNoticeGrid Grid(IslandForm form, int width, double dpi)
    {
        int cell = (int)Math.Round(PixelStairs.Step(2, dpi) * dpi), w = (int)Math.Round(width * dpi), h = (int)Math.Round((form == IslandForm.Line ? 4 : 32) * dpi);
        var outline = form switch
        {
            IslandForm.Line => [(0, 0), (w, 0), (w, h), (0, h)],
            IslandForm.Notch => Notch(w / dpi, h / dpi, dpi),
            _ => PixelStairs.Build(PixelBlocksTests.RoundedEdges(w / dpi, h / dpi, 16, 16), 0, 0, w / dpi, h / dpi, 16, PixelStairs.Step(2, dpi))
        };
        if (form != IslandForm.Line) outline = [.. outline.Select(p => (p.X * dpi, p.Y * dpi))];
        return new PixelNoticeGrid(form, outline, w, h, cell);
    }

    // The notch as IslandBorder outlines it: shoulders of 16 that flare to the screen's edge, over lower corners of 12.
    private static IReadOnlyList<(double X, double Y)> Notch(double w, double h, double dpi, double pixel = 2)
    {
        var half = new List<(double X, double Y)>();
        void Curve((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
        {
            for (int i = 0; i <= 64; i++)
            {
                double t = i / 64.0, u = 1 - t;
                half.Add((u * u * u * a.X + 3 * u * u * t * b.X + 3 * u * t * t * c.X + t * t * t * d.X, u * u * u * a.Y + 3 * u * u * t * b.Y + 3 * u * t * t * c.Y + t * t * t * d.Y));
            }
        }
        Curve((0, 0), (16 * .28, 0), (16 * .64, 0), (16 * .82, 7 * .18));
        Curve((16 * .82, 7 * .18), (16, 7 * .36), (16, 7 * .72), (16, 7));
        for (int i = 0; i <= 32; i++) half.Add((28 - 12 * Math.Cos(Math.PI * i / 64), h - 12 + 12 * Math.Sin(Math.PI * i / 64)));
        var points = half.Concat(half.AsEnumerable().Reverse().Select(p => (X: w - p.X, p.Y))).ToList();
        return PixelStairs.Build([.. points.Select((p, i) => (p, points[(i + 1) % points.Count]))], 0, 0, w, h, 16, PixelStairs.Step(pixel, dpi), shoulder: 16);
    }
}
