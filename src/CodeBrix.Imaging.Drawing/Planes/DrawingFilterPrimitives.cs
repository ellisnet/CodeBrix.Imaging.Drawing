using System;
using System.Collections.Generic;
using System.Numerics;

namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// The pixel arithmetic of six SVG filter primitives - <c>feTile</c>, <c>feMorphology</c>,
/// <c>feDisplacementMap</c>, <c>feConvolveMatrix</c>, <c>feTurbulence</c> and the two lighting
/// primitives (<c>feDiffuseLighting</c>, <c>feSpecularLighting</c>) - on
/// <see cref="DrawingPlaneImage"/> values. Both packages' SVG renderers evaluate those
/// primitives through these methods, and they can be used on any plane image.
/// <para>
/// Everything works in PIXELS: the caller maps the primitive's user-space parameters (radii,
/// scales, light positions) to the image first. The image's own bounds are the edges every
/// neighbourhood operation refers to. Inputs are straight-alpha plane images, as everywhere in
/// <see cref="CodeBrix.Imaging.Drawing.Planes"/>; the operations the SVG specification defines on
/// premultiplied values premultiply internally. Every method returns a NEW image and leaves its
/// inputs alone.
/// </para>
/// <para>
/// Like the rest of the planes arithmetic, the results are the same bits in both packages and for
/// any number of threads: work is split by rows (or columns), and every output value is computed by
/// one thread in a fixed order. The math-library calls are MathF.Pow (the lighting exponents),
/// Math.Cos (a spot light's cone, once per call) and, in
/// <see cref="DrawingLightSource.Distant(float, float)"/>, Math.Cos and Math.Sin; everything else is
/// +, -, *, /, square roots and integer work.
/// </para>
/// </summary>
public static class DrawingFilterPrimitives
{
    //A spot light's cone edge is softened over this band of the cosine of the angle off its axis
    //  (at most the outer half of the cone)
    private const float ConeSoftening = 0.016f;

    //The most octaves of turbulence computed; each further octave adds less than 1/2^32 of the range
    private const int MaxOctaves = 32;

    //---------------------------------------------------------------------------------------------
    //feTile

    /// <summary>
    /// Repeats the pixels of <paramref name="source"/> across <paramref name="destination"/>
    /// (<c>feTile</c>): the tiles line up with the source rectangle, so the source appears at its
    /// own place and copies of it continue in every direction. Pixels outside the destination, and
    /// tile pixels whose source lies outside the image, are transparent.
    /// </summary>
    /// <param name="input">The image holding the tile.</param>
    /// <param name="source">The tile, in pixels.</param>
    /// <param name="destination">The area to fill with copies, in pixels.</param>
    /// <returns>A new image of the input's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    public static DrawingPlaneImage Tile(DrawingPlaneImage input, Rectangle source, Rectangle destination)
    {
        if (input == null) { throw new ArgumentNullException(nameof(input)); }
        int width = input.Width, height = input.Height;
        var output = new DrawingPlaneImage(width, height);
        if (source.Width <= 0 || source.Height <= 0) { return output; }

        int left = Math.Max(0, destination.Left), right = Math.Min(width, destination.Right);
        int top = Math.Max(0, destination.Top), bottom = Math.Min(height, destination.Bottom);
        if (right <= left || bottom <= top) { return output; }

        float[][] from = Planes(input);
        float[][] to = Planes(output);
        PlaneKernels.ForRows(bottom - top, (right - left) * (bottom - top), row =>
        {
            int y = top + row;
            int sy = source.Top + Modulo(y - source.Top, source.Height);
            if (sy < 0 || sy >= height) { return; }
            for (int x = left; x < right; x++)
            {
                int sx = source.Left + Modulo(x - source.Left, source.Width);
                if (sx < 0 || sx >= width) { continue; }
                int s = (sy * width) + sx, d = (y * width) + x;
                for (int c = 0; c < 4; c++) { to[c][d] = from[c][s]; }
            }
        });
        return output;
    }

    //---------------------------------------------------------------------------------------------
    //feMorphology

    /// <summary>
    /// Erodes or dilates an image (<c>feMorphology</c>): every premultiplied channel becomes the
    /// minimum (erode) or maximum (dilate) over the rectangle of (2 * radiusX + 1) x
    /// (2 * radiusY + 1) pixels centred on the pixel. The rectangle is clipped to the image - pixels
    /// beyond the edges take no part. A radius of 0 leaves that axis unchanged. Computed separably
    /// (rows, then columns) with a sliding-window minimum / maximum, so the cost does not grow with
    /// the radius.
    /// </summary>
    /// <param name="input">The image.</param>
    /// <param name="operation">Erode or dilate.</param>
    /// <param name="radiusX">The horizontal radius in pixels (0 or more).</param>
    /// <param name="radiusY">The vertical radius in pixels (0 or more).</param>
    /// <returns>A new image of the input's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a radius is negative or the operation is unknown.</exception>
    public static DrawingPlaneImage Morphology(DrawingPlaneImage input, DrawingMorphologyOperator operation, int radiusX, int radiusY)
    {
        if (input == null) { throw new ArgumentNullException(nameof(input)); }
        if (radiusX < 0) { throw new ArgumentOutOfRangeException(nameof(radiusX)); }
        if (radiusY < 0) { throw new ArgumentOutOfRangeException(nameof(radiusY)); }
        if (operation != DrawingMorphologyOperator.Erode && operation != DrawingMorphologyOperator.Dilate)
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }
        bool max = operation == DrawingMorphologyOperator.Dilate;
        int width = input.Width, height = input.Height;

        float[][] work = Premultiplied(input);
        var temporary = new float[4][];
        for (int c = 0; c < 4; c++) { temporary[c] = new float[work[c].Length]; }

        //Rows: work -> temporary
        PlaneKernels.ForRows(height, width * height, y =>
        {
            var deque = new int[width];
            for (int c = 0; c < 4; c++)
            {
                SlidingExtreme(work[c], temporary[c], y * width, 1, width, radiusX, max, deque);
            }
        });
        //Columns: temporary -> work (one column per task; each value written by one thread)
        PlaneKernels.ForRows(width, width * height, x =>
        {
            var deque = new int[height];
            for (int c = 0; c < 4; c++)
            {
                SlidingExtreme(temporary[c], work[c], x, width, height, radiusY, max, deque);
            }
        });

        return FromPremultiplied(work, width, height);
    }

    //The minimum / maximum over [i - radius, i + radius] clipped to the line, for every i of one
    //  line (row or column) - a monotonic deque of indices, exact for any radius
    private static void SlidingExtreme(float[] source, float[] destination, int offset, int stride, int count,
        int radius, bool max, int[] deque)
    {
        if (radius == 0)
        {
            for (int i = 0; i < count; i++) { destination[offset + (i * stride)] = source[offset + (i * stride)]; }
            return;
        }
        int head = 0, tail = 0, next = 0;
        for (int i = 0; i < count; i++)
        {
            int highest = (int)Math.Min(count - 1L, (long)i + radius);
            while (next <= highest)
            {
                float value = source[offset + (next * stride)];
                while (tail > head)
                {
                    float last = source[offset + (deque[tail - 1] * stride)];
                    if (max ? last <= value : last >= value) { tail--; }
                    else { break; }
                }
                deque[tail++] = next;
                next++;
            }
            long lowest = (long)i - radius;
            while (deque[head] < lowest) { head++; }
            destination[offset + (i * stride)] = source[offset + (deque[head] * stride)];
        }
    }

    //---------------------------------------------------------------------------------------------
    //feDisplacementMap

    /// <summary>
    /// Moves pixels by a displacement map (<c>feDisplacementMap</c>): output pixel (x, y) takes the
    /// input pixel at (x + scaleX * (C_x - 0.5), y + scaleY * (C_y - 0.5)), where C_x and C_y are the
    /// chosen channels of the map at (x, y) as straight (non-premultiplied) values - the
    /// specification's rule for the map. The position is measured from the pixel's centre and the
    /// nearest pixel is taken; positions outside the input give transparent black.
    /// </summary>
    /// <param name="input">The image whose pixels move.</param>
    /// <param name="map">The displacement map; the same size as <paramref name="input"/>.</param>
    /// <param name="scaleX">The horizontal displacement scale, in pixels.</param>
    /// <param name="scaleY">The vertical displacement scale, in pixels.</param>
    /// <param name="xChannel">The map channel that moves pixels horizontally.</param>
    /// <param name="yChannel">The map channel that moves pixels vertically.</param>
    /// <returns>A new image of the input's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an image is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the two images differ in size.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a scale is NaN or infinite, or a channel is unknown.</exception>
    public static DrawingPlaneImage DisplacementMap(DrawingPlaneImage input, DrawingPlaneImage map, float scaleX, float scaleY,
        DrawingColorChannel xChannel, DrawingColorChannel yChannel)
    {
        if (input == null) { throw new ArgumentNullException(nameof(input)); }
        if (map == null) { throw new ArgumentNullException(nameof(map)); }
        if (map.Width != input.Width || map.Height != input.Height) { throw new ArgumentException("The map must be the size of the input.", nameof(map)); }
        if (!Single.IsFinite(scaleX)) { throw new ArgumentOutOfRangeException(nameof(scaleX)); }
        if (!Single.IsFinite(scaleY)) { throw new ArgumentOutOfRangeException(nameof(scaleY)); }
        float[] xPlane = ChannelPlane(map, xChannel, nameof(xChannel));
        float[] yPlane = ChannelPlane(map, yChannel, nameof(yChannel));

        int width = input.Width, height = input.Height;
        var output = new DrawingPlaneImage(width, height);
        float[][] from = Planes(input);
        float[][] to = Planes(output);
        PlaneKernels.ForRows(height, width * height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                float dx = scaleX * (xPlane[i] - 0.5f);
                float dy = scaleY * (yPlane[i] - 0.5f);
                float fx = MathF.Floor(x + 0.5f + dx);
                float fy = MathF.Floor(y + 0.5f + dy);
                if (!(fx >= 0f) || !(fy >= 0f) || fx >= width || fy >= height) { continue; }
                int s = ((int)fy * width) + (int)fx;
                for (int c = 0; c < 4; c++) { to[c][i] = from[c][s]; }
            }
        });
        return output;
    }

    private static float[] ChannelPlane(DrawingPlaneImage image, DrawingColorChannel channel, string name)
        => channel switch
        {
            DrawingColorChannel.R => image.R.Data,
            DrawingColorChannel.G => image.G.Data,
            DrawingColorChannel.B => image.B.Data,
            DrawingColorChannel.A => image.A.Data,
            _ => throw new ArgumentOutOfRangeException(name),
        };

    //---------------------------------------------------------------------------------------------
    //feConvolveMatrix

    /// <summary>
    /// Convolves an image with a kernel (<c>feConvolveMatrix</c>), by the specification's formula:
    /// RESULT(X, Y) = (SUM over I &lt; orderY, J &lt; orderX of SOURCE(X - targetX + J, Y - targetY + I)
    /// * kernelMatrix[orderX - J - 1, orderY - I - 1]) / divisor + bias - the kernel is applied
    /// rotated by 180 degrees, as a true convolution. With <paramref name="preserveAlpha"/> false
    /// all four PREMULTIPLIED channels are convolved (alpha clamped to 0..1, colour to 0..alpha);
    /// with it true only the straight colour channels are, each clamped to 0..1, and alpha is kept.
    /// Pixels beyond the image come from <paramref name="edgeMode"/>. The kernel steps one pixel
    /// (the SVG kernelUnitLength is not applied).
    /// </summary>
    /// <param name="input">The image.</param>
    /// <param name="orderX">The kernel's number of columns (1 or more).</param>
    /// <param name="orderY">The kernel's number of rows (1 or more).</param>
    /// <param name="kernelMatrix">The kernel as SVG writes it: orderX * orderY values, row by row.</param>
    /// <param name="divisor">What the weighted sum is divided by (not 0).</param>
    /// <param name="bias">Added to every convolved channel after the division (0..1 scale).</param>
    /// <param name="targetX">The kernel column placed over the pixel (0 .. orderX - 1).</param>
    /// <param name="targetY">The kernel row placed over the pixel (0 .. orderY - 1).</param>
    /// <param name="edgeMode">How the image extends past its edges.</param>
    /// <param name="preserveAlpha">Whether alpha is kept and only colour convolved.</param>
    /// <returns>A new image of the input's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> or <paramref name="kernelMatrix"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when an order, target, divisor, bias or edge mode is invalid, or the kernel's length is not orderX * orderY.</exception>
    public static DrawingPlaneImage ConvolveMatrix(DrawingPlaneImage input, int orderX, int orderY, IReadOnlyList<float> kernelMatrix,
        float divisor, float bias, int targetX, int targetY, DrawingEdgeMode edgeMode, bool preserveAlpha)
    {
        if (input == null) { throw new ArgumentNullException(nameof(input)); }
        if (kernelMatrix == null) { throw new ArgumentNullException(nameof(kernelMatrix)); }
        if (orderX < 1) { throw new ArgumentOutOfRangeException(nameof(orderX)); }
        if (orderY < 1) { throw new ArgumentOutOfRangeException(nameof(orderY)); }
        if (kernelMatrix.Count != orderX * orderY) { throw new ArgumentOutOfRangeException(nameof(kernelMatrix), "The kernel must hold orderX * orderY values."); }
        if (divisor == 0f || !Single.IsFinite(divisor)) { throw new ArgumentOutOfRangeException(nameof(divisor)); }
        if (!Single.IsFinite(bias)) { throw new ArgumentOutOfRangeException(nameof(bias)); }
        if (targetX < 0 || targetX >= orderX) { throw new ArgumentOutOfRangeException(nameof(targetX)); }
        if (targetY < 0 || targetY >= orderY) { throw new ArgumentOutOfRangeException(nameof(targetY)); }
        if (edgeMode != DrawingEdgeMode.Duplicate && edgeMode != DrawingEdgeMode.Wrap && edgeMode != DrawingEdgeMode.None)
        {
            throw new ArgumentOutOfRangeException(nameof(edgeMode));
        }

        //Weights in sampling order: rotated[I * orderX + J] = kernelMatrix[orderX - J - 1, orderY - I - 1]
        var weights = new float[orderX * orderY];
        for (int i = 0; i < orderY; i++)
        {
            for (int j = 0; j < orderX; j++)
            {
                weights[(i * orderX) + j] = kernelMatrix[((orderY - 1 - i) * orderX) + (orderX - 1 - j)];
                if (!Single.IsFinite(weights[(i * orderX) + j])) { throw new ArgumentOutOfRangeException(nameof(kernelMatrix)); }
            }
        }

        int width = input.Width, height = input.Height;
        float[][] source = preserveAlpha ? Planes(input) : Premultiplied(input);
        int channels = preserveAlpha ? 3 : 4;
        var result = new float[4][];
        for (int c = 0; c < 4; c++) { result[c] = new float[width * height]; }
        if (preserveAlpha) { Array.Copy(input.A.Data, result[3], width * height); }

        PlaneKernels.ForRows(height, width * height, y =>
        {
            var sums = new float[4];
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < channels; c++) { sums[c] = 0f; }
                for (int i = 0; i < orderY; i++)
                {
                    int sy = y - targetY + i;
                    bool rowInside = sy >= 0 && sy < height;
                    if (!rowInside)
                    {
                        if (edgeMode == DrawingEdgeMode.None) { continue; }
                        sy = edgeMode == DrawingEdgeMode.Duplicate ? Math.Clamp(sy, 0, height - 1) : Modulo(sy, height);
                    }
                    for (int j = 0; j < orderX; j++)
                    {
                        int sx = x - targetX + j;
                        if (sx < 0 || sx >= width)
                        {
                            if (edgeMode == DrawingEdgeMode.None) { continue; }
                            sx = edgeMode == DrawingEdgeMode.Duplicate ? Math.Clamp(sx, 0, width - 1) : Modulo(sx, width);
                        }
                        float weight = weights[(i * orderX) + j];
                        int s = (sy * width) + sx;
                        for (int c = 0; c < channels; c++) { sums[c] += source[c][s] * weight; }
                    }
                }
                int d = (y * width) + x;
                if (preserveAlpha)
                {
                    for (int c = 0; c < 3; c++) { result[c][d] = PlaneKernels.Clamp01((sums[c] / divisor) + bias); }
                }
                else
                {
                    float alpha = PlaneKernels.Clamp01((sums[3] / divisor) + bias);
                    result[3][d] = alpha;
                    for (int c = 0; c < 3; c++) { result[c][d] = Math.Clamp((sums[c] / divisor) + bias, 0f, alpha); }
                }
            }
        });

        if (preserveAlpha)
        {
            return new DrawingPlaneImage(new DrawingPlane(width, height, result[0]), new DrawingPlane(width, height, result[1]),
                new DrawingPlane(width, height, result[2]), new DrawingPlane(width, height, result[3]));
        }
        return FromPremultiplied(result, width, height);
    }

    //---------------------------------------------------------------------------------------------
    //feTurbulence

    /// <summary>
    /// Generates Perlin turbulence (<c>feTurbulence</c>) with the reference algorithm of the SVG /
    /// Filter Effects specification: the four channels are four independent noises from one seeded
    /// lattice (red first, then green, blue and alpha), summed over the octaves. Each pixel is
    /// sampled at its top-left corner (x, y) mapped through <paramref name="pixelToUser"/> into the
    /// noise's user units. The values are straight colour and alpha (fractal noise
    /// <c>(sum + 1) / 2</c>, turbulence the sum, clamped to 0..1).
    /// </summary>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="turbulence">The noise settings.</param>
    /// <param name="pixelToUser">Maps a pixel position to the user units the frequencies and the tile are in.</param>
    /// <returns>A new image.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="turbulence"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a dimension is less than 1, or a frequency, the octave count or the seed is invalid.</exception>
    public static DrawingPlaneImage Turbulence(int width, int height, DrawingTurbulence turbulence, Matrix3x2 pixelToUser)
    {
        if (turbulence == null) { throw new ArgumentNullException(nameof(turbulence)); }
        double frequencyX = turbulence.BaseFrequencyX, frequencyY = turbulence.BaseFrequencyY;
        if (!(frequencyX >= 0.0) || Double.IsInfinity(frequencyX)) { throw new ArgumentOutOfRangeException(nameof(turbulence), "BaseFrequencyX must be 0 or more."); }
        if (!(frequencyY >= 0.0) || Double.IsInfinity(frequencyY)) { throw new ArgumentOutOfRangeException(nameof(turbulence), "BaseFrequencyY must be 0 or more."); }
        if (turbulence.NumOctaves < 0) { throw new ArgumentOutOfRangeException(nameof(turbulence), "NumOctaves must be 0 or more."); }
        if (!Double.IsFinite(turbulence.Seed)) { throw new ArgumentOutOfRangeException(nameof(turbulence), "Seed must be finite."); }
        var output = new DrawingPlaneImage(width, height);

        //The seed is truncated towards zero (and kept within the generator's integer range)
        double truncated = Math.Truncate(turbulence.Seed);
        int seed = (int)Math.Clamp(truncated, Int32.MinValue + 1.0, Int32.MaxValue);
        var noise = new TurbulenceNoise(seed);
        bool fractal = turbulence.Type == DrawingTurbulenceType.FractalNoise;
        int octaves = Math.Min(turbulence.NumOctaves, MaxOctaves);
        bool stitch = turbulence.StitchTiles;
        RectangleF tile = turbulence.Tile;
        if (stitch && (!(tile.Width > 0f) || !(tile.Height > 0f))) { stitch = false; }
        double tileX = tile.X, tileY = tile.Y, tileWidth = tile.Width, tileHeight = tile.Height;
        double m11 = pixelToUser.M11, m12 = pixelToUser.M12, m21 = pixelToUser.M21, m22 = pixelToUser.M22;
        double m31 = pixelToUser.M31, m32 = pixelToUser.M32;

        float[][] to = Planes(output);
        PlaneKernels.ForRows(height, width * height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                double px = (x * m11) + (y * m21) + m31;
                double py = (x * m12) + (y * m22) + m32;
                int i = (y * width) + x;
                for (int c = 0; c < 4; c++)
                {
                    to[c][i] = noise.Sample(c, px, py, frequencyX, frequencyY, octaves, fractal, stitch,
                        tileX, tileY, tileWidth, tileHeight);
                }
            }
        });
        return output;
    }

    //---------------------------------------------------------------------------------------------
    //feDiffuseLighting, feSpecularLighting

    /// <summary>
    /// Lights the image's alpha as a bump map with Lambert's diffuse model
    /// (<c>feDiffuseLighting</c>): colour = diffuseConstant * (N . L) * the light's colour, clamped
    /// to 0..1, and the result is OPAQUE. The surface is z = surfaceScale * alpha; its normal N comes
    /// from the specification's Sobel kernels, with their own kernels and factors on the edges and
    /// corners of the image; L points from the surface towards the light (for point and spot lights
    /// from the pixel's top-left corner (x, y) and its surface height). A spot light also scales the
    /// colour by (-L . S)^specularExponent and gives none outside its cone.
    /// </summary>
    /// <param name="input">The image whose alpha is the surface.</param>
    /// <param name="light">The light.</param>
    /// <param name="lightColor">The light's colour, each channel 0..1.</param>
    /// <param name="surfaceScale">The height of the surface where alpha is 1.</param>
    /// <param name="diffuseConstant">The diffuse reflection constant (kd, 0 or more).</param>
    /// <returns>A new image of the input's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> or <paramref name="light"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a value is NaN or infinite, or the constant is negative.</exception>
    public static DrawingPlaneImage DiffuseLighting(DrawingPlaneImage input, DrawingLightSource light, Vector3 lightColor,
        float surfaceScale, float diffuseConstant)
    {
        if (!(diffuseConstant >= 0f) || Single.IsInfinity(diffuseConstant)) { throw new ArgumentOutOfRangeException(nameof(diffuseConstant)); }
        return Light(input, light, lightColor, surfaceScale, diffuseConstant, 1f, false);
    }

    /// <summary>
    /// Lights the image's alpha as a bump map with the Phong specular model
    /// (<c>feSpecularLighting</c>): colour = specularConstant * (N . H)^specularExponent * the light's
    /// colour, clamped to 0..1, with H the unit vector halfway between L and the eye (0, 0, 1); the
    /// result's alpha is the largest of its three channels, as the specification defines (the
    /// returned image holds that as straight alpha with colour = channel / alpha). Normals, L and
    /// spot lights as in <see cref="DiffuseLighting"/>.
    /// </summary>
    /// <param name="input">The image whose alpha is the surface.</param>
    /// <param name="light">The light.</param>
    /// <param name="lightColor">The light's colour, each channel 0..1.</param>
    /// <param name="surfaceScale">The height of the surface where alpha is 1.</param>
    /// <param name="specularConstant">The specular reflection constant (ks, 0 or more).</param>
    /// <param name="specularExponent">The shininess: larger is a tighter highlight.</param>
    /// <returns>A new image of the input's size.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="input"/> or <paramref name="light"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a value is NaN or infinite, or the constant is negative.</exception>
    public static DrawingPlaneImage SpecularLighting(DrawingPlaneImage input, DrawingLightSource light, Vector3 lightColor,
        float surfaceScale, float specularConstant, float specularExponent)
    {
        if (!(specularConstant >= 0f) || Single.IsInfinity(specularConstant)) { throw new ArgumentOutOfRangeException(nameof(specularConstant)); }
        if (!Single.IsFinite(specularExponent)) { throw new ArgumentOutOfRangeException(nameof(specularExponent)); }
        return Light(input, light, lightColor, surfaceScale, specularConstant, specularExponent, true);
    }

    //The specification's Sobel kernels: [row case * 3 + column case], row/column case 0 = first,
    //  1 = interior, 2 = last. Each kernel is three rows (y - 1, y, y + 1) of three columns
    //  (x - 1, x, x + 1); the factor multiplies the weighted sum
    private static readonly float[][] KernelsX =
    {
        new float[] { 0, 0, 0, 0, -2, 2, 0, -1, 1 },     //top/left
        new float[] { 0, 0, 0, -2, 0, 2, -1, 0, 1 },     //top row
        new float[] { 0, 0, 0, -2, 2, 0, -1, 1, 0 },     //top/right
        new float[] { 0, -1, 1, 0, -2, 2, 0, -1, 1 },    //left column
        new float[] { -1, 0, 1, -2, 0, 2, -1, 0, 1 },    //interior
        new float[] { -1, 1, 0, -2, 2, 0, -1, 1, 0 },    //right column
        new float[] { 0, -1, 1, 0, -2, 2, 0, 0, 0 },     //bottom/left
        new float[] { -1, 0, 1, -2, 0, 2, 0, 0, 0 },     //bottom row
        new float[] { -1, 1, 0, -2, 2, 0, 0, 0, 0 },     //bottom/right
    };

    private static readonly float[] FactorsX = { 2f / 3f, 1f / 3f, 2f / 3f, 1f / 2f, 1f / 4f, 1f / 2f, 2f / 3f, 1f / 3f, 2f / 3f };

    private static readonly float[][] KernelsY =
    {
        new float[] { 0, 0, 0, 0, -2, -1, 0, 2, 1 },     //top/left
        new float[] { 0, 0, 0, -1, -2, -1, 1, 2, 1 },    //top row
        new float[] { 0, 0, 0, -1, -2, 0, 1, 2, 0 },     //top/right
        new float[] { 0, -2, -1, 0, 0, 0, 0, 2, 1 },     //left column
        new float[] { -1, -2, -1, 0, 0, 0, 1, 2, 1 },    //interior
        new float[] { -1, -2, 0, 0, 0, 0, 1, 2, 0 },     //right column
        new float[] { 0, -2, -1, 0, 2, 1, 0, 0, 0 },     //bottom/left
        new float[] { -1, -2, -1, 1, 2, 1, 0, 0, 0 },    //bottom row
        new float[] { -1, -2, 0, 1, 2, 0, 0, 0, 0 },     //bottom/right
    };

    private static readonly float[] FactorsY = { 2f / 3f, 1f / 2f, 2f / 3f, 1f / 3f, 1f / 4f, 1f / 3f, 2f / 3f, 1f / 2f, 2f / 3f };

    private static int EdgeCase(int i, int count) => i == 0 ? 0 : (i == count - 1 ? 2 : 1);

    //The surface normal at (x, y) before normalisation: (Nx, Ny, 1). An image one pixel wide (or
    //  high) has no horizontal (vertical) slope
    private static void Normal(float[] alpha, int width, int height, int x, int y, float surfaceScale, out float nx, out float ny)
    {
        nx = 0f;
        ny = 0f;
        if (width < 2 && height < 2) { return; }
        int column = EdgeCase(x, width), row = EdgeCase(y, height);
        if (width < 2) { column = 1; }
        if (height < 2) { row = 1; }
        int kernel = (row * 3) + column;
        float[] kx = KernelsX[kernel], ky = KernelsY[kernel];
        float sumX = 0f, sumY = 0f;
        for (int j = 0; j < 3; j++)
        {
            int sy = y + j - 1;
            if (sy < 0 || sy >= height) { continue; }
            for (int i = 0; i < 3; i++)
            {
                int sx = x + i - 1;
                if (sx < 0 || sx >= width) { continue; }
                float value = alpha[(sy * width) + sx];
                sumX += kx[(j * 3) + i] * value;
                sumY += ky[(j * 3) + i] * value;
            }
        }
        if (width >= 2) { nx = -surfaceScale * FactorsX[kernel] * sumX; }
        if (height >= 2) { ny = -surfaceScale * FactorsY[kernel] * sumY; }
    }

    private static DrawingPlaneImage Light(DrawingPlaneImage input, DrawingLightSource light, Vector3 lightColor,
        float surfaceScale, float constant, float exponent, bool specular)
    {
        if (input == null) { throw new ArgumentNullException(nameof(input)); }
        if (light == null) { throw new ArgumentNullException(nameof(light)); }
        if (!Single.IsFinite(lightColor.X) || !Single.IsFinite(lightColor.Y) || !Single.IsFinite(lightColor.Z))
        {
            throw new ArgumentOutOfRangeException(nameof(lightColor));
        }
        if (!Single.IsFinite(surfaceScale)) { throw new ArgumentOutOfRangeException(nameof(surfaceScale)); }

        int width = input.Width, height = input.Height;
        float[] alpha = input.A.Data;
        var output = new DrawingPlaneImage(width, height);
        float[][] to = Planes(output);

        //Spot light: the unit vector S from the light towards the point it shines at, and the cone
        Vector3 s = Vector3.Zero;
        bool cone = false;
        float cosOuter = 0f, cosInner = 0f, softening = ConeSoftening;
        if (light.Kind == DrawingLightSourceKind.Spot)
        {
            s = Normalize(new Vector3(light.PointsAt.X - light.Position.X, light.PointsAt.Y - light.Position.Y,
                light.PointsAt.Z - light.Position.Z));
            if (light.LimitingConeAngle.HasValue)
            {
                cone = true;
                cosOuter = (float)Math.Cos(Math.Abs(light.LimitingConeAngle.Value) * Math.PI / 180.0);
                //The band never takes more than the outer half of a narrow cone, so its axis stays at full light
                softening = Math.Min(ConeSoftening, (1f - cosOuter) * 0.5f);
                cosInner = cosOuter + softening;
            }
        }

        PlaneKernels.ForRows(height, width * height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width) + x;
                Normal(alpha, width, height, x, y, surfaceScale, out float nx, out float ny);
                Vector3 n = Normalize(new Vector3(nx, ny, 1f));

                Vector3 l;
                float factor = 1f;
                if (light.Kind == DrawingLightSourceKind.Distant)
                {
                    l = light.Direction;
                }
                else
                {
                    float z = surfaceScale * alpha[i];
                    l = Normalize(new Vector3(light.Position.X - x, light.Position.Y - y, light.Position.Z - z));
                    if (light.Kind == DrawingLightSourceKind.Spot)
                    {
                        float minusLs = -Dot(l, s);
                        if (!(minusLs > 0f) || (cone && minusLs < cosOuter))
                        {
                            factor = 0f;
                        }
                        else
                        {
                            factor = MathF.Pow(minusLs, light.SpecularExponent);
                            if (cone && minusLs < cosInner && softening > 0f) { factor *= (minusLs - cosOuter) / softening; }
                        }
                    }
                }

                float amount;
                if (specular)
                {
                    Vector3 h = Normalize(new Vector3(l.X, l.Y, l.Z + 1f));
                    float nh = Dot(n, h);
                    amount = nh > 0f ? constant * MathF.Pow(nh, exponent) : 0f;
                }
                else
                {
                    amount = constant * Dot(n, l);
                }
                amount *= factor;
                float r = PlaneKernels.Clamp01(amount * lightColor.X);
                float g = PlaneKernels.Clamp01(amount * lightColor.Y);
                float b = PlaneKernels.Clamp01(amount * lightColor.Z);
                if (specular)
                {
                    float a = Math.Max(r, Math.Max(g, b));
                    to[3][i] = a;
                    if (a > 0f)
                    {
                        to[0][i] = r / a;
                        to[1][i] = g / a;
                        to[2][i] = b / a;
                    }
                }
                else
                {
                    to[0][i] = r;
                    to[1][i] = g;
                    to[2][i] = b;
                    to[3][i] = 1f;
                }
            }
        });
        return output;
    }

    //Written out (no System.Numerics vector arithmetic, which may run on hardware intrinsics) so
    //  the operation order is fixed in source
    private static float Dot(Vector3 a, Vector3 b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);

    //Written out (not Vector3.Normalize) so the operation order is fixed in source: x*x + y*y + z*z,
    //  one square root, three divisions
    private static Vector3 Normalize(Vector3 v)
    {
        float length = MathF.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));
        if (!(length > 0f)) { return Vector3.Zero; }
        return new Vector3(v.X / length, v.Y / length, v.Z / length);
    }

    //---------------------------------------------------------------------------------------------
    //Helpers

    private static float[][] Planes(DrawingPlaneImage image) => new[] { image.R.Data, image.G.Data, image.B.Data, image.A.Data };

    //New premultiplied arrays (R*A, G*A, B*A, A)
    private static float[][] Premultiplied(DrawingPlaneImage image)
    {
        int count = image.R.Length;
        var planes = new float[4][];
        for (int c = 0; c < 4; c++) { planes[c] = new float[count]; }
        float[] r = image.R.Data, g = image.G.Data, b = image.B.Data, a = image.A.Data;
        for (int i = 0; i < count; i++)
        {
            float alpha = a[i];
            planes[0][i] = r[i] * alpha;
            planes[1][i] = g[i] * alpha;
            planes[2][i] = b[i] * alpha;
            planes[3][i] = alpha;
        }
        return planes;
    }

    //A straight-alpha image over premultiplied arrays (divided in place; colour 0 where alpha is 0)
    private static DrawingPlaneImage FromPremultiplied(float[][] planes, int width, int height)
    {
        float[] r = planes[0], g = planes[1], b = planes[2], a = planes[3];
        for (int i = 0; i < r.Length; i++)
        {
            float alpha = a[i];
            if (alpha == 0f)
            {
                r[i] = 0f;
                g[i] = 0f;
                b[i] = 0f;
            }
            else
            {
                r[i] /= alpha;
                g[i] /= alpha;
                b[i] /= alpha;
            }
        }
        return new DrawingPlaneImage(new DrawingPlane(width, height, r), new DrawingPlane(width, height, g),
            new DrawingPlane(width, height, b), new DrawingPlane(width, height, a));
    }

    private static int Modulo(int value, int size)
    {
        int m = value % size;
        return m < 0 ? m + size : m;
    }
}
