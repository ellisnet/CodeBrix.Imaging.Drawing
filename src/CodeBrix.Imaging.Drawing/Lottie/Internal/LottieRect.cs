using System;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//An axis-aligned rectangle (x0, y0) - (x1, y1) in double precision
internal readonly struct LottieRect : IEquatable<LottieRect>
{
    public readonly double X0;
    public readonly double Y0;
    public readonly double X1;
    public readonly double Y1;

    public LottieRect(double x0, double y0, double x1, double y1)
    {
        X0 = x0;
        Y0 = y0;
        X1 = x1;
        Y1 = y1;
    }

    public double Width => X1 - X0;

    public double Height => Y1 - Y0;

    public LottieRect Inflate(double dx, double dy) => new LottieRect(X0 - dx, Y0 - dy, X1 + dx, Y1 + dy);

    public RectangleF ToRectangleF() => new RectangleF((float)X0, (float)Y0, (float)(X1 - X0), (float)(Y1 - Y0));

    public bool Equals(LottieRect other) => X0 == other.X0 && Y0 == other.Y0 && X1 == other.X1 && Y1 == other.Y1;

    public override bool Equals(object obj) => obj is LottieRect other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(X0, Y0, X1, Y1);
}
