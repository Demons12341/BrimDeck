using System.Collections;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// A change of the clipboard or the file transfer while the page shows (MainWindow.ShelfUpdate.cs), in each way of showing the
// entries: the rows it does not concern stay the same controls, the list keeps its place, and the page looks as it does when
// built whole. The same for the search opened, typed in and closed, and for a category switched. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task CheckShelfUpdate(string folder)
    {
        _settings.Animations = false;
        var data = (ShelfData)_shelf.GetType().GetProperty("Data", Program.Any)!.GetValue(_shelf)!;
        int failures = 0;
        int many = int.TryParse(Environment.GetEnvironmentVariable("SHELF_MANY"), out int asked) ? asked : 40;
        Dictionary<Guid, object> Rows()
        {
            var rows = (IDictionary)Program.Field(_deck, "_shelfRows")!;
            return rows.Keys.Cast<Guid>().ToDictionary(id => id, id => rows[id]!.GetType().GetField("Item1")!.GetValue(rows[id])!);
        }
        ScrollViewer? Viewer(string list) => Program.Field(_deck, list) is { } rows ? (ScrollViewer)rows.GetType().GetProperty("Viewer")!.GetValue(rows)! : null;
        void Raise() => Program.Call(_shelf, "Edited", []);
        void Update() => Program.Call(_deck, "UpdateShelf", [typeof(ShelfSide?)], [null]);
        void Star(ClipEntry clip) => Program.Call(_deck, "SetCategory", [typeof(ShelfSide), typeof(IEnumerable<Guid>), typeof(Guid), typeof(bool)], ShelfSide.Clipboard, new[] { clip.Id }, ShelfData.Favorites, !clip.Categories.Contains(ShelfData.Favorites));
        // A column's body or header (the first or second part of what the page keeps of it); null for a card behind, not built yet.
        object? Part(string field, ShelfSide side)
        {
            object? kept = ((IDictionary)Program.Field(_deck, field)!)[side];
            return kept?.GetType().GetField(field == "_shelfBodies" ? "Item1" : "Item2")!.GetValue(kept);
        }
        static byte[] Pixels(BitmapSource picture) { var bytes = new byte[picture.PixelWidth * picture.PixelHeight * 4]; picture.CopyPixels(bytes, picture.PixelWidth * 4, 0); return bytes; }

        void Fill()
        {
            data.Clips.Clear(); data.Files.Clear();
            for (int i = 0; i < many; i++)
                data.Clips.Add(new ClipEntry { Kind = i % 5 == 1 ? ClipKind.Link : ClipKind.Text, Text = i % 5 == 1 ? "https://example.com/" + i : "复制的第 " + i + " 段文字", Copied = DateTimeOffset.Now.AddHours(-1 - i), Source = "notepad" });
            for (int i = 0; i < 30; i++)
            {
                string path = Path.Combine(folder, $"update-{i:00}.txt");
                if (!File.Exists(path)) File.WriteAllText(path, new string('x', i * 40));
                data.Files.Add(new TransferFile { Path = path, Added = DateTimeOffset.Now });
            }
        }

        SelectPage(DeckPage.Clipboard);
        _deck.SetExpanded(true, true);
        var ways = new (ClipView Clips, FileView Files, ShelfArrangement Arrangement)[]
        {
            (ClipView.Single, FileView.Grid, ShelfArrangement.Split), (ClipView.Three, FileView.Single, ShelfArrangement.Split), (ClipView.Blocks, FileView.Two, ShelfArrangement.Split),
            (ClipView.Single, FileView.Row, ShelfArrangement.Split), (ClipView.Three, FileView.Column, ShelfArrangement.Split), (ClipView.Single, FileView.Grid, ShelfArrangement.Stacked)
        };
        // SHELF_WAYS: only these of the ways, by number, so that several runs can share them; SHELF_MANY: the entries of the clipboard.
        var only = Environment.GetEnvironmentVariable("SHELF_WAYS")?.Split(',').Select(int.Parse).ToHashSet();
        foreach (var way in ways.Where((_, at) => only?.Contains(at) != false))
        {
            _settings.ClipboardWidth = 720; _settings.ClipboardHeight = 325;
            _settings.ShelfClipView = way.Clips; _settings.ShelfFileView = way.Files; _settings.ShelfArrangement = way.Arrangement;
            Fill(); Refresh();
            Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
            await Settle();

            // concerned: the entries whose rows may be built again; null where rows of several entries move.
            async Task Step(string name, Action act, Func<Guid, bool>? concerned, bool filesStay = true, bool placeStays = true, params ShelfSide[] whole)
            {
                string label = $"{way.Clips}/{way.Files}/{way.Arrangement} {name}";
                object? page = ((Panel)_deck.FindName("ShelfContent")).Children[0];
                var before = Rows();
                double clipAt = Viewer("_clipRows")?.VerticalOffset ?? 0;
                // Blocks side by side are one row of the list, built together.
                if (way.Clips == ClipView.Blocks && concerned is { } one)
                {
                    int columns = ((ShelfLayout)Program.Field(_deck, "_shelfLayout")!).ClipColumns;
                    var together = data.Clips.Chunk(columns).Where(row => row.Any(clip => one(clip.Id))).SelectMany(row => row).Select(clip => clip.Id).ToHashSet();
                    concerned = together.Contains;
                }
                // whole: the columns that must keep their header and all under it.
                var parts = whole.Select(side => (Side: side, Body: Part("_shelfBodies", side), Header: Part("_shelfHeaders", side))).ToList();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                act();
                double took = clock.Elapsed.TotalMilliseconds;
                await Settle();
                var after = Rows();
                var fileIds = data.Files.Select(file => file.Id).ToHashSet();
                var wrong = before.Where(row => after.TryGetValue(row.Key, out var now) && !ReferenceEquals(now, row.Value)
                    && (fileIds.Contains(row.Key) ? filesStay : concerned is not null && !concerned(row.Key))).Count();
                int renewed = parts.Count(part => !ReferenceEquals(part.Body, Part("_shelfBodies", part.Side)) || !ReferenceEquals(part.Header, Part("_shelfHeaders", part.Side)));
                bool rebuilt = !ReferenceEquals(page, ((Panel)_deck.FindName("ShelfContent")).Children[0]);
                // Rows the page still counts as shown though they are gone.
                int loose = after.Values.Count(row => !((Visual)_deck.FindName("ShelfContent")).IsAncestorOf((Visual)row));
                double moved = Math.Abs((Viewer("_clipRows")?.VerticalOffset ?? 0) - clipAt);
                RefreshLabels.Invoke(null, [_stage, 0d]); await Settle();
                var updated = Capture(1);
                clock.Restart();
                Program.Call(_deck, "RenderShelf", [typeof(bool)], false);
                double wholeTook = clock.Elapsed.TotalMilliseconds;
                await Settle();
                RefreshLabels.Invoke(null, [_stage, 0d]); await Settle();
                var built = Capture(1);
                // Its clock may move on between the two.
                byte[] a = Pixels(updated), b = Pixels(built);
                int differ = a.Length != b.Length ? -1 : Enumerable.Range(0, a.Length / 4).Count(i => !(i / updated.PixelWidth < 30 && Math.Abs(i % updated.PixelWidth - updated.PixelWidth / 2) < 40) && Math.Abs(a[4 * i] - b[4 * i]) + Math.Abs(a[4 * i + 1] - b[4 * i + 1]) + Math.Abs(a[4 * i + 2] - b[4 * i + 2]) > 6);
                bool ok = !rebuilt && renewed == 0 && wrong == 0 && (moved < .5 || !placeStays) && differ == 0 && loose == 0;
                if (!ok)
                {
                    failures++;
                    Write(updated, Path.Combine(output, $"update-{failures}-a.png")); Write(built, Path.Combine(output, $"update-{failures}-b.png"));
                }
                Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {label}: rows {before.Count}->{after.Count}, built whole {rebuilt}, columns renewed {renewed}, others rebuilt {wrong}, left behind {loose}, scrolled {moved:0.#}, pixels differing {differ}, {took:0} ms (whole {wholeTook:0} ms)");
            }

            var starred = data.Clips[1];
            await Step("star", () => Star(starred), id => id == starred.Id);
            await Step("unstar", () => Star(starred), id => id == starred.Id);
            if (Viewer("_clipRows") is { } viewer) { viewer.ScrollToVerticalOffset(130); await Settle(); }
            var middle = data.Clips[8];
            await Step("star, scrolled", () => Star(middle), id => id == middle.Id);
            await Step("delete, scrolled", () => Program.Call(_deck, "DeleteClips", [typeof(IReadOnlyList<ClipEntry>)], new List<ClipEntry> { data.Clips[7] }), way.Clips == ClipView.Single ? _ => false : null);
            if (Viewer("_clipRows") is { } top) { top.ScrollToVerticalOffset(0); await Settle(); }
            await Step("new copy", () => { data.Clips.Insert(0, new ClipEntry { Kind = ClipKind.Text, Text = "新复制的文字", Copied = DateTimeOffset.Now.AddHours(-1) }); Raise(); }, way.Clips == ClipView.Single ? _ => false : null);
            await Step("copied again", () => { Shelf.Recopied(data, data.Clips[4], DateTimeOffset.Now.AddHours(-1)); Raise(); }, null);
            var picked = (HashSet<Guid>)Program.Field(_deck, "_picked")!;
            var chosen = new[] { data.Clips[1].Id, data.Clips[2].Id };
            await Step("choose two", () => { picked.UnionWith(chosen); Update(); }, id => chosen.Contains(id) || way.Clips == ClipView.Three);
            await Step("let go", () => { picked.Clear(); Update(); }, id => chosen.Contains(id) || way.Clips == ClipView.Three);
            await Step("remove a file", () => Program.Call(_deck, "RemoveFiles", [typeof(IReadOnlyList<TransferFile>)], new List<TransferFile> { data.Files[1] }), _ => false, filesStay: way.Files != FileView.Grid);

            // The search as its button, its box and its closing do it, without the keyboard they take and give back.
            void Search(bool open, string query)
            {
                bool was = (bool)Program.Field(_deck, "_shelfSearching")!;
                Program.SetField(_deck, "_shelfSearching", open); Program.SetField(_deck, "_shelfQuery", query);
                if (was != open) Program.Call(_deck, "UpdateSearch", []); else Update();
            }
            void Tab(ShelfSide side, Guid? id) => Program.Call(_deck, "ChooseShelfTab", [typeof(ShelfSide), typeof(Guid?)], side, id);
            await Step("open the search", () => Search(true, ""), _ => false, whole: [ShelfSide.Clipboard, ShelfSide.Files]);
            await Step("表情 with the search open", () => { Tab(ShelfSide.Clipboard, ShelfData.EmojiPage); }, null, placeStays: false, whole: ShelfSide.Files);
            await Step("back with the search open", () => Tab(ShelfSide.Clipboard, null), null, placeStays: false, whole: ShelfSide.Files);
            await Step("search", () => Search(true, "2"), null, filesStay: false, placeStays: false);
            await Step("search for a file only", () => Search(true, "update-1"), null, filesStay: false, placeStays: false);
            await Step("find nothing", () => Search(true, "没有这样的内容"), null, filesStay: false, placeStays: false);
            await Step("search again", () => Search(true, "段"), null, filesStay: false, placeStays: false);
            await Step("a space after the search", () => Search(true, "段 "), _ => false, whole: [ShelfSide.Clipboard, ShelfSide.Files]);
            await Step("close the search", () => Search(false, ""), null, filesStay: false, placeStays: false);
            data.Clips[3].Categories.Add(ShelfData.Favorites); data.Clips[5].Categories.Add(data.ClipCategories[1].Id); Raise(); await Settle();
            await Step("a clipboard category", () => Tab(ShelfSide.Clipboard, data.ClipCategories[1].Id), null, placeStays: false);
            await Step("常用", () => Tab(ShelfSide.Clipboard, ShelfData.Favorites), null, placeStays: false, whole: ShelfSide.Files);
            await Step("表情", () => Tab(ShelfSide.Clipboard, ShelfData.EmojiPage), null, placeStays: false);
            await Step("a file removed beside 表情", () => Program.Call(_deck, "RemoveFiles", [typeof(IReadOnlyList<TransferFile>)], new List<TransferFile> { data.Files[^1] }), null, filesStay: false, whole: ShelfSide.Clipboard);
            // As the switch between "收藏", "表情" and "符号" does it.
            Program.Call(_deck, "SwitchFavorite", [typeof(DockPanel), typeof(Guid)], Part("_shelfBodies", ShelfSide.Clipboard), ShelfData.SymbolPage); await Settle();
            await Step("search opened on 符号", () => Search(true, ""), null, whole: [ShelfSide.Clipboard, ShelfSide.Files]);
            await Step("search closed on 符号", () => Search(false, ""), null, whole: [ShelfSide.Clipboard, ShelfSide.Files]);
            await Step("全部", () => Tab(ShelfSide.Clipboard, null), null, placeStays: false);
            await Step("an empty file category", () => Tab(ShelfSide.Files, data.FileCategories[0].Id), _ => false, filesStay: false, whole: ShelfSide.Clipboard);
            data.Files[2].Categories.Add(data.FileCategories[0].Id); Raise(); await Settle();
            await Step("a file of another category removed", () => Program.Call(_deck, "RemoveFiles", [typeof(IReadOnlyList<TransferFile>)], new List<TransferFile> { data.Files[^1], data.Files[^2], data.Files[^3] }), _ => false, whole: ShelfSide.Clipboard);
            await Step("every file", () => Tab(ShelfSide.Files, null), _ => false, filesStay: false);
        }

        // "常用" shown: an entry taken out of it leaves the list.
        _settings.ShelfClipView = ClipView.Single; _settings.ShelfArrangement = ShelfArrangement.Split; Fill(); Refresh();
        foreach (var clip in data.Clips.Take(3)) clip.Categories.Add(ShelfData.Favorites);
        Program.Call(_deck, "ChooseShelfTab", [typeof(ShelfSide), typeof(Guid?)], ShelfSide.Clipboard, ShelfData.Favorites);
        await Settle();
        var rest = Rows();
        Star(data.Clips[1]); await Settle();
        bool left = !Rows().ContainsKey(data.Clips[1].Id) && ReferenceEquals(Rows()[data.Clips[0].Id], rest[data.Clips[0].Id]);
        if (!left) failures++;
        Console.WriteLine($"{(left ? "ok  " : "FAIL")} out of 常用 while it shows");
        // The last one gone, the words of an empty category show.
        Star(data.Clips[0]); Star(data.Clips[2]); await Settle();
        bool empty = Program.Field(_deck, "_clipRows") is null;
        if (!empty) failures++;
        Console.WriteLine($"{(empty ? "ok  " : "FAIL")} 常用 emptied");
        Program.Call(_deck, "ChooseShelfTab", [typeof(ShelfSide), typeof(Guid?)], ShelfSide.Clipboard, null);
        if (failures > 0) throw new InvalidOperationException($"{failures} shelf updates failed");
    }
}
