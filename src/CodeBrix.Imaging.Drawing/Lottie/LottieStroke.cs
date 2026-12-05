using System;
using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// A stroke of the draw list: paint, opacity, width, caps, joins, miter limit and dashes - all in
/// the stroked path's own units (the command's transform scales them). Immutable.
/// </summary>
public sealed class LottieStroke
{
    /// <summary>Creates a stroke.</summary>
    /// <param name="paint">The paint.</param>
    /// <param name="opacity">The opacity, 0..1 (1 for gradients: their opacity is in the stops).</param>
    /// <param name="width">The width.</param>
    /// <param name="cap">The caps.</param>
    /// <param name="join">The joins.</param>
    /// <param name="miterLimit">The miter limit.</param>
    /// <param name="dashPattern">Dash and gap lengths, alternating (an even count); or <c>null</c> for a solid stroke.</param>
    /// <param name="dashOffset">How far into the pattern the stroke starts.</param>
    public LottieStroke(LottiePaint paint, float opacity, float width, LottieLineCap cap, LottieLineJoin join, float miterLimit,
        IReadOnlyList<float> dashPattern = null, float dashOffset = 0f)
    {
        Paint = paint ?? throw new ArgumentNullException(nameof(paint));
        Opacity = opacity;
        Width = width;
        Cap = cap;
        Join = join;
        MiterLimit = miterLimit;
        DashPattern = dashPattern;
        DashOffset = dashOffset;
    }

    /// <summary>The paint.</summary>
    public LottiePaint Paint { get; }

    /// <summary>The opacity, 0..1.</summary>
    public float Opacity { get; }

    /// <summary>The width.</summary>
    public float Width { get; }

    /// <summary>The caps.</summary>
    public LottieLineCap Cap { get; }

    /// <summary>The joins.</summary>
    public LottieLineJoin Join { get; }

    /// <summary>The miter limit.</summary>
    public float MiterLimit { get; }

    /// <summary>Dash and gap lengths, alternating; <c>null</c> for a solid stroke.</summary>
    public IReadOnlyList<float> DashPattern { get; }

    /// <summary>How far into the dash pattern the stroke starts.</summary>
    public float DashOffset { get; }

    //How far the stroke can reach beyond its path, in its own units
    internal float Reach
    {
        get
        {
            double factor = Join == LottieLineJoin.Miter ? Math.Max(MiterLimit, Math.Sqrt(2d)) : Math.Sqrt(2d);
            return (float)(Width * 0.5d * factor);
        }
    }

    internal LottieStroke WithOpacity(float opacity) => new LottieStroke(Paint, opacity, Width, Cap, Join, MiterLimit, DashPattern, DashOffset);
}
