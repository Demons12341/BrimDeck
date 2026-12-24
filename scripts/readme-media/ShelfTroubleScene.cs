using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The clipboard page and its settings while the saved list does not show (ShelfService.Trouble). For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task ShelfTroubleScene()
    {
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        var kind = Type.GetType("BrimDeck.ShelfTrouble, BrimDeck")!;
        string tail = _english ? "-en" : "";
        _settings.Animations = false;
        foreach (string trouble in new[] { "InUse", "FolderMissing", "SetAside" })
        {
            bool aside = trouble == "SetAside";
            Program.SetProperty(_shelf, "Data", new ShelfData { Clips = aside ? [] : [.. data.Clips.Take(2)], SetAside = aside ? "shelf.unreadable-20261223-150400.dat" : null });
            Program.SetField(_shelf, "_blocked", Enum.Parse(kind, aside ? "None" : trouble));
            Program.SetField(_shelf, "_blockedShown", !aside);
            SelectPage(DeckPage.Clipboard);
            _deck.SetExpanded(true, true);
            foreach (var (width, height, arrangement) in new[] { (440d, 140d, ShelfArrangement.Split), (440, 220, ShelfArrangement.Stacked), (620, 220, ShelfArrangement.Split) })
            {
                _settings.ClipboardWidth = width; _settings.ClipboardHeight = height; _settings.ShelfArrangement = arrangement; Refresh();
                Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
                await Save($"shelf-trouble-{trouble}-{width}x{height}{tail}", 1.5);
            }
            await SettingsPage($"shelf-trouble-{trouble}-settings{tail}", 13, 300);
        }
    }
}
