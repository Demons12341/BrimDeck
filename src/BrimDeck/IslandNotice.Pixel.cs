using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace BrimDeck;

// The notice in a pixel theme (effects.pixel). The island is drawn there as steps of whole cells, so its motion and its light
// are too (PixelNotice): one picture in device pixels holds the island, what the ripples lift, the rings of light and the
// indicator's blocks, and takes the place of every smooth layer, whatever the notice plays. It is drawn again only when a cell
// changes: a step of the light's brightness, a place lifted by a cell, a width by a block. Only the shadow is a layer of its own,
// the island's.
internal sealed partial class IslandNotice
{
    private bool _pixel, _pixelWaves;
    private PixelSurface? _pixelSurface;

    private static bool PixelLook(NoticeLook look, PanelPalette palette) => !look.HighContrast && palette.Effects.Pixel > 0;

    // A cell in device pixels, and the least the island's width changes by, both ends together: two cells at each.
    private int PixelCell => Math.Max(1, (int)Math.Round(PixelStairs.Step(_deck.Look.Current.Effects.Pixel, SliceDpi) * SliceDpi));
    private double PixelBlock(double dpi)
    {
        if (!_pixel) return 0;
        double at = dpi > 0 ? dpi : 1;
        return 4 * Math.Round(PixelStairs.Step(_deck.Look.Current.Effects.Pixel, at) * at) / at;
    }

    private CornerRadius ShapeCorners => new(_shape.TopRadius, _shape.TopRadius, _shape.BottomRadius, _shape.BottomRadius);

    // The island's outline at rest within its own box, as the island draws it: stepped in a pixel theme.
    private Geometry IslandOutline(double width, double height) => _pixel
        ? IslandBorder.SteppedOutline(width, height, _shape.Shoulder, ShapeCorners, _deck.Look.Current.Effects.Pixel, _look.RimWidth, _dpi).Outline
        : IslandBorder.BuildOutline(width, height, _shape.Shoulder, ShapeCorners);

    // How far inside the island's bounds the words may show while it is narrower than they are: a pixel notch stands inside the
    // shoulders the others have.
    private double PixelInset => _pixel && _pixelSurface is { } surface ? surface.Grid.Inset / SliceDpi : 0;

    private void DressPixel()
    {
        if (!_pixel) { _pixelSurface = null; return; }
        double dpi = SliceDpi;
        var palette = _deck.Look.Current;
        int width = (int)Math.Round(_restIsland.Width * dpi), height = (int)Math.Round(_restIsland.Height * dpi);
        // The ends are the same at every width, so they are taken from one with room for both.
        double wide = Math.Max(_restIsland.Width, 4 * (_shape.Shoulder + Math.Max(_shape.TopRadius, _shape.BottomRadius)) + _restIsland.Height);
        int across = (int)Math.Round(wide * dpi);
        var outline = IslandBorder.StepPoints(across / dpi, height / dpi, _shape.Shoulder, ShapeCorners, palette.Effects.Pixel, dpi)
            .Select(p => (p.X * dpi, p.Y * dpi)).ToList();
        var grid = new PixelNoticeGrid(Form, outline, across, height, PixelCell);
        grid.Fit(width);
        bool line = Form == IslandForm.Line;
        int rim = _look.RimWidth > 0 && !line ? (int)Math.Round(PixelStairs.Step(_look.RimWidth, dpi) * dpi) : 0;
        var lit = _look.Rim is SolidColorBrush light ? light.Color : Colors.Transparent;
        var shaded = _deck.Look.BevelBrush(palette) is SolidColorBrush bevel ? bevel.Color : lit;
        _pixelSurface = new PixelSurface(grid, dpi, _look.Surface, line ? null : _look.Gradient as LinearGradientBrush, line ? null : (_deck.Look.Texture(palette, dpi) ?? _deck.Look.Scanlines(palette, dpi)) as DrawingBrush,
            _surfaceOpacity, rim, Faded(lit, _rimOpacity), Faded(shaded, _rimOpacity));
    }

    private static Color Faded(Color color, double opacity) => Color.FromArgb((byte)Math.Round(color.A * Math.Clamp(opacity, 0, 1)), color.R, color.G, color.B);

    private void RedrawPixel(double width, bool force)
    {
        if (_pixelSurface is not { } surface) return;
        double dpi = SliceDpi;
        bool line = Form == IslandForm.Line, playing = _liquid is not null && _part is null;
        int flash = PixelNotice.Level(line ? (playing ? LineLight : 0) : _part is null ? _glowOp : 0);
        // The plain notice's indicator lights up itself and nothing round it.
        bool rings = flash > 0 && !(line && _effect == NoticeEffect.Brighten);
        double? time = playing && _pixelWaves ? _t : null;
        int left = (int)Math.Round((_cx - width / 2) * dpi), top = (int)Math.Round(_restIsland.Y * dpi);
        var state = new PixelSurface.State(left, top, (int)Math.Round(width * dpi), (int)Math.Round(_restIsland.X * dpi),
            (int)Math.Ceiling(_stageRect.Width * dpi), (int)Math.Ceiling(_stageRect.Height * dpi), flash, rings, _light,
            line ? _deck.Look.ColorOf("indicator") : default, _light == GlowColor ? LineFlash : _light);
        // The light takes the shadow's place: under it the shadow would show through between the rings.
        double shadow = flash > 0 || line || _part is not null ? 0 : _reboundShadowOpacity;
        surface.Paint(state, time, force);
        _reboundBackdrop.UpdatePixel(surface, _part, left / dpi, top / dpi, state.Width / dpi, dpi, _shadowSlice, _shadowDepth, _shadowOcclude, shadow);
    }

    // The picture itself. Its colors are worked out once: every pixel of the island's material over one tile of the theme's
    // grain, plain, with either side of the bevel, and with each step of the light on its edge.
    internal sealed class PixelSurface
    {
        internal readonly record struct State(int Left, int Top, int Width, int Rest, int StageWidth, int StageHeight, int Flash, bool Rings,
            Color Light, Color Line, Color LineLight);

        public readonly PixelNoticeGrid Grid;
        private readonly double _dpi, _surfaceOpacity;
        private readonly int _rim, _height, _tileW, _tileH, _above;
        private readonly Color _lit, _shaded;
        // The material by row (from Pad cells above the island) and column of the grain's tile, premultiplied.
        private readonly uint[] _material, _light, _shade;
        private uint[] _edge = [];
        private (int Flash, Color Light)? _edgeFor;
        private State _drawn;
        private bool _any;
        private double? _time;
        private int _blocks, _used;

        public WriteableBitmap? Image { get; private set; }
        // The widest the island gets on the way it is moving now, in device pixels; 0 while it stands still.
        public int Room { get; set; }
        // Where the picture's top left lies on the stage, in device pixels.
        public int X { get; private set; }
        public int Y { get; private set; }

        public PixelSurface(PixelNoticeGrid grid, double dpi, Color surface, LinearGradientBrush? gradient, DrawingBrush? pattern, double surfaceOpacity, int rim, Color lit, Color shaded)
        {
            Grid = grid; _dpi = dpi; _surfaceOpacity = surfaceOpacity; _rim = rim; _lit = lit; _shaded = shaded;
            _height = grid.RowAt[^(PixelNoticeGrid.Pad + 1)];
            _above = -grid.RowAt[0];
            var (tile, tileW, tileH) = Tile(pattern, dpi);
            _tileW = tileW; _tileH = tileH;
            int rows = grid.RowAt[^1] + _above;
            _material = new uint[rows * _tileW];
            for (int y = 0; y < rows; y++)
            {
                double at = Math.Clamp((y - _above + .5) / _height, 0, 1);
                uint under = Premultiplied(surface, 1);
                if (gradient is not null) under = Over(under, Premultiplied(ReboundSlices.SampleLinearGradient(gradient, at), 1));
                int row = Mod(y - _above, _tileH) * _tileW;
                for (int x = 0; x < _tileW; x++) _material[y * _tileW + x] = Scale(Over(under, tile[row + x]), surfaceOpacity);
            }
            _light = On(Premultiplied(lit, 1));
            _shade = On(Premultiplied(shaded, 1));
        }

        private uint[] On(uint color, uint[]? under = null, uint[]? into = null)
        {
            under ??= _material; into ??= new uint[under.Length];
            for (int i = 0; i < into.Length; i++) into[i] = Over(under[i], color);
            return into;
        }

        // One tile of the theme's grain or scan lines in device pixels: the brush draws it, so it is the island's own.
        private static (uint[] Pixels, int Width, int Height) Tile(DrawingBrush? pattern, double dpi)
        {
            if (pattern is not { ViewportUnits: BrushMappingMode.Absolute, Viewport: { Width: > 0, Height: > 0 } port }) return ([0], 1, 1);
            int w = Math.Max(1, (int)Math.Round(port.Width * dpi)), h = Math.Max(1, (int)Math.Round(port.Height * dpi));
            var visual = new DrawingVisual();
            RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);
            using (var dc = visual.RenderOpen()) dc.DrawDrawing(pattern.Drawing);
            var image = new RenderTargetBitmap(w, h, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
            image.Render(visual);
            var pixels = new uint[w * h];
            image.CopyPixels(pixels, w * 4, 0);
            return (pixels, w, h);
        }

        // Lets the picture go once the notice has: the next one makes its own.
        public void Release() { Image = null; _any = false; Room = 0; }

        // Draws the picture for a state unless it shows it already.
        public void Paint(State state, double? time, bool force)
        {
            int around = PixelNoticeGrid.Pad * Grid.Cell, sides = Grid.Form == IslandForm.Line ? Math.Max(around, 8 * Grid.Cell) : around;
            int x = Math.Max(0, state.Left - sides), right = Math.Min(state.StageWidth, state.Left + state.Width + sides);
            int y = Math.Max(0, state.Top - _above), bottom = Math.Min(state.StageHeight, state.Top + Grid.RowAt[^1]);
            int w = Math.Max(1, right - x), h = Math.Max(1, bottom - y);
            // The rebound changes the width on many frames: on its way it keeps one picture with room for the widest. Standing
            // still, the picture has some room to spare for the shake, and one much too wide is given up.
            int spare = 32 * Grid.Cell;
            bool fits = Image is { } kept && kept.PixelWidth >= w && kept.PixelHeight == h && (Room > 0 || kept.PixelWidth <= w + 2 * spare);
            bool same = _any && !force && fits && _drawn == state;
            // At rest the outline is looked at once only.
            if (same && time is null && _time is null) return;
            if (!same) Grid.Fit(state.Width);
            _time = time;
            // The blocks beside the indicator, as one number: the grid knows nothing of them.
            Span<(int Beyond, int Row)> beside = stackalloc (int, int)[4];
            beside = beside[..(Grid.Form == IslandForm.Line && time is { } at ? PixelNotice.Blocks(at, beside) : 0)];
            int blocks = 0;
            foreach (var (beyond, row) in beside) blocks = blocks * 32 + 1 + 2 * beyond + row;
            if (!Grid.Move(time) && same && blocks == _blocks) return;
            _drawn = state; _any = true; _blocks = blocks;

            if (!fits)
            {
                Image = new WriteableBitmap(Math.Max(w + spare, Room > 0 ? Room + 2 * sides : 0), h, 96 * _dpi, 96 * _dpi, PixelFormats.Pbgra32, null);
                _used = 0;
            }
            X = x; Y = y;
            Draw(state, beside, Math.Min(Image!.PixelWidth, state.Left + state.Width + sides - x));
        }

        // used: how much of the picture's width this state takes.
        private unsafe void Draw(State state, ReadOnlySpan<(int Beyond, int Row)> beside, int used)
        {
            var image = Image!;
            int width = image.PixelWidth, height = image.PixelHeight, touched = Math.Max(used, _used);
            _used = used; Draws++;
            image.Lock();
            try
            {
                var pixels = new Span<uint>(image.BackBuffer.ToPointer(), width * height);
                for (int y = 0; y < height; y++) pixels.Slice(y * width, touched).Clear();
                if (Grid.Form == IslandForm.Line) DrawLine(pixels, width, height, state, beside);
                else DrawIsland(pixels, width, height, state);
                image.AddDirtyRect(new Int32Rect(0, 0, touched, height));
            }
            finally { image.Unlock(); }
        }
        // How often the picture was drawn, for the checks.
        internal int Draws { get; private set; }

        // The light's rings, from the edge outwards: its color over black, which is as strong as the light is bright.
        private uint[] Rings(State state, double[] light, double[] shade)
        {
            double flash = (double)state.Flash / PixelNotice.Levels;
            double bright = (.2126 * state.Light.R + .7152 * state.Light.G + .0722 * state.Light.B) / 255;
            var rings = new uint[shade.Length + 1];
            for (int i = 0; i < shade.Length; i++)
                rings[i + 1] = Over(Premultiplied(Colors.Black, shade[i] * flash * bright), i < light.Length ? Premultiplied(state.Light, light[i] * flash) : 0);
            return rings;
        }

        private static void Box(Span<uint> pixels, int width, int height, int x0, int y0, int x1, int y1, uint color)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(width, x1); y1 = Math.Min(height, y1);
            if (x1 <= x0) return;
            for (int y = y0; y < y1; y++) pixels.Slice(y * width + x0, x1 - x0).Fill(color);
        }

        // A box of the island: its pixels come from the material, which lies still however the ends move (from Rest).
        private void Material(Span<uint> pixels, int width, int height, State state, uint[] from, int x0, int y0, int x1, int y1)
        {
            x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(width, x1); y1 = Math.Min(height, y1);
            if (x1 <= x0) return;
            int start = Mod(x0 + X - state.Rest, _tileW);
            for (int y = y0; y < y1; y++)
            {
                int row = y + Y - state.Top + _above;
                if ((uint)row >= (uint)(from.Length / _tileW)) continue;
                var line = from.AsSpan(row * _tileW, _tileW);
                var to = pixels.Slice(y * width + x0, x1 - x0);
                for (int x = 0, t = start; x < to.Length; x++) { to[x] = line[t]; if (++t == _tileW) t = 0; }
            }
        }

        private void DrawIsland(Span<uint> pixels, int width, int height, State state)
        {
            int left = state.Left + Grid.Inset - X, right = state.Left + state.Width - Grid.Inset - X, top = state.Top - Y;
            int cell = Grid.Cell, all = Grid.RowAt.Length - 1, count = PixelNotice.Shade.Length;
            var rings = state.Rings ? Rings(state, PixelNotice.Light, PixelNotice.Shade) : null;
            var cells = Grid.Fill(rings is null ? 0 : count);
            int columns = cells.Length / all;
            (int From, int To) At(int e, bool mirrored) => e == Grid.Columns ? (left + e * cell, left + e * cell + Grid.Middle)
                : mirrored ? (right - (e + 1) * cell, right - e * cell) : (left + e * cell, left + (e + 1) * cell);
            // The rings, and the island's material in runs of rows.
            for (int c = 0; c < columns; c++)
            {
                int e = c - PixelNoticeGrid.Pad;
                var column = cells.Slice(c * all, all);
                for (int side = 0; side < (e == Grid.Columns ? 1 : 2); side++)
                {
                    var (x0, x1) = At(e, side == 1);
                    for (int i = 0; i < all; i++)
                    {
                        byte shows = column[i];
                        if (shows == 0) continue;
                        int from = i;
                        if (shows < PixelNoticeGrid.Island)
                        {
                            Box(pixels, width, height, x0, top + Grid.RowAt[i], x1, top + Grid.RowAt[i + 1], rings![shows]);
                            continue;
                        }
                        while (i + 1 < all && column[i + 1] >= PixelNoticeGrid.Island) i++;
                        Material(pixels, width, height, state, _material, x0, top + Grid.RowAt[from], x1, top + Grid.RowAt[i + 1]);
                    }
                }
            }
            // The edge: a bevel at rest, lit on the sides that face up and left; while the light shows, all of it in the light.
            int rim = _rim;
            uint[] lit = _light, shaded = _shade;
            if (state.Flash > 0)
            {
                if (_edgeFor != (state.Flash, state.Light))
                {
                    _edgeFor = (state.Flash, state.Light);
                    _edge = On(Premultiplied(state.Light, PixelNotice.EdgeLight * state.Flash / PixelNotice.Levels), _rim > 0 ? _light : _material, _edge.Length > 0 ? _edge : null);
                }
                lit = shaded = _edge;
                if (rim == 0) rim = cell;
            }
            if (rim == 0) return;
            for (int pass = 0; pass < 2; pass++)
                for (int c = 0; c < columns; c++)
                {
                    int e = c - PixelNoticeGrid.Pad;
                    var column = cells.Slice(c * all, all);
                    for (int side = 0; side < (e == Grid.Columns ? 1 : 2); side++)
                    {
                        var (x0, x1) = At(e, side == 1);
                        for (int i = 0; i < all; i++)
                        {
                            byte shows = column[i];
                            if (shows <= PixelNoticeGrid.Island) continue;
                            int y0 = top + Grid.RowAt[i], y1 = top + Grid.RowAt[i + 1];
                            bool toLeft = (shows & (side == 0 ? PixelNoticeGrid.Outer : PixelNoticeGrid.Inner)) != 0, toRight = (shows & (side == 0 ? PixelNoticeGrid.Inner : PixelNoticeGrid.Outer)) != 0;
                            if (pass == 0)
                            {
                                if ((shows & PixelNoticeGrid.Top) != 0) Material(pixels, width, height, state, lit, x0, y0, x1, y0 + rim);
                                if (toLeft) Material(pixels, width, height, state, lit, x0, y0, x0 + rim, y1);
                            }
                            else
                            {
                                if ((shows & PixelNoticeGrid.Bottom) != 0) Material(pixels, width, height, state, shaded, x0, y1 - rim, x1, y1);
                                if (toRight) Material(pixels, width, height, state, shaded, x1 - rim, y0, x1, y1);
                            }
                        }
                    }
                }
        }

        // The indicator: its own color, brightened towards the light, without material or bevel, and the blocks beside it.
        private void DrawLine(Span<uint> pixels, int width, int height, State state, ReadOnlySpan<(int Beyond, int Row)> beside)
        {
            int left = state.Left + Grid.Inset - X, right = state.Left + state.Width - Grid.Inset - X, top = state.Top - Y;
            int cell = Grid.Cell, all = Grid.RowAt.Length - 1;
            var rings = state.Rings ? Rings(state, PixelNotice.LineLight, PixelNotice.LineShade) : null;
            double toLight = PixelNotice.LineBody * state.Flash / PixelNotice.Levels;
            byte Mix(byte from, byte to) => (byte)Math.Round(from + (to - from) * toLight);
            uint body = Premultiplied(Color.FromArgb(Mix(state.Line.A, state.LineLight.A), Mix(state.Line.R, state.LineLight.R), Mix(state.Line.G, state.LineLight.G),
                Mix(state.Line.B, state.LineLight.B)), _surfaceOpacity);
            var cells = Grid.Fill(rings is null ? 0 : PixelNotice.LineShade.Length);
            for (int c = 0; c < cells.Length / all; c++)
            {
                int e = c - PixelNoticeGrid.Pad;
                for (int i = 0; i < all; i++)
                {
                    byte shows = cells[c * all + i];
                    if (shows == 0) continue;
                    uint color = shows >= PixelNoticeGrid.Island ? body : rings![shows];
                    int y0 = top + Grid.RowAt[i], y1 = top + Grid.RowAt[i + 1];
                    if (e == Grid.Columns) { Box(pixels, width, height, left + e * cell, y0, left + e * cell + Grid.Middle, y1, color); continue; }
                    Box(pixels, width, height, left + e * cell, y0, left + (e + 1) * cell, y1, color);
                    Box(pixels, width, height, right - (e + 1) * cell, y0, right - e * cell, y1, color);
                }
            }
            foreach (var (beyond, row) in beside)
            {
                int near = Math.Min(row, Grid.Rows - 1) + PixelNoticeGrid.Pad, far = Math.Max(0, Grid.Rows - 1 - row) + PixelNoticeGrid.Pad;
                Box(pixels, width, height, left - (beyond + 1) * cell, top + Grid.RowAt[near], left - beyond * cell, top + Grid.RowAt[near + 1], body);
                Box(pixels, width, height, right + beyond * cell, top + Grid.RowAt[far], right + (beyond + 1) * cell, top + Grid.RowAt[far + 1], body);
            }
        }

        private static int Mod(int value, int by) => (value % by + by) % by;

        private static uint Premultiplied(Color color, double opacity)
        {
            double a = color.A * Math.Clamp(opacity, 0, 1) / 255;
            return (uint)Math.Round(a * 255) << 24 | (uint)Math.Round(color.R * a) << 16 | (uint)Math.Round(color.G * a) << 8 | (uint)Math.Round(color.B * a);
        }

        private static uint Scale(uint color, double by)
        {
            if (by >= 1) return color;
            uint Part(int shift) => (uint)Math.Round((color >> shift & 255) * by) << shift;
            return Part(24) | Part(16) | Part(8) | Part(0);
        }

        private static uint Over(uint under, uint over)
        {
            uint rest = 255 - (over >> 24);
            if (rest == 255) return under;
            uint Part(int shift) => Math.Min(255, (over >> shift & 255) + ((under >> shift & 255) * rest + 127) / 255) << shift;
            return Part(24) | Part(16) | Part(8) | Part(0);
        }
    }
}
