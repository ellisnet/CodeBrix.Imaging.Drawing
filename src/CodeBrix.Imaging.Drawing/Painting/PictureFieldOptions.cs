namespace CodeBrix.Imaging.Drawing.Painting;

/// <summary>The options of <see cref="DirectionField.FromPicture"/>.</summary>
public sealed class PictureFieldOptions
{
    /// <summary>
    /// The field's size in cells; or <c>null</c> (the default) for the picture's size. A smaller field
    /// is faster to make: the picture's luminance is resized to it (bilinear) before the gradients
    /// are taken.
    /// </summary>
    public Size? FieldSize { get; set; }

    /// <summary>How far the structure is smoothed, field cells (the Gaussian sigma of the structure tensor's blur; 0 = none). 3 by default.</summary>
    public float Smoothing { get; set; } = 3f;

    /// <summary>A copy.</summary>
    /// <returns>The copy.</returns>
    public PictureFieldOptions Clone() => new PictureFieldOptions { FieldSize = FieldSize, Smoothing = Smoothing };
}
