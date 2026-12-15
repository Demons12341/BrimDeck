using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices' "通用" settings page, the apps page with applications' own looks open, the collapsed view page and some other
// pages, in the light and the dark theme, with each group title's distance to its group's divider written to the console: the
// title line is 20 high and 6 above the divider whether it carries words only, an info mark or a button. For checking, not
// for the README; runs only when named (notice-general-check).
internal sealed partial class Renderer
{
    private async Task NoticeGeneralCheckScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        foreach (var listed in DeckSettings.DefaultNoticeApps()) if (_settings.NoticeRule(listed.Key) is null) _settings.NoticeApps.Add(listed);
        _settings.NoticeAppsListed = true;
        if (_settings.NoticeRule("windows:Outlook") is null) _settings.NoticeApps.Add(new NoticeAppRule { Key = "windows:Outlook", Name = "Outlook" });
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        string tail = Loc.IsEnglish ? "-en" : "";
        _settings.NoticeStripAgents = true;
        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
            await CheckPage("general" + tail + (theme == SettingsTheme.Dark ? "-dark" : ""), 19, 2100, theme);
        // The states: the profile shows no notices, the sessions are off (so "合并为一组" is too).
        _settings.NoticesPage = false; _settings.NoticeStripAgents = false;
        _settings.NoticeStyles.Flash.Color = NoticeStyle.AppColor; _settings.NoticeStyles.Stay.Color = "#E68AC8";
        await CheckPage("general-off" + tail, 19, 2100, SettingsTheme.Light);
        _settings.NoticeStripAgents = true; _settings.NoticeStyles.Flash.Color = ""; _settings.NoticeStyles.Stay.Color = "";

        _settings.NoticeRule("windows:QQ")!.Styles = new() { Flash = new() { Color = "#6FA0F2", Seconds = 8 }, Call = new() { Color = "#6CC892", Liquid = true } };
        _settings.NoticeRule("windows:Outlook")!.Styles = new() { Flash = new() { Color = NoticeStyle.AppColor } };
        await CheckPage("apps-own" + tail, 20, 2400, SettingsTheme.Light, window =>
        {
            var open = (HashSet<string>)Program.Field(window, "_noticeAppsOpen")!;
            open.Add("windows:QQ"); open.Add("windows:Outlook");
        });
        await CheckPage("collapsed" + tail, 1, 2600, SettingsTheme.Light);
        await CheckPage("app-general" + tail, 0, 1600, SettingsTheme.Light);
        await CheckPage("about" + tail, 7, 900, SettingsTheme.Light);
        await CheckPage("agents" + tail, 21, 1800, SettingsTheme.Light);
        await CheckPage("mail" + tail, 22, 900, SettingsTheme.Light);
    }

    private async Task CheckPage(string name, int page, double height, SettingsTheme theme, Action<SettingsWindow>? prepare = null)
    {
        const double scale = 1.5, width = 960;
        _settings.Theme = theme;
        var window = new SettingsWindow(app);
        prepare?.Invoke(window);
        window.ShowPage(page);
        var root = window.RootVisual;
        var resources = window.Resources;
        window.Content = null;
        root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
        await Settle();
        root.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        Measure(root, root);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }

        // Each title line: the words' middle and the line's bottom to the next element's top (the divider); each holder's child,
        // whether it is laid out at the height it asks for, unclipped.
        static void Measure(DependencyObject parent, Visual root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is Grid { Height: 20 } row && row.Margin.Bottom == 6 && row.Parent is Panel panel && row.Visibility == Visibility.Visible)
                {
                    int at = panel.Children.IndexOf(row);
                    var next = at + 1 < panel.Children.Count ? panel.Children[at + 1] as FrameworkElement : null;
                    double top = row.TranslatePoint(new Point(), (UIElement)root).Y;
                    double divider = next is null ? double.NaN : next.TranslatePoint(new Point(), (UIElement)root).Y;
                    var words = First<TextBlock>(row);
                    double middle = words is null ? double.NaN : words.TranslatePoint(new Point(0, words.ActualHeight / 2), (UIElement)root).Y;
                    var parts = new List<string>();
                    foreach (var holder in row.Children.OfType<Border>())
                        if (holder.Child is FrameworkElement inner)
                        {
                            var box = inner.TranslatePoint(new Point(), (UIElement)root);
                            bool clipped = LayoutInformation.GetLayoutClip(inner) is { } clip && clip.Bounds.Height < inner.ActualHeight - .5;
                            parts.Add($"{inner.GetType().Name} h={inner.ActualHeight:0.#} asks={inner.DesiredSize.Height:0.#} y={box.Y - top:0.#}..{box.Y - top + inner.ActualHeight:0.#}{(clipped ? " CLIPPED" : "")}");
                        }
                    Console.WriteLine($"  title \"{words?.Text}\": words' middle to divider {divider - middle:0.##}, line top to divider {divider - top:0.##}; {string.Join("; ", parts)}");
                }
                Measure(child, root);
            }
        }

        static T? First<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T found) return found;
                if (First<T>(child) is { } deeper) return deeper;
            }
            return null;
        }
    }
}
