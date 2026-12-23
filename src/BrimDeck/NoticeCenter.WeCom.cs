using System.Diagnostics;
using System.IO;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// WeCom in the notices: only the flash of its taskbar button is told (WeComApp).
internal sealed partial class NoticeCenter
{
    // Brings WeCom's open window forward, within the click so that BrimDeck may set the foreground: that of the process whose
    // button flashed (an account of several companies runs one for each), else any. Without one (it is in the tray, or not
    // running) its installed program is started, as its shortcut does.
    private async Task<bool> OpenWeComAsync(Notice notice)
    {
        var windows = new AppWindowSystem();
        var hint = NoticeAppWindows.Hint(WeComApp.Program, null);
        int pid = _flashProcesses.GetValueOrDefault(notice.InstanceKey);
        if (pid != 0 && NoticeAppWindows.TryFocus(hint, windows, Environment.ProcessId, pid)) return true;
        if (windows.RequestedWindow == 0 && NoticeAppWindows.TryFocus(hint, windows, Environment.ProcessId)) return true;
        // The foreground change may complete after the request returns.
        if (windows.RequestedWindow != 0)
        {
            await Task.Delay(180);
            if (windows.IsRequestedWindowActive) return true;
        }
        if (await Task.Run(() => ChatAppIcons.Program(WeComApp.AppKey)) is not { } program) return false;
        string folder = Path.GetDirectoryName(program) ?? "";
        // A BrimDeck run as administrator has the desktop's shell start it, so that it does not get those rights.
        if (HelperRights.Elevated) return ShellLaunch.Start(program, "", folder, shown: true);
        using var started = Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, WorkingDirectory = folder });
        return true;
    }
}
