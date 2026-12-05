namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// How <see cref="DrawingFilterPrimitives.ConvolveMatrix"/> extends the image past its edges when
/// the kernel reaches beyond them - the SVG <c>edgeMode</c> values.
/// </summary>
public enum DrawingEdgeMode
{
    /// <summary>The nearest edge pixel is repeated outwards (the SVG default).</summary>
    Duplicate = 0,

    /// <summary>The image wraps around: the opposite edge continues it.</summary>
    Wrap = 1,

    /// <summary>Everything outside the image is transparent black.</summary>
    None = 2,
}
