namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//One segment of a path (a line, a quadratic or a cubic), for measuring and cutting
internal readonly struct LottieSegment
{
    public readonly int Degree;
    public readonly LottiePoint P0;
    public readonly LottiePoint P1;
    public readonly LottiePoint P2;
    public readonly LottiePoint P3;

    public LottieSegment(int degree, LottiePoint p0, LottiePoint p1, LottiePoint p2, LottiePoint p3)
    {
        Degree = degree;
        P0 = p0;
        P1 = p1;
        P2 = p2;
        P3 = p3;
    }

    public LottiePoint Start => P0;

    public LottiePoint End => Degree switch
    {
        1 => P1,
        2 => P2,
        _ => P3,
    };
}
