using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using BrimDeck.Core.Agents;

namespace BrimDeck.Native;

// Invoked only by an explicit settings action. Stay within the selected client's own chat
// document and its new file dialog. Never use the clipboard, global keys or screen coordinates.
internal static class DoubaoInstaller
{
    internal enum Result { Manage, Installed, Unconfirmed, Manual }

    private static AutomationElement? Find(AutomationElement root, ControlType type, string? name = null, string? id = null)
    {
        var conditions = new List<Condition> { new PropertyCondition(AutomationElement.ControlTypeProperty, type) };
        if (name != null) conditions.Add(new PropertyCondition(AutomationElement.NameProperty, name));
        if (id != null) conditions.Add(new PropertyCondition(AutomationElement.AutomationIdProperty, id));
        return root.FindFirst(TreeScope.Descendants, conditions.Count == 1 ? conditions[0] : new AndCondition(conditions.ToArray()));
    }

    private static AutomationElement? Wait(Func<AutomationElement?> get, int ms = 3300)
    {
        var timer = Stopwatch.StartNew();
        do
        {
            if (get() is { } found) return found;
            Thread.Sleep(140);
        } while (timer.ElapsedMilliseconds < ms);
        return null;
    }

    private static bool Click(AutomationElement? element)
    {
        if (element == null || !element.Current.IsEnabled || element.Current.IsOffscreen) return false;
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var action)) ((InvokePattern)action).Invoke();
        else if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)) ((ExpandCollapsePattern)expand).Expand();
        else return false;
        return true;
    }

    private static AutomationElement? Chat(DoubaoPlugin client)
    {
        // Chromium also creates invisible utility windows, one of which .NET may return
        // as MainWindowHandle. Identify the native chat document of the actual app instead.
        var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
            new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1"));
        foreach (AutomationElement window in windows)
        {
            try
            {
                using var process = Process.GetProcessById(window.Current.ProcessId);
                if (!string.Equals(process.ProcessName, client.Program, StringComparison.OrdinalIgnoreCase)
                    || IsIconic(window.Current.NativeWindowHandle)) continue;
                var doc = Find(window, ControlType.Document);
                if (doc?.TryGetCurrentPattern(ValuePattern.Pattern, out var value) == true &&
                    ((ValuePattern)value).Current.Value.StartsWith($"chrome://{client.Id}-chat/chat", StringComparison.Ordinal)) return doc;
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or ArgumentException or InvalidOperationException) { }
        }
        return null;
    }

    private static AutomationElement? Picker(string executable)
    {
        // The native picker is owned by the chat window, often in a separate broker
        // process. UI Automation nests it under the owner instead of the desktop.
        for (nint handle = FindWindowEx(0, 0, "#32770", null); handle != 0; handle = FindWindowEx(0, handle, "#32770", null))
        {
            if (!IsWindowVisible(handle)) continue;
            GetWindowThreadProcessId(handle, out int pid);
            using var owner = Process.GetProcessById(pid);
            if (!string.Equals(owner.ProcessName, Path.GetFileNameWithoutExtension(executable), StringComparison.OrdinalIgnoreCase)
                || !string.Equals(owner.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase)) continue;
            var window = AutomationElement.FromHandle(handle);
            if (window.Current.Name is "打开" or "Open" or "開啟") return window;
        }
        return null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindowEx(nint parent, nint after, string kind, string? name);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int pid);
    [DllImport("user32.dll")] private static extern nint GetDlgItem(nint dialog, int id);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);

    // On Windows 11 the native Open split button can be exposed to .NET UI Automation as a Pane
    // without Invoke. Only the file dialog's own IDOK button may receive BM_CLICK.
    private static bool OpenFile(AutomationElement picker, ValuePattern field, string zip)
    {
        var dialog = picker.Current.NativeWindowHandle;
        var open = Wait(() =>
        {
            var handle = GetDlgItem(dialog, 1);
            if (handle == 0) return null;
            var button = AutomationElement.FromHandle(handle);
            return button.Current.ClassName == "Button" && button.Current.IsEnabled && !button.Current.IsOffscreen ? button : null;
        });
        if (open == null || field.Current.Value != zip || new FileInfo(zip).Length > 65536 ||
            !File.ReadAllBytes(zip).AsSpan().SequenceEqual(DoubaoPlugin.Package())) return false;
        var target = open.Current.NativeWindowHandle;
        return target != 0 && target == GetDlgItem(dialog, 1) && (Click(open) || PostMessage(target, 0x00F5, 0, 0));
    }

    // The duplicate dialog belongs to the chat document. Never accept a different upload or a
    // generic confirmation, even when another tab is opened while the file is being checked.
    private const string SamePlugin = "已存在同名插件“brimdeck-status”";
    private static bool ReplacePlugin(AutomationElement doc)
    {
        var dialog = Wait(() =>
        {
            var title = Find(doc, ControlType.Text, SamePlugin);
            return title is { Current.IsOffscreen: false } ? TreeWalker.ControlViewWalker.GetParent(title) : null;
        }, 10000);
        return dialog?.Current.ControlType == ControlType.Window &&
            Find(dialog, ControlType.Text, "继续上传将替换现有插件，且无法撤销。") != null &&
            Click(Find(dialog, ControlType.Button, "上传并替换"));
    }

    internal static Result Run(DoubaoPlugin client, string zip, bool manage, bool update = false)
    {
        try
        {
            var doc = Chat(client);
            if (doc == null)
            {
                Process.Start(new ProcessStartInfo(@"shell:AppsFolder\" + AgentApps.Ids(client.Id)[0]) { UseShellExecute = true });
                doc = Wait(() => Chat(client), 12000);
            }
            if (doc == null) return Result.Manual;
            // Started from the user's shortcut, the client may run with its own data folder: its plugins are found there.
            client = client.Again(DesktopDataDirectories.Paths());
            using var process = Process.GetProcessById(doc.Current.ProcessId);
            string? executable = process.MainModule?.FileName;
            if (executable == null || Picker(executable) != null) return Result.Manual;
            AutomationElement? Page() => Chat(client);
            if (Find(doc, ControlType.Edit, "搜索插件") == null && Find(doc, ControlType.Text, "BrimDeck 会话状态") == null)
            {
                var navigation = Find(doc, ControlType.Hyperlink, "插件 · 技能 Ctrl Shift S") ??
                    Find(doc, ControlType.Button, "插件 · 技能 Ctrl Shift S");
                if (!Click(navigation)) return Result.Manual;
            }
            AutomationElement? Control(ControlType type, string title) =>
                Wait(() => Page() is { } chat ? Find(chat, type, title) : null);
            // The caller checks the shared account. Recheck the selected client's own copy before replacing anything.
            if (manage)
            {
                if (Page() is { } page && Find(page, ControlType.Text, "BrimDeck 会话状态") != null) return Result.Manage;
                return Click(Control(ControlType.Button, "管理")) ? Result.Manage : Result.Manual;
            }
            if (update && (client.State() != HookState.Outdated || Find(doc, ControlType.Text, SamePlugin) != null)) return Result.Unconfirmed;
            if (Control(ControlType.Edit, "搜索插件") == null || !Click(Control(ControlType.Button, "添加")) ||
                !Click(Control(ControlType.MenuItem, "上传插件")) || Control(ControlType.Text, "支持上传单个 ZIP 插件包") == null ||
                !Click(Control(ControlType.Button, "选择文件"))) return Result.Manual;
            var picker = Wait(() => Picker(executable), 6500);
            if (picker == null || Wait(() => Find(picker, ControlType.Edit, id: "1148")) is not { } name ||
                !name.TryGetCurrentPattern(ValuePattern.Pattern, out var value)) return Result.Manual;
            var field = (ValuePattern)value;
            if (!string.IsNullOrEmpty(field.Current.Value)) return Result.Manual;
            var before = client.PluginsChanged();
            field.SetValue(zip);
            if (!OpenFile(picker, field, zip)) return Result.Manual;
            if (update && !ReplacePlugin(doc)) return Result.Unconfirmed;
            for (int i = 0; i < 25; i++)
            {
                Thread.Sleep(400);
                // An update can replace files in the same folder. Check the actual package before reporting success.
                if ((update || client.PluginsChanged() > before) && client.State() == HookState.Installed) return Result.Installed;
            }
            return Result.Unconfirmed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or COMException or
            System.ComponentModel.Win32Exception or ArgumentException or UnauthorizedAccessException or IOException or TimeoutException)
        { return Result.Manual; }
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
}
