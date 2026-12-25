using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vortice.DirectWrite;
using WpfRun = System.Windows.Media.GlyphRun;
using NativeRun = Vortice.DirectWrite.GlyphRun;

namespace BrimDeck;

internal static partial class BrowserRaster
{
    private static readonly Dictionary<FaceId, IDWriteFontFace> Faces = [];
    private static IDWriteInMemoryFontFileLoader? _loader;

    // What tells one of WPF's faces from another. The file is not enough: every weight and optical size of a variable font
    // (Segoe UI Variable has Small, Text and Display in five weights each) is an instance in one file under one face index, and
    // GlyphTypeface.Equals compares only the file and the simulations. Uri equality ignores the fragment, which WPF uses for
    // the face index in a TTC (e.g. Microsoft YaHei and Microsoft YaHei UI), so the file is kept as text.
    private sealed record FaceId(string File, StyleSimulations Simulations, int Weight, int Stretch, Vortice.DirectWrite.FontStyle Style, string Family)
    {
        // WPF builds the names anew on every call. Read them once for each GlyphTypeface.
        private static readonly ConditionalWeakTable<GlyphTypeface, FaceId> Known = new();
        private static readonly System.Globalization.CultureInfo English = System.Globalization.CultureInfo.GetCultureInfo("en-US");

        internal static FaceId Of(GlyphTypeface type) => Known.GetValue(type, static face =>
        {
            // The Win32 family names the optical size too ("Segoe UI Variable Display Semibold"); FamilyNames leaves it out.
            var names = face.Win32FamilyNames;
            if (!names.TryGetValue(English, out var family)) family = names.Values.FirstOrDefault() ?? "";
            return new(face.FontUri.AbsoluteUri, face.StyleSimulations, face.Weight.ToOpenTypeWeight(), face.Stretch.ToOpenTypeStretch(),
                face.Style == FontStyles.Normal ? Vortice.DirectWrite.FontStyle.Normal : face.Style == FontStyles.Italic ? Vortice.DirectWrite.FontStyle.Italic
                : Vortice.DirectWrite.FontStyle.Oblique, family);
        });
    }

    internal static IDWriteFontFace Face(GlyphTypeface type)
    {
        var id = FaceId.Of(type);
        if (Faces.TryGetValue(id, out var known)) return known;
        uint.TryParse(type.FontUri.Fragment.TrimStart('#'), out uint index);
        var simulations = (FontSimulations)(int)type.StyleSimulations;
        using var file = FontFile(type);
        IDWriteFontFace face;
        using (var reference = Write.CreateFontFaceReference(file, index, simulations)) face = reference.CreateFontFace();
        // The file and index alone open a variable font at its default instance.
        if (IsVariable(face) && Instance(file, index, id) is { } instance)
        {
            face.Dispose();
            face = instance;
        }
        if (Faces.Count >= 128) ClearFaces();
        return Faces[id] = face;
    }

    private static unsafe IDWriteFontFile FontFile(GlyphTypeface type)
    {
        if (type.FontUri.IsFile) return Write.CreateFontFileReference(type.FontUri.LocalPath, null);
        // Clock faces embedded as WPF pack resources have no filesystem path.
        using var stream = type.GetFontStream();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        using var factory = Write.QueryInterface<IDWriteFactory5>();
        if (_loader is null)
        {
            _loader = factory.CreateInMemoryFontFileLoader();
            factory.RegisterFontFileLoader(_loader);
        }
        fixed (byte* bytes = copy.GetBuffer())
            return _loader.CreateInMemoryFontFileReference(factory, (nint)bytes, (uint)copy.Length, null);
    }

    private static bool IsVariable(IDWriteFontFace face)
    {
        using var variable = face.QueryInterfaceOrNull<IDWriteFontFace5>();
        return variable is not null && variable.HasVariations();
    }

    // The named instance of a variable font that WPF laid the text out with, looked up in the font's own file, so that it is
    // found for a font that is not installed too. Null where the file names no such instance.
    private static IDWriteFontFace? Instance(IDWriteFontFile file, uint index, FaceId id)
    {
        using var factory = Write.QueryInterface<IDWriteFactory5>();
        using var builder = factory.CreateFontSetBuilder();
        builder.AddFontFile(file);
        using var instances = builder.CreateFontSet();
        // A Win32 family has at most a regular, a bold and their italics.
        using var family = instances.GetMatchingFonts([new FontProperty { PropertyId = FontPropertyId.Win32FamilyName, PropertyValue = id.Family, LocaleName = "" }], 1);
        for (uint i = 0; i < family.FontCount; i++)
        {
            using var reference = family.GetFontFaceReference(i);
            if (reference.FontFaceIndex != index) continue;
            // With the simulations applied, DirectWrite reports a simulated bold or slant as WPF does.
            var face = reference.CreateFontFaceWithSimulations((FontSimulations)(int)id.Simulations);
            if ((int)face.Weight == id.Weight && (int)face.Stretch == id.Stretch && face.Style == id.Style) return face;
            face.Dispose();
        }
        return null;
    }

    internal static void ClearFaces()
    {
        foreach (var face in Faces.Values) face.Dispose();
        Faces.Clear();
        ClearRunImages();
    }

    internal static void ClearRunImages()
    {
        SharedRuns.Clear();
    }

#if MEM_BENCH
    internal static object BenchStats() => new { faces = Faces.Count, modes = Modes.Count, sharedRuns = SharedRuns.Count, sharedBytes = SharedRuns.Bytes };
#endif

    private readonly record struct RunKey(PixelGrid Grid, int Width, int Height, Color Ink, Color? Ground, TextGlow.Map? Glow);
    private static readonly ConditionalWeakTable<WpfRun, Shape> Shapes = new();

    // Fresh TextBlocks and FormattedTexts can produce distinct GlyphRuns for exactly the
    // same line. Keep the shaped data in the key, including kerning and fallback font.
    private sealed class Shape(WpfRun run) : IEquatable<Shape>
    {
        private readonly WpfRun _run = run;
        private readonly FaceId _face = FaceId.Of(run.GlyphTypeface);
        private readonly int _hash = Hash(run);

        private static int Hash(WpfRun value)
        {
            var hash = new HashCode();
            hash.Add(FaceId.Of(value.GlyphTypeface));
            hash.Add(value.FontRenderingEmSize);
            foreach (var index in value.GlyphIndices) hash.Add(index);
            return hash.ToHashCode();
        }

        public override int GetHashCode() => _hash;
        public override bool Equals(object? obj) => obj is Shape other && Equals(other);
        public bool Equals(Shape? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || other._hash != _hash) return false;
            var b = other._run;
            return _face == other._face &&
                _run.FontRenderingEmSize == b.FontRenderingEmSize && _run.BidiLevel == b.BidiLevel &&
                _run.IsSideways == b.IsSideways && _run.GlyphIndices.SequenceEqual(b.GlyphIndices) &&
                _run.AdvanceWidths.SequenceEqual(b.AdvanceWidths) &&
                (_run.GlyphOffsets == b.GlyphOffsets || _run.GlyphOffsets != null && b.GlyphOffsets != null &&
                 _run.GlyphOffsets.SequenceEqual(b.GlyphOffsets));
        }
    }

    private readonly record struct SharedRunKey(Shape Shape, RunKey Key, double X, double Y);
    private static readonly LruCache<SharedRunKey, BitmapSource> SharedRuns = new(capacity: 512, budget: 1024 * 1024);

    // Keep WPF's chosen glyphs, advances and baseline. This preserves line breaks, inline objects,
    // fallback, ellipses, bidirectional text and the hit-test positions used by links and selections.
    internal static void Paint(DrawingContext dc, GlyphRunDrawing drawing, PixelGrid grid, Point origin, Color? ground, TextGlow.Map? glow)
    {
        if (drawing.GlyphRun is not { } run || drawing.ForegroundBrush is not { } brush) return;
        Rect ink = run.ComputeInkBoundingBox();
        if (ink.IsEmpty || run.GlyphIndices.Count == 0) return;
        var baseline = run.BaselineOrigin + (Vector)origin;
        double px = PixelGrid.Quarter(baseline.X * grid.X + grid.PhaseX), py = baseline.Y * grid.Y + grid.PhaseY;
        double left = Math.Floor(px + ink.Left * grid.X) - 2, top = Math.Floor(py + ink.Top * grid.Y) - 2;
        int w = (int)(Math.Ceiling(px + ink.Right * grid.X) + 2 - left);
        int h = (int)(Math.Ceiling(py + ink.Bottom * grid.Y) + 2 - top);
        var dest = new Rect((left - grid.PhaseX) / grid.X, (top - grid.PhaseY) / grid.Y, w / grid.X, h / grid.Y);
        var solid = brush as SolidColorBrush;
        var color = solid?.Color ?? Colors.White;
        var key = new RunKey(grid with { PhaseX = PixelGrid.Phase(px), PhaseY = PixelGrid.Phase(py) }, w, h, color,
            solid is null ? null : ground, solid is null ? null : glow?.InPixels(dest, grid));
        var shared = new SharedRunKey(Shapes.GetValue(run, static glyphs => new Shape(glyphs)), key, Math.Round(px - left, 6), Math.Round(py - top, 6));
        BitmapSource bitmap;
        if (!SharedRuns.TryGetValue(shared, out bitmap))
        {
            var native = new NativeRun { FontFace = Face(run.GlyphTypeface), FontEmSize = (float)run.FontRenderingEmSize,
                BidiLevel = run.BidiLevel, IsSideways = run.IsSideways,
                Indices = run.GlyphIndices.ToArray(), Advances = run.AdvanceWidths.Select(v => (float)v).ToArray(),
                Offsets = run.GlyphOffsets?.Select(v => new GlyphOffset { AdvanceOffset = (float)v.X, AscenderOffset = (float)v.Y }).ToArray() };
            var request = new LayoutRequest("", new TextStyle("", native.FontEmSize, 400));
            var raster = new DirectTextRenderer.RasterKey(request, w, h, grid.X, grid.Y, px - left, py - top, color, default, false, Fonts.Version, false);
            bitmap = RenderMask(raster, color, key.Ground, false, runs => runs.Paint((float)((px - left) / grid.X),
                (float)((py - top) / grid.Y), Vortice.DCommon.MeasuringMode.Natural, native), preserveAdvances: true, glow: key.Glow);
            SharedRuns.Add(shared, bitmap, (long)w * h * 4);
        }
        if (solid is null)
        {
            var mask = new ImageBrush(bitmap) { ViewportUnits = BrushMappingMode.Absolute, Viewport = dest };
            dc.PushOpacityMask(mask);
            dc.DrawRectangle(brush, null, dest);
            dc.Pop();
        }
        else if (solid.Opacity == 1) dc.DrawImage(bitmap, dest);
        else
        {
            dc.PushOpacity(solid.Opacity);
            dc.DrawImage(bitmap, dest);
            dc.Pop();
        }
    }
}

// A retained bitmap must be painted again when its visual changes monitor DPI,
// even when the existing WPF layout and the displayed text still fit exactly.
internal abstract class RasterTextElement : FrameworkElement
{
    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => PixelClip.Take(this, base.GetLayoutClip(layoutSlotSize));
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e) { base.OnPropertyChanged(e); PixelClip.Changed(this, e); }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }
}

internal static class GlyphPaint
{
    private static readonly ConditionalWeakTable<FormattedText, DrawingGroup> Texts = new();

    internal static void Invalidate(FormattedText text) => Texts.Remove(text);

    internal static void Draw(DrawingContext dc, FormattedText text, Point point, Visual? owner = null, bool paintedBackground = false)
    {
        double dpi = text.PixelsPerDip;
        var grid = owner == null ? new PixelGrid(dpi, dpi, 0, 0) : PixelGrid.Of(owner, dpi);
        Draw(dc, text, point, grid, owner is null || paintedBackground ? null : TextSurface.Behind(owner));
    }

    internal static void Draw(DrawingContext dc, FormattedText text, Point point, PixelGrid grid, Color? ground, Brush? brush = null)
    {
        var source = Texts.GetValue(text, value =>
        {
            var group = new DrawingGroup();
            using var ctx = group.Open();
            ctx.DrawText(value, new Point());
            return group;
        });
        Copy(dc, source, grid, point, ground, false, brush);
    }

    internal static void Copy(DrawingContext dc, Drawing drawing, PixelGrid grid, Point at, Color? back, bool glyphsOnly, Brush? ink = null, TextGlow.Map? glow = null)
    {
        if (drawing is GlyphRunDrawing glyph) { BrowserRaster.Paint(dc, ink == null ? glyph : new GlyphRunDrawing(ink, glyph.GlyphRun), grid, at, back, glow); return; }
        if (drawing is DrawingGroup group)
        {
            bool clip = group.ClipGeometry != null;
            bool dim = group.Opacity != 1;
            bool mask = group.OpacityMask != null;
            bool transform = group.Transform is { Value.IsIdentity: false };
            if (transform) dc.PushTransform(group.Transform);
            if (clip) dc.PushClip(group.ClipGeometry);
            if (dim) dc.PushOpacity(group.Opacity);
            if (mask) dc.PushOpacityMask(group.OpacityMask);
            foreach (var child in group.Children) Copy(dc, child, grid, at, back, glyphsOnly, ink, glow);
            if (mask) dc.Pop();
            if (dim) dc.Pop();
            if (clip) dc.Pop();
            if (transform) dc.Pop();
        }
        else if (!glyphsOnly)
        {
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            dc.DrawDrawing(drawing);
            dc.Pop();
        }
    }
}

