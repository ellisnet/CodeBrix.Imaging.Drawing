namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// What <see cref="DrawingFilterPrimitives.Morphology"/> does to an image - the SVG
/// <c>feMorphology</c> operators.
/// </summary>
public enum DrawingMorphologyOperator
{
    /// <summary>
    /// Thins: every channel becomes the smallest premultiplied value in the rectangle around the
    /// pixel (the SVG default).
    /// </summary>
    Erode = 0,

    /// <summary>
    /// Fattens: every channel becomes the largest premultiplied value in the rectangle around the
    /// pixel.
    /// </summary>
    Dilate = 1,
}
