using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BrimDeck.Core;
using BrimDeck.Core.Notices;
using Path = System.Windows.Shapes.Path;

namespace BrimDeck;

// The notices page's part of the header, between the clock and the gear: the source filter ("全部 / 应用 / Agent / 邮箱") and the
// magnifier, which opens the search box leftward over the filter (NoticeToolbarFit, HeaderSearch). The chosen family lasts as "未读" does (each
// family's own: MainWindow.Notices.cs), in memory; the search closes as the panel closes or the page is left. Choosing a family or typing builds the list again, never the
// focus column, and the box keeps the keyboard while the list follows it.
public partial class MainWindow
{
    private NoticeFamily _noticeFamily = NoticeFamily.All;
    // The header responds immediately. Until the fill lands, the list and its actions still
    // belong to the previous family. A second click redirects the fill without building either list.
    private NoticeFamily? _pendingFamily;
    private NoticeFamily SelectedFamily => _pendingFamily ?? _noticeFamily;
    private NoticeFamily _familyDrawn;
    private int _familyMotion;
    private bool _noticeSearching, _noticeListQueued;
    private string _noticeQuery = "";
    // The query's terms as the list was last built (Listed); the rows mark them.
    private IReadOnlyList<string> _searchTerms = [];
    private HeaderSearch? _noticeSearch;
    private TextBox? NoticeSearchBox => _noticeSearch?.Box;
    private sealed record FamilyBar(Border Track, Action<NoticeFamily, Action> Move);
    private FamilyBar? _noticeFilter;
    private string _noticeFilterKey = "";
    private IReadOnlyList<NoticeFamily> _toolbarFamilies = [];

    // The query while the search is open; empty otherwise.
    private string NoticeQuery => _noticeSearching ? _noticeQuery : "";

    // What the list shows: the day (or all), unread or not, the family, and the query.
    private NoticeListFilter NoticeFilter => new(NoticeUnread, _noticeFamily, NoticeQuery, Settings.CodesHidden);

    private (bool Agents, bool Mail, IReadOnlyList<NoticeFamily> Items)? _shownNoticeFamilies;
    private (int Families, string Language, FontFamily Font, System.Globalization.CultureInfo Culture, double Dpi)? _familyTextKey;
    private double[] _familyTextWidths = [];

    private void ForgetNoticeFamilies() => _shownNoticeFamilies = null;

    private void ReleaseNoticeFilterMeasurements()
    {
        ForgetNoticeFamilies();
        _familyTextKey = null;
        _familyTextWidths = [];
    }

    // A width change fits the same filter. Only new notices, sessions, hooks or mail accounts
    // can change the available families. A preview without a change subscription reads directly.
    private IReadOnlyList<NoticeFamily> ShownFamilies(NoticeCenter center)
    {
        bool agents = Settings.AgentDesktopOn.Count > 0 || AgentHookPresence.Present || _app.Agents?.Count > 0;
        bool mail = Settings.MailAccounts.Count > 0;
        if (_noticesSubscribed && _shownNoticeFamilies is { } known && known.Agents == agents && known.Mail == mail) return known.Items;
        var items = NoticeFamilies.Shown(center.Hub.Notices, agents, mail);
        if (_noticesSubscribed) _shownNoticeFamilies = (agents, mail, items);
        return items;
    }

    private IReadOnlyList<double> FamilyTextWidths(IReadOnlyList<NoticeFamily> families)
    {
        // Shown returns the families in a fixed order. Receiving another notice of the same
        // family leaves all label widths usable even when Shown returns a different list.
        int mask = 0;
        for (int i = 0; i < families.Count; i++) mask |= 1 << (int)families[i];
        var key = (mask, Loc.Language, UI.PanelFont, System.Globalization.CultureInfo.CurrentUICulture, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (_familyTextKey != key)
        {
            _familyTextWidths = families.Select(family => AgendaDraw.Width(NoticeFamilies.Label(family), FamilyFont)).ToArray();
            _familyTextKey = key;
        }
        return _familyTextWidths;
    }

    // A family the filter no longer offers gives way to "全部".
    private void SettleFamily(NoticeCenter center) => _noticeFamily = NoticeFamilies.Settle(_noticeFamily, ShownFamilies(center));

    // ----- The header -----

    // The first WPF text box and segmented filter are expensive to create on the opening
    // frame. Exercise their templates off-tree once in Smooth mode, without reading notices
    // or retaining a hidden page. Yield to input between the two controls.
    private void PrepareNoticeControls()
    {
        bool Idle() => _noticesSubscribed && !_expanded && !_preview && !NoticeCovering &&
            !_app.Exiting && Settings.NoticesPage && _app.MemoryPlan.WarmAtStart && _noticeFilter is null;
        if (!Idle()) return;
        var text = new TextBox { Style = (Style)FindResource("PanelSelectableText"), Text = "BrimDeck" };
        text.Measure(new Size(240, 40));
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            if (Idle()) FamilyFilter([NoticeFamily.All], NoticeFilterForm.Text).Track.Measure(new Size(240, 40));
        });
    }

    // Shows the filter or the search box for the page as it is now. The box is made once and only moved and sized, so that it keeps
    // the keyboard; the filter is drawn again only when what it shows changed.
    private void RenderNoticeToolbar()
    {
        var center = _app.Notices;
        bool shown = CurrentPage == DeckPage.Notices && center is not null && (center.Hub.Notices.Count > 0 || _app.Agents?.Count > 0);
        if (!shown)
        {
            NoticeToolbar.Visibility = Visibility.Collapsed; NoticeSearchButton.Visibility = Visibility.Collapsed;
            if ((_noticeSearching || _noticeSearch is { Shrinking: true }) && CurrentPage == DeckPage.Notices) ResetNoticeSearch();
            return;
        }
        NoticeToolbar.Visibility = Visibility.Visible;
        var families = _toolbarFamilies = ShownFamilies(center!);
        if (_pendingFamily is { } pending && !families.Contains(pending)) _pendingFamily = null;
        _noticeFamily = NoticeFamilies.Settle(_noticeFamily, families);
        double width = ContentCanvas.Width;
        double clock = ClockTextWidth();
        double gearLeft = width - _header.RightMargin - PanelHeader.SettingsWidth;
        var plan = NoticeToolbarFit.Fit(width, clock, gearLeft, FamilyTextWidths(families));
        double right = _header.RightMargin + PanelHeader.SettingsWidth + NoticeToolbarFit.GearGap;
        string searchName = Loc.T("搜索通知", "Search notices");
        NoticeSearchButton.ToolTip = searchName;
        AutomationProperties.SetName(NoticeSearchButton, searchName);

        // The filter is drawn under an open box too: the box covers it as it grows and uncovers it as it shrinks (HeaderSearch.Cover),
        // so nothing appears or goes at once.
        string key = string.Join('|', plan.Form, string.Join(',', families), _header.ButtonHeight, PanelTheme.Generation, Loc.Language);
        if (plan.Form == NoticeFilterForm.None)
        {
            if (_noticeFilter is not null) _noticeFilter.Track.Visibility = Visibility.Collapsed;
        }
        else
        {
            if (_noticeFilter is null || key != _noticeFilterKey || _familyDrawn != SelectedFamily)
            {
                if (_noticeFilter is not null) NoticeToolbar.Children.Remove(_noticeFilter.Track);
                _noticeFilter = FamilyFilter(families, plan.Form);
                _familyDrawn = SelectedFamily;
                _noticeFilter.Track.SizeChanged += (_, _) => ClipNoticeFilter();
                NoticeToolbar.Children.Add(_noticeFilter.Track);
            }
            _noticeFilter.Track.Visibility = Visibility.Visible;
            _noticeFilter.Track.Margin = new Thickness(0, 0, right + NoticeToolbarFit.SearchButton + NoticeToolbarFit.FilterGap, 0);
        }
        _noticeFilterKey = key;

        if (_noticeSearching) NoticeSearchHost().Show(Look, plan.BoxWidth, _header.SwitchHeight, right, SearchHint(), Animates && !_preview);
        else if (_noticeSearch is { Shrinking: false } closed) closed.Stop();
        NoticeSearchButton.Visibility = _noticeSearch is { Covering: true } ? Visibility.Collapsed : Visibility.Visible;
        ClipNoticeFilter();
    }

    // Follows the box's width as it grows and shrinks, and the filter's own.
    private void ClipNoticeFilter() { if (_noticeFilter is { } filter) HeaderSearch.Cover(filter.Track, _noticeSearch); }

    private const double FamilyFont = 11.5;

    // The icons of the filter's icon form, each a 24 unit drawing with a 2 unit round stroke: Tabler's "apps" (MIT) for the
    // applications, Lucide's "bot" and "mail" (ISC) for the coding agents and the mail; their rectangles written as paths.
    private static string FamilyIcon(NoticeFamily family) => family switch
    {
        NoticeFamily.Agents => "M12 8V4H8 M6 8h12a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2v-8a2 2 0 0 1 2-2z M2 14h2 M20 14h2 M15 13v2 M9 13v2",
        NoticeFamily.Mail => "M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2z M22 7l-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7",
        _ => "M4 4m0 1a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v4a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1z M4 14m0 1a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v4a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1z M14 14m0 1a1 1 0 0 1 1 -1h4a1 1 0 0 1 1 1v4a1 1 0 0 1 -1 1h-4a1 1 0 0 1 -1 -1z M14 7l6 0 M17 4l0 6"
    };

    // The source filter: the panel's segmented switch (AgendaDraw.Segments) on a track as tall as the page switch, each choice as
    // wide as its words; in the icon form "全部" stays a word and the others are icons with their names as tool tips.
    private FamilyBar FamilyFilter(IReadOnlyList<NoticeFamily> families, NoticeFilterForm form)
    {
        double height = _header.ButtonHeight;
        var segments = new List<Button>();
        var paints = new List<Action<bool>>();
        var chosen = NoticeFamilies.Settle(SelectedFamily, families);
        foreach (var family in families)
        {
            bool On() => family == chosen;
            string name = NoticeFamilies.Label(family);
            Button button;
            Action<bool> paint;
            if (form == NoticeFilterForm.Text || family == NoticeFamily.All)
            {
                var words = AgendaDraw.Label(name, FamilyFont, On() ? Look.Primary : Look.Secondary);
                double pad = (form == NoticeFilterForm.Text ? NoticeToolbarFit.WordPadding : NoticeToolbarFit.AllPadding) / 2;
                paint = bright => words.Text.Foreground = UI.Brush(bright ? Look.Primary : Look.Secondary);
                button = AgendaDraw.Segment(Look, words, name, On, () => ChooseFamily(family), paint,
                    height, new Thickness(pad, 0, pad, 0));
                AgendaDraw.Fit(button, words, height, name);
            }
            else
            {
                // Drawn about the middle of its 24 unit box, not by its own bounds, and not moved to a whole pixel.
                var icon = AgendaDraw.Icon(FamilyIcon(family), 15, On() ? Look.Primary : Look.Secondary, stroke: 2);
                icon.HorizontalAlignment = HorizontalAlignment.Center; icon.VerticalAlignment = VerticalAlignment.Center; icon.UseLayoutRounding = false;
                var box = new Grid { Width = NoticeToolbarFit.IconWidth, Children = { icon } };
                paint = bright => ((Path)((Canvas)icon.Child).Children[0]).Stroke = UI.Brush(bright ? Look.Primary : Look.Secondary);
                button = AgendaDraw.Segment(Look, box, name, On, () => ChooseFamily(family), paint,
                    height, new Thickness(0));
                button.ToolTip = name;
            }
            if (On()) AgendaDraw.MarkSegment(button, true);
            segments.Add(button);
            paints.Add(paint);
        }
        var items = families.ToList();
        var group = AgendaDraw.Segments(Look, segments, items.IndexOf(chosen), null, false, fit: true, gap: form == NoticeFilterForm.Icons ? NoticeToolbarFit.IconGap : 0, live: true);
        group.HorizontalAlignment = HorizontalAlignment.Right;
        AutomationProperties.SetName(group, Loc.T("通知来源", "Notice source"));
        return new FamilyBar(group, (family, landed) =>
        {
            int from = items.IndexOf(chosen), to = items.IndexOf(family);
            chosen = family;
            AgendaDraw.MarkSegment(segments[from], false);
            AgendaDraw.MarkSegment(segments[to], true);
            paints[from](segments[from].IsMouseOver);
            paints[to](true);
            ((AgendaDraw.SegmentSlide)group.Child).Move(segments[from], segments[to], landed);
        });
    }

    private void ChooseFamily(NoticeFamily family)
    {
        if (SelectedFamily == family) return;
        int motion = ++_familyMotion;
        _pendingFamily = family;
        if (!Animates || _preview || !_expanded || _noticeSearching || _noticeFilter is not { Track.IsVisible: true } bar || !_toolbarFamilies.Contains(family))
        {
            ApplyFamily();
            return;
        }
        _familyDrawn = family;
        bar.Move(family, () => Dispatcher.InvokeAsync(() =>
        {
            if (_familyMotion == motion && _pendingFamily != null) ApplyFamily();
        }, System.Windows.Threading.DispatcherPriority.Background));
    }

    private void ApplyFamily()
    {
        if (_pendingFamily is not { } family) return;
        _pendingFamily = null;
        if (_app.Notices is { } center) family = NoticeFamilies.Settle(family, ShownFamilies(center));
        if (_noticeFamily != family) ChangeNoticeList(() => _noticeFamily = family);
        RenderNoticeToolbar();
    }

    // The words of a label inside a Chinese sentence: a Latin name ("Agent") stands apart by a space on each side.
    private static string Inline(string label) => label.All(char.IsAscii) ? " " + label + " " : label;

    private string SearchHint() => _noticeFamily == NoticeFamily.All ? Loc.T("搜索通知", "Search notices")
        : Loc.T("在" + Inline(NoticeFamilies.Label(_noticeFamily)) + "中搜索", "Search in " + NoticeFamilies.Label(_noticeFamily));

    // ----- The search box -----

    private HeaderSearch NoticeSearchHost()
    {
        if (_noticeSearch is not null) return _noticeSearch;
        var search = _noticeSearch = NewHeaderSearch(NoticeToolbar, CloseNoticeSearch, OpenNoticeSearch);
        search.Shrunk += RenderNoticeToolbar;
        search.SizeChanged += (_, _) => ClipNoticeFilter();
        var box = search.Box;
        box.TextChanged += (_, _) =>
        {
            if (!_noticeSearching || _noticeQuery == box.Text) return;
            _noticeQuery = box.Text;
            QueueNoticeList();
        };
        // Enter puts the first result in front.
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || _app.Notices is not { } center) return;
            e.Handled = true;
            if (_noticeListQueued) { _noticeListQueued = false; ChangeNoticeList(() => { }); }
            if (Listed(center).FirstOrDefault() is { } first) PickNotice(first);
        };
        return search;
    }

    // ----- The header's search box, of this page and the clipboard page -----

    private HeaderSearch NewHeaderSearch(Panel toolbar, Action close, Action open)
    {
        var search = new HeaderSearch((Style)FindResource("ShelfTextBox"));
        TakeKeyboardOnClick(search.Box);
        search.Dismissed += close;
        search.Reopened += open;
        // Last, so that it lies over what it covers.
        toolbar.Children.Add(search);
        WatchSearchPress();
        return search;
    }

    // A press anywhere else on the panel, or the user going to another window: an empty box closes, so that what it covers shows
    // again. A box with words stays, with what it found (a press on a result must not lose the results), and only lets go of the
    // keyboard, which goes back to the window it came from; a panel holding the keyboard for a hotkey keeps it (PanelKeyboard).
    // Watched once; the boxes may be made again (MainWindow.Release.cs).
    private void WatchSearchPress()
    {
        if (_searchPressWatched) return;
        _searchPressWatched = true;
        PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (OpenSearch is not var (search, close)) return;
            if (e.OriginalSource is Visual pressed && (search == pressed || search.IsAncestorOf(pressed))) return;
            if (string.IsNullOrWhiteSpace(search.Box.Text)) { close(); return; }
            if (PanelKeys.Holding || !search.Box.IsKeyboardFocusWithin) return;
            EndTyping(); Keyboard.ClearFocus();
        };
        Deactivated += (_, _) => { if (OpenSearch is var (search, close) && string.IsNullOrWhiteSpace(search.Box.Text)) close(); };
    }
    private bool _searchPressWatched;

    // The open search of the page shown, and what closes it; none while an entry's details stand in the header instead.
    private (HeaderSearch Search, Action Close)? OpenSearch =>
        CurrentPage == DeckPage.Notices && _noticeSearching && _noticeSearch is { Covering: true } notices ? (notices, CloseNoticeSearch)
        : IsShelfPage && _shelfSearching && _shelfSearch is { Covering: true } shelf ? (shelf, CloseSearch) : null;

    private void NoticeSearch_Click(object sender, RoutedEventArgs e) => OpenNoticeSearch();

    // The magnifier, or a press on the box while it shrinks: the box opens, from the magnifier's place or from where it is.
    private void OpenNoticeSearch()
    {
        if (_noticeSearching) return;
        ApplyFamily();
        _noticeSearching = true; _noticeQuery = "";
        var search = NoticeSearchHost();
        search.Box.Text = "";
        search.Open();
        RenderNoticeToolbar();
        BeginTyping(search.Box);
    }

    // "×" on an empty box, Escape, or a press elsewhere on an empty box: the filter shows again, and the list as it was.
    private void CloseNoticeSearch()
    {
        if (!_noticeSearching) return;
        bool searched = NoticeQuery.Trim().Length > 0;
        _noticeSearching = false; _noticeQuery = ""; _noticeListQueued = false;
        if (NoticeSearchBox is { } box) box.Text = "";
        EndTyping();
        _noticeSearch?.Shrink(Animates && !_preview && _expanded);
        RenderNoticeToolbar();
        if (searched) ChangeNoticeList(() => { });
    }

    // Escape closes the search before it closes the panel.
    private bool NoticeSearchEscape()
    {
        if (!_expanded || CurrentPage != DeckPage.Notices || !_noticeSearching) return false;
        CloseNoticeSearch();
        return true;
    }

    private void RememberFamily()
    {
        if (_pendingFamily is { } family) { _noticeFamily = family; _pendingFamily = null; }
    }

    // The panel closes or the page is left: the search ends, without building anything (the page is built again for the next
    // opening; a query that changed the list changes what that build lists).
    private void ResetNoticeSearch()
    {
        // Closing or leaving remembers the last selection without building an invisible list.
        RememberFamily();
        if (!_noticeSearching && _noticeSearch is not { Shrinking: true } && _noticeQuery.Length == 0) return;
        bool typing = NoticeSearchBox?.IsKeyboardFocusWithin == true;
        // Nothing is animated: the panel is closing, or another page shows.
        _noticeSearch?.Stop();
        _noticeSearching = false; _noticeQuery = ""; _noticeListQueued = false;
        if (NoticeSearchBox is { } box) box.Text = "";
        if (typing) EndTyping();
        RenderNoticeToolbar();
    }

    // Keys typed in a burst build the list once.
    private void QueueNoticeList()
    {
        if (_noticeListQueued) return;
        _noticeListQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            if (!_noticeListQueued) return;
            _noticeListQueued = false;
            if (_expanded && CurrentPage == DeckPage.Notices) ChangeNoticeList(() => { });
        });
    }

    // Applies a change of what the list shows (the family, the query) and builds the list column again in place, as PickNotice
    // builds only the focus: the focus column stays as it is. A page that cannot be changed in place is built whole.
    private void ChangeNoticeList(Action change)
    {
        var center = _app.Notices;
        bool inPlace = center is not null && NoticesContent.Visibility == Visibility.Visible && _pageScroll is not null && NoticesContent.Children.Count == 2
            && _rowsFocus is not null && _pageKey == NoticePageKey(center) && FitNoticeLayout();
        change();
        if (center is null || CurrentPage != DeckPage.Notices || !_expanded && !_preview) return;
        if (!inPlace) { RenderNotices(); return; }
        var old = NoticesContent.Children[1];
        ForgetPageParts(old);
        _pageRows.Clear(); _noticeBatches?.Cancel(); _noticeBatches = null; _scrollToFocusPending = false;
        _noticesPrebuilt = false;
        var list = ListColumn(center, _rowsFocus!, DateTimeOffset.UtcNow, null, restoreScroll: false);
        Grid.SetColumn(list, ListIndex);
        NoticesContent.Children.RemoveAt(1);
        NoticesContent.Children.Insert(1, list);
        FitListColumn();
        _pageKey = NoticePageKey(center);
        WatchPageLive();
    }

    // ----- What the search found -----

    // The fill behind what a search found, for the theme in use (NoticeSearch.MarkFill).
    private (int Generation, Brush Fill)? _markFill;
    private Brush MarkFill
    {
        get
        {
            if (_markFill is { } kept && kept.Generation == PanelTheme.Generation) return kept.Fill;
            var fill = UI.Brush(NoticeSearch.MarkFill(PanelTheme.Current).ToString());
            _markFill = (PanelTheme.Generation, fill);
            return fill;
        }
    }

    // The width a row's preview has, from the panel's width as the page shares it between its columns (RenderNotices): the list's
    // width less its border and padding, a row's padding, its icon and the scroll bar.
    private double PreviewRoom()
    {
        double total = ContentCanvas.Width - PageMargin.Left - PageMargin.Right;
        double list = NoticeListWidth(total);
        return list - 1 - 14 + 8 - 16 - 34 - 8;
    }

    // The text with the runs found marked: the mark's fill and the primary text.
    private void AddMarked(System.Windows.Documents.InlineCollection inlines, string text, IReadOnlyList<TextMark> marks)
    {
        int at = 0;
        foreach (var mark in marks)
        {
            if (mark.Start < at || mark.Start + mark.Length > text.Length) continue;
            if (mark.Start > at) inlines.Add(new System.Windows.Documents.Run(text[at..mark.Start]));
            inlines.Add(new System.Windows.Documents.Run(text.Substring(mark.Start, mark.Length)) { Background = MarkFill, Foreground = UI.Brush(UI.Primary) });
            at = mark.Start + mark.Length;
        }
        if (at < text.Length) inlines.Add(new System.Windows.Documents.Run(text[at..]));
    }
}
