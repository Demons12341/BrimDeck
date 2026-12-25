using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

// A one-line text placed so that its letters, as the screen draws them, are centred in the height this element is given. A
// TextBlock centres its line box, which holds the font's ascent and descent: with the panel font, Chinese drawn from Microsoft
// YaHei UI sat about 1 DIP below the middle of an 11.5 line, and other fonts the user may choose sit higher or lower by their
// own amounts. Where the letters land also depends on the display scale, since glyphs snap to device pixels, and fonts such
// as SimSun draw small sizes from bitmaps rather than from their outlines. So, as CapDot does, the text is drawn once at the
// scale in use and its ink measured: Chinese text by its own ink, other text by the centre of its capitals (an "H"), so
// that descenders do not lift it. The text is placed on whole device pixels, where the measurement was made.
//
// The ink is measured as it is seen: a row at the top or bottom that holds only a few pixels, such as the tips of the hooks
// in "时" and "除", counts for as much of a row as its ink is of a usual row's. Counted fully, those tips made "退出时清除" sit
// half a pixel high. And where the room left above and below the letters is an odd number of pixels, no whole-pixel place
// centres them, so the label they sit in (FitHeight) is made one pixel taller. A label that shows one of several words keeps
// one height for all of them, the one that leaves the word furthest from the middle nearest it, so it does not change size
// when its words change.
internal sealed class InkCentredText : FrameworkElement
{
    private static readonly Dictionary<(string Text, string Font, double Size, int Weight, bool Italic, TextFormattingMode Mode, double Pixels, bool Whole), (double Top, double Bottom)> Spans = [];
    private readonly TextBlock _text;
    private FrameworkElement? _box;
    private double _boxHeight;
    private string[] _boxWords = [];

    public InkCentredText(TextBlock text)
    {
        _text = text;
        AddVisualChild(text);
        AddLogicalChild(text);
        IsVisibleChanged += (_, _) => FitBox();
    }

    public TextBlock Text => _text;

    // When set, the first line's letters are centred in a band this tall at the top, and text that wraps goes on below it: for
    // a line of words beside a heading or a button of this height. Unset, the letters are centred in the height given. In a
    // band the letters are measured as BrowserLabel draws them (MarkedLine.LetterMiddle), not from a TextBlock drawn by WPF,
    // whose Chinese at 11.5 lay 1 DIP lower than BrowserLabel's: the words in a band all go by that one measure.
    public double Band { get; init; } = double.NaN;

    // Centred by all that is seen of the letters, from the highest row any of them reaches to the lowest, not by the rows as they
    // weigh: in a switch's chosen fill, which is little taller than the words, "小时" weighed had 6 pixels above it and 8 below.
    public bool Whole { get; init; }

    // In a band: where the room above and below the letters is an odd number of pixels, the letters go half a pixel up rather than down (as
    // LetterBox's do): for words in a row whose height is fixed, so that no word in it sits low.
    public bool HalfUp { get; init; }

    // In a band: another text in a band whose letters these line up with, a heading beside them. Each text alone lands on
    // whole device pixels, and two texts of different sizes centred apart came out up to a pixel from each other; so after
    // layout these letters are moved to the whole pixel nearest the partner's middle as drawn, at most two pixels either way.
    public InkCentredText? Partner
    {
        get => _partner;
        set
        {
            if (_partner is null && value is not null)
            {
                Loaded += (_, _) => { LayoutUpdated -= Follow; LayoutUpdated += Follow; };
                Unloaded += (_, _) => LayoutUpdated -= Follow;
            }
            _partner = value;
        }
    }
    private InkCentredText? _partner;
    private double _nudge;
    private (string Text, string Font, double Size, double Pixels, double Middle) _middle;

    // The middle of the first line's letters as drawn, below the text's top (MarkedLine.LetterMiddle), kept for the layout passes.
    private double LetterMiddle(double pixels)
    {
        if (_middle.Text != _text.Text || _middle.Font != _text.FontFamily.Source || _middle.Size != _text.FontSize || _middle.Pixels != pixels)
            _middle = (_text.Text, _text.FontFamily.Source, _text.FontSize, pixels, MarkedLine.LetterMiddle(_text, pixels));
        return _middle.Middle;
    }

    // Where the middle of these letters lies in another element's space, for a mark set beside them.
    internal double LetterMiddleIn(Visual other) => _text.TransformToVisual(other).Transform(new Point(0, LetterMiddle(UI.PixelsPerDip(this)))).Y;

    private void Follow(object? sender, EventArgs e)
    {
        if (_partner is not { IsVisible: true } || !IsVisible || !double.IsFinite(Band)) return;
        double pixels = UI.PixelsPerDip(this);
        double want = _partner._text.TransformToVisual(_text).Transform(new Point(0, _partner.LetterMiddle(pixels))).Y;
        int shift = (int)Math.Floor((want - LetterMiddle(pixels)) * pixels + .5);
        double nudge = Math.Clamp((int)Math.Round(_nudge * pixels) + shift, -2, 2) / pixels;
        if (Math.Abs(nudge - _nudge) < 1e-6) return;
        _nudge = nudge;
        InvalidateMeasure();
    }

    // box, the label these words are centred in, is height tall, or one device pixel taller where that leaves the letters nearer
    // the middle. words are everything the label may show (in this font), these words among them, and they all decide its
    // height; words laid out but hidden leave it alone.
    public void FitHeight(FrameworkElement box, double height, params string[] words)
    {
        _box = box;
        _boxHeight = height;
        _boxWords = words;
        FitBox();
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _text;
    protected override IEnumerator LogicalChildren => new object[] { _text }.GetEnumerator();

    protected override Size MeasureOverride(Size available)
    {
        // ArrangeOverride shifts the line box to center its ink; keep the full
        // natural line height so WPF does not clip descenders at the slot height.
        _text.Measure(new Size(available.Width, double.PositiveInfinity));
        // Moved up, the text keeps its full height: the last line then has as much room under it as the first has above it.
        if (double.IsFinite(Band)) return new Size(_text.DesiredSize.Width, Math.Max(Band, Math.Max(0, BandTop()) + _text.DesiredSize.Height));
        return new Size(_text.DesiredSize.Width, Math.Min(available.Height, _text.DesiredSize.Height));
    }

    private double BandTop()
    {
        double pixels = UI.PixelsPerDip(this);
        if (HalfUp) return Math.Ceiling(Math.Round((Band / 2 - LetterMiddle(pixels)) * pixels, 3) - .5) / pixels + _nudge;
        // Halves round down the page alike for every text in the band; rounding them to even put words whose middles lie a
        // whole pixel apart on different pixels.
        return Math.Floor((Band / 2 - LetterMiddle(pixels)) * pixels + .5) / pixels + _nudge;
    }

    protected override Size ArrangeOverride(Size size)
    {
        FitBox();
        double pixels = UI.PixelsPerDip(this), height = _text.DesiredSize.Height;
        var (inkTop, inkBottom) = InkSpan(_text, _text.Text, pixels, whole: Whole);
        double top = double.IsFinite(Band) ? BandTop() : Math.Round((size.Height - inkTop - inkBottom) / 2 * pixels) / pixels;
        _text.Arrange(new Rect(0, top, size.Width, height));
        return size;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { FitBox(); InvalidateArrange(); }

    // The box is as tall as asked or one pixel taller, whichever leaves the room above and below the letters nearer a whole
    // number of pixels on each side, for the word that comes out worst. The words fill the box but for its border, the same
    // width at the top and the bottom.
    private void FitBox()
    {
        if (_box is null || Visibility != Visibility.Visible) return;
        double pixels = UI.PixelsPerDip(this);
        if (pixels <= 0) return;
        var inks = _boxWords.Append(_text.Text).Select(word => InkSpan(_text, word, pixels, whole: Whole)).Select(span => (span.Bottom - span.Top) * pixels).ToArray();
        int asked = (int)Math.Round(_boxHeight * pixels);
        double Off(int box) => inks.Max(ink => { double side = (box - ink) / 2; return Math.Abs(side - Math.Round(side)); });
        double height = (Off(asked + 1) < Off(asked) - .05 ? asked + 1 : asked) / pixels;
        if (Math.Abs(_box.Height - height) > 1e-6) _box.Height = height;
    }

    internal static (double Top, double Bottom) InkSpan(TextBlock text, double pixels) => InkSpan(text, text.Text, pixels);

    // Where word's letters start and end below the top of its line when drawn in text's font at pixels device pixels per DIP,
    // in DIP. Each row of the drawing weighs its ink against the usual row's (the median of the rows with ink), at most fully;
    // the rows at either end that weigh less than fully are counted as that much of a row. The line is the
    // font's own, not a fixed LineHeight. whole: as Whole says.
    internal static (double Top, double Bottom) InkSpan(TextBlock text, string word, double pixels, bool whole = false)
    {
        string probeText = word.Any(IsChinese) ? word : "H";
        var mode = TextOptions.GetTextFormattingMode(text);
        var key = (probeText, text.FontFamily.Source, text.FontSize, text.FontWeight.ToOpenTypeWeight(), text.FontStyle != FontStyles.Normal, mode, pixels, whole);
        if (Spans.TryGetValue(key, out var span)) return span;
        var probe = new TextBlock { Text = probeText, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight, FontStyle = text.FontStyle,
            Foreground = Brushes.White, UseLayoutRounding = true };
        TextOptions.SetTextFormattingMode(probe, mode);
        VisualTreeHelper.SetRootDpi(probe, new DpiScale(pixels, pixels));
        probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        probe.Arrange(new Rect(probe.DesiredSize));
        span = Ink(probe, pixels, whole);
        if (Spans.Count > 64) Spans.Clear();
        Spans[key] = span;
        return span;
    }

    // Where the ink of an element laid out at pixels device pixels per DIP starts and ends below its top, in DIP, its rows weighed
    // as InkSpan says. Also for a text box's own line (LetterBox), which is laid out unlike a TextBlock's.
    internal static (double Top, double Bottom) Ink(FrameworkElement probe, double pixels, bool whole = false)
    {
        int width = Math.Max(1, (int)Math.Ceiling(probe.ActualWidth * pixels)), height = Math.Max(1, (int)Math.Ceiling(probe.ActualHeight * pixels));
        var bitmap = new RenderTargetBitmap(width, height, 96 * pixels, 96 * pixels, PixelFormats.Pbgra32);
        bitmap.Render(probe);
        var bytes = new byte[width * height * 4];
        bitmap.CopyPixels(bytes, width * 4, 0);
        var rows = new double[height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) rows[y] += bytes[(y * width + x) * 4 + 3];
        if (whole)
        {
            // Each edge row counts for as much of a row as its brightest pixel is of the brightest there is.
            var peaks = Enumerable.Range(0, height).Select(y => Enumerable.Range(0, width).Max(x => (double)bytes[(y * width + x) * 4 + 3])).ToArray();
            double most = peaks.Max();
            if (most > 0)
            {
                int high = Array.FindIndex(peaks, peak => peak > 0), low = Array.FindLastIndex(peaks, peak => peak > 0);
                return ((high + 1 - peaks[high] / most) / pixels, (low + peaks[low] / most) / pixels);
            }
        }
        var inked = rows.Where(row => row > 0).Order().ToArray();
        if (inked.Length == 0) return (probe.ActualHeight / 2, probe.ActualHeight / 2);
        double usual = inked[inked.Length / 2];
        double Weight(int y) => Math.Min(1, rows[y] / usual);
        int first = Array.FindIndex(rows, row => row > 0), last = Array.FindLastIndex(rows, row => row > 0);
        double top = first, bottom = last + 1;
        for (int y = first; y <= last && Weight(y) < 1; y++) top += 1 - Weight(y);
        for (int y = last; y >= first && Weight(y) < 1; y--) bottom -= 1 - Weight(y);
        return top < bottom ? (top / pixels, bottom / pixels) : ((first + last + 1) / 2.0 / pixels, (first + last + 1) / 2.0 / pixels);
    }

    // CJK radicals, symbols and punctuation, kana, the unified ideographs, compatibility ideographs and full-width forms.
    internal static bool HasChinese(string text) => text.Any(IsChinese);
    private static bool IsChinese(char c) => c is >= '⺀' and <= '鿿' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';
}
