using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//An area a group or a clip is limited to: a rectangle (when it is one) and its path
internal sealed class LottieArea
{
    public bool HasRect;
    public LottieRect Rect;
    public LottiePathElement[] Elements;

    public static LottieArea FromRect(LottieRect rect) => new LottieArea { HasRect = true, Rect = rect, Elements = LottiePathMath.RectPath(rect) };

    public static LottieArea FromPath(List<LottiePathElement> elements) => new LottieArea { Elements = elements.ToArray() };
}
