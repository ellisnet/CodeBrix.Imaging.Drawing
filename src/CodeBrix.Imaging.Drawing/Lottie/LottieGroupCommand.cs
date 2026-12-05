using System.Numerics;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Paths;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// Starts a group drawn offscreen and composited with <see cref="BlendMode"/> at <see cref="Alpha"/>,
/// limited to <see cref="Area"/> under <see cref="Transform"/>: a repeater copy's fade, a track matte's
/// two groups, a top-level layer's blend mode.
/// </summary>
public sealed class LottieGroupCommand : LottieDrawCommand
{
    internal LottieGroupCommand(float alpha, LottieBlendMode blendMode, LottieArea area, LottieAffine transform)
    {
        Alpha = alpha;
        BlendMode = blendMode;
        AreaData = area;
        TransformData = transform;
        Area = LottiePathMath.ToGeometry(area.Elements);
        AreaRectangle = area.HasRect ? area.Rect.ToRectangleF() : null;
        Transform = transform.ToMatrix();
    }

    /// <inheritdoc />
    public override LottieDrawCommandKind Kind => LottieDrawCommandKind.PushGroup;

    /// <summary>The group's opacity, 0..1.</summary>
    public float Alpha { get; }

    /// <summary>How the group is composited.</summary>
    public LottieBlendMode BlendMode { get; }

    /// <summary>The area the group is limited to, in its own coordinates.</summary>
    public PathGeometry Area { get; }

    /// <summary>The area as a rectangle when it is one.</summary>
    public RectangleF? AreaRectangle { get; }

    /// <summary>The transform of the area.</summary>
    public Matrix3x2 Transform { get; }

    internal LottieArea AreaData { get; }

    internal LottieAffine TransformData { get; }
}
