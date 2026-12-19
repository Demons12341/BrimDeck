using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using BrimDeck.Core;
using BrimDeck.Core.Agents;
using BrimDeck.Native;

namespace BrimDeck;

// The desktop clients in the "Agent" table (DesktopAgents): a row each, after the tools with hooks, with the same columns and a
// switch of its own (DeckSettings.AgentDesktopOn). Those whose local records are read go on and off at once. Doubao keeps its
// plugin in the user's account: turning it on asks first and then uploads the plugin through Doubao's own window
// (DoubaoInstaller); turning it off only stops listening, and its card says how to remove the plugin in Doubao.
public sealed partial class SettingsWindow
{
    // How the last automatic install of the Doubao plugin ended, for this run of BrimDeck; Installing while it runs.
    private enum DoubaoInstall { None, Installing, Updating, Failed, Unconfirmed }
    private static DoubaoInstall s_doubaoInstall;

    // What the page reads of Doubao's plugin and of PATH. The rendering of this page for checking puts its own in their place, so
    // that no file or registry value is read.
    internal Func<HookState> DoubaoPluginState = () => DoubaoPlugin.AccountState(DesktopDataDirectories.Paths());
    private HookState _doubaoState;
    internal Func<bool> BrimFindable = BrimCommand.Findable;

    // Doubao runs brim from its plugin, so it needs brim.exe as the hooks do; and not while its plugin is being installed.
    private static bool DesktopSwitchable(DesktopAgent tool, bool brim)
        => tool.Kind != DesktopAgentKind.AccountPlugin || brim && s_doubaoInstall is not (DoubaoInstall.Installing or DoubaoInstall.Updating);

    private FrameworkElement DesktopToolRow(DesktopAgent tool, bool brim)
    {
        bool on = S.AgentDesktopOn.Contains(tool.Id);
        var row = AgentGrid(44);
        var icon = NoticeAppIcon(tool.Name, _app.Agents?.ToolIcon(tool.Id) ?? AgentIcons.Ref(tool.Id), 26, _app.Notices);
        icon.HorizontalAlignment = HorizontalAlignment.Left; icon.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(icon);
        var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var name = TextLine(tool.Name, 13, TextPrimary, on ? FontWeights.SemiBold : FontWeights.Normal); name.TextTrimming = TextTrimming.CharacterEllipsis;
        var covers = TextLine(tool.Components, 11.5, TextTertiary); covers.TextWrapping = TextWrapping.Wrap;
        labels.Children.Add(name); labels.Children.Add(covers);
        row.Children.Add(At(labels, 1));
        var lines = new StackPanel();
        lines.Children.Add(row);
        return AgentRow(tool.Id, tool.Id, tool.Name, row, lines, false, name,
            [AgentAnswers(row, tool.Id, tool.Name, tool.Approvals, tool.Questions, null)],
            () => S.AgentDesktopOn.Contains(tool.Id), () => DesktopSwitchable(tool, brim),
            () => DesktopStatus(tool, S.AgentDesktopOn.Contains(tool.Id)), value => TurnDesktop([tool], value, one: true));
    }

    private (FrameworkElement? Status, FrameworkElement? Card) DesktopStatus(DesktopAgent tool, bool on)
    {
        bool seen = S.AgentHarnessesSeen.Contains(tool.Id);
        FrameworkElement Connected() => StatusLabel(Loc.T("已连接", "Connected"), AnswerDot(true, _palette.Positive), TextSecondary, null);
        if (tool.Kind == DesktopAgentKind.LocalRecords)
        {
            if (!on) return (null, null);
            return (seen ? Connected() : StatusLabel(Loc.T("尚未收到会话", "No session yet"), AnswerDot(false, _palette.Caution), TextSecondary, null), null);
        }
        if (!on)
        {
            if (!IsOn(_doubaoState)) return (null, null);
            return StatusWithCard(tool.Name, Loc.T("插件仍在豆包中", "Plugin still in Doubao"), false, Loc.T("已停止显示豆包的会话", "Doubao sessions are no longer shown"),
            [
                Paragraph(Loc.T("插件仍保留在你的豆包账号中，再次开启时无需重新安装。如需卸载，请在豆包中操作：",
                    "The plugin stays in your Doubao account, so turning Doubao on again needs no new install. To uninstall it, in Doubao:"), TextSecondary),
                NumberedStep(1, Loc.T($"打开“{Plugins}”，单击“{Whole("管理")}”。", $"Open “{Plugins}” (Plugins & skills) and select “{Whole("管理")}” (Manage).")),
                // Doubao's list has no delete: the plugin's own page does, under "…" (checked 2026-12-15).
                NumberedStep(2, Loc.T($"单击“{Whole("BrimDeck 会话状态")}”，再单击右下角的“…”，选择“{Whole("卸载")}”。",
                    $"Select “{Whole("BrimDeck 会话状态")}” (BrimDeck session status), then “…” at the lower right, and choose “{Whole("卸载")}” (Uninstall).")),
                CardButtons(CardButton(Loc.T("打开插件管理", "Open plugin manager"), OpenDoubaoPlugins)),
                CardFoot(Loc.T("插件随账号同步。卸载后，其他电脑上的 BrimDeck 也不会再收到豆包的会话。",
                    "The plugin syncs with the account: once uninstalled, BrimDeck on your other PCs stops receiving Doubao sessions too."))
            ], quiet: true);
        }
        if (s_doubaoInstall == DoubaoInstall.Installing)
            return (StatusLabel(Loc.T("正在安装…", "Installing…"), AnswerDot(false, _palette.InputBorder), TextSecondary, null), null);
        if (s_doubaoInstall == DoubaoInstall.Updating)
            return (StatusLabel(Loc.T("正在更新…", "Updating…"), AnswerDot(false, _palette.InputBorder), TextSecondary, null), null);
        if (_doubaoState == HookState.Unreadable)
            return StatusWithCard(tool.Name, Loc.T("无法读取插件", "Plugin unreadable"), true, Loc.T("无法检查豆包插件", "Cannot check the Doubao plugin"),
                [Paragraph(Loc.T("请在豆包中检查插件，随后单击“重新查找”。", "Check the plugin in Doubao, then select Look again."))]);
        if (_doubaoState == HookState.Outdated)
        {
            bool retry = s_doubaoInstall is DoubaoInstall.Failed or DoubaoInstall.Unconfirmed;
            return StatusWithCard(tool.Name, Loc.T("需要更新", "Needs update"), true,
                retry ? Loc.T("未能确认插件已更新", "Could not verify the update") : Loc.T("豆包插件需要更新", "Doubao plugin update available"),
            [
                Paragraph(retry ? Loc.T("请检查豆包中的“BrimDeck 会话状态”。也可以在“插件 · 技能”中单击“添加 › 上传插件”，选择新版文件，确认同名插件为 brimdeck-status 后单击“上传并替换”。",
                    "Check BrimDeck session status in Doubao. To update manually, choose Plugins & skills › Add › Upload plugin. Select the file and choose Upload and replace only for brimdeck-status.")
                    : Loc.T("更新“BrimDeck 会话状态”插件后，同一账号下的豆包和豆包工作会同步更新。",
                    "The updated BrimDeck session status plugin syncs to Doubao and Doubao Work on the same account.")),
                CardButtons(CardButton(Loc.T("更新插件", "Update plugin"), AskUpdateDoubao, primary: true),
                    CardButton(Loc.T("显示插件文件", "Show plugin file"), ShowDoubaoZip))
            ]);
        }
        if (!BrimFindable())
            return StatusWithCard(tool.Name, Loc.T("找不到 brim", "brim not found"), true, Loc.T("豆包无法运行 brim 命令", "Doubao cannot run the brim command"),
            [
                Paragraph(Loc.T("豆包的插件通过 brim 命令把会话交给 BrimDeck，需要 BrimDeck 的文件夹在 PATH 中。",
                    "Doubao’s plugin hands its sessions to BrimDeck through the brim command, which needs BrimDeck’s folder in PATH.")),
                CardButtons(CardButton(Loc.T("加入 PATH", "Add to PATH"), AddBrimToPath, primary: true)),
                CardFoot(Loc.T("加入后，请重新启动豆包。", "Then restart Doubao."))
            ]);
        if (_doubaoState == HookState.Missing)
        {
            string reason = s_doubaoInstall switch
            {
                DoubaoInstall.Failed => Loc.T("BrimDeck 没能在豆包中完成上传。豆包可能尚未登录，或界面与预期不同。请按以下步骤手动上传：",
                    "BrimDeck could not finish the upload in Doubao. Doubao may not be signed in, or its window differs from what BrimDeck knows. Upload the plugin yourself:"),
                DoubaoInstall.Unconfirmed => Loc.T("BrimDeck 没能确认插件已上传。请在豆包的“插件 · 技能”中查看；如果没有，请按以下步骤手动上传：",
                    "BrimDeck could not confirm the upload. Look in Doubao’s “插件 · 技能” (Plugins & skills); if the plugin is not there, upload it yourself:"),
                _ => Loc.T("你的豆包账号中还没有 BrimDeck 插件。可以自动安装，或按以下步骤手动上传：",
                    "Your Doubao account has no BrimDeck plugin yet. Install it automatically, or upload it yourself:")
            };
            bool tried = s_doubaoInstall is DoubaoInstall.Failed or DoubaoInstall.Unconfirmed;
            return StatusWithCard(tool.Name, Loc.T("需要手动上传", "Upload needed"), false,
                tried ? Loc.T("自动安装未完成", "The automatic install did not finish") : Loc.T("插件尚未安装", "The plugin is not installed"),
            [
                Paragraph(reason, TextSecondary),
                NumberedStep(1, Loc.T($"在豆包中按 {Whole("Ctrl+Shift+S")}，打开“{Plugins}”。", $"In Doubao, press {Whole("Ctrl+Shift+S")} to open “{Plugins}” (Plugins & skills).")),
                NumberedStep(2, Loc.T($"单击“{Whole("添加")}”，选择“{Whole("上传插件")}”，再单击“{Whole("选择文件")}”。", $"Select “{Whole("添加")}” (Add), then “{Whole("上传插件")}” (Upload plugin), then “{Whole("选择文件")}” (Choose file).")),
                NumberedStep(3, Loc.T($"选择 {DoubaoPlugin.FileName}。单击“显示插件文件”可在资源管理器中找到它。", $"Choose {DoubaoPlugin.FileName}. Show plugin file finds it in File Explorer.")),
                CardButtons(CardButton(tried ? Loc.T("重试自动安装", "Try again") : Loc.T("自动安装", "Install automatically"), InstallDoubao, primary: true),
                    CardButton(Loc.T("显示插件文件", "Show plugin file"), ShowDoubaoZip)),
                CardFoot(Loc.T("上传后，在工作模式中发送一条消息。收到会话后，此处显示“已连接”。", "Then send a message in Work mode. Once a session arrives, this shows “Connected”."))
            ]);
        }
        if (seen) return (Connected(), null);
        return StatusWithCard(tool.Name, Loc.T("还需完成一步", "One more step"), false, Loc.T("插件已安装，还需完成一步", "The plugin is in; one more step"),
        [
            Paragraph(Loc.T("在豆包或豆包工作中切换到“工作模式”，发送一条消息。", "In Doubao or Doubao Work, switch to Work mode and send a message.")),
            Paragraph(Loc.T($"如果豆包的“{Plugins}”中没有“{Whole("BrimDeck 会话状态")}”，请重新安装。",
                $"If “{Whole("BrimDeck 会话状态")}” (BrimDeck session status) is missing from Doubao’s “{Plugins}” (Plugins & skills), install it again."), TextSecondary),
            CardButtons(CardButton(Loc.T("重新安装", "Install again"), () => AskInstallDoubao(false))),
            CardFoot(Loc.T("收到会话后，此处显示“已连接”。若豆包在安装 BrimDeck 之前已经打开，请先重新启动豆包。",
                "Once a session arrives, this shows “Connected”. If Doubao was open before BrimDeck was installed, restart Doubao first."))
        ]);
    }

    // Doubao's own names for its controls, kept on one line: a break inside one ("管 理") makes it hard to find in Doubao.
    private static string Plugins => Whole("插件 · 技能");
    private static string Whole(string words) => string.Join('\u2060', words.Replace(' ', '\u00A0').Select(c => c.ToString()));

    private TextBlock Paragraph(string words, string color)
    {
        var text = Paragraph(words);
        text.Foreground = UI.Brush(color);
        return text;
    }

    // The note at a card's foot, under a line: what follows once the steps are done.
    private Border CardFoot(string words)
    {
        var text = TextLine(words, 11.5, TextSecondary);
        text.TextWrapping = TextWrapping.Wrap; text.LineHeight = 18; text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
        return new Border { Child = text, BorderBrush = UI.Brush(_palette.RowDivider), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 9, 0, 0), Margin = new Thickness(0, 2, 0, 0) };
    }

    private Button CardButton(string words, Action action, bool primary = false)
    {
        var button = ActionButton(words, action, primary: primary);
        if (!primary) button.Style = (Style)FindResource("SettingsOutlineButton");
        button.Padding = new Thickness(14, 6, 14, 6);
        return button;
    }

    private static StackPanel CardButtons(params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        for (int i = 0; i < buttons.Length; i++) { if (i > 0) buttons[i].Margin = new Thickness(8, 0, 0, 0); row.Children.Add(buttons[i]); }
        return row;
    }

    // Turns desktop clients on or off. one: the tool's own switch, whose card opens once it changed. all: "Turn all on", whose
    // question about Doubao says that the others are on already.
    private void TurnDesktop(IReadOnlyList<DesktopAgent> tools, bool on, bool one = false, bool all = false)
    {
        if (tools.Count == 0) return;
        _agentOperation++;
        CloseAgentFlyout(false);
        var doubao = tools.FirstOrDefault(tool => tool.Kind == DesktopAgentKind.AccountPlugin);
        if (doubao is not null) _doubaoState = DoubaoPluginState();
        if (!on)
        {
            Change(s => s.AgentDesktopOn.RemoveAll(id => tools.Any(tool => tool.Id == id)), DeckRefresh.Notices);
            // Its plugin stays in the account: the card says so, and how to remove it there.
            if (one && doubao is not null && IsOn(_doubaoState)) _agentFlyout = doubao.Id;
            RefreshAgentRows(tools.Select(tool => tool.Id));
            return;
        }
        var now = tools.Where(tool => tool != doubao || _doubaoState != HookState.Missing).ToList();
        if (now.Count > 0) TurnDesktopOn(now);
        if (one && doubao is not null && now.Contains(doubao)) _agentFlyout = doubao.Id;
        RefreshAgentRows(tools.Select(tool => tool.Id));
        if (doubao is null || now.Contains(doubao)) return;
        // Asked once the page shows the other tools on, not inside the switch's own event.
        Dispatcher.BeginInvoke(() => AskInstallDoubao(all));
    }

    // Asks before BrimDeck works in Doubao's window, then turns Doubao on and installs its plugin. all: asked by "Turn all on".
    private void AskInstallDoubao(bool all)
    {
        string first = all
            ? Loc.T("其他工具已开启。豆包还需要在你的账号中安装 BrimDeck 插件，请确认已在豆包中登录。",
                "The other tools are on. Doubao needs the BrimDeck plugin in your account; make sure you are signed in to Doubao.")
            : Loc.T("豆包需要在你的账号中安装 BrimDeck 插件。请确认已在豆包中登录。",
                "Doubao needs the BrimDeck plugin in your account. Make sure you are signed in to Doubao.");
        string message = first + "\n\n" + Loc.T(
            "单击“自动安装”后，BrimDeck 会打开豆包，依次进入“插件 · 技能 › 添加 › 上传插件”并选择插件文件，约需 10 秒，期间请勿操作豆包窗口。\n\n插件只在工作模式中，把每轮的提示词和最后一条回复交给本机 BrimDeck。豆包与豆包工作使用同一个账号时，安装一次即可。",
            "Once you select Install automatically, BrimDeck opens Doubao, goes to “插件 · 技能 › 添加 › 上传插件” (Plugins & skills › Add › Upload plugin) and chooses the plugin file. This takes about 10 seconds; leave the Doubao window alone meanwhile.\n\nThe plugin works in Work mode only: it hands each turn’s prompt and last reply to BrimDeck on this PC. If Doubao and Doubao Work use the same account, one install covers both.");
        bool yes = Confirm(Loc.T("开启豆包", "Turn on Doubao"), message, Loc.T("自动安装", "Install automatically"), danger: false,
            cancelText: all ? Loc.T("暂不开启", "Not now") : null);
        if (!yes) { if (_page == AgentsSettingsPage) RefreshAgentRows([DesktopAgents.Doubao]); return; }
        if (DesktopAgents.Find(DesktopAgents.Doubao) is { } doubao) TurnDesktopOn([doubao]);
        InstallDoubao();
    }

    // A tool turned on has a session to report again before it counts as connected, as one whose hooks were installed.
    private void TurnDesktopOn(IReadOnlyList<DesktopAgent> tools) => Change(s =>
    {
        foreach (var tool in tools)
        {
            if (!s.AgentDesktopOn.Contains(tool.Id)) s.AgentDesktopOn.Add(tool.Id);
            s.AgentHarnessesSeen.Remove(tool.Id);
        }
    }, DeckRefresh.Notices);

    private string DoubaoZip => Path.Combine(_app.Store.DirectoryPath, "plugins", DoubaoPlugin.FileName);

    // The plugin file in BrimDeck's data folder, written again each time, as it is BrimDeck's own.
    private static void WriteDoubaoZip(string zip)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        var bytes = DoubaoPlugin.Package();
        if (!File.Exists(zip) || !File.ReadAllBytes(zip).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(zip, bytes);
    }

    // The client to work in: one that runs, else Doubao, else Doubao Work.
    private static DoubaoPlugin? DoubaoClient()
    {
        var clients = DoubaoPlugin.Clients(DesktopDataDirectories.Paths()).ToList();
        foreach (var client in clients)
        {
            var running = Process.GetProcessesByName(client.Program);
            bool any = running.Length > 0;
            foreach (var process in running) process.Dispose();
            if (any) return client;
        }
        return clients.FirstOrDefault(client => client.Id == DesktopAgents.Doubao) ?? clients.FirstOrDefault();
    }

    private void AskUpdateDoubao()
    {
        if (!S.AgentDesktopOn.Contains(DesktopAgents.Doubao) || _doubaoState != HookState.Outdated) return;
        if (Confirm(Loc.T("更新豆包插件", "Update Doubao plugin"),
            Loc.T("BrimDeck 将打开豆包，上传并替换“BrimDeck 会话状态”插件。替换无法撤销，并会同步到同一账号的其他设备。请确认已登录正确的账号，上传期间请勿操作豆包窗口。",
                "BrimDeck will open Doubao and replace the BrimDeck session status plugin. This cannot be undone and syncs to other devices on this account. Check the account and leave the Doubao window alone during upload."),
            Loc.T("更新插件", "Update plugin"), danger: false)) InstallDoubao(update: true);
    }

    private void InstallDoubao() => InstallDoubao(update: false);

    private async void InstallDoubao(bool update)
    {
        if (s_doubaoInstall is DoubaoInstall.Installing or DoubaoInstall.Updating) return;
        s_doubaoInstall = update ? DoubaoInstall.Updating : DoubaoInstall.Installing;
        _agentFlyout = null;
        if (_page == AgentsSettingsPage) RefreshAgentRows([DesktopAgents.Doubao]);
        string zip = DoubaoZip;
        DoubaoInstaller.Result result;
        try
        {
            result = await Task.Run(() =>
            {
                WriteDoubaoZip(zip);
                return DoubaoClient() is { } client ? DoubaoInstaller.Run(client, zip, manage: false, update: update) : DoubaoInstaller.Result.Manual;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { result = DoubaoInstaller.Result.Manual; }
        _doubaoState = DoubaoPluginState();
        s_doubaoInstall = result switch
        {
            DoubaoInstaller.Result.Installed => DoubaoInstall.None,
            DoubaoInstaller.Result.Unconfirmed => DoubaoInstall.Unconfirmed,
            _ => DoubaoInstall.Failed
        };
        // What is left opens at once: the one step in Doubao, or how to upload by hand.
        _agentFlyout = DesktopAgents.Doubao;
        if (_page == AgentsSettingsPage && _shownPopups.Count == 0) RefreshAgentRows([DesktopAgents.Doubao]);
    }

    private void ShowDoubaoZip()
    {
        try { WriteDoubaoZip(DoubaoZip); OpenFolder(Path.GetDirectoryName(DoubaoZip)!, DoubaoZip); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // Opens Doubao on its plugins, at "管理" (Manage), where the user removes the plugin; nothing is removed here.
    private void OpenDoubaoPlugins()
    {
        string zip = DoubaoZip;
        _ = Task.Run(() => { if (DoubaoClient() is { } client) DoubaoInstaller.Run(client, zip, manage: true); });
    }

    private void AddBrimToPath()
    {
        BrimCommand.AddForUser();
        _agentFlyout = DesktopAgents.Doubao;
        RefreshAgentRows([DesktopAgents.Doubao]);
    }
}
