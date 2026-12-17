using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BrimDeck;
using BrimDeck.Core;
using BrimDeck.Core.Notices;

namespace ReadmeMedia;

internal sealed partial class Renderer
{
    private async Task NoticeRowMotionScene()
    {
        _settings.Animations = false;
        _settings.NoticesPage = true;
        var center = Activator.CreateInstance(Type.GetType("BrimDeck.NoticeCenter, BrimDeck")!, Program.Any, null, [app], null)!;
        Program.SetProperty(app, "Notices", center);
        var hub = (NoticeHub)center.GetType().GetProperty("Hub", Program.Any)!.GetValue(center)!;
        int serial = 0;
        void Add(string title, string body, int minutes = 0, string app = "QQ", string code = "")
        {
            var at = _now.AddMinutes(-minutes);
            hub.Receive(new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = NoticeKeys.Windows(app), AppName = app, AppId = app,
                InstanceKey = "windows:" + ++serial, Title = title, Body = body, Code = code, Category = NoticeCategory.Message,
                Capabilities = NoticeCapabilities.OpenApp, CreatedAt = at
            }, at.ToUniversalTime());
        }
        SelectPage(DeckPage.Notices);
        _settings.NoticesWidth = 760; _settings.NoticesHeight = 350;
        _settings.PanelTheme = PanelThemes.Dark;
        Type.GetType("BrimDeck.PanelTheme, BrimDeck")!.GetMethod("Use", [typeof(DeckSettings), typeof(bool), typeof(bool)])!
            .Invoke(null, [_settings, false, false]);
        Program.SetField(_deck, "_noticeUnread", false);
        int[] times = [0, 50, 100, 130, 170, 240];
        var island = (FrameworkElement)Program.Field(_deck, "Island")!;
        foreach (string name in new[] { "arrive", "rail", "burst", "lift", "remove", "words", "open220", "open600" })
        {
            int length = name == "open220" ? 220 : name == "open600" ? 600 : 0;
            _settings.AnimationDuration = length > 0 ? length : 360;
            _settings.NoticeListCollapsed = name == "rail";
            _settings.Animations = false;
            _deck.SetExpanded(false, true);
            hub.Clear();
            Program.SetField(_deck, "_noticeFocus", null);
            Add("日历", "下午 3 点，项目周会", 55, "Calendar");
            Add("安全中心", "新设备登录", 49, "Security");
            Add("设计组", "图标已经更新", 37, "WeChat");
            Add("张伟", "晚上一起吃饭吗？", 28);
            Add("BrimDeck", "Pull request reviewed", 17, "GitHub");
            Add("项目群", "已经收到，谢谢", 9, "WeChat");
            if (name == "words")
            {
                Add("产品群", "小周：安装包我已经传到共享盘了", 12);
                Add("产品群", "王敏：发布时间定在周四", 8);
                Add("产品群", "小周：更新说明我来写，写完发群里", 2);
            }
            else Add("王芳", "方案我看过了，没有问题", 2, "钉钉");
            Refresh();
            _deck.SetExpanded(true, true);
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            UseScale(1);
            await Settle();
            var origin = island.TranslatePoint(new Point(), _stage);
            var bounds = new Int32Rect((int)Math.Round(origin.X), (int)Math.Round(origin.Y), 760, 350);
            BitmapSource Frame() => new CroppedBitmap(Capture(1), bounds);
            var before = NoticeElements().ToArray();
            var focus = Program.Field(_deck, "_focusScroll");
            if (length > 0) { _deck.SetExpanded(false, true); await Settle(); }
            _settings.Animations = true;
            using var clock = new AnimationTime(Dispatcher.CurrentDispatcher);
            await clock.At(0);
            switch (name)
            {
                case "remove": Program.Call(_deck, "DeleteFromRow", [typeof(Notice)], hub.Notices[2]); break;
                case "lift": Add("张伟", "我订了 7 点的位置"); break;
                case "words": Add("产品群", "王敏：好，周四前发我看一下"); break;
                default:
                    Add("李明", "合同我发你邮箱了，麻烦今天看一下");
                    if (name == "burst") { Add("系统", "备份已完成", 0, "System"); Add("赵敏", "明天见", 0, "WeChat"); }
                    break;
            }
            if (length > 0)
            {
                if (length == 600) Program.Call(_deck, "PrebuildNotices", []);
                _deck.SetExpanded(true);
                var opened = Scroll("_focusScroll");
                if (((Panel)opened.Content).Children.OfType<TextBox>().FirstOrDefault()?.Text != hub.Notices[0].Body)
                    throw new InvalidOperationException("Wrong first message on opening");
            }
            else Program.Call(_deck, "NoticesChanged", []);
            int[] frames = name == "remove" ? [0, 30, 60, 150] : length == 0 ? times :
                [.. times.Where(t => t < length), .. new[] { length / 2, length - 1 }, .. times.Select(t => t + length)];
            BitmapSource last = null!;
            foreach (int ms in frames.Distinct().Order())
            {
                await clock.At(ms / 1000d);
                if (ms < length && !before.SequenceEqual(NoticeElements())) throw new InvalidOperationException("Opening replaced a row");
                if (name == "words" && focus != Program.Field(_deck, "_focusScroll")) throw new InvalidOperationException("Focus scroll replaced");
                RefreshLabels.Invoke(null, [_stage, 0d]);
                last = Frame();
                Write(last, Path.Combine(output, $"{name}-{ms}.png"));
                var first = NoticeElements().First();
                Console.WriteLine($"{name} {ms} rows {NoticeElements().Count()} first {first.Opacity:0.00} scale {first.RenderTransform.Value.M11:0.00} second y {NoticeElements().ElementAt(1).RenderTransform.Value.OffsetY:0.00}");
            }
            Console.WriteLine($"rest active {NoticeElements().Count(r => r.HasAnimatedProperties || r.ReadLocalValue(UIElement.RenderTransformProperty) != DependencyProperty.UnsetValue)}");
            _settings.Animations = false;
            Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
            await Settle();
            var reference = Frame();
            int[] Pixels(BitmapSource bitmap)
            {
                int[] pixels = new int[760 * 350];
                bitmap.CopyPixels(pixels, 760 * 4, 0);
                return pixels;
            }
            int differences = Pixels(last).Zip(Pixels(reference)).Count(p => p.First != p.Second);
            Console.WriteLine($"{name} different pixels {differences}");
            Write(reference, Path.Combine(output, $"{name}-reference.png"));
        }
        var failures = new List<string>();
        void Check(bool good, string what)
        {
            if (!good) { failures.Add(what); Console.WriteLine("FAIL " + what); return; }
            Console.WriteLine("PASS " + what);
        }
        void Changed() => Program.Call(_deck, "NoticesChanged", []);
        ScrollViewer Scroll(string field) => (ScrollViewer)Program.Field(_deck, field)!;
        static bool Active(FrameworkElement row) => row.HasAnimatedProperties || !row.RenderTransform.Value.IsIdentity;
        _settings.Animations = true;
        using (var clock = new AnimationTime(Dispatcher.CurrentDispatcher))
        {
            await clock.At(0);
            var held = NoticeElements().First();
            var list = Scroll("_pageScroll");
            Add("A", "one"); Changed(); await clock.At(0); await clock.At(.13);
            var growing = NoticeElements().First();
            double y = held.TranslatePoint(new Point(), list).Y;
            Add("B", "two"); Changed(); await clock.At(.13);
            Check(Math.Abs(y - held.TranslatePoint(new Point(), list).Y) < .01 && growing == NoticeElements().ElementAt(1), "interrupted position and identity");
            Program.Call(_deck, "PickNotice", [typeof(Notice)], hub.Notices[1]);
            growing = NoticeElements().ElementAt(1);
            await clock.At(.17);
            Check(Math.Abs(growing.Opacity - .8) < .01, "growth continues after picking the row");
            await clock.At(.37);
            Check(!NoticeElements().Any(Active), "interrupted rows at rest");
            list.ScrollToVerticalOffset(82);
            await clock.At(.4);
            y = held.TranslatePoint(new Point(), list).Y;
            Add("C", "three"); Changed(); await clock.At(.4);
            Check(Math.Abs(y - held.TranslatePoint(new Point(), list).Y) < .01 && !NoticeElements().Any(Active), $"scroll anchor at {list.VerticalOffset}");
            _settings.Animations = false;
            list.ScrollToTop();
            await clock.At(.45);
            Add("D", "four"); Changed(); await clock.At(.45);
            Check(!NoticeElements().Any(Active) && held == NoticeElements().ElementAt(4), "instant refresh");
        }
        for (int i = 0; i < 18; i++) Add("History", "message " + (char)(65 + i), 18 - i);
        Program.SetField(_deck, "_noticeFocus", hub.Notices[0].Id);
        Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        await Settle();
        var words = Scroll("_focusScroll");
        for (int wait = 0; wait < 12 && ((Panel)words.Content).Children.Count < 19; wait++) await Settle();
        words.ScrollToVerticalOffset(90);
        await Settle();
        var lines = (Panel)words.Content;
        var anchor = lines.Children.OfType<DockPanel>().ElementAt(5);
        var box = (TextBox)anchor.Children[1];
        box.Select(0, 3);
        double position = anchor.TranslatePoint(new Point(), words).Y;
        _settings.Animations = true;
        using (var clock = new AnimationTime(Dispatcher.CurrentDispatcher))
        {
            await clock.At(0);
            Add("History", "newest"); Changed(); await clock.At(0);
            Check(words.VerticalOffset > 90 && Math.Abs(anchor.TranslatePoint(new Point(), words).Y - position) < .01
                && box.SelectedText == "mes" && !lines.Children.OfType<FrameworkElement>().Any(Active), $"words anchor and selection at {words.VerticalOffset}");
            Check(((TextBox)((DockPanel)lines.Children[0]).Children[1]).Text == "newest", "picked conversation newest first");
        }
        object? Field(string name) => Program.Field(_deck, name);
        void Set(string name, object? value) => Program.SetField(_deck, name, value);
        void Build() => Program.Call(_deck, "RenderNotices", [typeof(bool)], true);
        void Pick(Notice n) => Program.Call(_deck, "PickNotice", [typeof(Notice)], n);
        void Edit(Notice n) => Program.Call(_deck, "OpenNoticeForm", [typeof(Notice), typeof(bool)], n, false);
        string CountText() => ((TextBlock)((Panel)((DockPanel)Scroll("_pageScroll").Parent).Children[0]).Children[1]).Text;
        async Task Reset(int count)
        {
            _settings.Animations = false;
            _deck.SetExpanded(false, true);
            hub.Clear();
            Set("_noticeFocus", null);
            Set("_noticeFamily", NoticeFamily.All);
            for (int i = count; i > 0; i--) Add($"Chat {i}", $"Body {i}", i);
            _deck.SetExpanded(true, true);
            Build();
            await Settle();
        }

        await Reset(6);
        var picked = hub.Notices[0];
        Pick(picked);
        Edit(picked);
        var editor = Field("_noticeForm");
        var count = CountText();
        Program.Call(_deck, "DeleteFromRow", [typeof(Notice)], hub.Notices[2]);
        await Settle();
        Check(editor != null && Field("_noticeForm") == editor && NoticeElements().Count() == 5 && CountText() != count,
            "2 deletion updates rows and unread count beside editor");
        Add(picked.Title, "later"); Changed(); await Settle();
        Check(editor != null && Field("_noticeForm") == editor && !hub.Notices[0].Viewed, "1 editing keeps original notice and arrival unread");
        Program.Call(_deck, "CloseNoticeForm", []);
        Set("_noticeSearching", true); Set("_noticeQuery", picked.Body);
        Build();
        Pick(picked);
        Edit(picked);
        Check(Field("_noticeForm") != null, "1 older search hit opens editor");
        if (_settings.NoticeRule(WeChatRows.AppKey) == null) _settings.NoticeApps.Add(new NoticeAppRule { Key = WeChatRows.AppKey, Name = "WeChat" });
        foreach (bool question in new[] { true, false })
        {
            await Reset(1);
            var input = new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = WeChatRows.AppKey, AppName = "WeChat", Title = "Team",
                InstanceKey = "wechat:original", Body = "first", Category = NoticeCategory.Message
            };
            var original = hub.Receive(input, _now).Notice!;
            if (question)
            {
                original.Awaited = true;
                original.Questions = [new() { Question = "Which?", AllowOther = true }];
                Program.Call(center, "BeginWait", [typeof(Notice), typeof(TimeSpan?)], original, TimeSpan.FromMinutes(1));
            }
            Set("_noticeFocus", original.Id);
            Build();
            var page = (Grid)Field("NoticesContent")!;
            var column = (Grid)page.Children[0];
            FrameworkElement form;
            if (question) form = (FrameworkElement)((System.Collections.IDictionary)Field("_questionForms")!)[original.Id]!;
            else
            {
                var key = (string)Program.Call(_deck, "ReplyKey", [typeof(Notice)], original)!;
                var reply = Program.Call(_deck, "NewReply", [typeof(string), typeof(string)], key, original.Title)!;
                ((System.Collections.IDictionary)Field("_replies")!)[key] = reply;
                form = (Grid)Program.GetProperty(reply, "Root")!;
                ((DockPanel)column.Children[1]).Children.Insert(3, form);
            }
            // Exercise WPF's focus guard without giving the offscreen window keyboard focus.
            var flag = typeof(UIElement).GetMethod("WriteFlag", Program.Any)!;
            var within = Enum.Parse(flag.GetParameters()[0].ParameterType, "IsKeyboardFocusWithinCache");
            flag.Invoke(form, [within, true]);
            hub.Receive(input with { InstanceKey = "wechat:arrival", Body = "later" }, _now.AddSeconds(1));
            Changed(); await Settle();
            Check(form.IsKeyboardFocusWithin && form.IsDescendantOf(page) && (string?)Field("_noticeFocus") == original.Id
                && hub.Notices[0] != original && !hub.Notices[0].Viewed, question ? "1 question stays open and unread" : "1 reply stays open and unread");
            flag.Invoke(form, [within, false]);
        }

        await Reset(4);
        Set("_noticeSearching", true); Set("_noticeQuery", "Body 2");
        Build();
        await Settle();
        _deck.SetExpanded(false, true);
        _deck.SetExpanded(true, true);
        await Settle();
        var reopened = CountText();
        Build();
        Check(reopened == CountText(), "4 cleared search matches fresh header");
        Pick(hub.Notices[2]);
        var read = CountText();
        Build();
        Check(read == CountText() && read != reopened, "4 unread count follows pick");

        await Reset(4);
        hub.Receive(new NoticeInput { Origin = NoticeOrigin.Cli, AppKey = "cli:Claude", AppName = "Claude",
            InstanceKey = "agent", ReplaceKey = BrimDeck.Core.Agents.AgentKeys.For("claude", "one"), Title = "Agent" }, _now);
        Changed(); await Settle();
        Set("_noticeFamily", NoticeFamily.Apps);
        Build(); await Settle();
        var keptList = Scroll("_pageScroll");
        hub.Receive(new NoticeInput { Origin = NoticeOrigin.Internal, AppKey = NoticeKeys.Internal("mail:test"), AppName = "Mail",
            InstanceKey = "mail", Title = "Inbox" }, _now);
        Changed(); await Settle();
        var filter = (string)Field("_noticeFilterKey")!;
        var header = CountText();
        Check(filter.Contains("Mail") && Scroll("_pageScroll") == keptList, "6 first mail offered with Apps rows retained");
        Build();
        Check(header == CountText() && filter == (string)Field("_noticeFilterKey")!, "4 family change matches fresh header");

        await Reset(25);
        Build();
        _deck.SetExpanded(false, true);
        Set("_noticeFocus", hub.Notices[15].Id);
        _settings.Animations = true;
        using (var clock = new AnimationTime(Dispatcher.CurrentDispatcher))
        {
            _deck.SetExpanded(true);
            await clock.At(0);
            bool pending = NoticeElements().Count() == 8;
            await clock.At(.6); await clock.At(.9);
            var list = Scroll("_pageScroll");
            var target = NoticeElements().ElementAt(15);
            Check(pending && Math.Abs(target.TranslatePoint(new Point(), list).Y) < 1, $"5 pending row scroll at {list.VerticalOffset}");
        }

        await Reset(7);
        _deck.SetExpanded(false, true);
        var beforePick = NoticeElements().ToArray();
        _settings.Animations = true;
        using (var clock = new AnimationTime(Dispatcher.CurrentDispatcher))
        {
            _deck.SetExpanded(true);
            await clock.At(0); await clock.At(.5);
            var next = hub.Notices[2];
            Pick(next); await clock.At(.52);
            bool immediate = ((Panel)Scroll("_focusScroll").Content).Children.OfType<TextBox>().FirstOrDefault()?.Text == next.Body;
            static bool Dot(Border row) => ((Grid)((Grid)row.Child).Children[0]).Children.OfType<System.Windows.Shapes.Ellipse>().Any();
            var original = (Border)beforePick[2];
            bool kept = beforePick.SequenceEqual(NoticeElements()) && Dot(original) && original.Background is SolidColorBrush { Color.A: 0 };
            await clock.At(.6);
            var selected = (Border)NoticeElements().ElementAt(2);
            Check(immediate && kept && selected != original && !Dot(selected) && selected.Background is SolidColorBrush { Color.A: > 0 } && next.Viewed,
                "7 pick changes focus immediately and row after opening");
        }

        await Reset(12);
        _settings.Animations = true;
        using (var clock = new AnimationTime(Dispatcher.CurrentDispatcher))
        {
            await clock.At(0);
            var list = Scroll("_pageScroll");
            var held = NoticeElements().ElementAt(1);
            Add("First", "one"); Changed(); await clock.At(0); await clock.At(.025);
            list.ScrollToVerticalOffset(55); await clock.At(.025);
            double Y() => held.TranslatePoint(new Point(), list).Y;
            double start = Y();
            Add("Second", "two"); Changed(); await clock.At(.025);
            double middle = Y();
            await clock.At(.28);
            Check(Math.Abs(middle - start) < 1 && Math.Abs(Y() - start) < 1, $"8 scroll during slide {start:0.00} {middle:0.00} {Y():0.00}");
            list.ScrollToTop(); await clock.At(.3);
            Add("Growing", "one"); Changed(); await clock.At(.3); await clock.At(.4);
            Add("Ahead", "two"); Changed(); await clock.At(.4); await clock.At(.44);
            var growing = NoticeElements().ElementAt(1);
            double opacity = growing.Opacity, scale = growing.RenderTransform.Value.M11;
            double y = growing.TranslatePoint(new Point(), list).Y;
            Add("Growing", "three"); Changed(); await clock.At(.44);
            var promoted = NoticeElements().First();
            bool continued = opacity > 0 && opacity < 1 && Math.Abs(promoted.Opacity - opacity) < .01
                && Math.Abs(promoted.RenderTransform.Value.M11 - scale) < .01 && Math.Abs(promoted.TranslatePoint(new Point(), list).Y - y) < 1;
            await clock.At(.7);
            Check(continued && !Active(promoted) && promoted.TranslatePoint(new Point(), list).Y == 0, "11 growing row changes rank without restarting");
        }

        await Reset(3);
        Set("_noticeFocus", hub.Notices[0].Id);
        Build();
        var chat = Scroll("_focusScroll");
        for (int i = 0; i < 5; i++)
        {
            Add("Chat 1", "message " + (char)(65 + i), -i, code: "command " + i);
            Changed(); await Settle();
        }
        var focusBoxes = (List<TextBox>)Field("_focusWords")!;
        var content = (Grid)Field("NoticesContent")!;
        Check(chat == Scroll("_focusScroll") && focusBoxes.Any(b => b.Text == "command 4") && focusBoxes.All(b => b.IsDescendantOf(content.Children[0])),
            "12 only attached command and body boxes retained");

        await Reset(4);
        _settings.Animations = true;
        using (var clock = new AnimationTime(Dispatcher.CurrentDispatcher))
        {
            _deck.SetExpanded(false, true); Add("Interrupted", "one");
            _deck.SetExpanded(true); await clock.At(0); await clock.At(.1);
            _deck.SetExpanded(false); await clock.At(.2);
            bool closed = Field("_noticeOpening") is false && ((Queue<Action>)Field("_heldBatches")!).Count == 0;
            _deck.SetExpanded(true, keyboard: true); await clock.At(.2); await clock.At(.56);
            bool keyboard = Field("_noticeOpening") is false && NoticeElements().Count() == 5;
            _deck.SetExpanded(false, true); Add("Instant", "two");
            _deck.SetExpanded(true, true);
            bool instant = Field("_noticeOpening") is false && NoticeElements().Count() == 6;
            _settings.Animations = false;
            _deck.SetExpanded(false, true); Add("Disabled", "three");
            _deck.SetExpanded(true);
            Check(closed && keyboard && instant && Field("_noticeOpening") is false && NoticeElements().Count() == 7
                && !typeof(MainWindow).GetMethods(Program.Any).Any(m => m.Name == "Animate" && m.GetParameters()[0].ParameterType.Name == "IslandBorder"),
                "15 explicit completion releases deferred rows on reversal, keyboard, instant and disabled motion");
        }
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(", ", failures));
        _deck.SetExpanded(false, true);
        SelectPage(DeckPage.Usage);
    }
}
