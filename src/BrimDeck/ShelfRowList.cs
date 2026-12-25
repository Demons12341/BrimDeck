using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace BrimDeck;

// A list of the clipboard and file transfer page that builds and lays out only the rows on screen and a few either side
// (VirtualizingStackPanel), and builds the others as they scroll into view. A page with many entries laid out every row again at
// each change of its width, which made resizing the panel stutter; this keeps that work to the rows that show.
// The rows are made by the page (build) and handed back when they leave (release). It scrolls by pixels, as the whole list did.
// across: the entries stand side by side in one row that scrolls sideways (FileView.Row); the page moves it (AcrossList).
internal sealed class ShelfRowList : ItemsControl
{
    private readonly Func<object, int, FrameworkElement> _build;
    private readonly Action<object, FrameworkElement>? _release;
    public ScrollViewer Viewer { get; }
    // What a row shows of its item. Update builds a row again when this differs from what it was built with.
    public Func<object, IReadOnlyList<object?>>? State { get; init; }
    private readonly Dictionary<object, IReadOnlyList<object?>> _built = new(ReferenceEqualityComparer.Instance);
    private ObservableCollection<object>? _shown;

    public ShelfRowList(Func<object, FrameworkElement> build, Action<object, FrameworkElement>? release = null, bool across = false)
        : this((item, _) => build(item), release, across) { }

    public ShelfRowList(Func<object, int, FrameworkElement> build, Action<object, FrameworkElement>? release = null, bool across = false)
    {
        _build = build; _release = release;
        var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        if (across) panel.SetValue(VirtualizingStackPanel.OrientationProperty, Orientation.Horizontal);
        ItemsPanel = new ItemsPanelTemplate(panel);
        var viewer = new FrameworkElementFactory(typeof(ScrollViewer), "PART_Scroll");
        viewer.SetValue(ScrollViewer.CanContentScrollProperty, true);
        viewer.SetValue(FocusableProperty, false);
        // Sideways the row has no scroll bar of its own: it is moved by the wheel, and the page draws its handle.
        viewer.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, across ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        viewer.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, across ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled);
        if (across) viewer.SetValue(ScrollViewer.PanningModeProperty, PanningMode.HorizontalOnly);
        viewer.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Template = new ControlTemplate(typeof(ShelfRowList)) { VisualTree = viewer };
        Focusable = false;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Standard);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        // A few rows beyond each end of the view, so a wheel step finds them built.
        VirtualizingPanel.SetCacheLengthUnit(this, VirtualizationCacheLengthUnit.Item);
        VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(4, 4));
        ApplyTemplate();
        Viewer = (ScrollViewer)Template.FindName("PART_Scroll", this);
    }

    protected override bool IsItemItsOwnContainerOverride(object item) => false;
    protected override DependencyObject GetContainerForItemOverride() => new ContentPresenter();
    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is ContentPresenter presenter)
        {
            int index = ItemContainerGenerator.IndexFromContainer(element);
            presenter.Content = _build(item, index);
            if (State is not null) _built[item] = State(item);
        }
    }

    // Shows these items: only the rows of items that came, went or moved, and those whose State changed, are touched, so the
    // rest of the list stays as it is on screen, its scroll position included. An item may be an array of entries that stand
    // side by side; one with the same entries as before keeps its row.
    public void Update(IEnumerable<object> items)
    {
        var next = items.ToList();
        if (_shown is not { } shown) { Replace(); return; }
        // Where much of a long list comes or goes (a search), the rows on screen are built again at once, which costs less than
        // telling the list of every item.
        const int Many = 100;
        void Replace() => ItemsSource = _shown = new ObservableCollection<object>(next);
        if (next.Count > 0 && next[0] is object[])
        {
            bool Same(int i) => ((object[])shown[i]).SequenceEqual((object[])next[i], ReferenceEqualityComparer.Instance);
            int both = Math.Min(shown.Count, next.Count);
            if (Math.Max(shown.Count, next.Count) - both + Enumerable.Range(0, both).Count(i => !Same(i)) > Many) { Replace(); return; }
            // Taken out and put in rather than set: a list whose item is set gives the row's place the new item without handing
            // the old row back (release).
            for (int i = 0; i < next.Count; i++)
            {
                if (i < shown.Count && Same(i)) continue;
                if (i < shown.Count) shown.RemoveAt(i);
                shown.Insert(i, next[i]);
            }
            while (shown.Count > next.Count) shown.RemoveAt(shown.Count - 1);
        }
        else
        {
            var kept = new HashSet<object>(next, ReferenceEqualityComparer.Instance);
            var had = new HashSet<object>(shown, ReferenceEqualityComparer.Instance);
            if (next.Count(item => !had.Contains(item)) + shown.Count(item => !kept.Contains(item)) > Many) { Replace(); return; }
            for (int i = shown.Count - 1; i >= 0; i--) if (!kept.Contains(shown[i])) shown.RemoveAt(i);
            for (int i = 0; i < next.Count; i++)
            {
                if (i < shown.Count && ReferenceEquals(shown[i], next[i])) continue;
                // Taken out and put in again rather than moved: its row is then built anew for its new place.
                if (had.Contains(next[i])) shown.Remove(next[i]);
                shown.Insert(i, next[i]);
            }
        }
        if (State is null) return;
        foreach (var (item, state) in _built.ToList())
        {
            if (state.SequenceEqual(State(item)) || ItemContainerGenerator.ContainerFromItem(item) is not ContentPresenter presenter) continue;
            ClearContainerForItemOverride(presenter, item);
            PrepareContainerForItemOverride(presenter, item);
        }
    }

    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is not ContentPresenter presenter) return;
        if (presenter.Content is FrameworkElement row) _release?.Invoke(item, row);
        presenter.Content = null;
        _built.Remove(item);
    }
}
