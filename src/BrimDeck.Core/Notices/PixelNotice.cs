namespace BrimDeck.Core.Notices;

// A notice's motion in a pixel theme (effects.pixel): the island, its ripples and its light all lie on one grid of the theme's
// pixels, as the island at rest does (PixelStairs). A cell of that grid is known by two numbers: its ring, how many cells it lies
// outside the island's edge, and its place, how far along the outline it is from where the ripples set off. A ripple lifts the
// outline by whole cells place by place, and the light is rings of whole cells around the lifted outline, in a few steps of
// brightness. The times are those of the other themes' motion (IslandLiquid, NoticeRebound). Plain numbers, without WPF.
public static class PixelNotice
{
    // The steps of brightness the light goes through, and how far a ripple lifts the outline at most, in cells.
    public const int Levels = 4, MostLift = 2;
    // How strong the light's rings are at its brightest, from the edge outwards, and the black rings under them that make it
    // show on a light desktop. The indicator, which is thin, has wider ones.
    public static readonly double[] Light = [.55, .30, .13], Shade = [.50, .44, .30, .15];
    public static readonly double[] LineLight = [.62, .40, .22, .10], LineShade = [.40, .36, .28, .18];
    // How strongly the edge itself, and the indicator, take the light's color.
    public const double EdgeLight = .88, LineBody = .85;

    // The ripples: when each sets off and how high it is. The indicator's go with its two breaths.
    private static readonly (double Born, double Height)[] Waves = [(.02, 2.5), (.36, 1.3)], LineWaves = [(.04, 1.3), (.94, 1.3)];
    // How long a ripple travels to the middle, and how long it takes to sink there.
    private const double Travel = .74, Sink = .18;

    // The blocks that leave the indicator's ends: when, how many cells they go, and on which of its rows at the left end.
    private static readonly (double Born, int Reach, int Row)[] LineBlocks = [(.12, 5, 0), (.36, 4, 1), (1.02, 5, 1), (1.26, 4, 0)];
    private const double BlockSeconds = .5;

    public static int Level(double light) => (int)Math.Round(Math.Clamp(light, 0, 1) * Levels, MidpointRounding.AwayFromZero);

    // When the outline is at rest again.
    public static double Settled(IslandForm form) => (form == IslandForm.Line ? LineWaves : Waves)[^1].Born + Travel + Sink;

    private static double Smooth(double p) { p = Math.Clamp(p, 0, 1); return p * p * (3 - 2 * p); }

    // How many cells the outline is lifted at a place, t seconds in. span: the places from where the ripples set off to the middle.
    // The capsule's and the indicator's set off from their ends, the notch's from its lower corners: along its lower edge to the
    // middle, and up its sides (places below 0), where they are gone before the screen's edge.
    public static int Lift(IslandForm form, int span, int place, double t)
    {
        bool line = form == IslandForm.Line, notch = form == IslandForm.Notch;
        double length = line ? 1.9 : Math.Clamp(span * .12, 4.6, 20), sum = 0;
        foreach (var (born, height) in line ? LineWaves : Waves)
        {
            double a = t - born;
            if (a <= 0 || a >= Travel + Sink) continue;
            double gone = 1 - Math.Pow(1 - Math.Min(1, a / Travel), 1.45);
            double crest = notch ? span * gone : -2 + (span + 2) * gone;
            double off = Math.Abs((notch ? Math.Abs(place + .5) - .5 : place) - crest);
            double here = Math.Max(0, 1 - off / length);
            if (notch && place < 0) here *= Smooth((place + 8.5) / 4);
            sum += height * Smooth(a / .07) * (1 - Smooth((a - Travel) / Sink)) * here * 1.12;
        }
        return Math.Min(line ? 1 : MostLift, (int)Math.Round(sum, MidpointRounding.AwayFromZero));
    }

    // The blocks beside the indicator t seconds in: how many cells each lies beyond the end, and its row at the left end (at the
    // right end they are on the other row). Returns how many there are.
    public static int Blocks(double t, Span<(int Beyond, int Row)> blocks)
    {
        int count = 0;
        foreach (var (born, reach, row) in LineBlocks)
        {
            double a = (t - born) / BlockSeconds;
            if (a <= 0 || a >= 1 || count == blocks.Length) continue;
            blocks[count++] = (1 + (int)Math.Round(reach * (1 - (1 - a) * (1 - a)), MidpointRounding.AwayFromZero), row);
        }
        return count;
    }

    // ----- The rebound: the island's ends move by whole blocks -----

    // A width that differs from the island's own by whole blocks at each end. block: both ends' together.
    public static double Snap(double rest, double width, double block)
        => block > 0 ? rest + Math.Round((width - rest) / block, MidpointRounding.AwayFromZero) * block : width;

    // The narrowest such width with room for needed, within most. The island's own when none of them lies between least and most.
    public static double Fit(double rest, double needed, double least, double most, double block)
    {
        if (!(block > 0)) return needed;
        double blocks = Math.Ceiling((needed - rest) / block - 1e-6);
        if (rest + blocks * block > most + 1e-6) blocks = Math.Floor((most - rest) / block + 1e-6);
        double width = rest + blocks * block;
        return width < least - 1e-6 ? rest : width;
    }

    // How many blocks each end stands out t seconds into a staying notice's shake: two, then one, in time with the spring of
    // the other themes (NoticeRebound.PulseAt), whose swings inwards are left out.
    public static int Shake(double t)
    {
        const double half = .128;
        if (t <= 0 || t >= 3 * half) return 0;
        int swing = (int)(t / half);
        return swing == 1 ? 0 : (int)Math.Round((swing == 0 ? 2 : 1) * Math.Sin(Math.PI * (t / half - swing)), MidpointRounding.AwayFromZero);
    }
}

// The grid over one island shape, in device pixels. The two halves mirror each other, so only the left one is kept, and of that
// only the end: from its last column on, every column is the same but for its place, however long the island is. Columns count
// inward from the island's side (negative ones lie outside it), rows from its top; the row and the column in the middle take the
// pixels that make no whole cell.
public sealed class PixelNoticeGrid
{
    // The cells kept around the island: the most a ripple lifts the outline, and the light's rings around that.
    public const int Pad = PixelNotice.MostLift + 4;
    // What a cell shows (Fill): nothing, 1 to 4 a ring of the light, or the island, with the sides that lie on its outline.
    public const byte Island = 16, Top = 1, Outer = 2, Bottom = 4, Inner = 8;
    private const byte Far = 99;

    private readonly int _kept, _all;
    private readonly byte[] _ring;
    private readonly float[] _along;
    private readonly int[] _rowAt;
    private sbyte[] _lift = [];
    private byte[] _cells = [];
    private sbyte[] _rings = [];

    public IslandForm Form { get; }
    public int Cell { get; }
    // The rows of the island, and the pixel each row starts at (from the island's top; the last is where the last row ends), with
    // Pad rows above and below.
    public int Rows { get; }
    public ReadOnlySpan<int> RowAt => _rowAt;
    // Where the island's body starts, from the left of its bounds: a pixel notch has no shoulders and stands inside them.
    public int Inset { get; }
    // The whole columns of each half at the width last given to Fit, the pixels left between them, and the ripples' way.
    public int Columns { get; private set; }
    public int Middle { get; private set; }
    public int Span { get; private set; }

    // outline: the stepped outline of the island at some width, in device pixels (PixelStairs.Build), as the island draws it.
    public PixelNoticeGrid(IslandForm form, IReadOnlyList<(double X, double Y)> outline, int width, int height, int cell)
    {
        Form = form; Cell = Math.Max(1, cell);
        height = Math.Max(1, height);
        Inset = outline.Count == 0 ? 0 : (int)Math.Round(outline.Min(p => p.X));
        // The indicator is a few pixels high: its rows share them, so that it has two at every scale it has room for them. A
        // thicker one's steps may lie elsewhere: then its rows share what lies between those.
        var rows = new List<int>();
        void Share(int from, int to)
        {
            int count = Math.Max(1, (int)Math.Round((double)(to - from) / Cell, MidpointRounding.AwayFromZero));
            for (int i = rows.Count == 0 ? 0 : 1; i <= count; i++) rows.Add(from + (int)Math.Round((double)(to - from) * i / count, MidpointRounding.AwayFromZero));
        }
        if (form == IslandForm.Line)
        {
            Share(0, height);
            var steps = outline.Select(p => (int)Math.Round(p.Y)).Where(y => y > 0 && y < height).Append(height).Distinct().Order().ToList();
            if (!steps.All(rows.Contains))
            {
                rows.Clear();
                int from = 0;
                foreach (int to in steps) { Share(from, to); from = to; }
            }
        }
        else
        {
            int half = height / 2 / Cell, left = height - 2 * half * Cell;
            for (int i = 0; i <= half; i++) rows.Add(i * Cell);
            for (int i = left > 0 ? 0 : 1; i <= half; i++) rows.Add(height - (half - i) * Cell);
        }
        Rows = rows.Count - 1; _all = Rows + 2 * Pad;
        _rowAt = new int[_all + 1];
        for (int i = 0; i <= _all; i++)
        {
            int row = i - Pad;
            _rowAt[i] = row < 0 ? row * Cell : row > Rows ? height + (row - Rows) * Cell : rows[row];
        }

        // The columns whose top or bottom differs from the middle's are the island's end.
        int half0 = Math.Max(1, (width - 2 * Inset) / 2 / Cell);
        var full = Column(outline, width / 2.0);
        int end = 0;
        for (int e = 0; e < half0; e++) if (Column(outline, Inset + (e + .5) * Cell) != full) end = e + 1;
        _kept = Pad + end + Pad + 1;
        _ring = new byte[_kept * _all]; _along = new float[_kept * _all];
        Array.Fill(_ring, Far);
        var body = new bool[_kept * _all];
        for (int k = Pad; k < _kept; k++)
        {
            var (top, bottom) = k - Pad >= end ? full : Column(outline, Inset + (k - Pad + .5) * Cell);
            for (int y = 0; y < Rows; y++)
            {
                double middle = (_rowAt[y + Pad] + _rowAt[y + Pad + 1]) / 2.0;
                body[k * _all + y + Pad] = middle > top && middle < bottom;
            }
        }
        bool notch = form == IslandForm.Notch;
        for (int k = Pad; k < _kept; k++)
            for (int i = Pad; i < Pad + Rows; i++)
            {
                int at = k * _all + i, e = k - Pad, y = i - Pad;
                if (!body[at]) continue;
                _ring[at] = 0;
                _along[at] = (float)(form switch
                {
                    IslandForm.Capsule => e + Math.Max(0, Math.Abs(y - (Rows - 1) / 2.0) - .5),
                    IslandForm.Notch => e - (Rows - 1 - y),
                    _ => e
                });
            }
        // Ring by ring, by turns across the cells' sides and across their corners too, so that corners stay stepped. A cell takes
        // the place of the one it grew from, of several that nearest where the ripples set off, so that no cell of a lifted corner
        // is left behind by the ones around it.
        for (byte ring = 1; ring <= Pad; ring++)
            for (int k = 0; k < _kept; k++)
                for (int i = notch ? Pad : 0; i < _all; i++)
                {
                    int at = k * _all + i;
                    if (_ring[at] != Far) continue;
                    float from = float.PositiveInfinity;
                    void Look(int dx, int dy)
                    {
                        int x = k + dx, y = i + dy;
                        if (x < 0 || x >= _kept || y < 0 || y >= _all || _ring[x * _all + y] != ring - 1) return;
                        from = Math.Min(from, _along[x * _all + y]);
                    }
                    Look(-1, 0); Look(1, 0); Look(0, -1); Look(0, 1);
                    if (ring % 2 == 0) { Look(-1, -1); Look(1, -1); Look(-1, 1); Look(1, 1); }
                    if (float.IsInfinity(from)) continue;
                    _ring[at] = ring; _along[at] = from;
                }
        Fit(width);
    }

    // The outline's top and bottom at x; the shapes meet every vertical line in one run.
    private static (double Top, double Bottom) Column(IReadOnlyList<(double X, double Y)> outline, double x)
    {
        double top = double.PositiveInfinity, bottom = double.NegativeInfinity;
        for (int i = 0; i < outline.Count; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % outline.Count]);
            if (a.X <= x == b.X <= x) continue;
            top = Math.Min(top, a.Y); bottom = Math.Max(bottom, a.Y);
        }
        return (Math.Round(top, 3), Math.Round(bottom, 3));
    }

    // The island's width (its bounds'), which only the number of its columns follows.
    public void Fit(int width)
    {
        int body = Math.Max(1, width - 2 * Inset);
        Columns = body / 2 / Cell; Middle = body - 2 * Columns * Cell;
        double cells = (double)body / Cell;
        Span = (int)Math.Floor((Form == IslandForm.Capsule ? cells / 2 + Rows / 2.0 - 1 : cells / 2) / 2);
    }

    private int Lowest => -Rows / 2 - 1;

    // How far each place is lifted t seconds into the ripples (null: at rest). False when that is as it was before.
    public bool Move(double? t)
    {
        int lowest = Lowest, count = Span + 4 + Rows - lowest;
        bool changed = _lift.Length != count;
        if (changed) _lift = new sbyte[count];
        for (int i = 0; i < count; i++)
        {
            sbyte lift = t is { } at ? (sbyte)PixelNotice.Lift(Form, Span, i + lowest, at) : (sbyte)0;
            if (_lift[i] == lift) continue;
            _lift[i] = lift; changed = true;
        }
        return changed;
    }

    // The ring of a cell around the outline as it is lifted now: 0 or less within the island.
    private int Ring(int column, int i)
    {
        int k = Math.Min(column + Pad, _kept - 1), at = k * _all + i;
        if (_ring[at] == Far) return Far;
        int place = (int)Math.Floor((_along[at] + (column + Pad - k)) / 2);
        int slot = place - Lowest;
        return _ring[at] - ((uint)slot < (uint)_lift.Length ? _lift[slot] : 0);
    }

    // What every cell of the left half shows, column by column from Pad columns outside the island to its middle (the column in
    // the middle last, when there is one), each from Pad rows above it. rings: how many rings of light it has.
    public ReadOnlySpan<byte> Fill(int rings)
    {
        int columns = Pad + Columns + (Middle > 0 ? 1 : 0), count = columns * _all;
        if (_cells.Length < count) { _cells = new byte[count]; _rings = new sbyte[count]; }
        for (int c = 0; c < columns; c++)
            for (int i = 0; i < _all; i++) _rings[c * _all + i] = (sbyte)Ring(c - Pad, i);
        int most = Columns + (Middle > 0 ? 0 : -1);
        for (int c = 0; c < columns; c++)
        {
            int e = c - Pad;
            // Past the middle the halves mirror each other.
            int inner = e < most ? e + 1 : Middle > 0 ? e - 1 : e;
            var here = _rings.AsSpan(c * _all, _all);
            var outside = c > 0 ? _rings.AsSpan((c - 1) * _all, _all) : default;
            var beside = _rings.AsSpan((inner + Pad) * _all, _all);
            for (int i = 0; i < _all; i++)
            {
                int ring = here[i];
                byte shows = 0;
                if (ring <= 0)
                {
                    shows = Island;
                    if ((i == 0 || here[i - 1] > 0) && !(Form == IslandForm.Notch && i == Pad)) shows |= Top;
                    if (i == _all - 1 || here[i + 1] > 0) shows |= Bottom;
                    if (c == 0 || outside[i] > 0) shows |= Outer;
                    if (beside[i] > 0) shows |= Inner;
                }
                else if (ring <= rings) shows = (byte)ring;
                _cells[c * _all + i] = shows;
            }
        }
        return _cells.AsSpan(0, count);
    }
}
