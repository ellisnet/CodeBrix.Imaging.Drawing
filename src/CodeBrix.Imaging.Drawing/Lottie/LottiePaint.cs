namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// What a fill or a stroke of the draw list paints with: <see cref="LottieSolidPaint"/>,
/// <see cref="LottieLinearGradient"/> or <see cref="LottieRadialGradient"/>. Gradients are in the
/// painted path's own coordinates (padded at both ends). Immutable.
/// </summary>
public abstract class LottiePaint
{
    private protected LottiePaint()
    {
    }

    /// <summary>Which paint this is.</summary>
    public abstract LottiePaintKind Kind { get; }
}
