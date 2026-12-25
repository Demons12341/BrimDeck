using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using BrimDeck.Core.Notices;

namespace BrimDeck.Native;

// NoList: WeChat shows another page than its chats. NoChat: no row in view has the chat's name. SameName: two rows have it.
// Minimized: the window is minimized and could not be put back unseen (QuietWindow), so nothing in it can be clicked.
internal enum WeChatSend { Sent, NoWeChat, NoList, NoChat, SameName, NotOpened, Minimized, Draft, NotTyped, NotSent }

// Reads desktop WeChat's main window through UI Automation, once Qt's accessibility is on in it (WeChatGate): the rows of the
// chat list, and for a reply the open chat's input box and its send button. Nothing is read from WeChat's files or memory, the
// pointer is not moved (a chat is opened by a click posted to the window) and no key of the keyboard is pressed; WeChat's window may be minimized, but not closed to the tray (it then has no
// controls to read). Element ids and class names are those of WeChat 4.2.0.13. Every call goes to WeChat's process and may
// take a while or fail when its window changes, so they are made on a worker thread, one at a time (WeChatSource).
internal sealed partial class WeChatReader
{
    public readonly record struct Window(nint Handle, int Pid, bool Visible);

    private static readonly string[] Titles = ["微信", "Weixin", "WeChat"];
    private static readonly TimeSpan ShowWait = TimeSpan.FromSeconds(2), ChatWait = TimeSpan.FromSeconds(1.5), TypeWait = TimeSpan.FromSeconds(1), SendWait = TimeSpan.FromSeconds(3);
    // The input box is named after the open chat; some builds add the placeholder of its voice button to the name.
    [GeneratedRegex(@"^\s*(?:(?:长按|按住)鼠标\s*)?语音输入(?:文字)?\s*$")] private static partial Regex NameTail();
    // A click posted to a window in the background now and then opens nothing (one of two did not, 2026-11-25). The tries are
    // ChatWait apart, longer than any double click, which would open the chat in a window of its own.
    private const int OpenTries = 2;
    private AutomationElement? _list;
    private nint _listWindow;

    // Ends every wait, so that a reply under way is given up when the reading stops.
    public CancellationToken Stop { get; init; }

    public bool HasCachedList(nint window) => _list is not null && _listWindow == window;

    // Cheaply re-validates a previously found main window without OS process enumeration or EnumWindows.
    public static Window? Validate(Window cached)
    {
        if (cached.Handle == 0 || !IsWindow(cached.Handle)) return null;
        if (GetWindowThreadProcessId(cached.Handle, out uint pid) == 0 || (int)pid != cached.Pid || GetWindow(cached.Handle, 4) != 0) return null;
        return new Window(cached.Handle, cached.Pid, IsWindowVisible(cached.Handle));
    }

    // The main windows of the WeChats that run, one for each process (several may run at once, each signed in to its own
    // account), in the order Windows lists them. A main window is a top-level Qt window of Weixin.exe or WeChat.exe with WeChat's
    // title, as large as the main window is (the sign-in window and WeChat's helper windows carry the same title); of one
    // process, a visible one before a hidden one. The title is read from what Windows keeps (InternalGetWindowText), which does
    // not wait for a WeChat that hangs.
    public static IReadOnlyList<Window> FindMains()
    {
        var pids = new HashSet<int>();
        foreach (string name in new[] { "Weixin", "WeChat" })
            foreach (var process in Process.GetProcessesByName(name)) { pids.Add(process.Id); process.Dispose(); }
        if (pids.Count == 0) return [];
        var found = new List<Window>();
        var text = new StringBuilder(64);
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint pid);
            if (!pids.Contains((int)pid) || GetWindow(window, 4) != 0) return true;
            text.Clear(); GetClassName(window, text, text.Capacity);
            string kind = text.ToString();
            if (!kind.StartsWith("Qt", StringComparison.Ordinal) || kind.Contains("Tray", StringComparison.Ordinal)) return true;
            text.Clear(); InternalGetWindowText(window, text, text.Capacity);
            if (!Titles.Contains(text.ToString())) return true;
            var placement = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(window, ref placement) || placement.Normal.Right - placement.Normal.Left < 400 || placement.Normal.Bottom - placement.Normal.Top < 300) return true;
            bool visible = IsWindowVisible(window);
            int same = found.FindIndex(other => other.Pid == (int)pid);
            if (same < 0) found.Add(new Window(window, (int)pid, visible));
            else if (visible && !found[same].Visible) found[same] = new Window(window, (int)pid, visible);
            return true;
        }, 0);
        return found;
    }

    public static bool InFront(int pid)
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out uint front);
        return front == (uint)pid;
    }

    // Whether WeChat hands out its own controls for the window (their class names start with "mmui::") rather than Qt's bare shell.
    public static bool TreeOpen(nint window)
    {
        try { return AutomationElement.FromHandle(window).Current.ClassName.StartsWith("mmui::", StringComparison.Ordinal); }
        catch (Exception ex) when (Gone(ex)) { return false; }
    }

    // The rows of the chat list that are in view (WeChat makes rows only for those); null when the list is not there (another
    // page of WeChat is open, the window is in the tray).
    public IReadOnlyList<WeChatRow>? Rows(nint window)
    {
        try
        {
            if (List(window) is not { } list) return null;
            var request = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.None };
            request.Add(AutomationElement.NameProperty); request.Add(AutomationElement.AutomationIdProperty); request.Add(SelectionItemPattern.IsSelectedProperty);
            AutomationElementCollection found;
            using (request.Activate()) found = list.FindAll(TreeScope.Children, Condition.TrueCondition);
            var rows = new List<WeChatRow>(found.Count);
            foreach (AutomationElement element in found)
                if (WeChatRows.Parse(element.Cached.AutomationId, element.Cached.Name, element.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is true) is { } row) rows.Add(row);
            return rows;
        }
        catch (Exception ex) when (Gone(ex)) { _list = null; return null; }
    }

    private AutomationElement? List(nint window)
    {
        if (_list is not null && _listWindow == window) return _list;
        _listWindow = window;
        return _list = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, WeChatRows.ListId));
    }

    public static bool Shown(nint window) => IsWindowVisible(window) && !IsIconic(window);

    // Opens a chat as a click on its row does; null once the input box is that chat's, else why not. WeChat 4.2.0.13 opens a
    // chat only on a click: the row's SelectionItem and Invoke do nothing (tried 2026-11-25).
    public WeChatSend? Open(nint window, string chat)
    {
        try
        {
            if (List(window) is not { } list) return WeChatSend.NoList;
            var rows = list.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, WeChatRows.IdPrefix + chat));
            // Rows are made only for the chats in view; two chats of one name share the id, and which is meant cannot be told.
            if (rows.Count != 1) return rows.Count == 0 ? WeChatSend.NoChat : WeChatSend.SameName;
            var row = rows[0];
            if (IsOpen(window, row, chat)) return null;
            for (int attempt = 0; attempt < OpenTries && !Stop.IsCancellationRequested; attempt++)
                if (Click(window, row, list) && Until(ChatWait, () => IsOpen(window, row, chat))) return null;
            return WeChatSend.NotOpened;
        }
        catch (Exception ex) when (Gone(ex)) { _list = null; return WeChatSend.NotOpened; }
    }

    // A left click posted to WeChat's window at the middle of the element's part in view (of the list, for a row). The pointer
    // is not moved and the window is not brought forward; a minimized window has nothing to click.
    private static bool Click(nint window, AutomationElement element, AutomationElement? within = null)
    {
        if (IsIconic(window)) return false;
        var area = element.Current.BoundingRectangle;
        if (within is not null) area.Intersect(within.Current.BoundingRectangle);
        if (area.IsEmpty || area.Height < 8 || area.Width < 8) return false;
        var point = new POINT { X = (int)(area.X + area.Width / 2), Y = (int)(area.Y + area.Height / 2) };
        if (!ScreenToClient(window, ref point)) return false;
        nint at = (point.Y << 16) | (point.X & 0xFFFF);
        return PostMessage(window, WM_MOUSEMOVE, 0, at) && PostMessage(window, WM_LBUTTONDOWN, MK_LBUTTON, at) && PostMessage(window, WM_LBUTTONUP, 0, at);
    }

    // Sends a text to a chat in the list: opens the chat, puts the text into the input box, checks that it is there and that the
    // box is still that chat's, and clicks WeChat's send button (its Invoke does nothing either). A box that already holds words
    // the user typed is left alone. The window is not brought to the front: a minimized one, where a posted click does nothing, is
    // put back unseen for as long as this takes and minimized again (QuietWindow).
    public WeChatSend Send(nint window, string chat, string text)
    {
        if (!IsIconic(window)) return SendShown(window, chat, text);
        using var quiet = QuietWindow.Show(window, ShowWait);
        return quiet is not null && Until(ShowWait, () => LaidOut(window)) ? SendShown(window, chat, text) : WeChatSend.Minimized;
    }

    // Whether the chat list has its place in the window again after the window was minimized.
    private bool LaidOut(nint window)
    {
        try
        {
            if (List(window) is not { } list) return false;
            var area = list.Current.BoundingRectangle;
            return !area.IsEmpty && area.Height >= 8 && AutomationElement.FromHandle(window).Current.BoundingRectangle.Contains(area);
        }
        catch (Exception ex) when (Gone(ex)) { _list = null; return false; }
    }

    private WeChatSend SendShown(nint window, string chat, string text)
    {
        try
        {
            if (Open(window, chat) is { } failed) return failed;
            if (Input(window) is not { } input || !input.TryGetCurrentPattern(ValuePattern.Pattern, out object pattern) || pattern is not ValuePattern box || box.Current.IsReadOnly) return WeChatSend.NotTyped;
            if (box.Current.Value.Length > 0) return WeChatSend.Draft;
            if (!Type(window, input, box, text) || !Named(input, chat)) { Empty(window, input, box, chat, text); return WeChatSend.NotTyped; }
            if (SendButton(input) is not { } button || !Until(TypeWait, () => button.Current.IsEnabled) || Stop.IsCancellationRequested || !Click(window, button)) { Empty(window, input, box, chat, text); return WeChatSend.NotSent; }
            if (Until(SendWait, () => box.Current.Value.Length == 0)) return WeChatSend.Sent;
            Empty(window, input, box, chat, text);
            return WeChatSend.NotSent;
        }
        catch (Exception ex) when (Gone(ex)) { _list = null; return WeChatSend.NotSent; }
    }

    // Ends the flashing of the window's taskbar button that its refused requests for the front leave behind (ForegroundLock),
    // unless the button may be flashing for a message: a chat has unread ones, or the latest in the open chat is not the reply.
    public void StopFlash(nint window, string text)
    {
        if (Rows(window) is not { Count: > 0 } rows || rows.Any(row => row.Unread > 0 && !row.Muted)) return;
        string line = Line(text).Trim(), start = line[..Math.Min(line.Length, 8)];
        if (rows.FirstOrDefault(row => row.Selected) is not { } open || !open.Summary.StartsWith(start, StringComparison.Ordinal)) return;
        var stop = new FLASHWINFO { Size = Marshal.SizeOf<FLASHWINFO>(), Window = window };
        FlashWindowEx(ref stop);
    }

    private static AutomationElement? Input(nint window)
        => AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, WeChatRows.InputId));

    private static bool IsOpen(nint window, AutomationElement row, string chat)
        => row.GetCurrentPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is true && Input(window) is { } input && Named(input, chat);

    private static bool Named(AutomationElement input, string chat)
    {
        string name = input.Current.Name.Trim();
        return name == chat || name.StartsWith(chat, StringComparison.Ordinal) && NameTail().IsMatch(name[chat.Length..]);
    }

    // The send button: the outlined button of the input area the box is in.
    private static AutomationElement? SendButton(AutomationElement input)
    {
        var area = input;
        for (int level = 0; level < 8 && area is not null && area.Current.ClassName != "mmui::ChatInputView"; level++) area = TreeWalker.RawViewWalker.GetParent(area);
        return area?.FindFirst(TreeScope.Descendants, new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button), new PropertyCondition(AutomationElement.ClassNameProperty, "mmui::XOutlineButton")));
    }

    // Types the words into the input box: a click gives the box WeChat's keyboard, and each character is posted to the window.
    // ValuePattern.SetValue is not used, as WeChat comes to the front on it, also under a ForegroundLock and with UI
    // Automation's AutoSetFocus off (measured on 4.2.1.11, 2026-12-23). When no character arrived it is tried once more.
    private bool Type(nint window, AutomationElement input, ValuePattern box, string text)
    {
        string line = Line(text);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            if (!Click(window, input)) return false;
            foreach (char letter in line) if (!PostMessage(window, WM_CHAR, letter, 1)) return false;
            if (Until(TypeWait, () => box.Current.Value.Trim() == line.Trim())) return true;
            if (box.Current.Value.Length > 0) return false;
        }
        return false;
    }

    private static string Line(string text) => text.ReplaceLineEndings(" ");

    // Takes back what Type put into the box, which was empty before, with one posted Backspace for each character. Only while the
    // box is still that chat's and holds nothing but words of the reply: anything else the user has typed there meanwhile.
    private static void Empty(nint window, AutomationElement input, ValuePattern box, string chat, string text)
    {
        try
        {
            string held = box.Current.Value;
            if (!Named(input, chat) || !Line(text).StartsWith(held, StringComparison.Ordinal)) return;
            for (int left = held.Length; left > 0; left--)
                if (!PostMessage(window, WM_KEYDOWN, VK_BACK, 0x000E0001) || !PostMessage(window, WM_KEYUP, VK_BACK, unchecked((nint)0xC00E0001))) return;
        }
        catch (Exception ex) when (Gone(ex)) { }
    }

    private bool Until(TimeSpan limit, Func<bool> done)
    {
        var wait = Stopwatch.StartNew();
        while (true)
        {
            if (Stop.IsCancellationRequested) return false;
            if (done()) return true;
            if (wait.Elapsed >= limit) return false;
            Thread.Sleep(60);
        }
    }

    // What UI Automation throws when the element, the window or WeChat itself went away or does not answer.
    private static bool Gone(Exception ex) => ex is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or COMException or TimeoutException or ArgumentException or Win32Exception;

    private delegate bool EnumProc(nint window, nint data);
    private const uint WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101, WM_CHAR = 0x0102;
    private const nint MK_LBUTTON = 1, VK_BACK = 8;
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct WINDOWPLACEMENT { public int Length, Flags, Show, MinX, MinY, MaxX, MaxY; public RECT Normal; }
    [StructLayout(LayoutKind.Sequential)] private struct FLASHWINFO { public int Size; public nint Window; public uint Flags, Count, Timeout; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO flash);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint processId);
    [DllImport("user32.dll")] private static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder text, int count);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int InternalGetWindowText(nint window, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(nint window, ref WINDOWPLACEMENT placement);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(nint window, ref POINT point);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
