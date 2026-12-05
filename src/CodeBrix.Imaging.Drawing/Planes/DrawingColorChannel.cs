namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// One channel of a colour image - which channel of the map
/// <see cref="DrawingFilterPrimitives.DisplacementMap"/> reads for each axis (the SVG
/// <c>xChannelSelector</c> and <c>yChannelSelector</c>).
/// </summary>
public enum DrawingColorChannel
{
    /// <summary>The alpha channel (the SVG default).</summary>
    A = 0,

    /// <summary>The red channel.</summary>
    R = 1,

    /// <summary>The green channel.</summary>
    G = 2,

    /// <summary>The blue channel.</summary>
    B = 3,
}
