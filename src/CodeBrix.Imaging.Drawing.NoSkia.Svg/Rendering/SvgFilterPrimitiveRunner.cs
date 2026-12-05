using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.Planes;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

// <summary>
// Evaluates the SVG filter primitives that both packages compute with shared managed code -
// feTile, feMorphology, feDisplacementMap, feConvolveMatrix, feTurbulence, feDiffuseLighting and
// feSpecularLighting - on layer pixels, through <see cref="DrawingFilterPrimitives"/>. This is the
// ONE place that maps a compiled primitive's user-space parameters to pixels, compiled into both
// packages' SVG assemblies: each backend hands it the evaluated inputs of a primitive as straight
// 8-bit RGBA of the layer's size together with the transform from the filtered element's user
// space to those pixels, and draws back what it returns. Equal inputs therefore give equal bytes in
// both packages.
// <para>
// What a primitive does with its parameters:
// - Every primitive's result is limited to its filter primitive subregion (the compiled crop
//   rectangle, mapped to pixels and rounded out); its inputs are read within the same rectangle,
//   whose edges are the "image edges" of the neighbourhood primitives (convolution edge modes,
//   morphology windows, lighting normals) - except feDisplacementMap, which may fetch from anywhere
//   in its input, and feTile, which copies from its input's subregion.
// - Lengths (morphology radii, displacement scale, light heights) scale by the transform's x and y
//   scale; morphology radii are rounded to whole pixels (half up).
// - The convolution kernel and the lighting normals step one pixel: kernelUnitLength is not
//   applied (reported when the compiled primitive carries one).
// - Light positions map through the transform; a distant light's direction and a spot light's
//   axis keep their angle to the image plane and turn with the transform.
// - feTurbulence is sampled at each pixel's corner mapped back into user space, so the noise
//   belongs to the element's coordinates, not the pixel grid; a stitched turbulence (the compiled
//   shader has a tile size) repeats over its primitive subregion.
// - The lighting-color arrives already in the primitive's colour space (the compiler converts it
//   to linearRGB with the table it converts filter inputs with), so it is used as it is.
// </para>
// </summary>
internal static class SvgFilterPrimitiveRunner
{
    // <summary>Whether a filter node is one of the primitives this class evaluates.</summary>
    public static bool IsManaged(SKImageFilter filter)
        => filter switch
        {
            TileImageFilter _ => true,
            DilateImageFilter _ => true,
            ErodeImageFilter _ => true,
            DisplacementMapEffectImageFilter _ => true,
            MatrixConvolutionImageFilter _ => true,
            DistantLitDiffuseImageFilter _ => true,
            DistantLitSpecularImageFilter _ => true,
            PointLitDiffuseImageFilter _ => true,
            PointLitSpecularImageFilter _ => true,
            SpotLitDiffuseImageFilter _ => true,
            SpotLitSpecularImageFilter _ => true,
            PaintImageFilter p => IsNoise(p.Paint?.Shader),
            ShaderImageFilter s => IsNoise(s.Shader),
            _ => false,
        };

    private static bool IsNoise(SKShader shader) => shader is PerlinNoiseFractalNoiseShader || shader is PerlinNoiseTurbulenceShader;

    //Whether a noise shader was compiled from stitchTiles="stitch": the compiler gives it a tile size
    private static bool IsStitched(SKShader shader)
        => shader switch
        {
            PerlinNoiseFractalNoiseShader f => !f.TileSize.IsEmpty,
            PerlinNoiseTurbulenceShader t => !t.TileSize.IsEmpty,
            _ => false,
        };

    // <summary>Whether a filter graph holds any primitive this class evaluates.</summary>
    public static bool ContainsManaged(SKImageFilter filter)
    {
        switch (filter)
        {
            case null:
                return false;
            case var managed when IsManaged(managed):
                return true;
            case BlurImageFilter f:
                return ContainsManaged(f.Input);
            case OffsetImageFilter f:
                return ContainsManaged(f.Input);
            case ColorFilterImageFilter f:
                return ContainsManaged(f.Input);
            case BlendModeImageFilter f:
                return ContainsManaged(f.Background) || ContainsManaged(f.Foreground);
            case ArithmeticImageFilter f:
                return ContainsManaged(f.Background) || ContainsManaged(f.Foreground);
            case MergeImageFilter f:
                if (f.Filters != null)
                {
                    foreach (SKImageFilter member in f.Filters)
                    {
                        if (ContainsManaged(member)) { return true; }
                    }
                }
                return false;
            default:
                return false;
        }
    }

    // <summary>The nodes a filter node reads (null entries: the layer's own content).</summary>
    public static SKImageFilter[] Children(SKImageFilter filter)
        => filter switch
        {
            BlurImageFilter f => new[] { f.Input },
            OffsetImageFilter f => new[] { f.Input },
            ColorFilterImageFilter f => new[] { f.Input },
            BlendModeImageFilter f => new[] { f.Background, f.Foreground },
            ArithmeticImageFilter f => new[] { f.Background, f.Foreground },
            MergeImageFilter f => f.Filters ?? Array.Empty<SKImageFilter>(),
            DisplacementMapEffectImageFilter f => new[] { f.Input, f.Displacement },
            PaintImageFilter _ => Array.Empty<SKImageFilter>(),
            ShaderImageFilter _ => Array.Empty<SKImageFilter>(),
            null => Array.Empty<SKImageFilter>(),
            _ when IsManaged(filter) => new[] { InputOf(filter) },
            _ => Array.Empty<SKImageFilter>(),
        };

    // <summary>The input a managed primitive reads (null: the layer's own content); null for feTurbulence.</summary>
    public static SKImageFilter InputOf(SKImageFilter filter)
        => filter switch
        {
            TileImageFilter f => f.Input,
            DilateImageFilter f => f.Input,
            ErodeImageFilter f => f.Input,
            DisplacementMapEffectImageFilter f => f.Input,
            MatrixConvolutionImageFilter f => f.Input,
            DistantLitDiffuseImageFilter f => f.Input,
            DistantLitSpecularImageFilter f => f.Input,
            PointLitDiffuseImageFilter f => f.Input,
            PointLitSpecularImageFilter f => f.Input,
            SpotLitDiffuseImageFilter f => f.Input,
            SpotLitSpecularImageFilter f => f.Input,
            _ => null,
        };

    // <summary>Whether a managed primitive reads an input at all (feTurbulence does not).</summary>
    public static bool HasInput(SKImageFilter filter) => !(filter is PaintImageFilter || filter is ShaderImageFilter);

    // <summary>The map feDisplacementMap reads (its in2); null for every other primitive.</summary>
    public static SKImageFilter MapOf(SKImageFilter filter) => (filter as DisplacementMapEffectImageFilter)?.Displacement;

    // <summary>
    // Evaluates one managed primitive.
    // </summary>
    // <param name="filter">The primitive (<see cref="IsManaged"/>).</param>
    // <param name="input">Its evaluated input: straight RGBA, width * height * 4 bytes (unused by feTurbulence).</param>
    // <param name="map">feDisplacementMap's evaluated map, the same layout; null otherwise.</param>
    // <param name="width">The layer's width in pixels.</param>
    // <param name="height">The layer's height in pixels.</param>
    // <param name="userToPixel">The filtered element's user space to the layer's pixels.</param>
    // <param name="warning">Receives the attributes that are not honoured; may be null.</param>
    // <returns>The result: straight RGBA, width * height * 4 bytes, transparent outside the primitive's subregion.</returns>
    public static byte[] Apply(SKImageFilter filter, byte[] input, byte[] map, int width, int height, Matrix3x2 userToPixel,
        Action<DrawingSvgWarningKind, string> warning)
    {
        var output = new byte[width * height * 4];
        float scaleX = MathF.Sqrt((userToPixel.M11 * userToPixel.M11) + (userToPixel.M12 * userToPixel.M12));
        float scaleY = MathF.Sqrt((userToPixel.M21 * userToPixel.M21) + (userToPixel.M22 * userToPixel.M22));

        switch (filter)
        {
            case TileImageFilter tile:
            {
                if (input == null) { return output; }
                Rectangle source = ToPixels(tile.Src, userToPixel, width, height, clipToImage: false);
                Rectangle destination = ToPixels(tile.Dst, userToPixel, width, height, clipToImage: true);
                DrawingPlaneImage image = DrawingPlaneImage.FromRgba(input, width, height);
                DrawingPlaneImage tiled = DrawingFilterPrimitives.Tile(image, source, destination);
                tiled.ToRgba(output);
                return output;
            }

            case DilateImageFilter dilate:
                return Morphology(DrawingMorphologyOperator.Dilate, dilate.RadiusX, dilate.RadiusY, dilate.Clip,
                    input, output, width, height, userToPixel, scaleX, scaleY);

            case ErodeImageFilter erode:
                return Morphology(DrawingMorphologyOperator.Erode, erode.RadiusX, erode.RadiusY, erode.Clip,
                    input, output, width, height, userToPixel, scaleX, scaleY);

            case DisplacementMapEffectImageFilter displacement:
            {
                if (input == null) { return output; }
                Rectangle region = ToPixels(displacement.Clip, userToPixel, width, height);
                if (region.Width <= 0 || region.Height <= 0) { return output; }
                //The whole input is reachable; the map is read where the result is written
                DrawingPlaneImage image = DrawingPlaneImage.FromRgba(input, width, height);
                DrawingPlaneImage mapImage = map != null ? DrawingPlaneImage.FromRgba(map, width, height) : new DrawingPlaneImage(width, height);
                DrawingPlaneImage moved = DrawingFilterPrimitives.DisplacementMap(image, mapImage,
                    displacement.Scale * scaleX, displacement.Scale * scaleY,
                    ToChannel(displacement.XChannelSelector), ToChannel(displacement.YChannelSelector));
                byte[] all = moved.ToRgba();
                CopyRegion(all, width, output, width, region, region.Left, region.Top);
                return output;
            }

            case MatrixConvolutionImageFilter convolution:
            {
                if (input == null) { return output; }
                if (convolution.KernelUnitLength.HasValue)
                {
                    warning?.Invoke(DrawingSvgWarningKind.FilterAttributeIgnored,
                        "feConvolveMatrix kernelUnitLength is ignored: the kernel steps one device pixel.");
                }
                Rectangle region = ToPixels(convolution.Clip, userToPixel, width, height);
                if (region.Width <= 0 || region.Height <= 0) { return output; }
                int orderX = convolution.KernelSize.Width, orderY = convolution.KernelSize.Height;
                float[] compiled = convolution.Kernel;
                if (orderX < 1 || orderY < 1 || compiled == null || compiled.Length != orderX * orderY || convolution.Gain == 0f)
                {
                    CopyRegion(input, width, output, width, region, region.Left, region.Top);
                    return output;
                }
                //The compiler hands Skia's convention: the kernel rotated by 180 degrees and the gain
                //  1 / divisor - turned back into the SVG kernel and divisor here
                var kernel = new float[compiled.Length];
                for (int i = 0; i < compiled.Length; i++) { kernel[i] = compiled[compiled.Length - 1 - i]; }
                float divisor = 1f / convolution.Gain;
                DrawingEdgeMode edgeMode = convolution.TileMode switch
                {
                    SKShaderTileMode.Repeat => DrawingEdgeMode.Wrap,
                    SKShaderTileMode.Decal => DrawingEdgeMode.None,
                    _ => DrawingEdgeMode.Duplicate,
                };
                DrawingPlaneImage image = Crop(input, width, region);
                DrawingPlaneImage convolved = DrawingFilterPrimitives.ConvolveMatrix(image, orderX, orderY, kernel, divisor,
                    convolution.Bias / 255f, convolution.KernelOffset.X, convolution.KernelOffset.Y, edgeMode, !convolution.ConvolveAlpha);
                CopyRegion(convolved.ToRgba(), region.Width, output, width, new Rectangle(0, 0, region.Width, region.Height), region.Left, region.Top);
                return output;
            }

            case PaintImageFilter paint when IsNoise(paint.Paint?.Shader):
                return Turbulence(paint.Paint.Shader, paint.Clip, output, width, height, userToPixel);

            case ShaderImageFilter shader when IsNoise(shader.Shader):
                return Turbulence(shader.Shader, shader.Clip, output, width, height, userToPixel);

            case DistantLitDiffuseImageFilter f:
                return Lighting(false, DrawingLightSource.Distant(TurnDirection(f.Direction, userToPixel)), f.LightColor,
                    f.SurfaceScale, f.Kd, 1f, f.KernelUnitLength, f.Clip, input, output, width, height, userToPixel, warning);

            case DistantLitSpecularImageFilter f:
                return Lighting(true, DrawingLightSource.Distant(TurnDirection(f.Direction, userToPixel)), f.LightColor,
                    f.SurfaceScale, f.Ks, f.Shininess, f.KernelUnitLength, f.Clip, input, output, width, height, userToPixel, warning);

            case PointLitDiffuseImageFilter f:
                return Lighting(false, DrawingLightSource.Point(MapPoint(f.Location, userToPixel, scaleX, scaleY)), f.LightColor,
                    f.SurfaceScale, f.Kd, 1f, f.KernelUnitLength, f.Clip, input, output, width, height, userToPixel, warning);

            case PointLitSpecularImageFilter f:
                return Lighting(true, DrawingLightSource.Point(MapPoint(f.Location, userToPixel, scaleX, scaleY)), f.LightColor,
                    f.SurfaceScale, f.Ks, f.Shininess, f.KernelUnitLength, f.Clip, input, output, width, height, userToPixel, warning);

            case SpotLitDiffuseImageFilter f:
                return Lighting(false, Spot(f.Location, f.Target, f.SpecularExponent, f.CutoffAngle, userToPixel, scaleX, scaleY),
                    f.LightColor, f.SurfaceScale, f.Kd, 1f, f.KernelUnitLength, f.Clip, input, output, width, height, userToPixel, warning);

            case SpotLitSpecularImageFilter f:
                return Lighting(true, Spot(f.Location, f.Target, f.SpecularExponent, f.CutoffAngle, userToPixel, scaleX, scaleY),
                    f.LightColor, f.SurfaceScale, f.Ks, f.Shininess, f.KernelUnitLength, f.Clip, input, output, width, height, userToPixel, warning);

            default:
                return output;
        }
    }

    private static byte[] Morphology(DrawingMorphologyOperator operation, float radiusX, float radiusY, SKRect? clip,
        byte[] input, byte[] output, int width, int height, Matrix3x2 userToPixel, float scaleX, float scaleY)
    {
        if (input == null) { return output; }
        Rectangle region = ToPixels(clip, userToPixel, width, height);
        if (region.Width <= 0 || region.Height <= 0) { return output; }
        //"A negative or zero value disables the effect of the given filter primitive (i.e., the
        //  result is the filter input image)": a negative radius, or both zero (which the compiler
        //  already drops), disables it; ONE zero radius leaves that axis alone and the other still
        //  applies - what browsers do (radius="10 0" erodes horizontally). The radii are user units
        //  as written (fractions kept) and are rounded to whole pixels at device scale below
        if (!(radiusX >= 0f) || !(radiusY >= 0f) || (radiusX == 0f && radiusY == 0f))
        {
            CopyRegion(input, width, output, width, region, region.Left, region.Top);
            return output;
        }
        int pixelsX = RoundHalfUp(radiusX * scaleX);
        int pixelsY = RoundHalfUp(radiusY * scaleY);
        DrawingPlaneImage image = Crop(input, width, region);
        DrawingPlaneImage result = DrawingFilterPrimitives.Morphology(image, operation, pixelsX, pixelsY);
        CopyRegion(result.ToRgba(), region.Width, output, width, new Rectangle(0, 0, region.Width, region.Height), region.Left, region.Top);
        return output;
    }

    private static byte[] Turbulence(SKShader shader, SKRect? clip, byte[] output, int width, int height, Matrix3x2 userToPixel)
    {
        Rectangle region = ToPixels(clip, userToPixel, width, height);
        if (region.Width <= 0 || region.Height <= 0) { return output; }
        if (!Matrix3x2.Invert(userToPixel, out Matrix3x2 pixelToUser)) { return output; }

        var settings = new DrawingTurbulence();
        switch (shader)
        {
            case PerlinNoiseFractalNoiseShader f:
                settings.Type = DrawingTurbulenceType.FractalNoise;
                settings.BaseFrequencyX = f.BaseFrequencyX;
                settings.BaseFrequencyY = f.BaseFrequencyY;
                settings.NumOctaves = f.NumOctaves;
                settings.Seed = f.Seed;
                break;
            case PerlinNoiseTurbulenceShader t:
                settings.Type = DrawingTurbulenceType.Turbulence;
                settings.BaseFrequencyX = t.BaseFrequencyX;
                settings.BaseFrequencyY = t.BaseFrequencyY;
                settings.NumOctaves = t.NumOctaves;
                settings.Seed = t.Seed;
                break;
        }
        if (!(settings.BaseFrequencyX >= 0.0) || !(settings.BaseFrequencyY >= 0.0) || settings.NumOctaves < 0
            || !Double.IsFinite(settings.BaseFrequencyX) || !Double.IsFinite(settings.BaseFrequencyY) || !Double.IsFinite(settings.Seed))
        {
            return output;
        }
        //stitchTiles="stitch" compiles to a shader with a tile size (the subregion in whole user
        //  units); the stitching tile is the primitive's subregion itself, in user units
        if (clip.HasValue && IsStitched(shader))
        {
            settings.StitchTiles = true;
            settings.Tile = new RectangleF(clip.Value.Left, clip.Value.Top, clip.Value.Width, clip.Value.Height);
        }

        Matrix3x2 regionToUser = Matrix3x2.CreateTranslation(region.Left, region.Top) * pixelToUser;
        DrawingPlaneImage noise = DrawingFilterPrimitives.Turbulence(region.Width, region.Height, settings, regionToUser);
        CopyRegion(noise.ToRgba(), region.Width, output, width, new Rectangle(0, 0, region.Width, region.Height), region.Left, region.Top);
        return output;
    }

    private static byte[] Lighting(bool specular, DrawingLightSource light, SKColor lightColor, float surfaceScale,
        float constant, float exponent, SKSize? kernelUnitLength, SKRect? clip, byte[] input, byte[] output, int width, int height,
        Matrix3x2 userToPixel, Action<DrawingSvgWarningKind, string> warning)
    {
        if (kernelUnitLength.HasValue)
        {
            warning?.Invoke(DrawingSvgWarningKind.FilterAttributeIgnored,
                "Lighting kernelUnitLength is ignored: surface normals step one device pixel.");
        }
        if (input == null) { return output; }
        Rectangle region = ToPixels(clip, userToPixel, width, height);
        if (region.Width <= 0 || region.Height <= 0) { return output; }

        //The light's colour is already in the primitive's colour space (converted by the compiler)
        var color = new Vector3(lightColor.Red / 255f, lightColor.Green / 255f, lightColor.Blue / 255f);

        //Positions arrive in layer pixels; the cropped image starts at the region's corner
        if (light.Kind != DrawingLightSourceKind.Distant)
        {
            light = Offset(light, -region.Left, -region.Top);
        }
        DrawingPlaneImage image = Crop(input, width, region);
        DrawingPlaneImage lit = specular
            ? DrawingFilterPrimitives.SpecularLighting(image, light, color, surfaceScale, constant, exponent)
            : DrawingFilterPrimitives.DiffuseLighting(image, light, color, surfaceScale, constant);
        CopyRegion(lit.ToRgba(), region.Width, output, width, new Rectangle(0, 0, region.Width, region.Height), region.Left, region.Top);
        return output;
    }

    private static DrawingLightSource Offset(DrawingLightSource light, float dx, float dy)
    {
        var position = new Vector3(light.Position.X + dx, light.Position.Y + dy, light.Position.Z);
        if (light.Kind == DrawingLightSourceKind.Point) { return DrawingLightSource.Point(position); }
        var pointsAt = new Vector3(light.PointsAt.X + dx, light.PointsAt.Y + dy, light.PointsAt.Z);
        return DrawingLightSource.Spot(position, pointsAt, light.SpecularExponent, light.LimitingConeAngle);
    }

    private static DrawingLightSource Spot(SKPoint3 location, SKPoint3 target, float exponent, float cutoffAngle,
        Matrix3x2 userToPixel, float scaleX, float scaleY)
    {
        //The compiler passes 90 degrees when the document sets no cone (or an angle outside -90..90):
        //  a cone of 90 degrees or more limits nothing the light reaches anyway, so it is no cone
        float? cone = Single.IsFinite(cutoffAngle) && MathF.Abs(cutoffAngle) < 90f ? cutoffAngle : null;
        return DrawingLightSource.Spot(MapPoint(location, userToPixel, scaleX, scaleY), MapPoint(target, userToPixel, scaleX, scaleY),
            exponent, cone);
    }

    //A user-space light position in pixels: x and y through the transform, z by the mean scale
    private static Vector3 MapPoint(SKPoint3 point, Matrix3x2 userToPixel, float scaleX, float scaleY)
    {
        Vector2 xy = MapXY(point.X, point.Y, userToPixel);
        return new Vector3(xy.X, xy.Y, point.Z * ((scaleX + scaleY) / 2f));
    }

    private static Vector2 MapXY(float x, float y, Matrix3x2 m)
        => new Vector2((x * m.M11) + (y * m.M21) + m.M31, (x * m.M12) + (y * m.M22) + m.M32);

    //A distant light's direction under the transform: unchanged by a plain scale (the common case,
    //  kept bit for bit); otherwise its xy part turns with the transform and keeps its length, so the
    //  elevation stays the same
    private static Vector3 TurnDirection(SKPoint3 direction, Matrix3x2 m)
    {
        var d = new Vector3(direction.X, direction.Y, direction.Z);
        if (m.M12 == 0f && m.M21 == 0f && m.M11 == m.M22 && m.M11 > 0f) { return d; }
        float x = (d.X * m.M11) + (d.Y * m.M21);
        float y = (d.X * m.M12) + (d.Y * m.M22);
        float before = MathF.Sqrt((d.X * d.X) + (d.Y * d.Y));
        float after = MathF.Sqrt((x * x) + (y * y));
        if (!(after > 0f)) { return d; }
        return new Vector3(x * before / after, y * before / after, d.Z);
    }

    private static DrawingColorChannel ToChannel(SKColorChannel channel)
        => channel switch
        {
            SKColorChannel.R => DrawingColorChannel.R,
            SKColorChannel.G => DrawingColorChannel.G,
            SKColorChannel.B => DrawingColorChannel.B,
            _ => DrawingColorChannel.A,
        };

    private static int RoundHalfUp(float value) => (int)MathF.Floor(value + 0.5f);

    // <summary>
    // A user-space rectangle in layer pixels: the bounds of its mapped corners, rounded out (floor
    // of the low edges, ceiling of the high ones), optionally clipped to the layer. No rectangle is
    // the whole layer.
    // </summary>
    public static Rectangle ToPixels(SKRect? rect, Matrix3x2 userToPixel, int width, int height, bool clipToImage = true)
    {
        if (!rect.HasValue) { return new Rectangle(0, 0, width, height); }
        SKRect r = rect.Value;
        Vector2 a = MapXY(r.Left, r.Top, userToPixel), b = MapXY(r.Right, r.Top, userToPixel);
        Vector2 c = MapXY(r.Left, r.Bottom, userToPixel), d = MapXY(r.Right, r.Bottom, userToPixel);
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X));
        float maxX = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
        float minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        if (!Single.IsFinite(minX) || !Single.IsFinite(maxX) || !Single.IsFinite(minY) || !Single.IsFinite(maxY))
        {
            return Rectangle.Empty;
        }
        long left = (long)MathF.Floor(minX), top = (long)MathF.Floor(minY);
        long right = (long)MathF.Ceiling(maxX), bottom = (long)MathF.Ceiling(maxY);
        if (clipToImage)
        {
            left = Math.Max(0, left);
            top = Math.Max(0, top);
            right = Math.Min(width, right);
            bottom = Math.Min(height, bottom);
        }
        if (right <= left || bottom <= top) { return Rectangle.Empty; }
        left = Math.Clamp(left, Int32.MinValue / 4, Int32.MaxValue / 4);
        top = Math.Clamp(top, Int32.MinValue / 4, Int32.MaxValue / 4);
        right = Math.Clamp(right, left, Int32.MaxValue / 4);
        bottom = Math.Clamp(bottom, top, Int32.MaxValue / 4);
        return new Rectangle((int)left, (int)top, (int)(right - left), (int)(bottom - top));
    }

    //The pixels of one rectangle of a layer as a plane image of the rectangle's size
    private static DrawingPlaneImage Crop(byte[] rgba, int width, Rectangle region)
    {
        var bytes = new byte[region.Width * region.Height * 4];
        for (int y = 0; y < region.Height; y++)
        {
            Buffer.BlockCopy(rgba, (((region.Top + y) * width) + region.Left) * 4, bytes, y * region.Width * 4, region.Width * 4);
        }
        return DrawingPlaneImage.FromRgba(bytes, region.Width, region.Height);
    }

    //Copies a rectangle of one RGBA buffer into another at (left, top)
    private static void CopyRegion(byte[] source, int sourceWidth, byte[] destination, int destinationWidth, Rectangle area, int left, int top)
    {
        for (int y = 0; y < area.Height; y++)
        {
            Buffer.BlockCopy(source, (((area.Top + y) * sourceWidth) + area.Left) * 4,
                destination, (((top + y) * destinationWidth) + left) * 4, area.Width * 4);
        }
    }
}
