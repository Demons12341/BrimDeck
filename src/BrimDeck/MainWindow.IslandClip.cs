using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// Wires MainWindow's visual tree to IslandClip so the open island drops its StreamGeometry layout clip
// whenever every visible child is proven to lie inside the outline.
public partial class MainWindow
{
    private DispatcherTimer? _clipRecheck;
    // The island was arranged in the layout pass now ending and so worked out its clip already (GetLayoutClip): the pass's
    // LayoutUpdated need not walk the page again. While the island opens, closes or resizes that is every frame.
    private bool _clipFresh;

    private void InitializeIslandClip()
    {
        Island.RectClipMode = island => { _clipFresh = true; return EvaluateOpenClip(island); };
        _handover.MotionEnded = () =>
        {
            _clipRecheck?.Stop();
            RefreshIslandClip();
        };
        LayoutUpdated += OnIslandClipLayoutUpdated;
        Closed += (_, _) =>
        {
            LayoutUpdated -= OnIslandClipLayoutUpdated;
            _clipRecheck?.Stop();
        };
    }

    // Re-checks the island's clip whenever interior layout changes without resizing Island itself
    // (e.g. a notice glow appearing, a sub-page handover filling LeavingContent, or a shelf toast showing).
    // Fires before WPF renders the frame and only invalidates arrange when the required clip actually changes.
    private void OnIslandClipLayoutUpdated(object? sender, EventArgs e)
    {
        if (_clipFresh) { _clipFresh = false; return; }
        if (Island.SettledClip || IslandBorder.AlwaysOutlineClip || !IsVisible) return;
        var wanted = EvaluateOpenClip(Island);
        if (wanted != Island.ActiveClipSpec) Island.InvalidateArrange();
    }

    private void RefreshIslandClip() => Island.InvalidateArrange();

    // Schedules a follow-up arrange after an animated handover that does not itself resize Island.
    private void ScheduleClipRecheck(int delayMs = 260)
    {
        if (_clipRecheck is null)
        {
            _clipRecheck = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _clipRecheck.Tick += (_, _) =>
            {
                _clipRecheck.Stop();
                Island.InvalidateArrange();
            };
        }
        if (!_clipRecheck.IsEnabled)
        {
            _clipRecheck.Interval = TimeSpan.FromMilliseconds(Math.Max(16, delayMs));
            _clipRecheck.Start();
        }
    }

    internal IslandBorder.ClipSpec EvaluateOpenClip(IslandBorder island)
    {
        if (_booting || _bootDot || _bootWaiting || _poweringOff || _morphingShape) return IslandBorder.ClipSpec.Outline;
        var parts = new IslandClip.Parts(
            IslandContent,
            ContentLayer,
            MusicIndicator,
            Compact,
            _hoverFrames,
            ExpandedContent,
            Toolbar,
            ToolbarActions,
            ShelfToolbar,
            NoticeToolbar,
            ContentCanvas,
            PageHost,
            LeavingContent,
            GestureLayer,
            WeatherContent,
            NoticesContent,
            ShelfContent,
            WeatherHasClassicGlow: _weatherView is not null && Settings.Weather.Style != WeatherViewStyle.DotMatrix && !Look.HighContrast,
            NoticesHasGlow: _focusGlow is not null,
            ShelfStackedOutset: _shelfLayout is { Stacked: true } sl ? sl.StripOutset : 0,
            HasCompactFade: _compactFadeImage is { Visibility: System.Windows.Visibility.Visible, Opacity: > 0 },
            HasFxMarks: _fx is { HasActiveMarks: true });
        var spec = IslandClip.Evaluate(island, parts, out bool hasAnimated);
        // Page arrivals refresh the clip themselves when their clocks are removed.
        if (hasAnimated && PageHost.Arriving is null) ScheduleClipRecheck();
        return spec;
    }
}
