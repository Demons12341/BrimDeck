using BrimDeck.Core.Notices;

// A task's progress told by Windows toasts: an application that closes its toast and sends a new one for each step, with a new tag
// (Electron) or the same Tag and Group, or one with a progress bar. The steps update one notice that shows once; the island would
// count every new notice id it is handed as one more message.
internal static partial class NoticeEventLogTests
{
    private const string Downloader = "Vendor.Download";

    private sealed class ToastFeed
    {
        public readonly WindowsNoticeList List = new(TimeSpan.FromSeconds(15));
        public readonly NoticeHub Hub = new();
        public readonly Dictionary<uint, NoticeInput> Listed = [];
        public readonly HashSet<string> Ids = [];
        public int Shown;

        public ToastFeed() => List.Compare([], _ => null);

        private void Take(WindowsNoticeList.Changes changes, DateTimeOffset now)
        {
            foreach (var input in changes.Arrived.Concat(changes.Missed.Select(missed => missed with { Missed = true })))
            {
                var outcome = Hub.Receive(input, now);
                if (outcome.Notice is { } notice) Ids.Add(notice.Id);
                if (outcome.Present) Shown++;
            }
            foreach (var key in changes.Removed) Hub.SourceRemoved(key);
        }

        // A toast arrives; with closing, the one before it is gone from Windows' list. logged: the event log hands it over before
        // the full reading that follows; otherwise only that reading finds it.
        public void Send(uint id, string title, string body, double seconds, string? tag = null, bool closing = true, bool logged = true, double? progress = null)
        {
            var at = DateTimeOffset.UnixEpoch.AddSeconds(seconds);
            if (closing) Listed.Clear();
            var input = new NoticeInput
            {
                Origin = NoticeOrigin.Windows, AppKey = "windows:" + Downloader, AppName = Downloader, AppId = Downloader,
                InstanceKey = $"windows:{Downloader}:{id}:{at.UtcTicks}", ReplaceKey = NoticeReplacements.ToastKey(tag, tag is null ? null : "downloads"),
                Title = title, Body = body, CreatedAt = at, Progress = progress
            };
            Listed[id] = input;
            if (logged) Take(List.Observe(id, input), at);
            Take(List.Compare(Listed.Keys.ToList(), key => Listed[key], List.BeginRead()), at.AddMilliseconds(200));
        }
    }

    private static void ToastProgress(Action<string, bool> check)
    {
        const string file = "资源包.docx";
        foreach (var (name, tag, logged) in new[] { ("a new tag for each toast", (string?)null, true), ("the same Tag and Group", "task-7", true), ("only the full reading", null, false) })
        {
            var feed = new ToastFeed();
            feed.Send(1, file, "194.91 MB / 4.00 GB", 0, tag ?? "a", logged: logged);
            feed.Send(2, file, "195.89 MB / 4.00 GB", 1.3, tag ?? "b", logged: logged);
            feed.Send(3, file, "196.83 MB / 4.00 GB", 3.9, tag ?? "c", logged: logged);
            check($"A download's toasts that only count on, by {name}, update one notice shown once",
                feed.Shown == 1 && feed.Ids.Count == 1 && feed.Hub.Notices is [{ Body: "196.83 MB / 4.00 GB", Viewed: false }]);
            feed.Send(4, file, "下载完成", 5, tag ?? "d", logged: logged);
            // With a new tag, the last toast cannot be told from a new message of the same title until the full reading finds the
            // one it took the place of; it shows as one, and that reading leaves one notice.
            check($"Its last toast with new words, by {name}, shows again and leaves one notice",
                feed.Shown == 2 && feed.Ids.Count == (tag is null && logged ? 2 : 1) && feed.Hub.Notices is [{ Body: "下载完成" }]);
        }

        var bar = new ToastFeed();
        bar.Send(1, file, "正在下载", 0, "task", progress: 0.1);
        bar.Send(2, file, "正在下载", 1, "task", progress: 0.4);
        bar.Send(3, file, "正在下载", 2, "task", progress: 1);
        check("A toast's progress bar moves the notice in place and shows again when it is full",
            bar.Shown == 2 && bar.Ids.Count == 1 && bar.Hub.Notices is [{ Progress: 1 }]);

        var chat = new ToastFeed();
        chat.Send(1, "张三", "晚上一起吃饭吗？", 0, "m1", closing: false);
        chat.Send(2, "张三", "七点在楼下见", 2, "m2", closing: false);
        check("Two messages of one conversation stay two notices, each shown", chat.Shown == 2 && chat.Hub.Notices.Count == 2);

        var codes = new ToastFeed();
        codes.Send(1, "短信", "您的验证码是 482913，5 分钟内有效。", 0, "c1", closing: false);
        codes.Send(2, "短信", "您的验证码是 730615，5 分钟内有效。", 2, "c2", closing: false);
        check("A new verification code is a new message even though only its digits differ", codes.Shown == 2 && codes.Hub.Notices.Count == 2);

        var later = new ToastFeed();
        later.Send(1, "备份", "已备份 3 个文件", 0, "b1", closing: false);
        later.Send(2, "备份", "已备份 5 个文件", 0 + NoticeReplacements.ProgressWindow.TotalSeconds + 5, "b2", closing: false);
        check("Numbers that change long after the last toast are a new notice", later.Shown == 2 && later.Hub.Notices.Count == 2);

        var same = new ToastFeed();
        same.Send(1, "张三", "在吗？", 0, "conversation", closing: true);
        same.Send(2, "张三", "明天的会改到下午", 30, "conversation", closing: true);
        check("A toast that takes the place of one with the same Tag and Group updates its notice and shows the new words",
            same.Shown == 2 && same.Ids.Count == 1 && same.Hub.Notices is [{ Body: "明天的会改到下午", Viewed: false }]);
    }
}
