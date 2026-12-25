using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

// The pixel shift for OLED screens (DeckSettings.PixelShift, Core.PixelShift). The whole window moves by whole device pixels and
// nothing in it is laid out or drawn again: Windows shows the layered window's picture at its new place, so text stays as sharp
// and as centred as it was. Away from its edge the line, which is only a few pixels thick and has no text, moves inside the window
// instead: the window stays at the edge, where a click on the strip around the line (HoverExtension) still reaches it.
// Collapsed.Surface stays the saved place, which the rule for overlapping windows (OccupiedArea), the settings and move mode go by.
// The pointer's area reaches the screen's edge whatever the shift (HoverZoneOnStage). The style shown decides the range, so the
// indicator a window rule shows shifts as an indicator does. App.PixelShift.cs keeps the time for every panel.
public partial class MainWindow
{
    // How far the surface stands from its place now, in device pixels, in the frame of its edge.
    private (int X, int Y) _shift;
    // The window's place without the shift, in WPF's units at the window's scale; null until it is first placed (Place).
    private (double Left, double Top, double Scale)? _unshifted;

    // The same on the screen, for the notice window, which covers the island exactly.
    internal Vector ShiftPixels => OnScreen(_shift.X, _shift.Y);
    // The part of it that the window moves by; the line's way from its edge is the stage's.
    private Vector WindowShift => OnScreen(_shift.X, ShiftsInside ? 0 : _shift.Y);
    private bool ShiftsInside => Collapsed.Style == CompactStyle.Line;
    // How far it stands away from the edge, in DIPs.
    internal double ShiftAway => _pixelsPerDip > 0 ? _shift.Y / _pixelsPerDip : 0;
    private Vector OnScreen(int x, int y) { var (dx, dy) = _frame.ToScreen((double)x, (double)y); return new(dx, dy); }

    // What the surface may move by now. The line's unread dot is wider than the line and lies past its end.
    private ShiftRange CurrentShiftRange()
    {
        double overhang = 0, past = 0;
        if (Collapsed.Style == CompactStyle.Line && _lineDot is { Visibility: Visibility.Visible } dot && double.IsFinite(Canvas.GetTop(dot)))
            (overhang, past) = (Math.Max(0, Collapsed.Surface.Y - Canvas.GetTop(dot)), Math.Max(0, LineDotReach));
        return PixelShift.Range(Collapsed.Style, Collapsed.Surface, MonitorBoundsDip.Width, MonitorBoundsDip.Height, _pixelsPerDip, overhang, past);
    }

    // The shift for now. waits: another place is due, but the surface keeps the one it has while the pointer is near it (with mouse
    // pass-through the pointer does not count, and is not followed), it is resized, the panel is still closing onto it, or a notice
    // or a track change's title shows on it. The open panel, a preview, move mode, the boot and the power-off, and a form that shows
    // only for a moment in the indicator's place stand at their own place: a panel hanging from the screen's edge must not part from it.
    private (int X, int Y) WantedShift(out bool waits)
    {
        waits = false;
        if (!Settings.PixelShift || _expanded || _preview || _poweringOff || _moveArmed || _moveOverlay is not null || NoticePeeking || IslandFromLine) return (0, 0);
        if (BootHoldsPointer) { waits = true; return (0, 0); }
        var range = CurrentShiftRange();
        var due = PixelShift.At(range, DateTimeOffset.UtcNow);
        bool held = _nearRow && !ClickThrough || Resizing || NoticeHoldsWidth || _trackInPart || Environment.TickCount64 < _collapseEnds;
        if (!held) return due;
        var kept = range.Clamp(_shift);
        waits = kept != due;
        return kept;
    }

    // Moves the surface to the place due now. Returns whether it has to be asked again soon. A hidden panel is placed as it shows
    // again (ApplySettings).
    internal bool FollowPixelShift()
    {
        if (_unshifted is null || _hiding || !IsVisible) return false;
        ShiftTo(WantedShift(out bool waits));
        return waits;
    }

    // The surface or its unread dot has just changed: a shift that no longer fits on the screen is cut down at once, and one that
    // does stays as it is until the next step.
    private void KeepShiftInRange()
    {
        if (_shift != (0, 0) && _unshifted is not null) ShiftTo(CurrentShiftRange().Clamp(_shift));
    }

    private void ShiftTo((int X, int Y) wanted)
    {
        if (wanted == _shift || _unshifted is not { } place) return;
        _shift = wanted;
        MoveToShift(place);
        _noticeWindow?.FollowPixelShift();
        // A part shown over the taskbar or another window is taken from the surface's new place.
        _taskbarMirror.Track();
    }

    private void MoveToShift((double Left, double Top, double Scale) place)
    {
        var window = WindowShift;
        Left = place.Left + window.X / place.Scale;
        Top = place.Top + window.Y / place.Scale;
        var inside = ShiftPixels - window;
        var now = Stage.RenderTransform.Value;
        var (x, y) = (inside.X / place.Scale, inside.Y / place.Scale);
        if (now.OffsetX != x || now.OffsetY != y) Stage.RenderTransform = inside == default ? Transform.Identity : new TranslateTransform(x, y);
    }
}
