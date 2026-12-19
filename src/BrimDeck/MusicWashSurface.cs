using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BrimDeck;

// The music backdrop's picture: two cover fields that fade across each other under a scrim, or the cover's glow, filling the
// island's outline. Each part is drawn as a fill of that outline with a brush whose opacity carries the fades, so nothing here
// has a clip or an opacity of its own. In the panel's transparent window every clipped or faded element is first drawn into a
// surface of its own size and then copied onto the window (PixelClip): as four elements inside one another (a fading grid, a
// grid clipped to the outline, a clipped layer and a clipped picture) the backdrop drew the panel's area four more times on
// every frame of an opening or a change of page.
// The brush opacities are worked out so that the result is the same as fading the group as a whole (Mix).
internal sealed class MusicWashSurface : FrameworkElement
{
    // How strongly the whole backdrop shows, 0 to 1: what the group's opacity was.
    public static readonly DependencyProperty LevelProperty = Part(nameof(Level));
    // How strongly each of the two cover fields shows, 0 to 1. The second lies over the first.
    public static readonly DependencyProperty FadeAProperty = Part("FadeA");
    public static readonly DependencyProperty FadeBProperty = Part("FadeB");
    private static DependencyProperty Part(string name) => DependencyProperty.Register(name, typeof(double), typeof(MusicWashSurface),
        new PropertyMetadata(0d, static (d, _) => ((MusicWashSurface)d).Mix()));

    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public static DependencyProperty FadeProperty(int slot) => slot == 0 ? FadeAProperty : FadeBProperty;
    public double Fade(int slot) => (double)GetValue(FadeProperty(slot));

    private readonly ImageBrush[] _cover = [Cover(), Cover()];
    private readonly SolidColorBrush _scrim = new(Colors.Transparent) { Opacity = 0 };
    private Brush? _glow;
    private Brush? _glowAsked;
    private bool _showCover, _showGlow;
    private double _width, _height;
    private Geometry? _outline;
    // What the last drawing held: a part at no strength is left out rather than filled with nothing.
    private bool _drewA, _drewB, _drewScrim, _drewGlow;

    // The field fills the box from its middle, as the picture element did (uniform to fill, centred). Without tiling WPF samples
    // past the picture's edge by extending it and keeps the fill to the box, with no surface in between
    // (CMilImageBrushDuce::GetTileBrushRealizationInternal).
    private static ImageBrush Cover() => new()
    {
        Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Center, AlignmentY = AlignmentY.Center,
        TileMode = TileMode.None, ViewportUnits = BrushMappingMode.Absolute, Opacity = 0,
    };

    public BitmapSource? Source(int slot) => _cover[slot].ImageSource as BitmapSource;
    public void SetSource(int slot, BitmapSource? field)
    {
        if (ReferenceEquals(_cover[slot].ImageSource, field)) return;
        _cover[slot].ImageSource = field;
        Mix();
    }

    public void SetScrim(Color color)
    {
        if (_scrim.Color == color) return;
        _scrim.Color = color;
        Mix();
    }

    // The glow as MusicVisuals.CoverGlow gives it: a gradient across the box.
    public void SetGlow(Brush? glow)
    {
        if (ReferenceEquals(_glowAsked, glow)) return;
        _glowAsked = glow;
        _glow = null;
        Mix();
        InvalidateVisual();
    }

    // Which of the two pictures shows: the covers under their scrim, or the glow.
    public void Show(bool cover, bool glow)
    {
        if (_showCover == cover && _showGlow == glow) return;
        _showCover = cover; _showGlow = glow;
        Mix();
        InvalidateVisual();
    }

    // The box the backdrop fills and the outline it keeps to, in this element's coordinates; no outline is the whole box.
    public void Fit(double width, double height, Geometry? outline)
    {
        if (_width == width && _height == height && ReferenceEquals(_outline, outline)) return;
        if (_width != width || _height != height)
        {
            _width = width; _height = height;
            var box = new Rect(0, 0, width, height);
            _cover[0].Viewport = box; _cover[1].Viewport = box;
            _glow = null;
        }
        _outline = outline;
        InvalidateVisual();
    }

    // The opacity each fill needs so that the three of them, one over the other, give what the group gave: fields A and B at
    // a and b and the scrim at s drawn together and the whole shown at o. Over what lies behind, that is
    //   o·s·S + o(1−s)·b·B + o(1−s)(1−b)·a·A + the rest of the background,
    // and fills at x_A, x_B and x_S in turn give x_S·S + (1−x_S)·x_B·B + (1−x_S)(1−x_B)·x_A·A + the rest. So
    //   x_S = o·s,  x_B = o(1−s)b / (1−o·s),  x_A = o(1−s)(1−b)a / (1−o·s − o(1−s)b),
    // and what is left of the background comes out the same. The fields are opaque; the glow is one fill, at o.
    private void Mix()
    {
        double o = Math.Clamp(Level, 0, 1), s = _scrim.Color.A / 255d;
        double a = _cover[0].ImageSource is null ? 0 : Math.Clamp(Fade(0), 0, 1), b = _cover[1].ImageSource is null ? 0 : Math.Clamp(Fade(1), 0, 1);
        double afterScrim = 1 - o * s, afterB = afterScrim - o * (1 - s) * b;
        double xB = afterScrim > 1e-9 ? o * (1 - s) * b / afterScrim : 0;
        double xA = afterB > 1e-9 ? o * (1 - s) * (1 - b) * a / afterB : 0;
        Set(_cover[0], xA); Set(_cover[1], xB); Set(_scrim, o);
        if (_glow is not null) Set(_glow, o);
        bool drawA = _showCover && xA > 0, drawB = _showCover && xB > 0, drawScrim = _showCover && o * s > 0, drawGlow = _showGlow && _glowAsked is not null && o > 0;
        if (drawA != _drewA || drawB != _drewB || drawScrim != _drewScrim || drawGlow != _drewGlow) InvalidateVisual();
    }
    private static void Set(Brush brush, double opacity) { if (brush.Opacity != opacity) brush.Opacity = opacity; }

    protected override void OnRender(DrawingContext dc)
    {
        _drewA = _drewB = _drewScrim = _drewGlow = false;
        if (!(_width > 0 && _height > 0)) return;
        var shape = _outline ?? new RectangleGeometry(new Rect(0, 0, _width, _height));
        if (_showCover)
        {
            if (_drewA = _cover[0].Opacity > 0) dc.DrawGeometry(_cover[0], null, shape);
            if (_drewB = _cover[1].Opacity > 0) dc.DrawGeometry(_cover[1], null, shape);
            if (_drewScrim = _scrim.Opacity * _scrim.Color.A > 0) dc.DrawGeometry(_scrim, null, shape);
        }
        else if (_showGlow && _glowAsked is not null && Level > 0)
        {
            dc.DrawGeometry(_glow ??= Across(_glowAsked, Math.Clamp(Level, 0, 1)), null, shape);
            _drewGlow = true;
        }
    }

    // The backdrop at a given strength, for a picture taken of the row (MainWindow.CaptureCompactSnapshot): the same fills with
    // brushes of their own, whatever strength the element shows at the moment.
    public void Draw(DrawingContext dc, double level)
    {
        if (!(_width > 0 && _height > 0) || !(level > 0)) return;
        var shape = _outline ?? new RectangleGeometry(new Rect(0, 0, _width, _height));
        level = Math.Clamp(level, 0, 1);
        if (_showCover)
        {
            double s = _scrim.Color.A / 255d;
            double a = _cover[0].ImageSource is null ? 0 : Math.Clamp(Fade(0), 0, 1), b = _cover[1].ImageSource is null ? 0 : Math.Clamp(Fade(1), 0, 1);
            double afterScrim = 1 - level * s, afterB = afterScrim - level * (1 - s) * b;
            double xB = afterScrim > 1e-9 ? level * (1 - s) * b / afterScrim : 0, xA = afterB > 1e-9 ? level * (1 - s) * (1 - b) * a / afterB : 0;
            void Field(int slot, double x)
            {
                if (!(x > 0)) return;
                var brush = _cover[slot].Clone(); brush.Opacity = x; brush.Freeze();
                dc.DrawGeometry(brush, null, shape);
            }
            Field(0, xA); Field(1, xB);
            if (level * s > 0) { var scrim = new SolidColorBrush(_scrim.Color) { Opacity = level }; scrim.Freeze(); dc.DrawGeometry(scrim, null, shape); }
        }
        else if (_showGlow && _glowAsked is not null)
        {
            var glow = Across(_glowAsked, level); glow.Freeze();
            dc.DrawGeometry(glow, null, shape);
        }
    }

    // The glow's gradient is given relative to the box it fills. A fill of the outline would take the outline's bounds for
    // that box, so the gradient is placed in the element's own box instead.
    private Brush Across(Brush asked, double opacity)
    {
        var brush = asked.Clone();
        if (brush is RadialGradientBrush { MappingMode: BrushMappingMode.RelativeToBoundingBox } glow)
        {
            glow.MappingMode = BrushMappingMode.Absolute;
            glow.Center = new Point(glow.Center.X * _width, glow.Center.Y * _height);
            glow.GradientOrigin = new Point(glow.GradientOrigin.X * _width, glow.GradientOrigin.Y * _height);
            glow.RadiusX *= _width; glow.RadiusY *= _height;
        }
        brush.Opacity = opacity;
        return brush;
    }
}
