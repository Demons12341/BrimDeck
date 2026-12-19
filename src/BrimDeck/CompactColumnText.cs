using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace BrimDeck;

// Words on a notch at a side edge (MainWindow.CompactColumn.cs) wrapped in lines no wider than a width: the notices' and the agents'
// words (MainWindow.CompactColumnNotices.cs) and the planner's (AgendaStripView.Column). Each line takes as many whole characters as
// fit, broken after a space where there is one in it ("2 个运行中" as "2 个" and "运行中"); the last line ends with an ellipsis when
// there is more. Each line is drawn through CompactText (CompactWords), centred on its own midline.
internal static class CompactColumnText
{
    public static List<CompactWords> Wrap(string text, double size, FontWeight weight, string color, double width, int most, double height)
    {
        var lines = new List<CompactWords>();
        var face = new Typeface(UI.PanelFont, FontStyles.Normal, weight, FontStretches.Normal);
        double pixels = VisualTreeHelper.GetDpi(new CompactWords("", size, color)).PixelsPerDip;
        var info = new StringInfo(text.Trim());
        int from = 0, total = info.LengthInTextElements;
        for (int line = 0; line < most && from < total; line++)
        {
            int kept = total - from;
            if (line < most - 1 && CompactText.Width(info.SubstringByTextElements(from), face, size, pixels) > width)
            {
                int low = 0, high = kept;
                while (low < high)
                {
                    int mid = (low + high + 1) / 2;
                    if (CompactText.Width(info.SubstringByTextElements(from, mid), face, size, pixels) <= width) low = mid; else high = mid - 1;
                }
                // Back to the last place a line may end within what fits, when that leaves the line something: after the last space
                // in it, else anywhere but inside a word or a number of Latin letters and digits ("2026-12-18" goes to the next line
                // whole).
                kept = Math.Max(1, low);
                string fits = info.SubstringByTextElements(from, kept);
                int space = fits.LastIndexOf(' ');
                if (space > 0) kept = new StringInfo(fits[..space]).LengthInTextElements + 1;
                else
                    for (int end = kept; end > 0; end--)
                    {
                        if (from + end >= total || Breaks(info.SubstringByTextElements(from + end - 1, 1), info.SubstringByTextElements(from + end, 1))) { kept = end; break; }
                    }
            }
            string piece = info.SubstringByTextElements(from, kept).Trim();
            from += kept;
            if (piece.Length == 0) continue;
            var words = new CompactWords(piece, size, color, weight) { Height = height };
            words.TrimRun(0, width);
            if (words.WordsWidth <= 0) continue;
            words.Width = Math.Min(width, Math.Ceiling(words.WordsWidth));
            lines.Add(words);
        }
        return lines;
    }

    // Whether a line may end between these two characters: not between two of a Latin word or number, and not before a mark that
    // closes or ends what is before it ("，" never starts a line).
    private static bool Breaks(string before, string after)
    {
        static bool Latin(string c) => c.Length == 1 && c[0] is > ' ' and < '\u007f';
        return !(Latin(before) && Latin(after)) && !Closing.Contains(after);
    }
    private const string Closing = "，。、；：！？）」』》】〉…·,.;:!?)]}%";
}
