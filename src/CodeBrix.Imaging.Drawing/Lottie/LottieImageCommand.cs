using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Lottie.Internal;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// "An image is wanted here": the image asset <see cref="AssetId"/> at <see cref="Opacity"/>, placed by
/// <see cref="GetImageTransform"/> once its pixels are known (a clip of the asset's authored box is
/// already around it when the asset gives one).
/// </summary>
public sealed class LottieImageCommand : LottieDrawCommand
{
    internal LottieImageCommand(string assetId, SizeF? size, LottieAffine transform, float opacity)
    {
        AssetId = assetId;
        Size = size;
        TransformData = transform;
        Transform = transform.ToMatrix();
        Opacity = opacity;
    }

    /// <inheritdoc />
    public override LottieDrawCommandKind Kind => LottieDrawCommandKind.Image;

    /// <summary>The asset's id.</summary>
    public string AssetId { get; }

    /// <summary>The asset's authored width and height, when it gives them.</summary>
    public SizeF? Size { get; }

    /// <summary>The final transform.</summary>
    public Matrix3x2 Transform { get; }

    /// <summary>The opacity, 0..1.</summary>
    public float Opacity { get; }

    internal LottieAffine TransformData { get; }

    /// <summary>
    /// The transform that maps a picture's pixels to the output: one pixel per unit when the asset has
    /// no authored size; otherwise the picture fitted inside the authored box, centred, keeping its
    /// proportions.
    /// </summary>
    /// <param name="pixelWidth">The picture's width in pixels.</param>
    /// <param name="pixelHeight">The picture's height in pixels.</param>
    /// <returns>The transform.</returns>
    public Matrix3x2 GetImageTransform(int pixelWidth, int pixelHeight) => ImageTransformData(pixelWidth, pixelHeight).ToMatrix();

    internal LottieAffine ImageTransformData(int pixelWidth, int pixelHeight)
    {
        double pw = pixelWidth;
        double ph = pixelHeight;
        if (Size is SizeF s && s.Width > 0f && s.Height > 0f && pw > 0d && ph > 0d)
        {
            double w = s.Width;
            double h = s.Height;
            double scale = Math.Min(w / pw, h / ph);
            return TransformData * LottieAffine.Translate((w - (pw * scale)) * 0.5d, (h - (ph * scale)) * 0.5d) * LottieAffine.Scale(scale);
        }
        return TransformData;
    }

    internal LottieImageCommand WithOpacity(float opacity) => new LottieImageCommand(AssetId, Size, TransformData, opacity);
}
