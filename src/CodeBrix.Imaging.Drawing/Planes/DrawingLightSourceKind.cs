namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// The three kinds of <see cref="DrawingLightSource"/> - the SVG <c>feDistantLight</c>,
/// <c>fePointLight</c> and <c>feSpotLight</c> elements.
/// </summary>
public enum DrawingLightSourceKind
{
    /// <summary>An infinitely distant light: the same direction at every pixel.</summary>
    Distant = 0,

    /// <summary>A light at a position, shining in every direction.</summary>
    Point = 1,

    /// <summary>A light at a position, shining towards a point within an optional cone.</summary>
    Spot = 2,
}
