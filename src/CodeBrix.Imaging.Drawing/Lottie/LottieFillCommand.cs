using System.Numerics;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Paths;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>Fills a path (non-zero, or even-odd when the document asks for it).</summary>
public sealed class LottieFillCommand : LottieDrawCommand
{
    internal LottieFillCommand(LottiePathElement[] elements, LottieAffine transform, LottiePaint paint, float opacity, PathFillRule fillRule)
    {
        Elements = elements;
        TransformData = transform;
        Path = LottiePathMath.ToGeometry(elements, fillRule);
        Transform = transform.ToMatrix();
        Paint = paint;
        Opacity = opacity;
        FillRule = fillRule;
    }

    /// <inheritdoc />
    public override LottieDrawCommandKind Kind => LottieDrawCommandKind.Fill;

    /// <summary>The geometry in its own coordinates.</summary>
    public PathGeometry Path { get; }

    /// <summary>The final transform (a gradient is in the path's own coordinates, under it too).</summary>
    public Matrix3x2 Transform { get; }

    /// <summary>The paint.</summary>
    public LottiePaint Paint { get; }

    /// <summary>The opacity, 0..1 (1 for gradients: their opacity is in the stops).</summary>
    public float Opacity { get; }

    /// <summary>The fill rule.</summary>
    public PathFillRule FillRule { get; }

    internal LottiePathElement[] Elements { get; }

    internal LottieAffine TransformData { get; }

    internal LottieFillCommand WithOpacity(float opacity) => new LottieFillCommand(Elements, TransformData, Paint, opacity, FillRule);
}
