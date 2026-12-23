namespace BrimDeck.Core.Notices;

// Telegram Desktop, whose messages come as Windows notifications once "使用 Windows 原生通知" is on in its settings (off by
// default: it draws popups of its own, which BrimDeck does not read). The notification names the chat, in a group the sender, and
// carries the message's text. Facts checked against Telegram Desktop 7.5: its application id depends on how it was installed, its
// calls ring in a window of its own and never as a notification.
public static class TelegramApp
{
    // Installed with the setup program.
    public const string InstalledId = "Telegram.TelegramDesktop";
    // From the Microsoft Store.
    public const string StoreId = StorePackage + "t4vj0pshhgkwm!Telegram.TelegramDesktop.Store";
    private const string StorePackage = "TelegramMessengerLLP.TelegramDesktop_";

    // The portable one adds a hash of its folder to the installed one's id ("Telegram.TelegramDesktop.<hash>").
    public static bool Is(string appId)
        => appId.Equals(InstalledId, StringComparison.OrdinalIgnoreCase) || appId.StartsWith(InstalledId + ".", StringComparison.OrdinalIgnoreCase)
           || appId.StartsWith(StorePackage, StringComparison.OrdinalIgnoreCase);

    // The id Telegram's row in the settings stands for: the one that sent a notice last, else the one installed. keys: the
    // sources that have sent notices, latest first.
    public static string Listed(IEnumerable<string> keys, Func<string, bool> installed)
        => keys.Where(key => key.StartsWith("windows:", StringComparison.Ordinal)).Select(key => key["windows:".Length..]).FirstOrDefault(Is)
           ?? (!installed(InstalledId) && installed(StoreId) ? StoreId : InstalledId);

    // The notice's body: a group's notification has the sender in a line of its own before the message, and the places that show
    // one line of a notice would show the sender alone, so the two are joined ("小林：评审改到三点").
    public static string Body(IReadOnlyList<string> texts)
        => texts.Count == 3 ? texts[1] + Loc.T("：", ": ") + texts[2] : string.Join("\n", texts.Skip(1));
}
