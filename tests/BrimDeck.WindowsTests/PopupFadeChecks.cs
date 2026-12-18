using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using BrimDeck;

// Text in a pop-up that fades in is drawn while the pop-up is still see-through, which gives it no known ground and draws it in
// grayscale. Once the pop-up is opaque it must be drawn again with ClearType (2026-12-18: tooltips stayed grayscale over their
// opaque surface and looked blurred). Each kind of pop-up is opened as the app opens it, with the fade Windows can ask for
// forced on, and every text in it must be drawn on its ground once the fade is over. The windows lie off the screen and are not
// activated; the pop-ups show at the screen's edge for a moment.
internal static class PopupFadeChecks
{
    private static readonly Brush Surface = Frozen(Color.FromRgb(0x1F, 0x1F, 0x23));
    private static readonly Brush Ink = Frozen(Colors.White);

    private static SolidColorBrush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    // Lets the dispatcher run, rendering included, for the given time.
    private static void Wait(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static List<BrowserLabel> Labels(DependencyObject root)
    {
        var found = new List<BrowserLabel>();
        void Walk(DependencyObject node)
        {
            if (node is BrowserLabel label) found.Add(label);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        return found;
    }

    private static Visual Top(Visual visual)
    {
        while (VisualTreeHelper.GetParent(visual) is Visual parent) visual = parent;
        return visual;
    }

    private static void Expect(Action<string, bool> check, string name, DependencyObject? root)
    {
        Wait(900);
        var labels = root is null ? [] : Labels(root);
        check($"pop-up fade: {name} draws its text with ClearType once it has faded in ({labels.Count(label => label.OnGround)} of {labels.Count})",
            labels.Count > 0 && labels.All(label => label.OnGround));
    }

    private static ControlTemplate Plain(Type type, Type presenter)
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Surface);
        border.SetValue(Border.PaddingProperty, new Thickness(8, 4, 8, 4));
        border.AppendChild(new FrameworkElementFactory(presenter));
        return new ControlTemplate(type) { VisualTree = border };
    }

    // As the settings' drop-downs (SettingsResources.xaml): the list in a see-through pop-up, on an opaque surface, in a scroll view.
    private static ControlTemplate DropDown()
    {
        var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
        popup.SetValue(Popup.AllowsTransparencyProperty, true);
        popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
        popup.SetBinding(Popup.IsOpenProperty, new System.Windows.Data.Binding(nameof(ComboBox.IsDropDownOpen))
            { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, Surface);
        border.SetValue(Border.PaddingProperty, new Thickness(4));
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, false);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        border.AppendChild(scroll);
        popup.AppendChild(border);
        var root = new FrameworkElementFactory(typeof(Grid));
        root.AppendChild(popup);
        return new ControlTemplate(typeof(ComboBox)) { VisualTree = root };
    }

    public static void Run(Action<string, bool> check)
    {
        var app = Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var added = new object[] { new DataTemplateKey(typeof(string)), SystemParameters.ToolTipPopupAnimationKey, SystemParameters.MenuPopupAnimationKey };
        var before = added.Select(key => app.Resources.Contains(key) ? app.Resources[key] : null).ToArray();
        // As App.xaml: plain strings are shown by BrowserLabel. Tooltips and menus fade in as Windows' animation settings can ask.
        var template = new DataTemplate(typeof(string));
        var label = new FrameworkElementFactory(typeof(BrowserLabel));
        label.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding());
        template.VisualTree = label;
        app.Resources[added[0]] = template;
        app.Resources[added[1]] = PopupAnimation.Fade;
        app.Resources[added[2]] = PopupAnimation.Fade;

        var owner = new Border { Width = 160, Height = 24, Background = Brushes.Black };
        var combo = new ComboBox { Width = 160, Height = 24, Foreground = Ink, Template = DropDown(), ItemsSource = new[] { "今日 Token", "七日 Token" } };
        var panel = new StackPanel { Background = Brushes.Black, Children = { owner, combo } };
        var window = new Window { Left = -10000, Top = -10000, Width = 300, Height = 200, ShowInTaskbar = false, ShowActivated = false,
            WindowStyle = WindowStyle.None, Background = Brushes.Black, Foreground = Ink, Content = panel };
        ToolTip? tip = null;
        ContextMenu? menu = null, entering = null;
        try
        {
            window.Show();
            Wait(100);

            // A tooltip: WPF fades its pop-up's root in.
            tip = new ToolTip { Content = "今日 Token · 287,258,817", Background = Surface, Foreground = Ink, PlacementTarget = owner,
                Placement = PlacementMode.Bottom, HasDropShadow = false, Template = Plain(typeof(ToolTip), typeof(ContentPresenter)) };
            tip.IsOpen = true;
            Expect(check, "a tooltip", tip);
            tip.IsOpen = false;

            // A context menu: WPF fades its pop-up's root in.
            menu = new ContextMenu { PlacementTarget = owner, Placement = PlacementMode.Bottom, HasDropShadow = false, Foreground = Ink,
                Template = Plain(typeof(ContextMenu), typeof(ItemsPresenter)), Items = { new MenuItem { Header = "复制" }, new MenuItem { Header = "删除" } } };
            menu.IsOpen = true;
            Expect(check, "a context menu", menu);
            menu.IsOpen = false;

            // A context menu that enters by its surface (PopupMotion.Attach(menu, chrome), the music source menu).
            entering = new ContextMenu { PlacementTarget = owner, Placement = PlacementMode.Bottom, HasDropShadow = false, Foreground = Ink,
                Template = Plain(typeof(ContextMenu), typeof(ItemsPresenter)), Items = { new MenuItem { Header = "汽水音乐" }, new MenuItem { Header = "QQ 音乐" } } };
            PopupMotion.Attach(entering, () => VisualTreeHelper.GetChildrenCount(entering) > 0 ? VisualTreeHelper.GetChild(entering, 0) as UIElement : null);
            entering.IsOpen = true;
            Expect(check, "a context menu entering by its surface", entering);
            entering.IsOpen = false;

            // A drop-down: PopupMotion brings its list in (Soft.Enter).
            PopupMotion.Attach(combo);
            combo.IsDropDownOpen = true;
            Wait(50);
            var list = combo.Template.FindName("PART_Popup", combo) is Popup { Child: { } child } ? Top(child) : null;
            Expect(check, "a drop-down's list", list);
            combo.IsDropDownOpen = false;
        }
        finally
        {
            if (tip is not null) tip.IsOpen = false;
            if (menu is not null) menu.IsOpen = false;
            if (entering is not null) entering.IsOpen = false;
            combo.IsDropDownOpen = false;
            window.Close();
            for (int i = 0; i < added.Length; i++)
                if (before[i] is null) app.Resources.Remove(added[i]); else app.Resources[added[i]] = before[i];
        }
    }
}
