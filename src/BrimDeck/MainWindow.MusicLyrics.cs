using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BrimDeck.Core;

namespace BrimDeck;

public partial class MainWindow
{
    // Player / lyrics column split (MusicLayout.DefaultInfoShare). Session only; the drag grip writes it.
    private double _musicInfoShare = MusicLayout.DefaultInfoShare;
    private FrameworkElement? _musicSplitInfo, _musicSplitLyrics;
    // Beside the cover the titles take what the cover leaves of the information column (MusicColumns), so a drag resizes them.
    private FrameworkElement? _musicSplitTitles;
    private double _musicSplitTitlesTrim;
    // The cover sizes the page was built with; a drag that ends with other sizes builds the page again.
    private (double Above, double Beside) _musicSplitCover;
    private Border? _musicSplitGrip;
    private double _musicSplitBody, _musicSplitBarsClear;
    private bool _musicSplitDrag;
    private double _musicSplitStartX, _musicSplitStartShare;

    // The timed lyrics (BuildTimedLyrics): the lines sung before the current one and the current line's top stand in fixed
    // places for the whole page; the lines after it follow right under it, so a line of one row leaves no gap, and those that
    // no longer fit under a line of more rows are hidden. The counts come from the window at a current line of one row, the
    // current one in the middle (MusicLayout.LinesBefore: of an even count of lines, the upper of the two middle ones).
    //
    // A new line moves everything up (AdvanceLyrics): a new set of lines, laid out for the new line, slides into place from where
    // its lines stood in the old set, while the old set slides up out of the window. The lines both sets show move together, so
    // each is drawn once; only the two that change cross-fade: the old current line into the line just sung, and the line after
    // it into the new current line. The lines after it settle under the new line however many rows it takes.
    private Grid? _lyricView;
    private Decorator? _lyricStack, _lyricLeaving;
    private StackPanel? _lyricRest;
    private TranslateTransform? _lyricShift, _lyricCurrShift, _lyricRestShift;
    private readonly List<TextBlock> _lyricBefore = [], _lyricAfter = [];
    // The current line's translation, under it in smaller type; Height 0 and collapsed while the line has none.
    private MusicMarquee? _lyricTranslation;
    private bool _lyricBilingual;
    private string _lyricShown = "";
    private int _lyricWrapLines = 2, _lyricBeforeCount, _lyricAfterCount;
    private double _lyricDimLine, _lyricDimFont, _lyricCurLine, _lyricCurFont, _lyricViewHeight, _lyricOffset;
    private double _lyricTransFont, _lyricTransLine;
    private const int LyricTranslationRows = 2;
    private TextAlignment _lyricAlign;
    // A line change's move, in milliseconds.
    private const int LyricMove = 320;
    private static readonly CubicEase LyricSlideEase = Freeze(new CubicEase { EasingMode = EasingMode.EaseInOut });
    private static readonly SineEase LyricFadeEase = Freeze(new SineEase { EasingMode = EasingMode.EaseInOut });
    private static T Freeze<T>(T value) where T : Freezable { value.Freeze(); return value; }
    // The equalizer at the top right of the column layout (MusicColumns): whether text from a height of the area down to another
    // meets it, the window's top in that area, and the room a line beside it leaves free. Only the lines and rows whose text is
    // level with it are cut: a line's text is its font's height in the middle of the line, so the room above and below the text
    // of a tall line may pass by the bars.
    private Func<double, double, bool>? _lyricMeetsBars;
    private double _lyricViewTop, _lyricBarsRoom;
    private double LyricInset(double top, double height, double font) =>
        _lyricMeetsBars?.Invoke(_lyricViewTop + top + (height - font) / 2, font) == true ? _lyricBarsRoom : 0;
    private void ClearBars(TextBlock line, double top)
    {
        var margin = new Thickness(0, 0, LyricInset(top, _lyricDimLine, _lyricDimFont), 0);
        if (line.Margin != margin) line.Margin = margin;
    }
    // Where the current line begins in the window.
    private double LyricCurrentTop => _lyricOffset + _lyricBeforeCount * _lyricDimLine;
    // How tall the current line is now: its rows (FitLyricCurrentHost) and, when it has one, its translation under them.
    private double LyricCurrentTextHeight => _lyricCurrent is { Height: > 0 and var height } && double.IsFinite(height) ? height : _lyricCurLine;
    private double LyricTranslationHeight
    {
        get
        {
            if (_lyricTranslation is not { Visibility: Visibility.Visible, Height: > 0 } || !double.IsFinite(_lyricTranslation.Height) || _lyricTranslation.Text.Length == 0) return 0;
            return _lyricTranslation.Height;
        }
    }
    private double LyricCurrentHeight => LyricCurrentTextHeight + LyricTranslationHeight;

    // Sizes the current line to its wrapped rows (1..WrapLines); a row level with the equalizer wraps narrower. The translation
    // under it wraps the same way (at most LyricTranslationRows rows), and the lines after it then follow under both
    // (FitLyricAfter).
    private void FitLyricCurrentHost()
    {
        if (_lyricCurrent is null || _lyricView is null || _lyricCurLine <= 0) return;
        double width = _lyricView.ActualWidth;
        if (width > 0)
        {
            double measured = _lyricCurrent.MeasureWrapHeight(width);
            double height = measured > 0 ? Math.Clamp(Math.Ceiling(measured), _lyricCurLine, _lyricCurLine * _lyricWrapLines) : _lyricCurLine;
            if (Math.Abs(_lyricCurrent.Height - height) >= .5) _lyricCurrent.Height = height;
            FitLyricTranslation(width, height);
        }
        FitLyricAfter();
    }
    // Sizes the current line's translation to its wrapped rows under the line's text (none while it is hidden or empty).
    private void FitLyricTranslation(double width, double textHeight)
    {
        if (_lyricTranslation is not { } translation) return;
        if (translation.Visibility != Visibility.Visible || translation.Text.Length == 0) { if (translation.Height != 0) translation.Height = 0; return; }
        double top = LyricCurrentTop + textHeight;
        int rows = Math.Clamp((int)((_lyricViewHeight - top + .5) / _lyricTransLine), 0, LyricTranslationRows);
        if (rows == 0) { translation.Height = 0; return; }
        translation.WrapLines = rows;
        translation.RowInsets = _lyricMeetsBars is null ? null : Enumerable.Range(0, rows)
            .Select(row => LyricInset(top + row * _lyricTransLine, _lyricTransLine, _lyricTransFont)).ToArray();
        double measured = translation.MeasureWrapHeight(width);
        translation.Height = Math.Clamp(Math.Ceiling(measured), _lyricTransLine, _lyricTransLine * rows);
    }
    // The lines after the current one stand under it; those that would reach past the window are hidden.
    private void FitLyricAfter()
    {
        double top = LyricCurrentTop + LyricCurrentHeight;
        for (int i = 0; i < _lyricAfter.Count; i++)
        {
            _lyricAfter[i].Visibility = top + (i + 1) * _lyricDimLine <= _lyricViewHeight + .5 ? Visibility.Visible : Visibility.Hidden;
            ClearBars(_lyricAfter[i], top + i * _lyricDimLine);
        }
    }

    private TextBlock LyricNeighbor(Brush brush, double size, double lineHeight, TextAlignment align)
    {
        var block = new BrowserLabel
        {
            FontSize = size,
            Foreground = brush,
            Height = lineHeight,
            LineHeight = lineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = align,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        return block;
    }

    // A window `height` tall of the current line (wrapped over 2–3 rows) and the lines around it. meetsBars: the equalizer at
    // the top right of the area the window is centred in, `areaHeight` tall, which the lines and rows level with it keep clear of
    // by barsRoom.
    private FrameworkElement BuildTimedLyrics(MusicMetrics c, double currentFont, double currentLine,
        int wrapLines, double height, TextAlignment align, Visibility visibility,
        double areaHeight = 0, Func<double, double, bool>? meetsBars = null, double barsRoom = 0)
    {
        _lyricWrapLines = Math.Clamp(Math.Max(2, wrapLines), 2, 3);
        _lyricDimLine = c.LyricLine; _lyricDimFont = c.Lyric;
        _lyricTransFont = _lyricDimFont; _lyricTransLine = _lyricDimLine;
        _lyricCurLine = currentLine; _lyricCurFont = currentFont;
        _lyricAlign = align;
        _lyricViewHeight = Math.Max(currentLine, height);
        // Keep a row for the translation even while the current line is a credit or a pause.
        _lyricBilingual = Settings.MusicLyricsTranslation && _lyrics.HasTranslations && _lyricViewHeight >= currentLine + _lyricTransLine;
        double slot = currentLine + (_lyricBilingual ? _lyricTransLine : 0);
        int others = Math.Max(0, (int)Math.Floor((_lyricViewHeight - slot) / _lyricDimLine + 1e-9));
        _lyricBeforeCount = MusicLayout.LinesBefore(others); _lyricAfterCount = others - _lyricBeforeCount;
        _lyricOffset = Math.Floor((_lyricViewHeight - slot - others * _lyricDimLine) / 2);
        if (_lyricBilingual) _lyricWrapLines = Math.Clamp((int)((_lyricViewHeight - LyricCurrentTop - _lyricTransLine) / currentLine), 1, _lyricWrapLines);
        _lyricMeetsBars = meetsBars; _lyricBarsRoom = barsRoom;
        _lyricViewTop = (areaHeight - _lyricViewHeight) / 2;
        _lyricLeaving = null;

        _lyricView = new ClipGrid { ClipToBounds = true };
        _lyricView.SizeChanged += (_, e) => { if (e.WidthChanged) FitLyricCurrentHost(); };
        _lyricView.Children.Add(_lyricStack = NewLyricStack(out _lyricShift, out _lyricCurrShift, out _lyricRest, out _lyricRestShift));
        var view = new ClipBorder
        {
            Height = _lyricViewHeight,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = visibility,
            Child = _lyricView,
        };
        AutomationProperties.SetName(view, Loc.T("歌词", "Lyrics"));
        _lyricShown = "";
        return view;
    }

    // One set of lines in their places: the lines sung before the current one in the lines' quieter color, the current line,
    // and the lines after it. The fields name this set's lines.
    private Decorator NewLyricStack(out TranslateTransform shift, out TranslateTransform currentShift, out StackPanel rest, out TranslateTransform restShift)
    {
        _lyricBefore.Clear(); _lyricAfter.Clear();
        shift = new TranslateTransform();
        // The layout clip belongs to the moving lines. Translate their parent so that the clip travels with them.
        var stack = new ClipStack { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, _lyricOffset, 0, 0) };
        for (int i = 0; i < _lyricBeforeCount; i++)
        {
            var line = LyricNeighbor(UI.Brush(Look.Tertiary), _lyricDimFont, _lyricDimLine, _lyricAlign);
            ClearBars(line, _lyricOffset + i * _lyricDimLine);
            _lyricBefore.Add(line); stack.Children.Add(line);
        }
        currentShift = new TranslateTransform();
        _lyricCurrent = new MusicMarquee
        {
            FontSize = _lyricCurFont,
            Height = _lyricCurLine,
            FontWeight = FontWeights.SemiBold,
            CenterWhenFits = _lyricAlign == TextAlignment.Center,
            Wrap = true,
            WrapLines = _lyricWrapLines,
            ScrollAllowed = false,
            Foreground = LyricInk,
            Backdrop = Look.MarqueeBackdrop,
            InkFade = Look.InkFade,
            PanelLayer = PanelLayerOn,
        };
        // The current line's top never moves, so which of its rows are level with the equalizer is known now.
        double top = LyricCurrentTop;
        var insets = Enumerable.Range(0, _lyricWrapLines).Select(row => LyricInset(top + row * _lyricCurLine, _lyricCurLine, _lyricCurFont)).ToArray();
        if (insets.Any(inset => inset > 0)) _lyricCurrent.RowInsets = insets;
        // The line and its translation move together as one block (currentShift); the translation sits under the line's text.
        var currentHost = new ClipStack();
        currentHost.Children.Add(_lyricCurrent);
        _lyricTranslation = !_lyricBilingual ? null : new MusicMarquee
        {
            FontSize = _lyricTransFont,
            Height = 0,
            Foreground = _lyricCurrent.Foreground,
            CenterWhenFits = _lyricAlign == TextAlignment.Center,
            Wrap = true,
            ScrollAllowed = false,
            Backdrop = Look.MarqueeBackdrop,
            InkFade = Look.InkFade,
            PanelLayer = PanelLayerOn,
            Visibility = Visibility.Collapsed,
        };
        if (_lyricTranslation is not null) currentHost.Children.Add(_lyricTranslation);
        stack.Children.Add(new Decorator { Child = currentHost, RenderTransform = currentShift });
        restShift = new TranslateTransform();
        rest = new ClipStack();
        for (int i = 0; i < _lyricAfterCount; i++)
        {
            var line = LyricNeighbor(UI.Brush(Look.Secondary), _lyricDimFont, _lyricDimLine, _lyricAlign);
            _lyricAfter.Add(line); rest.Children.Add(line);
        }
        stack.Children.Add(new Decorator { Child = rest, RenderTransform = restShift });
        _lyricNext = _lyricAfter.FirstOrDefault();
        FitLyricAfter();
        return new Decorator { Child = stack, RenderTransform = shift };
    }

    // Karaoke while the line holds; a new line moves the lines up (AdvanceLyrics). The translation under the current line
    // changes with it.
    private void UpdateTimedLyrics(string current, IReadOnlyList<string> before, IReadOnlyList<string> after, string translation, IReadOnlyList<LyricWord>? words, LyricSweep sweep)
    {
        if (_lyricCurrent is null) return;
        if (current != _lyricShown)
        {
            bool advance = _lyricShown.Length > 0 && current.Length > 0 && Animates && _lyricView is not null && _lyricView.ActualWidth > 0;
            if (advance) AdvanceLyrics(current, before, after, translation);
            else { EndLyricMove(); ApplyLyricTexts(current, before, after, translation); }
            _lyricShown = current;
        }
        else
        {
            SetLyricNeighbors(before, after);
            if (SetLyricTranslation(translation)) FitLyricCurrentHost();
        }
        _lyricCurrent.Karaoke(words, Animated(sweep));
        _lyricTranslation?.FollowKaraoke(_lyricCurrent);
    }
    // The translation under the current line; true when its text or visibility changed. It is measured for its wrapped rows
    // by FitLyricCurrentHost after the text is set, so it takes room under the line only while it has text.
    private bool SetLyricTranslation(string translation)
    {
        if (_lyricTranslation is not { } block) return false;
        string text = translation ?? "";
        bool changed = false;
        if (block.Text != text) { block.Text = text; changed = true; }
        var visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (block.Visibility != visibility) { block.Visibility = visibility; changed = true; }
        if (text.Length == 0 && block.Height != 0) block.Height = 0;
        return changed;
    }

    // The lines before the current one are filled from the bottom, so the line just sung stays next to it; those after it from the top.
    private void SetLyricNeighbors(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        for (int i = 0; i < _lyricBefore.Count; i++)
        {
            int from = before.Count - _lyricBefore.Count + i;
            string text = from >= 0 ? before[from] : "";
            if (_lyricBefore[i].Text != text) _lyricBefore[i].Text = text;
        }
        for (int i = 0; i < _lyricAfter.Count; i++)
        {
            string text = i < after.Count ? after[i] : "";
            if (_lyricAfter[i].Text != text) _lyricAfter[i].Text = text;
        }
    }

    private void ApplyLyricTexts(string current, IReadOnlyList<string> before, IReadOnlyList<string> after, string translation)
    {
        _lyricCurrent!.Text = current;
        SetLyricNeighbors(before, after);
        SetLyricTranslation(translation);
        FitLyricCurrentHost();
    }

    internal static DoubleAnimation LyricSlide(double from, double to) => Soft.Fade(from, to, LyricMove, LyricSlideEase);

    private void AdvanceLyrics(string current, IReadOnlyList<string> before, IReadOnlyList<string> after, string translation)
    {
        EndLyricMove();
        var view = _lyricView!;
        // The old set: of its lines only those the new set does not show in their places stay drawn: the first line before the
        // current one, which leaves at the top, and the current line and the one after it, which fade as they rise.
        var old = _lyricStack!;
        var oldShift = _lyricShift!;
        var oldNext = _lyricAfter.FirstOrDefault();
        var oldNextShift = new TranslateTransform();
        var oldCurrent = _lyricCurrent!;
        var oldTranslation = _lyricTranslation;
        double oldHeight = LyricCurrentHeight;
        for (int i = 1; i < _lyricBefore.Count; i++) _lyricBefore[i].Visibility = Visibility.Hidden;
        for (int i = 1; i < _lyricAfter.Count; i++) _lyricAfter[i].Visibility = Visibility.Hidden;
        if (oldNext is not null) oldNext.RenderTransform = oldNextShift;

        // The lines slide and fade with no layout, which the window's layer does not follow: the old current line's sweep goes
        // back to WPF, and the new line's goes to the layer once the lines rest (EndLyricMove).
        oldCurrent.LayerPaused = true;
        if (oldTranslation is not null) oldTranslation.LayerPaused = true;
        var stack = NewLyricStack(out var shift, out var currentShift, out var rest, out var restShift);
        _lyricCurrent!.LayerPaused = true;
        if (_lyricTranslation is not null) _lyricTranslation.LayerPaused = true;
        view.Children.Add(stack);
        ApplyLyricTexts(current, before, after, translation);
        _lyricStack = stack; _lyricShift = shift; _lyricCurrShift = currentShift; _lyricRest = rest; _lyricRestShift = restShift; _lyricLeaving = old;
        double height = LyricCurrentHeight;
        var sung = _lyricBefore.LastOrDefault();

        // Everything rises by a line. Beyond that the line after the current one rises from under the old current line to the
        // current line's place (the old current line's height in all), and the lines after it from under the old line after it
        // to under the new current line.
        void Slide(TranslateTransform target, double from, double to, Action? done = null)
        {
            var slide = LyricSlide(from, to);
            if (done is not null) slide.Completed += (_, _) => done();
            target.BeginAnimation(TranslateTransform.YProperty, slide);
        }
        double further = oldHeight - _lyricDimLine;
        Slide(oldShift, 0, -_lyricDimLine);
        Slide(oldNextShift, 0, -further);
        Slide(shift, _lyricDimLine, 0, () => { if (ReferenceEquals(_lyricLeaving, old)) EndLyricMove(); });
        Slide(currentShift, further, 0);
        Slide(restShift, oldHeight - height, 0);
        // The old current line and the line after it fade out over the first part of the move, the new current line and the line
        // just sung fade in over the last part, so the two never show at full strength together.
        Fade(oldCurrent, 1, 0, 0, .6);
        if (oldTranslation is not null) Fade(oldTranslation, 1, 0, 0, .6);
        if (oldNext is not null) Fade(oldNext, 1, 0, 0, .6);
        Fade(_lyricCurrent!, 0, 1, .3, 1);
        if (_lyricTranslation is { Visibility: Visibility.Visible } newTranslation) Fade(newTranslation, 0, 1, .3, 1);
        if (sung is not null) Fade(sung, 0, 1, .3, 1);
        // Lines after it that the window did not show before, now that the new current line leaves them room, fade in.
        for (int i = 0; i < _lyricAfter.Count; i++)
            if (_lyricAfter[i].Visibility == Visibility.Visible && LyricCurrentTop + oldHeight + (i + 2) * _lyricDimLine > _lyricViewHeight + .5)
                Fade(_lyricAfter[i], 0, 1, .3, 1);
        void Fade(UIElement element, double from, double to, double start, double end)
        {
            element.Opacity = from;
            element.BeginAnimation(UIElement.OpacityProperty, new OpacityFade(from, to, TimeSpan.FromMilliseconds(LyricMove * (end - start)))
            { BeginTime = TimeSpan.FromMilliseconds(LyricMove * start), EasingFunction = LyricFadeEase });
        }
    }

    // Ends a line change at once: the old set goes, and the new one stands in its place.
    private void EndLyricMove()
    {
        if (_lyricLeaving is { } old) { _lyricView?.Children.Remove(old); _lyricLeaving = null; }
        foreach (var shift in new[] { _lyricShift, _lyricCurrShift, _lyricRestShift })
            if (shift is not null) SetImmediate(shift, TranslateTransform.YProperty, 0d);
        if (_lyricCurrent is not null) { SetImmediate(_lyricCurrent, UIElement.OpacityProperty, 1d); _lyricCurrent.LayerPaused = false; }
        if (_lyricTranslation is not null) { SetImmediate(_lyricTranslation, UIElement.OpacityProperty, 1d); _lyricTranslation.LayerPaused = false; }
        foreach (var line in _lyricBefore) SetImmediate(line, UIElement.OpacityProperty, 1d);
        foreach (var line in _lyricAfter) SetImmediate(line, UIElement.OpacityProperty, 1d);
    }

    // Whole lyrics for the untimed view (no timeline): the lines in the lyric's color, each with its translation under it in
    // a smaller type when it has one. Without translations this is the single wrapped text the panel has always shown.
    private FrameworkElement UntimedLyricsText(double font, double line, TextAlignment align)
    {
        bool instrumental = _lyrics.Instrumental && _lyrics.Lines.Count == 0;
        if (instrumental || !Settings.MusicLyricsTranslation || !_lyrics.HasTranslations)
        {
            var text = UI.Line(instrumental ? "♪" : string.Join("\n", _lyrics.Lines.Select(lyric => lyric.Text)), font, Look.Secondary);
            text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = align;
            text.LineHeight = line; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            return text;
        }
        var panel = new StackPanel();
        double transFont = Math.Max(10, Math.Round(font * .86 * 2, MidpointRounding.AwayFromZero) / 2);
        double transLine = Math.Round(line * .9, MidpointRounding.AwayFromZero);
        foreach (var lyric in _lyrics.Lines)
        {
            var text = UI.Line(lyric.Text, font, Look.Secondary);
            text.TextWrapping = TextWrapping.Wrap; text.TextAlignment = align;
            text.LineHeight = line; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            panel.Children.Add(text);
            if (lyric.Translation.Length == 0) continue;
            var trans = UI.Line(lyric.Translation, transFont, Look.Secondary);
            trans.TextWrapping = TextWrapping.Wrap; trans.TextAlignment = align;
            trans.LineHeight = transLine; trans.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            trans.Margin = new Thickness(0, 0, 0, 2);
            panel.Children.Add(trans);
        }
        return panel;
    }

    private FrameworkElement MusicLyricsSplitGrip(MusicLayout layout, MusicColumns columns, double inset, bool cover)
    {
        var line = new Border
        {
            Width = 1,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(1),
            Background = UI.Brush(Look.Hairline),
            IsHitTestVisible = false,
        };
        var grip = new Border
        {
            Width = 14,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(columns.InfoWidth + columns.DividerGap - 6.5, inset, 0, inset),
            Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE,
            Child = line,
        };
        AutomationProperties.SetName(grip, Loc.T("调整歌词栏宽度", "Resize lyrics column"));
        void Paint(bool lit)
        {
            line.Width = _musicSplitDrag || lit ? 2 : 1;
            line.Background = UI.Brush(_musicSplitDrag ? Look.Accent : lit ? Look.Track : Look.Hairline);
        }
        grip.MouseEnter += (_, _) => Paint(true);
        grip.MouseLeave += (_, _) => { if (!_musicSplitDrag) Paint(false); };
        grip.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _dragPress = null;
            _musicSplitDrag = true;
            _musicSplitStartX = PixelClip.Position(e, grip.Parent as UIElement ?? grip).X;
            _musicSplitStartShare = _musicInfoShare;
            _musicSplitBody = layout.BodyWidth;
            Paint(true);
            grip.CaptureMouse();
            e.Handled = true;
        };
        grip.MouseMove += (_, e) =>
        {
            if (!_musicSplitDrag || e.LeftButton != MouseButtonState.Pressed) return;
            double x = PixelClip.Position(e, grip.Parent as UIElement ?? grip).X;
            double share = MusicLayout.ClampInfoShare(_musicSplitStartShare + (x - _musicSplitStartX) / Math.Max(1, _musicSplitBody));
            if (Math.Abs(share - _musicInfoShare) < .002) return;
            _musicInfoShare = share;
            ApplyMusicLyricsSplit(layout.Columns(true, cover, _musicInfoShare), inset);
            e.Handled = true;
        };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            if (!_musicSplitDrag) return;
            _musicSplitDrag = false;
            grip.ReleaseMouseCapture();
            Paint(grip.IsMouseOver);
            e.Handled = true;
        };
        grip.LostMouseCapture += (_, _) =>
        {
            _musicSplitDrag = false;
            Paint(grip.IsMouseOver);
            // The cover above the titles, or beside them, follows the column's width: once the drag ends, a split that gives it
            // another size or place builds the page again.
            Dispatcher.BeginInvoke(() =>
            {
                if (_musicSplitGrip != grip || !IsMusicPage) return;
                var settled = layout.Columns(true, cover, _musicInfoShare);
                if ((settled.Cover, settled.SideCover) == _musicSplitCover) return;
                _musicRenderKey = ""; RenderMusic();
            });
        };
        _musicSplitGrip = grip;
        return grip;
    }

    private void ApplyMusicLyricsSplit(MusicColumns columns, double inset)
    {
        if (_musicSplitInfo is { } info) info.Width = columns.InfoWidth;
        if (_musicSplitTitles is { } titles) titles.Width = Math.Max(0, columns.InfoWidth - _musicSplitTitlesTrim);
        if (_musicSplitLyrics is { } lyrics)
        {
            lyrics.Width = Math.Max(0, columns.LyricsWidth - _musicSplitBarsClear);
            lyrics.Margin = new Thickness(columns.LyricsX, 0, 0, 0);
        }
        if (_musicSplitGrip is { } grip)
            grip.Margin = new Thickness(columns.InfoWidth + columns.DividerGap - 6.5, inset, 0, inset);
    }
}
