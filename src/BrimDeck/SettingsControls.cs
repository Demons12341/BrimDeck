using System.Globalization;
using System.Windows;
using BrimDeck.Core;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace BrimDeck;

public sealed partial class SettingsWindow
{
    private FrameworkElement SettingLabel(string title, Func<string>? help = null)
    {
        var label = TextLine(title, 13, TextPrimary, FontWeights.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        if (help is null) return label;
        return new HelpHeading(label, HelpIcon(title, help, 14)) { InkCentred = true, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    }

    // The info icon that shows a setting's or a section's description on hover or focus.
    private FrameworkElement HelpIcon(string title, Func<string> help, double size)
    {
        // The geometry is drawn for a 14 DIP box; smaller icons scale it so the circle stays centered and unclipped.
        var icon = Stroke("M 7,1 A 6,6 0 1 1 6.99,1 M 7,6.5 V 10 M 7,4 V 4.1", 14, 14, TextTertiary);
        if (size != 14) icon.LayoutTransform = new ScaleTransform(size / 14, size / 14);
        var info = new HelpMark
        {
            Width = size + 8, Height = 24, Margin = new Thickness(3, 0, 0, 0), Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Focusable = true, Cursor = Cursors.Help,
            Child = icon, FocusVisualStyle = (Style)FindResource("SettingsHelpFocus")
        };
        AttachSettingHelp(info, title, help);
        return info;
    }

    // An info mark (ⓘ). A Border has no automation peer, so a screen reader would find the mark's name and description empty:
    // this one reads as a button named for its setting ("开机自启动说明") with the description as its help text (AttachSettingHelp),
    // and invoking it opens or closes the description, as hovering or focusing it does.
    private sealed class HelpMark : Border
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new DrawnPeer(this, AutomationControlType.Button, () => AutomationProperties.GetName(this),
            () => { if (ToolTip is ToolTip tip) tip.IsOpen = !tip.IsOpen; });
    }

    private static void AttachSettingHelp(FrameworkElement info, string title, Func<string> help)
    {
        var description = new BrowserLabel { TextWrapping = TextWrapping.Wrap, MaxWidth = 320 };
        var tooltip = new ToolTip { Content = description, PlacementTarget = info, Placement = PlacementMode.Bottom, HorizontalOffset = -4, VerticalOffset = 4 };
        // Made while the app's own fonts are asked for (the font row, or the whole window with the switch off), the description keeps them too.
        if (Fonts.IsPlain) tooltip.FontFamily = Fonts.Panel;
        info.ToolTip = tooltip;
        // An explicit help target should respond immediately, including when switching between nearby icons.
        ToolTipService.SetInitialShowDelay(info, 0);
        ToolTipService.SetBetweenShowDelay(info, 0);
        void UpdateHelp()
        {
            description.Text = help();
            AutomationProperties.SetHelpText(info, description.Text);
        }
        UpdateHelp();
        AutomationProperties.SetName(info, Loc.T(title + "说明", "About " + title));
        info.ToolTipOpening += (_, _) => UpdateHelp();
        // WPF normally keeps a tooltip open over the popup and the gap below its owner.
        // Help icons own the hover boundary; reopening here also handles immediate re-entry.
        info.MouseEnter += (_, _) => { UpdateHelp(); tooltip.IsOpen = true; };
        info.MouseLeave += (_, _) => tooltip.IsOpen = false;
        info.GotKeyboardFocus += (_, _) => { UpdateHelp(); tooltip.IsOpen = true; };
        info.LostKeyboardFocus += (_, _) => tooltip.IsOpen = false;
        info.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { tooltip.IsOpen = false; e.Handled = true; } };
        info.Unloaded += (_, _) => tooltip.IsOpen = false;
    }

    // The search box: a magnifier, the words, and a cross that empties it.
    private Grid SearchField(string hint, out TextBox input)
    {
        // The typed words and the hint are centred by their letters as drawn (LetterBox): centred by its line box, the hint's
        // Chinese sat a device pixel high at 100%. The hint is a box like this one, so it is where the typed words will be.
        var box = new LetterBox { Style = (Style)FindResource("SettingsField"), Height = 30, FontSize = 12.5, Padding = new Thickness(28, 0, 28, 0),
            FontFamily = SettingsFont(UiFontRole.Panel), Sample = "中" };
        input = box;
        AutomationProperties.SetName(box, hint);
        var placeholder = AgendaFields.Hint(box, hint, TextTertiary);
        placeholder.Height = 30;
        var glass = Stroke("M 6.5,11.5 A 5,5 0 1 1 6.51,11.5 M 10.2,10.2 L 14,14", 16, 16, TextTertiary);
        glass.IsHitTestVisible = false; glass.HorizontalAlignment = HorizontalAlignment.Left; glass.Margin = new Thickness(9, 0, 0, 0);
        var cross = Stroke("M 1,1 L 9,9 M 9,1 L 1,9", 10, 10, TextSecondary);
        var clear = new Button { Style = (Style)FindResource("SettingsGlyphButton"), Content = cross, Width = 24, Height = 24, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 3, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(clear, Loc.T("清除搜索", "Clear search"));
        clear.Click += (_, _) => { box.Clear(); box.Focus(); };
        box.TextChanged += (_, _) =>
        {
            bool any = box.Text.Length > 0;
            placeholder.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        };
        var grid = new Grid();
        grid.Children.Add(box); grid.Children.Add(placeholder); grid.Children.Add(glass); grid.Children.Add(clear);
        return grid;
    }

    // A text field's keyboard focus: the field draws no outline of its own (FocusVisualStyle is off in SettingsNumber), so its frame
    // turns to the accent color while input has the focus. rest: the frame's color without focus.
    private void FieldFocus(Border frame, UIElement input, Func<Brush> rest) =>
        input.IsKeyboardFocusWithinChanged += (_, _) => frame.BorderBrush = input.IsKeyboardFocusWithin ? UI.Brush(_palette.Accent) : rest();

    // Where each segmented control's highlight stood when the user last pressed it, so a page rebuilt by that
    // choice (theme, quick size) can still slide the highlight from the old option instead of jumping.
    private readonly Dictionary<string, (double X, DateTime Pressed)> _segmentPresses = [];

    // The selected option's fill is one shared highlight that slides between options. onCard: the control sits on an inset card,
    // where a track in the inset's own color would not show.
    private Border SegmentBorder(FrameworkElement content, bool onCard = false)
    {
        var options = ((Panel)content).Children.OfType<RadioButton>().ToList();
        string group = options.FirstOrDefault()?.GroupName ?? "";
        var move = new TranslateTransform();
        var highlight = new Border { CornerRadius = new CornerRadius(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false, RenderTransform = move, Visibility = Visibility.Hidden };
        highlight.SetResourceReference(Border.BackgroundProperty, "SettingsFillSelected");
        // The chosen option is outlined as well: its fill alone stands too close to the control's own (SW-07).
        highlight.BorderThickness = new Thickness(1); highlight.SetResourceReference(Border.BorderBrushProperty, "SettingsInputBorder");
        var host = new Grid(); host.Children.Add(highlight); host.Children.Add(content);
        void Slide(double from, double to)
        {
            if (!Soft.Enabled || Math.Abs(from - to) < 0.5) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; return; }
            var slide = new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(200))
            { EasingFunction = Soft.Out };
            // Hand the final position back to the property so later layout passes can move the highlight again.
            slide.Completed += (_, _) => { if (move.X == to) { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = to; } };
            move.BeginAnimation(TranslateTransform.XProperty, slide);
        }
        void Place(bool changed)
        {
            var chosen = options.FirstOrDefault(o => o.IsChecked == true);
            if (chosen is null || chosen.ActualWidth <= 0 || !host.IsAncestorOf(chosen)) { highlight.Visibility = Visibility.Hidden; return; }
            var at = chosen.TranslatePoint(new Point(), host);
            highlight.Width = chosen.ActualWidth; highlight.Height = chosen.ActualHeight; highlight.Margin = new Thickness(0, at.Y, 0, 0);
            double from = move.X;
            bool animate = changed && highlight.Visibility == Visibility.Visible;
            // A freshly built control continues the slide the user started on the control it replaced.
            if (!changed && _segmentPresses.TryGetValue(group, out var press) && DateTime.Now - press.Pressed < TimeSpan.FromMilliseconds(800))
            { from = press.X; animate = true; _segmentPresses.Remove(group); }
            if (animate) Slide(from, at.X); else { move.BeginAnimation(TranslateTransform.XProperty, null); move.X = at.X; }
            highlight.Visibility = Visibility.Visible;
        }
        foreach (var option in options)
        {
            option.PreviewMouseLeftButtonDown += (_, _) => { if (highlight.Visibility == Visibility.Visible) _segmentPresses[group] = (move.X, DateTime.Now); };
            option.Checked += (_, _) => Place(true);
        }
        // The first size pass places the highlight (and may start a continued slide); later passes only follow resizes.
        host.Loaded += (_, _) => { if (highlight.Visibility != Visibility.Visible) Place(false); };
        host.SizeChanged += (_, _) => { if (move.HasAnimatedProperties) return; Place(false); };
        return new Border { Child = host, Background = UI.Brush(onCard ? _palette.InsetTrack : Inset), CornerRadius = new CornerRadius(7), Padding = new Thickness(3), Margin = new Thickness(0, 4, 0, 4) };
    }

    // A slider and its framed number. With steps, the slider moves through those values (not evenly apart) and a typed number
    // takes the nearest of them; without, through whole numbers from min to max by tick.
    private (Slider Slider, Border Number) NumericControls(string title, double value, double min, double max, double tick, string unit, Action<double> changed, double[]? steps = null)
        => NumericControls(title, value, min, max, tick, unit, changed, steps, out _);

    // input: the number's text box, for a row that shows a word in place of the number (TransparencyRow).
    private (Slider Slider, Border Number) NumericControls(string title, double value, double min, double max, double tick, string unit, Action<double> changed, double[]? steps, out TextBox input)
    {
        // The slider's position of a number, and the number of a position.
        double Position(double number) => steps is null ? Math.Clamp(Math.Round(number),min,max) : Array.IndexOf(steps,steps.MinBy(step=>Math.Abs(step-number)));
        double Number(double position) => steps is null ? position : steps[(int)Math.Round(position)];
        string Shown(double position) => Number(position).ToString(steps is null ? "0" : "0.#",CultureInfo.InvariantCulture);
        if(steps is not null){min=0;max=steps.Length-1;tick=1;}
        var slider = new Slider { Style=(Style)FindResource("SettingsSlider"),Minimum=min,Maximum=max,Value=Position(value),
            SmallChange=tick,LargeChange=tick*2,TickFrequency=tick,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center };
        var box = new TextBox { Style=(Style)FindResource("SettingsNumber"),Width=40,Text=Shown(slider.Value),VerticalAlignment=VerticalAlignment.Center };
        input = box;
        AutomationProperties.SetName(slider,title); AutomationProperties.SetName(box,Loc.T(title+"数值", title+" value"));
        var units=TextLine(unit,10,TextTertiary);units.Margin=new Thickness(4,0,6,0);units.VerticalAlignment=VerticalAlignment.Center;
        var minus=new RepeatButton { Style=(Style)FindResource("SettingsStepper"),Content="−" };
        var plus=new RepeatButton { Style=(Style)FindResource("SettingsStepper"),Content="+" };
        AutomationProperties.SetName(minus,Loc.T("减少"+title, "Decrease "+title));AutomationProperties.SetName(plus,Loc.T("增加"+title, "Increase "+title));
        // The framed box: the number, its unit, a divider and the steppers (NumberBox).
        var chip=NumberBox.Create(box,units,minus,plus,UI.Brush(Divider),UI.Brush(_palette.Input),UI.Brush(_palette.InputBorder));
        FieldFocus(chip, box, () => UI.Brush(_palette.InputBorder));
        void Move(double position)
        {
            var next=Math.Clamp(Math.Round(position),min,max);
            if(Math.Abs(slider.Value-next)<.01) { box.Text=Shown(next);return; }
            slider.Value=next;
        }
        slider.ValueChanged+=(_,_)=>{box.Text=Shown(slider.Value);changed(Number(slider.Value));};
        void Commit()
        {
            if(double.TryParse(box.Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number))Move(Position(number));
            box.Text=Shown(slider.Value);
        }
        minus.Click+=(_,_)=>Move(slider.Value-tick);plus.Click+=(_,_)=>Move(slider.Value+tick);
        box.LostKeyboardFocus+=(_,_)=>Commit();
        box.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Commit();e.Handled=true;}if(e.Key==Key.Escape){box.Text=Shown(slider.Value);e.Handled=true;}};
        return(slider,chip);
    }
    private FrameworkElement Dimension(string title, double value, double min, double max, Action<double> changed)
        => Dimension(title, value, min, max, changed, out _);

    // Presets write both dimensions together. Reflect them without saving or starting the preview twice more.
    private FrameworkElement Dimension(string title, double value, double min, double max, Action<double> changed, out Action<double> display)
    {
        var panel=new StackPanel();
        bool updating = false;
        var controls = NumericControls(title, value, min, max, 10, "DIP", v => { if (!updating) changed(v); });
        display = v =>
        {
            updating = true;
            try { controls.Slider.Value = v; }
            finally { updating = false; }
        };
        KeepPreview(controls.Slider); KeepPreview(controls.Number);
        var head=new DockPanel();DockPanel.SetDock(controls.Number,Dock.Right);head.Children.Add(controls.Number);
        var label=TextLine(title,13,TextPrimary);label.VerticalAlignment=VerticalAlignment.Center;head.Children.Add(label);panel.Children.Add(head);
        controls.Slider.Margin=new Thickness(0,24,0,6);panel.Children.Add(controls.Slider);
        var scale=new DockPanel();var last=TextLine(max.ToString("0"),10,TextTertiary);DockPanel.SetDock(last,Dock.Right);scale.Children.Add(last);scale.Children.Add(TextLine(min.ToString("0"),10,TextTertiary));panel.Children.Add(scale);
        return panel;
    }

    // A question before an action that cannot be undone, in a small dialog over the settings: Cancel (Esc) or the action, in red
    // (in the accent color when it is not a danger). subject: what the action is done to, shown between the title and the message.
    private bool Confirm(string title, string message, string action, bool danger = true, FrameworkElement? subject = null, string? cancelText = null)
    {
        var dialog = new Window { Title = title, Owner = this, Width = 400, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = SettingsFont(UiFontRole.Panel),
            Background = UI.Brush(Surface), Foreground = UI.Brush(TextPrimary), ResizeMode = ResizeMode.NoResize };
        dialog.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/BrimDeck;component/SettingsResources.xaml", UriKind.Relative) });
        _palette.Apply(dialog.Resources); Native.SettingsChrome.Apply(dialog);
        dialog.SourceInitialized += (_, _) => Native.SettingsChrome.SetTheme(dialog, _palette.Dark);
        TextOptions.SetTextFormattingMode(dialog, TextFormattingMode.Display);
        bool confirmed = false;
        dialog.Content = ConfirmFrame(dialog, title, message, action, danger, subject, chosen => { confirmed = chosen; dialog.Close(); }, out var cancel);
        if (cancelText is not null) cancel.Content = cancelText;
        // Cancel has the focus, so Enter alone does not delete.
        dialog.Loaded += (_, _) => cancel.Focus();
        dialog.ShowModal();
        return confirmed;
    }

    // The confirmation's content, apart from its window so that the rendering of it for checking can draw it. styles: where the
    // buttons' styles are found; done: true for the action, false for Cancel.
    private Border ConfirmFrame(FrameworkElement styles, string title, string message, string action, bool danger, FrameworkElement? subject, Action<bool> done, out Button cancel)
    {
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        var heading = TextLine(title, 16, TextPrimary, FontWeights.SemiBold); heading.Margin = new Thickness(0, 0, 0, 10); panel.Children.Add(heading);
        if (subject is not null) { subject.Margin = new Thickness(0, 4, 0, 14); panel.Children.Add(subject); }
        var text = TextLine(message, 12.5, TextSecondary); text.TextWrapping = TextWrapping.Wrap; panel.Children.Add(text);
        cancel = ActionButton(Loc.T("取消", "Cancel"), () => done(false)); cancel.Style = (Style)styles.FindResource("SettingsOutlineButton"); cancel.IsCancel = true;
        var confirm = ActionButton(action, () => done(true)); confirm.Style = (Style)styles.FindResource(danger ? "SettingsDangerButton" : "SettingsPrimaryButton");
        foreach (var button in new[] { cancel, confirm }) { button.MinWidth = 84; button.Padding = new Thickness(14, 6, 14, 6); }
        confirm.Margin = new Thickness(8, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(cancel); buttons.Children.Add(confirm); panel.Children.Add(buttons);
        var frame = new Border { BorderThickness = new Thickness(1), Child = panel };
        frame.SetResourceReference(Border.BorderBrushProperty, "SettingsBorder");
        frame.SetResourceReference(Border.BackgroundProperty, "SettingsSurface");
        return frame;
    }
}

// A drop-down drawn as a button with a popup list (the app rows' quota source and usage app). A button reads as one that only acts;
// this one reads as a combo box with its chosen value and whether its list is open, and opens or closes it on request (SW-04).
internal sealed class DropDownButton : System.Windows.Controls.Button
{
    public Func<string> Value { get; init; } = () => "";
    public Action? CloseMenu
    {
        get => _closeMenu;
        set
        {
            var before = State;
            _closeMenu = value;
            if (before != State) Changed(before, State);
        }
    }
    private Action? _closeMenu;
    private ExpandCollapseState State => CloseMenu is null ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded;
    private void Changed(ExpandCollapseState from, ExpandCollapseState to) =>
        (UIElementAutomationPeer.FromElement(this) as Peer)?.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, from, to);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DropDownButton owner) : ButtonAutomationPeer(owner), IExpandCollapseProvider, IValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;
        protected override string GetClassNameCore() => nameof(DropDownButton);
        public override object GetPattern(PatternInterface pattern) =>
            pattern is PatternInterface.ExpandCollapse or PatternInterface.Value ? this : base.GetPattern(pattern);
        public ExpandCollapseState ExpandCollapseState => owner.State;
        public void Expand() { if (owner.CloseMenu is null) ((IInvokeProvider)this).Invoke(); }
        public void Collapse() => owner.CloseMenu?.Invoke();
        public string Value => owner.Value();
        public bool IsReadOnly => true;
        public void SetValue(string value) => throw new InvalidOperationException();
    }
}
