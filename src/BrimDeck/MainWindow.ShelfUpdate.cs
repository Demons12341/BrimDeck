using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BrimDeck.Core;

namespace BrimDeck;

// A change while the page shows builds again only what it concerns: the rows of the entries put in "常用" or a category, deleted,
// copied or chosen; the rows a search finds; the column whose category is switched. Building the whole page for it cleared both
// columns, and the file tiles then came back one after another, each fading in, so a press on one entry's star, or on the
// search button, made the whole page blink.
public partial class MainWindow
{
    // What the page shows besides its two lists; a change of any of it builds the page anew.
    private sealed record ShelfShows(ShelfData Data, ShelfTrouble Trouble, string Categories, bool Editing);
    private ShelfShows? _shelfShows;
    // The entries in the two lists as last shown, and the lists that show them (null where a column has no list: it is empty,
    // shows the editor or the picker, or is the stacked card behind and not built yet).
    private List<ClipEntry> _clipsShown = [];
    private List<TransferFile> _filesShown = [];
    private ShelfRowList? _clipRows, _fileRows;
    // Each column built: its header, and what that says (HeaderKey); what stands under it, and what kind of thing that is (BodyKey).
    private readonly Dictionary<ShelfSide, (Grid Column, FrameworkElement Header, object Key)> _shelfHeaders = [];
    private readonly Dictionary<ShelfSide, (FrameworkElement Body, object Key)> _shelfBodies = [];
    // Every file as the header's total size counted them.
    private List<TransferFile> _filesTotalled = [];
    private bool _shelfUpdating;

    private List<ClipEntry> ClipsToShow() => Settings.ShelfShown == ShelfShown.Files ? [] : VisibleClips();
    private List<TransferFile> FilesToShow() => Settings.ShelfShown == ShelfShown.Clipboard ? [] : VisibleFiles();
    private ShelfShows ShelfShowsNow()
    {
        string categories = string.Join('\n', ShelfData.ClipCategories.Select(Said).Append("").Concat(ShelfData.FileCategories.Select(Said)));
        return new(ShelfData, _app.Shelf.Trouble, categories, _shelfEdit is not null);
        static string Said(ShelfCategory category) => category.Id + "\t" + category.Color + "\t" + category.Name;
    }

    // As the search matches and marks it: spaces at its ends make no difference (Shelf.Matches).
    private string? QueryShown => Searching ? _shelfQuery.Trim() : null;
    // The kind of thing a column shows under its header. While it stays the same the list is changed in place; else the body is
    // replaced: another category, a list that became empty or no longer is, another search on "表情" and "符号".
    private object BodyKey(ShelfSide side)
    {
        if (side == ShelfSide.Clipboard && PickerShown is { } page) return (page, QueryShown);
        bool empty = side == ShelfSide.Clipboard ? _clipsShown.Count == 0 : _filesShown.Count == 0;
        // The switch between "收藏", "表情" and "符号" stands over the list of "常用", but not over what a search finds.
        bool switched = side == ShelfSide.Clipboard && _clipTab == ShelfData.Favorites && !Searching;
        return (side == ShelfSide.Clipboard ? _clipTab : _fileTab, empty, empty && Searching, switched);
    }
    // What a header says: the category shown, or how many entries a search found. "收藏", "表情" and "符号" have the same one.
    private object HeaderKey(ShelfSide side)
    {
        if (side == ShelfSide.Clipboard && !Searching && (_clipTab == ShelfData.Favorites || PickerShown is not null)) return ShelfData.Favorites;
        int count = side == ShelfSide.Clipboard ? _clipsShown.Count : _filesShown.Count;
        return (side == ShelfSide.Clipboard ? _clipTab : _fileTab, QueryShown, Searching ? count : Math.Min(count, 1));
    }

    // resetScroll: the column that begins at its top.
    private void UpdateShelf(ShelfSide? resetScroll = null) { if (!UpdateShelfColumns(resetScroll)) BuildShelf(lazy: false, resetScroll); }
    // The search box opened or closed: the toolbar changes, and the lists only where a search was shown.
    private void UpdateSearch()
    {
        if (!UpdateShelfColumns(resetScroll: null)) { RenderShelf(); return; }
        RenderShelfToolbar(ContentCanvas.Width);
        RenderPageSwitch();
    }

    // False when the page has to be built anew.
    private bool UpdateShelfColumns(ShelfSide? resetScroll)
    {
        double width = ContentCanvas.Width, height = ContentCanvas.Height;
        if (_shelfStale || _shelfShows is not { } shows || _shelfDetail is not null || _shelfEdit is not null
            || ShelfContent.Children.Count == 0 || !double.IsFinite(width) || !double.IsFinite(height)
            || ShelfBuildFor(width, height, detail: false) != _shelfBuilt || ShelfLayoutFor(width, height) != _shelfLayout
            || _shelfLayout.Stacked && (_deck is null || _shelfBuiltFront != ShelfFront) || ShelfShowsNow() != shows) return false;
        var clips = ClipsToShow(); var files = FilesToShow();
        bool filesChanged = !files.SequenceEqual(_filesShown), totalChanged = !ShelfData.Files.SequenceEqual(_filesTotalled);
        // The lists keep their identity: the rows built as they scroll into view look their neighbours up in them.
        if (!clips.SequenceEqual(_clipsShown)) { _clipsShown.Clear(); _clipsShown.AddRange(clips); }
        if (filesChanged) { _filesShown.Clear(); _filesShown.AddRange(files); }

        _shelfUpdating = true;
        try
        {
            RememberShelfScroll();
            if (resetScroll == ShelfSide.Clipboard) _clipOffset = 0;
            if (resetScroll == ShelfSide.Files) _fileOffset = 0;
            UpdateBody(ShelfSide.Clipboard);
            UpdateBody(ShelfSide.Files);
            UpdateHeader(ShelfSide.Clipboard, renew: false);
            // The file transfer's buttons follow the files shown, and its total size every file, also those the category leaves out.
            UpdateHeader(ShelfSide.Files, renew: filesChanged || totalChanged);
            ShowSearchHint();
            if (_deck is { } deck) { ShowCount(deck.Clips, _clipsShown.Count); ShowCount(deck.Files, _filesShown.Count); PlaceDeck(); }
            ShelfContent.UpdateLayout();
            // The new row under the pointer lights before it is drawn, and then its button, which shows only on a lit row.
            if (ShelfContent.IsMouseOver) { Mouse.Synchronize(); ShelfContent.UpdateLayout(); Mouse.Synchronize(); }
        }
        finally { _shelfUpdating = false; }
        return ShelfRowsCurrent(files: true);
    }
    // A column behind, when stacked, may not be built yet: it is built from the lists as they are then.
    private void UpdateBody(ShelfSide side)
    {
        if (!_shelfBodies.TryGetValue(side, out var shown) || shown.Body.Parent is not Grid column) return;
        bool left = side == ShelfSide.Clipboard;
        var list = left ? _clipRows : _fileRows;
        if (shown.Key.Equals(BodyKey(side)))
        {
            if (left) RefreshPicker();
            list?.Update(left ? ClipItems(_clipsShown, _shelfLayout) : FileItems(_filesShown, _shelfLayout));
            return;
        }
        // Emptied first, so that the page forgets its rows (ForgetRow).
        list?.Update([]);
        column.Children.Remove(shown.Body);
        if (left) { _clipRows = null; AddClipBody(column, _shelfLayout, _clipsShown); }
        else { _fileRows = null; AddFileBody(column, _shelfLayout, _filesShown); }
    }
    private void AddBody(Grid column, ShelfSide side, FrameworkElement body)
    {
        Grid.SetRow(body, 1); column.Children.Add(body);
        _shelfBodies[side] = (body, BodyKey(side));
    }
    private void UpdateHeader(ShelfSide side, bool renew)
    {
        if (!_shelfHeaders.TryGetValue(side, out var shown) || !renew && shown.Key.Equals(HeaderKey(side))) return;
        shown.Column.Children.Remove(shown.Header);
        _shelfTabs.RemoveAll(tab => tab.Side == side);
        if (side == ShelfSide.Files) _fileTotal = null;
        AddHeader(shown.Column, side, _shelfLayout, side == ShelfSide.Clipboard ? _clipsShown : null, side == ShelfSide.Files ? _filesShown : null);
    }
    private static void ShowCount(DeckSide side, int count)
    {
        side.Counted = count > 0;
        if (side.Count is TextBlock number) number.Text = count > 99 ? "99+" : count.ToString(CultureInfo.InvariantCulture);
    }

    private void AddHeader(Grid column, ShelfSide side, ShelfLayout layout, List<ClipEntry>? clips, List<TransferFile>? files)
    {
        var header = ColumnHeader(side, side == ShelfSide.Clipboard ? layout.ClipColumn : layout.FileColumn, layout, clips, files);
        column.Children.Add(header);
        _shelfHeaders[side] = (column, header, HeaderKey(side));
        if (side == ShelfSide.Files) _filesTotalled = [.. ShelfData.Files];
    }

    // The lists' items: an entry each, or the entries of a row where they stand side by side.
    private static IEnumerable<object> ClipItems(List<ClipEntry> clips, ShelfLayout layout) => layout.ClipView == ClipView.Blocks ? clips.Chunk(layout.ClipColumns) : clips;
    private static IEnumerable<object> FileItems(List<TransferFile> files, ShelfLayout layout) => layout.FileView == FileView.Grid ? files.Chunk(layout.FileColumns) : files;

    // What an entry's row shows (ShelfRowList.State). Its neighbours count where it draws a line between them, or joins them when chosen.
    private object?[] ClipState(ClipEntry clip, List<ClipEntry> clips, ShelfLayout layout) =>
        [clip.Kind, clip.Text, clip.Note, clip.Copied, clip.Manual, clip.Source, QueryShown, string.Join(',', clip.Categories), _picked.Contains(clip.Id),
            layout.ClipView == ClipView.Three || layout.ClipView != ClipView.Blocks && _picked.Contains(clip.Id) ? Neighbours(clips.IndexOf(clip), clips.Count, at => clips[at].Id) : null];
    private object?[] FileState(TransferFile file, List<TransferFile> files, ShelfLayout layout) =>
        [file.Path, QueryShown, _picked.Contains(file.Id),
            layout.FileView is FileView.Single or FileView.Two && _picked.Contains(file.Id) ? Neighbours(files.IndexOf(file), files.Count, at => files[at].Id) : null];
    private object Neighbours(int at, int count, Func<int, Guid> id)
    {
        Guid? above = at > 0 ? id(at - 1) : null, below = at >= 0 && at < count - 1 ? id(at + 1) : null;
        return (above, above is { } a && _picked.Contains(a), below, below is { } b && _picked.Contains(b));
    }
}
