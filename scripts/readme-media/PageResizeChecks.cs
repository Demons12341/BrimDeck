using System.Windows;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    // Inspect the first layout of each drag frame, before queued seek updates or text fades can hide a blank frame.
    private async Task CheckPageResize()
    {
        _settings.Animations = _settings.LyricsEnabled = _settings.MusicPageCover = true;
        _settings.MusicBackdrop = MusicBackdrop.Cover;
        _settings.MusicLyricsTranslation = true;
        Refresh();
        _deck.SetExpanded(true, true);
        var leaving = (Panel)_deck.FindName("LeavingContent");
        var apply = typeof(MainWindow).GetMethod("ApplyResize", Program.Any)!.CreateDelegate<Action<double, double>>(_deck);
        foreach (var page in new[] { DeckPage.Music, DeckPage.Usage })
        {
            SelectPage(page);
            await Task.Delay(600);
            var panel = (Panel)_deck.FindName(page == DeckPage.Music ? "MusicContent" : "UsageContent");
            Program.Call(_deck, "BeginResize", [typeof(bool)], false);
            Program.SetField(_deck, "_resizeEdge", ResizeEdges.Right | ResizeEdges.Bottom);
            try
            {
                foreach (var layout in Enum.GetValues<MusicLyricsLayout>())
                {
                    _settings.MusicLyricsLayout = layout;
                    // Cross layout steps in both directions. Include a frame where the surface has
                    // already shrunk but the next full layout is still waiting for its 40 ms interval.
                    foreach (var (width, height, rebuild) in new[] { (900, 380, true), (860, 326, false),
                        (440, 140, true), (580, 220, true), (760, 320, true) })
                    {
                        long now = Environment.TickCount64;
                        Program.SetField(_deck, "_resizeRendered", rebuild ? 0L : now);
                        Program.SetField(_deck, "_pageFrameTick", now);
                        Program.SetField(_deck, "_seekSetTick", now);
                        apply(width, height);
                        _stage.UpdateLayout();
                        string frame = $"{page} {layout} {width}x{height}";
                        if (leaving.Children.Count != 0 || panel.Opacity < 1)
                            throw new InvalidOperationException($"Overlapping layouts during resize: {frame}");
                        foreach (var text in Descendants<BrowserLabel>(panel))
                            if (text.IsVisible && text.ActualWidth > 0 && text.ActualHeight > 0 && text.Text.Length > 0 &&
                                !(bool)Program.GetProperty(text, "IsPainted")!)
                                throw new InvalidOperationException($"Missing text during resize: {frame} {text.Text}");
                        if (page != DeckPage.Music) continue;
                        if (Program.Field(_deck, "_musicSeek") is not Slider { Value: > 0 } ||
                            Program.Field(_deck, "_musicElapsed") is not TextBlock { Text.Length: > 0 })
                            throw new InvalidOperationException($"Empty timeline during playback: {frame}");
                        var buttons = (Canvas)Program.Field(_deck, "_musicControls")!;
                        if (buttons.TranslatePoint(new Point(0, buttons.ActualHeight), panel).Y > panel.ActualHeight + 1)
                            throw new InvalidOperationException($"Transport clipped during resize: {frame}");
                    }
                    if (page == DeckPage.Usage) break;
                }
            }
            finally
            {
                Program.SetField(_deck, "_resizeEdge", ResizeEdges.None);
                Program.SetField(_deck, "_resizeChanged", false);
            }
            Console.WriteLine($"PASS: {page} resize");
        }
    }
}
