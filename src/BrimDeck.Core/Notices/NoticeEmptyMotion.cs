using static BrimDeck.Core.Notices.NoticeEmptyPart;

namespace BrimDeck.Core.Notices;

// Where the empty notices page's parts are at a moment, while its height changes. Past a height where parts come or go
// (NoticeEmptyFit), those fade and the others move to their new places; none is ever drawn past the page's bottom, however fast
// the page shrinks. A part that comes is seen once the others are out of its place, and one that goes only as far as they leave it
// room.
public sealed class NoticeEmptyMotion
{
    public const double Seconds = .16;

    public readonly record struct Place(double Y, double Opacity);

    private Place[] _places = [];
    private bool[] _shown = [];
    // Of the change under way: when it began, how far each part was from its new place, how visible it was (and from which share of
    // the time on it fades), and whether parts leave.
    private double _began;
    private double[] _from = [], _seen = [], _since = [];
    private bool _leaving;

    public bool Moving { get; private set; }

    // What is under way ends: the next answer is in place.
    public void Finish() => (Moving, _places) = (false, []);

    // height, heights: as NoticeEmptyFit.Tops. now: in seconds, on any clock. animate: whether a change made now is to be seen.
    public IReadOnlyList<Place> At(double height, IReadOnlyList<double> heights, double now, bool animate)
    {
        var tops = NoticeEmptyFit.Tops(height, heights);
        int count = tops.Length;
        if (_places.Length != count || !animate)
        {
            Moving = false;
            _shown = [.. tops.Select(top => top is not null)];
            return _places = [.. tops.Select(top => new Place(top ?? 0, top is null ? 0 : 1))];
        }
        int title = tops[(int)Title] is null ? (int)SmallTitle : (int)Title, otherTitle = (int)Title + (int)SmallTitle - title;
        // A title beside the other: on its middle.
        double Beside(double y) => y + (heights[title] - heights[otherTitle]) / 2;
        bool changed = Enumerable.Range(0, count).Any(i => _shown[i] != tops[i] is not null);
        if (changed)
        {
            _leaving = tops.Count(top => top is not null) < _shown.Count(shown => shown);
            _from = new double[count]; _since = new double[count]; _seen = [.. _places.Select(place => place.Opacity)];
            for (int i = 0; i < count; i++)
            {
                if (tops[i] is not { } top) continue;
                if (_seen[i] > 0) _from[i] = _places[i].Y - top;
                // The title that comes starts where the other one is.
                else if (i == title) _from[i] = _places[otherTitle].Y + (heights[otherTitle] - heights[i]) / 2 - top;
            }
            _shown = [.. tops.Select(top => top is not null)];
            _began = now; Moving = true;
        }
        double t = Moving ? Math.Clamp((now - _began) / Seconds, 0, 1) : 1;
        if (t >= 1)
        {
            Moving = false;
            return _places = [.. tops.Select(top => new Place(top ?? 0, top is null ? 0 : 1))];
        }

        // What goes is gone before the others are where it was, and what comes follows the others out of its place.
        static double Quick(double t) => 1 - Math.Pow(1 - t, 3);
        static double Slow(double t) => t * t * (3 - 2 * t);
        double move = _leaving ? Slow(t) : Quick(t);
        double Fade(int i)
        {
            double share = (t - _since[i]) / (1 - _since[i]);
            return _seen[i] + ((tops[i] is null ? 0 : 1) - _seen[i]) * (_leaving ? Quick(share) : Slow(share));
        }
        var places = new Place[count];
        for (int i = 0; i < count; i++) places[i] = new(tops[i] is { } top ? top + _from[i] * (1 - move) : _places[i].Y, Fade(i));

        // The parts in sight that stay keep their order and the page's edges: down from the top, then up from the bottom.
        bool Stays(int i) => tops[i] is not null && (i == title || _places[i].Opacity > 0);
        double least = NoticeEmptyFit.Above;
        for (int i = 0; i < count; i++)
            if (Stays(i)) { places[i] = places[i] with { Y = Math.Max(places[i].Y, least) }; least = places[i].Y + heights[i] + NoticeEmptyFit.Between; }
        double most = height;
        for (int i = count - 1; i >= 0; i--)
            if (Stays(i)) { places[i] = places[i] with { Y = Math.Min(places[i].Y, most - heights[i]) }; most = places[i].Y - NoticeEmptyFit.Between; }

        places[otherTitle] = places[otherTitle] with { Y = Beside(places[title].Y) };
        for (int i = 0; i < count; i++)
        {
            if (Stays(i) || i == otherTitle) continue;
            double y = Math.Max(0, Math.Min(places[i].Y, height - heights[i])), covered = 0;
            for (int j = 0; j < count; j++)
                // Also one that has still to pass it on the way to its side.
                if (Stays(j)) covered = Math.Max(covered, j < i ? places[j].Y + heights[j] - y : y + heights[i] - places[j].Y);
            if (tops[i] is null) places[i] = new(y, Math.Min(Math.Min(places[i].Opacity, _places[i].Opacity), Math.Clamp(1 - 2 * covered / Math.Min(heights[i], 16), 0, 1)));
            else if (covered > .01) { places[i] = new(y, 0); _since[i] = t; }
        }
        return _places = places;
    }
}
