using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out WindowPlace place);
    private record struct WindowPlace(int Left, int Top, int Right, int Bottom);

    // The pixel shift for OLED screens on the real panel, off screen, for each style on each edge:
    // - the island moves by the pixels due now, by the window or, for the line's way from its edge, inside it;
    // - at every shift the screen's edge still finds the surface (and takes the indicator's click), and a notice covers the island exactly;
    // - the pointer near it holds it, unless clicks pass through; a shift that no longer fits is cut down;
    // - the open panel, the boot and the setting switched off put it back.
    private async Task CheckPixelShift()
    {
        _settings.Animations = false;
        // The pictures' window takes no clicks; here the strip that takes them is looked for.
        _deck.IsHitTestVisible = true;
        double scale = PresentationSource.FromVisual(_deck)!.CompositionTarget.TransformToDevice.M11;
        void SetShift((int, int) shift) => Program.SetField(_deck, "_shift", shift);
        void MoveTo((int, int) shift) => Program.Call(_deck, "ShiftTo", [typeof((int, int))], shift);
        (int X, int Y) Shift() => ((int, int))Program.Field(_deck, "_shift")!;
        bool Follow() => (bool)Program.Call(_deck, "FollowPixelShift", [])!;
        void Expect(bool holds, string what) { if (!holds) throw new InvalidOperationException(what); }
        var island = (FrameworkElement)Program.Field(_deck, "Island")!;
        var stage = (FrameworkElement)Program.Field(_deck, "Stage")!;
        Point Corner() => island.PointToScreen(new Point(0, 0));
        // The notice window is not made: only its reading of the island's place runs here.
        var noticeType = Type.GetType("BrimDeck.IslandNotice, BrimDeck")!;
        var notice = RuntimeHelpers.GetUninitializedObject(noticeType);
        noticeType.GetField("_deck", Program.Any)!.SetValue(notice, _deck);

        foreach (var style in new[] { CompactStyle.Notch, CompactStyle.Capsule, CompactStyle.Line })
        foreach (var edge in style == CompactStyle.Capsule ? new[] { ScreenEdge.Top } : Enum.GetValues<ScreenEdge>())
        {
            string at = $"{style} {edge}";
            _settings.PixelShift = false; _settings.ClickToExpand = style == CompactStyle.Line;
            _settings.Style = style; _settings.NotchEdge = _settings.LineEdge = edge;
            _deck.ApplySettings();
            _deck.SetExpanded(false, true);
            await Settle();
            // The window is kept far off screen here, so its place without the shift is given anew.
            Program.SetField(_deck, "_unshifted", ((double, double, double)?)(-20000d, -3000d, scale));
            SetShift((1, 0));
            Follow();
            Expect(Shift() == (0, 0), $"{at}: switched off, the shift stayed at {Shift()}");
            GetWindowRect(new WindowInteropHelper(_deck).Handle, out var window);
            var home = Corner();

            var shape = (CollapsedShape)Program.GetProperty(_deck, "Collapsed")!;
            var frame = (EdgeFrame)Program.Field(_deck, "_frame")!;
            var range = PixelShift.Range(style, shape.Surface, frame.Monitor.Width, frame.Monitor.Height, scale);
            // The monitor's corner in device pixels, as if the window stood in its place on it.
            var place = frame.ToScreen(new DipRect((double)Program.Field(_deck, "_windowOffset")!, 0, (double)Program.GetProperty(_deck, "FrameWidth")!, (double)Program.GetProperty(_deck, "FrameHeight")!));
            var bounds = new Rect(window.Left - place.X * scale, window.Top - place.Y * scale, 1, 1);
            var tip = frame.ToScreen(new DipRect(shape.Surface.X + shape.Surface.Width / 2, .5 / scale, 0, 0));
            var edgePoint = new Point(bounds.Left + tip.X * scale, bounds.Top + tip.Y * scale);
            noticeType.GetField("_frame", Program.Any)!.SetValue(notice, frame);
            var surface = new Rect(shape.Surface.X, shape.Surface.Y, shape.Surface.Width, shape.Surface.Height);
            Rect Covered() => (Rect)Program.Call(notice, "OnPixels", [typeof(Rect), typeof(Rect), typeof(double)], surface, bounds, scale)!;
            var covered = Covered();

            _settings.PixelShift = true;
            Expect(range.Places > 1, $"{at}: no room to move");
            for (int y = -range.Toward; y <= range.Away; y++)
            for (int x = -range.Before; x <= range.After; x++)
            {
                MoveTo((x, y));
                _deck.UpdateLayout();
                var moved = Corner() - home;
                var (dx, dy) = frame.ToScreen((double)x, (double)y);
                Expect(Math.Abs(moved.X - dx) < .01 && Math.Abs(moved.Y - dy) < .01, $"{at}: the island moved by {moved} for a shift of {dx}, {dy}");
                GetWindowRect(new WindowInteropHelper(_deck).Handle, out var now);
                var (wx, wy) = frame.ToScreen((double)x, style == CompactStyle.Line ? 0d : y);
                Expect(now == new WindowPlace(window.Left + (int)wx, window.Top + (int)wy, window.Right + (int)wx, window.Bottom + (int)wy), $"{at}: the window moved from {window} to {now} for {wx}, {wy}");
                var sensed = (Rect)Program.Call(_deck, "CompactHoverScreenRect", [])!;
                Expect(sensed.Contains(edgePoint), $"{at}: shifted by {x}, {y}, the edge at {edgePoint} is outside {sensed}");
                if (style == CompactStyle.Line)
                    Expect(now.Left <= edgePoint.X && edgePoint.X < now.Right && now.Top <= edgePoint.Y && edgePoint.Y < now.Bottom && stage.InputHitTest(stage.PointFromScreen(edgePoint)) is not null,
                        $"{at}: shifted by {x}, {y}, a click at the edge misses the strip");
                var cover = Covered();
                Expect(Math.Abs(cover.X - covered.X) < .01 && Math.Abs(cover.Y - covered.Y) < .01 && Math.Abs(cover.Width - covered.Width) < .01, $"{at}: shifted by {x}, {y}, the notice lies at {cover} instead of {covered}");
            }
            Expect(Equals(shape, Program.GetProperty(_deck, "Collapsed")), $"{at}: the shape changed");

            // Due now, from another place, whatever the time is.
            var due = PixelShift.At(range, DateTimeOffset.UtcNow);
            (int X, int Y) other = due == (range.After, 0) ? (-range.Before, 0) : (range.After, 0);
            MoveTo(other);
            Expect(!Follow() && (Shift() == due || Shift() == PixelShift.At(range, DateTimeOffset.UtcNow)), $"{at}: shift {Shift()}, due {due}");
            MoveTo(other);
            Program.SetField(_deck, "_nearRow", true);
            Expect(Follow() && Shift() == other, $"{at}: the pointer near it did not hold the shift");
            _settings.ClickThrough = true;
            Expect(!Follow() && Shift() != other, $"{at}: with pass-through, a pointer that was near held the shift");
            _settings.ClickThrough = false;
            Program.SetField(_deck, "_nearRow", false);
            SetShift((range.After + 3, 0));
            Program.Call(_deck, "KeepShiftInRange", []);
            Expect(Shift() == (range.After, 0), $"{at}: a shift that no longer fits stayed at {Shift()}");

            Program.SetField(_deck, "_bootWaiting", true);
            Expect(Follow() && Shift() == (0, 0), $"{at}: the boot kept a shift of {Shift()}");
            Program.SetField(_deck, "_bootWaiting", false);
            MoveTo(other);
            _deck.SetExpanded(true, true);
            Expect(Shift() == (0, 0), $"{at}: the open panel kept a shift of {Shift()}");
            _deck.SetExpanded(false, true);
            await Settle();
            Console.WriteLine($"PASS {at}: {range.Places} places at {scale:P0}");
        }
        _settings.PixelShift = false;
    }
}
