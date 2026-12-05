using System.Numerics;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Paths;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// Starts a clip: what follows until the matching pop shows only inside <see cref="Path"/> under
/// <see cref="Transform"/> (non-zero) - the composition's frame, a layer mask, an image's box.
/// </summary>
public sealed class LottieClipCommand : LottieDrawCommand
{
    internal LottieClipCommand(LottieArea area, LottieAffine transform)
    {
        AreaData = area;
        TransformData = transform;
        Path = LottiePathMath.ToGeometry(area.Elements);
        Rectangle = area.HasRect ? area.Rect.ToRectangleF() : null;
        Transform = transform.ToMatrix();
    }

    /// <inheritdoc />
    public override LottieDrawCommandKind Kind => LottieDrawCommandKind.PushClip;

    /// <summary>The clip's geometry in its own coordinates.</summary>
    public PathGeometry Path { get; }

    /// <summary>The clip as a rectangle when it is one.</summary>
    public RectangleF? Rectangle { get; }

    /// <summary>The clip's transform.</summary>
    public Matrix3x2 Transform { get; }

    internal LottieArea AreaData { get; }

    internal LottieAffine TransformData { get; }
}
