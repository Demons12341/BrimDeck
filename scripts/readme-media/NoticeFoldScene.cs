using System.Windows;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices list unfolded and folded into its strip of icons (DeckSettings.NoticeListCollapsed), each with the focus's glow as
// it is drawn now and as it was drawn before it was held to the unfolded column's width (glow-stretched), in the dark, light and
// pixel themes; for checking.
internal sealed partial class Renderer
{
    private async Task NoticeFoldScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var centerType = Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!;
        var center = Activator.CreateInstance(centerType, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)centerType.GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Add(string id, string name, string title, string body, double minutesAgo)
            => hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(id), AppName = name, AppId = id, InstanceKey = "w:" + ++serial, Title = title, Body = body,
                Category = NoticeCategory.Message, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
            }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
        for (int i = 0; i < 8; i++)
            Add("App" + i, "App " + i, "标题 " + i + " 数据工程平台变更通知群", "朱睿: [图文] 第 " + i + " 条消息", 5 + i * 7);
        Add("DingTalk", "钉钉", "王芳", "方案我看过了，没有问题", 1);
        SelectPage(DeckPage.Notices);
        _settings.NoticesWidth = 760; _settings.NoticesHeight = 350;
        var look = Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!;
        string wasTheme = _settings.PanelTheme;
        foreach (string theme in new[] { PanelThemes.Dark, PanelThemes.Light, PanelThemes.PixelBlocks })
        foreach (bool folded in new[] { false, true })
        {
            _settings.PanelTheme = theme; look.Invoke(null, [_settings, false, false]);
            _settings.NoticeListCollapsed = folded;
            Refresh();
            _deck.SetExpanded(true, true);
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            string name = (folded ? "notice-fold-folded" : "notice-fold-unfolded") + "-" + theme;
            await Save(name, 2);
            if (theme != PanelThemes.Dark) continue;
            // The glow as it was: stretched across the whole column.
            var glowField = Program.Field(_deck, "_focusGlow");
            if (glowField is null) continue;
            var glow = (Border)glowField.GetType().GetField("Item1")!.GetValue(glowField)!;
            glow.Width = double.NaN; glow.HorizontalAlignment = HorizontalAlignment.Stretch;
            await Settle();
            await Save(name + "-glow-stretched", 2);
        }
        _settings.NoticeListCollapsed = false;
        _settings.PanelTheme = wasTheme; look.Invoke(null, [_settings, false, false]); Refresh();
    }
}
