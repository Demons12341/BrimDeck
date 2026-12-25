namespace BrimDeck.Core;

// How far the collapsed surface may be shifted from its place, in whole device pixels, in the frame of the edge it hangs from
// (EdgeFrame): Before and After along the edge (towards the frame's x = 0 and away from it), Toward and Away from the edge.
public readonly record struct ShiftRange(int Before, int After, int Toward, int Away)
{
    public int Columns => Before + After + 1;
    public int Rows => Toward + Away + 1;
    public int Places => Columns * Rows;
    public (int X, int Y) Clamp((int X, int Y) place) => (Math.Clamp(place.X, -Before, After), Math.Clamp(place.Y, -Toward, Away));
}

// The pixel shift for OLED screens (DeckSettings.PixelShift): the collapsed surface moves by one device pixel every StepEvery
// through every place its range holds, so that no pixel stays lit under the same stroke of text. The saved place never changes,
// and the shape is laid out as without it: what is drawn only moves (MainWindow.PixelShift.cs).
public static class PixelShift
{
    public static readonly TimeSpan StepEvery = TimeSpan.FromMinutes(2);
    // How far the surface moves either way at most, in DIPs: text strokes grow with the display's scale, so the reach does too.
    public const double Reach = 2;

    // surface, along and depth: the surface and the size of the frame it lies in, in DIPs (EdgeFrame.Monitor).
    // - Along the edge every style moves by Reach, as far as the screen leaves room.
    // - Away from the edge the notch never moves, as it would part from the edge. The capsule and the line move only while they
    //   stand off the edges, and never past them; one that touches an edge keeps to it.
    // - The line is lit over its whole thickness, so it moves away from the edge by that thickness: with less, its middle rows
    //   would stay lit nearly all the time.
    // overhang and past: how far the line's unread dot reaches beyond it towards the edge and past its end, which stays on the screen too.
    public static ShiftRange Range(CompactStyle style, DipRect surface, double along, double depth, double pixelsPerDip, double overhang = 0, double past = 0)
    {
        double scale = double.IsFinite(pixelsPerDip) && pixelsPerDip > 0 ? pixelsPerDip : 1;
        int reach = Math.Max(1, Room(Reach, scale));
        int before = Math.Min(reach, Room(surface.X, scale)), after = Math.Min(reach, Room(along - surface.Right - past, scale));
        if (style == CompactStyle.Notch) return new(before, after, 0, 0);
        int near = Room(surface.Y, scale), far = Room(depth - surface.Bottom, scale);
        if (near == 0 || far == 0) return new(before, after, 0, 0);
        int across = style == CompactStyle.Line ? Math.Max(reach, Pixels(surface.Height * scale)) : reach;
        return new(before, after, Math.Min(across, Room(surface.Y - overhang, scale)), Math.Min(across, far));
    }

    // Where the shifted surface senses the pointer, in the coordinates it is drawn in, which moved by (shiftX, shiftY) with it:
    // zone is the area without the shift (CollapsedHover.Zone). A bridge still starts at the edge it reached, and a surface at the
    // end of the edge still answers there, so that the pointer pushed against the screen's edge or into its corner finds it.
    public static DipRect HoverZone(DipRect zone, DipRect surface, double along, double shiftX, double shiftY)
    {
        double top = zone.Y < surface.Y ? zone.Y - shiftY : zone.Y;
        double left = surface.X < .5 ? Math.Min(zone.X, zone.X - shiftX) : zone.X;
        double right = surface.Right > along - .5 ? Math.Max(zone.Right, zone.Right - shiftX) : zone.Right;
        return new(left, top, right - left, zone.Bottom - top);
    }

    // The place for a moment: along one row, back along the next, and at the last place the same way back. It follows the clock,
    // so a restart goes on from there instead of beginning at the same place each time.
    public static (int X, int Y) At(ShiftRange range, DateTimeOffset now)
    {
        int places = range.Places;
        if (places <= 1) return (0, 0);
        long turn = 2L * places - 2, step = now.UtcTicks / StepEvery.Ticks % turn;
        int index = (int)(step < places ? step : turn - step);
        int row = index / range.Columns, column = index % range.Columns;
        if (row % 2 == 1) column = range.Columns - 1 - column;
        return (column - range.Before, row - range.Toward);
    }

    // The time left until the next step.
    public static TimeSpan NextIn(DateTimeOffset now) => TimeSpan.FromTicks(StepEvery.Ticks - now.UtcTicks % StepEvery.Ticks);

    // Whole pixels of free room; a hair of rounding below a whole pixel still counts as one.
    private static int Room(double dip, double scale) => double.IsFinite(dip) ? (int)Math.Clamp(Math.Floor(dip * scale + 1e-6), 0, 100_000) : 0;
    private static int Pixels(double pixels) => double.IsFinite(pixels) ? (int)Math.Clamp(Math.Round(pixels, MidpointRounding.AwayFromZero), 0, 100_000) : 0;
}
