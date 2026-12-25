namespace BrimDeck.Core;

// A corner of the island's outline whose curvature rises steadily from nothing at the straight side to its most and falls back
// the same way, instead of jumping as it does where a quarter circle meets a straight line. Used by the notch's corners and
// the open panel (IslandBorder.BuildOutline), and by what follows that outline: the notices' liquid and the stretched slices.
//
// Each side leads into an arc by one cubic that turns by Turn and ends with the arc's curvature. The corner cuts its diagonal
// where the quarter circle of the same radius does, so it looks as large, and it nowhere reaches outside that quarter circle.
// It takes up to 1.528 times the radius on each side. With less room the cubics turn less and the arc more, down to
// the plain quarter circle where the radius takes all the room: a capsule's ends stay half circles, and the capsule opening into
// the panel goes from the one to the other without a step.
//
// Coordinates: U and V are the distances from the corner point along its two sides. The curve leaves the first side at
// (Reach, 0) and meets the second at (0, Reach); its second half is the first with U and V exchanged. The first half's points:
// (Reach, 0), (U1, 0), (U2, 0), (ArcU, ArcV) for the cubic, then the arc round (Centre, Centre).
public readonly record struct CornerCurve
{
    public double Radius { get; private init; }
    public double Reach { get; private init; }
    public double U1 { get; private init; }
    public double U2 { get; private init; }
    public double ArcU { get; private init; }
    public double ArcV { get; private init; }
    public double Centre { get; private init; }
    public double ArcRadius { get; private init; }
    // How far each cubic turns, in radians; 0 for a plain quarter circle.
    public double Turn { get; private init; }

    private const double MostTurn = Math.PI / 6;
    private static readonly CornerCurve Full = Unit(MostTurn), Round = Unit(0);

    // The corner of this radius with this much of each side to itself (no less than the radius).
    public static CornerCurve For(double radius, double room)
    {
        if (!(radius > 0)) return default;
        double reach = room / radius;
        if (reach >= Full.Reach) return Full.Scaled(radius);
        if (!(reach > 1 + 1e-6)) return Round.Scaled(radius);
        double low = 0, high = MostTurn;
        for (int i = 0; i < 40; i++)
        {
            double middle = (low + high) / 2;
            if (Unit(middle).Reach > reach) high = middle; else low = middle;
        }
        return Unit(low).Scaled(radius);
    }

    // The corner with nothing in its way that takes this much of each side: the notch's shoulders, which bend outwards to the
    // screen's edge.
    public static CornerCurve OfReach(double reach) => reach > 0 ? Full.Scaled(reach / Full.Reach) : default;

    // The corner of radius 1 whose cubics turn by this much.
    private static CornerCurve Unit(double turn)
    {
        double sin = Math.Sin(turn), cos = Math.Cos(turn);
        // The cubic's last leg, for an arc of radius 1; the two before it are 1.2 times as long, for which the last leg has to be
        // .8 of the sine for the cubic to end with the arc's curvature. Of the ratios tried it is the one whose curvature rises
        // all the way and whose reach is the usual 1.528.
        double last = .8 * sin, leg = 1.2 * last, centre = cos + last * sin;
        double scale = (Math.Sqrt(2) - 1) / (centre * Math.Sqrt(2) - 1);
        double arcU = centre - sin, u2 = arcU + last * cos;
        return new()
        {
            Radius = 1, Turn = turn, ArcRadius = scale, Centre = centre * scale, ArcU = arcU * scale, ArcV = (centre - cos) * scale,
            U2 = u2 * scale, U1 = (u2 + leg) * scale, Reach = (u2 + 2 * leg) * scale
        };
    }

    private CornerCurve Scaled(double by) => new()
    {
        Radius = by, Turn = Turn, ArcRadius = ArcRadius * by, Centre = Centre * by, ArcU = ArcU * by, ArcV = ArcV * by,
        U2 = U2 * by, U1 = U1 * by, Reach = Reach * by
    };

    // The arc as one cubic from (ArcU, ArcV) to (ArcV, ArcU): its first control point; the second has U and V exchanged.
    public (double U, double V) ArcControl
    {
        get
        {
            double handle = 4d / 3 * Math.Tan((Math.PI / 2 - 2 * Turn) / 4) * ArcRadius;
            return (ArcU - handle * Math.Cos(Turn), ArcV + handle * Math.Sin(Turn));
        }
    }

    // Whether a point inside both sides lies inside the corner, at least clearance from its curve. Where the curve has left
    // its side by no more than a tenth of the clearance it counts as the side, from which no clearance is asked.
    public bool Contains(double u, double v, double clearance = 0)
    {
        if (!(Radius > 0) || u >= Reach || v >= Reach) return true;
        if (u < v) (u, v) = (v, u);
        if (u < ArcU || Turn <= 0)
        {
            double du = Centre - u, dv = Centre - v, limit = ArcRadius - clearance;
            return du <= 0 || dv <= 0 || limit > 0 && du * du + dv * dv <= limit * limit;
        }
        double t = Along(u), depth = ArcV * t * t * t;
        if (depth <= clearance * .1) return true;
        double across = Across(t), away = 3 * ArcV * t * t;
        return (v - depth) * -across >= clearance * Math.Sqrt(across * across + away * away);
    }

    // The first cubic's U at t, its change with t (never positive), and the t of a U on it.
    private double At(double t) { double s = 1 - t; return s * s * s * Reach + 3 * s * s * t * U1 + 3 * s * t * t * U2 + t * t * t * ArcU; }
    private double Across(double t) { double s = 1 - t; return 3 * (s * s * (U1 - Reach) + 2 * s * t * (U2 - U1) + t * t * (ArcU - U2)); }
    private double Along(double u)
    {
        double low = 0, high = 1;
        for (int i = 0; i < 30; i++) { double middle = (low + high) / 2; if (At(middle) > u) low = middle; else high = middle; }
        return (low + high) / 2;
    }

    // Points along the whole curve no further apart than about step, both ends included, with the outward normal of each. The
    // second half is exactly the first one exchanged, in reverse, so corners drawn from it mirror each other to the last digit.
    public IReadOnlyList<(double U, double V, double Nu, double Nv)> Points(double step)
    {
        if (!(Radius > 0)) return [];
        var half = new List<(double U, double V, double Nu, double Nv)>();
        if (Turn > 0)
        {
            int count = Math.Max(2, (int)Math.Ceiling((Reach - ArcU) * 1.1 / step));
            for (int i = 0; i < count; i++)
            {
                double t = (double)i / count, across = Across(t), away = 3 * ArcV * t * t, length = Math.Sqrt(across * across + away * away);
                half.Add((At(t), ArcV * t * t * t, -away / length, across / length));
            }
        }
        // The arc up to the diagonal.
        double turn = Math.PI / 4 - Turn;
        int steps = Math.Max(1, (int)Math.Ceiling(ArcRadius * turn / step));
        for (int i = 0; i < steps; i++)
        {
            double angle = Turn + turn * i / steps, sin = Math.Sin(angle), cos = Math.Cos(angle);
            half.Add((Centre - ArcRadius * sin, Centre - ArcRadius * cos, -sin, -cos));
        }
        var points = new List<(double U, double V, double Nu, double Nv)>(half);
        double diagonal = Centre - ArcRadius * Math.Sqrt(.5);
        points.Add((diagonal, diagonal, -Math.Sqrt(.5), -Math.Sqrt(.5)));
        for (int i = half.Count - 1; i >= 0; i--) points.Add((half[i].V, half[i].U, half[i].Nv, half[i].Nu));
        return points;
    }
}
