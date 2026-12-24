using System.Runtime.InteropServices;
using BrimDeck.Native;

// The Windows side of bringing WeChat forward: the registry reader on schemes that cannot be registered, and the launcher's own
// allow-list. Nothing is launched: the launcher is only given addresses it must refuse, never weixin://.
internal static class NoticeChatRestoreWindowsTests
{
    public static void Run(Action<string, bool> check)
    {
        var registry = new ProtocolRegistry();
        string unknown = "brimdeck-" + Guid.NewGuid().ToString("N");
        bool ok;
        try { ok = !registry.IsRegistered(unknown) && !registry.IsRegistered("") && !registry.IsRegistered(@"x\y") && !registry.IsRegistered("a b"); }
        catch (Exception ex) { Console.WriteLine(ex); ok = false; }
        check("chat restore: a scheme nobody registered reads as not registered, without throwing", ok);
        var launcher = new ProtocolLauncher();
        check("chat restore: the launcher refuses every address but the constant", !launcher.Launch("") && !launcher.Launch("weixin://x") && !launcher.Launch("WEIXIN://")
            && !launcher.Launch(@"C:\Windows\System32\cmd.exe") && !launcher.Launch("ms-settings:"));
        TrayClick(check);
    }

    // The click handed to one WeChat's tray icon window, on hidden windows of this process: one of the kind WeChat makes and one that is not.
    private static void TrayClick(Action<string, bool> check)
    {
        check("wechat tray: a process without such a window is told nothing", !WeChatTray.Click(Environment.ProcessId));
        List<(nint Window, nint W, nint L)> got = [];
        WindowProc proc = (window, message, w, l) => { if (message == WeChatTray.IconMessage) got.Add((window, w, l)); return DefWindowProc(window, message, w, l); };
        nint other = Create("BrimDeckTestTray", proc), tray = Create("Qt0" + WeChatTray.WindowClass, proc);
        try
        {
            bool told = WeChatTray.Click(Environment.ProcessId);
            while (PeekMessage(out var message, 0, WeChatTray.IconMessage, WeChatTray.IconMessage, 1)) DispatchMessage(ref message);
            check("wechat tray: the click goes to the process's tray icon window alone, once", tray != 0 && other != 0 && told && got is [var one] && one == (tray, 0, WeChatTray.IconSelected));
        }
        finally { DestroyWindow(tray); DestroyWindow(other); GC.KeepAlive(proc); }
    }

    private static nint Create(string name, WindowProc proc)
    {
        var kind = new WindowClass { Proc = Marshal.GetFunctionPointerForDelegate(proc), Name = name };
        return RegisterClass(ref kind) == 0 ? 0 : CreateWindowEx(0, name, "", 0, 0, 0, 0, 0, 0, 0, 0, 0);
    }

    private delegate nint WindowProc(nint window, uint message, nint w, nint l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass { public uint Style; public nint Proc; public int ClassExtra, WindowExtra; public nint Instance, Icon, Cursor, Background; public string? Menu; public string Name; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Message { public nint Window; public uint Id; public nint W, L; public uint Time; public int X, Y; }
    [DllImport("user32.dll", EntryPoint = "RegisterClassW", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WindowClass kind);
    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)] private static extern nint CreateWindowEx(int ex, string kind, string title, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern nint DefWindowProc(nint window, uint message, nint w, nint l);
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")] private static extern bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern nint DispatchMessage(ref Message message);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);
}
