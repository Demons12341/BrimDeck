using System.Windows.Threading;
using BrimDeck.Core;
using BrimDeck.Native;

namespace BrimDeck;

// The time of the pixel shift (DeckSettings.PixelShift, MainWindow.PixelShift.cs): one timer for every panel, which runs only while
// the setting is on and the screen can be seen.
public partial class App
{
    private DispatcherTimer? _pixelShift;
    // How soon a panel that could not move when its step was due (the pointer near it, a notice on it) is asked again.
    private static readonly TimeSpan PixelShiftRetry = TimeSpan.FromSeconds(15);

    // Called at start, with new settings, and when the display or the session's lock changes.
    private void SchedulePixelShift()
    {
        if (Exiting) return;
        if (Settings.PixelShift && !DisplayPower.Unseen) { FollowPixelShift(); return; }
        _pixelShift?.Stop();
        // Switched off, every panel goes back to its place at once.
        if (!Settings.PixelShift) foreach (var deck in Decks.ToList()) deck.FollowPixelShift();
    }

    // A panel has closed: it takes up its shift again soon rather than at the next step.
    internal void PixelShiftSoon()
    {
        if (_pixelShift is { IsEnabled: true } timer && timer.Interval > PixelShiftRetry) timer.Interval = PixelShiftRetry;
    }

    private void FollowPixelShift()
    {
        if (Exiting) { _pixelShift?.Stop(); return; }
        bool waits = false;
        foreach (var deck in Decks.ToList()) waits |= deck.FollowPixelShift();
        if (_pixelShift is null)
        {
            _pixelShift = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _pixelShift.Tick += (_, _) => FollowPixelShift();
        }
        // A little past the step, so that a timer that runs a moment early does not find the last place still due.
        var next = PixelShift.NextIn(DateTimeOffset.UtcNow) + TimeSpan.FromMilliseconds(50);
        _pixelShift.Interval = waits && next > PixelShiftRetry ? PixelShiftRetry : next;
        _pixelShift.Start();
    }
}
