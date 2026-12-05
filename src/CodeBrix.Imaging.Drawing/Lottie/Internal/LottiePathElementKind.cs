namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//The kind of one path element
internal enum LottiePathElementKind : byte
{
    MoveTo = 0,
    LineTo = 1,
    QuadTo = 2,
    CurveTo = 3,
    ClosePath = 4,
}
