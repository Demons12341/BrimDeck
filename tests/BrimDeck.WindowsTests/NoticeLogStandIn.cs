namespace BrimDeck;

// The linked BudsLinkBatteries.cs logs a failed read through NoticeCenter.Log, which writes notices.log in the data folder; this
// project links neither NoticeCenter nor its settings. Here the failure is printed with the run's output instead.
internal static class NoticeCenter
{
    public static void Log(Exception error) => Console.Error.WriteLine($"{error.GetType().FullName} 0x{error.HResult:X8}\n{error.StackTrace}");
}
