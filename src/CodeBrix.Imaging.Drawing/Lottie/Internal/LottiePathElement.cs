using System;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//One element of a path in double precision: MoveTo / LineTo (P1), QuadTo (P1 control, P2 end),
//  CurveTo (P1, P2 controls, P3 end), ClosePath
internal readonly struct LottiePathElement : IEquatable<LottiePathElement>
{
    public readonly LottiePathElementKind Kind;
    public readonly LottiePoint P1;
    public readonly LottiePoint P2;
    public readonly LottiePoint P3;

    private LottiePathElement(LottiePathElementKind kind, LottiePoint p1, LottiePoint p2, LottiePoint p3)
    {
        Kind = kind;
        P1 = p1;
        P2 = p2;
        P3 = p3;
    }

    public static LottiePathElement MoveTo(LottiePoint p) => new LottiePathElement(LottiePathElementKind.MoveTo, p, default, default);

    public static LottiePathElement LineTo(LottiePoint p) => new LottiePathElement(LottiePathElementKind.LineTo, p, default, default);

    public static LottiePathElement QuadTo(LottiePoint c, LottiePoint p) => new LottiePathElement(LottiePathElementKind.QuadTo, c, p, default);

    public static LottiePathElement CurveTo(LottiePoint c1, LottiePoint c2, LottiePoint p) => new LottiePathElement(LottiePathElementKind.CurveTo, c1, c2, p);

    public static LottiePathElement Close() => new LottiePathElement(LottiePathElementKind.ClosePath, default, default, default);

    //The element with every point mapped through a transform
    public LottiePathElement Transform(LottieAffine t) => Kind switch
    {
        LottiePathElementKind.MoveTo => MoveTo(t.Apply(P1)),
        LottiePathElementKind.LineTo => LineTo(t.Apply(P1)),
        LottiePathElementKind.QuadTo => QuadTo(t.Apply(P1), t.Apply(P2)),
        LottiePathElementKind.CurveTo => CurveTo(t.Apply(P1), t.Apply(P2), t.Apply(P3)),
        _ => this,
    };

    public bool Equals(LottiePathElement other) => Kind == other.Kind && P1.Equals(other.P1) && P2.Equals(other.P2) && P3.Equals(other.P3);

    public override bool Equals(object obj) => obj is LottiePathElement other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(Kind, P1, P2, P3);
}
