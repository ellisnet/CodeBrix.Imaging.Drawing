using System;
using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>A linear gradient from a start point to an end point (Lottie "s" and "e"), padded at both ends.</summary>
public sealed class LottieLinearGradient : LottiePaint
{
    /// <summary>Creates a linear gradient.</summary>
    /// <param name="start">The start point.</param>
    /// <param name="end">The end point.</param>
    /// <param name="stops">The stops.</param>
    public LottieLinearGradient(PointF start, PointF end, IReadOnlyList<LottieGradientStop> stops)
    {
        Start = start;
        End = end;
        Stops = stops ?? Array.Empty<LottieGradientStop>();
    }

    /// <inheritdoc />
    public override LottiePaintKind Kind => LottiePaintKind.Linear;

    /// <summary>The start point (Lottie "s").</summary>
    public PointF Start { get; }

    /// <summary>The end point (Lottie "e").</summary>
    public PointF End { get; }

    /// <summary>The stops.</summary>
    public IReadOnlyList<LottieGradientStop> Stops { get; }
}
