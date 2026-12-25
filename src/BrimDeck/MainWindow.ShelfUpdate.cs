using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BrimDeck.Core;

namespace BrimDeck;

// A change of the entries while the page shows (one put in "常用" or a category, deleted, copied, chosen): only the rows it
// concerns are built again. Building the whole page for it cleared both columns, and the file tiles then came back one after
// another, each fading in, so a press on one entry's star made the whole page blink.
public partial class MainWindow
{
    // What the page shows besides its rows; a change of any of it builds the page anew.
    private sealed record ShelfShows(ShelfData Data, Guid? ClipTab, Guid? FileTab, string Query, ShelfTrouble Trouble, string Categories, bool Editing, bool NoClips, bool NoFiles);
    private ShelfShows? _shelfShows;
    // The entries in the two lists as last shown, and the lists that show them (null where a column has no list: it is empty,
    // shows the editor or the picker, or is the stacked card behind and not built yet).
    private List<ClipEntry> _clipsShown = [];
    private List<TransferFile> _filesShown = [];
    private ShelfRowList? _clipRows, _fileRows;
    private readonly Dictionary<ShelfSide, (Grid Column, FrameworkElement Header)> _shelfHeaders = [];
    private bool _shelfUpdating;

    private List<ClipEntry> ClipsToShow() => Settings.ShelfShown == ShelfShown.Files ? [] : VisibleClips();
    private List<TransferFile> FilesToShow() => Settings.ShelfShown == ShelfShown.Clipboard ? [] : VisibleFiles();
    private ShelfShows ShelfShowsNow()
    {
        string categories = string.Join('\n', ShelfData.ClipCategories.Select(Said).Append("").Concat(ShelfData.FileCategories.Select(Said)));
        return new(ShelfData, _clipTab, _fileTab, Searching ? _shelfQuery : "", _app.Shelf.Trouble, categories, _shelfEdit is not null, _clipsShown.Count == 0, _filesShown.Count == 0);
        static string Said(ShelfCategory category) => category.Id + "\t" + category.Color + "\t" + category.Name;
    }

    private void UpdateShelf() { if (!UpdateShelfRows()) RenderShelf(); }

    // False when the page has to be built anew.
    private bool UpdateShelfRows()
    {
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (_shelfStale || _shelfShows is not { } shows || _shelfDetail is not null || _shelfEdit is not null || PickerShown is not null
            || ShelfContent.Children.Count == 0 || !double.IsFinite(width) || !double.IsFinite(height)
            || ShelfBuildFor(width, height, detail: false) != _shelfBuilt || ShelfLayoutFor(width, height) != _shelfLayout
            || _shelfLayout.Stacked && (_deck is null || _shelfBuiltFront != ShelfFront)) return false;
        var clips = ClipsToShow(); var files = FilesToShow();
        bool clipsChanged = !clips.SequenceEqual(_clipsShown), filesChanged = !files.SequenceEqual(_filesShown);
        // The lists keep their identity: the rows built as they scroll into view look their neighbours up in them.
        if (clipsChanged) { _clipsShown.Clear(); _clipsShown.AddRange(clips); }
        if (filesChanged) { _filesShown.Clear(); _filesShown.AddRange(files); }
        if (ShelfShowsNow() != shows) return false;

        _shelfUpdating = true;
        try
        {
            _clipRows?.Update(ClipItems(_clipsShown, _shelfLayout));
            _fileRows?.Update(FileItems(_filesShown, _shelfLayout));
            // The number of results while searching; the file transfer's buttons and total size.
            if (clipsChanged && Searching) RefreshHeader(ShelfSide.Clipboard);
            if (filesChanged) RefreshHeader(ShelfSide.Files);
            if (_deck is { } deck && (clipsChanged || filesChanged)) { ShowCount(deck.Clips, _clipsShown.Count); ShowCount(deck.Files, _filesShown.Count); }
            ShelfContent.UpdateLayout();
            // The new row under the pointer lights before it is drawn, and then its button, which shows only on a lit row.
            if (ShelfContent.IsMouseOver) { Mouse.Synchronize(); ShelfContent.UpdateLayout(); Mouse.Synchronize(); }
        }
        finally { _shelfUpdating = false; }
        return ShelfRowsCurrent(files: true);
    }
    private static void ShowCount(DeckSide side, int count)
    {
        if (side.Count is TextBlock number) number.Text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
    }

    private void AddHeader(Grid column, ShelfSide side, ShelfLayout layout, List<ClipEntry>? clips, List<TransferFile>? files)
    {
        var header = ColumnHeader(side, side == ShelfSide.Clipboard ? layout.ClipColumn : layout.FileColumn, layout, clips, files);
        column.Children.Add(header);
        _shelfHeaders[side] = (column, header);
    }
    private void RefreshHeader(ShelfSide side)
    {
        if (!_shelfHeaders.TryGetValue(side, out var shown)) return;
        shown.Column.Children.Remove(shown.Header);
        _shelfTabs.RemoveAll(tab => tab.Side == side);
        if (side == ShelfSide.Files) _fileTotal = null;
        AddHeader(shown.Column, side, _shelfLayout, side == ShelfSide.Clipboard ? _clipsShown : null, side == ShelfSide.Files ? _filesShown : null);
    }

    // The lists' items: an entry each, or the entries of a row where they stand side by side.
    private static IEnumerable<object> ClipItems(List<ClipEntry> clips, ShelfLayout layout) => layout.ClipView == ClipView.Blocks ? clips.Chunk(layout.ClipColumns) : clips;
    private static IEnumerable<object> FileItems(List<TransferFile> files, ShelfLayout layout) => layout.FileView == FileView.Grid ? files.Chunk(layout.FileColumns) : files;

    // What an entry's row shows (ShelfRowList.State). Its neighbours count where it draws a line between them, or joins them when chosen.
    private object?[] ClipState(ClipEntry clip, List<ClipEntry> clips, ShelfLayout layout) =>
        [clip.Kind, clip.Text, clip.Note, clip.Copied, clip.Manual, clip.Source, string.Join(',', clip.Categories), _picked.Contains(clip.Id),
            layout.ClipView == ClipView.Three || layout.ClipView != ClipView.Blocks && _picked.Contains(clip.Id) ? Neighbours(clips.IndexOf(clip), clips.Count, at => clips[at].Id) : null];
    private object?[] FileState(TransferFile file, List<TransferFile> files, ShelfLayout layout) =>
        [file.Path, _picked.Contains(file.Id),
            layout.FileView is FileView.Single or FileView.Two && _picked.Contains(file.Id) ? Neighbours(files.IndexOf(file), files.Count, at => files[at].Id) : null];
    private object Neighbours(int at, int count, Func<int, Guid> id)
    {
        Guid? above = at > 0 ? id(at - 1) : null, below = at >= 0 && at < count - 1 ? id(at + 1) : null;
        return (above, above is { } a && _picked.Contains(a), below, below is { } b && _picked.Contains(b));
    }
}
