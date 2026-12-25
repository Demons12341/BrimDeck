using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace BrimDeck;

// A drawn mark (a tick, a cross) before a text that may wrap, its middle on the middle of the first line's letters as the screen
// draws them. The letters stand on a baseline rounded to the nearest whole device pixel (BrowserRaster); their middle lies the
// height CompactText measures for their kind above it (Chinese by "国中永", other text by its capitals), as the collapsed row
// centres its words. The mark is placed to the fraction of a pixel, so its middle is that point exactly; its strokes are drawn
// smooth, not on whole pixels. The text's top must lie on a whole device pixel, as in a window with UseLayoutRounding.
//
// For a single-line status, centre both parts in the row. Measure the exact word, since short labels like "已安装"
// can differ from the sample, and keep the mark's size unchanged across states.
internal sealed class MarkedLine : Panel
{
    // Equal-width status changes (已启用 → 未安装) can leave the child's desired size unchanged.
    // In that case WPF would skip this panel's layout even though the ink has moved.
    private static readonly DependencyProperty WordsProperty = DependencyProperty.Register("Words", typeof(string), typeof(MarkedLine),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure));

    private readonly FrameworkElement _mark;
    private readonly TextBlock _text;
    private readonly double _gap;
    private double _firstLineTop;

    public MarkedLine(FrameworkElement mark, TextBlock text, double gap)
    {
        _mark = mark; _text = text; _gap = gap;
        mark.VerticalAlignment = VerticalAlignment.Top; mark.UseLayoutRounding = false; mark.SnapsToDevicePixels = false;
        Children.Add(mark); Children.Add(text);
        SetBinding(WordsProperty, new Binding(nameof(TextBlock.Text)) { Source = text, Mode = BindingMode.OneWay });
    }

    protected override Size MeasureOverride(Size available)
    {
        _mark.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = _mark.DesiredSize.Width + _gap;
        _text.Measure(new Size(Math.Max(0, available.Width - left), double.PositiveInfinity));
        _firstLineTop = _text.TextWrapping == TextWrapping.NoWrap ? 0 : FirstLineMiddle() - _mark.DesiredSize.Height / 2;
        return new Size(left + _text.DesiredSize.Width, Math.Max(Math.Max(0, _firstLineTop) + _mark.DesiredSize.Height, _text.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double left = _mark.DesiredSize.Width + _gap;
        // A mark taller than the first line would start above the panel: the panel then starts with the mark, and the text below it.
        double markTop = _firstLineTop, shift = Math.Max(0, -markTop);
        if (_text.TextWrapping == TextWrapping.NoWrap)
        {
            double pixels = UI.PixelsPerDip(this);
            double middle = StepLine.Middle(_text, pixels);
            shift = Math.Round((final.Height / 2 - middle) * pixels) / pixels;
            markTop = middle - _mark.DesiredSize.Height / 2;
        }
        _text.Arrange(new Rect(left, shift, Math.Max(0, final.Width - left), _text.DesiredSize.Height));
        _mark.Arrange(new Rect(0, markTop + shift, _mark.DesiredSize.Width, _mark.DesiredSize.Height));
        return final;
    }

    // The middle of the first line's letters below the text's top, in DIPs.
    private double FirstLineMiddle() => LetterMiddle(_text, UI.PixelsPerDip(this));

    // The middle of the first line's letters below text's top as BrowserLabel draws them at pixels device pixels per DIP, in DIPs;
    // the text's top on a whole device pixel. Also for words centred beside a heading (InkCentredText.Band).
    internal static double LetterMiddle(TextBlock block, double pixels)
    {
        var face = new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch);
        string text = block.Text.Length > 0 ? block.Text : "国";
        var line = new FormattedText(text, CultureInfo.CurrentUICulture, block.FlowDirection, face, block.FontSize, Brushes.Black, null,
            TextOptions.GetTextFormattingMode(block), pixels);
        double own = double.IsFinite(block.LineHeight) ? FixedLineBaseline(block, text, pixels) : line.Baseline;
        double baseline = Math.Floor(own * pixels + .5) / pixels;
        var kind = CompactText.Wide(text) ? InkKind.Wide : InkKind.Letters;
        return block.Padding.Top + baseline - CompactText.InkRise(face, block.FontSize, kind, pixels);
    }

    // The first line's baseline in block's fixed line height, which is not the font's own. Laid out as one line apart from block:
    // TextBlock.BaselineOffset of a text of several lines is the last line's.
    private static double FixedLineBaseline(TextBlock block, string text, double pixels)
    {
        var line = new TextBlock { Text = text.Split('\r', '\n')[0], FontFamily = block.FontFamily, FontSize = block.FontSize, FontWeight = block.FontWeight, FontStyle = block.FontStyle,
            FontStretch = block.FontStretch, LineHeight = block.LineHeight, LineStackingStrategy = block.LineStackingStrategy, UseLayoutRounding = block.UseLayoutRounding };
        TextOptions.SetTextFormattingMode(line, TextOptions.GetTextFormattingMode(block));
        VisualTreeHelper.SetRootDpi(line, new DpiScale(pixels, pixels));
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return line.BaselineOffset;
    }

    // Moved to a screen at another scale, the letters fall on other pixels.
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();
}

// A drawn mark in a row of a table (an arrow, a dash) with its middle on the middle of the letters of the row's words, which stand in
// another cell: the words are centred by their line box, in which the letters sit low, so a mark centred in the row stood a pixel
// above them. words: laid out before this in the same row, which this fills from top to bottom. letters: a text as the words are
// drawn, which says where in their box the letters are.
internal sealed class RowMark : Decorator
{
    private readonly FrameworkElement _words;
    private readonly TextBlock _letters;

    public RowMark(FrameworkElement mark, FrameworkElement words, TextBlock letters)
    {
        _words = words; _letters = letters;
        mark.VerticalAlignment = VerticalAlignment.Top; mark.UseLayoutRounding = false;
        Child = mark;
    }

    protected override Size ArrangeOverride(Size final)
    {
        double middle = VisualTreeHelper.GetOffset(_words).Y + MarkedLine.LetterMiddle(_letters, UI.PixelsPerDip(this));
        Child.Arrange(new Rect(0, middle - Child.DesiredSize.Height / 2, final.Width, Child.DesiredSize.Height));
        return final;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateArrange();
}
