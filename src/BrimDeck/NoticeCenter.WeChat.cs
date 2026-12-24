using BrimDeck.Core;
using BrimDeck.Core.Notices;
using BrimDeck.Native;

namespace BrimDeck;

// WeChat in the notices. Without the row's "读取消息内容" only the flash of its taskbar button is told ("有新消息", ChatFlash).
// With it the chat list is read (WeChatSource): each message is a notice under its chat's name, a click opens that chat, and
// the notices page can answer it, and a ringing call shows from the window WeChat draws for it (CallWindowWatch) until it is
// answered, declined or given up. Either way a click brings WeChat's window forward: through WeChat's own address
// (ChatRestore), or with several WeChats running, that of the one the notice came from (WeChatTray).
internal sealed partial class NoticeCenter
{
    private WeChatSource? _wechat;
    private CallWindowWatch? _wechatCalls;
    // Whether its calls show ("提示来电"); off, the windows are still watched (OnFlash) but nothing is shown.
    private bool _wechatCallsShown = true;

    // What the reading of WeChat's chat list is doing, for the settings page and the notices page; Off while it is not chosen.
    public WeChatState WeChatState => _wechat?.State ?? WeChatState.Off;
    public WeChatGateResult WeChatRefusal => _wechat?.Gate ?? WeChatGateResult.Open;

    private void ApplyWeChat(bool read, bool calls = true)
    {
        _wechatCallsShown = calls;
        string folder = _app.Store.DirectoryPath;
        if (read)
        {
            _wechat ??= new WeChatSource(_dispatcher, folder, input => { if (_enabled && !_disposed) Receive(WithIcon(input)); },
                key => { if (!_disposed) Hub.SourceRemoved(key); }, () => { if (!_disposed) Changed?.Invoke(); });
            _wechatCalls ??= new CallWindowWatch(CallWindowWatch.WeChat, input => { if (_enabled && !_disposed && _wechatCallsShown) Receive(WithIcon(input)); },
                key => { if (!_disposed) Hub.SourceRemoved(key); });
            return;
        }
        _wechatCalls?.Dispose(); _wechatCalls = null;
        if (_wechat is { } source) { _wechat = null; source.Dispose(); Changed?.Invoke(); }
        // A BrimDeck that ended without putting WeChat's byte back left a record of it; it is put back now.
        else if (!_wechatChecked) _ = Task.Run(() => { try { WeChatGate.Restore(folder); } catch (Exception ex) { Log(ex); } });
        _wechatChecked = true;
    }
    private bool _wechatChecked;

    // A flash of a chat's taskbar button; pid: the process of the window that flashed. While WeChat's list is read the reading
    // says what arrived, and a ringing call has its own notice; otherwise the plain notice.
    private void OnFlash(NoticeInput input, int pid)
    {
        if (!_enabled || _disposed) return;
        if (input.AppKey is WeChatRows.AppKey or WeComApp.AppKey) KeepFlashProcess(input.InstanceKey, pid);
        if (input.AppKey == WeChatRows.AppKey && (_wechatCalls is { Ringing: true } || _wechat is { } source && source.Flashed(input, pid))) return;
        if (input.AppKey == DingTalkStore.AppKey && DingTalkCovers()) return;
        if (input.AppKey == FeishuBanners.AppKey && (_feishuCalls is { Ringing: true } || _feishu is { } feishu && feishu.Flashed(input))) return;
        Receive(WithIcon(input));
    }

    // A watched chat names no icon itself; NoticeIcons resolves its installed program icon off-thread ("chat:<appKey>"), falling back to AppBrandIcons.
    private static NoticeInput WithIcon(NoticeInput input)
        => input.IconRef is null && (input.AppKey.StartsWith("flash:", StringComparison.Ordinal) ? "chat:" + input.AppKey : AppBrandIcons.Ref(input.AppKey)) is { } icon
            ? input with { IconRef = icon } : input;

    // Brings WeChat's window forward and, for a notice that names a chat, opens that chat in the WeChat it came from.
    private async Task<bool> OpenWeChatAsync(Notice notice)
    {
        // Read before the wait: a message read meanwhile, of another WeChat perhaps, may take the place of a plain notice.
        string? chat = WeChatRows.ChatOf(notice);
        int account = WeChatRows.AccountOf(notice);
        if (!await RaiseWeChatAsync(notice)) return false;
        if (chat is not null && _wechat is { } source) await source.OpenAsync(account, chat);
        return true;
    }

    // The process of the WeChat (or WeCom) whose taskbar button flashed for each plain "有新消息" notice, by its instance key, while BrimDeck
    // runs (a notice kept from an earlier run is opened through WeChat's own address). The oldest are let go past FlashKept.
    private readonly Dictionary<string, int> _flashProcesses = new(StringComparer.Ordinal);
    private readonly Queue<string> _flashOrder = new();
    private const int FlashKept = 200;

    private void KeepFlashProcess(string instanceKey, int pid)
    {
        if (pid == 0) return;
        if (!_flashProcesses.ContainsKey(instanceKey)) _flashOrder.Enqueue(instanceKey);
        _flashProcesses[instanceKey] = pid;
        while (_flashOrder.Count > FlashKept) _flashProcesses.Remove(_flashOrder.Dequeue());
    }

    // The main window of the WeChat a notice came from (a message read from its list, or a flash of its taskbar button), on the
    // desktop or closed to the tray, when more than one WeChat runs; else none.
    private WeChatReader.Window OwnWeChatWindow(Notice notice)
    {
        int pid = WeChatRows.AccountOf(notice) is > 0 and var account ? account : _flashProcesses.GetValueOrDefault(notice.InstanceKey);
        if (pid == 0) return default;
        var mains = WeChatReader.FindMains();
        return mains.Count > 1 ? mains.FirstOrDefault(window => window.Pid == pid) : default;
    }

    // Brings forward the WeChat a notice came from. With one WeChat running, through WeChat's own address (ChatRestore); with
    // several, that address reaches only one of them, so the notice's own window is brought forward (WeChatTray), and when that
    // fails no other account is opened in its place. Called within the click (before any await), which lets BrimDeck set the
    // foreground.
    private async Task<bool> RaiseWeChatAsync(Notice notice)
    {
        if (OwnWeChatWindow(notice) is { Handle: not 0 } own)
        {
            try { return await WeChatTray.RaiseAsync(own); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Log(ex); return false; }
        }
        return ChatRestore.TryRestore(notice, true, new ProtocolRegistry(), new ProtocolLauncher());
    }

    // Whether the notices page offers to answer the notice: it names a chat and the list of the WeChat it came from is read now.
    public bool CanReply(Notice notice) => WeChatRows.ChatOf(notice) is not null && _wechat is { } source && source.Reads(WeChatRows.AccountOf(notice));

    // Sends the words to a chat in the WeChat the notice came from, with its window left in the background, minimized or not.
    // Only when the chat cannot be opened there is that WeChat brought forward and the reply tried once more (nothing was sent
    // by then). The chat's notices from that WeChat are done with once it is sent.
    public async Task<WeChatSend> ReplyAsync(Notice notice, string text)
    {
        if (_wechat is not { } source || WeChatRows.ChatOf(notice) is not { } chat) return WeChatSend.NoWeChat;
        int account = WeChatRows.AccountOf(notice);
        var result = await source.SendAsync(account, chat, text);
        if (result is WeChatSend.NotOpened or WeChatSend.Minimized && !_disposed && _wechat == source && await RaiseWeChatAsync(notice))
            result = await source.SendAsync(account, chat, text, raised: true);
        if (result == WeChatSend.Sent && !_disposed)
            foreach (var same in Hub.Notices.Where(n => WeChatRows.ChatOf(n) == chat && WeChatRows.AccountOf(n) == account && n.SourcePresent).ToList()) { Withdraw(same.Id); Hub.SourceRemoved(same.InstanceKey); }
        return result;
    }

    public static string SendFailure(WeChatSend result) => result switch
    {
        WeChatSend.NoWeChat => Loc.T("微信未运行或读不到窗口", "WeChat is not running, or its window cannot be read"),
        WeChatSend.NoList => Loc.T("微信没有停在聊天页", "WeChat is not showing its chats"),
        WeChatSend.NoChat => Loc.T("微信聊天列表里看不到这个会话", "This chat is not in view in WeChat's chat list"),
        WeChatSend.SameName => Loc.T("微信里有同名的会话，无法分辨", "WeChat has more than one chat of this name"),
        WeChatSend.NotOpened => Loc.T("未能在微信中打开这个会话", "Could not open this chat in WeChat"),
        WeChatSend.Minimized => Loc.T("微信窗口已最小化，未能将它带到前台", "WeChat's window is minimized and could not be brought forward"),
        WeChatSend.Draft => Loc.T("微信输入框里有未发送的内容", "WeChat's input box holds unsent text"),
        _ => Loc.T("未能发送，请在微信中回复", "Could not send; reply in WeChat")
    };
}
