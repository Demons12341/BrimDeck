namespace BrimDeck.Core.Notices;

// WeCom (企业微信) in the notices, read on WeCom 5.0.16 for Windows, 2026-12-23. It sends no Windows notifications (its program
// does not call Windows' notification interface) and shows no banner for a new message: it flashes its taskbar button and its tray
// icon, and lists the unread chats in a window of its own only while the pointer rests on the tray icon. So only the flash is
// told ("有新消息", ChatFlash). Its message content is not read: its windows give no text to UI Automation or MSAA, signed in or
// not, as WeCom opens them only to the screen readers on a list of its own, and its message database is encrypted. For a message the button
// flashes four times in 3.2 seconds, minimized or in the tray. A call is not told as one, as with WeChat's taskbar flash.
public static class WeComApp
{
    public const string AppKey = "flash:wecom";
    // Its program, by which its open window is found and which starts it again while it is in the tray.
    public const string Program = "WXWork.exe";
}
