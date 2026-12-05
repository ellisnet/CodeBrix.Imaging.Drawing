using System;
using System.Numerics;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//A 2D affine transform in double precision, in the coefficient order [a b c d e f]:
//  x' = a x + c y + e, y' = b x + d y + f. A * B applies B first (the reference crate's rule)
internal readonly struct LottieAffine : IEquatable<LottieAffine>
{
    public readonly double A;
    public readonly double B;
    public readonly double C;
    public readonly double D;
    public readonly double E;
    public readonly double F;

    public LottieAffine(double a, double b, double c, double d, double e, double f)
    {
        A = a;
        B = b;
        C = c;
        D = d;
        E = e;
        F = f;
    }

    public static readonly LottieAffine Identity = new LottieAffine(1d, 0d, 0d, 1d, 0d, 0d);

    public static LottieAffine Translate(double x, double y) => new LottieAffine(1d, 0d, 0d, 1d, x, y);

    public static LottieAffine Scale(double s) => new LottieAffine(s, 0d, 0d, s, 0d, 0d);

    public static LottieAffine Scale(double sx, double sy) => new LottieAffine(sx, 0d, 0d, sy, 0d, 0d);

    public static LottieAffine Rotate(double radians)
    {
        double s = Math.Sin(radians);
        double c = Math.Cos(radians);
        return new LottieAffine(c, s, -s, c, 0d, 0d);
    }

    public static LottieAffine Skew(double kx, double ky) => new LottieAffine(1d, ky, kx, 1d, 0d, 0d);

    public static LottieAffine operator *(LottieAffine x, LottieAffine y) => new LottieAffine(
        (x.A * y.A) + (x.C * y.B),
        (x.B * y.A) + (x.D * y.B),
        (x.A * y.C) + (x.C * y.D),
        (x.B * y.C) + (x.D * y.D),
        (x.A * y.E) + (x.C * y.F) + x.E,
        (x.B * y.E) + (x.D * y.F) + x.F);

    public LottiePoint Apply(LottiePoint p) => new LottiePoint((A * p.X) + (C * p.Y) + E, (B * p.X) + (D * p.Y) + F);

    public double Determinant => (A * D) - (B * C);

    public bool IsFinite => double.IsFinite(A) && double.IsFinite(B) && double.IsFinite(C) && double.IsFinite(D)
        && double.IsFinite(E) && double.IsFinite(F);

    public LottieAffine Inverse()
    {
        double invDet = 1d / Determinant;
        return new LottieAffine(
            invDet * D,
            -invDet * B,
            -invDet * C,
            invDet * A,
            invDet * ((C * F) - (D * E)),
            invDet * ((B * E) - (A * F)));
    }

    //The axis-aligned box of a rectangle's four corners mapped through the transform
    public LottieRect TransformRectBounds(LottieRect r)
    {
        LottiePoint p0 = Apply(new LottiePoint(r.X0, r.Y0));
        LottiePoint p1 = Apply(new LottiePoint(r.X1, r.Y0));
        LottiePoint p2 = Apply(new LottiePoint(r.X0, r.Y1));
        LottiePoint p3 = Apply(new LottiePoint(r.X1, r.Y1));
        return new LottieRect(
            Math.Min(Math.Min(p0.X, p1.X), Math.Min(p2.X, p3.X)),
            Math.Min(Math.Min(p0.Y, p1.Y), Math.Min(p2.Y, p3.Y)),
            Math.Max(Math.Max(p0.X, p1.X), Math.Max(p2.X, p3.X)),
            Math.Max(Math.Max(p0.Y, p1.Y), Math.Max(p2.Y, p3.Y)));
    }

    //The transform as the library's single-precision matrix (row vectors)
    public Matrix3x2 ToMatrix() => new Matrix3x2((float)A, (float)B, (float)C, (float)D, (float)E, (float)F);

    public bool Equals(LottieAffine other) => A == other.A && B == other.B && C == other.C && D == other.D && E == other.E && F == other.F;

    public override bool Equals(object obj) => obj is LottieAffine other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(A, B, C, D, E, F);

    public static bool operator ==(LottieAffine x, LottieAffine y) => x.Equals(y);

    public static bool operator !=(LottieAffine x, LottieAffine y) => !x.Equals(y);
}
