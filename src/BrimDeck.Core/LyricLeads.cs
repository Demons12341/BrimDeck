using System.Globalization;

namespace BrimDeck.Core;

// A player added by hand so its lyrics can be timed: AppId is the id its media session reports, or its executable's file name
// (MediaAppTarget.Names), Name the name shown in the list, Path its executable when one was found, for the list's icon, and
// Lead how many seconds before the reported position its lyrics are shown (negative: after).
public sealed record LyricPlayer(string AppId = "", string Name = "", string Path = "", double Lead = 0);

// How far a player's lyrics are moved against the position it reports, in seconds: positive shows them earlier, negative later.
// The players the settings list on their own (Adapted) keep theirs in DeckSettings.PlayerLyricLeads, the ones added by hand in
// DeckSettings.LyricPlayers; any other player's lyrics follow its position as reported.
public static class LyricLeads
{
    public const double Limit = 3;
    // One press of the − and + keys, and the step of the slider.
    public const double Step = .05;
    // Apple Music's lines are shown this many seconds before they are sung, so that a line can be read as it starts.
    private const double AppleLead = .2;
    // The key of each listed player in PlayerLyricLeads, by the name its songs carry (MediaTrack.Source).
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal)
    {
        ["网易云音乐"] = "Netease", ["QQ 音乐"] = "QqMusic", ["酷狗音乐"] = "Kugou", [LyricsService.SodaSource] = "SodaMusic",
        ["Apple Music"] = "AppleMusic", ["Cloudy"] = "Cloudy", ["波点音乐"] = "Bodian"
    };
    public static IEnumerable<string> Players => Keys.Values;
    // The listed player a song's source or an application's id belongs to; null for any other application.
    public static string? Adapted(string source) => Keys.GetValueOrDefault(source);
    public static string? AdaptedApp(string appId) => appId.Length == 0 ? null
        : Adapted(MediaAppTarget.DisplayName(string.Equals(appId, "kugou.exe", StringComparison.OrdinalIgnoreCase) ? "kugou" : appId, _ => null));
    public static double Default(string player) => player == "AppleMusic" ? AppleLead : 0;
    // Within the limit, in whole hundredths of a second.
    public static double Clamp(double seconds) => double.IsFinite(seconds)
        ? Math.Round(Math.Clamp(seconds, -Limit, Limit), 2, MidpointRounding.AwayFromZero) + 0.0 : 0;
    public static double Of(DeckSettings settings, string player) =>
        settings.PlayerLyricLeads.TryGetValue(player, out double lead) ? lead : Default(player);
    public static double For(DeckSettings settings, MediaTrack? track)
    {
        if (track is null) return 0;
        if (Adapted(track.Source) is { } player) return Of(settings, player);
        return Added(settings.LyricPlayers, track.AppId)?.Lead ?? 0;
    }
    // The added player an application is: the entry with its own id first, then one that names its executable.
    public static LyricPlayer? Added(IEnumerable<LyricPlayer> players, string appId)
    {
        if (appId.Length == 0) return null;
        LyricPlayer? named = null;
        string process = MediaAppTarget.ProcessName(appId);
        foreach (var player in players)
        {
            if (string.Equals(player.AppId, appId, StringComparison.OrdinalIgnoreCase)) return player;
            if (named is null && MediaAppTarget.Names(player.AppId, player.Path, appId, process)) named = player;
        }
        return named;
    }
    // A typed number of seconds: full-width digits, signs and points are read as their plain forms, and a unit may follow it.
    // Null when it is no number.
    public static double? Parse(string? typed)
    {
        string text = (typed ?? "").Normalize(System.Text.NormalizationForm.FormKC).Trim().Replace('。', '.').Replace('−', '-').Replace('–', '-');
        if (text.EndsWith('秒') || text.EndsWith('s')) text = text[..^1].TrimEnd();
        return double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double seconds)
            && double.IsFinite(seconds) ? Clamp(seconds) : null;
    }
    internal static Dictionary<string, double> Normalize(Dictionary<string, double>? leads)
    {
        var kept = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (string player in Players)
            if (leads is not null && leads.TryGetValue(player, out double lead) && double.IsFinite(lead) && Clamp(lead) is var clamped && clamped != Default(player))
                kept[player] = clamped;
        return kept;
    }
    internal static List<LyricPlayer> Normalize(List<LyricPlayer>? players) => (players ?? []).OfType<LyricPlayer>()
        .Where(player => !string.IsNullOrWhiteSpace(player.AppId))
        .Select(player => new LyricPlayer(player.AppId.Trim(), (player.Name ?? "").Trim(), (player.Path ?? "").Trim(), Clamp(player.Lead)))
        .Where(player => AdaptedApp(player.AppId) is null)
        .DistinctBy(player => player.AppId, StringComparer.OrdinalIgnoreCase).Take(AppPresets.MaximumLyricPlayers).ToList();
}
