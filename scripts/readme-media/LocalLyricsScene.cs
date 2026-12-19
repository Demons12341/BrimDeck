using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

// The local lyrics settings page (音乐 › 本地歌词) in its states: no folder yet, folders read, reading again, a whole drive being
// listed, folders that are gone, cannot be read or are not watched, a search, one folder's songs, removing a folder, nothing
// found, and the "⋯" menu of a song with two files. The library is loaded from an index written here, with folder and file
// names as KuGou, Kuwo and QQ Music write them; nothing on this PC is read. For checking, not for the README.
internal sealed partial class Renderer
{
    private static readonly (string Title, string Artist, string Album, string File, LocalLyricKind Kind, string Folder)[] LyricSongs =
    [
        ("卡布奇诺", "6诗人", "", "6诗人 - 卡布奇诺-5fe82c07c44f70e5b5f357f707c04549-827736116-00000000.krc", LocalLyricKind.Word, "kg"),
        ("Always Getting Over You", "Angela Ammons", "Angela Ammons", "Angela Ammons - Always Getting Over You-96f6b7a2e7774fa0e88f907924e53ed3-168022969-00000000.krc", LocalLyricKind.Word, "kg"),
        ("喜欢你", "G.E.M. 邓紫棋", "喜欢你", "G.E.M.邓紫棋 - 喜欢你-426d6bc62a73df288f55cb3fca8d2a62-783402039-00000000.krc", LocalLyricKind.Word, "kg"),
        ("心如止水", "Ice Paper", "心如止水", "Ice Paper - 心如止水-ab6cf665ead04f0c07240888a4411288-191997088-00000000.krc", LocalLyricKind.Word, "kg"),
        ("Empty Love", "Lulleaux/Kid Princess", "Empty Love (feat. Kid Princess)", "Lulleaux、Kid Princess - Empty Love-82f03de02e65dea238d616a455b6390e-271672790-00000000.krc", LocalLyricKind.Word, "kg"),
        ("父亲写的散文诗", "Tian_天天", "送给爸爸的歌", "Tian_天天 - 父亲写的散文诗-2edcaba47a1d764539e175ea22451468-104150746-00000000.krc", LocalLyricKind.Word, "kg"),
        ("If I Let You Go", "WestLife", "Westlife", "Westlife - If I Let You Go (Radio Edit)-424bd037a5b01d798305a467d30d118e-163119444-00000000.krc", LocalLyricKind.Word, "kg"),
        ("Same Script, Different Cast", "Whitney Houston", "Whitney: The Greatest Hits", "Whitney Houston、Deborah Cox - Same Script, Different Cast-7f2164125be1308914149226a6a4a007-151363649-00000000.krc", LocalLyricKind.Word, "kg"),
        ("ゆうれいになりたい", "『ユイカ』", "ゆうれいになりたい", "『ユイカ』 - ゆうれいになりたい-873a4a0783df42fb265baf5f9f8a12f5-442855788-00000000.krc", LocalLyricKind.Word, "kg"),
        ("朝凪 (晨海无风)", "あたらよ (Atarayo)", "朝凪 (晨海无风)", "あたらよ - 朝凪-d45f17aa9935dfc6f5a52cf873c60b97-464747985-00000000.krc", LocalLyricKind.Word, "kg"),
        ("心太软", "任贤齐", "", "任贤齐 - 心太软-01663b6de1c6cbebb40fb7facb9b8e23-192804063-00000000.krc", LocalLyricKind.Word, "kg"),
        ("简单爱", "周杰伦", "范特西", "周杰伦 - 简单爱-b024d879379ed887a83663bb6904a732-329917405-00000000.krc", LocalLyricKind.Word, "kg"),
        ("大梦归 (《兰香如故》电视剧主题曲)", "周深", "大梦归", "周深 - 大梦归-fcedaf78465cd283e1da72a8deac553a-796109729-00000000.krc", LocalLyricKind.Word, "kg"),
        ("无尽冬", "周深", "无尽冬", "周深 - 无尽冬-9839c10ab3be538976a3d1157b3707db-836793356-00000000.krc", LocalLyricKind.Word, "kg"),
        ("迷人的危险", "姚晓棠", "迷人的危险", "姚晓棠 - 迷人的危险-06d6832666db66bb68584b6f3ae6763c-672008505-00000000.krc", LocalLyricKind.Word, "kg"),
        ("龙卷风", "G.E.M.邓紫棋", "", "G.E.M.邓紫棋-龙卷风.lrc", LocalLyricKind.Line, "kw"),
        ("我怀念的", "孙燕姿", "", "孙燕姿-我怀念的.lrc", LocalLyricKind.Line, "kw"),
        ("一点归鸿 ( 柯柯吉他版)", "柯柯柯啊", "", "柯柯柯啊-一点归鸿 ( 柯柯吉他版).lrc", LocalLyricKind.Line, "kw"),
        ("不能说的秘密", "周杰伦", "不能说的秘密 电影原声带", "周杰伦 - 不能说的秘密 - 296 - 不能说的秘密 电影原声带_qm.qrc", LocalLyricKind.Word, "qq"),
        ("蒲公英的约定", "周杰伦", "我很忙", "周杰伦 - 蒲公英的约定 - 247 - 我很忙_qm.qrc", LocalLyricKind.Word, "qq"),
        ("轨迹", "周杰伦", "寻找周杰伦", "周杰伦 - 轨迹 - 326 - 寻找周杰伦_qm.qrc", LocalLyricKind.Word, "qq"),
        ("简单爱", "周杰伦", "范特西", "周杰伦 - 简单爱.lrc", LocalLyricKind.Line, "ex"),
        ("晴天", "周杰伦", "叶惠美", "周杰伦 - 晴天.lrc", LocalLyricKind.Plain, "ex"),
    ];

    private async Task LocalLyricsScene()
    {
        var folders = new Dictionary<string, string>
        {
            ["kg"] = @"D:\KuGou\Lyric", ["kw"] = @"D:\KwDownload\Lyric", ["qq"] = @"D:\QQMusicCache\QQMusicLyricNew",
            ["drive"] = @"F:\", ["ex"] = @"E:\歌词下载\周杰伦\2001 范特西 (2023 重新整理版，含现场与伴奏的歌词、翻译和罗马音)",
        };
        string home = Path.Combine(output, "_local-lyrics");
        Directory.CreateDirectory(home);
        string language = Loc.Language;
        try
        {
            foreach (string lang in new[] { language, Loc.English })
            {
                Loc.Use(lang);
                string tail = Loc.IsEnglish ? "-en" : "";
                await LyricShot("local-lyrics-empty" + tail, home, [], SettingsTheme.Dark, null);
                await LyricShot("local-lyrics" + tail, home, ["kg", "kw", "qq", "ex"], SettingsTheme.Dark, null, folders);
                if (Loc.IsEnglish)
                {
                    await LyricShot("local-lyrics-trouble-en", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Light, Trouble, folders, tips: true);
                    await LyricShot("local-lyrics-menu-en", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Light, null, folders, menu: true);
                    continue;
                }
                await LyricShot("local-lyrics-light", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Light, null, folders, tips: true);
                // The search box's hint and typed words at the display scales where whole pixels place them differently.
                foreach (double at in new[] { 1, 1.25, 1.75, 2 })
                {
                    await LyricShot($"local-lyrics-light-{at * 100:0}", home, ["kg", "kw"], SettingsTheme.Light, null, folders, scale: at);
                    await LyricShot($"local-lyrics-typed-{at * 100:0}", home, ["kg", "kw"], SettingsTheme.Light, (library, window) => Search(window, "周杰伦"), folders, scale: at);
                }
                await LyricShot("local-lyrics-reading", home, ["kg", "kw", "qq"], SettingsTheme.Dark, (library, window) =>
                {
                    Folder(library, 0, LocalFolderState.Reading, done: 23, total: 67);
                    Folder(library, 1, LocalFolderState.Waiting); Folder(library, 2, LocalFolderState.Waiting);
                }, folders);
                await LyricShot("local-lyrics-drive", home, ["kg", "kw", "drive"], SettingsTheme.Dark, (library, window) =>
                    Folder(library, 2, LocalFolderState.Looking, looked: 214880), folders);
                await LyricShot("local-lyrics-trouble", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Light, Trouble, folders);
                await LyricShot("local-lyrics-search", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Dark, (library, window) => Search(window, "周杰伦"), folders);
                await LyricShot("local-lyrics-nothing", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Light, (library, window) => Search(window, "不存在的歌"), folders);
                await LyricShot("local-lyrics-folder", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Dark, (library, window) =>
                    { PageField(window, "Folder", folders["kw"]); Refresh(window); }, folders);
                await LyricShot("local-lyrics-remove", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Light, (library, window) =>
                    { PageField(window, "Removing", folders["kg"]); Refresh(window); }, folders);
                await LyricShot("local-lyrics-note", home, ["kg", "kw"], SettingsTheme.Dark, (library, window) =>
                    { PageField(window, "Note", @"D:\KuGou\Lyric\Backup 已包含在 D:\KuGou\Lyric 中，没有重复添加。"); Refresh(window); }, folders);
                await LyricShot("local-lyrics-narrow", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Dark, Trouble, folders, width: 840);
                await LyricShot("local-lyrics-menu", home, ["kg", "kw", "qq", "ex"], SettingsTheme.Dark, null, folders, menu: true);
            }
        }
        finally
        {
            Loc.Use(language);
            try { Directory.Delete(home, true); } catch (IOException) { }
        }

        static void Trouble(LocalLyricsLibrary library, SettingsWindow window)
        {
            Folder(library, 1, LocalFolderState.Missing);
            Folder(library, 2, LocalFolderState.Denied);
            Folder(library, 3, LocalFolderState.Ready, watched: false);
        }
    }

    private static void Folder(LocalLyricsLibrary library, int index, LocalFolderState state, int done = 0, int total = 0, long looked = 0, bool watched = true)
    {
        var list = (System.Collections.IList)Program.Field(library, "_folders")!;
        var folder = list[index]!;
        Program.SetField(folder, "State", state); Program.SetField(folder, "Done", done); Program.SetField(folder, "Total", total);
        Program.SetField(folder, "Looked", looked); Program.SetField(folder, "Watched", watched);
    }

    private static void PageField(SettingsWindow window, string name, object? value) => Program.SetField(Program.Field(window, "_lyricPage")!, name, value);
    private static void Refresh(SettingsWindow window) => Program.Call(window, "RefreshLyricPage", [typeof(bool), typeof(bool)], true, true);
    private static void Search(SettingsWindow window, string words)
    {
        var page = Program.Field(window, "_lyricPage")!;
        var list = (FrameworkElement)Program.Field(page, "ListHost")!;
        // The search box is the first text box on the page.
        DependencyObject node = list;
        while (VisualTreeHelper.GetParent(node) is { } parent) node = parent;
        if (FindText(node) is { } box) box.Text = words;
        static TextBox? FindText(DependencyObject parent)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is TextBox box) return box;
                if (FindText(child) is { } found) return found;
            }
            return null;
        }
    }

    // Writes the index for the folders named, loads a library from it and renders the page; touch changes it once laid out.
    private async Task LyricShot(string name, string home, string[] shown, SettingsTheme theme, Action<LocalLyricsLibrary, SettingsWindow>? touch,
        Dictionary<string, string>? folders = null, bool tips = false, bool menu = false, double width = 960, double scale = 1.5)
    {
        const double height = 780;
        string file = Path.Combine(home, name + ".json");
        using (var stream = File.Create(file))
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteNumber("v", 1);
            json.WriteStartArray("folders");
            foreach (string key in shown) json.WriteStringValue(folders![key]);
            json.WriteEndArray();
            json.WriteStartArray("files");
            int seq = 0;
            foreach (var song in LyricSongs.Where(song => shown.Contains(song.Folder)))
            {
                json.WriteStartArray();
                json.WriteStringValue(Path.Combine(folders![song.Folder], song.File)); json.WriteStringValue(song.Title); json.WriteStringValue(song.Artist); json.WriteStringValue(song.Album);
                json.WriteNumberValue(0); json.WriteNumberValue((int)song.Kind); json.WriteNumberValue(4096); json.WriteNumberValue(0); json.WriteNumberValue(++seq);
                json.WriteEndArray();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        using var library = new LocalLyricsLibrary(file, _ => null, watch: false);
        library.Start(TimeSpan.FromHours(1)); library.WaitIdle();
        Program.SetProperty(app, "LocalLyrics", library);
        _settings.Theme = theme;
        var window = new SettingsWindow(app);
        window.ShowPage(25); // SettingsWindow.LocalLyricsPage
        var root = window.RootVisual;
        var resources = window.Resources; window.Content = null; root.Resources = resources;
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
        await Settle(); root.UpdateLayout();
        if (touch is not null) { touch(library, window); Program.Call(window, "RefreshLyricPage", [typeof(bool), typeof(bool)], true, true); await Settle(); root.UpdateLayout(); }
        await Settle(); root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        if (tips) HelpTips(root, name);
        // Where each part of each row sits against the row's middle (AlignmentCheck), in <name>-align.txt.
        await Align(name, root, root, summary: false);
        if (menu)
        {
            var song = library.Songs.First(song => song.Files.Count > 1);
            var context = (ContextMenu)Program.Call(window, "LyricSongMenu", [typeof(Button), typeof(LocalLyricSong)], new Button(), song)!;
            var items = context.Items.OfType<FrameworkElement>().ToList();
            context.Items.Clear();
            var rows = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            foreach (var item in items) rows.Children.Add(item);
            var frame = new Border { Child = rows, Background = (Brush)context.Resources["MenuSurface"], BorderBrush = (Brush)context.Resources["MenuEdge"], BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4) };
            var holder = new Border { Child = frame, Padding = new Thickness(12), Background = new SolidColorBrush(theme == SettingsTheme.Dark ? Color.FromRgb(0x14, 0x14, 0x16) : Color.FromRgb(0xFC, 0xFC, 0xFD)), UseLayoutRounding = true };
            foreach (var key in context.Resources.Keys) holder.Resources[key] = context.Resources[key];
            holder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); holder.Arrange(new Rect(holder.DesiredSize));
            await Settle();
            holder.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); holder.Arrange(new Rect(holder.DesiredSize));
            await Settle(); holder.UpdateLayout();
            var shot = new RenderTargetBitmap((int)Math.Ceiling(holder.ActualWidth * scale), (int)Math.Ceiling(holder.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            shot.Render(holder); shot.Freeze();
            Write(shot, Path.Combine(output, name + "-popup.png"));
        }
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }
    }
}
