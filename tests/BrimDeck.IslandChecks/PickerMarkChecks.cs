using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

// dotnet run -c Release --project tests/BrimDeck.IslandChecks -- picker
// The group strip shares a fractional width among its buttons. Test the actual retained
// drawing against the background, including paths whose ink is off the 24-unit grid centre.
internal static class PickerMarkChecks
{
    public static int Run()
    {
        CheckFavoriteRows();
        int count = 0;
        double worst = 0, clock = 0;
        foreach (double pixels in new[] { 1, 1.25, 1.5, 1.75, 2 })
        foreach (var page in new[] { PickerPage.Emoji, PickerPage.Symbols })
        {
            IEnumerable<string> ids = page == PickerPage.Emoji
                ? PickerCatalog.EmojiGroups.Select(g => g.Id).Append(PickerCatalog.KaomojiGroup)
                : PickerCatalog.SymbolGroups.Select(g => g.Id);
            foreach (string id in ids.Prepend(PickerSheet.RecentId).Prepend(PickerSheet.FavoritesId))
            foreach (var (width, height) in new[] { (24d, 24d), (196.0 / 7, 26d), (299.0 / 11, 28d) })
            {
                var mark = MainWindow.PickerNavMark(page, id, PanelTheme.Main.ColorOf("textPrimary"), pixels);
                var button = new Border { Child = mark, Background = UI.Brush(PanelTheme.Main.FillSelected), UseLayoutRounding = false };
                var size = new Size(width, height);
                button.Measure(size);
                button.Arrange(new Rect(size));
                button.UpdateLayout();
                var ink = mark.TransformToAncestor(button).TransformBounds(VisualTreeHelper.GetContentBounds(mark));
                var box = VisualTreeHelper.GetContentBounds(button);
                double offset = Math.Max(Math.Abs(ink.Left + ink.Right - box.Left - box.Right),
                    Math.Abs(ink.Top + ink.Bottom - box.Top - box.Bottom)) * pixels / 2;
                if (ink.IsEmpty || box.IsEmpty || !box.Contains(ink) || !(offset <= .01))
                {
                    Console.Error.WriteLine($"FAIL: {page} {id} at {pixels}x: ink {ink}, button {box}, offset {offset} px");
                    return 1;
                }
                if (id == PickerSheet.RecentId) clock = Math.Max(clock, ClockOffset(button, pixels));
                count++;
                worst = Math.Max(worst, offset);
            }
        }
        if (clock > .5)
        {
            Console.Error.WriteLine($"FAIL: the recent clock is off by {clock} px after rasterization");
            return 1;
        }
        Console.WriteLine($"PASS: {count} picker marks, maximum centre offset {worst:0.####} px, clock after rasterization {clock:0.####} px");
        return 0;
    }

    private static void CheckFavoriteRows()
    {
        var emoji = PickerCatalog.Find(PickerPage.Emoji, "😂")!;
        var face = PickerCatalog.Kaomoji[0];
        var palette = new PickerSheet.Palette(Colors.White, Colors.Gray, Colors.Gray, Colors.Black, Colors.Gray, Colors.Gray, 6, UI.PanelFont);
        foreach (double head in new[] { 0d, 20d })
        {
            var sheet = new PickerSheet(new(32, 22, 16, head, 13), palette, [new("all", "All", [emoji])],
                [], [emoji, face], null, () => 1);
            void Measure() => sheet.Measure(new Size(40, double.PositiveInfinity));
            Measure();
            if (sheet.Anchors[0].Id != PickerSheet.RecentId) throw new Exception("Empty favorites took a row");
            sheet.SetFavorites([face, emoji]);
            Measure();
            if (!sheet.Anchors.Select(a => a.Id).SequenceEqual([PickerSheet.FavoritesId, PickerSheet.RecentId, "all"])
                || sheet.Cells[0].Box.IsEmpty || sheet.Cells[1].Box.Top < sheet.Cells[0].Box.Bottom
                || !sheet.Cells[2].Recent || sheet.Cells[2].Box.Top < sheet.Cells[1].Box.Bottom || !sheet.Cells[3].Box.IsEmpty)
                throw new Exception("Favorites must wrap and recents must stay on one row");
            sheet.SetRecent([]);
            Measure();
            if (sheet.Cells.Count != 3 || sheet.Cells[0].Item != face) throw new Exception("Clearing recents changed favorites");
            sheet.SetFavorites([]);
            Measure();
            if (sheet.Anchors.Single() != ("all", 0d)) throw new Exception("Removing the last favorite left a gap");
        }
    }

    // The outer edge of the clock is circular. Half coverage separates the ring from the
    // translucent selected background, with at most half a pixel of raster rounding.
    private static double ClockOffset(Border button, double scale)
    {
        const int side = 64;
        var bitmap = new RenderTargetBitmap(side, side, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(button);
        var data = new byte[side * side * 4];
        bitmap.CopyPixels(data, side * 4, 0);
        var ring = Rect.Empty;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
                if (data[(y * side + x) * 4 + 3] >= 128) ring.Union(new Rect(x, y, 1, 1));
        if (ring.IsEmpty) return double.PositiveInfinity;
        return Math.Max(Math.Abs(ring.Left + ring.Right - button.ActualWidth * scale),
            Math.Abs(ring.Top + ring.Bottom - button.ActualHeight * scale)) / 2;
    }
}
