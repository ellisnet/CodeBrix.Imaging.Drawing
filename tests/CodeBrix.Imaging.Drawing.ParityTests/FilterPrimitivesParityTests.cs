extern alias noskia;
extern alias skia;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
#if !GRAPHICSCORE
using CodeBrix.SkiaSvg;
#endif
using SilverAssertions;
#if !GRAPHICSCORE
using SkiaSharp;
#endif
using Xunit;
using NPl = noskia::CodeBrix.Imaging.Drawing.Planes;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using NSvg = CodeBrix.Imaging.Drawing.NoSkia.Svg;
using SPl = skia::CodeBrix.Imaging.Drawing.Planes;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SSvg = CodeBrix.Imaging.Drawing.Svg;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// The SVG filter primitives both packages evaluate with SHARED managed code - feTile,
/// feMorphology, feDisplacementMap, feConvolveMatrix, feTurbulence and the lighting primitives.
/// The pixel code (DrawingFilterPrimitives on plane images) gives the SAME BITS through both
/// assemblies; the filter samples drawn by the two packages' SVG renderers agree within the image
/// tolerance (their inputs come from two rasterizers); and for the primitives where Skia's own
/// native filters follow the same arithmetic (tiling, morphology, convolution, displacement) the
/// managed result agrees with the CodeBrix.SkiaSvg reference stack within the ordinary tolerance.
/// Turbulence and lighting are NOT compared with Skia's native filters: Skia's Perlin lattice and
/// its lighting normals differ from the specification's reference (the managed results agree with
/// the resvg test suite's references instead - see the maintainer notes).
/// </summary>
public class FilterPrimitivesParityTests
{
    private const int Width = 120;
    private const int Height = 90;

    private static byte[] Rgba(int seed)
    {
        var rgba = new byte[Width * Height * 4];
        for (int i = 0, o = 0; i < Width * Height; i++, o += 4)
        {
            int x = i % Width, y = i / Width;
            rgba[o] = (byte)((x * 255 / Width) ^ seed);
            rgba[o + 1] = (byte)((y * 255 / Height) + seed);
            rgba[o + 2] = (byte)((x * y) & 255);
            rgba[o + 3] = (byte)(((x / 6) + (y / 6) + seed) % 4 == 0 ? 0 : 255 - ((x * 3) & 127));
        }
        return rgba;
    }

    private static byte[] Bits(float[] r, float[] g, float[] b, float[] a)
    {
        var bytes = new byte[(r.Length + g.Length + b.Length + a.Length) * 4];
        int o = 0;
        foreach (float[] plane in new[] { r, g, b, a })
        {
            Buffer.BlockCopy(plane, 0, bytes, o, plane.Length * 4);
            o += plane.Length * 4;
        }
        return bytes;
    }

    private static byte[] Bits(SPl.DrawingPlaneImage image) => Bits(image.R.Data, image.G.Data, image.B.Data, image.A.Data);

    private static byte[] Bits(NPl.DrawingPlaneImage image) => Bits(image.R.Data, image.G.Data, image.B.Data, image.A.Data);

    /// <summary>The primitive configurations compared through both assemblies, as xUnit theory data.</summary>
    public static IEnumerable<object[]> Operations()
    {
        foreach (string name in new[] { "tile", "dilate", "erode", "displacement", "convolve", "convolve-preserve-alpha",
            "turbulence", "fractal-stitched", "diffuse-spot", "diffuse-distant", "specular-point" })
        {
            yield return new object[] { name };
        }
    }

    private static byte[] RunSkia(string operation)
    {
        SPl.DrawingPlaneImage input = SPl.DrawingPlaneImage.FromRgba(Rgba(3), Width, Height);
        SPl.DrawingPlaneImage map = SPl.DrawingPlaneImage.FromRgba(Rgba(77), Width, Height);
        return Bits(operation switch
        {
            "tile" => SPl.DrawingFilterPrimitives.Tile(input, new Rectangle(7, 5, 23, 17), new Rectangle(0, 0, Width, Height)),
            "dilate" => SPl.DrawingFilterPrimitives.Morphology(input, SPl.DrawingMorphologyOperator.Dilate, 3, 2),
            "erode" => SPl.DrawingFilterPrimitives.Morphology(input, SPl.DrawingMorphologyOperator.Erode, 1, 4),
            "displacement" => SPl.DrawingFilterPrimitives.DisplacementMap(input, map, 21f, -13f, SPl.DrawingColorChannel.R, SPl.DrawingColorChannel.A),
            "convolve" => SPl.DrawingFilterPrimitives.ConvolveMatrix(input, 3, 3, new float[] { -2, -1, 0, -1, 1, 1, 0, 1, 2 }, 1f, 0.15f, 1, 1,
                SPl.DrawingEdgeMode.Duplicate, false),
            "convolve-preserve-alpha" => SPl.DrawingFilterPrimitives.ConvolveMatrix(input, 5, 1, new float[] { 1, 2, 3, 2, 1 }, 9f, 0f, 0, 0,
                SPl.DrawingEdgeMode.Wrap, true),
            "turbulence" => SPl.DrawingFilterPrimitives.Turbulence(Width, Height, new SPl.DrawingTurbulence
            {
                Type = SPl.DrawingTurbulenceType.Turbulence, BaseFrequencyX = 0.05, BaseFrequencyY = 0.03, NumOctaves = 3, Seed = 7,
            }, Matrix3x2.CreateScale(0.5f) * Matrix3x2.CreateTranslation(10f, 20f)),
            "fractal-stitched" => SPl.DrawingFilterPrimitives.Turbulence(Width, Height, new SPl.DrawingTurbulence
            {
                Type = SPl.DrawingTurbulenceType.FractalNoise, BaseFrequencyX = 0.09, BaseFrequencyY = 0.09, NumOctaves = 4, Seed = -3,
                StitchTiles = true, Tile = new RectangleF(0, 0, 40, 30),
            }, Matrix3x2.Identity),
            "diffuse-spot" => SPl.DrawingFilterPrimitives.DiffuseLighting(input,
                SPl.DrawingLightSource.Spot(new Vector3(20f, 15f, 50f), new Vector3(80f, 70f, 0f), 3f, 30f), new Vector3(1f, 0.85f, 0.7f), 4f, 1.1f),
            "diffuse-distant" => SPl.DrawingFilterPrimitives.DiffuseLighting(input, SPl.DrawingLightSource.Distant(225f, 35f), Vector3.One, 6f, 1f),
            _ => SPl.DrawingFilterPrimitives.SpecularLighting(input, SPl.DrawingLightSource.Point(new Vector3(60f, 30f, 40f)),
                new Vector3(0.9f, 1f, 0.8f), 3f, 1.2f, 14f),
        });
    }

    private static byte[] RunNoSkia(string operation)
    {
        NPl.DrawingPlaneImage input = NPl.DrawingPlaneImage.FromRgba(Rgba(3), Width, Height);
        NPl.DrawingPlaneImage map = NPl.DrawingPlaneImage.FromRgba(Rgba(77), Width, Height);
        return Bits(operation switch
        {
            "tile" => NPl.DrawingFilterPrimitives.Tile(input, new Rectangle(7, 5, 23, 17), new Rectangle(0, 0, Width, Height)),
            "dilate" => NPl.DrawingFilterPrimitives.Morphology(input, NPl.DrawingMorphologyOperator.Dilate, 3, 2),
            "erode" => NPl.DrawingFilterPrimitives.Morphology(input, NPl.DrawingMorphologyOperator.Erode, 1, 4),
            "displacement" => NPl.DrawingFilterPrimitives.DisplacementMap(input, map, 21f, -13f, NPl.DrawingColorChannel.R, NPl.DrawingColorChannel.A),
            "convolve" => NPl.DrawingFilterPrimitives.ConvolveMatrix(input, 3, 3, new float[] { -2, -1, 0, -1, 1, 1, 0, 1, 2 }, 1f, 0.15f, 1, 1,
                NPl.DrawingEdgeMode.Duplicate, false),
            "convolve-preserve-alpha" => NPl.DrawingFilterPrimitives.ConvolveMatrix(input, 5, 1, new float[] { 1, 2, 3, 2, 1 }, 9f, 0f, 0, 0,
                NPl.DrawingEdgeMode.Wrap, true),
            "turbulence" => NPl.DrawingFilterPrimitives.Turbulence(Width, Height, new NPl.DrawingTurbulence
            {
                Type = NPl.DrawingTurbulenceType.Turbulence, BaseFrequencyX = 0.05, BaseFrequencyY = 0.03, NumOctaves = 3, Seed = 7,
            }, Matrix3x2.CreateScale(0.5f) * Matrix3x2.CreateTranslation(10f, 20f)),
            "fractal-stitched" => NPl.DrawingFilterPrimitives.Turbulence(Width, Height, new NPl.DrawingTurbulence
            {
                Type = NPl.DrawingTurbulenceType.FractalNoise, BaseFrequencyX = 0.09, BaseFrequencyY = 0.09, NumOctaves = 4, Seed = -3,
                StitchTiles = true, Tile = new RectangleF(0, 0, 40, 30),
            }, Matrix3x2.Identity),
            "diffuse-spot" => NPl.DrawingFilterPrimitives.DiffuseLighting(input,
                NPl.DrawingLightSource.Spot(new Vector3(20f, 15f, 50f), new Vector3(80f, 70f, 0f), 3f, 30f), new Vector3(1f, 0.85f, 0.7f), 4f, 1.1f),
            "diffuse-distant" => NPl.DrawingFilterPrimitives.DiffuseLighting(input, NPl.DrawingLightSource.Distant(225f, 35f), Vector3.One, 6f, 1f),
            _ => NPl.DrawingFilterPrimitives.SpecularLighting(input, NPl.DrawingLightSource.Point(new Vector3(60f, 30f, 40f)),
                new Vector3(0.9f, 1f, 0.8f), 3f, 1.2f, 14f),
        });
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public void The_filter_primitive_pixel_code_gives_the_same_bits_in_both_assemblies(string operation)
        => RunSkia(operation).Should().Equal(RunNoSkia(operation));

    /// <summary>The filter samples, as xUnit theory data.</summary>
    public static IEnumerable<object[]> FilterSamples()
    {
        foreach (string name in SvgTestAssets.GetFilterSampleNames())
        {
            yield return new object[] { name };
        }
    }

    [Theory]
    [MemberData(nameof(FilterSamples))]
    public void Every_filter_sample_renders_alike_in_both_flavours(string sampleName)
    {
        //Arrange
        string path = SvgTestAssets.GetFilterSvgPath(sampleName);
        using var skiaSvg = new SSvg.DrawingSvg();
        using var noSkiaSvg = new NSvg.DrawingSvg();
        skiaSvg.Load(path).Should().BeTrue();
        noSkiaSvg.Load(path).Should().BeTrue();

        //Act
        byte[] skiaPng = skiaSvg.RasterizeToPng(SvgTestAssets.RasterScale);
        byte[] noSkiaPng = noSkiaSvg.RasterizeToPng(SvgTestAssets.RasterScale);

        //Assert
        (double maxMean, double maxFraction) = SvgTestAssets.GetFlavourTolerance(sampleName);
        ImageComparison.AssertSimilar(skiaPng, noSkiaPng, $"SVG filter sample '{sampleName}' (Skia flavour vs NoSkia flavour)",
            maxMean, maxFraction);
        skiaSvg.Warnings.Select(w => w.Kind + ": " + w.Message).Should().Equal(noSkiaSvg.Warnings.Select(w => w.Kind + ": " + w.Message));
    }

    [Theory]
    [InlineData(0.4)]
    [InlineData(1.7)]
    [InlineData(3.2)]
    public void The_animated_filter_sample_plays_alike_in_both_flavours(double time)
    {
        //Arrange - the filtered groups' content moves (SMIL); the filters are evaluated per frame
        string path = SvgTestAssets.GetFilterSvgPath("anim-lit-wobble");
        var size = new Size(480, 320);
        using var skiaSvg = new SSvg.DrawingSvg();
        using var noSkiaSvg = new NSvg.DrawingSvg();
        skiaSvg.Load(path).Should().BeTrue();
        noSkiaSvg.Load(path).Should().BeTrue();
        using var skiaSession = new SSession(new SSessionOptions { CalibrationSize = size, LayerOpacity = 255 });
        using var noSkiaSession = new NSession(new NSessionOptions { CalibrationSize = size, LayerOpacity = 255 });
        skiaSession.AddLayer("Svg", Color.White);
        noSkiaSession.AddLayer("Svg", Color.White);
        SSvg.DrawingSvgShape skiaShape = SSvg.DrawingSvgSessionExtensions.DrawSvg(skiaSession, skiaSvg, new RectangleF(0, 0, 480, 320));
        NSvg.DrawingSvgShape noSkiaShape = NSvg.DrawingSvgSessionExtensions.DrawSvg(noSkiaSession, noSkiaSvg, new RectangleF(0, 0, 480, 320));
        skiaShape.PlayDocumentAnimations = true;
        noSkiaShape.PlayDocumentAnimations = true;

        //Act
        skiaShape.Time = time;
        noSkiaShape.Time = time;
        byte[] skiaPng = skiaSession.ExportPng(size, includeBackground: true);
        byte[] noSkiaPng = noSkiaSession.ExportPng(size, includeBackground: true);

        //Assert
        ImageComparison.AssertSimilar(skiaPng, noSkiaPng, $"animated filter sample at {time} s (Skia flavour vs NoSkia flavour)");
    }

#if !GRAPHICSCORE
    //The CodeBrix.SkiaSvg reference stack is SkiaSharp-based; the GraphicsCore parity suite, which
    //compiles this file with the GraphicsCore flavour in the skia seat, leaves these comparisons to
    //this suite (they do not involve the skia seat).
    [Theory]
    [InlineData("tile")]
    [InlineData("morphology")]
    [InlineData("convolve")]
    [InlineData("displacement")]
    public void Where_skia_native_filters_follow_the_same_arithmetic_the_managed_result_agrees(string sampleName)
    {
        //Arrange
        string path = SvgTestAssets.GetFilterSvgPath(sampleName);
        using var noSkiaSvg = new NSvg.DrawingSvg();
        noSkiaSvg.Load(path).Should().BeTrue();

        //Act
        byte[] native = RasterizeWithSkiaSvg(path, SvgTestAssets.RasterScale);
        byte[] managed = noSkiaSvg.RasterizeToPng(SvgTestAssets.RasterScale);

        //Assert
        ImageComparison.AssertSimilar(native, managed, $"SVG filter sample '{sampleName}' (CodeBrix.SkiaSvg native filters vs managed)");
    }

    //The CodeBrix.SkiaSvg stack, Skia's own filters (the samples draw no text)
    private static byte[] RasterizeWithSkiaSvg(string svgPath, float scale)
    {
        using var svg = new SKSvg();
        svg.Settings.TypefaceProviders.Clear();
        using FileStream stream = File.OpenRead(svgPath);
        svg.Load(stream);
        SKPicture picture = svg.Picture;
        SKRect bounds = picture.CullRect;
        int width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        using SKSurface surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(scale);
        canvas.Translate(-bounds.Left, -bounds.Top);
        canvas.DrawPicture(picture);
        canvas.Flush();
        using SKImage image = surface.Snapshot();
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
#endif
}
