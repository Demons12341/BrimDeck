namespace BrimDeck.Core.Notices;

public enum NoticePopupStyle { Off, Auto, Capsule, Notch }

public static class NoticeBreakthrough
{
    public static bool Allows(DeckSettings settings, NoticeLevel level) => level switch
    {
        NoticeLevel.Plain => settings.NoticePopupsIncludePlain,
        NoticeLevel.Glow or NoticeLevel.Lively or NoticeLevel.Persistent => true,
        _ => false
    };

    // The profile keeps its chosen shape even when a window rule temporarily shows the indicator.
    public static CompactStyle? Style(DeckSettings settings, bool hidden)
    {
        if (!settings.NoticePopupsEnabled) return null;
        return (hidden ? settings.HiddenNoticeStyle : settings.IndicatorNoticeStyle) switch
        {
            NoticePopupStyle.Capsule => CompactStyle.Capsule,
            NoticePopupStyle.Notch => CompactStyle.Notch,
            NoticePopupStyle.Auto when settings.Style != CompactStyle.Line => settings.Style,
            NoticePopupStyle.Auto => settings.LineOpens switch
            {
                IndicatorOpens.Capsule => CompactStyle.Capsule,
                IndicatorOpens.Notch => CompactStyle.Notch,
                _ => settings.ShapeStyle == CompactStyle.Capsule ? CompactStyle.Capsule : CompactStyle.Notch
            },
            _ => null
        };
    }
}
