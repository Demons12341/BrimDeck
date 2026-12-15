using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// "提示样式" of the "Agent" settings page, alone under the page's title, in its states: only the default style with two tools
// (no tabs, no list of tools), and with a question that stays with a look of its own; three styles with the tools spread over
// them; a style whose approval has a staying look of its own; one whose start flashes with the liquid alone (no glow color, the
// sound moving up) and whose finished turn flashes with both; the menu of "添加工具" open; a name being edited; no tool turned
// on; a style no tool uses; a name of 40 characters beside an English one; the English interface; a wider window, where the
// looks' controls go two to a line. The tools turned on are given here, so nothing is read from this PC. For checking, not for
// the README.
internal sealed partial class Renderer
{
    private async Task AgentStylesScene()
    {
        _settings.Animations = false;
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        string[] two = ["claude", "cursor"];
        string[] all = ["claude", "codex", "antigravity", "qoder", "opencode", "commandcode", "trae", "zcode"];
        var quiet = new AgentStyle
        {
            Id = "quiet", Name = Loc.T("安静", "Quiet"),
            Approval = new() { Show = AgentShow.Stay, Own = true, Look = new() { Color = "#EDA067", Sound = NoticeSounds.None }, StaySeconds = 300 }
        };
        var claude = new AgentStyle
        {
            Id = "claude", Name = Loc.T("Claude 专用", "For Claude"),
            Start = new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Light = false, Color = NoticeStyle.AppColor, Sound = "knock", Seconds = 1 } },
            Done = new() { Show = AgentShow.Flash, Own = true, Look = new() { Liquid = true, Light = true, Color = "#6CC892", Sound = "chord", Seconds = 5 } }
        };

        foreach (var theme in new[] { SettingsTheme.Light, SettingsTheme.Dark })
        {
            string tail = theme == SettingsTheme.Dark ? "-dark" : "";
            _settings.AgentStyles = [AgentStyle.Default()]; _settings.AgentStyleOf = new(StringComparer.Ordinal);
            await StylesShot("agent-styles-default" + tail, two, AgentStyle.DefaultId, theme, 560);
            var asking = AgentStyle.Default();
            asking.Question = new() { Show = AgentShow.Stay, Own = true, Look = new() { Liquid = true, Color = "#E68AC8", Sound = "chimes" }, StaySeconds = 60 };
            _settings.AgentStyles = [asking];
            await StylesShot("agent-styles-default-own" + tail, two, AgentStyle.DefaultId, theme, 700);

            _settings.AgentStyles = [AgentStyle.Default(), quiet.Copy(), claude.Copy()];
            _settings.AgentStyleOf = new(StringComparer.Ordinal) { ["claude"] = "claude", ["codex"] = "quiet", ["trae"] = "quiet" };
            await StylesShot("agent-styles-three" + tail, all, AgentStyle.DefaultId, theme, 820);
            await StylesShot("agent-styles-quiet" + tail, all, "quiet", theme, 1020);
            await StylesShot("agent-styles-claude" + tail, all, "claude", theme, 1300);
            // A wider window: the looks' controls two to a line.
            await StylesShot("agent-styles-claude-wide" + tail, all, "claude", theme, 1000, width: 1120);
            await StylesShot("agent-styles-menu" + tail, all, "claude", theme, 1300, menu: true);
            await StylesShot("agent-styles-rename" + tail, all, "quiet", theme, 1020, rename: true);
            await StylesShot("agent-styles-none" + tail, [], "quiet", theme, 1020);
            await StylesShot("agent-styles-unused" + tail, ["claude", "cursor"], "quiet", theme, 1020);

            string longName = Loc.T("夜间长时间运行任务专用样式，只在需要审批或回答时提醒，完成时保持安静不打扰你", "Overnight runs: tell me of approvals only");
            _settings.AgentStyles = [AgentStyle.Default(), new() { Id = "long", Name = longName[..Math.Min(longName.Length, AgentStyle.MaxName)] }, new() { Id = "english", Name = "Pairing" }, quiet.Copy()];
            _settings.AgentStyleOf = new(StringComparer.Ordinal) { ["codex"] = "long" };
            await StylesShot("agent-styles-long" + tail, all, "long", theme, 820);
        }

        // The English words, with the names' column wider.
        string language = Loc.Language;
        Loc.Use(Loc.English);
        _settings.AgentStyles = [AgentStyle.Default(), quiet.Copy(), claude.Copy()];
        _settings.AgentStyleOf = new(StringComparer.Ordinal) { ["claude"] = "claude", ["codex"] = "quiet", ["trae"] = "quiet" };
        await StylesShot("agent-styles-quiet-en", all, "quiet", SettingsTheme.Light, 1020);
        await StylesShot("agent-styles-claude-en", all, "claude", SettingsTheme.Light, 1300);
        await StylesShot("agent-styles-claude-en-wide", all, "claude", SettingsTheme.Light, 1000, width: 1160);
        Loc.Use(language);
        _settings.AgentStyles = [AgentStyle.Default()]; _settings.AgentStyleOf = new(StringComparer.Ordinal);
    }

    // The section alone under the page's title: the page is built, everything after its title is taken away and the section is
    // built in its place for the tools on. shown: the selected style; menu draws the menu of "添加工具" where its popup opens.
    private async Task StylesShot(string name, string[] on, string shown, SettingsTheme theme, double height, bool menu = false, bool rename = false, double width = 960)
    {
        const double scale = 1.5;
        _settings.Theme = theme;
        var window = new SettingsWindow(app);
        window.ShowPage(21);
        var content = (StackPanel)Program.Field(window, "_content")!;
        while (content.Children.Count > 1) content.Children.RemoveAt(content.Children.Count - 1);
        Program.SetField(window, "_agentStyleShown", shown);
        Program.SetField(window, "_agentStyleRenaming", rename);
        var tools = on.Select(AgentHarnesses.Find).OfType<AgentHarness>().ToList();
        Program.Call(window, "AgentStylesSection", [typeof(IReadOnlyList<AgentHarness>)], tools);
        var root = window.RootVisual;
        var resources = window.Resources;
        window.Content = null;
        root.Resources = resources;
        TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
        root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height));
        await Settle();
        root.UpdateLayout();
        FrameworkElement picture = root;
        if (menu && Find(root, "AgentStyleAdd") is { } add)
        {
            var others = tools.Where(tool => _settings.AgentStyleFor(tool.Id).Id != shown).ToList();
            var list = (Border)Program.Call(window, "AgentStyleMenu", [typeof(IReadOnlyList<AgentHarness>), typeof(Action<AgentHarness>)], others, (Action<AgentHarness>)(_ => { }))!;
            // Its right edge under the button's, as the popup opens.
            list.Resources = resources;
            list.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var at = add.TranslatePoint(new Point(add.ActualWidth - list.DesiredSize.Width, add.ActualHeight + 4), root);
            list.Resources = null;
            list.HorizontalAlignment = HorizontalAlignment.Left; list.VerticalAlignment = VerticalAlignment.Top; list.Margin = new Thickness(at.X, at.Y, 0, 0);
            root.Resources = null;
            var stage = new Grid { Resources = resources };
            stage.Children.Add(root); stage.Children.Add(list);
            TextOptions.SetTextFormattingMode(stage, TextFormattingMode.Ideal);
            stage.Measure(new Size(width, height)); stage.Arrange(new Rect(0, 0, width, height));
            await Settle();
            stage.UpdateLayout();
            picture = stage;
        }
        var bitmap = new RenderTargetBitmap((int)(width * scale), (int)(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(picture); bitmap.Freeze();
        Write(bitmap, Path.Combine(output, name + ".png"));
        Console.WriteLine(name);
        try { window.Close(); } catch (ArgumentOutOfRangeException) { }

        static FrameworkElement? Find(DependencyObject parent, string id)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is FrameworkElement element && AutomationProperties.GetAutomationId(element) == id) return element;
                if (Find(child, id) is { } found) return found;
            }
            return null;
        }
    }
}
