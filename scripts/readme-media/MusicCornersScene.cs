using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The music page's rounded parts, which have the panel's corners (SmoothBorder.cs): the cover where each layout puts it, the
// gesture's label, the seek bar's time and the volume's bubble, and the cover of a track change on the island. Each page as it
// is, and a sheet with the parts enlarged. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task MusicCornersScene()
    {
        _settings.Animations = false;
        var layoutBefore = _settings.MusicLyricsLayout;
        var parts = new List<(string Label, BitmapSource Picture)>();
        void Part(string label, FrameworkElement element, double zoom)
        {
            var size = element.RenderSize;
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
                drawing.DrawRectangle(new VisualBrush(element) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect((Point)VisualTreeHelper.GetOffset(element), size) }, null, new Rect(size));
            var picture = new RenderTargetBitmap((int)Math.Ceiling(size.Width * zoom), (int)Math.Ceiling(size.Height * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
            picture.Render(visual); picture.Freeze();
            parts.Add(($"{label}  {size.Width:0.#} x {size.Height:0.#}", picture));
        }
        FrameworkElement PageCover() => Descendants(_deck).OfType<Border>().First(b => System.Windows.Automation.AutomationProperties.GetName(b) == Loc.T("专辑封面", "Album cover") && b.IsVisible);

        SelectPage(DeckPage.Music);
        _deck.SetExpanded(true, true);
        foreach (var (name, layout, width, height) in new[]
        {
            ("stacked", MusicLyricsLayout.Stacked, 760d, 300d), ("stacked-small", MusicLyricsLayout.Stacked, 440d, 140d),
            ("columns-above", MusicLyricsLayout.Columns, 900d, 350d), ("columns-beside", MusicLyricsLayout.Columns, 600d, 200d)
        })
        {
            _settings.MusicLyricsLayout = layout; _settings.MusicWidth = width; _settings.MusicHeight = height; Refresh();
            await Save($"music-corners-{name}", 1.5);
            Part("Cover, " + name, PageCover(), 3);
        }
        var seek = Descendants(_deck).OfType<Slider>().First(s => s.GetType().Name == "MusicSeekSlider" && s.IsVisible);
        Program.SetProperty(seek, "BubbleVisible", Visibility.Visible); Program.SetProperty(seek, "BubbleText", "1:23"); Program.SetProperty(seek, "BubbleX", 120d);
        Program.Call(_deck, "FlashGestureLabel", [typeof(string), typeof(bool)], Loc.T("音量 45%", "Volume 45%"), false);
        await Save("music-corners-bubbles", 1.5);
        Part("Seek time", (FrameworkElement)seek.Template.FindName("TimeBubble", seek), 6);
        Part("Gesture", ((Canvas)_deck.FindName("GestureLayer")).Children.OfType<Border>().First(), 6);
        Program.Call(_deck, "BuildVolumeLever", []);
        var lever = (FrameworkElement)Program.Field(_deck, "_volumeStack")!;
        lever.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); lever.Arrange(new Rect(lever.DesiredSize)); lever.UpdateLayout();
        Part("Volume", lever, 3);

        // The sources' menu, laid out without being opened: with one source and with two, the last one under the pointer.
        foreach (var (width, height, sources) in new[] { (440d, 140d, 1), (600d, 200d, 1), (760d, 300d, 2), (1200d, 400d, 2) })
        {
            _settings.MusicWidth = width; _settings.MusicHeight = height;
            Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], _track, sources == 1 ? new List<MediaTrack> { _track } : new List<MediaTrack> { _track, _other }, _cover, false);
            Refresh(); await Settle();
            var menu = (ContextMenu)Program.Call(_deck, "BuildSourceMenu", [])!;
            Program.Call(_deck, "ResizeSourceMenu", [typeof(Button), typeof(ContextMenu)], _deck.FindName("MediaSourceButton"), menu);
            void Lay() { menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout(); }
            Lay();
            var rows = menu.Items.OfType<MenuItem>().ToList();
            rows[^1].SetValue((DependencyPropertyKey)typeof(MenuItem).GetField("IsHighlightedPropertyKey", Program.Any)!.GetValue(null)!, true);
            Lay(); await Settle();
            Rect Box(MenuItem row) { var fill = (FrameworkElement)row.Template.FindName("Chrome", row); return fill.TransformToAncestor(menu).TransformBounds(new Rect(fill.RenderSize)); }
            Rect first = Box(rows[0]), last = Box(rows[^1]);
            Console.WriteLine(FormattableString.Invariant($"menu {width}x{height}, {sources}: left {first.Left:0.##}, top {first.Top:0.##}, right {menu.ActualWidth - last.Right:0.##}, bottom {menu.ActualHeight - last.Bottom:0.##}, row {last.Height:0.##}"));
            Part($"Sources, {width}x{height}", menu, 3);
        }
        Program.Call(_deck, "ApplyMediaUpdate", [typeof(MediaTrack), typeof(IReadOnlyList<MediaTrack>), typeof(BitmapSource), typeof(bool)], _track, new List<MediaTrack> { _track, _other }, _cover, false);

        // A track change on the island: the notice laid out as it lays itself out; its window is never shown.
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        _deck.SetExpanded(false, true); await Settle();
        var window = (Window)Activator.CreateInstance(Type.GetType("BrimDeck.IslandNotice, BrimDeck")!, Program.Any, null, [_deck, app], null)!;
        var payload = Activator.CreateInstance(Type.GetType("BrimDeck.TrackNoticeContent, BrimDeck")!, _track.Title, _track.Artist, _cover)!;
        Program.SetField(window, "_item", new AttentionItem { Lane = "main", Kind = AttentionKind.Track, Key = "track", Payload = payload, Level = NoticeLevel.Plain, Duration = TimeSpan.FromSeconds(6) });
        Program.Call(window, "Layout", [typeof(bool)], false); Program.Call(window, "Dress", []); Program.Call(window, "BuildContent", []); Program.Call(window, "KeepAt", [typeof(double)], 3d);
        var stage = (FrameworkElement)window.Content;
        var room = new Size(window.Width, window.Height);
        stage.Measure(room); stage.Arrange(new Rect(room)); stage.UpdateLayout();
        Part("Track change", stage, 3);
        var plate = Descendants(stage).OfType<Image>().First(i => ReferenceEquals(i.Source, _cover));
        Part("Track change, cover", (FrameworkElement)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(plate)), 8);
        window.Close();

        double x = 20, top = 20, row = 0; var sheet = new DrawingVisual();
        using (var drawing = sheet.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x5A, 0x60, 0x6A)), null, new Rect(0, 0, 1800, 1800));
            foreach (var (label, picture) in parts)
            {
                if (x + picture.PixelWidth > 1780) { x = 20; top += row + 50; row = 0; }
                drawing.DrawText(new FormattedText(label, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, Brushes.White, 1), new Point(x, top));
                drawing.DrawImage(picture, new Rect(x, top + 26, picture.PixelWidth, picture.PixelHeight));
                x += Math.Max(picture.PixelWidth, 220) + 30; row = Math.Max(row, picture.PixelHeight);
            }
        }
        var all = new RenderTargetBitmap(1800, (int)Math.Min(1800, top + row + 50), 96, 96, PixelFormats.Pbgra32);
        all.Render(sheet); all.Freeze();
        Write(all, Path.Combine(output, "music-corners-parts.png"));
        _settings.MusicLyricsLayout = layoutBefore; _settings.MusicWidth = MusicReadmeWidth; _settings.MusicHeight = MusicReadmeHeight; Refresh();
    }
}
