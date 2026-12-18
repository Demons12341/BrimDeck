using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BrimDeck.Core;

namespace BrimDeck;

// Settings › Music › Local lyrics: the lyric folders BrimDeck reads, and the songs it found in them. The lyrics come from the
// files in the folders as they are now: Windows reports changes, each start checks again, and "Read again" reads every folder at
// once. The songs list is filtered by one search box over titles, artists and albums, or by a folder (its song count); each
// song's "⋯" menu chooses which of its files to use, opens the folder, or keeps the song on online lyrics.
public partial class SettingsWindow
{
    internal const int LocalLyricsPage = 25;

    // The page's parts that change as the folders are read; null while another page is shown.
    private sealed class LyricPage
    {
        public required StackPanel Folders;
        public required Button ReadAgain;
        public required InkCentredLabel ReadAgainText;
        public required TextBlock SongCount;
        public required TextBlock ListLabel;
        public required Button ShowAll;
        public required ShelfRowList List;
        public required TextBlock Empty;
        public required Grid ListHost;
        public string Query = "";
        public string? Folder;
        public string? Removing;
        public string Note = "";
        public long Version = -1;
        public bool Queued;
    }
    private LyricPage? _lyricPage;

    private void LocalLyricsSettings()
    {
        var library = _app.LocalLyrics;
        // Centred in the button by its letters, as the settings buttons' plain text is; a line box would put the Chinese low.
        var readAgainText = new InkCentredLabel { Text = Loc.T("重新读取", "Read again"), VerticalAlignment = VerticalAlignment.Center };
        var readAgainLine = new StackPanel { Orientation = Orientation.Horizontal };
        // Two arrows chasing round: Lucide's refresh-cw (ISC), its 18 DIP drawing brought to 11, as tall as the words' letters, in a
        // stroke as thin as theirs; centred on the 16 DIP box's middle.
        var turn = Stroke("M 2.5,8 A 5.5,5.5 0 0 1 8,2.5 A 5.96,5.96 0 0 1 12.12,3.96 L 13.5,5.22 M 13.5,2.5 V 5.56 H 10.44 "
            + "M 13.5,8 A 5.5,5.5 0 0 1 8,13.5 A 5.96,5.96 0 0 1 3.88,12.04 L 2.5,10.44 M 5.56,10.44 H 2.5 V 13.5", 16, 16, TextPrimary);
        turn.StrokeThickness = 1.1;
        turn.Margin = new Thickness(0, 0, 6, 0);
        readAgainLine.Children.Add(turn); readAgainLine.Children.Add(readAgainText);
        var readAgain = new Button { Style = (Style)FindResource("SettingsButton"), Content = readAgainLine, Padding = new Thickness(8, 5, 10, 5), Margin = new Thickness(0, 0, 8, 0), FontSize = 12.5, Foreground = UI.Brush(TextPrimary) };
        AutomationProperties.SetName(readAgain, Loc.T("重新读取", "Read again"));
        readAgain.Click += (_, _) => library.ReadAgain();
        var add = ActionButton(Loc.T("添加文件夹…", "Add folders…"), ChooseLyricFolders);
        add.Style = (Style)FindResource("SettingsOutlineButton"); add.Padding = new Thickness(12, 5, 12, 5); add.FontSize = 12.5;
        // The title's words and its info mark sit 1 DIP below the line's middle (measured); the buttons follow them.
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
        actions.Children.Add(readAgain); actions.Children.Add(add);
        SectionTitle(Loc.T("歌词文件夹", "Lyric folders"), actions, () => Loc.T(
            "歌曲在这些文件夹中有歌词时，优先使用本地歌词。\n\n支持 .lrc、.krc、.qrc、.ttml 歌词文件，\n以及 MP3、FLAC、M4A 文件内嵌的歌词。",
            "Songs with lyrics in these folders use them first.\n\nReads .lrc, .krc, .qrc and .ttml files,\nand lyrics embedded in MP3, FLAC and M4A files."));
        var folders = new StackPanel();
        Group(folders);

        var count = TextLine("", 11, TextTertiary);
        SectionTitle(Loc.T("歌曲", "Songs"), count);
        var body = new StackPanel();
        body.Children.Add(LyricSearch());
        var labelRow = new DockPanel { Margin = new Thickness(0, 14, 0, 6), LastChildFill = false, MinHeight = 18 };
        var label = TextLine("", 12, TextTertiary); label.VerticalAlignment = VerticalAlignment.Center; label.TextTrimming = TextTrimming.CharacterEllipsis;
        var showAll = ActionButton(Loc.T("显示全部", "Show all"), () => { if (_lyricPage is { } page) { page.Folder = null; RefreshLyricPage(folders: true, list: true); } });
        showAll.Padding = new Thickness(6, 1, 6, 1); showAll.Margin = new Thickness(6, -2, 0, -2); showAll.VerticalAlignment = VerticalAlignment.Center;
        labelRow.Children.Add(label); labelRow.Children.Add(showAll);
        body.Children.Add(labelRow);
        var list = new ShelfRowList(item => LyricSongRow((LocalLyricSong)item));
        list.Viewer.Style = (Style)FindResource("SettingsScrollViewer");
        var empty = TextLine("", 12.5, TextSecondary);
        empty.HorizontalAlignment = HorizontalAlignment.Center; empty.VerticalAlignment = VerticalAlignment.Top; empty.Margin = new Thickness(8, 28, 8, 0);
        empty.TextWrapping = TextWrapping.Wrap; empty.TextAlignment = TextAlignment.Center;
        // Until the page is laid out and the list fitted (FitLyricList), a height of its own keeps it from building every row.
        var host = new Grid { Height = 420 };
        host.Children.Add(list); host.Children.Add(empty);
        body.Children.Add(new Border { Child = host, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0) });
        Group(body);

        _lyricPage = new LyricPage
        {
            Folders = folders, ReadAgain = readAgain, ReadAgainText = readAgainText, SongCount = count, ListLabel = label, ShowAll = showAll,
            List = list, Empty = empty, ListHost = host,
        };
        library.Changed -= LocalLyricsChanged; library.Changed += LocalLyricsChanged;
        _scroll.SizeChanged -= FitLyricList; _scroll.SizeChanged += FitLyricList;
        RefreshLyricPage(folders: true, list: true);
    }

    // Leaving the page (another page, or the window closing) stops listening to the library.
    private void LeaveLocalLyrics()
    {
        if (_lyricPage is null) return;
        _app.LocalLyrics.Changed -= LocalLyricsChanged;
        _scroll.SizeChanged -= FitLyricList;
        _lyricPage = null;
    }

    // Raised on the library's worker thread, often while a folder is read: taken once a frame.
    private void LocalLyricsChanged()
    {
        if (_lyricPage is not { Queued: false } page) return;
        page.Queued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            page.Queued = false;
            if (!ReferenceEquals(page, _lyricPage)) return;
            RefreshLyricPage(folders: true, list: page.Version != _app.LocalLyrics.ChangeVersion);
        });
    }

    private void ChooseLyricFolders()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = Loc.T("选择歌词文件夹", "Choose lyric folders") };
        if (dialog.ShowDialog(this) != true || dialog.FolderNames.Length == 0) return;
        var notes = _app.LocalLyrics.Add(dialog.FolderNames);
        if (_lyricPage is not { } page) return;
        page.Note = string.Join("\n", notes.Select(note => note.Merged.Count > 0
            ? Loc.T($"已将 {string.Join("、", note.Merged)} 并入 {note.Folder}。", $"Merged {string.Join(", ", note.Merged)} into {note.Folder}.")
            : LocalLyricsLibrary.Same(note.Folder, note.Parent)
                ? Loc.T($"{note.Folder} 已在列表中。", $"{note.Folder} is already listed.")
                : Loc.T($"{note.Folder} 已包含在 {note.Parent} 中，没有重复添加。", $"{note.Folder} is already in {note.Parent}.")));
        page.Folder = null;
        RefreshLyricPage(folders: true, list: true);
    }

    private void RefreshLyricPage(bool folders, bool list)
    {
        if (_lyricPage is not { } page) return;
        var library = _app.LocalLyrics;
        var shown = library.Folders;
        bool busy = shown.Any(folder => folder.State is LocalFolderState.Waiting or LocalFolderState.Looking or LocalFolderState.Reading);
        page.ReadAgain.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        page.ReadAgain.IsEnabled = !busy;
        page.ReadAgainText.Text = busy ? Loc.T("正在读取…", "Reading…") : Loc.T("重新读取", "Read again");
        if (page.Folder is { } only && !shown.Any(folder => LocalLyricsLibrary.Same(folder.Path, only))) { page.Folder = null; list = true; }
        if (folders) FillLyricFolders(page, shown);
        if (list) FillLyricSongs(page, library.Songs, keepPlace: page.Version >= 0 && page.Version != library.ChangeVersion);
        page.Version = library.ChangeVersion;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => FitLyricList(null, null));
    }

    private void FillLyricFolders(LyricPage page, IReadOnlyList<LocalLyricFolder> shown)
    {
        page.Folders.Children.Clear();
        foreach (var folder in shown)
        {
            if (page.Folders.Children.Count > 0) page.Folders.Children.Add(new Border { Height = 1, Background = UI.Brush(_palette.RowDivider) });
            page.Folders.Children.Add(LyricFolderRow(page, folder));
        }
        string note = shown.Count == 0
            ? Loc.T("还没有添加文件夹。单击“添加文件夹…”，选择存放歌词的文件夹，可以一次选多个。", "No folders yet. Click Add folders… and choose the folders that hold lyrics; several can be chosen at once.")
            : page.Note;
        if (note.Length == 0) return;
        var text = TextLine(note, 12, TextSecondary);
        text.TextWrapping = TextWrapping.Wrap; text.Margin = new Thickness(2, shown.Count == 0 ? 10 : 9, 2, 0);
        page.Folders.Children.Add(text);
    }

    // One folder: its icon, path and what it holds or is doing; a click on it shows only its songs. At the right, the remove
    // button, which asks in the row first when the folder holds songs.
    private FrameworkElement LyricFolderRow(LyricPage page, LocalLyricFolder folder)
    {
        bool selected = page.Folder is { } only && LocalLyricsLibrary.Same(only, folder.Path);
        var row = new Grid { MinHeight = 40, Background = selected ? UI.Brush(_palette.Dark ? "#1E1E23" : "#F1F2F5") : Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var icon = Stroke("M 14,13.5 H 2 A 1,1 0 0 1 1,12.5 V 3.5 A 1,1 0 0 1 2,2.5 H 5.6 L 7.2,4.5 H 14 A 1,1 0 0 1 15,5.5 V 12.5 A 1,1 0 0 1 14,13.5 Z", 16, 16, TextSecondary);
        icon.Margin = new Thickness(2, 0, 10, 0);
        row.Children.Add(icon);
        string songs = folder.Songs > 0 ? Loc.T($"{folder.Songs} 首", folder.Songs == 1 ? "1 song" : $"{folder.Songs} songs") : Loc.T("没有找到歌词", "No lyrics found");
        var (detail, color) = folder.State switch
        {
            LocalFolderState.Reading => (Loc.T($"正在读取 {folder.Done} / {folder.Total}", $"Reading {folder.Done} of {folder.Total}"), TextTertiary),
            LocalFolderState.Waiting => (Loc.T("等待读取", "Waiting"), TextTertiary),
            LocalFolderState.Looking => (Loc.T($"正在查找歌词文件… 已查看 {folder.Looked.ToString("N0", CultureInfo.InvariantCulture)} 个文件",
                $"Looking for lyric files… {folder.Looked.ToString("N0", CultureInfo.InvariantCulture)} files checked"), TextTertiary),
            LocalFolderState.Missing => (Loc.T("找不到这个文件夹，接回后自动恢复", "Folder not found; read again when it is back"), _palette.Caution),
            LocalFolderState.Denied => (Loc.T("没有读取权限", "No permission to read"), _palette.Negative),
            _ when !folder.Watched => (songs + Loc.T(" · 不能自动更新，每次启动时检查", " · Checked at start only"), TextTertiary),
            _ => (songs, TextTertiary),
        };
        var name = TextLine(folder.Path, 13, selected ? _palette.Accent : TextPrimary);
        name.TextTrimming = TextTrimming.CharacterEllipsis; name.MaxWidth = 380; name.VerticalAlignment = VerticalAlignment.Center;
        var state = TextLine(detail, 11.5, color);
        state.TextTrimming = TextTrimming.CharacterEllipsis; state.Margin = new Thickness(8, 1, 12, 0); state.VerticalAlignment = VerticalAlignment.Center;
        var line = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(name, Dock.Left); line.Children.Add(name); line.Children.Add(state);
        bool canPick = folder.Songs > 0 && folder.State is LocalFolderState.Ready;
        FrameworkElement body = line;
        if (canPick)
        {
            var pick = PlainButton(line, () => { page.Folder = selected ? null : folder.Path; page.Query = page.Folder is null ? page.Query : ""; RefreshLyricPage(folders: true, list: true); });
            pick.ToolTip = Loc.T("只看这个文件夹中的歌", "Show only the songs in this folder");
            AutomationProperties.SetName(pick, folder.Path);
            body = pick;
        }
        body.VerticalAlignment = VerticalAlignment.Center; body.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(body, 1); row.Children.Add(body);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (page.Removing is { } removing && LocalLyricsLibrary.Same(removing, folder.Path))
        {
            var ask = TextLine(Loc.T($"移除后不再使用其中的 {folder.Songs} 首歌词", folder.Songs == 1 ? "Its lyrics will no longer be used" : $"Its {folder.Songs} lyrics will no longer be used"), 12, TextSecondary);
            ask.VerticalAlignment = VerticalAlignment.Center; ask.Margin = new Thickness(0, 0, 8, 0);
            var remove = ActionButton(Loc.T("移除", "Remove"), () => { page.Removing = null; page.Note = ""; _app.LocalLyrics.Remove(folder.Path); });
            remove.Style = (Style)FindResource("SettingsOutlineButton"); remove.Padding = new Thickness(10, 3, 10, 3); remove.Margin = new Thickness(0, 0, 4, 0);
            var cancel = ActionButton(Loc.T("取消", "Cancel"), () => { page.Removing = null; RefreshLyricPage(folders: true, list: false); });
            cancel.Padding = new Thickness(8, 3, 8, 3);
            right.Children.Add(ask); right.Children.Add(remove); right.Children.Add(cancel);
        }
        else
        {
            var cross = Stroke("M 1,1 L 9,9 M 9,1 L 1,9", 10, 10, TextSecondary);
            cross.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            var remove = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = cross, Width = 28, Height = 28, Padding = new Thickness(0) };
            AutomationProperties.SetName(remove, Loc.T("移除 ", "Remove ") + folder.Path);
            remove.ToolTip = Loc.T("移除", "Remove");
            remove.Click += (_, _) =>
            {
                // A folder with no songs in it goes at once: there is nothing to lose.
                if (folder.Songs == 0) { page.Note = ""; _app.LocalLyrics.Remove(folder.Path); return; }
                page.Removing = folder.Path; RefreshLyricPage(folders: true, list: false);
            };
            right.Children.Add(remove);
        }
        Grid.SetColumn(right, 2); row.Children.Add(right);
        return row;
    }

    // A button that is its content alone: the pointer and keyboard focus say it can be clicked.
    private Button PlainButton(FrameworkElement content, Action click)
    {
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        var surface = new FrameworkElementFactory(typeof(Border));
        surface.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        surface.AppendChild(presenter);
        var button = new Button
        {
            Content = content, Cursor = Cursors.Hand, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0),
            Template = new ControlTemplate(typeof(Button)) { VisualTree = surface }, FocusVisualStyle = (Style)FindResource("SettingsFocus"),
        };
        button.Click += (_, _) => click();
        return button;
    }

    // The search box: a magnifier, the words, and a cross that empties it.
    private FrameworkElement LyricSearch()
    {
        // The typed words and the hint are centred by their letters as drawn (LetterBox): centred by its line box, the hint's
        // Chinese sat a device pixel high at 100%. The hint is a box like this one, so it is where the typed words will be.
        var box = new LetterBox { Style = (Style)FindResource("SettingsField"), Height = 30, FontSize = 12.5, Padding = new Thickness(28, 0, 28, 0),
            FontFamily = SettingsFont(UiFontRole.Panel), Sample = "中" };
        string hint = Loc.T("搜索歌名、歌手或专辑", "Search titles, artists or albums");
        AutomationProperties.SetName(box, hint);
        var placeholder = AgendaFields.Hint(box, hint, TextTertiary);
        placeholder.Height = 30;
        var glass = Stroke("M 6.5,11.5 A 5,5 0 1 1 6.51,11.5 M 10.2,10.2 L 14,14", 16, 16, TextTertiary);
        glass.IsHitTestVisible = false; glass.HorizontalAlignment = HorizontalAlignment.Left; glass.Margin = new Thickness(9, 0, 0, 0);
        var cross = Stroke("M 1,1 L 9,9 M 9,1 L 1,9", 10, 10, TextSecondary);
        var clear = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = cross, Width = 24, Height = 24, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(clear, Loc.T("清除搜索", "Clear search"));
        clear.Click += (_, _) => { box.Clear(); box.Focus(); };
        box.TextChanged += (_, _) =>
        {
            bool any = box.Text.Length > 0;
            placeholder.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            if (_lyricPage is not { } page) return;
            page.Query = box.Text;
            if (box.Text.Trim().Length > 0 && page.Folder is not null) { page.Folder = null; RefreshLyricPage(folders: true, list: true); }
            else RefreshLyricPage(folders: false, list: true);
        };
        var grid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        grid.Children.Add(box); grid.Children.Add(placeholder); grid.Children.Add(glass); grid.Children.Add(clear);
        return grid;
    }

    private void FillLyricSongs(LyricPage page, IReadOnlyList<LocalLyricSong> all, bool keepPlace)
    {
        string query = page.Query.Trim();
        IEnumerable<LocalLyricSong> songs = all;
        if (page.Folder is { } folder) songs = songs.Where(song => song.Files.Any(file => LocalLyricsLibrary.Inside(file.Path, folder)));
        if (query.Length > 0)
        {
            // Titles first, then artists, then albums; the newest first within each.
            static int Score(LocalLyricEntry entry, string query) =>
                entry.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 0 : entry.Artist.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 1
                : entry.Album.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 2 : 9;
            songs = songs.Select(song => (Song: song, Score: Score(song.Use, query))).Where(row => row.Score < 9).OrderBy(row => row.Score).Select(row => row.Song);
        }
        var shown = songs.ToList();
        double offset = keepPlace ? page.List.Viewer.VerticalOffset : 0;
        page.List.ItemsSource = shown;
        if (offset > 0) Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => page.List.Viewer.ScrollToVerticalOffset(offset));
        else page.List.Viewer.ScrollToTop();
        page.SongCount.Text = all.Count > 0 ? Loc.T($"{all.Count} 首", all.Count == 1 ? "1 song" : $"{all.Count} songs") : "";
        page.ListLabel.Text = page.Folder is { } only ? Loc.T($"{only} 中的 {shown.Count} 首", $"{shown.Count} in {only}")
            : query.Length > 0 ? Loc.T($"找到 {shown.Count} 首", $"{shown.Count} found")
            : Loc.T("按发现时间排列，最新的在前", "Newest first");
        page.ListLabel.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        page.ShowAll.Visibility = page.Folder is not null ? Visibility.Visible : Visibility.Collapsed;
        page.Empty.Text = query.Length > 0 ? Loc.T($"没有找到与“{query}”相关的歌曲。", $"Nothing matches “{query}”.")
            : _app.LocalLyrics.Folders.Count == 0 ? ""
            : _app.LocalLyrics.Busy ? "" : Loc.T("这些文件夹中没有找到歌词。", "No lyrics were found in these folders.");
        page.Empty.Visibility = shown.Count == 0 && page.Empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // The list fills the window below the search box, so the page itself does not scroll unless the folders take the room.
    private void FitLyricList(object? sender, SizeChangedEventArgs? e)
    {
        if (_lyricPage is not { } page || _scroll.ViewportHeight <= 0) return;
        double top;
        try { top = page.ListHost.TranslatePoint(new Point(0, 0), _content).Y; }
        catch (InvalidOperationException) { return; }
        double height = Math.Max(260, _scroll.ViewportHeight - top - 8);
        if (Math.Abs(page.ListHost.Height - height) > .5 || double.IsNaN(page.ListHost.Height)) page.ListHost.Height = height;
    }

    private static string KindName(LocalLyricKind kind) => kind switch
    {
        LocalLyricKind.Word => Loc.T("逐字", "Word timed"),
        LocalLyricKind.Line => Loc.T("逐行", "Line timed"),
        _ => Loc.T("无时间", "No timing"),
    };

    // One song: its title, artist and album, the count of its files when it has more than one, and the file used under them; at
    // the right how the lyrics are timed and the "⋯" menu.
    private FrameworkElement LyricSongRow(LocalLyricSong song)
    {
        var page = _lyricPage;
        string query = page?.Query.Trim() ?? "";
        var use = song.Use;
        var row = new Grid { Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { Margin = new Thickness(2, 7, 12, 7), VerticalAlignment = VerticalAlignment.Center };
        var head = TextLine("", 13, song.Off ? TextTertiary : TextPrimary);
        head.TextTrimming = TextTrimming.CharacterEllipsis;
        AddMarked(head.Inlines, use.Title.Length > 0 ? use.Title : System.IO.Path.GetFileNameWithoutExtension(use.Path), query, null);
        string meta = use.Artist + (use.Album.Length > 0 && use.Artist.Length > 0 ? " · " : "") + use.Album;
        if (meta.Length > 0) { head.Inlines.Add(new Run("   ") { FontSize = 12 }); AddMarked(head.Inlines, meta, query, 12, TextSecondary); }
        if (song.Files.Count > 1 && !song.Off) head.Inlines.Add(new Run("   " + Loc.T($"{song.Files.Count} 份", $"{song.Files.Count} files")) { FontSize = 11, Foreground = UI.Brush(TextTertiary) });
        text.Children.Add(head);
        var path = TextLine(use.Path, 11.5, TextTertiary);
        path.Margin = new Thickness(0, 3, 0, 0);
        MiddleTrim(path, use.Path);
        text.Children.Add(path);
        row.Children.Add(text);
        var kind = TextLine(song.Off ? Loc.T("不使用", "Not used") : KindName(use.Kind), 12, TextTertiary);
        kind.VerticalAlignment = VerticalAlignment.Center; kind.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(kind, 1); row.Children.Add(kind);
        var dots = Stroke("M 3,8 V 8.1 M 8,8 V 8.1 M 13,8 V 8.1", 16, 16, TextSecondary);
        dots.StrokeThickness = 2.2;
        dots.SetBinding(Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
        var more = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = dots, Width = 28, Height = 28, Padding = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(more, Loc.T("更多操作：", "More: ") + use.Title);
        more.Click += (_, _) => LyricSongMenu(more, song).IsOpen = true;
        Grid.SetColumn(more, 2); row.Children.Add(more);
        return new Border { Child = row, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 0, 0, 1) };
    }

    // The words with each part that matches the search in the accent color.
    private void AddMarked(InlineCollection inlines, string words, string query, double? size, string? color = null)
    {
        int at = 0;
        while (query.Length > 0 && at < words.Length)
        {
            int found = words.IndexOf(query, at, StringComparison.CurrentCultureIgnoreCase);
            if (found < 0) break;
            if (found > at) inlines.Add(Part(words[at..found], color));
            inlines.Add(Part(words.Substring(found, query.Length), _palette.Accent));
            at = found + query.Length;
        }
        if (at < words.Length) inlines.Add(Part(words[at..], color));
        Run Part(string part, string? ink)
        {
            var run = new Run(part);
            if (size is { } fontSize) run.FontSize = fontSize;
            if (ink is not null) run.Foreground = UI.Brush(ink);
            return run;
        }
    }

    // A path is cut in its middle when it does not fit, so the drive and the file name both stay; the whole path is its tooltip.
    private static void MiddleTrim(TextBlock block, string path)
    {
        void Fit()
        {
            double room = block.ActualWidth > 0 ? ((FrameworkElement)block.Parent).ActualWidth : 0;
            if (room <= 0) return;
            var typeface = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
            double dpi = VisualTreeHelper.GetDpi(block).PixelsPerDip;
            double Width(string s) => new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, block.FontSize, Brushes.Black, dpi).WidthIncludingTrailingWhitespace;
            if (Width(path) <= room) { if (block.Text != path) block.Text = path; block.ToolTip = null; return; }
            // Keep the file name's end whole where it fits, and as much of the start as the room leaves.
            int tail = Math.Min(path.Length - 1, Math.Max(12, path.Length - path.LastIndexOf('\\')));
            string tailText = path[^tail..];
            int lo = 0, hi = path.Length - tail;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (Width(path[..mid] + "…" + tailText) <= room) lo = mid; else hi = mid - 1;
            }
            string cut = lo > 3 ? path[..lo] + "…" + tailText : "…" + tailText;
            if (block.Text != cut) block.Text = cut;
            block.ToolTip = path;
        }
        block.Loaded += (_, _) => Fit();
        block.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(); };
    }

    private ContextMenu LyricSongMenu(Button anchor, LocalLyricSong song)
    {
        var menu = AppMenu(anchor);
        if (song.Files.Count > 1)
        {
            var heading = new MenuItem { Header = new BrowserLabel { Text = Loc.T("使用哪一份歌词", "Lyrics to use"), FontSize = 11.5 }, IsEnabled = false };
            menu.Items.Add(heading);
            var folders = _app.LocalLyrics.Folders;
            foreach (var file in song.Files)
            {
                // One line each: a tick on the file used, its name, then how it is timed and its folder.
                string folder = folders.FirstOrDefault(f => LocalLyricsLibrary.Inside(file.Path, f.Path))?.Path ?? "";
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                var tick = Stroke("M 2,6.2 L 4.8,9 L 10,3", 12, 12, _palette.Accent);
                tick.StrokeThickness = 1.6; tick.Margin = new Thickness(0, 0, 10, 0);
                tick.Visibility = file.Path == song.Use.Path ? Visibility.Visible : Visibility.Hidden;
                line.Children.Add(tick);
                line.Children.Add(new BrowserLabel { Text = System.IO.Path.GetFileName(file.Path), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center });
                line.Children.Add(new BrowserLabel { Text = KindName(file.Kind) + (folder.Length > 0 ? " · " + folder : ""), Opacity = .6, FontSize = 11.5, Margin = new Thickness(10, 1, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240, VerticalAlignment = VerticalAlignment.Center });
                var item = new MenuItem { Header = line, ToolTip = file.Path };
                AutomationProperties.SetName(item, file.Path);
                item.Click += (_, _) => _app.LocalLyrics.Choose(song.Key, file.Path);
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
        }
        // With the files listed, the actions line up with their names, past the ticks' column.
        var indent = new Thickness(song.Files.Count > 1 ? 22 : 0, 0, 0, 0);
        var open = new MenuItem { Header = new BrowserLabel { Text = Loc.T("打开所在文件夹", "Show in folder"), Margin = indent } };
        open.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{song.Use.Path}\"") { UseShellExecute = false }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        };
        menu.Items.Add(open);
        var off = new MenuItem { Header = new BrowserLabel { Text = song.Off ? Loc.T("使用本地歌词", "Use local lyrics") : Loc.T("这首歌不使用本地歌词", "Do not use local lyrics for this song"), Margin = indent } };
        off.Click += (_, _) => _app.LocalLyrics.SetOff(song.Key, !song.Off);
        menu.Items.Add(off);
        return menu;
    }
}
