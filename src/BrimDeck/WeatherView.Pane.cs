using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck.Core;

namespace BrimDeck;

// The right column: a title with a note at the left and the switch 小时｜多日｜详情 at the right (24 high), and under it the chosen
// pane, or a warning's whole text.
internal sealed partial class WeatherView
{
    private const double HeadHeight = 24, SwitchHeight = 20;
    private TextBlock? _dayNote;

    private FrameworkElement Pane(WeatherSnapshot s, double width, double height)
    {
        var now = Now(s);
        var warnings = WeatherText.Active(s.Warnings, now, s.FetchedAt);
        if (_warning is int && warnings.Length > 0)
            return BuildWarningPane(warnings, now, () => { _warning = null; Show(force: true); });
        _warning = null;
        var grid = new ClipGrid { ClipToBounds = false };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeadHeight) });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        double body = Math.Max(0, height - HeadHeight - 10);
        var shown = Prefs.Pane;
        var strip = new WeatherPaneStrip(shown, width);
        Grid.SetRow(strip, 1);
        Grid.SetColumnSpan(strip, 2);
        grid.Children.Add(strip);
        var heads = new Dictionary<WeatherPane, FrameworkElement>();
        int version = _showVersion;

        void Prepare(WeatherPane pane)
        {
            var (head, content) = BuildPane(s, Now(s), width, body, pane);
            head.Visibility = pane == shown ? Visibility.Visible : Visibility.Hidden;
            strip.Add(pane, content);
            grid.Children.Add(head);
            heads.Add(pane, head);
        }

        Prepare(shown);
        var switches = Switches(heads.ContainsKey, (pane, animate) =>
        {
            if (pane == shown) return;
            try
            {
                if (heads.ContainsKey(pane)) Move();
                else
                {
                    Prepare(pane);
                    // A cold pane needs its layout before the first frame of the slide.
                    if (animate) PageFrame.Next(Move);
                    else Move();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                Show(force: true);
            }

            void Move()
            {
                if (version != _showVersion || _selectedPane != pane || shown == pane) return;
                heads[shown].Visibility = Visibility.Hidden;
                heads[pane].Visibility = Visibility.Visible;
                strip.Select(pane, animate);
                shown = pane;
            }
        });
        Grid.SetColumn(switches, 1);
        grid.Children.Add(switches);
        // Wait for the panel to finish opening. Build at most one extra pane per
        // idle pass, never during a switch, chart scroll or resize.
        if (_app.Settings.MemoryMode != MemoryMode.Saver && Soft.At(this))
        {
            var warm = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher)
                { Interval = TimeSpan.FromMilliseconds(600) };
            warm.Tick += (_, _) =>
            {
                if (version != _showVersion || !strip.IsVisible || !_deck.IsExpanded || !_deck.IsWeatherPage || heads.Count == 3)
                { warm.Stop(); return; }
                if (_deck.IsResizing || _chartMoving || shown != _selectedPane || strip.Moving) return;
                try { Prepare(Enum.GetValues<WeatherPane>().First(p => !heads.ContainsKey(p))); }
                catch (Exception ex) { warm.Stop(); System.Diagnostics.Debug.WriteLine(ex); }
                if (heads.Count == 3) warm.Stop();
                else warm.Interval = TimeSpan.FromMilliseconds(160);
            };
            strip.IsVisibleChanged += (_, _) =>
            {
                if (strip.IsVisible && heads.Count < 3) warm.Start();
                else warm.Stop();
            };
        }
        return grid;
    }

    private void ClearPaneActions()
    {
        _hover = null; MoveNow = null; _hoursHead = null; _hoursStep = null; _moveHours = null;
        _hoursTools = null; _dayNote = null; HoverHour = null; HoverDay = null;
    }

    private (FrameworkElement Head, FrameworkElement Content) BuildPane(WeatherSnapshot s, DateTimeOffset now, double width, double body, WeatherPane pane)
    {
        FrameworkElement content;
        string title, note = "";
        switch (pane)
        {
            case WeatherPane.Days:
                content = Days(s, now, width, body, out int count);
                title = Loc.T($"未来 {count} 天", count == 1 ? "Next day" : $"Next {count} days");
                break;
            case WeatherPane.Details:
                content = Details(s, width, body);
                title = Loc.T("详情", "Details");
                if (s.Current.ObservedAt is { } observed) note = Loc.T(WeatherText.Clock(observed.ToOffset(now.Offset).DateTime) + " 观测", "Observed " + WeatherText.Clock(observed.ToOffset(now.Offset).DateTime));
                break;
            default:
                content = Hours(s, now, width, Math.Max(0, body - (Short ? 2 : 8)), out _);
                title = _hoursTitle; note = _hoursNote;
                break;
        }
        var head = Head(title, note, pane, pane == WeatherPane.Hours ? _hoursTools : null);
        content.Margin = new Thickness(content.Margin.Left, pane == WeatherPane.Hours && Short ? 8 : 10, content.Margin.Right, 0);
        return (head, content);
    }

    // hours: the hours' head, whose title and note a step of the window writes again in place (_hoursHead).
    private FrameworkElement Head(string title, string note, WeatherPane pane, FrameworkElement? tools)
    {
        var head = new Grid { Height = HeadHeight };
        var words = new ClipStack { Orientation = Orientation.Horizontal };
        var titled = Text(title, 15, Look.Primary, FontWeights.SemiBold);
        words.Children.Add(titled);
        // The note, smaller, on the title's baseline: it stays there whatever a hovered day writes in it.
        var noted = Text(note, 11.5, Look.Tertiary);
        noted.BaselineWith = titled;
        if (pane == WeatherPane.Days) _dayNote = noted.Text;
        noted.Margin = new Thickness(8, 0, tools is null ? 8 : 0, 0);
        words.Children.Add(noted);
        if (tools is not null) words.Children.Add(tools);
        head.Children.Add(words);
        // A narrow column gives up, one after another until the rest fits beside the switch, the note, "现在", then the arrows; the
        // title is cut at its own column's edge, never run under the switch.
        words.ClipToBounds = true;
        var givenUp = new List<UIElement> { noted };
        if (tools is Panel { Children.Count: > 0 } panel)
        {
            var parts = panel.Children.Cast<UIElement>().ToList();
            givenUp.Add(parts[^1]);
            givenUp.AddRange(parts.Take(parts.Count - 1));
        }
        void Refit(double width)
        {
            foreach (var part in givenUp) part.Visibility = Visibility.Visible;
            bool Fits()
            {
                words.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return words.DesiredSize.Width + 8 <= width;
            }
            foreach (var part in givenUp)
            {
                if (Fits()) break;
                part.Visibility = Visibility.Collapsed;
            }
        }
        head.SizeChanged += (_, e) => Refit(e.NewSize.Width);
        if (pane == WeatherPane.Hours) _hoursHead = (titled.Text, noted.Text, () => { if (head.IsLoaded) Refit(head.ActualWidth); });
        return head;
    }

    // Shows a hovered day's note beside the title, or the title's own again.
    private void SetNote(string? text) { if (_dayNote is not null) _dayNote.Text = text ?? ""; }

    private FrameworkElement Switches(Func<WeatherPane, bool> ready, Action<WeatherPane, bool> show)
    {
        var panes = new[] { (WeatherPane.Hours, Loc.T("小时", "Hourly")), (WeatherPane.Days, Loc.T("多日", "Daily")), (WeatherPane.Details, Loc.T("详情", "Details")) };
        var names = panes.Select(pane => pane.Item2).ToArray();
        var segments = new List<Button>();
        var labels = new List<InkCentredText>();
        int at = Array.FindIndex(panes, pane => pane.Item1 == Prefs.Pane);
        int version = _showVersion, motion = 0;
        AgendaDraw.SegmentSlide slide = null!;
        foreach (var (pane, name) in panes)
        {
            int index = segments.Count;
            bool Selected() => index == at;
            // Each word centred by its own letters as drawn: only one of them has the fill around it, and on one baseline for all
            // three "小时" stood a pixel high in it.
            var words = AgendaDraw.Label(name, 12, Selected() ? Look.Primary : Look.Secondary, whole: true);
            labels.Add(words);
            var button = AgendaDraw.Segment(Look, words, name, Selected, () => Choose(index, pane), bright => words.Text.Foreground = UI.Brush(bright ? Look.Primary : Look.Secondary),
                SwitchHeight, new Thickness(10, 0, 10, 0));
            AgendaDraw.Fit(button, words, SwitchHeight, names);
            if (Selected()) AgendaDraw.MarkSegment(button, true);
            segments.Add(button);
        }
        var track = AgendaDraw.Segments(Look, segments, at, null, false, live: true);
        slide = (AgendaDraw.SegmentSlide)track.Child;
        return track;

        void Choose(int index, WeatherPane pane)
        {
            if (version != _showVersion || at == index) return;
            int previous = at, request = ++motion;
            at = index;
            _selectedPane = Prefs.Pane = pane;
            _app.QueueSave();
            AgendaDraw.MarkSegment(segments[previous], false);
            AgendaDraw.MarkSegment(segments[index], true);
            labels[previous].Text.Foreground = UI.Brush(segments[previous].IsMouseOver ? Look.Primary : Look.Secondary);
            labels[index].Text.Foreground = UI.Brush(Look.Primary);

            // Input can redirect the fill even between its last frame and the queued build.
            bool animate = Soft.At(this) && IsVisible;
            bool defer = animate && !ready(pane);
            slide.Move(segments[previous], segments[index], defer ? () => Dispatcher.InvokeAsync(Apply, DispatcherPriority.Background) : null, animate);
            if (!defer) Apply();

            void Apply()
            {
                if (version != _showVersion || request != motion || Prefs.Pane != pane) return;
                if (!IsVisible) { _drawnKey = ""; return; }
                show(pane, animate);
            }
        }
    }

    // ---- Unified warning reader (reused by Classic Wide, Classic Narrow+Short, and DotMatrix right column) ----

    private string? _pendingWarningFocus;

    private FrameworkElement BuildWarningPane(WarningItem[] warnings, DateTimeOffset now, Action onBack)
    {
        var grid = new ClipGrid { ClipToBounds = false };
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(HeadHeight) });
        grid.RowDefinitions.Add(new RowDefinition());
        int index = Math.Clamp(_warning ?? 0, 0, warnings.Length - 1);
        _warning = index;
        grid.Children.Add(WarningHead(warnings, index, onBack));
        var text = WarningText(warnings[index], now);
        text.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(text, 1); grid.Children.Add(text);
        grid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) { _pendingWarningFocus = null; onBack(); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Left && index > 0) { _pendingWarningFocus = "prev"; _warning = index - 1; Show(force: true); e.Handled = true; }
            else if (e.Key == System.Windows.Input.Key.Right && index < warnings.Length - 1) { _pendingWarningFocus = "next"; _warning = index + 1; Show(force: true); e.Handled = true; }
        };
        return grid;
    }

    // Back, hazard glyph and "气象预警" at the left; severity dots, "1 / 2" and prev/next controls at the right.
    internal FrameworkElement WarningHead(WarningItem[] warnings, int index, Action onBack)
    {
        int count = warnings.Length;
        var current = warnings[index];
        string toneHex = ToneColor(WeatherText.Tone(current));
        var head = new Grid { Height = HeadHeight };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new ClipGrid { ClipToBounds = true, Margin = new Thickness(0, 0, count > 1 ? 6 : 0, 0) };
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        left.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var focusTargets = new Dictionary<string, FrameworkElement>(StringComparer.Ordinal);
        var back = IconButton(BackIcon, Loc.T("返回", "Back"), () => { _pendingWarningFocus = null; onBack(); });
        back.ToolTip = null; // the arrow says it; its name stays for screen readers
        back.Focusable = true;
        back.Margin = new Thickness(-6, 0, 2, 0);
        left.Children.Add(back);
        focusTargets["back"] = back;

        var glyph = Line(WeatherIcons.WarningGlyph(WeatherText.WarningIcon(current)), 13, toneHex);
        glyph.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(glyph, 1);
        left.Children.Add(glyph);

        var title = Words(Loc.T("气象预警", "Weather warnings"), 15, HeadHeight, Look.Primary, FontWeights.SemiBold);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        title.TextWrapping = TextWrapping.NoWrap;
        title.ToolTip = title.Text;
        Grid.SetColumn(title, 2);
        left.Children.Add(title);
        head.Children.Add(left);

        if (count > 1)
        {
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            // Compact severity dots for quick multi-warning scanning & jumping (up to 4 dots).
            int dotCount = Math.Min(count, 4);
            for (int i = 0; i < dotCount; i++)
            {
                int target = i;
                var dotColor = ToneColor(WeatherText.Tone(warnings[i]));
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = i == index ? 7 : 5,
                    Height = i == index ? 7 : 5,
                    Fill = UI.Brush(dotColor),
                    Opacity = i == index ? 1.0 : 0.45,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Button? dotBtn = null;
                dotBtn = AgendaDraw.Bare(
                    new Border { Padding = new Thickness(2, 4, 2, 4), Background = Brushes.Transparent, Child = dot },
                    WeatherText.WarningName(warnings[i]),
                    () => { _pendingWarningFocus = dotBtn?.IsKeyboardFocused == true ? $"dot:{target}" : null; _warning = target; Show(force: true); });
                dotBtn.Focusable = true;
                dotBtn.ToolTip = WeatherText.WarningName(warnings[i]);
                right.Children.Add(dotBtn);
                focusTargets[$"dot:{i}"] = dotBtn;
            }
            var counter = Text($"{index + 1} / {count}", 11.5, Look.Tertiary);
            counter.Margin = new Thickness(6, 0, 4, 0);
            right.Children.Add(counter);
            Button? previous = null;
            previous = IconButton(BackIcon, Loc.T("上一条", "Previous"), () => { _pendingWarningFocus = previous?.IsKeyboardFocused == true ? "prev" : null; _warning = Math.Max(0, index - 1); Show(force: true); });
            previous.Focusable = true;
            previous.IsEnabled = index > 0;
            right.Children.Add(previous);
            focusTargets["prev"] = previous;
            Button? next = null;
            next = IconButton(NextIcon, Loc.T("下一条", "Next"), () => { _pendingWarningFocus = next?.IsKeyboardFocused == true ? "next" : null; _warning = Math.Min(count - 1, index + 1); Show(force: true); });
            next.Focusable = true;
            next.IsEnabled = index < count - 1;
            next.Margin = new Thickness(0, 0, -6, 0);
            right.Children.Add(next);
            focusTargets["next"] = next;
            Grid.SetColumn(right, 1); head.Children.Add(right);
        }

        if (_pendingWarningFocus is { } wanted)
        {
            _pendingWarningFocus = null;
            FrameworkElement? pick = null;
            if (focusTargets.TryGetValue(wanted, out var exact) && exact.IsEnabled) pick = exact;
            else if (wanted == "next" && focusTargets.TryGetValue("prev", out var fbPrev) && fbPrev.IsEnabled) pick = fbPrev;
            else if (wanted == "prev" && focusTargets.TryGetValue("next", out var fbNext) && fbNext.IsEnabled) pick = fbNext;
            pick ??= back;
            head.Loaded += (_, _) => pick.Focus();
        }

        return head;
    }

    // The warning's name + status pill, issuer/issued-at metadata, full text paragraphs, and a highlighted defense guidance card.
    private FrameworkElement WarningText(WarningItem warning, DateTimeOffset now)
    {
        var tone = WeatherText.Tone(warning);
        string toneHex = ToneColor(tone);
        var stack = new StackPanel { Margin = new Thickness(0, 0, 4, 4) };

        // Title + concise lifecycle status (Upcoming / ExpiringSoon / Until HH:mm).
        var titleRow = new WrapPanel { Orientation = Orientation.Horizontal };
        var nameBlock = Words(WeatherText.WarningName(warning), 15, 22, toneHex, FontWeights.SemiBold, wrap: true);
        nameBlock.Margin = new Thickness(0, 0, 8, 0);
        titleRow.Children.Add(nameBlock);
        string status = WeatherText.WarningStatusText(warning, now);
        if (status.Length > 0)
        {
            var pill = new SmoothBorder
            {
                CornerRadius = new CornerRadius(Look.Corner(5)),
                Background = UI.Brush(AgendaDraw.Tint(toneHex, tone == WarningTone.Yellow ? .15 : .17)),
                Padding = new Thickness(6, 1, 6, 1),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Words(status, 11, 16, toneHex, FontWeights.Medium)
            };
            titleRow.Children.Add(pill);
        }
        stack.Children.Add(titleRow);

        var line = new List<string>();
        if (!string.IsNullOrWhiteSpace(warning.Sender)) line.Add(warning.Sender.Trim());
        if (warning.IssuedAt is { } issued)
        {
            var local = issued.ToOffset(now.Offset).DateTime;
            string day = local.Date == now.Date ? Loc.T("今天", "today") : local.Date == now.Date.AddDays(-1) ? Loc.T("昨天", "yesterday") : local.ToString(Loc.IsEnglish ? "MMM d" : "M月d日", CultureInfo.InvariantCulture);
            line.Add(Loc.T($"{day} {WeatherText.Clock(local)} 发布", $"Issued {day} at {WeatherText.Clock(local)}"));
        }
        if (line.Count > 0)
        {
            var meta = Words(string.Join(" · ", line), 11.5, 17, Look.Tertiary, wrap: true);
            meta.Margin = new Thickness(0, 3, 0, 0);
            stack.Children.Add(meta);
        }

        foreach (var paragraph in WeatherText.Paragraphs(warning.Text))
        {
            var words = Words(paragraph, 12.5, 20, Look.Primary, wrap: true);
            words.Margin = new Thickness(0, 8, 0, 0);
            stack.Children.Add(words);
        }

        // Highlighted defense guidance card when the source provides actionable instructions.
        var guidance = WeatherText.Paragraphs(warning.Instruction);
        if (guidance.Count > 0)
        {
            var cardStack = new StackPanel();
            cardStack.Children.Add(Words(Loc.T("防御指引", "Guidance"), 11.5, 16, toneHex, FontWeights.SemiBold));
            foreach (var p in guidance)
            {
                var lineBlock = Words(p, 12, 19, Look.Primary, wrap: true);
                lineBlock.Margin = new Thickness(0, 4, 0, 0);
                cardStack.Children.Add(lineBlock);
            }
            var card = new Border
            {
                Margin = new Thickness(0, 10, 0, 2),
                Padding = new Thickness(10, 7, 10, 8),
                CornerRadius = new CornerRadius(Look.Corner(7)),
                Background = UI.Brush(AgendaDraw.Tint(toneHex, 0.09)),
                BorderBrush = UI.Brush(toneHex),
                BorderThickness = new Thickness(2.5, 0, 0, 0),
                Child = cardStack
            };
            stack.Children.Add(card);
        }

        var viewer = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = true,
            Background = Brushes.Transparent
        };
        System.Windows.Automation.AutomationProperties.SetName(viewer, WeatherText.WarningName(warning));
        return viewer;
    }
}
