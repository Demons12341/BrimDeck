using System.Windows;
using System.Windows.Media;
using BrimDeck.Core;

namespace BrimDeck;

internal sealed partial class FxSurface
{
    private void DrawActionMark(DrawingContext dc, FxMark mark, double now, bool focus)
    {
        if (mark.Box.Width < 1 || mark.Box.Height < 1) return;
        double time = focus ? MotionCurve.Linear(now - _focusStart, FocusDuration) : 0;
        double amount = focus ? 1 - MotionCurve.HoverOut(MotionCurve.Linear(time - .25, .75)) : PressPresence(now);
        if (amount <= .001) return;
        bool clip = !mark.Clip.IsEmpty;
        if (clip) dc.PushClip(mark.ClipGeometry);
        dc.PushOpacity(mark.Opacity);
        if (focus) DrawFocus(dc, mark, amount);
        else DrawPress(dc, mark, amount, now);
        dc.Pop();
        if (clip) dc.Pop();
    }

    private void DrawPress(DrawingContext dc, FxMark mark, double amount, double now)
    {
        var r = mark.Box;
        double radius = mark.Radius;
        bool ellipse = mark.Ellipse;
        double strength = _motion.PressStrength * amount;
        double inset = Px(Math.Max(radius, 3));
        switch (_motion.Press)
        {
            case PressFx.Shade:
                Fill(dc, _main, r, radius, ellipse, strength * .55);
                Edge(dc, _mainLine, r, radius, ellipse, strength * 2.2);
                break;
            case PressFx.Sink:
                Fill(dc, _second, r, radius, ellipse, strength * .25);
                if (!ellipse && r.Width > 2 * inset)
                    Line(dc, _secondLine, r.Left + inset, r.Top + _line / 2, r.Right - inset, r.Top + _line / 2, strength);
                break;
            case PressFx.Indicator:
                Fill(dc, _second, r, radius, ellipse, strength * .35);
                Box(dc, _main, Bar(r, radius, ellipse, 1), strength * 2.5);
                break;
            case PressFx.Select:
                var selection = new Rect(r.X, r.Y, Px(r.Width * amount), r.Height);
                Fill(dc, _main, ellipse ? r : selection, Math.Min(radius, selection.Width / 2), ellipse, strength);
                break;
            case PressFx.Lock:
                Brackets(dc, r, strength * 2.5);
                break;
            case PressFx.Sparkle:
                Fill(dc, _sparkle, r, radius, ellipse, strength * .6);
                Edge(dc, _revealEdge, r, radius, ellipse, strength * 2.6);
                break;
            case PressFx.Ember:
                Fill(dc, _ember, r, radius, ellipse, strength * 1.5);
                break;
            case PressFx.Bevel:
                Fill(dc, _second, r, radius, ellipse, strength * .65);
                if (ellipse) Edge(dc, _boldLine, r, radius, true, strength);
                else
                {
                    double t = _line / 2;
                    Line(dc, _secondLine, r.Left + t, r.Top + t, r.Right - t, r.Top + t, strength * 2);
                    Line(dc, _secondLine, r.Left + t, r.Top + t, r.Left + t, r.Bottom - t, strength * 2);
                    Line(dc, _mainLine, r.Left + t, r.Bottom - t, r.Right - t, r.Bottom - t, strength * 2.4);
                    Line(dc, _mainLine, r.Right - t, r.Top + t, r.Right - t, r.Bottom - t, strength * 2.4);
                }
                break;
            case PressFx.Jelly:
                double release = PressHeld ? 0 : MotionCurve.Linear(now - _pressEnd, PressOut);
                double squash = amount * Math.Cos(8 * release);
                var jelly = r;
                jelly.Inflate(r.Width * .025 * squash, -r.Height * .035 * squash);
                Fill(dc, _sparkle, Grid(jelly), radius, ellipse, strength * 1.7);
                Edge(dc, _mainLine, Grid(jelly), radius, ellipse, strength * 2.4);
                break;
            case PressFx.Splash:
                Fill(dc, _main, r, radius, ellipse, strength * .35);
                double spread = PressHeld ? amount : 1 - MotionCurve.Linear(now - _pressEnd, PressOut);
                var wave = r;
                wave.Inflate(-r.Width * .22 * (1 - spread), -r.Height * .22 * (1 - spread));
                Edge(dc, _mainLine, Grid(wave), radius * spread, ellipse, strength * 2.6);
                break;
        }
    }

    private void DrawFocus(DrawingContext dc, FxMark mark, double amount)
    {
        var r = mark.Box;
        double radius = mark.Radius;
        bool ellipse = mark.Ellipse;
        switch (_motion.Focus)
        {
            case FocusFx.Ring:
                r.Inflate(Px(2), Px(2));
                Edge(dc, _boldLine, r, radius + 2, ellipse, .8 * amount);
                break;
            case FocusFx.Glow:
                for (int i = 1; i <= 3; i++)
                {
                    var ring = r;
                    ring.Inflate(Px(i), Px(i));
                    Edge(dc, _mainLine, ring, radius + i, ellipse, (i == 1 ? .5 : i == 2 ? .25 : .1) * amount);
                }
                break;
            case FocusFx.Brackets:
                Brackets(dc, r, amount);
                break;
            case FocusFx.Caret:
                double x = ellipse ? r.X + r.Width / 2 : r.Left + Px(Math.Max(radius, 2));
                Line(dc, _boldLine, x, r.Top + r.Height * .25, x, r.Bottom - r.Height * .25, amount);
                break;
        }
    }

    private void Brackets(DrawingContext dc, Rect r, double amount)
    {
        double length = Px(Math.Min(9, Math.Min(r.Width, r.Height) / 3));
        if (length <= 0) return;
        double t = _boldLine.Thickness / 2;
        Corner(r.Left + t, r.Top + t, 1, 1);
        Corner(r.Right - t, r.Top + t, -1, 1);
        Corner(r.Left + t, r.Bottom - t, 1, -1);
        Corner(r.Right - t, r.Bottom - t, -1, -1);

        void Corner(double x, double y, int dx, int dy)
        {
            Line(dc, _boldLine, x, y, x + length * dx, y, amount);
            Line(dc, _boldLine, x, y, x, y + length * dy, amount);
        }
    }
}
