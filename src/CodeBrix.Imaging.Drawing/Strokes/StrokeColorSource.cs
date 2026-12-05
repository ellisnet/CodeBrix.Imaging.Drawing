using System;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Planes;

namespace CodeBrix.Imaging.Drawing.Strokes;

/// <summary>
/// The picture a stroke set picks its colours from (<see cref="StrokePickup"/>): a COPY of straight,
/// sRGB-encoded RGBA pixels taken when the source is made - from a picture, a plane image, raw bytes,
/// or ANOTHER SESSION'S rendered frame. A source never changes afterwards: for colours that follow a
/// changing picture (a painted version of a moving scene), make a new source for each frame and give
/// the shape a pickup with it. Immutable and safe to share.
/// </summary>
public sealed class StrokeColorSource
{
    //Straight RGBA, encoded, row-major (values are clamped to 0..1 where they are read)
    private readonly float[] _rgba;

    private StrokeColorSource(float[] rgba, int width, int height)
    {
        _rgba = rgba;
        Width = width;
        Height = height;
    }

    /// <summary>The source's width, pixels.</summary>
    public int Width { get; }

    /// <summary>The source's height, pixels.</summary>
    public int Height { get; }

    /// <summary>The pixels of a picture (straight alpha; each channel byte / 255).</summary>
    /// <param name="picture">The picture.</param>
    /// <returns>The source.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="picture"/> is null.</exception>
    public static StrokeColorSource FromImage(ImageSource picture)
    {
        if (picture == null) { throw new ArgumentNullException(nameof(picture)); }
        return FromRgba(picture.ToRgba(), picture.Width, picture.Height);
    }

    /// <summary>The pixels of a plane image (straight alpha, encoded channels; values outside 0..1 are clamped when read).</summary>
    /// <param name="image">The image.</param>
    /// <returns>The source.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="image"/> is null.</exception>
    public static StrokeColorSource FromPlaneImage(DrawingPlaneImage image)
    {
        if (image == null) { throw new ArgumentNullException(nameof(image)); }
        int n = image.Width * image.Height;
        var rgba = new float[n * 4];
        float[] r = image.R.Data, g = image.G.Data, b = image.B.Data, a = image.A.Data;
        for (int i = 0, o = 0; i < n; i++, o += 4)
        {
            rgba[o] = r[i];
            rgba[o + 1] = g[i];
            rgba[o + 2] = b[i];
            rgba[o + 3] = a[i];
        }
        return new StrokeColorSource(rgba, image.Width, image.Height);
    }

    /// <summary>Straight-alpha 8-bit RGBA pixels (each channel byte / 255).</summary>
    /// <param name="rgba">The pixels, width x height x 4 bytes.</param>
    /// <param name="width">The width, pixels (1 or more).</param>
    /// <param name="height">The height, pixels (1 or more).</param>
    /// <returns>The source.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a size is below 1.</exception>
    /// <exception cref="ArgumentException">Thrown when the buffer is shorter than width x height x 4.</exception>
    public static StrokeColorSource FromRgba(ReadOnlySpan<byte> rgba, int width, int height)
    {
        if (width < 1) { throw new ArgumentOutOfRangeException(nameof(width)); }
        if (height < 1) { throw new ArgumentOutOfRangeException(nameof(height)); }
        int n = width * height * 4;
        if (rgba.Length < n) { throw new ArgumentException("The buffer is shorter than width x height x 4 bytes.", nameof(rgba)); }
        var values = new float[n];
        for (int i = 0; i < n; i++) { values[i] = rgba[i] / 255f; }
        return new StrokeColorSource(values, width, height);
    }

    /// <summary>
    /// ANOTHER SESSION'S frame as it is now: <see cref="DrawingSession.ExportPlaneImage(Size, bool)"/>
    /// at a size, copied (set that session's time first). The offline counterpart of the reference
    /// renderer's picture targets: export, then pick.
    /// </summary>
    /// <param name="session">The session whose frame to pick from.</param>
    /// <param name="size">The size to render it at, pixels.</param>
    /// <param name="includeBackground">True (the default) to render over the session's background; false over transparency (strokes over its transparent parts then paint nothing).</param>
    /// <returns>The source.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="session"/> is null.</exception>
    public static StrokeColorSource FromSession(DrawingSession session, Size size, bool includeBackground = true)
    {
        if (session == null) { throw new ArgumentNullException(nameof(session)); }
        return FromPlaneImage(session.ExportPlaneImage(size, includeBackground));
    }

    //The texel at (x, y) clamped to the edge, straight encoded RGBA
    private void Texel(int x, int y, out float r, out float g, out float b, out float a)
    {
        x = x < 0 ? 0 : (x >= Width ? Width - 1 : x);
        y = y < 0 ? 0 : (y >= Height ? Height - 1 : y);
        int o = ((y * Width) + x) * 4;
        r = _rgba[o];
        g = _rgba[o + 1];
        b = _rgba[o + 2];
        a = _rgba[o + 3];
    }

    //A bilinear sample at uv (0..1 over the source; clamped to the edge texels), as the reference
    //  renderer's linear sampler reads level 0: position uv x size - 0.5, the four texels mixed
    internal void Sample(float u, float v, out float r, out float g, out float b, out float a)
    {
        float tx = (u * Width) - 0.5f, ty = (v * Height) - 0.5f;
        if (!Single.IsFinite(tx)) { tx = 0f; }
        if (!Single.IsFinite(ty)) { ty = 0f; }
        float fx0 = MathF.Floor(tx), fy0 = MathF.Floor(ty);
        float fx = tx - fx0, fy = ty - fy0;
        int x0 = (int)Math.Clamp(fx0, -1f, Width), y0 = (int)Math.Clamp(fy0, -1f, Height);
        Texel(x0, y0, out float r00, out float g00, out float b00, out float a00);
        Texel(x0 + 1, y0, out float r10, out float g10, out float b10, out float a10);
        Texel(x0, y0 + 1, out float r01, out float g01, out float b01, out float a01);
        Texel(x0 + 1, y0 + 1, out float r11, out float g11, out float b11, out float a11);
        float sx = 1f - fx, sy = 1f - fy;
        r = (((r00 * sx) + (r10 * fx)) * sy) + (((r01 * sx) + (r11 * fx)) * fy);
        g = (((g00 * sx) + (g10 * fx)) * sy) + (((g01 * sx) + (g11 * fx)) * fy);
        b = (((b00 * sx) + (b10 * fx)) * sy) + (((b01 * sx) + (b11 * fx)) * fy);
        a = (((a00 * sx) + (a10 * fx)) * sy) + (((a01 * sx) + (a11 * fx)) * fy);
    }
}
