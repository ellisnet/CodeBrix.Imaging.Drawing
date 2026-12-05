using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Paths;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//Path arithmetic in double precision: segments, arc lengths, cutting, bounds, conversion to the
//  library's path type (shared managed code: the same bits in both packages)
internal static class LottiePathMath
{
    //Gauss-Legendre nodes and weights (8 points on [-1, 1])
    private static readonly double[] GaussX =
    {
        -0.9602898564975363, -0.7966664774136267, -0.5255324099163290, -0.1834346424956498,
        0.1834346424956498, 0.5255324099163290, 0.7966664774136267, 0.9602898564975363,
    };

    private static readonly double[] GaussW =
    {
        0.1012285362903763, 0.2223810344533745, 0.3137066458778873, 0.3626837833783620,
        0.3626837833783620, 0.3137066458778873, 0.2223810344533745, 0.1012285362903763,
    };

    //The segments of a path (a ClosePath back to the subpath's start adds a line when it moves)
    public static List<LottieSegment> Segments(IReadOnlyList<LottiePathElement> elements)
    {
        var segments = new List<LottieSegment>();
        LottiePoint start = default;
        LottiePoint last = default;
        foreach (LottiePathElement e in elements)
        {
            switch (e.Kind)
            {
                case LottiePathElementKind.MoveTo:
                    start = e.P1;
                    last = e.P1;
                    break;
                case LottiePathElementKind.LineTo:
                    segments.Add(new LottieSegment(1, last, e.P1, default, default));
                    last = e.P1;
                    break;
                case LottiePathElementKind.QuadTo:
                    segments.Add(new LottieSegment(2, last, e.P1, e.P2, default));
                    last = e.P2;
                    break;
                case LottiePathElementKind.CurveTo:
                    segments.Add(new LottieSegment(3, last, e.P1, e.P2, e.P3));
                    last = e.P3;
                    break;
                case LottiePathElementKind.ClosePath:
                    if (!last.Equals(start)) { segments.Add(new LottieSegment(1, last, start, default, default)); }
                    last = start;
                    break;
            }
        }
        return segments;
    }

    //The speed |B'(t)| of a segment
    private static double Speed(in LottieSegment s, double t)
    {
        double dx;
        double dy;
        switch (s.Degree)
        {
            case 1:
                dx = s.P1.X - s.P0.X;
                dy = s.P1.Y - s.P0.Y;
                break;
            case 2:
            {
                double u = 1d - t;
                dx = 2d * ((u * (s.P1.X - s.P0.X)) + (t * (s.P2.X - s.P1.X)));
                dy = 2d * ((u * (s.P1.Y - s.P0.Y)) + (t * (s.P2.Y - s.P1.Y)));
                break;
            }
            default:
            {
                double u = 1d - t;
                dx = 3d * ((u * u * (s.P1.X - s.P0.X)) + (2d * u * t * (s.P2.X - s.P1.X)) + (t * t * (s.P3.X - s.P2.X)));
                dy = 3d * ((u * u * (s.P1.Y - s.P0.Y)) + (2d * u * t * (s.P2.Y - s.P1.Y)) + (t * t * (s.P3.Y - s.P2.Y)));
                break;
            }
        }
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double Gauss(in LottieSegment s, double t0, double t1)
    {
        double half = (t1 - t0) * 0.5d;
        double mid = (t1 + t0) * 0.5d;
        double sum = 0d;
        for (int i = 0; i < GaussX.Length; i++)
        {
            sum += GaussW[i] * Speed(s, mid + (half * GaussX[i]));
        }
        return sum * half;
    }

    //The arc length of a segment between two parameters (adaptive Gauss-Legendre)
    public static double ArcLength(in LottieSegment s, double t0 = 0d, double t1 = 1d)
    {
        if (s.Degree == 1)
        {
            double dx = s.P1.X - s.P0.X;
            double dy = s.P1.Y - s.P0.Y;
            return Math.Sqrt((dx * dx) + (dy * dy)) * (t1 - t0);
        }
        return Adaptive(s, t0, t1, Gauss(s, t0, t1), 0);
    }

    private static double Adaptive(in LottieSegment s, double t0, double t1, double whole, int depth)
    {
        double mid = (t0 + t1) * 0.5d;
        double left = Gauss(s, t0, mid);
        double right = Gauss(s, mid, t1);
        double both = left + right;
        if (depth >= 12 || Math.Abs(both - whole) <= 1e-10 * Math.Max(1d, Math.Abs(both)))
        {
            return both;
        }
        return Adaptive(s, t0, mid, left, depth + 1) + Adaptive(s, mid, t1, right, depth + 1);
    }

    //The parameter at which the arc length from the start reaches a length (clamped to the segment)
    public static double InverseArcLength(in LottieSegment s, double length)
    {
        if (length <= 0d) { return 0d; }
        double total = ArcLength(s);
        if (length >= total) { return 1d; }
        if (s.Degree == 1) { return length / total; }
        double low = 0d;
        double high = 1d;
        double t = length / total;
        for (int i = 0; i < 60; i++)
        {
            double f = ArcLength(s, 0d, t) - length;
            if (Math.Abs(f) <= 1e-9) { break; }
            if (f > 0d) { high = t; } else { low = t; }
            double speed = Speed(s, t);
            double next = speed > 0d ? t - (f / speed) : double.NaN;
            t = next > low && next < high ? next : (low + high) * 0.5d;
            if (high - low <= 1e-15) { break; }
        }
        return t;
    }

    //The part of a segment between two parameters
    public static LottieSegment Subsegment(in LottieSegment s, double t0, double t1)
    {
        switch (s.Degree)
        {
            case 1:
                return new LottieSegment(1, s.P0.Lerp(s.P1, t0), s.P0.Lerp(s.P1, t1), default, default);
            case 2:
            {
                LottiePoint a = QuadAt(s, t0);
                LottiePoint b = QuadAt(s, t1);
                //The control point of the cut: the tangent lines' meeting point
                LottiePoint c = QuadControl(s, t0, t1);
                return new LottieSegment(2, a, c, b, default);
            }
            default:
            {
                LottiePoint a = CubicAt(s, t0);
                LottiePoint d = CubicAt(s, t1);
                double scale = (t1 - t0) / 3d;
                LottiePoint da = CubicDerivative(s, t0);
                LottiePoint dd = CubicDerivative(s, t1);
                var b = new LottiePoint(a.X + (da.X * scale), a.Y + (da.Y * scale));
                var c = new LottiePoint(d.X - (dd.X * scale), d.Y - (dd.Y * scale));
                return new LottieSegment(3, a, b, c, d);
            }
        }
    }

    private static LottiePoint QuadAt(in LottieSegment s, double t)
    {
        double u = 1d - t;
        return new LottiePoint((u * u * s.P0.X) + (2d * u * t * s.P1.X) + (t * t * s.P2.X), (u * u * s.P0.Y) + (2d * u * t * s.P1.Y) + (t * t * s.P2.Y));
    }

    private static LottiePoint QuadControl(in LottieSegment s, double t0, double t1)
    {
        //A quadratic cut keeps its shape: control = B(t0) + (t1 - t0) / 2 * B'(t0)
        LottiePoint a = QuadAt(s, t0);
        double u = 1d - t0;
        double dx = 2d * ((u * (s.P1.X - s.P0.X)) + (t0 * (s.P2.X - s.P1.X)));
        double dy = 2d * ((u * (s.P1.Y - s.P0.Y)) + (t0 * (s.P2.Y - s.P1.Y)));
        double h = (t1 - t0) * 0.5d;
        return new LottiePoint(a.X + (dx * h), a.Y + (dy * h));
    }

    private static LottiePoint CubicAt(in LottieSegment s, double t)
    {
        double u = 1d - t;
        double a = u * u * u;
        double b = 3d * u * u * t;
        double c = 3d * u * t * t;
        double d = t * t * t;
        return new LottiePoint((a * s.P0.X) + (b * s.P1.X) + (c * s.P2.X) + (d * s.P3.X), (a * s.P0.Y) + (b * s.P1.Y) + (c * s.P2.Y) + (d * s.P3.Y));
    }

    private static LottiePoint CubicDerivative(in LottieSegment s, double t)
    {
        double u = 1d - t;
        return new LottiePoint(
            3d * ((u * u * (s.P1.X - s.P0.X)) + (2d * u * t * (s.P2.X - s.P1.X)) + (t * t * (s.P3.X - s.P2.X))),
            3d * ((u * u * (s.P1.Y - s.P0.Y)) + (2d * u * t * (s.P2.Y - s.P1.Y)) + (t * t * (s.P3.Y - s.P2.Y))));
    }

    //The box of a path's points (end points and control points)
    public static LottieRect ControlBounds(IReadOnlyList<LottiePathElement> elements)
    {
        double x0 = double.PositiveInfinity, y0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y1 = double.NegativeInfinity;
        void Add(LottiePoint p)
        {
            if (p.X < x0) { x0 = p.X; }
            if (p.Y < y0) { y0 = p.Y; }
            if (p.X > x1) { x1 = p.X; }
            if (p.Y > y1) { y1 = p.Y; }
        }
        foreach (LottiePathElement e in elements)
        {
            switch (e.Kind)
            {
                case LottiePathElementKind.MoveTo:
                case LottiePathElementKind.LineTo:
                    Add(e.P1);
                    break;
                case LottiePathElementKind.QuadTo:
                    Add(e.P1);
                    Add(e.P2);
                    break;
                case LottiePathElementKind.CurveTo:
                    Add(e.P1);
                    Add(e.P2);
                    Add(e.P3);
                    break;
            }
        }
        return double.IsInfinity(x0) ? new LottieRect(0d, 0d, 0d, 0d) : new LottieRect(x0, y0, x1, y1);
    }

    //Whether every point of a path is a finite number
    public static bool IsFinite(IReadOnlyList<LottiePathElement> elements)
    {
        foreach (LottiePathElement e in elements)
        {
            if (!double.IsFinite(e.P1.X) || !double.IsFinite(e.P1.Y) || !double.IsFinite(e.P2.X) || !double.IsFinite(e.P2.Y)
                || !double.IsFinite(e.P3.X) || !double.IsFinite(e.P3.Y)) { return false; }
        }
        return true;
    }

    //The elements as the library's path geometry (single precision)
    public static PathGeometry ToGeometry(IReadOnlyList<LottiePathElement> elements, PathFillRule fillRule = PathFillRule.NonZero)
    {
        var builder = new PathGeometryBuilder { FillRule = fillRule };
        bool open = false;
        LottiePoint start = default;
        bool hasStart = false;
        void Begin(LottiePoint fallback)
        {
            if (open) { return; }
            builder.MoveTo(P(hasStart ? start : fallback));
            open = true;
        }
        foreach (LottiePathElement e in elements)
        {
            switch (e.Kind)
            {
                case LottiePathElementKind.MoveTo:
                    builder.MoveTo(P(e.P1));
                    open = true;
                    start = e.P1;
                    hasStart = true;
                    break;
                case LottiePathElementKind.LineTo:
                    Begin(e.P1);
                    builder.LineTo(P(e.P1));
                    break;
                case LottiePathElementKind.QuadTo:
                    Begin(e.P1);
                    builder.QuadraticTo(P(e.P1), P(e.P2));
                    break;
                case LottiePathElementKind.CurveTo:
                    Begin(e.P1);
                    builder.CubicTo(P(e.P1), P(e.P2), P(e.P3));
                    break;
                case LottiePathElementKind.ClosePath:
                    if (open) { builder.Close(); }
                    open = false;
                    break;
            }
        }
        return builder.Build();
    }

    private static PointF P(LottiePoint p) => new PointF((float)p.X, (float)p.Y);

    //A rectangle's path (clockwise in a y-down space from its top-left corner)
    public static LottiePathElement[] RectPath(LottieRect r) => new[]
    {
        LottiePathElement.MoveTo(new LottiePoint(r.X0, r.Y0)),
        LottiePathElement.LineTo(new LottiePoint(r.X1, r.Y0)),
        LottiePathElement.LineTo(new LottiePoint(r.X1, r.Y1)),
        LottiePathElement.LineTo(new LottiePoint(r.X0, r.Y1)),
        LottiePathElement.Close(),
    };
}
