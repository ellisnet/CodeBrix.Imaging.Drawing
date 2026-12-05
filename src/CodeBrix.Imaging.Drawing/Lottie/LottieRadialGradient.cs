using System;
using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// A radial gradient: a circle about <see cref="Center"/> (Lottie "s") whose radius is the distance
/// from the start point to the end point, padded beyond it. A highlight (focal point) is not drawn.
/// </summary>
public sealed class LottieRadialGradient : LottiePaint
{
    /// <summary>Creates a radial gradient.</summary>
    /// <param name="center">The centre.</param>
    /// <param name="radius">The radius.</param>
    /// <param name="stops">The stops.</param>
    public LottieRadialGradient(PointF center, float radius, IReadOnlyList<LottieGradientStop> stops)
    {
        Center = center;
        Radius = radius;
        Stops = stops ?? Array.Empty<LottieGradientStop>();
    }

    /// <inheritdoc />
    public override LottiePaintKind Kind => LottiePaintKind.Radial;

    /// <summary>The centre.</summary>
    public PointF Center { get; }

    /// <summary>The radius.</summary>
    public float Radius { get; }

    /// <summary>The stops.</summary>
    public IReadOnlyList<LottieGradientStop> Stops { get; }
}
