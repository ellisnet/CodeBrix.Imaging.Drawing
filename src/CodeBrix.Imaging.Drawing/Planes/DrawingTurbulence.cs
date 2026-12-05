namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// The settings of <see cref="DrawingFilterPrimitives.Turbulence"/> - the attributes of the SVG
/// <c>feTurbulence</c> filter primitive. Frequencies, the seed and the stitching tile are in the
/// noise's own (user) units; the call maps pixels into them.
/// </summary>
public sealed class DrawingTurbulence
{
    /// <summary>Which noise function: turbulence (the default) or fractal noise.</summary>
    public DrawingTurbulenceType Type { get; set; }

    /// <summary>The base frequency along x, in cycles per user unit (0 or more; the SVG default is 0).</summary>
    public double BaseFrequencyX { get; set; }

    /// <summary>The base frequency along y, in cycles per user unit (0 or more).</summary>
    public double BaseFrequencyY { get; set; }

    /// <summary>
    /// How many octaves are summed, each at twice the frequency and half the weight of the one
    /// before (the SVG default is 1; 0 gives an image of zeros).
    /// </summary>
    public int NumOctaves { get; set; } = 1;

    /// <summary>
    /// The seed of the pseudo-random lattice; truncated towards zero before use, as the SVG
    /// specification requires (so 2.9 and 2 give the same noise).
    /// </summary>
    public double Seed { get; set; }

    /// <summary>
    /// Whether the noise is made to tile seamlessly across <see cref="Tile"/>: the base
    /// frequencies are nudged so the tile holds a whole number of lattice cells, and the lattice
    /// wraps at the tile's right and bottom edges.
    /// </summary>
    public bool StitchTiles { get; set; }

    /// <summary>
    /// The tile <see cref="StitchTiles"/> refers to, in user units - for SVG, the primitive's
    /// filter primitive subregion. Not used when <see cref="StitchTiles"/> is false.
    /// </summary>
    public RectangleF Tile { get; set; }
}
