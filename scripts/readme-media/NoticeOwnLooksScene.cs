using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The "应用" page with applications' "提示样式" open: QQ on the general style, DingTalk reading its messages with its own
// looks and its calls, WeChat with "提示来电" off, an application of its own with the liquid alone, a source that is not
// received, the Clock and a command-line source; wide (two columns), at the default width and at the least, in the light and
// the dark theme. For checking, not for the README; runs only when named (notice-own-looks).
internal sealed partial class Renderer
{
    private async Task NoticeOwnLooksScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        foreach (var listed in DeckSettings.DefaultNoticeApps()) if (_settings.NoticeRule(listed.Key) is null) _settings.NoticeApps.Add(listed);
        _settings.NoticeAppsListed = true;
        Program.SetProperty(app, "Notices", Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!);
        NoticeAppRule Rule(string key, string name)
        {
            if (_settings.NoticeRule(key) is { } known) return known;
            var made = new NoticeAppRule { Key = key, Name = name };
            _settings.NoticeApps.Add(made);
            return made;
        }
        var dingTalk = Rule(DingTalkPopups.AppKey, Loc.T("钉钉", "DingTalk"));
        dingTalk.ReadContent = true;
        dingTalk.Styles = new() { Flash = new() { Color = "#EC7B7B", Liquid = true, Seconds = 3 }, Call = new() { Liquid = true, Color = "#E68AC8" } };
        var wechat = Rule(WeChatRows.AppKey, Loc.T("微信", "WeChat"));
        wechat.ReadContent = true; wechat.Calls = false; wechat.Styles = new() { Flash = new() { Seconds = 5 } };
        Rule("windows:Outlook", "Outlook").Styles = new() { Flash = new() { Liquid = true, Light = false, Seconds = .5 } };
        var off = Rule("windows:Off.App", Loc.T("一个关闭接收的应用", "An app not received"));
        off.Enabled = false; off.Styles = new();
        string clock = NoticeKeys.Windows("Microsoft.WindowsAlarms_8wekyb3d8bbwe!App");
        Rule(clock, Loc.T("时钟", "Clock")).Styles = new() { Stay = new() { Color = NoticeStyle.AppColor } };
        Rule("cli:deploy", "deploy").Styles = new();
        string[] open = ["windows:QQ", DingTalkPopups.AppKey, WeChatRows.AppKey, "windows:Outlook", "windows:Off.App", clock, "cli:deploy"];
        void Open(SettingsWindow window)
        {
            var shown = (HashSet<string>)Program.Field(window, "_noticeAppsOpen")!;
            foreach (var key in open) shown.Add(key);
        }
        string tail = Loc.IsEnglish ? "-en" : "";
        await SettingsPage("own-looks-wide" + tail, 20, height: 4200, prepare: Open, width: 1240, theme: SettingsTheme.Light);
        await SettingsPage("own-looks" + tail, 20, height: 4600, prepare: Open, width: 960, theme: SettingsTheme.Light);
        await SettingsPage("own-looks-narrow" + tail, 20, height: 5000, prepare: Open, width: 840, theme: SettingsTheme.Light);
        await SettingsPage("own-looks-wide-dark" + tail, 20, height: 4200, prepare: Open, width: 1240, theme: SettingsTheme.Dark);
    }
}
