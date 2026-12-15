using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The empty music page with the players found on this PC, at rest and with the first tile hovered (its HoverLayer lit as
// Feedback lights it), and the players' section of Settings › Players, in both themes. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task MusicLaunchersScene()
    {
        _settings.Animations = false;
        var kinds = Enum.GetValues(Type.GetType("BrimDeck.MusicPlayerKind, BrimDeck")!);
        var targetType = Type.GetType("BrimDeck.MusicPlayerTarget, BrimDeck")!;
        var list = (System.Collections.IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(targetType))!;
        foreach (var kind in kinds) list.Add(Activator.CreateInstance(targetType, kind, @"C:\Program Files\Player\player.exe", null)!);
        Program.SetField(_deck, "_musicLaunchers", list);
        Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], null!, new List<MediaTrack>(), null!, false);
        SelectPage(DeckPage.Music);
        _deck.SetExpanded(true, true);
        string original = _settings.PanelTheme;
        var use = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", Program.Any)!;
        foreach (var theme in new[] { "dark", "light" })
        {
            Program.SetField(_deck, "_musicRenderKey", "");
            Refresh(); await Settle(); await Settle();
            await Save($"music-launchers-{theme}", 2);
            var tile = Descendants(_deck).OfType<Button>().FirstOrDefault(b => b.Style == (Style)_deck.FindResource("MusicLauncherTile"));
            if (tile?.Template?.FindName("HoverLayer", tile) is UIElement layer) { layer.Opacity = 1; await Settle(); }
            await Save($"music-launchers-{theme}-hover", 2);
            if (theme == "dark") { _settings.PanelTheme = PanelThemes.Light; use.Invoke(null, [_settings, false, false]); }
        }
        _settings.PanelTheme = original; use.Invoke(null, [_settings, false, false]); Refresh(); await Settle();
        await SettingsPage("music-players-settings", 6, height: 900, theme: SettingsTheme.Light);
        await SettingsPage("music-players-settings-dark", 6, height: 900, theme: SettingsTheme.Dark);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child)) yield return inner;
        }
    }
}
