using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck.Core;
using MediaState = BrimDeck.Core.MediaState;

namespace BrimDeck;

public partial class MainWindow
{
    // Music backdrop for expanded page or collapsed notch (MusicWashMode). Two cover fields crossfade on track change.
    // _musicWash draws them as fills of the island's outline, with no clip or opacity of its own (MusicWashSurface);
    // _musicWashHost holds it, sized to the island, and is what the row at rest keeps as one picture (UpdateMusicWashCache).
    private MusicWashSurface? _musicWash;
    private Grid? _musicWashHost;
    // Which of the surface's two fields is the one in front: 0, 1, or -1 for none.
    private int _musicWashFront = -1;
    private BitmapSource? _musicWashCover;
    private bool _musicWashCoverReady;
    private Color? _musicWashColor;
    private Color? _musicWashScrimColor;
    private bool _musicWashCompact;
    private bool _musicWashDark;
    private int _musicWashGeneration;
    // The song the staged cover and glow came from. A cover reloaded for the same song keeps them meanwhile; another song
    // without a cover drops them.
    private MediaTrack? _musicWashTrack;
    private void DropStaleMusicWash()
    {
        if (_mediaCover is { } cover && _mediaTrack is { } playing)
        {
            _musicWashTrack = playing;
            if (!ReferenceEquals(cover, _musicWashCover)) { _musicWashCover = cover; _musicWashCoverReady = false; }
            return;
        }
        if (_mediaCover is not null || _mediaTrack is not { } track || _musicWashTrack is not { } staged) return;
        if (staged.Id == track.Id && SameMediaSong(staged, track)) return;
        _musicWashTrack = null; _musicWashCover = null; _musicWashCoverReady = false; _musicWashColor = null; _musicWashFront = -1;
        if (_musicWash is not { } wash) return;
        for (int slot = 0; slot < 2; slot++)
        {
            Soft.Glide(wash, MusicWashSurface.FadeProperty(slot), 0, false);
            wash.SetSource(slot, null);
        }
        wash.SetGlow(null);
    }

    // Mounted on IslandContent so the backdrop stays in place while the expanded page is hidden. Sized to Island (not
    // IslandContent): ExpandedContent stays Hidden when collapsed and would otherwise stretch the wash to the open page.
    private void EnsureMusicWash()
    {
        if (_musicWash is not null) return;
        _musicWashHost = new Grid
        {
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _musicWash = new MusicWashSurface { IsHitTestVisible = false };
        // The cover's colour field (MusicVisuals.CoverField) is blurred and already enlarged smoothly; each of the panel's pixels
        // takes the nearest one of it.
        RenderOptions.SetBitmapScalingMode(_musicWash, BitmapScalingMode.NearestNeighbor);
        _musicWashHost.Children.Add(_musicWash);
        IslandContent.Children.Insert(0, _musicWashHost);
        Island.SizeChanged += OnMusicWashSizeChanged;
    }
    private void OnMusicWashSizeChanged(object sender, SizeChangedEventArgs e) => FitMusicWash();
    private void FitMusicWash()
    {
        if (_musicWash is not { Visibility: Visibility.Visible } || _musicWashHost is null) return;
        double w = Island.ActualWidth, h = Island.ActualHeight;
        if (w <= 0 || h <= 0) return;
        // Size to the island and fill its drawn outline. After collapse SettledClip switches the island's layout clip to a
        // rectangle so scrolling text stays cheap; a wash that filled its box would spill into the corners a moment later.
        var clip = Island.SurfaceClip();
        // The island is measured and drawn in the edge's frame, and the wash lies in the content, which is turned back upright
        // (MainWindow.Edge.cs): on another edge than the top the island's size and outline are turned the same way. Left as they
        // were, the wash kept the shape of a notch hanging from the top: on the bottom edge it filled the corners the island
        // leaves clear, and on a side edge it lay across the column's top end.
        var turn = IslandContent.LayoutTransform.Value;
        if (!turn.IsIdentity)
        {
            turn.Invert();
            var box = Rect.Transform(new Rect(0, 0, w, h), turn);
            turn.Translate(-box.X, -box.Y);
            (w, h) = (box.Width, box.Height);
            clip = TurnedMusicWashClip(clip, turn);
        }
        if (_musicWashHost.Width != w) _musicWashHost.Width = w;
        if (_musicWashHost.Height != h) _musicWashHost.Height = h;
        _musicWash.Fit(w, h, clip.IsEmpty() ? null : clip);
        UpdateMusicWashCache();
    }

    private BitmapCache? _musicWashCache;
    private void UpdateMusicWashCache()
    {
        if (_musicWash is null || _musicWashHost is not { } host) return;
        bool cache = !_expanded && Island.SettledClip && _musicWash.Visibility == Visibility.Visible && host.Width > 0 && host.Height > 0;
        if (!cache)
        {
            if (host.CacheMode is not null) host.CacheMode = null;
            return;
        }
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double render = dpi > 0 ? dpi / SystemScale : 1;
        _musicWashCache ??= new BitmapCache { EnableClearType = false, SnapsToDevicePixels = true };
        if (_musicWashCache.RenderAtScale != render) _musicWashCache.RenderAtScale = render;
        RenderOptions.SetBitmapScalingMode(host, BitmapScalingMode.NearestNeighbor);
        if (!ReferenceEquals(host.CacheMode, _musicWashCache)) host.CacheMode = _musicWashCache;
    }
    // The island's outline in the upright content's coordinates; kept for as long as the outline and the edge stay the same.
    private (Geometry Outline, Matrix Turn, Geometry Clip)? _musicWashClip;
    private Geometry TurnedMusicWashClip(Geometry outline, Matrix turn)
    {
        if (_musicWashClip is { } made && ReferenceEquals(made.Outline, outline) && made.Turn == turn) return made.Clip;
        if (outline.IsEmpty()) return outline;
        var clip = outline.Clone();
        clip.Transform = new MatrixTransform(outline.Transform is { } own ? own.Value * turn : turn);
        clip.Freeze();
        _musicWashClip = (outline, turn, clip);
        return clip;
    }
    private void DressMusicWashScrim()
    {
        if (_musicWash is null) return;
        var surface = Look.ColorOf("surface");
        surface.A = (byte)(Look.Current.IsDark ? 150 : 170);
        if (_musicWashScrimColor == surface) return;
        _musicWashScrimColor = surface;
        _musicWash.SetScrim(surface);
    }
    // A scrolling line fades at its ends by painting them over in the surface's color (MusicMarquee.Backdrop). Over the blurred
    // cover or the cover's glow that paint showed as a dark block at each end, so wherever a backdrop may show the text fades
    // itself instead (InkFade), as over a gradient surface. It follows the setting rather than whether the backdrop shows at
    // the moment, so a line does not change how it fades as the backdrop comes and goes.
    private bool MarqueeInkFade(bool compact) => Look.InkFade
        || !Look.HighContrast && (compact ? Settings.MusicCompactBackdrop : Settings.MusicBackdrop) != MusicBackdrop.None;
    private Color? MarqueeBackdrop(bool compact) => MarqueeInkFade(compact) ? null : Look.MarqueeBackdrop;
    // Expanded music page uses MusicBackdrop; collapsed notch/capsule uses MusicCompactBackdrop (suppressed on the slim Line bar).
    private MusicBackdrop MusicWashMode => MusicBackdropRules.ActiveMode(
        _preview, Look.HighContrast, _expanded, IsMusicPage, EffectiveStyle, Settings.MusicBackdrop, Settings.MusicCompactBackdrop);
    // Modulate the wash with the surface transparency so a translucent panel stays transparent on music too.
    private double MusicWashTargetOpacity(MusicBackdrop mode) => MusicBackdropRules.TargetOpacity(mode, Settings.SurfaceTransparencyOf(_expanded));
    private bool MusicWashWanted
    {
        get
        {
            var mode = MusicWashMode;
            if (mode == MusicBackdrop.None) return false;
            if (_mediaTrack is not { State: not MediaState.Stopped }) return false;
            return mode == MusicBackdrop.Cover
                ? _mediaCover is not null || _musicWashCover is not null
                : _coverGlow is not null || _musicWashColor is not null;
        }
    }
    private bool UsesBackdrop(MusicBackdrop backdrop) =>
        Settings.MusicPage && Settings.MusicBackdrop == backdrop || Settings.MusicCompactBackdrop == backdrop && Settings.MediaWanted;

    // Keep an enabled backdrop ready to show when the panel opens. The default (neither backdrop enabled) needs no visual tree.
    private bool PrepareMusicWash()
    {
        if (_preview || Look.HighContrast || !(UsesBackdrop(MusicBackdrop.Cover) || UsesBackdrop(MusicBackdrop.Glow))
            || _musicWash is null && _mediaCover is null)
        {
            if (_musicWash is { Visibility: Visibility.Visible } wash)
            {
                if (_musicWashHost is { } host) { host.CacheMode = null; host.Visibility = Visibility.Collapsed; }
                wash.Visibility = Visibility.Collapsed;
                Soft.Glide(wash, MusicWashSurface.LevelProperty, 0, false);
            }
            return false;
        }
        EnsureMusicWash();
        DropStaleMusicWash();
        return true;
    }
    private void WarmMusicWash()
    {
        if (PrepareMusicWash()) StageMusicWash();
    }
    // Stages cover/glow and layer visibility. crossfadeCover: image-to-image when a cover is already up.
    private void StageMusicWash(bool crossfadeCover = false)
    {
        if (!_musicWashCoverReady && _musicWashCover is { } cover && UsesBackdrop(MusicBackdrop.Cover))
            ShowMusicWashCover(cover, crossfadeCover);
        bool compact = !_expanded, dark = Look.Current.IsDark;
        if (_coverGlow is { } glow && (_musicWashColor != glow || _musicWashCompact != compact || _musicWashDark != dark))
        {
            _musicWash!.SetGlow(MusicVisuals.CoverGlow(glow, dark, compact));
            _musicWashColor = glow;
            _musicWashCompact = compact;
            _musicWashDark = dark;
        }
        DressMusicWashScrim();
        var mode = MusicWashMode;
        bool show = MusicWashTargetOpacity(mode) > 0;
        bool showCover = show && mode == MusicBackdrop.Cover && _musicWashCover is not null;
        bool showGlow = show && mode == MusicBackdrop.Glow && _musicWashColor is not null;
        _musicWash!.Show(showCover, showGlow);
        _musicWash.Visibility = _musicWashHost!.Visibility = showCover || showGlow ? Visibility.Visible : Visibility.Collapsed;
        FitMusicWash();
    }
    private void ShowMusicWashCover(BitmapSource cover, bool crossfade)
    {
        var wash = _musicWash!;
        int front = _musicWashFront == 0 ? 0 : 1, back = 1 - front;
        bool hasFront = _musicWashFront >= 0 && wash.Fade(front) > .05;
        wash.SetSource(back, MusicVisuals.CoverField(cover));
        _musicWashCoverReady = true;
        if (!(crossfade && hasFront && Animates))
        {
            Soft.Glide(wash, MusicWashSurface.FadeProperty(front), 0, false);
            wash.SetSource(front, null);
            Soft.Glide(wash, MusicWashSurface.FadeProperty(back), 1, false);
            _musicWashFront = back;
            return;
        }
        Soft.Glide(wash, MusicWashSurface.FadeProperty(back), 1, true, Soft.Short, .02);
        var fadeOut = Soft.Fade(wash.Fade(front), 0, Soft.Short, Soft.Follow);
        fadeOut.FillBehavior = FillBehavior.Stop;
        int retiring = front;
        fadeOut.Completed += (_, _) =>
        {
            if (_musicWashFront != retiring && ReferenceEquals(_musicWash, wash))
            {
                Soft.Glide(wash, MusicWashSurface.FadeProperty(retiring), 0, false);
                wash.SetSource(retiring, null);
            }
        };
        wash.BeginAnimation(MusicWashSurface.FadeProperty(front), fadeOut);
        _musicWashFront = back;
    }
    private void SyncMusicWash(bool instant = false)
    {
        // Flush deferred Music page rebuild when expanding onto the Music page (RenderMusic calls SyncMusicWash itself).
        if (_expanded && IsMusicPage && _musicStale) { RenderMusic(); return; }
        int gen = ++_musicWashGeneration;
        if (!PrepareMusicWash()) return;
        var mode = MusicWashMode;
        double target = !_expanded && (_compactFaded || _islandCovered || _compactSnapshotFading) ? 0 : MusicWashTargetOpacity(mode);
        bool animate = !instant && Animates;
        bool pendingCover = mode == MusicBackdrop.Cover && _musicWashCover is not null && !_musicWashCoverReady;
        bool pendingGlow = mode == MusicBackdrop.Glow && _coverGlow is { } glow && (_musicWashColor != glow || _musicWashDark != Look.Current.IsDark);
        if (!MusicWashWanted || target <= 0)
        {
            StageMusicWash();
            Soft.Glide(_musicWash!, MusicWashSurface.LevelProperty, 0, animate ? Animates : false, Soft.Short, .02);
            return;
        }
        if (pendingCover)
        {
            StageMusicWash(crossfadeCover: animate && _musicWash!.Level > .05);
            Soft.Glide(_musicWash!, MusicWashSurface.LevelProperty, target, animate, Soft.Short, .02);
            return;
        }
        if (pendingGlow && _musicWash!.Level > .05 && animate)
        {
            var fadeOut = Soft.Fade(_musicWash.Level, 0, Soft.Quick, Soft.Follow);
            fadeOut.FillBehavior = FillBehavior.Stop;
            fadeOut.Completed += (_, _) =>
            {
                // A later sync has set the opacity already. The fade stops into the opacity it started from, so a backdrop
                // no longer wanted is set to 0 here rather than left to come back with the old glow.
                if (gen != _musicWashGeneration) return;
                double nextTarget = MusicWashWanted ? MusicWashTargetOpacity(MusicWashMode) : 0;
                Soft.Glide(_musicWash, MusicWashSurface.LevelProperty, 0, false);
                StageMusicWash();
                if (nextTarget > 0) Soft.Glide(_musicWash, MusicWashSurface.LevelProperty, nextTarget, Animates, Soft.Short, .02);
            };
            _musicWash.BeginAnimation(MusicWashSurface.LevelProperty, fadeOut);
            return;
        }
        StageMusicWash();
        Soft.Glide(_musicWash!, MusicWashSurface.LevelProperty, target, animate, Soft.Short, .02);
    }

    // Called after the settings' ReleaseAfter, so trying a backdrop switch can reuse the pictures.
    private bool ReleaseUnusedMusicWash()
    {
        if (_musicWash is null || UsesBackdrop(MusicBackdrop.Cover)) return false;
        if (UsesBackdrop(MusicBackdrop.Glow))
        {
            if (_musicWashFront < 0) return false;
            _musicWash.SetSource(0, null); _musicWash.SetSource(1, null);
            _musicWashFront = -1; _musicWashCoverReady = false;
            return true;
        }
        ++_musicWashGeneration;
        Island.SizeChanged -= OnMusicWashSizeChanged;
        IslandContent.Children.Remove(_musicWashHost);
        _musicWash = null; _musicWashHost = null; _musicWashFront = -1;
        _musicWashClip = null;
        _musicWashTrack = null; _musicWashCover = null; _musicWashCoverReady = false; _musicWashColor = null; _musicWashScrimColor = null;
        return true;
    }
}
