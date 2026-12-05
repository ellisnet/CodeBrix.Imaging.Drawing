using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Planes;

namespace CodeBrix.Imaging.Drawing.Painting;

/// <summary>
/// Detail maps: where a painting needs small, careful strokes. A detail map is a plain
/// <see cref="DrawingPlane"/> of 0..1 (1 = the most detail) laid over a rectangle of calibrated
/// units. Make one from a picture's edges, from a layer's mask (a blurred
/// <c>session.ExportMask(layer, size)</c>: a face painted carefully), or combine them with the
/// planes' own arithmetic (<see cref="DrawingPlane.Max(DrawingPlane)"/>,
/// <see cref="DrawingPlane.Multiply(DrawingPlane)"/>, <see cref="DrawingPlane.GaussianBlur"/>).
/// <see cref="StrokeLayout.Fill"/> reads one to choose stroke sizes. Planning-time work: plain
/// float arithmetic in a fixed order (the planes' Gaussian blur aside), the same bits in both
/// packages.
/// </summary>
public static class DetailMap
{
    /// <summary>
    /// The edge strength of a picture, 0..1, at the picture's size: its luminance (Rec. 709 weights
    /// of the encoded channels, times alpha), the Sobel gradient's magnitude (the edge pixels
    /// repeated beyond the edges), blurred by <paramref name="smoothing"/> pixels, divided by its
    /// largest value (a flat picture gives 0 everywhere). Detail where forms change.
    /// </summary>
    /// <param name="picture">The picture.</param>
    /// <param name="smoothing">The blur, picture pixels (a Gaussian sigma; 0 = none).</param>
    /// <returns>A new plane of the picture's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="picture"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the smoothing is negative or not finite.</exception>
    public static DrawingPlane FromPictureEdges(DrawingPlaneImage picture, float smoothing)
        => FromPictureEdges(picture, new EdgeDetailOptions { Smoothing = smoothing });

    /// <summary>
    /// The edge strength of a picture, 0..1, as <see cref="FromPictureEdges(DrawingPlaneImage, float)"/>
    /// makes it, divided by the strength at a PERCENTILE of the picture's edges instead of by the
    /// largest (nearest rank among the values above 0), every value above it clamped to 1 - so a
    /// picture whose strongest edge stands far above the rest still gets detail along its
    /// mid-strength edges. A percentile of 1 is exactly <c>FromPictureEdges</c>.
    /// </summary>
    /// <param name="picture">The picture.</param>
    /// <param name="options">The smoothing and the full-detail percentile; or <c>null</c> for the defaults.</param>
    /// <returns>A new plane of the picture's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="picture"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the smoothing is negative or not finite, or the percentile is not above 0 and at most 1.</exception>
    public static DrawingPlane FromPictureEdges(DrawingPlaneImage picture, EdgeDetailOptions options)
    {
        if (picture == null) { throw new ArgumentNullException(nameof(picture)); }
        EdgeDetailOptions o = options ?? new EdgeDetailOptions();
        float smoothing = o.Smoothing, percentile = o.FullDetailPercentile;
        if (!Single.IsFinite(smoothing) || smoothing < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "The smoothing must be a finite number of pixels, 0 or more.");
        }
        if (!(percentile > 0f && percentile <= 1f))
        {
            throw new ArgumentOutOfRangeException(nameof(options),
                "The full-detail percentile must be above 0 and at most 1 (1 maps only the largest edge to full detail; 0.9 the strongest tenth of the edges).");
        }
        DrawingPlane luminance = PictureMeasures.Luminance(picture);
        PictureMeasures.Sobel(luminance, out float[] gx, out float[] gy);
        var magnitude = new float[gx.Length];
        for (int i = 0; i < magnitude.Length; i++) { magnitude[i] = Single.Hypot(gx[i], gy[i]); }
        var plane = new DrawingPlane(luminance.Width, luminance.Height, magnitude);
        if (smoothing > 0f) { plane.GaussianBlur(smoothing); }
        float full;
        if (percentile >= 1f)
        {
            full = 0f;
            foreach (float v in plane.Data) { full = MathF.Max(full, v); }
        }
        else
        {
            full = EdgePercentile(plane.Data, percentile);
        }
        if (full > 0f)
        {
            plane.Multiply(1f / full);
            plane.Clamp(0f, 1f);
        }
        else
        {
            plane.Fill(0f);
        }
        return plane;
    }

    /// <summary>
    /// A plane laid over <paramref name="destination"/>, sampled at a point: bilinear between pixel
    /// centres (the edge pixels' values held up to the rectangle's edge), 0 outside the rectangle
    /// (or for an empty rectangle).
    /// </summary>
    /// <param name="plane">The plane.</param>
    /// <param name="destination">Where the plane lies, calibrated units.</param>
    /// <param name="x">The x coordinate, calibrated units.</param>
    /// <param name="y">The y coordinate, calibrated units.</param>
    /// <returns>The value there.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="plane"/> is null.</exception>
    public static float Sample(DrawingPlane plane, RectangleF destination, float x, float y)
    {
        if (plane == null) { throw new ArgumentNullException(nameof(plane)); }
        if (!(destination.Width > 0f) || !(destination.Height > 0f)
            || !(x >= destination.X && x <= destination.Right && y >= destination.Y && y <= destination.Bottom))
        {
            return 0f;
        }
        return PictureMeasures.Bilinear(plane.Data, plane.Width, plane.Height, destination, x, y);
    }

    //The edge strength at a percentile (0 exclusive to 1) of the values above 0, nearest rank: the
    //  smallest value at least that share of them is at or below; 0 when no value is above 0
    internal static float EdgePercentile(float[] values, float percentile)
    {
        var edges = new List<float>();
        foreach (float v in values)
        {
            if (v > 0f) { edges.Add(v); }
        }
        if (edges.Count == 0) { return 0f; }
        edges.Sort();
        int rank = Math.Clamp((int)Math.Ceiling(percentile * (double)edges.Count), 1, edges.Count) - 1;
        return edges[rank];
    }
}
