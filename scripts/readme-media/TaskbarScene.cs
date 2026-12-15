using System.Windows;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The README's picture of the capsule in the taskbar, as the 1.3.0 video showed it: the system readings and the devices' rings,
// the light theme with a see-through background, at the left end of the taskbar between the screen's edge and the Start button.
// compose.py draws the wallpaper and a Windows 11 taskbar with centred icons around it (taskbar_still).
internal sealed partial class Renderer
{
    // The capsule's middle on the screen, from its left edge, in DIPs; compose.py's TASKBAR_SPOT is the same.
    private const double TaskbarSpot = 240;
    // The background's transparency in the picture (the setting goes up to 90 %).
    private const int TaskbarClear = 70;

    private async Task TaskbarCapsule()
    {
        const double scale = ReadmeScale;
        Program.SetProperty(app, "Exiting", true);
        _settings.Animations = false;
        var saved = (_settings.Style, _settings.CapsuleMonitor, _settings.CapsuleDevices, _settings.DeviceFigures, _settings.CapsuleSummary, _settings.CapsuleMusic,
            _settings.CapsuleEqualizer, _settings.CapsuleTransfer, _settings.CapsuleClock, _settings.CapsuleOffsetX, _settings.CapsuleTop, _settings.PanelTheme, _settings.CompactSurfaceTransparency);
        var theme = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!;
        var use = theme.GetMethod("Use", Program.Any)!;
        var snapshot = MonitorSample();
        void Feed() => Program.Call(_deck, "MonitorUpdated", [typeof(MonitorSnapshot)], snapshot);

        SelectPage(DeckPage.Usage);
        _deck.SetExpanded(false, true);
        _settings.Style = CompactStyle.Capsule; _settings.CapsuleMonitor = true; _settings.CapsuleDevices = true; _settings.DeviceFigures = false;
        _settings.CapsuleSummary = false; _settings.CapsuleMusic = false; _settings.CapsuleEqualizer = false; _settings.CapsuleTransfer = false;
        // The taskbar beside it shows the time.
        _settings.CapsuleClock = false;
        _settings.PanelTheme = PanelThemes.Light; use.Invoke(null, [_settings, false, false]);
        _settings.CompactSurfaceTransparency = TaskbarClear;
        Refresh(); await Settle(); Feed(); await Settle();
        // Placed in the taskbar as a drag there leaves it: 5 DIP above the screen's bottom edge (CollapsedMove.Capsule), so the
        // panel draws it as it does in the taskbar.
        var island = (FrameworkElement)_deck.FindName("Island")!;
        var area = SystemParameters.WorkArea;
        var (offsetX, top) = CollapsedMove.CapsulePlace(TaskbarSpot - island.ActualWidth / 2, SystemParameters.PrimaryScreenHeight - CollapsedMove.Gap - island.ActualHeight,
            island.ActualWidth, new DipRect(area.X, area.Y, area.Width, area.Height));
        _settings.CapsuleOffsetX = offsetX; _settings.CapsuleTop = top;
        Refresh(); await Settle(); Feed(); await Settle(); await Task.Delay(400); Feed(); await Settle();
        await Save("compact-taskbar", scale);

        (_settings.Style, _settings.CapsuleMonitor, _settings.CapsuleDevices, _settings.DeviceFigures, _settings.CapsuleSummary, _settings.CapsuleMusic,
            _settings.CapsuleEqualizer, _settings.CapsuleTransfer, _settings.CapsuleClock, _settings.CapsuleOffsetX, _settings.CapsuleTop, _settings.PanelTheme, _settings.CompactSurfaceTransparency) = saved;
        use.Invoke(null, [_settings, false, false]);
        Refresh();
        Program.SetProperty(app, "Exiting", false);
        _settings.Animations = true;
        await Settle();
    }
}
