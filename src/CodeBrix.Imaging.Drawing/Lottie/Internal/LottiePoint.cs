using System;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//A point in double precision
internal readonly struct LottiePoint : IEquatable<LottiePoint>
{
    public readonly double X;
    public readonly double Y;

    public LottiePoint(double x, double y)
    {
        X = x;
        Y = y;
    }

    public LottiePoint Lerp(LottiePoint other, double t) => new LottiePoint(X + ((other.X - X) * t), Y + ((other.Y - Y) * t));

    public bool Equals(LottiePoint other) => X == other.X && Y == other.Y;

    public override bool Equals(object obj) => obj is LottiePoint other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(X, Y);
}
