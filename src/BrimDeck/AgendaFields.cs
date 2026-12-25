using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using BrimDeck.Core;
using BrimDeck.Core.Agenda;

namespace BrimDeck;

// Drawing shared by the planner page and its fields: text at a fixed line height, stroked icons in a fixed 24 unit box (so they sit
// centred whatever their own bounds), and the theme's colors at a given opacity.
internal static class AgendaDraw
{
    public static TextBlock Words(string text, double size, double line, string color, FontWeight? weight = null, bool wrap = false)
    {
        var block = new BrowserLabel
        {
            Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal,
            LineHeight = line, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis
        };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }

    private static readonly ConcurrentDictionary<string, Geometry> IconCache = new(StringComparer.Ordinal);
    private static readonly ControlTemplate BareButtonTemplate = CreateBareTemplate(typeof(Button));
    internal static ControlTemplate CreateBareTemplate(Type targetType)
    {
        var template = new ControlTemplate(targetType) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        template.Seal();
        return template;
    }

    // A 24 unit drawing shown at size, stroked as the page switch's icons are.
    public static Viewbox Icon(string data, double size, string color, double stroke = 1.65)
    {
        var geometry = IconCache.GetOrAdd(data, static d => { var g = Geometry.Parse(d); g.Freeze(); return g; });
        var path = new Path { Data = geometry, Stroke = UI.Brush(color), StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(path);
        return new Viewbox { Width = size, Height = size, Child = canvas, IsHitTestVisible = false };
    }

    public static bool Within(DependencyObject node, DependencyObject ancestor)
    {
        for (var at = node; at is not null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (ReferenceEquals(at, ancestor)) return true;
        return false;
    }

    // The color at opacity times its own.
    public static string Tint(string color, double opacity)
    {
        var c = (Color)ColorConverter.ConvertFromString(color);
        return Color.FromArgb((byte)Math.Round(c.A * Math.Clamp(opacity, 0, 1)), c.R, c.G, c.B).ToString(CultureInfo.InvariantCulture);
    }

    // An opaque color share of the way from under to over: the block view's blocks, which the "now" line runs under.
    public static string Mix(string under, string over, double share)
    {
        var a = (Color)ColorConverter.ConvertFromString(under);
        var b = (Color)ColorConverter.ConvertFromString(over);
        byte Part(byte x, byte y) => (byte)Math.Round(x + (y - x) * share);
        return Color.FromRgb(Part(a.R, b.R), Part(a.G, b.G), Part(a.B, b.B)).ToString(CultureInfo.InvariantCulture);
    }

    public static double Width(string text, double size, FontWeight? weight = null)
        => new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(UI.PanelFont, FontStyles.Normal, weight ?? FontWeights.Normal, FontStretches.Normal),
            size, Brushes.White, 1).WidthIncludingTrailingWhitespace;

    // text cut to a width with an ellipsis. A text that fits whole may take a little more than a cut one.
    public static string Cut(string text, double size, double width)
    {
        if (Width(text, size) <= width + 3) return text;
        string shown = text;
        int[] starts = StringInfo.ParseCombiningCharacters(text);
        int count = starts.Length - 1;
        do shown = text[..starts[count]].TrimEnd() + "…"; while (Width(shown, size) > width && --count > 0);
        return shown;
    }

    // A button that draws only its content; hover and press are the caller's (paint gets over and down).
    public static Button Bare(object content, string name, Action click, Action<bool, bool>? paint = null)
    {
        var button = new Button
        {
            Content = content, Cursor = Cursors.Hand, Focusable = false, Background = Brushes.Transparent,
            Template = BareButtonTemplate
        };
        AutomationProperties.SetName(button, name);
        if (paint is not null)
        {
            Feedback.SetOwnHover(button, true);
            bool over = false, down = false;
            button.MouseEnter += (_, _) => paint(over = true, down);
            button.MouseLeave += (_, _) => paint(over = false, down = false);
            button.PreviewMouseLeftButtonDown += (_, _) => paint(over, down = true);
            button.PreviewMouseLeftButtonUp += (_, _) => paint(over, down = false);
        }
        button.Click += (_, e) => { e.Handled = true; click(); };
        button.MouseRightButtonUp += (_, e) => e.Handled = true;
        return button;
    }

    // A face with a fill that changes under the pointer. rest: its fill at rest, or transparent; hover: its fill under the pointer,
    // by default the hover fill on a bare face and the selected fill on a filled one. Pressed, it takes the pressed fill.
    public static Button Face(PanelLook look, FrameworkElement child, string name, Action click, double height, double radius, Thickness padding, string? rest = null, string? hover = null)
    {
        var face = new SmoothBorder { Height = height, CornerRadius = new CornerRadius(look.Corner(radius)), Padding = padding, Child = child, Background = rest is null ? Brushes.Transparent : UI.Brush(rest) };
        string over = hover ?? (rest is null ? look.Hex("hover") : look.FillSelected);
        var button = Bare(face, name, click, (on, down) =>
            face.Background = down ? UI.Brush(look.Hex("pressed")) : on ? UI.Brush(over) : rest is null ? Brushes.Transparent : UI.Brush(rest));
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .4;
        return button;
    }

    // A heading that opens something to choose from: its words, a small chevron, and a fill under the pointer that reaches inset past the
    // words, which stay where a plain heading's are (left: how far in those start). open: what it opens is showing.
    public static Button HeadButton(PanelLook look, string text, double size, string name, Action click, double left = 0, bool open = false)
    {
        const double inset = 5;
        var words = Label(text, size, look.Primary, FontWeights.SemiBold);
        words.Text.TextWrapping = TextWrapping.NoWrap;
        var chevron = Icon(Chevron, 11, look.Tertiary, 2.2);
        chevron.Margin = new Thickness(3, 1, 0, 0); chevron.VerticalAlignment = VerticalAlignment.Center;
        if (open) { chevron.RenderTransformOrigin = new Point(.5, .5); chevron.RenderTransform = new RotateTransform(180); }
        var line = new DockPanel();
        DockPanel.SetDock(chevron, Dock.Right);
        line.Children.Add(chevron); line.Children.Add(words);
        var button = Face(look, line, text + Loc.T("，", ", ") + name, click, 22, 6, new Thickness(inset, 0, 4, 0));
        button.ToolTip = name;
        button.HorizontalAlignment = HorizontalAlignment.Left; button.VerticalAlignment = VerticalAlignment.Center;
        button.Margin = new Thickness(left - inset, 0, 0, 0);
        return button;
    }

    // A small icon button (24 x 24, the icon at 14, as the panel's other icon buttons): the month's arrows, a strip's actions. A to-do's
    // delete button gives its own size: its row has 20 for it.
    public static Button IconButton(PanelLook look, string data, string name, Action click, double width = 24, double height = 24, double icon = 14)
    {
        var glyph = Icon(data, icon, look.Secondary);
        glyph.HorizontalAlignment = HorizontalAlignment.Center; glyph.VerticalAlignment = VerticalAlignment.Center;
        // In the exact middle, not moved to a whole pixel (CentredIcon).
        glyph.UseLayoutRounding = false;
        var grid = new Grid { Width = width, Children = { glyph } };
        var button = Face(look, grid, name, click, height, 6, new Thickness(0));
        button.ToolTip = name;
        return button;
    }

    // A capsule button of the forms (24 high): the fill (over the form's own), or the text color for the main one.
    public static Button Pill(PanelLook look, string text, Action click, bool main = false, bool danger = false)
    {
        string fill = main ? look.Primary : look.Fill;
        var label = Label(text, 12, main ? look.Hex("surface") : danger ? look.Hex("danger") : look.Primary, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new SmoothBorder { Height = 24, CornerRadius = new CornerRadius(look.Corner(12)), Padding = new Thickness(12, 0, 12, 0), Background = UI.Brush(fill), Child = label };
        label.FitHeight(face, 24);
        var button = Bare(face, text, click, (over, down) =>
        {
            if (main) face.Opacity = down ? .76 : over ? .88 : 1;
            else face.Background = UI.Brush(down ? look.Hex("pressed") : over ? look.FillSelected : fill);
        });
        button.IsEnabledChanged += (_, _) => { button.Opacity = button.IsEnabled ? 1 : .4; button.Cursor = button.IsEnabled ? Cursors.Hand : Cursors.Arrow; };
        return button;
    }

    // A button's words, centred top to bottom in the height they are given by their letters as drawn (InkCentredText), whatever
    // the font and display scale. Words centres its line box instead, and the panel font's Chinese sits about 1 DIP low in it.
    // The text keeps the font's own line height: InkCentredText measures the letters in that line. whole: InkCentredText.Whole.
    public static InkCentredText Label(string text, double size, string color, FontWeight? weight = null, bool whole = false)
    {
        var block = new BrowserLabel { Text = text, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(color), FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return new InkCentredText(block) { Whole = whole, VerticalAlignment = VerticalAlignment.Stretch };
    }

    // An icon beside a Label: centred top to bottom exactly, not moved to a whole device pixel, so that its middle meets the
    // middle of the label's letters at any display scale. The icons are drawn centred in their 24 unit box.
    public static Viewbox CentredIcon(string data, double size, string color)
    {
        var icon = Icon(data, size, color);
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.UseLayoutRounding = false;
        return icon;
    }

    // A label's box is height tall, or one device pixel taller where that leaves the letters exactly in its middle
    // (InkCentredText.FitHeight); words: everything the label may show.
    public static void Fit(Button button, InkCentredText label, double height, params string[] words)
    {
        if (button.Content is FrameworkElement face) label.FitHeight(face, height, words);
    }

    // A segmented switch: a track, and on it the chosen segment's fill. The other segments take no fill under the pointer; their
    // content turns brighter (brighten), so the switch reads as one control. The segments are equally wide, or each as wide as its
    // content with gap between them when fit (the notices page's source filter, whose words differ in length).
    //
    // Only the moving fill is a sibling. At rest the selected segment owns its background,
    // so BrowserLabel can composite the text against the real track and selection colours.
    public static Border Segments(PanelLook look, IReadOnlyList<Button> segments, int chosen, int? from, bool animate, bool fit = false, double gap = 0, bool live = false)
    {
        Panel row = fit ? new StackPanel { Orientation = Orientation.Horizontal } : new UniformGrid { Rows = 1 };
        for (int i = 0; i < segments.Count; i++)
        {
            if (fit && i > 0) segments[i].Margin = new Thickness(gap, 0, 0, 0);
            row.Children.Add(segments[i]);
        }
        var track = new SmoothClipBorder { Background = UI.Brush(look.Hex("switchFill")), CornerRadius = new CornerRadius(look.Corner(SegmentRadius + SegmentInset)), Padding = new Thickness(SegmentInset),
            VerticalAlignment = VerticalAlignment.Center };
        if (chosen < 0 || chosen >= segments.Count || segments[chosen].Content is not Border face)
        {
            track.Child = row;
            return track;
        }
        var selected = UI.Brush(look.FillSelected);
        if (!animate || from is not int was || was == chosen || was < 0 || was >= segments.Count)
        {
            face.Background = selected;
            track.Child = live ? new SegmentSlide(row, selected) : row;
            return track;
        }
        var slide = new SegmentSlide(row, selected);
        track.Child = slide;
        row.Loaded += Start;
        return track;

        void Start(object sender, RoutedEventArgs e)
        {
            row.Loaded -= Start;
            slide.Move(segments[was], segments[chosen]);
        }
    }

    // A live switch can redirect the same fill while it is moving. Keep the buttons laid out,
    // and give the selected face its own background again after the last move.
    internal sealed class SegmentSlide : Grid
    {
        private readonly Panel _row;
        private readonly Brush _selected;
        private readonly TranslateTransform _shift = new();
        private readonly ScaleTransform _scale = new();
        private readonly Border _fill;
        private int _move;

        public SegmentSlide(Panel row, Brush selected)
        {
            _row = row;
            _selected = selected;
            _fill = new SmoothBorder { Background = selected, HorizontalAlignment = HorizontalAlignment.Left,
                RenderTransform = new TransformGroup { Children = { _scale, _shift } }, IsHitTestVisible = false };
            Children.Add(row);
        }

        public void Move(Button source, Button target, Action? landed = null, bool animate = true)
        {
            int move = ++_move;
            var face = (Border)target.Content;
            ((Border)source.Content).Background = Brushes.Transparent;
            if (!animate || source.ActualWidth <= 0 || target.ActualWidth <= 0) { Finish(); return; }
            bool moving = _fill.Parent != null;
            double from = moving ? _shift.X : source.TranslatePoint(new Point(), _row).X;
            double width = moving ? _fill.Width * _scale.ScaleX : source.ActualWidth;
            double x = target.TranslatePoint(new Point(), _row).X;
            _fill.CornerRadius = face.CornerRadius;
            _fill.Width = target.ActualWidth;
            if (!moving) Children.Insert(0, _fill);
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scale.ScaleX = width / target.ActualWidth;
            Soft.Glide(_scale, ScaleTransform.ScaleXProperty, 1, true, Soft.Choose);
            var glide = Soft.Fade(from, x, Soft.Choose, Soft.Follow);
            glide.FillBehavior = FillBehavior.Stop;
            glide.Completed += (_, _) => Finish();
            _shift.X = x;
            _shift.BeginAnimation(TranslateTransform.XProperty, glide);
            BrowserLabel.RefreshBackground(_row);

            void Finish()
            {
                if (move != _move) return;
                Children.Remove(_fill);
                face.Background = _selected;
                BrowserLabel.RefreshBackground(_row);
                landed?.Invoke();
            }
        }
    }

    public static Button Segment(PanelLook look, FrameworkElement content, string name, bool on, Action click, Action<bool> brighten, double height, Thickness padding)
        => Segment(look, content, name, () => on, click, brighten, height, padding);

    public static Button Segment(PanelLook look, FrameworkElement content, string name, Func<bool> selected, Action click, Action<bool> brighten, double height, Thickness padding)
    {
        content.HorizontalAlignment = HorizontalAlignment.Center;
        var face = new SmoothBorder { Height = height, CornerRadius = new CornerRadius(look.Corner(SegmentRadius)), Padding = padding, Child = content, Background = Brushes.Transparent };
        var button = Bare(face, name, () => { if (!selected()) click(); }, (over, down) =>
        {
            if (selected()) return;
            brighten(over);
            face.Opacity = down ? .6 : 1;
        });
        if (selected()) button.Cursor = Cursors.Arrow;
        return button;
    }

    internal static void MarkSegment(Button button, bool selected)
    {
        button.Cursor = selected ? Cursors.Arrow : Cursors.Hand;
        AutomationProperties.SetItemStatus(button, selected ? Loc.T("已选中", "Selected") : "");
    }

    private const double SegmentRadius = 6, SegmentInset = 2;

    public const string Chevron = "m6 9 6 6 6-6", Left = "m15 18-6-6 6-6", Right = "m9 18 6-6-6-6", Plus = "M5 12h14M12 5v14";
    // A calendar, and a calendar with a clock ("转为日程").
    public const string Calendar = "M8 2v4M16 2v4M5 4h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM3 10h18";
    public const string CalendarClock = "M21 7.5V6a2 2 0 0 0-2-2H5a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h3.5M16 2v4M8 2v4M3 10h5M17.5 17.5 16 16.3V14M22 16a6 6 0 1 1-12 0 6 6 0 0 1 12 0z";
}

// The fields of the planner's forms, made to be used on any page of the panel: the planner's event form and to-do rows, and the
// notices page's form for adding a notice to the planner. Each draws from the panel's look and takes the keyboard through the
// panel's own typing (MainWindow.TakeKeyboardOnClick), passed in as keyboard: the panel does not hold the keyboard otherwise.
internal static class AgendaFields
{
    // A text box without a frame of its own: the caller's fill shows through; an accent ring while it has the keyboard when ring.
    public static TextBox Box(PanelLook look, Action<TextBox> keyboard, double size = 12.5, bool ring = true)
    {
        var frame = new FrameworkElementFactory(typeof(SmoothBorder), "Frame");
        // The fill has a border of its own around the frame: Border draws its fill inside its edge, which is there, seen or not, so
        // the fill stood 1.5 in from the fields without an edge above and below it. It holds the frame, rather than lying under it
        // in a Grid, where TextSurface would take it for something drawn over the ground and leave the words in grayscale.
        var ground = new FrameworkElementFactory(typeof(SmoothBorder));
        ground.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        ground.SetValue(Border.CornerRadiusProperty, new CornerRadius(look.Corner(8)));
        frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(look.Corner(8)));
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        host.SetValue(ScrollViewer.FocusableProperty, false);
        // Under the words, a layer for the selection's band where LetterBox draws it itself.
        var bands = new FrameworkElementFactory(typeof(ClipCanvas), "Bands");
        bands.SetValue(UIElement.IsHitTestVisibleProperty, false);
        bands.SetValue(UIElement.ClipToBoundsProperty, true);
        var layers = new FrameworkElementFactory(typeof(Grid));
        layers.AppendChild(bands);
        layers.AppendChild(host);
        frame.AppendChild(layers);
        ground.AppendChild(frame);
        var box = new LetterBox
        {
            Template = new ControlTemplate(typeof(TextBox)) { VisualTree = ground }, FontFamily = UI.PanelFont, FontSize = size, Foreground = UI.Brush(look.Primary),
            CaretBrush = UI.Brush(look.Primary), SelectionBrush = UI.Brush(look.Accent), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(0), Padding = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, FocusVisualStyle = null
        };
        InputMethod.SetIsInputMethodEnabled(box, true);
        if (ring)
        {
            box.BorderThickness = new Thickness(1.5);
            box.GotKeyboardFocus += (_, _) => box.BorderBrush = UI.Brush(look.Accent);
            box.LostKeyboardFocus += (_, _) => box.BorderBrush = Brushes.Transparent;
        }
        keyboard(box);
        return box;
    }

    // A hint for box, laid over it: a box like it (LetterBox, its template, font, line height, padding and frame) that only shows the words, so
    // they are where the typed words will be to the pixel at any display scale. It takes no pointer, focus or keyboard.
    public static TextBox Hint(TextBox box, string text, string color)
    {
        var hint = new LetterBox
        {
            Silent = true, Template = box.Template, Text = text, FontFamily = box.FontFamily, FontSize = box.FontSize, FontWeight = box.FontWeight, Foreground = UI.Brush(color),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, BorderThickness = box.BorderThickness, Padding = box.Padding, Margin = box.Margin,
            VerticalContentAlignment = box.VerticalContentAlignment, TextAlignment = box.TextAlignment, IsReadOnly = true, Focusable = false, IsTabStop = false,
            IsHitTestVisible = false, IsUndoEnabled = false, Sample = (box as LetterBox)?.Sample
        };
        TextBlock.SetLineHeight(hint, TextBlock.GetLineHeight(box)); TextBlock.SetLineStackingStrategy(hint, TextBlock.GetLineStackingStrategy(box));
        return hint;
    }

    // A time ("17:30"), typed or stepped by a quarter hour with the arrow keys or the wheel.
    public static AgendaTimeField Time(PanelLook look, Action<TextBox> keyboard, string name, bool endOfDay = false) => new(look, keyboard, name, endOfDay);

    // A day ("11月22日 ⌄") chosen on a month that opens under it.
    public static AgendaDateField Date(PanelLook look, string name) => new(look, name);

    private static readonly ControlTemplate ToggleTemplate = AgendaDraw.CreateBareTemplate(typeof(ToggleButton));
    private static readonly Geometry TickGeometry = CreateTickGeometry();
    private static Geometry CreateTickGeometry() { var g = Geometry.Parse("M3.6,7.2 L6,9.5 L10.4,4.7"); g.Freeze(); return g; }

    // The panel's check box: a 14 DIP rounded square, filled with a tick when checked.
    public static ToggleButton Check(PanelLook look, bool isChecked, string name)
    {
        var box = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(look.Corner(4)), BorderThickness = new Thickness(1.5) };
        var tick = new Path { Data = TickGeometry, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            Stroke = UI.Brush(look.Hex("surface")) };
        var face = new Grid { Width = 14, Height = 14, Background = Brushes.Transparent, Children = { box, new Canvas { Width = 14, Height = 14, Children = { tick } } } };
        var toggle = new ToggleButton { Content = face, Cursor = Cursors.Hand, Focusable = false, IsChecked = isChecked, VerticalAlignment = VerticalAlignment.Top,
            Template = ToggleTemplate };
        Feedback.SetOwnHover(toggle, true);
        bool over = false;
        void Paint()
        {
            bool on = toggle.IsChecked == true;
            string edge = over ? look.Secondary : look.Tertiary;
            box.BorderBrush = UI.Brush(edge);
            box.Background = on ? UI.Brush(edge) : Brushes.Transparent;
            tick.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }
        toggle.Checked += (_, _) => Paint(); toggle.Unchecked += (_, _) => Paint();
        toggle.MouseEnter += (_, _) => { over = true; Paint(); }; toggle.MouseLeave += (_, _) => { over = false; Paint(); };
        AutomationProperties.SetName(toggle, name);
        Paint();
        return toggle;
    }
}

// A child (a check box, a due day) set beside the first line of a text of fixed line height (Reference, a TextBlock with
// LineHeight), its middle level with the middle of that line's letters as drawn at the display scale in use, on whole device
// pixels. Laid out from the top of the text's first line. The reference need not be shown: only its font and line are read.
internal sealed class InkLineAligned : Decorator
{
    public InkLineAligned(TextBlock reference, UIElement child) { Reference = reference; Child = child; VerticalAlignment = VerticalAlignment.Top; }

    public TextBlock Reference { get; }

    protected override Size MeasureOverride(Size constraint)
    {
        Child?.Measure(constraint);
        double line = double.IsFinite(Reference.LineHeight) ? Reference.LineHeight : 0;
        return Child is null ? new Size() : new Size(Child.DesiredSize.Width, Math.Max(line, Top() + Child.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        Child?.Arrange(new Rect(0, Top(), size.Width, Child.DesiredSize.Height));
        return size;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => InvalidateMeasure();

    // The child's top: its middle at the letters' middle (Chinese letters for Chinese text, capitals otherwise), on a whole pixel.
    private double Top()
    {
        if (Child is null) return 0;
        double pixels = UI.PixelsPerDip(this);
        if (pixels <= 0) return 0;
        var (top, bottom) = InkCentredText.InkSpan(Reference, InkCentredText.HasChinese(Reference.Text) ? "中" : "H", pixels, ownLine: true);
        return Math.Max(0, Math.Round(((top + bottom) / 2 - Child.DesiredSize.Height / 2) * pixels) / pixels);
    }
}

// A time field: AgendaFields.Time. Value is the time of day, null while the text is not a time; with endOfDay, "24:00" is a day.
internal sealed class AgendaTimeField : Grid
{
    public TextBox Box { get; }
    private readonly PanelLook _look;
    private readonly bool _endOfDay;
    private bool _setting;
    public event Action? Changed;
    public TimeSpan? Value { get; private set; }

    public AgendaTimeField(PanelLook look, Action<TextBox> keyboard, string name, bool endOfDay)
    {
        _look = look; _endOfDay = endOfDay;
        Width = 58; Height = 28;
        Box = AgendaFields.Box(look, keyboard);
        Box.Background = UI.Brush(look.Fill);
        Box.TextAlignment = TextAlignment.Center; Box.MaxLength = 5;
        // The figures in the middle of the field by their height as drawn (LetterBox).
        ((LetterBox)Box).Sample = "0";
        Typography.SetNumeralAlignment(Box, FontNumeralAlignment.Tabular);
        InputMethod.SetIsInputMethodEnabled(Box, false);
        AutomationProperties.SetName(Box, name);
        Children.Add(Box);
        Box.TextChanged += (_, _) =>
        {
            Value = Parse(Box.Text, _endOfDay);
            Box.Foreground = UI.Brush(Value is null && Box.Text.Length > 0 ? _look.Hex("danger") : _look.Primary);
            if (!_setting) Changed?.Invoke();
        };
        // Leaving the field writes the time it read in full ("930" becomes "09:30").
        Box.LostKeyboardFocus += (_, _) => { if (Value is { } value) Set(value); };
        Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Up or Key.Down) { Step(e.Key == Key.Up ? 15 : -15); e.Handled = true; }
        };
        Box.PreviewMouseWheel += (_, e) => { if (!Box.IsKeyboardFocusWithin) return; Step(e.Delta > 0 ? 15 : -15); e.Handled = true; };
    }

    public bool IsEnabledField { set { Box.IsEnabled = value; Opacity = value ? 1 : .4; } }

    public void Set(TimeSpan value)
    {
        _setting = true;
        Box.Text = Format(value);
        _setting = false;
        Value = Parse(Box.Text, _endOfDay);
        Changed?.Invoke();
    }

    private void Step(int minutes)
    {
        var at = Value ?? TimeSpan.FromHours(9);
        double total = Math.Floor(at.TotalMinutes / 15) * 15 + (minutes > 0 && at.TotalMinutes % 15 != 0 ? 0 : minutes);
        double max = _endOfDay ? 24 * 60 : 24 * 60 - 15;
        if (total > max) total = 0;
        if (total < 0) total = max;
        Set(TimeSpan.FromMinutes(total));
    }

    public static string Format(TimeSpan value) => $"{(int)value.TotalHours:00}:{value.Minutes:00}";

    // "9", "09", "930", "0930", "9:30", "9.30", "21：30"; 24:00 only as the end of a day.
    public static TimeSpan? Parse(string text, bool endOfDay)
    {
        text = text.Trim().Replace('：', ':').Replace('.', ':');
        int hours, minutes = 0;
        if (text.Contains(':'))
        {
            var parts = text.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hours)
                || parts[1].Length is < 1 or > 2 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minutes)) return null;
        }
        else
        {
            if (text.Length is < 1 or > 4 || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)) return null;
            if (text.Length <= 2) hours = number; else { hours = number / 100; minutes = number % 100; }
        }
        if (minutes > 59) return null;
        if (hours == 24 && minutes == 0 && endOfDay) return TimeSpan.FromHours(24);
        if (hours > 23) return null;
        return new TimeSpan(hours, minutes, 0);
    }
}

// A day field: AgendaFields.Date. Shows the day without the year (with it when not this year's) and a chevron; a click opens a month.
internal sealed class AgendaDateField : ContentControl
{
    private readonly PanelLook _look;
    private readonly InkCentredText _label;
    private readonly Border _face;
    private DateOnly _date;
    public event Action? Changed;
    // The day "today" is for the year shown and the month's mark.
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DeckTime.Clock);
    // While the month is open, so the panel stays open with the pointer over it (AgendaDatePopup.IsOpen).
    public AgendaDatePopup Popup { get; }

    public AgendaDateField(PanelLook look, string name)
    {
        _look = look;
        // The day and the chevron in the middle of the field, by the day's letters as drawn and the chevron's own middle.
        _label = AgendaDraw.Label("", 12.5, look.Primary);
        var chevron = AgendaDraw.CentredIcon(AgendaDraw.Chevron, 11, look.Tertiary);
        chevron.Margin = new Thickness(6, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { _label, chevron } };
        string rest = look.Fill;
        _face = new SmoothBorder { Height = 28, CornerRadius = new CornerRadius(look.Corner(8)), Padding = new Thickness(10, 0, 8, 0), Background = UI.Brush(rest), Child = row };
        _label.FitHeight(_face, 28);
        Popup = new AgendaDatePopup(look);
        var button = AgendaDraw.Bare(_face, name, () => Popup.Show(this, _date, Today(), day => { Date = day; }), (over, down) =>
            _face.Background = UI.Brush(down ? look.Hex("pressed") : over ? look.FillSelected : rest));
        Content = button;
    }

    public DateOnly Date
    {
        get => _date;
        set { bool changed = value != _date; _date = value; Write(); if (changed) Changed?.Invoke(); }
    }

    // Writes the day, again when the calendar dates are written in has changed.
    public void Write() { _label.Text.Text = AgendaText.Date(_date, Today()); _label.InvalidateMeasure(); _label.InvalidateArrange(); }

    public bool IsEnabledField { set { IsEnabled = value; Opacity = value ? 1 : .4; } }
}

// A month to pick a day on, in a pop-up under (or above) what opened it: the field of a form, a to-do's day button. clear: a line
// under the month that picks no day ("长期"), marked while no day is chosen. The heading turns the days into the years and months, side by side,
// to go far in two clicks; ShowMonths shows only those. Under the days stands the calendar the planner's month has there (AgendaLocale.Second), so a
// day can be found by its date in that one; festivals and solar terms are left to the planner's month.
internal sealed class AgendaDatePopup
{
    private readonly PanelLook _look;
    private readonly OpenerPopup _popup;
    private readonly Border _frame;
    private DateOnly _month, _today;
    private DateOnly? _chosen;
    private Action<DateOnly?>? _picked;
    private string? _clear;
    // _choosingMonth: the years and months show in place of the days. _monthOnly: there are no days, only a month to go to.
    private bool _choosingMonth, _monthOnly;
    // Whether the days have another calendar's under them, and the height of a day with and without; the weekdays over them are RowHeight high.
    private const double RowHeight = 26, UnderHeight = 34;
    private bool Under => !_monthOnly && AgendaLocale.Current.Second is not null;
    private double DayHeight => Under ? UnderHeight : RowHeight;
    private DockPanel _head = new();
    // Open and not leaving: what holds the panel open, and what Esc closes first.
    public bool IsOpen => _popup.Showing;
    public event Action? Closed;

    public AgendaDatePopup(PanelLook look)
    {
        _look = look;
        _frame = new SmoothBorder { Background = UI.Brush(look.Glass("popup")), BorderBrush = UI.Brush(look.Hex("popupBorder")), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(look.Corner(10)), Padding = new Thickness(8, 6, 8, 8) };
        _popup = new OpenerPopup { Child = _frame };
        _popup.Closed += (_, _) => Closed?.Invoke();
    }

    public void Show(FrameworkElement target, DateOnly chosen, DateOnly today, Action<DateOnly> picked) => Show(target, chosen, chosen, today, day => { if (day is { } d) picked(d); }, null);

    // A to-do's day: a day of the month, or "长期" (null) on the line under it. The month opens on the chosen day's; on today's where
    // that day has passed or there is none, so moving a to-do left on an earlier day to today takes one click.
    public void ShowTodoDay(FrameworkElement target, DateOnly? chosen, DateOnly today, Action<DateOnly?> picked)
        => Show(target, chosen, chosen is { } day && day >= today ? day : today, today, picked, Loc.T("长期", "Anytime"));

    // A month to go to, by its first day; month: the one marked. A year chosen is gone to at once with the pop-up left open, a month closes it.
    public void ShowMonths(FrameworkElement target, DateOnly month, DateOnly today, Action<DateOnly> picked)
        => Show(target, null, month, today, day => { if (day is { } d) picked(d); }, null, monthOnly: true);

    // Shown from target, or closed when it is already open from there (a second click on the field).
    private void Show(FrameworkElement target, DateOnly? chosen, DateOnly month, DateOnly today, Action<DateOnly?> picked, string? clear, bool monthOnly = false)
    {
        if (_popup.Showing && ReferenceEquals(_popup.PlacementTarget, target)) { _popup.Close(); return; }
        _chosen = chosen; _today = today; _picked = picked; _clear = clear;
        _month = AgendaLocale.Current.MonthStart(month);
        _monthOnly = monthOnly; _popup.Below = monthOnly;
        _choosingMonth = false;
        PanelTheme.Text(_frame, target);
        // The whole month fades over the desktop. Choose its ink before the first
        // layout so the weekday row keeps the same coverage throughout the entrance.
        if (Soft.At(target) && TextOptions.GetTextRenderingMode(_frame) != TextRenderingMode.Aliased)
            TextOptions.SetTextRenderingMode(_frame, TextRenderingMode.Grayscale);
        Build();
        _frame.Background = UI.Brush(_look.Glass("popup"));
        _popup.Open(target);
    }

    public void Close() => _popup.Close();

    // The years in a column that scrolls and the twelve months beside them, as high together as the days (their weekdays, six rows and 4 over them) with
    // "Anytime" under them where that is offered (26 and 4), so the pop-up keeps its size from one to the other. A year is taken at once and
    // the months stay; a month is the end of it.
    private FrameworkElement YearsAndMonths()
    {
        var look = _look;
        var locale = AgendaLocale.Current;
        const double row = 30;
        double height = RowHeight + 6 * DayHeight - 2 + (_clear is null ? 0 : 30);
        int now = locale.Date(_today).Year, first = locale.Date(new DateOnly(CalendarSystems.FirstYear, 1, 1)).Year, last = locale.Date(new DateOnly(CalendarSystems.LastYear, 12, 31)).Year;
        var months = new UniformGrid { Columns = 2, Rows = 6 };
        // Only the years in view are there: two hundred buttons took over a tenth of a second to open. Each has its place by its number,
        // whatever height its face takes at the display scale.
        var years = new Grid { Height = (last - first + 1) * row, Background = Brushes.Transparent };
        var made = new Dictionary<int, Button>();

        Button Cell(string text, bool chosen, bool isNow, string? fill, string ink, Action? pick)
        {
            var label = AgendaDraw.Label(text, 12, chosen ? ink : isNow ? look.Accent : look.Primary, chosen || isNow ? FontWeights.SemiBold : null);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = AgendaDraw.Face(look, label, text, pick ?? (() => { }), 28, 6, new Thickness(0), chosen ? fill : null, chosen ? fill : null);
            AgendaDraw.Fit(cell, label, 28);
            // A pixel of room under the face, which may be one taller than 28 (Fit).
            cell.Margin = new Thickness(1, 1, 1, 0); cell.IsEnabled = pick is not null;
            return cell;
        }
        void Year(int year)
        {
            if (made.Remove(year, out var old)) years.Children.Remove(old);
            var cell = Cell(year.ToString(CultureInfo.InvariantCulture), year == locale.Date(_month).Year, year == now, look.FillSelected, look.Primary, () => ToYear(year));
            cell.VerticalAlignment = VerticalAlignment.Top; cell.Margin = new Thickness(1, (year - first) * row + 1, 1, 0);
            made[year] = cell; years.Children.Add(cell);
        }
        void InView(double offset)
        {
            int from = Math.Max(first, first + (int)(offset / row) - 1), to = Math.Min(last, first + (int)((offset + height) / row) + 1);
            foreach (int year in made.Keys.Where(year => year < from || year > to).ToList()) { years.Children.Remove(made[year]); made.Remove(year); }
            for (int year = from; year <= to; year++) if (!made.ContainsKey(year)) Year(year);
        }
        void FillMonths()
        {
            months.Children.Clear();
            var shown = locale.Date(_month); var today = locale.Date(_today);
            for (int month = 1; month <= 12; month++)
            {
                var begins = CalendarSystems.MonthFirst(shown.Year, month, locale.Main);
                months.Children.Add(Cell(CalendarSystems.MonthName(new(shown.Year, month, 1), locale.Main), month == shown.Month, shown.Year == today.Year && month == today.Month,
                    look.Accent, look.Hex("onAccent"), begins is not { } day ? null : () => ToMonth(day)));
            }
        }
        void ToYear(int year)
        {
            var old = locale.Date(_month);
            if (year == old.Year) return;
            // The same month of that year; at either end of the years there are, the nearest one.
            var month = Enumerable.Range(1, 12).OrderBy(number => Math.Abs(number - old.Month)).Select(number => CalendarSystems.MonthFirst(year, number, locale.Main)).FirstOrDefault(start => start is not null);
            if (month is not { } day) return;
            _month = day;
            foreach (int each in new[] { old.Year, year }) if (made.ContainsKey(each)) Year(each);
            FillMonths();
            if (_monthOnly) _picked?.Invoke(day); else SetHead();
        }

        FillMonths();
        var scroll = new ScrollViewer
        {
            Content = years, Width = 60, Height = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, PanningMode = PanningMode.VerticalOnly, Background = Brushes.Transparent
        };
        _ = new WheelGlide(scroll, 3 * row);
        // The year shown in the middle; the rows fading at both ends say there are more.
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, color) in new[] { (0d, Colors.Transparent), (.16, Colors.Black), (.84, Colors.Black), (1d, Colors.Transparent) }) fade.GradientStops.Add(new GradientStop(color, at));
        fade.Freeze(); scroll.OpacityMask = fade;
        double start = Math.Clamp((locale.Date(_month).Year - first + .5) * row - height / 2, 0, years.Height - height);
        InView(start);
        scroll.ScrollToVerticalOffset(start);
        scroll.ScrollChanged += (_, e) => { if (e.VerticalChange != 0) InView(e.VerticalOffset); };
        var line = new Border { Width = 1, Background = UI.Brush(look.Hex("hairline")), Margin = new Thickness(4, 2, 4, 2) };
        var body = new DockPanel { Height = height, Margin = new Thickness(0, _monthOnly ? 0 : 6, 0, 0) };
        DockPanel.SetDock(scroll, Dock.Left); DockPanel.SetDock(line, Dock.Left);
        body.Children.Add(scroll); body.Children.Add(line); body.Children.Add(months);
        return body;
    }

    private void ToMonth(DateOnly month)
    {
        if (_monthOnly) { Pick(month); return; }
        _month = month; _choosingMonth = false; Build();
    }

    // The heading over the days, which a click turns to the years and months and back; its arrows step the days' month.
    private void SetHead()
    {
        var look = _look;
        _head.Children.Clear();
        if (!_choosingMonth)
        {
            var next = AgendaDraw.IconButton(look, AgendaDraw.Right, Loc.T("下个月", "Next month"), () => { _month = AgendaLocale.Current.AddMonths(_month, 1); Build(); });
            var previous = AgendaDraw.IconButton(look, AgendaDraw.Left, Loc.T("上个月", "Previous month"), () => { _month = AgendaLocale.Current.AddMonths(_month, -1); Build(); });
            DockPanel.SetDock(next, Dock.Right); DockPanel.SetDock(previous, Dock.Right);
            _head.Children.Add(next); _head.Children.Add(previous);
        }
        _head.Children.Add(AgendaDraw.HeadButton(look, AgendaText.Month(_month), 12.5, _choosingMonth ? Loc.T("返回日期", "Back to the days") : Loc.T("选择年月", "Choose a month"),
            () => { _choosingMonth = !_choosingMonth; Build(); }, 4, open: _choosingMonth));
    }

    private void Build()
    {
        _frame.Width = Under ? 252 : 224;
        if (_monthOnly) { _frame.Child = YearsAndMonths(); return; }
        var look = _look;
        _head = new DockPanel { Height = 24, LastChildFill = true };
        SetHead();
        var stack = new StackPanel { Children = { _head } };
        if (_choosingMonth) { stack.Children.Add(YearsAndMonths()); _frame.Child = stack; return; }
        var weekdays = new UniformGrid { Columns = 7, Height = RowHeight, Margin = new Thickness(0, 4, 0, 0) };
        var days = new UniformGrid { Columns = 7 };
        // The calendar and the first day of a week are the planner's month's.
        var locale = AgendaLocale.Current;
        var weekStart = locale.WeekStart;
        foreach (var weekday in AgendaCalendar.Weekdays(weekStart))
        {
            var name = AgendaDraw.Words(AgendaText.Weekday(weekday), 10.5, 18, look.Tertiary);
            name.TextAlignment = TextAlignment.Center;
            weekdays.Children.Add(name);
        }
        var first = AgendaCalendar.FirstShown(_month, weekStart);
        var end = locale.AddMonths(_month, 1);
        for (int i = 0; i < 42; i++)
        {
            var day = first.AddDays(i);
            bool chosen = day == _chosen, inMonth = day >= _month && day < end, isToday = day == _today;
            string number = locale.Date(day).Day.ToString(CultureInfo.InvariantCulture), ink = chosen ? look.Hex("onAccent") : isToday ? look.Accent : inMonth ? look.Primary : look.Tertiary;
            FontWeight? weight = chosen || isToday ? FontWeights.SemiBold : null;
            var picked = day;
            if (Under)
            {
                days.Children.Add(TwoLines(day, number, ink, weight, chosen, i == 0));
                continue;
            }
            var label = AgendaDraw.Label(number, 12, ink, weight);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            var cell = AgendaDraw.Face(look, label, AgendaText.Date(day, _today), () => Pick(picked), 26, 6, new Thickness(0), chosen ? look.Accent : null, chosen ? look.Accent : null);
            AgendaDraw.Fit(cell, label, 26);
            days.Children.Add(cell);
        }
        stack.Children.Add(weekdays); stack.Children.Add(days);
        if (_clear is not null)
        {
            bool none = _chosen is null;
            var clear = AgendaDraw.Label(_clear, 12, none ? look.Accent : look.Secondary, none ? FontWeights.SemiBold : null);
            var button = AgendaDraw.Face(look, clear, _clear, () => Pick(null), 26, 6, new Thickness(6, 0, 6, 0));
            AgendaDraw.Fit(button, clear, 26);
            button.Margin = new Thickness(0, 4, 0, 0); button.HorizontalAlignment = HorizontalAlignment.Left;
            stack.Children.Add(button);
        }
        _frame.Child = stack;
    }

    // A day with its date in the other calendar under it, cut to the cell's width.
    private Button TwoLines(DateOnly day, string number, string ink, FontWeight? weight, bool chosen, bool first)
    {
        var look = _look;
        var system = AgendaLocale.Current.Second!.Value;
        double size = Loc.IsEnglish ? 8 : 9, width = (_frame.Width - 18) / 7;
        var figure = AgendaDraw.Words(number, 12, 16, ink, weight);
        var under = AgendaDraw.Words(AgendaDraw.Cut(CalendarSystems.Under(day, system, first) ?? "", size, width - 5), size, 11, chosen ? ink : look.Tertiary);
        figure.TextAlignment = under.TextAlignment = TextAlignment.Center; under.TextTrimming = TextTrimming.None;
        var lines = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { figure, under } };
        string name = AgendaText.Date(day, _today) + (CalendarSystems.Full(day, system) is { } full ? Loc.T("，", ", ") + full : "");
        return AgendaDraw.Face(look, lines, name, () => Pick(day), UnderHeight, 6, new Thickness(0), chosen ? look.Accent : null, chosen ? look.Accent : null);
    }

    private void Pick(DateOnly? day)
    {
        var picked = _picked;
        Close();
        PopupMotion.AfterClose(() => picked?.Invoke(day));
    }
}

// A short list to pick one line of, in a pop-up above (or under) what opened it, as wide as its longest line: how an event
// repeats, which times of a repeating event to delete. A tick at the right marks the chosen line, where there is one.
internal sealed class AgendaChoicePopup
{
    public sealed record Choice(string Text, Action Pick, bool Chosen = false);

    private readonly PanelLook _look;
    private readonly OpenerPopup _popup;
    private readonly Border _frame;
    public bool IsOpen => _popup.Showing;

    public AgendaChoicePopup(PanelLook look)
    {
        _look = look;
        _frame = new SmoothBorder { Background = UI.Brush(look.Glass("popup")), BorderBrush = UI.Brush(look.Hex("popupBorder")), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(look.Corner(10)), Padding = new Thickness(4) };
        _popup = new OpenerPopup { Child = _frame };
    }

    // Shown from target, or closed when it is already open from there.
    public void Show(FrameworkElement target, IReadOnlyList<Choice> choices)
    {
        if (_popup.Showing && ReferenceEquals(_popup.PlacementTarget, target)) { _popup.Close(); return; }
        Fill(choices);
        PanelTheme.Text(_frame, target);
        _frame.Background = UI.Brush(_look.Glass("popup"));
        _popup.Open(target);
    }

    private void Fill(IReadOnlyList<Choice> choices)
    {
        var look = _look;
        bool ticks = choices.Any(choice => choice.Chosen);
        var stack = new StackPanel();
        foreach (var choice in choices)
        {
            var label = AgendaDraw.Label(choice.Text, 12, look.Primary);
            var row = new Grid { Children = { label } };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            if (ticks)
            {
                var tick = AgendaDraw.CentredIcon(Tick, 12, choice.Chosen ? look.Accent : "#00000000");
                tick.Margin = new Thickness(16, 0, 0, 0);
                Grid.SetColumn(tick, 1);
                row.Children.Add(tick);
            }
            var pick = choice.Pick;
            var button = AgendaDraw.Face(look, row, choice.Text, () => { Close(); PopupMotion.AfterClose(pick); }, 26, 6, new Thickness(8, 0, 8, 0));
            AgendaDraw.Fit(button, label, 26);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ((Border)button.Content).HorizontalAlignment = HorizontalAlignment.Stretch;
            stack.Children.Add(button);
        }
        _frame.Child = stack;
    }

    public void Close() => _popup.Close();

    private const string Tick = "M20 6 9 17l-5-5";
}

// A drop-down beside what opened it (a field, a button), which fades in and out in its own window. WPF's closing on a press outside
// (StaysOpen false) takes the window away at once, so its leaving was shown by a picture in a second window (PopupMotion), and the
// two windows never changed in the same frame: closed while it still faded in, which a click a little quick already did, its words
// blinked or doubled. So it stays open until its leaving is drawn (StaysOpen true) and watches presses itself, as the panel's menus
// do (PointerPressObserver): one outside it and its opener closes it; one on its opener goes to the opener, whose click closes it
// (Show while Showing) or, while it leaves, brings it back from where its leaving had come to. It goes at once when its opener
// leaves the screen (the panel closes, the page is drawn again).
//
// It lies 4 above what opened it, or 4 below where there is no room above (Popup's own Top placement turned below kept the offset
// up and covered the opener's lower edge).
internal sealed class OpenerPopup : Popup
{
    private const double Gap = 4;
    private Native.PointerPressObserver? _presses;
    // Counts the entrances and leavings: a leaving that ends after the pop-up was opened again does nothing.
    private int _motion;

    // Open and not leaving.
    public bool Showing { get; private set; }

    public OpenerPopup()
    {
        StaysOpen = true; AllowsTransparency = true; PopupAnimation = PopupAnimation.None;
        Placement = PlacementMode.Custom;
        CustomPopupPlacementCallback = Place;
        Closed += (_, _) => { _presses?.Dispose(); _presses = null; };
    }

    // The places offered, in screen pixels from the opener's top-left corner: above it, then below it; the other way round with Below.
    public bool Below { get; set; }
    private CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        double gap = Gap * (PlacementTarget is { } opener ? VisualTreeHelper.GetDpi(opener).DpiScaleY : 1);
        CustomPopupPlacement above = new(new Point(0, -popup.Height - gap), PopupPrimaryAxis.Horizontal), below = new(new Point(0, target.Height + gap), PopupPrimaryAxis.Horizontal);
        return Below ? [below, above] : [above, below];
    }

    // Opens it from opener; while it leaves, it turns back from where it is.
    public void Open(UIElement opener)
    {
        if (!ReferenceEquals(PlacementTarget, opener))
        {
            if (PlacementTarget is UIElement old) { old.IsVisibleChanged -= OpenerShown; if (old is FrameworkElement gone) gone.Unloaded -= OpenerGone; }
            opener.IsVisibleChanged += OpenerShown;
            if (opener is FrameworkElement element) element.Unloaded += OpenerGone;
            PlacementTarget = opener;
        }
        _motion++;
        Showing = true;
        if (Child is not UIElement content) return;
        content.IsHitTestVisible = true;
        if (IsOpen)
        {
            Soft.Enter(content, content.Opacity, content.RenderTransform is TranslateTransform shift ? shift.Y : 0);
            return;
        }
        IsOpen = true;
        Soft.Enter(content);
        _presses ??= new Native.PointerPressObserver(Dispatcher, Pressed);
    }

    // Closes it, fading out while it rises (Soft.Leave); now, or where nothing moves, at once.
    public void Close(bool now = false)
    {
        if (!IsOpen) { Showing = false; return; }
        if (!Showing && !now) return;
        Showing = false;
        int motion = ++_motion;
        if (now || Child is not UIElement content || !Soft.At(content)) { Shut(); return; }
        content.IsHitTestVisible = false;
        Soft.Leave(content, () => { if (motion == _motion) Shut(); });
    }

    // Gone: the window closes and its content is as at rest for the next opening.
    private void Shut()
    {
        _motion++;
        Showing = false;
        IsOpen = false;
        if (PlacementTarget is UIElement old)
        {
            old.IsVisibleChanged -= OpenerShown;
            if (old is FrameworkElement gone) gone.Unloaded -= OpenerGone;
            PlacementTarget = null;
        }
        if (Child is not UIElement content) return;
        content.BeginAnimation(UIElement.OpacityProperty, null);
        if (content.RenderTransform is TranslateTransform shift) shift.BeginAnimation(TranslateTransform.YProperty, null);
        content.IsHitTestVisible = true;
    }

    // A press anywhere on the screen, in device pixels: outside the pop-up and its opener it closes the pop-up.
    private void Pressed(Point point)
    {
        if (Showing && !Holds(Child, point) && !Holds(PlacementTarget, point)) Close();
    }

    private static bool Holds(UIElement? element, Point point) => element is FrameworkElement { IsVisible: true } shown && PresentationSource.FromVisual(shown) is not null
        && new Rect(shown.PointToScreen(new Point()), shown.PointToScreen(new Point(shown.ActualWidth, shown.ActualHeight))).Contains(point);

    private void OpenerShown(object sender, DependencyPropertyChangedEventArgs e) { if (e.NewValue is false) Close(now: true); }
    private void OpenerGone(object sender, RoutedEventArgs e) => Close(now: true);
}

// How an event repeats: the repeat icon, the rule in words for a series starting on First ("每周二") and a chevron; a click opens
// the rules in an AgendaChoicePopup: the Gregorian ones, then those by the other calendars the planner's month shows ("每年 农历八月十五").
internal sealed class AgendaRepeatField : ContentControl
{
    private static readonly AgendaRepeat[] Rules = [AgendaRepeat.None, AgendaRepeat.Daily, AgendaRepeat.Weekdays, AgendaRepeat.Weekly, AgendaRepeat.Monthly, AgendaRepeat.Yearly];
    private readonly InkCentredText _label;
    private AgendaRepeat _repeat;
    private AgendaRule? _rule;
    // The rule by another calendar as it was given or chosen, and the series' first day then: a day chosen and taken back leaves it as it was.
    private (DateOnly First, AgendaRule Rule)? _set;
    // The way to repeat as it was given, and whether another was chosen here.
    private (AgendaRepeat Repeat, string? Rule) _given;
    public bool Chosen { get; private set; }
    private DateOnly _first;
    public event Action? Changed;
    public AgendaChoicePopup Popup { get; }

    public AgendaRepeatField(PanelLook look)
    {
        var icon = AgendaDraw.CentredIcon(Icon, 12, look.Secondary);
        _label = AgendaDraw.Label("", 12, look.Primary);
        _label.Text.TextWrapping = TextWrapping.NoWrap;
        _label.Margin = new Thickness(6, 0, 0, 0);
        var chevron = AgendaDraw.CentredIcon(AgendaDraw.Chevron, 11, look.Tertiary);
        chevron.Margin = new Thickness(6, 0, 0, 0);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, _label, chevron } };
        string rest = look.Fill;
        var face = new SmoothBorder { Height = 28, CornerRadius = new CornerRadius(look.Corner(8)), Padding = new Thickness(9, 0, 8, 0), Background = UI.Brush(rest), Child = row };
        _label.FitHeight(face, 28);
        Popup = new AgendaChoicePopup(look);
        Content = AgendaDraw.Bare(face, Loc.T("重复", "Repeat"), Open, (over, down) =>
            face.Background = UI.Brush(down ? look.Hex("pressed") : over ? look.FillSelected : rest));
        Show();
    }

    public AgendaRepeat Repeat => _repeat;
    // The rule by another calendar (AgendaRule.ByCalendar); Repeat is None then. Null for the others.
    public AgendaRule? Rule => _rule;

    // A Gregorian rule of another application shows as "不重复" and stays with the event (AgendaBook.UpdateEvent).
    public void Set(AgendaRepeat repeat, AgendaRule? rule = null)
    {
        if (repeat != AgendaRepeat.None || rule is { ByCalendar: false }) rule = null;
        bool changed = repeat != _repeat || rule?.Text != _rule?.Text;
        _repeat = repeat; _rule = rule;
        _set = rule is null ? null : (_first, rule);
        _given = (repeat, rule?.Text);
        Chosen = false;
        Show();
        if (changed) Changed?.Invoke();
    }

    private void Choose(AgendaRepeat repeat, AgendaRule? rule = null)
    {
        var given = _given;
        Set(repeat, rule);
        _given = given;
        Chosen = (repeat, rule?.Text) != given;
    }

    // The event was read again in another time zone (AgendaEditor.MoveTimes): its own way to repeat as it is told now, unless another was
    // chosen. The first day in the field stays.
    public void Follow(AgendaEvent series)
    {
        if (Chosen) return;
        var first = _first;
        _first = series.FirstDay;
        Set(series.Repeat, series.Rule);
        First = first;
    }

    public void TakeFrom(AgendaRepeatField other)
    {
        (_first, _repeat, _rule, _set, _given, Chosen) = (other._first, other._repeat, other._rule, other._set, other._given, other.Chosen);
        Show();
    }

    // The words give way where the field is wider than the room there is.
    protected override Size MeasureOverride(Size available)
    {
        double room = double.IsFinite(available.Width) ? Math.Max(0, available.Width - Around) : double.PositiveInfinity;
        if (_label.MaxWidth != room) _label.MaxWidth = room;
        return base.MeasureOverride(available);
    }
    // The icon, the chevron, the room between them and the words, and the field's padding.
    private const double Around = 12 + 6 + 6 + 11 + 9 + 8;

    // The series' first day, which the weekly, monthly and yearly rules are worded by. A rule by another calendar takes that day's date in it.
    public DateOnly First
    {
        get => _first;
        set
        {
            if (value != _first && _set is { } set) _rule = value == set.First ? set.Rule : set.Rule.From(value);
            _first = value;
            Show();
        }
    }

    private void Show()
    {
        _label.Text.Text = _rule is { } rule ? AgendaText.Rule(rule, _first) : AgendaText.Repeat(_repeat, _first);
        _label.InvalidateMeasure(); _label.InvalidateArrange();
    }

    private void Open() => Popup.Show(this, Choices());

    private List<AgendaChoicePopup.Choice> Choices()
    {
        var choices = Rules.Select(repeat => new AgendaChoicePopup.Choice(AgendaText.Repeat(repeat, _first), () => Choose(repeat), _rule is null && repeat == _repeat)).ToList();
        // The calendar the event repeats by stays offered after the month shows another.
        var calendars = AgendaLocale.Current.RepeatCalendars.ToList();
        if (_rule is { } now && !calendars.Contains(now.Calendar)) calendars.Add(now.Calendar);
        var offered = calendars.SelectMany(system => AgendaRule.Offered(system, _first)).ToList();
        // The event's own rule stands for the one offered that gives the same times, however another application wrote it.
        if (_rule is { } own) { if (offered.FindIndex(rule => rule.SameAs(own, _first)) is >= 0 and var at) offered[at] = own; else offered.Add(own); }
        foreach (var rule in offered) choices.Add(new(AgendaText.Rule(rule, _first), () => Choose(AgendaRepeat.None, rule), rule.Text == _rule?.Text));
        return choices;
    }

    private const string Icon = "m17 2 4 4-4 4M3 11v-1a4 4 0 0 1 4-4h14M7 22l-4-4 4-4M21 13v1a4 4 0 0 1-4 4H3";
}

// An event's reminder (AgendaReminders): the bell (the accent while there is a reminder), the reminder in words ("提前 15 分钟") and
// a chevron; a click opens the choices for a timed or an all-day event in an AgendaChoicePopup, the last of them "自定义…". That
// turns the field into an amount typed in a box and its unit, "提前 [25] [分钟 ⌄]" (an all-day event's: "提前 [2] [天 09:00 ⌄]"); the
// unit's choices end in "常用选项", which turns it back. Remind is the reminder (null: none); Valid is false while the amount typed
// cannot be one.
internal sealed class AgendaRemindField : ContentControl
{
    private readonly PanelLook _look;
    private readonly Path _bell;
    private readonly InkCentredText _label;
    private readonly Border _custom;
    private readonly StackPanel _customRow;
    private readonly TextBox _amount;
    private readonly InkCentredText _unitLabel;
    private readonly Button _chip, _unitButton;
    private int? _remind;
    private bool _allDay, _customMode, _setting;
    private AgendaReminders.Unit _unit = AgendaReminders.Unit.Minutes;
    public event Action? Changed;
    public AgendaChoicePopup Popup { get; }
    public AgendaChoicePopup UnitPopup { get; }

    public AgendaRemindField(PanelLook look, Action<TextBox> keyboard)
    {
        _look = look;
        Popup = new AgendaChoicePopup(look);
        UnitPopup = new AgendaChoicePopup(look);
        string rest = look.Fill;

        _label = AgendaDraw.Label("", 12, look.Primary);
        _label.Margin = new Thickness(6, 0, 0, 0);
        var chevron = AgendaDraw.CentredIcon(AgendaDraw.Chevron, 11, look.Tertiary);
        chevron.Margin = new Thickness(6, 0, 0, 0);
        var bell = Bell(false);
        _bell = (Path)((Canvas)bell.Child).Children[0];
        var chipRow = new StackPanel { Orientation = Orientation.Horizontal, Children = { bell, _label, chevron } };
        var face = new SmoothBorder { Height = 28, CornerRadius = new CornerRadius(look.Corner(8)), Padding = new Thickness(9, 0, 8, 0), Background = UI.Brush(rest), Child = chipRow };
        _label.FitHeight(face, 28);
        _chip = AgendaDraw.Bare(face, Loc.T("提醒", "Reminder"), Open, (over, down) => face.Background = UI.Brush(down ? look.Hex("pressed") : over ? look.FillSelected : rest));

        // The custom amount: "提前", a box for the figures and the unit's button, on the field's fill.
        var before = AgendaDraw.Label(Loc.T("提前", "Before:"), 12, look.Secondary);
        before.Margin = new Thickness(6, 0, 6, 0);
        _amount = AgendaFields.Box(look, keyboard);
        _amount.Background = UI.Brush(look.FillSelected);
        _amount.TextAlignment = TextAlignment.Center; _amount.MaxLength = 4; _amount.Width = 40; _amount.Height = 22;
        ((LetterBox)_amount).Sample = "0";
        Typography.SetNumeralAlignment(_amount, FontNumeralAlignment.Tabular);
        InputMethod.SetIsInputMethodEnabled(_amount, false);
        AutomationProperties.SetName(_amount, Loc.T("提前多少", "How long before"));
        _amount.TextChanged += (_, _) => { if (!_setting) Typed(); };
        _amount.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Entered?.Invoke(); } };
        _unitLabel = AgendaDraw.Label("", 12, look.Primary);
        var unitChevron = AgendaDraw.CentredIcon(AgendaDraw.Chevron, 11, look.Tertiary);
        unitChevron.Margin = new Thickness(4, 0, 0, 0);
        var unitFace = new SmoothBorder { Height = 22, CornerRadius = new CornerRadius(look.Corner(6)), Padding = new Thickness(6, 0, 5, 0), Background = Brushes.Transparent,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _unitLabel, unitChevron } } };
        _unitLabel.FitHeight(unitFace, 22);
        _unitButton = AgendaDraw.Bare(unitFace, Loc.T("单位", "Unit"), OpenUnits, (over, down) => unitFace.Background = UI.Brush(down ? look.Hex("pressed") : over ? look.FillSelected : "#00000000"));
        _unitButton.Margin = new Thickness(4, 0, 0, 0);
        _customRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { Bell(true), before, _amount, _unitButton } };
        _custom = new SmoothBorder { Height = 28, CornerRadius = new CornerRadius(look.Corner(8)), Padding = new Thickness(9, 0, 3, 0), Background = UI.Brush(rest), Child = _customRow };

        Content = _chip;
        Show();
    }

    // The bell: in the accent while there is a reminder.
    private Viewbox Bell(bool on) => AgendaDraw.CentredIcon(BellIcon, 12, on ? _look.Reminder : _look.Secondary);

    // The reminder, null for none. Setting it shows the choices (or the custom amount for one that is not among them).
    public int? Remind
    {
        get => _customMode ? Typed(false) : _remind;
        set { _remind = AgendaReminders.Normalize(value, _allDay); _customMode = _remind is { } minutes && !AgendaReminders.Choices(_allDay).Contains(minutes) && AgendaReminders.Parts(minutes, _allDay) is not null; Show(); }
    }

    // Whether what the field shows makes a reminder (the custom amount typed in full).
    public bool Valid => !_customMode || Typed(false) is not null;

    // Whether the event is all day: its choices are other ones, and a reminder becomes the other kind's default as the settings have
    // it (none there: none).
    public bool AllDay
    {
        get => _allDay;
        set
        {
            if (value == _allDay) return;
            int? was = Remind;
            _allDay = value;
            _customMode = false;
            _remind = AgendaReminders.Switched(was, value, AgendaCenter.Habits);
            Show();
            Changed?.Invoke();
        }
    }

    // Takes over what another field shows, an amount that is not a reminder too.
    public void TakeFrom(AgendaRemindField other)
    {
        _allDay = other._allDay; _remind = other._remind; _customMode = other._customMode;
        Show();
        if (!_customMode) return;
        _unit = other._unit; ShowUnit();
        SetAmount(other._amount.Text);
        Typed();
    }

    // The box of the custom amount.
    public TextBox Amount => _amount;

    private void Show()
    {
        _bell.Stroke = UI.Brush(_remind is not null ? _look.Reminder : _look.Secondary);
        _label.Text.Text = AgendaReminders.Text(_remind, _allDay);
        _label.InvalidateMeasure(); _label.InvalidateArrange();
        if (_customMode)
        {
            if (_remind is { } minutes && AgendaReminders.Parts(minutes, _allDay) is { } parts) { _unit = parts.Unit; SetAmount(parts.Amount.ToString(CultureInfo.InvariantCulture)); }
            ShowUnit();
            Content = _custom;
        }
        else Content = _chip;
    }

    private void ShowUnit()
    {
        _unitLabel.Text.Text = _allDay ? Loc.T("天 09:00", "days, 09:00") : UnitName(_unit);
        _unitLabel.InvalidateMeasure(); _unitLabel.InvalidateArrange();
    }

    private static string UnitName(AgendaReminders.Unit unit) => unit switch
    {
        AgendaReminders.Unit.Hours => Loc.T("小时", "hours"), AgendaReminders.Unit.Days => Loc.T("天", "days"), _ => Loc.T("分钟", "minutes")
    };

    private void SetAmount(string text) { _setting = true; _amount.Text = text; _setting = false; }

    // The custom amount as a reminder; null while it is not one. paint: the figures turn red while they are not.
    private int? Typed(bool paint = true)
    {
        int? remind = int.TryParse(_amount.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int amount) ? AgendaReminders.Custom(amount, _unit, _allDay) : null;
        if (paint)
        {
            _amount.Foreground = UI.Brush(remind is null ? _look.Hex("danger") : _look.Primary);
            if (remind is not null) _remind = remind;
            Changed?.Invoke();
        }
        return remind;
    }

    private void Open()
    {
        var choices = new List<AgendaChoicePopup.Choice> { new(AgendaReminders.Text(null, _allDay), () => Pick(null), _remind is null) };
        foreach (int minutes in AgendaReminders.Choices(_allDay)) choices.Add(new(AgendaReminders.Text(minutes, _allDay), () => Pick(minutes), _remind == minutes));
        bool other = _remind is { } kept && !AgendaReminders.Choices(_allDay).Contains(kept);
        choices.Add(new(Loc.T("自定义…", "Custom…"), Custom, other));
        Popup.Show(this, choices);
    }

    private void Pick(int? remind)
    {
        _remind = remind; _customMode = false;
        Show();
        Changed?.Invoke();
    }

    // "自定义…": the custom amount, starting from the reminder chosen (or the default). A click in its box takes the keyboard, as
    // the form's other boxes do.
    private void Custom()
    {
        int start = _remind ?? AgendaReminders.Default(_allDay);
        if (AgendaReminders.Parts(start, _allDay) is null) start = AgendaReminders.Default(_allDay);
        _remind = start; _customMode = true;
        Show();
        Changed?.Invoke();
    }

    // Enter in the amount's box: what the form does with Enter in its other boxes.
    public event Action? Entered;

    private void OpenUnits()
    {
        var choices = new List<AgendaChoicePopup.Choice>();
        if (!_allDay)
            foreach (var unit in new[] { AgendaReminders.Unit.Minutes, AgendaReminders.Unit.Hours, AgendaReminders.Unit.Days })
                choices.Add(new(UnitName(unit), () => { _unit = unit; ShowUnit(); Typed(); }, unit == _unit));
        choices.Add(new(Loc.T("常用选项", "Common choices"), () => Pick(_remind is { } kept && AgendaReminders.Choices(_allDay).Contains(kept) ? kept : AgendaReminders.Default(_allDay))));
        UnitPopup.Show(_unitButton, choices);
    }

    public bool PopupOpen => Popup.IsOpen || UnitPopup.IsOpen;
    public void ClosePopups() { Popup.Close(); UnitPopup.Close(); }

    public const string BellIcon = "M12 3C8.7 3 6.5 5.6 6.5 8.8v3.8l-1.7 3h14.4l-1.7-3V8.8C17.5 5.6 15.3 3 12 3zM9.6 17.6a2.4 2.4 0 0 0 4.8 0";
}

// Which times of a repeating event "删除" takes: the one opened, that one and the later ones, or all of them.
internal enum AgendaDeleteScope { All, This, Later }
