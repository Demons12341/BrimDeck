using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Protocol;

namespace ReadmeMedia;

// "其他工具" at the foot of the "AI 编程工具" settings page, and the window it opens (SettingsWindow.ConnectToolDialog): the first
// way, the second with another moment chosen, a long name and a Chinese one, and a session of the name arrived; in the light and
// the dark theme. The window is the real one, shown off screen, and taken whole. The session is a report handed to the app's
// AgentCenter as a hook's would be. For checking, not for the README.
internal sealed partial class Renderer
{
    private async Task AgentConnectScene()
    {
        _settings.Animations = false;
        var notices = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", notices);
        var agents = Activator.CreateInstance(Type.GetType("BrimDeck.AgentCenter, BrimDeck")!, Program.Any, null, [notices], null)!;
        Program.SetProperty(app, "Agents", agents);
        string lang = _english ? "en" : "zh";
        foreach (var (theme, name) in new[] { (SettingsTheme.Light, "light"), (SettingsTheme.Dark, "dark") })
        {
            await SettingsPage($"agent-connect-section-{lang}-{name}", 21, height: 820, theme: theme);

            _settings.Theme = theme;
            var settings = new SettingsWindow(app) { WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000, ShowActivated = false, ShowInTaskbar = false };
            settings.Show();
            async Task Shot(string file, bool script, string typed, Action<Window>? change = null)
            {
                var dialog = (Window)Program.Call(settings, "ConnectToolDialog", [typeof(bool), typeof(string)], script, typed)!;
                dialog.WindowStartupLocation = WindowStartupLocation.Manual; dialog.Left = -20000; dialog.Top = -20000; dialog.ShowActivated = false;
                dialog.Show();
                await Settle();
                change?.Invoke(dialog);
                await Settle();
                dialog.UpdateLayout();
                const double scale = 1.5;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(dialog.ActualWidth * scale), (int)Math.Ceiling(dialog.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(dialog); bitmap.Freeze();
                string full = $"agent-connect-{file}-{lang}-{name}";
                Write(bitmap, Path.Combine(output, full + ".png"));
                Console.WriteLine(full + " " + dialog.ActualWidth.ToString("0", CultureInfo.InvariantCulture) + "x" + dialog.ActualHeight.ToString("0", CultureInfo.InvariantCulture));
                dialog.Close();
            }
            // Clicks the moment whose --state value is given, as the user would.
            static void Moment(Window dialog, string state)
            {
                var row = Descendants<Button>(dialog).First(b => AutomationProperties.GetName(b).EndsWith(" " + state, StringComparison.Ordinal));
                row.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            }
            // A session of the name reports, as its hook would.
            void Arrive(string tool) => Program.Call(agents, "Report", [typeof(NoticeMessage), typeof(bool)], new NoticeMessage
            {
                Type = NoticeTypes.Agent, AppId = BrimCommandLine.ToolId(tool), AppName = tool, Session = "s-" + Guid.NewGuid().ToString("N"), State = AgentSessionStates.Working
            }, false);

            await Shot("hooks", false, "My Agent");
            await Shot("script", true, "My Agent", d => Moment(d, AgentSessionStates.Question));
            await Shot("hooks-long", false, "A coding agent with a rather long name of its own");
            await Shot("script-long", true, "A coding agent with a rather long name of its own");
            await Shot("hooks-chinese", false, "我的编程助手");
            await Shot("script-chinese", true, "我的编程助手", d => Moment(d, AgentSessionStates.Done));
            await Shot("hooks-empty", false, "");
            await Shot("hooks-quotes", false, "Say \"hi\" $HOME");
            await Shot("hooks-connected", false, "My Agent", _ => Arrive("My Agent"));
            await Shot("script-connected", true, "我的编程助手", _ => Arrive("我的编程助手"));
            // A short screen: the steps scroll under the fixed title and switch (the limit set as a work area 560 high sets it).
            await Shot("script-short", true, "My Agent", d => Descendants<ScrollViewer>(d).First(v => v.MaxHeight is > 300 and < double.PositiveInfinity).MaxHeight = 410);
            // Closing a shown settings window saves its size into the invented settings, which the app here cannot; it is hidden instead.
            settings.Hide();
        }
    }
}
