using BrimDeck.Core;

// The gradual corners of the notch and the open panel (CornerCurve).
internal static class CornerCurveTests
{
    public static void Run(Action<string, bool> check)
    {
        // Full room, some room, and barely more than the radius.
        var curves = new[] { CornerCurve.For(24, 200), CornerCurve.For(12, 15), CornerCurve.For(24, 24.1) };
        check("CornerCurve: takes 1.528 radii of a side with room for it, otherwise the room there is",
            Math.Abs(curves[0].Reach - 24 * 1.528) < .01 && Math.Abs(curves[1].Reach - 15) < 1e-6 && Math.Abs(curves[2].Reach - 24.1) < 1e-6);
        check("CornerCurve: curvature rises from nothing to the arc's without a step or a dip", curves.All(Gradual));
        check("CornerCurve: cuts the diagonal where the quarter circle does and nowhere reaches outside it", curves.All(curve =>
        {
            var points = curve.Points(.25);
            var middle = points[points.Count / 2];
            double round = curve.Radius * (1 - Math.Sqrt(.5));
            return Math.Abs(middle.U - round) < 1e-9 && Math.Abs(middle.V - round) < 1e-9
                && points.All(p => p.U >= -1e-9 && p.V >= -1e-9 && (p.U >= curve.Radius || p.V >= curve.Radius
                    || Math.Sqrt(Math.Pow(curve.Radius - p.U, 2) + Math.Pow(curve.Radius - p.V, 2)) <= curve.Radius + 1e-9));
        }));

        // A capsule's end has no more room than its radius.
        var end = CornerCurve.For(16, 16);
        check("CornerCurve: stays a quarter circle without room, and nothing without a radius",
            end.Turn == 0 && end.Reach == 16 && end.Points(1).All(p => Math.Abs(Math.Sqrt(Math.Pow(16 - p.U, 2) + Math.Pow(16 - p.V, 2)) - 16) < 1e-9)
            && CornerCurve.For(0, 10) == default && CornerCurve.For(double.NaN, 10) == default && default(CornerCurve).Contains(0, 0, 1));

        // The notch's shoulders: a corner that takes just the room asked for, wherever that is.
        check("CornerCurve: OfReach takes exactly its reach, with the whole gradual curve", new[] { .5, CollapsedLimits.NotchShoulder, 40 }.All(reach =>
            CornerCurve.OfReach(reach) is var flare && Math.Abs(flare.Reach - reach) < 1e-9 && Gradual(flare)) && CornerCurve.OfReach(0) == default);

        check("CornerCurve: Contains keeps the clearance along the whole curve", curves.Append(end).All(curve => curve.Points(.5).All(p =>
        {
            // The point moved in from the curve, and out of it. Nothing is asked where the curve still lies along its side.
            bool bent = Math.Min(p.U, p.V) > .25;
            return !bent || curve.Contains(p.U - 1.02 * p.Nu, p.V - 1.02 * p.Nv, 1) && !curve.Contains(p.U - .95 * p.Nu, p.V - .95 * p.Nv, 1)
                && !curve.Contains(p.U + .01 * p.Nu, p.V + .01 * p.Nv);
        }) && curve.Contains(curve.Reach, 0, 1)));
    }

    private static bool Gradual(CornerCurve c)
    {
        double last = 0, end = 0;
        for (int i = 0; i <= 200; i++)
        {
            double t = i / 200.0, s = 1 - t;
            double du = 3 * (s * s * (c.U1 - c.Reach) + 2 * s * t * (c.U2 - c.U1) + t * t * (c.ArcU - c.U2)), dv = 3 * c.ArcV * t * t;
            double ddu = 6 * (s * (c.U2 - 2 * c.U1 + c.Reach) + t * (c.ArcU - 2 * c.U2 + c.U1)), ddv = 6 * c.ArcV * t;
            end = Math.Abs(du * ddv - dv * ddu) / Math.Pow(du * du + dv * dv, 1.5);
            if (i == 0 && end > 1e-9 || end < last - 1e-9) return false;
            last = end;
        }
        return Math.Abs(end - 1 / c.ArcRadius) < 1e-6;
    }
}
