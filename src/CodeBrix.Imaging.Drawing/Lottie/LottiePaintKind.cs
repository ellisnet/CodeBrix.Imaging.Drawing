namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>What a <see cref="LottiePaint"/> paints with.</summary>
public enum LottiePaintKind
{
    /// <summary>A solid colour (<see cref="LottieSolidPaint"/>).</summary>
    Solid = 0,

    /// <summary>A linear gradient (<see cref="LottieLinearGradient"/>).</summary>
    Linear = 1,

    /// <summary>A radial gradient (<see cref="LottieRadialGradient"/>).</summary>
    Radial = 2,
}
