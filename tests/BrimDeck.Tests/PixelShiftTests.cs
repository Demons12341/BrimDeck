using System.Text.Json;
using BrimDeck.Core;

// The pixel shift for OLED screens (PixelShift): how far each style may move at each kind of place, the path through those places,
// and the setting.
internal static class PixelShiftTests
{
    internal static void Run(Action<string, bool> check)
    {
        var monitor = new DipRect(0, 0, 1920, 1080);
        ShiftRange Of(CompactStyle style, DeckSettings settings, double pixelsPerDip = 1)
            => PixelShift.Range(style, CollapsedGeometry.Resolve(settings, style, monitor, monitor, pixelsPerDip).Surface, monitor.Width, monitor.Height, pixelsPerDip);

        check("The notch shifts only along its edge, by at most 2 DIPs in whole pixels, one way in a corner and not at all across the whole screen",
            Of(CompactStyle.Notch, new()) == new ShiftRange(2, 2, 0, 0)
            && Of(CompactStyle.Notch, new(), 1.25) == new ShiftRange(2, 2, 0, 0)
            && Of(CompactStyle.Notch, new(), 1.5) == new ShiftRange(3, 3, 0, 0)
            && Of(CompactStyle.Notch, new() { NotchOffsetX = -4000 }) == new ShiftRange(0, 2, 0, 0)
            && Of(CompactStyle.Notch, new() { NotchWidth = 8000 }).Places == 1);

        check("The line moves away from its edge by its thickness, never past the edge, and keeps to an edge it touches",
            Of(CompactStyle.Line, new()) == new ShiftRange(2, 2, 4, 4)
            && Of(CompactStyle.Line, new() { LineTop = 1 }) == new ShiftRange(2, 2, 1, 4)
            && Of(CompactStyle.Line, new() { LineTop = 0 }) == new ShiftRange(2, 2, 0, 0)
            && Of(CompactStyle.Line, new() { LineTop = 16, LineThickness = 6 }, 2) == new ShiftRange(4, 4, 12, 12));

        check("The capsule shifts every way in the open, less by an edge, and only along an edge it touches",
            Of(CompactStyle.Capsule, new() { CapsuleTop = 500 }) == new ShiftRange(2, 2, 2, 2)
            && Of(CompactStyle.Capsule, new() { CapsuleTop = 1 }) == new ShiftRange(2, 2, 1, 2)
            && Of(CompactStyle.Capsule, new() { CapsuleTop = 0 }) == new ShiftRange(2, 2, 0, 0)
            && Of(CompactStyle.Capsule, new() { CapsuleTop = 500, CapsuleOffsetX = 4000 }) == new ShiftRange(2, 0, 2, 2)
            && Of(CompactStyle.Capsule, new() { CapsuleTop = 4000, CapsuleOffsetX = 4000 }) == new ShiftRange(2, 0, 0, 0));

        var resting = CollapsedGeometry.Resolve(new(), CompactStyle.Line, monitor, monitor).Surface;
        check("An unread dot wider than the line keeps on the screen, and one already at the edge leaves the way from it open",
            PixelShift.Range(CompactStyle.Line, resting, monitor.Width, monitor.Height, 1, overhang: 2) == new ShiftRange(2, 2, 2, 4)
            && PixelShift.Range(CompactStyle.Line, resting, monitor.Width, monitor.Height, 1, overhang: 5) == new ShiftRange(2, 2, 0, 4)
            && PixelShift.Range(CompactStyle.Line, resting with { X = monitor.Width - resting.Width - 12 }, monitor.Width, monitor.Height, 1, past: 11).After == 1);

        // On the screen, the area moves with the surface but for the end at the edge or in the corner.
        DipRect Sensed(CompactStyle style, DeckSettings settings, int x, int y)
        {
            var surface = CollapsedGeometry.Resolve(settings, style, monitor, monitor).Surface;
            var zone = PixelShift.HoverZone(CollapsedHover.Zone(style, surface, 0), surface, monitor.Width, x, y);
            return zone with { X = zone.X + x, Y = zone.Y + y };
        }
        var low = new DeckSettings { CapsuleTop = 500 };
        var lowered = CollapsedGeometry.Resolve(low, CompactStyle.Capsule, monitor, monitor).Surface;
        check("A shifted surface still answers at the screen's edge and in its corner, and nowhere beyond; a lowered capsule only on itself",
            Sensed(CompactStyle.Line, new(), 0, 4) is { Y: 0, Bottom: 14 } && Sensed(CompactStyle.Line, new(), 0, -4) is { Y: 0, Bottom: 6 }
            && Sensed(CompactStyle.Capsule, new(), 0, 2) is { Y: 0, Bottom: 39 }
            && Sensed(CompactStyle.Notch, new() { NotchOffsetX = -4000 }, 2, 0) is { X: 0, Right: 240 }
            && Sensed(CompactStyle.Notch, new() { NotchOffsetX = 4000 }, -2, 0) is { X: 1680, Right: 1920 }
            && Sensed(CompactStyle.Capsule, low, 2, -2) == lowered with { X = lowered.X + 2, Y = lowered.Y - 2 });

        check("Values that are not numbers leave the surface where it is",
            PixelShift.Range(CompactStyle.Capsule, new DipRect(double.NaN, double.NaN, double.NaN, double.NaN), double.NaN, double.NaN, double.NaN).Places == 1);

        // One whole turn of the default line: 5 columns of 9 rows, there and back.
        var line = Of(CompactStyle.Line, new());
        int turn = 2 * line.Places - 2;
        var start = DateTimeOffset.UnixEpoch;
        var path = Enumerable.Range(0, turn + 1).Select(i => PixelShift.At(line, start + i * PixelShift.StepEvery)).ToList();
        check("The path reaches every place, moves by one pixel at a time and closes",
            path.Distinct().Count() == line.Places && path.All(place => line.Clamp(place) == place) && path[0] == path[turn]
            && path.Zip(path.Skip(1)).All(pair => Math.Abs(pair.First.X - pair.Second.X) + Math.Abs(pair.First.Y - pair.Second.Y) == 1));
        double lit = Enumerable.Range(0, 12).Max(row => path.Take(turn).Count(place => row >= 4 + place.Y && row < 8 + place.Y) / (double)turn);
        check("No row of the default line stays lit for half the time", lit < .5);
        check("A step lasts until the next one is due, and the last moment before it keeps the place",
            PixelShift.NextIn(start) == PixelShift.StepEvery && PixelShift.NextIn(start + TimeSpan.FromSeconds(90)) == TimeSpan.FromSeconds(30)
            && PixelShift.At(line, start + PixelShift.StepEvery - TimeSpan.FromTicks(1)) == path[0]);

        check("The pixel shift is off by default, also for older files, is saved, and is shared by every profile",
            !new DeckSettings().PixelShift && !JsonSerializer.Deserialize<DeckSettings>("""{"Style":2}""")!.PixelShift
            && JsonSerializer.Deserialize<DeckSettings>(JsonSerializer.Serialize(new DeckSettings { PixelShift = true }))!.PixelShift
            && Profiles.GlobalKeys.Contains(nameof(DeckSettings.PixelShift)));
    }
}
