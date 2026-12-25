using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The clipboard page's search box (HeaderSearch), for checking: at rest, partly open, open and with words, with the button that
// receives files beside the magnifier and without it, at the narrowest panel too; and its moves, checked as they run: it opens
// from the magnifier, closes back into it, turns round on the way, and is gone as the panel closes. Nothing takes the keyboard:
// the search is opened as OpenSearchBox does, less its typing.
internal sealed partial class Renderer
{
    private async Task HeaderSearchScene()
    {
        SelectPage(DeckPage.Clipboard);
        var sync = Program.GetProperty(app, "ClipboardSync")!;
        var wetype = (BrimDeck.Core.ClipboardSync.WeTypeIdentity)Program.GetProperty(Program.GetProperty(sync, "Accounts")!, "WeType")!;
        void Pair(bool on) { wetype.Paired = on; Toolbar(); }
        void Toolbar() => Program.Call(_deck, "RenderShelfToolbar", [typeof(double)], ((FrameworkElement)Program.Field(_deck, "ContentCanvas")!).Width);
        Grid Box() => (Grid)Program.Call(_deck, "ShelfSearchHost", [])!;
        FrameworkElement? Receive() => (FrameworkElement?)Program.Field(_deck, "_shelfReceive");
        var glass = (Button)Program.Field(_deck, "ShelfSearchButton")!;
        void Text(string words) => ((TextBox)Program.GetProperty(Box(), "Box")!).Text = words;
        void Open()
        {
            Program.SetField(_deck, "_shelfSearching", true); Program.SetField(_deck, "_shelfQuery", "");
            Text(""); Program.Call(Box(), "Open", []); Toolbar();
        }
        void Close() => Program.Call(_deck, "CloseSearch", []);
        double Shown() => Receive() is not { } receive ? -1 : ClipOf(receive) ?? receive.ActualWidth;
        void Check(string what, bool good) => Console.WriteLine((good ? "ok   " : "FAIL ") + what);

        foreach (double width in new[] { 664.0, 440 })
        {
            _settings.ClipboardWidth = width; _settings.ClipboardHeight = 330; _settings.Animations = false; Refresh();
            _deck.SetExpanded(true, true);
            byte[]? covered = null;
            foreach (bool paired in new[] { true, false })
            {
                string name = $"header-search-{width}-{(paired ? "receive" : "plain")}";
                Pair(paired);
                await Settle(); await Save(name + "-rest", 2);
                Open();
                await Settle();
                double full = Box().Width;
                Box().Width = 46; await Save(name + "-part", 2);
                Box().Width = full; await Save(name + "-open", 2);
                // Under the open box nothing of the button shows: the picture is the one without it.
                var picture = Capture(2);
                var pixels = new byte[picture.PixelWidth * 4 * 100];
                picture.CopyPixels(new Int32Rect(0, 0, picture.PixelWidth, 100), pixels, picture.PixelWidth * 4, 0);
                if (paired) covered = pixels; else Check($"header-search-{width} the open box hides the button", covered!.AsSpan().SequenceEqual(pixels));
                Text("BrimDeck"); await Task.Delay(250); await Save(name + "-words", 2);
                Close(); await Settle();
                Check(name + " closed: magnifier back, button whole", glass.IsVisible && !Box().IsVisible && (!paired || ClipOf(Receive()!) is null));
            }
        }

        _settings.ClipboardWidth = 664; _settings.Animations = true; Refresh(); Pair(true);
        await Settle();
        async Task<List<(double Box, double Button)>> Watch(int milliseconds)
        {
            var seen = new List<(double, double)>();
            EventHandler frame = (_, _) => seen.Add((Math.Round(Box().ActualWidth, 1), Math.Round(Shown(), 1)));
            CompositionTarget.Rendering += frame;
            await Task.Delay(milliseconds);
            CompositionTarget.Rendering -= frame;
            return seen;
        }
        bool Way(List<(double Box, double Button)> seen, int sign) => seen.Zip(seen.Skip(1)).All(pair => (pair.Second.Box - pair.First.Box) * sign >= 0);
        Open();
        var opening = await Watch(400);
        Console.WriteLine("opening " + string.Join(" ", opening.Distinct()));
        Check("opens step by step, over the button", Way(opening, 1) && opening.Distinct().Count() > 4 && opening[^1] is (240, 0));
        Close();
        Check("closing keeps the magnifier away", !glass.IsVisible && Box().IsVisible);
        var closing = await Watch(400);
        Console.WriteLine("closing " + string.Join(" ", closing.Distinct()));
        Check("closes step by step, magnifier back", closing.Distinct().Count() > 4 && glass.IsVisible && !Box().IsVisible && Shown() == Receive()!.ActualWidth);
        Open(); await Watch(400); Close(); await Task.Delay(50);
        double before = Box().ActualWidth; Open(); var turned = await Watch(400);
        Console.WriteLine($"turned at {before:0.0}: " + string.Join(" ", turned.Distinct()));
        Check("turns round without a jump", before is > 28 and < 240 && turned[0].Box >= before - 30 && turned[^1].Box == 240 && !glass.IsVisible);
        Close(); await Task.Delay(40);
        Program.Call(_deck, "ResetShelf", []);
        Check("gone as the panel closes", !Box().IsVisible && glass.Visibility == Visibility.Visible);
        await Task.Delay(300);
        Check("and stays so", !Box().IsVisible && glass.Visibility == Visibility.Visible);
        Open(); await Watch(300); Close(); SelectPage(DeckPage.Usage); await Task.Delay(300);
        Check("a page left on the way shows nothing of it", !((FrameworkElement)Program.Field(_deck, "ShelfToolbar")!).IsVisible && !glass.IsVisible);
        SelectPage(DeckPage.Clipboard); await Settle();
        Check("back on the page: the magnifier", glass.IsVisible && !Box().IsVisible);

        Pair(false);
        _deck.SetExpanded(false, true);
        SelectPage(DeckPage.Usage);
    }

    // The width an element is cut to (PixelClip), or null while it is whole.
    private static double? ClipOf(FrameworkElement element) =>
        ((RectangleGeometry?)Type.GetType("BrimDeck.PixelClip, BrimDeck")!.GetMethod("GetWindow", Program.Any)!.Invoke(null, [element]))?.Rect.Width;
}
