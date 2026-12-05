using System.Numerics;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Paths;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>Strokes a path (the stroke is expanded in the path's own space, then transformed).</summary>
public sealed class LottieStrokeCommand : LottieDrawCommand
{
    internal LottieStrokeCommand(LottiePathElement[] elements, LottieAffine transform, LottieStroke stroke)
    {
        Elements = elements;
        TransformData = transform;
        Path = LottiePathMath.ToGeometry(elements);
        Transform = transform.ToMatrix();
        Stroke = stroke;
    }

    /// <inheritdoc />
    public override LottieDrawCommandKind Kind => LottieDrawCommandKind.Stroke;

    /// <summary>The geometry in its own coordinates.</summary>
    public PathGeometry Path { get; }

    /// <summary>The final transform.</summary>
    public Matrix3x2 Transform { get; }

    /// <summary>Width, caps, joins, dashes, paint and opacity.</summary>
    public LottieStroke Stroke { get; }

    internal LottiePathElement[] Elements { get; }

    internal LottieAffine TransformData { get; }

    internal LottieStrokeCommand WithOpacity(float opacity) => new LottieStrokeCommand(Elements, TransformData, Stroke.WithOpacity(opacity));
}
