using System.Windows;
using System.Windows.Controls;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

// The notices page's source filter and search, for checking: the header at each width with the filter as words and as icons, the
// search box open, a family chosen, a family with nothing today, what a search finds (in a title, in the body, deep in the body,
// only in the application's name, an earlier notice) and finds nothing, a long query, the English words, and the filter with three
// choices and with none. No notice source is started: a notice center is only made, and the invented notices go straight to it.
internal sealed partial class Renderer
{
    private async Task NoticeFilterScene()
    {
        _settings.Animations = false; _settings.NoticesPage = true;
        var presence = Type.GetType("BrimDeck.AgentHookPresence, BrimDeck")!;
        void Hooks(bool present) => presence.GetField("s_present", Program.Any)!.SetValue(null, present);
        Hooks(false);

        void Fill(bool agents, bool mail)
        {
            var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
            Program.SetProperty(app, "Notices", center);
            var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
            int serial = 0;
            // Yesterday, the given minutes before midnight: kept, as notices of the last day are, and dated as earlier ones.
            double Yesterday(double minutes) => _now.TimeOfDay.TotalMinutes + minutes;
            void Add(NoticeOrigin origin, string key, string appName, string appId, string title, string body, double minutesAgo, string? replace = null, NoticeTiming? timing = null,
                NoticeCategory category = NoticeCategory.Message, string context = "")
                => hub.Receive(new NoticeInput
                {
                    Origin = origin, AppKey = key, AppName = appName, AppId = appId, InstanceKey = key + ":" + ++serial, Title = title, Body = body, ReplaceKey = replace, Timing = timing,
                    Category = category, Context = context, Capabilities = NoticeCapabilities.OpenApp, CreatedAt = _now.AddMinutes(-minutesAgo)
                }, _now.AddMinutes(-minutesAgo).ToUniversalTime());
            void Windows(string id, string name, string title, string body, double minutesAgo) => Add(NoticeOrigin.Windows, NoticeKeys.Windows(id), name, id, title, body, minutesAgo);
            var mailbox = new BrimDeck.Core.Mail.MailAccount { Provider = "qq", Address = "lin@example.com" };
            _settings.MailAccounts = mail ? [mailbox] : [];
            if (mail)
            {
                // Mail of yesterday and before only: "邮箱" has nothing today.
                Add(NoticeOrigin.Internal, mailbox.AppKey, Loc.T("QQ 邮箱", "QQ Mail"), "", Loc.T("字节跳动", "ByteDance"),
                    Loc.T("账号开通通知\n你好，感谢注册我们的服务，请先完成邮箱验证再继续使用。欢迎使用 TRAE，你的账号已经开通，可以开始了", "Your account is ready\nHello, thank you for signing up; please verify your mail address before you go on. Welcome to TRAE, your account is ready to use"),
                    Yesterday(10), timing: new NoticeTiming { Kind = NoticeTimeKind.Mail }, context: mailbox.Address);
                Add(NoticeOrigin.Internal, mailbox.AppKey, Loc.T("QQ 邮箱", "QQ Mail"), "", "GitHub", "[BrimDeck] v1.4.0 " + Loc.T("已发布", "released"), Yesterday(40),
                    timing: new NoticeTiming { Kind = NoticeTimeKind.Mail }, context: mailbox.Address);
            }
            Windows("Forum.App", Loc.T("论坛", "Forum"), Loc.T("Trae 国际版使用体验", "Trying the Trae international edition"), Loc.T("“开发调优”中有新话题", "A new topic in “Tuning”"), Yesterday(20));
            Windows("Microsoft.Office.OUTLOOK.EXE.16", "Outlook", Loc.T("周会改到周四下午三点", "The weekly meeting moves to Thursday"), Loc.T("王敏：会议室改到 5 楼", "Wang: the room is now on the 5th floor"), 50);
            if (agents)
            {
                Add(NoticeOrigin.Cli, "cli:Claude Code", "Claude Code", "", Loc.T("任务完成 · 修复登录页布局", "Done · Fix the sign-in layout"), Loc.T("改了 3 个文件，测试全部通过。", "3 files changed, all tests pass."), 35,
                    "agent-done:claude:s1", category: NoticeCategory.Success, context: "BrimDeck");
                Windows("ByteDance.Trae", "TRAE", Loc.T("任务完成 · 运行命令并提问", "Done · Run a command and ask"), Loc.T("两步都完成了：命令 echo hello D:\\Projects 已运行", "Both steps done: echo hello D:\\Projects ran"), 31);
                Windows("ByteDance.Trae", "TRAE", "Waiting for your response", Loc.T("任务正在等待您的回复，点击返回 Trae 进行下一步操作。", "The task waits for your reply; go back to Trae for the next step."), 30);
            }
            Windows("QQ", "QQ", Loc.T("设计评审群", "Design review"), Loc.T("小林：评审改到下午三点", "Lin: the review moves to three"), 12);
            Windows("QQ", "QQ", Loc.T("产品讨论组", "Product team"), Loc.T("林雨：下午三点的评审改到四点", "Lin Yu: the three o'clock review moves to four"), 2);
        }

        void Set(string field, object? value) => Program.SetField(_deck, field, value);
        void Render() => Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        TextBox? Box() => (TextBox?)Program.GetProperty(_deck, "NoticeSearchBox");
        void Search(string? query)
        {
            if (query is null) { Program.Call(_deck, "ResetNoticeSearch", []); Render(); return; }
            if (!(bool)Program.Field(_deck, "_noticeSearching")!) Program.Call(_deck, "NoticeSearch_Click", [typeof(object), typeof(RoutedEventArgs)], null, null);
            Box()!.Text = query;
            Set("_noticeQuery", query);
            Render();
        }
        async Task Shot(string name, double width = 760, double height = 330)
        {
            _settings.NoticesWidth = width; _settings.NoticesHeight = height; Refresh();
            _deck.SetExpanded(true, true);
            Render();
            await Settle();
            await Save(name, 2);
        }

        Fill(agents: true, mail: true);
        SelectPage(DeckPage.Notices);
        Set("_noticeFamily", NoticeFamily.All);
        await Shot("notices-filter-760");
        Set("_noticeFamily", NoticeFamily.Agents);
        await Shot("notices-filter-agents");
        Set("_noticeFamily", NoticeFamily.Mail);
        await Shot("notices-filter-mail-none-today");
        Set("_noticeFamily", NoticeFamily.All);
        Search("");
        await Shot("notices-search-open");
        Search("trae");
        await Shot("notices-search-trae", 760, 400);
        Set("_noticeFamily", NoticeFamily.Mail);
        Search(Loc.T("发票", "invoice"));
        await Shot("notices-search-none-mail");
        Set("_noticeFamily", NoticeFamily.All);
        Search("release v1.4.0 build failed on windows runner again");
        await Shot("notices-search-long");
        Search(null);
        foreach (var width in new[] { 600.0, 520, 440 })
        {
            await Shot($"notices-filter-{width}", width, 300);
            Set("_noticeFamily", width == 520 ? NoticeFamily.Agents : NoticeFamily.All);
            await Shot($"notices-filter-{width}-chosen", width, 300);
            Search(width == 520 ? "" : Loc.T("评审", "review"));
            await Shot($"notices-search-{width}", width, 300);
            Search(null);
            Set("_noticeFamily", NoticeFamily.All);
        }
        Fill(agents: true, mail: false);
        await Shot("notices-filter-no-mail");
        Fill(agents: false, mail: false);
        await Shot("notices-filter-none");
        Hooks(true);
        await Shot("notices-filter-hooks-no-agent-notices");
        Hooks(false);

        // The English words.
        string language = Loc.Language;
        Loc.Use(Loc.English);
        Fill(agents: true, mail: true);
        await Shot("notices-filter-en");
        Search("trae");
        await Shot("notices-search-en", 760, 400);
        Search(null);
        await Shot("notices-filter-en-520", 520, 300);
        Loc.Use(language);

        _deck.SetExpanded(false, true);
        SelectPage(DeckPage.Usage);
        _settings.MailAccounts = [];
        _settings.Animations = true;
    }
}
