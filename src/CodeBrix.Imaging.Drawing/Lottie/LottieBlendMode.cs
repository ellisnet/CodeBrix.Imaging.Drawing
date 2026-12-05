namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// How a group of the draw list (<see cref="LottieGroupCommand"/>) is composited onto what was drawn
/// before it inside its parent group. <see cref="Normal"/> is source-over. The sixteen mix modes are
/// a top-level layer's "bm" (Lottie numbers 1 to 15, the same numbers here); <see cref="Add"/> is
/// Lottie's "add" (16, linear dodge). <see cref="SourceIn"/> and <see cref="SourceOut"/> are what a
/// track matte asks for: the group's content kept only where (or only where not) the matte drawn
/// just before it covers.
/// </summary>
public enum LottieBlendMode
{
    /// <summary>Source-over (Lottie 0).</summary>
    Normal = 0,

    /// <summary>Lottie 1.</summary>
    Multiply = 1,

    /// <summary>Lottie 2.</summary>
    Screen = 2,

    /// <summary>Lottie 3.</summary>
    Overlay = 3,

    /// <summary>Lottie 4.</summary>
    Darken = 4,

    /// <summary>Lottie 5.</summary>
    Lighten = 5,

    /// <summary>Lottie 6.</summary>
    ColorDodge = 6,

    /// <summary>Lottie 7.</summary>
    ColorBurn = 7,

    /// <summary>Lottie 8.</summary>
    HardLight = 8,

    /// <summary>Lottie 9.</summary>
    SoftLight = 9,

    /// <summary>Lottie 10.</summary>
    Difference = 10,

    /// <summary>Lottie 11.</summary>
    Exclusion = 11,

    /// <summary>Lottie 12.</summary>
    Hue = 12,

    /// <summary>Lottie 13.</summary>
    Saturation = 13,

    /// <summary>Lottie 14.</summary>
    Color = 14,

    /// <summary>Lottie 15.</summary>
    Luminosity = 15,

    /// <summary>Lottie 16 ("add", linear dodge): source plus destination, clamped.</summary>
    Add = 16,

    /// <summary>A track matte (alpha, and luma drawn as alpha): the content where the matte covers.</summary>
    SourceIn = 17,

    /// <summary>An inverted track matte: the content where the matte does not cover.</summary>
    SourceOut = 18,
}
