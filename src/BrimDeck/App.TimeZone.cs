using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// The time zone BrimDeck shows (DeckTime) changed: another one was chosen in the settings, or Windows' own did while it is followed.
public partial class App
{
    private string _zone = "";

    // At start, before anything reads the time.
    private void UseTimeZone()
    {
        UseZone(Settings);
        _zone = DeckTime.Zone.Id;
        Microsoft.Win32.SystemEvents.TimeChanged += ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged += ClockWoke;
    }

    // The zone of the settings, then what follows from the country it is in: the planner's calendar, week and festivals.
    private static void UseZone(DeckSettings settings)
    {
        DeckTime.Use(settings.TimeZone);
        AgendaLocale.Use(settings, Native.WindowsRegion.Code());
    }

    private void ReleaseTimeZone()
    {
        Microsoft.Win32.SystemEvents.TimeChanged -= ClockMoved;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= ClockWoke;
    }

    // .NET does not notice by itself that Windows' time zone changed.
    private void ClockMoved(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (Exiting) return;
        TimeZoneInfo.ClearCachedData();
        // The zone held is made anew from the data just read.
        UseZone(Settings);
        if (!TimeZoneChanged()) return;
        foreach (var deck in Decks.ToList()) deck.ApplySettings();
        _ = Deck.RefreshAutomaticallyAsync(queueIfBusy: true);
    });
    private void ClockWoke(object sender, Microsoft.Win32.PowerModeChangedEventArgs e) { if (e.Mode == Microsoft.Win32.PowerModes.Resume) ClockMoved(sender, e); }

    // Tells what keeps times of its own. The panels are the caller's to lay out again. Whether the zone is another one.
    private bool TimeZoneChanged()
    {
        if (DeckTime.Zone.Id == _zone) return false;
        _zone = DeckTime.Zone.Id;
        Agenda.ZoneChanged();
        Notices.TimeZoneChanged();
        return true;
    }
}
