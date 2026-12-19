using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BrimDeck;

// Pure visual-tree check shared by MainWindow and off-screen IslandChecks: determines whether every visible
// child inside IslandBorder lies strictly inside its drawn outline so that IslandBorder can drop its
// StreamGeometry layout clip to PixelClip's rectangular bounds (when a child crosses a straight edge) or
// to no clip at all (when every child stays strictly inside the bounds).
internal static class IslandClip
{
    // Maximum horizontal slide distance used by PageHandover during page/sub-page handovers.
    internal const double HandoverTravel = PageHandover.Travel;

    internal readonly record struct Parts(
        Panel IslandContent,
        Grid ContentLayer,
        FrameworkElement MusicIndicator,
        FrameworkElement Compact,
        FrameworkElement? HoverFrames,
        FrameworkElement ExpandedContent,
        Grid Toolbar,
        Panel ToolbarActions,
        Panel ShelfToolbar,
        Panel NoticeToolbar,
        Grid ContentCanvas,
        PageStage PageHost,
        Grid LeavingContent,
        Canvas GestureLayer,
        Panel MusicContent,
        FrameworkElement WeatherContent,
        FrameworkElement NoticesContent,
        FrameworkElement ShelfContent,
        bool WeatherHasClassicGlow,
        bool NoticesHasGlow,
        double ShelfStackedOutset,
        bool HasCompactFade,
        bool HasFxMarks);

    internal static IslandBorder.ClipSpec Evaluate(IslandBorder island, in Parts parts, out bool hasAnimatedHandover)
    {
        hasAnimatedHandover = false;
        byte crossed = 0;
        if (island.RenderTransform is { } own && !own.Value.IsIdentity) return IslandBorder.ClipSpec.Outline;
        var size = island.RenderSize;
        if (!(size.Width > 0) || !(size.Height > 0)) return IslandBorder.ClipSpec.Outline;

        // Direct children of IslandContent besides ContentLayer and _musicWash (which handles its own outline).
        if (parts.HasCompactFade || parts.HasFxMarks) return IslandBorder.ClipSpec.Outline;
        for (int i = 0; i < parts.IslandContent.Children.Count; i++)
        {
            if (parts.IslandContent.Children[i] is Image { Tag: "fade" or "leaving", Visibility: Visibility.Visible, Opacity: > 0 })
                return IslandBorder.ClipSpec.Outline;
        }

        // Direct children of ContentLayer besides ExpandedContent.
        if (parts.MusicIndicator.Visibility == Visibility.Visible && parts.MusicIndicator.Opacity > 0) return IslandBorder.ClipSpec.Outline;
        if (parts.Compact.Visibility == Visibility.Visible && parts.Compact.Opacity > 0) return IslandBorder.ClipSpec.Outline;
        if (parts.HoverFrames is { Visibility: Visibility.Visible, Opacity: > 0 }) return IslandBorder.ClipSpec.Outline;

        // Nothing visible inside ExpandedContent (e.g. closing frames between ExpandedContent hidden and Compact appearing):
        // no child draws at all, so no layout clip is needed.
        if (parts.ExpandedContent.Visibility != Visibility.Visible || parts.ExpandedContent.Opacity <= 0)
            return IslandBorder.ClipSpec.None;

        // An active music gesture trail or flashed label can reach any corner of ContentCanvas.
        if (parts.GestureLayer.Visibility == Visibility.Visible && parts.GestureLayer.Children.Count > 0 && parts.GestureLayer.Opacity > 0)
            return IslandBorder.ClipSpec.Outline;

        if (parts.Toolbar.Visibility == Visibility.Visible && parts.Toolbar.Opacity > 0 && !CheckToolbarSafe(island, parts, ref crossed))
            return IslandBorder.ClipSpec.Outline;

        if (parts.LeavingContent.Visibility == Visibility.Visible && parts.LeavingContent.Children.Count > 0 && parts.LeavingContent.Opacity > 0)
        {
            if (!CheckLeavingSafe(island, parts.LeavingContent, ref hasAnimatedHandover, ref crossed))
                return IslandBorder.ClipSpec.Outline;
        }

        // Extra ContentCanvas children (e.g. _shelfNotice toast).
        for (int i = 0; i < parts.ContentCanvas.Children.Count; i++)
        {
            var child = parts.ContentCanvas.Children[i];
            if (ReferenceEquals(child, parts.PageHost) || ReferenceEquals(child, parts.LeavingContent) || ReferenceEquals(child, parts.GestureLayer))
                continue;
            if (child is FrameworkElement extra && extra.Visibility == Visibility.Visible && extra.Opacity > 0
                && !ElementBoxSafe(island, extra, new Rect(extra.RenderSize), ref crossed))
                return IslandBorder.ClipSpec.Outline;
        }

        // Active page and any live leaving pages inside PageHost.
        for (int i = 0; i < parts.PageHost.Children.Count; i++)
        {
            if (parts.PageHost.Children[i] is not FrameworkElement page || page.Visibility != Visibility.Visible || page.Opacity <= 0 && page != parts.PageHost.Arriving)
                continue;
            if (!CheckPageSafe(island, parts, page, ref hasAnimatedHandover, ref crossed))
                return IslandBorder.ClipSpec.Outline;
        }

        return crossed != 0 ? IslandBorder.ClipSpec.Bounds(crossed) : IslandBorder.ClipSpec.None;
    }

    private static bool CheckToolbarSafe(IslandBorder island, in Parts parts, ref byte crossed)
    {
        for (int i = 0; i < parts.Toolbar.Children.Count; i++)
        {
            if (parts.Toolbar.Children[i] is not FrameworkElement child || child.Visibility != Visibility.Visible || child.Opacity <= 0)
                continue;
            if (ReferenceEquals(child, parts.ToolbarActions) || ReferenceEquals(child, parts.ShelfToolbar) || ReferenceEquals(child, parts.NoticeToolbar))
            {
                var panel = (Panel)child;
                for (int j = 0; j < panel.Children.Count; j++)
                {
                    if (panel.Children[j] is FrameworkElement part && part.Visibility == Visibility.Visible && part.Opacity > 0
                        && !ElementBoxSafe(island, part, new Rect(part.RenderSize), ref crossed))
                        return false;
                }
            }
            else if (!ElementBoxSafe(island, child, new Rect(child.RenderSize), ref crossed))
            {
                return false;
            }
        }
        return true;
    }

    private static bool CheckLeavingSafe(IslandBorder island, Grid leavingContent, ref bool hasAnimated, ref byte crossed)
    {
        for (int i = 0; i < leavingContent.Children.Count; i++)
        {
            if (leavingContent.Children[i] is not FrameworkElement batch || batch.Visibility != Visibility.Visible || batch.Opacity <= 0)
                continue;
            hasAnimated = true;
            if (!CheckSubtreeSafe(island, batch, HandoverTravel, depth: 0, ref crossed)) return false;
        }
        return true;
    }

    private static bool CheckPageSafe(IslandBorder island, in Parts parts, FrameworkElement page, ref bool hasAnimated, ref byte crossed)
    {
        bool leaving = parts.PageHost.IsLeaving(page);
        PageStage? arrival = parts.PageHost.Arriving == page ? parts.PageHost : null;
        bool animated = leaving || arrival is not null || TransformAnimated(page.RenderTransform);
        if (animated) hasAnimated = true;
        double inflateX = 0;
        if (animated && arrival is null)
        {
            double tx = CurrentTranslateX(page.RenderTransform);
            inflateX = leaving ? Math.Max(0, HandoverTravel - Math.Abs(tx)) : Math.Abs(tx);
            if (!island.HasAnimatedProperties && inflateX < 1e-3 && !leaving)
                inflateX = HandoverTravel;
        }

        if (!CheckSubtreeSafe(island, page, inflateX, depth: 0, ref crossed, arrival)) return false;

        // Explicit bounds for overflowing page glows/sidebars before the first OnRender populates GetDescendantBounds.
        if (ReferenceEquals(page, parts.WeatherContent) && parts.WeatherHasClassicGlow)
        {
            if (!ElementBoxSafe(island, page, new Rect(-76, -80, 400, 300), ref crossed, inflateX, arrival)) return false;
        }
        else if (ReferenceEquals(page, parts.NoticesContent) && parts.NoticesHasGlow)
        {
            if (!ElementBoxSafe(island, page, new Rect(-60, -60, Math.Max(1, page.RenderSize.Width), 300), ref crossed, inflateX, arrival)) return false;
        }
        else if (ReferenceEquals(page, parts.ShelfContent) && parts.ShelfStackedOutset > 0)
        {
            if (!ElementBoxSafe(island, page, new Rect(-parts.ShelfStackedOutset, 0, page.RenderSize.Width + 2 * parts.ShelfStackedOutset, page.RenderSize.Height), ref crossed, inflateX, arrival))
                return false;
        }

        return true;
    }

    // Walks transparent/unclipped container Panels (such as page host Grids, WeatherView, FocusColumn, MusicContent)
    // so separate visual regions (e.g. a top-left TextGlow and a bottom-inset page body, or MusicContent's transport
    // buttons over its invisible hit-test background) are checked individually rather than as one inflated bounding box.
    private static bool CheckSubtreeSafe(IslandBorder island, FrameworkElement element, double inflateX, int depth, ref byte crossed, PageStage? arrival = null)
    {
        if (element.Visibility != Visibility.Visible || element.Opacity <= 0 && element != arrival?.Arriving) return true;
        if (element is Panel panel && panel is not TextGlow && depth < 4 && IsInvisibleBackground(panel.Background) && panel.Clip is null && !panel.ClipToBounds)
        {
            if (panel.Children.Count == 0) return true;
            for (int i = 0; i < panel.Children.Count; i++)
            {
                if (panel.Children[i] is FrameworkElement child && !CheckSubtreeSafe(island, child, inflateX, depth + 1, ref crossed, arrival))
                    return false;
            }
            return true;
        }

        if (!ElementBoxSafe(island, element, new Rect(element.RenderSize), ref crossed, inflateX, arrival)) return false;
        var drawn = VisualTreeHelper.GetDescendantBounds(element);
        if (!drawn.IsEmpty && !ElementBoxSafe(island, element, drawn, ref crossed, inflateX, arrival)) return false;
        return true;
    }

    private static bool IsInvisibleBackground(Brush? brush) =>
        brush is null || brush is SolidColorBrush { Color.A: 0 };

    private static bool TransformAnimated(Transform? transform) => transform switch
    {
        null => false,
        TransformGroup group => group.HasAnimatedProperties || group.Children.Any(TransformAnimated),
        _ => transform.HasAnimatedProperties
    };

    private static double CurrentTranslateX(Transform? transform) => transform switch
    {
        TranslateTransform t => t.X,
        TransformGroup g => g.Children.OfType<TranslateTransform>().FirstOrDefault()?.X ?? 0,
        _ => 0
    };

    private static bool ElementBoxSafe(IslandBorder island, Visual element, Rect localBox, ref byte crossed, double inflateX = 0, PageStage? arrival = null)
    {
        if (localBox.IsEmpty || !(localBox.Width > 0) || !(localBox.Height > 0)) return true;
        if (inflateX > 0) localBox = new Rect(localBox.X - inflateX, localBox.Y, localBox.Width + 2 * inflateX, localBox.Height);
        GeneralTransform toIsland;
        try
        {
            // A slide does not run layout. Test the whole path in page coordinates, independent of
            // the current shift and opacity. A returning page can also be smaller and offset vertically.
            if (arrival?.Arriving is { } page)
            {
                if (element != page) localBox = PixelClip.ToAncestor(element, page).TransformBounds(localBox);
                var start = arrival.ArrivalStart;
                var rest = localBox;
                localBox.Inflate(HandoverTravel, 0);
                if (start.Scale != 1 || start.Y != 0 || Math.Abs(start.X) > HandoverTravel)
                {
                    var m = Matrix.Identity;
                    m.ScaleAt(start.Scale, start.Scale, page.RenderSize.Width / 2, 0);
                    m.Translate(start.X, start.Y);
                    localBox.Union(Rect.Transform(rest, m));
                }
                localBox.Offset(PixelClip.Offset(page));
                element = arrival;
            }
            toIsland = PixelClip.ToAncestor(element, island);
        }
        catch (InvalidOperationException) { return false; }
        var inIsland = toIsland.TransformBounds(localBox);
        return island.OutlineContains(inIsland, ref crossed);
    }
}
