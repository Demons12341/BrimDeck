namespace BrimDeck.Core;

// The shape of the hourly temperature curve: it goes through every hour's own temperature, and only the line between is rounded.
public static class WeatherCurve
{
    // The slope at each point of a cubic spline through them (natural at both ends), which bends evenly from one point to the next.
    // Beside a level stretch or a small step the slope is held back (Hyman's limits), so that the line does not swing past the
    // points: at most 3 times the gentler side's slope along a rise or fall, 1.5 times at a high or low. A slope up to the lean is
    // never held back: between two almost equal hours that would press the line level and bend it sharply at the next point. Between
    // two level points a distance w apart the line then leaves them by a quarter of lean times w at most. The whole curve's slopes
    // are taken at once, so that parts of it drawn apart (before now and from now on) meet without a corner.
    public static double[] Slopes(IReadOnlyList<(double X, double Y)> points, double lean = 0)
    {
        int n = points.Count;
        var slopes = new double[n];
        if (n < 2) return slopes;
        double[] h = new double[n - 1], d = new double[n - 1];
        for (int i = 0; i < n - 1; i++)
        {
            h[i] = points[i + 1].X - points[i].X;
            d[i] = (points[i + 1].Y - points[i].Y) / h[i];
        }
        // The tridiagonal system of a spline with a continuous second derivative, solved for the slopes.
        double[] upper = new double[n], right = new double[n];
        upper[0] = .5; right[0] = 1.5 * d[0];
        for (int i = 1; i < n; i++)
        {
            bool last = i == n - 1;
            double lower = last ? 1 : h[i], middle = last ? 2 : 2 * (h[i - 1] + h[i]);
            double value = last ? 3 * d[i - 1] : 3 * (h[i] * d[i - 1] + h[i - 1] * d[i]), pivot = middle - lower * upper[i - 1];
            upper[i] = last ? 0 : h[i - 1] / pivot;
            right[i] = (value - lower * right[i - 1]) / pivot;
        }
        slopes[n - 1] = right[n - 1];
        for (int i = n - 2; i >= 0; i--) slopes[i] = right[i] - upper[i] * slopes[i + 1];
        for (int i = 0; i < n; i++)
        {
            double before = d[Math.Max(0, i - 1)], after = d[Math.Min(n - 2, i)], gentle = Math.Min(Math.Abs(before), Math.Abs(after));
            slopes[i] = before * after > 0
                ? Math.Sign(before) * Math.Clamp(slopes[i] * Math.Sign(before), -lean, Math.Max(lean, 3 * gentle))
                : Math.Clamp(slopes[i], -Math.Max(lean, 1.5 * gentle), Math.Max(lean, 1.5 * gentle));
        }
        return slopes;
    }
}
