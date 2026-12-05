namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// The two noise functions of <see cref="DrawingFilterPrimitives.Turbulence"/> - the SVG
/// <c>feTurbulence</c> <c>type</c> values.
/// </summary>
public enum DrawingTurbulenceType
{
    /// <summary>
    /// The sum of the absolute values of the octaves: ridged, marble-like veins, aimed at 0..1
    /// (the SVG default).
    /// </summary>
    Turbulence = 0,

    /// <summary>
    /// The plain sum of the octaves, mapped from -1..1 to 0..1: soft, cloud-like noise centred on
    /// mid grey.
    /// </summary>
    FractalNoise = 1,
}
