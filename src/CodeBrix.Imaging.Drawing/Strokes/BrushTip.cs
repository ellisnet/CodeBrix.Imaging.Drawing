using System;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Planes;

namespace CodeBrix.Imaging.Drawing.Strokes;

/// <summary>
/// One brush mark - YOUR picture (the library ships none): how much paint it lays (and, for a
/// surface finish, how thick), measured ALONG the stroke (x: from the first tip to the last) and
/// ACROSS it (y: from the left of the direction of travel to its right), stretched over the stroke's
/// whole length and width (it does not repeat). Values are 0..1. Put tips together in a
/// <see cref="BrushTips"/>.
/// </summary>
public sealed class BrushTip
{
    /// <summary>A tip from planes: the coverage and, optionally, the height (any sizes: both are resampled to the tips' size by <see cref="BrushTips"/>).</summary>
    /// <param name="coverage">How much paint, 0..1 (multiplies the stroke's alpha).</param>
    /// <param name="height">How thick the paint lies, 0..1; or <c>null</c> for flat (as thick as it covers, stored as 1).</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="coverage"/> is null.</exception>
    public BrushTip(DrawingPlane coverage, DrawingPlane height = null)
    {
        Coverage = coverage ?? throw new ArgumentNullException(nameof(coverage));
        Height = height;
    }

    /// <summary>How much paint, 0..1 (multiplies the stroke's alpha).</summary>
    public DrawingPlane Coverage { get; }

    /// <summary>How thick the paint lies, 0..1 (read by a surface finish); <c>null</c> for flat.</summary>
    public DrawingPlane Height { get; }

    /// <summary>
    /// A tip from a picture: the coverage is the picture's ALPHA (byte / 255), and with
    /// <paramref name="heightFromLuminance"/> the height is its luminance (Rec. 709 weights of the
    /// sRGB-encoded channels, divided by 255; dark = thin), otherwise flat. The picture's rows run along
    /// the stroke left to right, its columns across it top (left of travel) to bottom.
    /// </summary>
    /// <param name="picture">The picture.</param>
    /// <param name="heightFromLuminance">True to take the height from the luminance.</param>
    /// <returns>The tip.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="picture"/> is null.</exception>
    public static BrushTip FromImage(ImageSource picture, bool heightFromLuminance)
    {
        if (picture == null) { throw new ArgumentNullException(nameof(picture)); }
        int w = picture.Width, h = picture.Height;
        byte[] rgba = picture.ToRgba();
        var coverage = new float[w * h];
        float[] height = heightFromLuminance ? new float[w * h] : null;
        for (int i = 0, o = 0; i < coverage.Length; i++, o += 4)
        {
            coverage[i] = rgba[o + 3] / 255f;
            if (height != null) { height[i] = ((0.2126f * rgba[o]) + (0.7152f * rgba[o + 1]) + (0.0722f * rgba[o + 2])) / 255f; }
        }
        return new BrushTip(new DrawingPlane(w, h, coverage), height == null ? null : new DrawingPlane(w, h, height));
    }
}
