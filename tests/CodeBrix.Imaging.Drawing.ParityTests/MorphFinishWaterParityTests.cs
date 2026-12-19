extern alias noskia;
extern alias skia;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Formats.Png;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
using NCanvas = noskia::CodeBrix.Imaging.Drawing.NoSkia;
using NE = noskia::CodeBrix.Imaging.Drawing.Effects;
using NFo = noskia::CodeBrix.Imaging.Drawing.Formations;
using NI = noskia::CodeBrix.Imaging.Drawing.Images;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NPl = noskia::CodeBrix.Imaging.Drawing.Planes;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using NStr = noskia::CodeBrix.Imaging.Drawing.Strokes;
using NW = noskia::CodeBrix.Imaging.Drawing.Water;
using SE = skia::CodeBrix.Imaging.Drawing.Effects;
using SFo = skia::CodeBrix.Imaging.Drawing.Formations;
using SI = skia::CodeBrix.Imaging.Drawing.Images;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SPl = skia::CodeBrix.Imaging.Drawing.Planes;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SStr = skia::CodeBrix.Imaging.Drawing.Strokes;
using SW = skia::CodeBrix.Imaging.Drawing.Water;
#if GRAPHICSCORE
using SkiaSharp = CodeBrix.GraphicsCore.Skia;
#endif

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Stroke-level transitions, the surface finish and the water through both assemblies. Computed in
/// shared managed code and compared EXACTLY (SHA-256 of the float bits, or round-trip text): the
/// rasteriser's output for a transition at several fractions and its height pass; the finish lighting a
/// plane image; a refraction (ripples with walls, glints, caustic light; a height picture) and a
/// reflection on plane images; the ripple field's queries and live drops. Drawn through sessions (a
/// finished layer, a refracted and a reflected layer, a live session refraction) within the image
/// tolerance.
/// </summary>
public class MorphFinishWaterParityTests
{
    private static readonly Size Frame = new Size(160, 120);

    private static string Hash(float[] values) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(values.AsSpan())));

    private static string Hash(SPl.DrawingPlaneImage image) => Hash(image.R.Data) + Hash(image.G.Data) + Hash(image.B.Data) + Hash(image.A.Data);

    private static string Hash(NPl.DrawingPlaneImage image) => Hash(image.R.Data) + Hash(image.G.Data) + Hash(image.B.Data) + Hash(image.A.Data);

    private static string Text(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    //One painting's records as plain values, given to both assemblies
    private static List<(float X, float Y, float L, float W, float A, float Bend, Color C, ushort Tip, uint Seed, float Start, float End)> Specs(long seed, float dx)
    {
        var random = new SPl.DrawingRandom(seed);
        var list = new List<(float, float, float, float, float, float, Color, ushort, uint, float, float)>();
        for (int i = 0; i < 120; i++)
        {
            float start = (float)random.Uniform(0, 1);
            list.Add(((float)random.Uniform(-5, 165) + dx, (float)random.Uniform(-5, 125), (float)random.Uniform(8, 36), (float)random.Uniform(2, 9),
                (float)random.Uniform(-180, 180), (float)random.Uniform(-0.25, 0.25),
                Color.FromRgba((byte)random.NextInt(256), (byte)random.NextInt(256), (byte)random.NextInt(256), (byte)random.NextInt(120, 256)),
                (ushort)random.NextInt(3), (uint)random.NextInt(1 << 30), start, start + (float)random.Uniform(0, 1)));
        }
        return list;
    }

    private static SStr.BrushStrokeSet SSet(long seed, float dx)
        => new SStr.BrushStrokeSet(Specs(seed, dx).Select(s => new SStr.BrushStrokeRecord(new PointF(s.X, s.Y), s.L, s.W, s.A, s.C)
        {
            Bend = s.Bend, Tip = s.Tip, Seed = s.Seed, StartTime = s.Start, EndTime = s.End,
        }));

    private static NStr.BrushStrokeSet NSet(long seed, float dx)
        => new NStr.BrushStrokeSet(Specs(seed, dx).Select(s => new NStr.BrushStrokeRecord(new PointF(s.X, s.Y), s.L, s.W, s.A, s.C)
        {
            Bend = s.Bend, Tip = s.Tip, Seed = s.Seed, StartTime = s.Start, EndTime = s.End,
        }));

    private static float TipValue(int which, int x, int y) => which == 0 ? 0.3f + (0.7f * (((x * 5) + (y * 3)) % 7) / 6f) : ((x + y) % 4 == 0 ? 0.1f : 0.95f);

    private static SStr.BrushTips STips()
    {
        var a = new SPl.DrawingPlane(24, 6);
        var b = new SPl.DrawingPlane(9, 9);
        a.Fill((x, y) => TipValue(0, x, y));
        b.Fill((x, y) => TipValue(1, x, y));
        return new SStr.BrushTips(32, 8, new[] { new SStr.BrushTip(a, b), new SStr.BrushTip(b) });
    }

    private static NStr.BrushTips NTips()
    {
        var a = new NPl.DrawingPlane(24, 6);
        var b = new NPl.DrawingPlane(9, 9);
        a.Fill((x, y) => TipValue(0, x, y));
        b.Fill((x, y) => TipValue(1, x, y));
        return new NStr.BrushTips(32, 8, new[] { new NStr.BrushTip(a, b), new NStr.BrushTip(b) });
    }

    private static (SS.BrushStrokesShape S, NS.BrushStrokesShape N) Morphs()
    {
        float[] weights = Enumerable.Range(0, 120).Select(i => (i % 4) / 3f).ToArray();
        SStr.BrushStrokeMorph sm = SStr.BrushStrokeMorph.Pair(SSet(3, 0f), SSet(4, 5f).WithOwnWeights(weights), new SStr.StrokePairingOptions { Seed = 2 });
        NStr.BrushStrokeMorph nm = NStr.BrushStrokeMorph.Pair(NSet(3, 0f), NSet(4, 5f).WithOwnWeights(weights), new NStr.StrokePairingOptions { Seed = 2 });
        SS.BrushStrokesShape s = SS.BrushStrokesShape.Morph(sm, new SS.BrushStrokesOptions { HeadSoftness = 0.1f }, new SFo.DirectionalArrivalOrder(20f), 0.35f);
        NS.BrushStrokesShape n = NS.BrushStrokesShape.Morph(nm, new NS.BrushStrokesOptions { HeadSoftness = 0.1f }, new NFo.DirectionalArrivalOrder(20f), 0.35f);
        s.Tips = STips();
        n.Tips = NTips();
        return (s, n);
    }

    private static SW.RippleField SField(bool walls)
        => new SW.RippleField(new RectangleF(0f, 0f, 320f, 240f), new SW.RippleOptions { Walls = walls, Wavelength = 14f })
            .WithDrops(new[] { new SW.RippleDrop(new PointF(90f, 80f), 0.3), new SW.RippleDrop(new PointF(230f, 160f), 0.9) { Strength = 0.8f, Size = 1.4f } })
            .WithRain(new SW.RippleRain(4f, 11))
            .WithSwell(SW.RippleSwell.Gentle(5, 150f, 0.5f));

    private static NW.RippleField NField(bool walls)
        => new NW.RippleField(new RectangleF(0f, 0f, 320f, 240f), new NW.RippleOptions { Walls = walls, Wavelength = 14f })
            .WithDrops(new[] { new NW.RippleDrop(new PointF(90f, 80f), 0.3), new NW.RippleDrop(new PointF(230f, 160f), 0.9) { Strength = 0.8f, Size = 1.4f } })
            .WithRain(new NW.RippleRain(4f, 11))
            .WithSwell(NW.RippleSwell.Gentle(5, 150f, 0.5f));

    private static SPl.DrawingPlaneImage SPicture()
    {
        var image = new SPl.DrawingPlaneImage(Frame.Width, Frame.Height);
        image.Fill((x, y) => new Vector4(((x / 6) + (y / 6)) % 2 == 0 ? 0.8f : 0.25f, x / 160f, 1f - (y / 120f), y > 80 ? 0f : 0.95f));
        return image;
    }

    private static NPl.DrawingPlaneImage NPicture()
    {
        var image = new NPl.DrawingPlaneImage(Frame.Width, Frame.Height);
        image.Fill((x, y) => new Vector4(((x / 6) + (y / 6)) % 2 == 0 ? 0.8f : 0.25f, x / 160f, 1f - (y / 120f), y > 80 ? 0f : 0.95f));
        return image;
    }

    [Fact]
    public void A_stroke_level_transition_and_its_height_pass_give_the_same_bits()
    {
        //Arrange
        (SS.BrushStrokesShape s, NS.BrushStrokesShape n) = Morphs();
        Matrix3x2 transform = Matrix3x2.CreateRotation(0.04f) * Matrix3x2.CreateTranslation(1.5f, -2.25f);

        foreach (float fraction in new[] { 0f, 0.2f, 0.5f, 0.77f, 1f })
        {
            //Act
            s.MorphFraction = fraction;
            n.MorphFraction = fraction;
            SPl.DrawingPlaneImage si = s.RenderToPlaneImage(Frame, transform, 3.0);
            NPl.DrawingPlaneImage ni = n.RenderToPlaneImage(Frame, transform, 3.0);
            SPl.DrawingPlane sh = s.RenderHeightPlane(Frame, transform, 1.2);
            NPl.DrawingPlane nh = n.RenderHeightPlane(Frame, transform, 1.2);

            //Assert
            Hash(si).Should().Be(Hash(ni));
            Hash(sh.Data).Should().Be(Hash(nh.Data));
        }
        s.Transition.Pairs.Select(p => p.ToString()).Should().Equal(n.Transition.Pairs.Select(p => p.ToString()));
        for (int k = 0; k < s.Transition.Count; k += 7)
        {
            SStr.BrushStrokeRecord a = s.Transition.RecordAt(k, 0.37f, out float pa);
            NStr.BrushStrokeRecord b = n.Transition.RecordAt(k, 0.37f, out float pb);
            $"{Text(a.Center.X)} {Text(a.Center.Y)} {Text(a.Angle)} {Text(a.Bend)} {a.Color} {Text(pa)}".Should()
                .Be($"{Text(b.Center.X)} {Text(b.Center.Y)} {Text(b.Angle)} {Text(b.Bend)} {b.Color} {Text(pb)}");
        }
    }

    [Fact]
    public void The_surface_finish_on_a_plane_image_gives_the_same_bits()
    {
        //Arrange
        (SS.BrushStrokesShape s, NS.BrushStrokesShape n) = Morphs();
        s.MorphFraction = n.MorphFraction = 1f;
        var sf = new SE.SurfaceFinish { LightAngle = 300f, LightElevation = 28f, Relief = 0.8f, Impasto = 1.4f, Gloss = 0.4f, Weave = new SE.CanvasWeave { Spacing = 2.5f, Irregularity = 0.6f, Angle = 12f, Seed = 7 } };
        var nf = new NE.SurfaceFinish { LightAngle = 300f, LightElevation = 28f, Relief = 0.8f, Impasto = 1.4f, Gloss = 0.4f, Weave = new NE.CanvasWeave { Spacing = 2.5f, Irregularity = 0.6f, Angle = 12f, Seed = 7 } };
        Matrix3x2 map = Matrix3x2.CreateScale(1.3f) * Matrix3x2.CreateTranslation(-4f, 3f);

        //Act
        SPl.DrawingPlaneImage si = SPicture();
        NPl.DrawingPlaneImage ni = NPicture();
        sf.ApplyTo(si, s.RenderHeightPlane(Frame, Matrix3x2.Identity, 5.0), map);
        nf.ApplyTo(ni, n.RenderHeightPlane(Frame, Matrix3x2.Identity, 5.0), map);

        //Assert
        Hash(si).Should().Be(Hash(ni));
        si.ToRgba().Should().NotEqual(SPicture().ToRgba());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refraction_and_a_reflection_on_plane_images_give_the_same_bits(bool walls)
    {
        //Arrange
        var sr = new SW.WaterRefraction(SW.WaterSource.Ripples(SField(walls))) { Strength = 9f, Glints = new SW.WaterGlints { Sharpness = 30f }, Caustics = new SW.CausticLight { Frequency = 0.05f, Seed = 3 } };
        var nr = new NW.WaterRefraction(NW.WaterSource.Ripples(NField(walls))) { Strength = 9f, Glints = new NW.WaterGlints { Sharpness = 30f }, Caustics = new NW.CausticLight { Frequency = 0.05f, Seed = 3 } };
        var sReflection = new SW.WaterReflection(70f) { Water = SW.WaterSource.Ripples(SField(walls)), Gap = 2f, Streak = 4f };
        var nReflection = new NW.WaterReflection(70f) { Water = NW.WaterSource.Ripples(NField(walls)), Gap = 2f, Streak = 4f };
        Matrix3x2 map = Matrix3x2.CreateScale(0.5f) * Matrix3x2.CreateRotation(0.1f);

        foreach (double t in new[] { 1.1, 2.6, 4.0 })
        {
            //Act
            SPl.DrawingPlaneImage si = SPicture();
            NPl.DrawingPlaneImage ni = NPicture();
            sr.ApplyTo(si, t, map);
            nr.ApplyTo(ni, t, map);
            sReflection.ApplyTo(si, t, map);
            nReflection.ApplyTo(ni, t, map);

            //Assert
            Hash(si).Should().Be(Hash(ni));
        }
    }

    [Fact]
    public void Water_from_a_height_picture_gives_the_same_bits()
    {
        //Arrange
        var rgba = new byte[40 * 30 * 4];
        for (int i = 0; i < 40 * 30; i++)
        {
            rgba[i * 4] = (byte)((i * 37) % 256);
            rgba[(i * 4) + 3] = 255;
        }
        using SI.ImageSource sp = SI.ImageSource.FromRgba(rgba, 40, 30);
        using NI.ImageSource np = NI.ImageSource.FromRgba(rgba, 40, 30);
        var sr = new SW.WaterRefraction(SW.WaterSource.Picture(sp, new RectangleF(10f, 5f, 140f, 100f), 3f)) { Shading = 0.5f };
        var nr = new NW.WaterRefraction(NW.WaterSource.Picture(np, new RectangleF(10f, 5f, 140f, 100f), 3f)) { Shading = 0.5f };

        //Act
        SPl.DrawingPlaneImage si = SPicture();
        NPl.DrawingPlaneImage ni = NPicture();
        sr.ApplyTo(si, 0.0);
        nr.ApplyTo(ni, 0.0);

        //Assert
        Hash(si).Should().Be(Hash(ni));
    }

    [Fact]
    public void The_ripple_fields_queries_and_live_drops_are_identical()
    {
        //Arrange
        SW.RippleField s = SField(true);
        NW.RippleField n = NField(true);
        var a = new StringBuilder();
        var b = new StringBuilder();

        //Act
        foreach (double t in new[] { 0.5, 1.7, 3.2, 8.0 })
        {
            foreach (SW.RippleDrop d in s.LiveDrops(t)) { a.Append(CultureInfo.InvariantCulture, $"{d.Time:R} {Text(d.Center.X)} {Text(d.Center.Y)} {Text(d.Strength)} {Text(d.Size)};"); }
            foreach (NW.RippleDrop d in n.LiveDrops(t)) { b.Append(CultureInfo.InvariantCulture, $"{d.Time:R} {Text(d.Center.X)} {Text(d.Center.Y)} {Text(d.Strength)} {Text(d.Size)};"); }
            for (int i = 0; i < 80; i++)
            {
                float x = 3f + (i * 3.9f), y = 2f + ((i * 13 % 80) * 2.9f);
                PointF ss = s.SlopeAt(x, y, t), ns = n.SlopeAt(x, y, t);
                a.Append($"{Text(s.HeightAt(x, y, t))} {Text(ss.X)} {Text(ss.Y)} {Text(s.FocusAt(x, y, t))};");
                b.Append($"{Text(n.HeightAt(x, y, t))} {Text(ns.X)} {Text(ns.Y)} {Text(n.FocusAt(x, y, t))};");
            }
        }

        //Assert
        a.ToString().Should().Be(b.ToString());
    }

    [Fact]
    public void Finished_and_watered_layers_and_a_session_refraction_match_within_the_image_tolerance()
    {
        //Arrange
        (SS.BrushStrokesShape s, NS.BrushStrokesShape n) = Morphs();
        s.MorphFraction = n.MorphFraction = 0.6f;
        var skia = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(236, 232, 224) });
        var noSkia = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(236, 232, 224) });
        SM.DrawingLayer sPool = skia.AddLayer("Pool", Color.Black);
        NM.DrawingLayer nPool = noSkia.AddLayer("Pool", Color.Black);
        skia.DrawShape(new SS.RectangleShape(0f, 0f, 160f, 120f, 1f, Color.FromRgb(60, 130, 190), true));
        noSkia.DrawShape(new NS.RectangleShape(0f, 0f, 160f, 120f, 1f, Color.FromRgb(60, 130, 190), true));
        sPool.Refraction = new SW.WaterRefraction(SW.WaterSource.Ripples(SField(true))) { Glints = new SW.WaterGlints(), Caustics = new SW.CausticLight { Frequency = 0.05f } };
        nPool.Refraction = new NW.WaterRefraction(NW.WaterSource.Ripples(NField(true))) { Glints = new NW.WaterGlints(), Caustics = new NW.CausticLight { Frequency = 0.05f } };
        SM.DrawingLayer sPaint = skia.AddLayer("Paint", Color.Black);
        NM.DrawingLayer nPaint = noSkia.AddLayer("Paint", Color.Black);
        skia.DrawBrushStrokes(s);
        noSkia.DrawBrushStrokes(n);
        sPaint.SurfaceFinish = new SE.SurfaceFinish { Relief = 0.8f };
        nPaint.SurfaceFinish = new NE.SurfaceFinish { Relief = 0.8f };
        sPaint.Reflection = new SW.WaterReflection(90f) { Water = SW.WaterSource.Ripples(SField(false)) };
        nPaint.Reflection = new NW.WaterReflection(90f) { Water = NW.WaterSource.Ripples(NField(false)) };
        skia.Time = noSkia.Time = 2.2;

        //Act + Assert
        ImageComparison.AssertSimilar(skia.ExportPng(new Size(160, 120)), noSkia.ExportPng(new Size(160, 120)), "finished, refracted and reflected layers");
        ImageComparison.AssertSimilar(skia.ExportPng(new Size(320, 240)), noSkia.ExportPng(new Size(320, 240)), "the same at twice the size");
        var sOptions = new skia::CodeBrix.Imaging.Drawing.SessionRenderOptions { Refraction = new SW.WaterRefraction(SW.WaterSource.Ripples(SField(false))) };
        var nOptions = new noskia::CodeBrix.Imaging.Drawing.SessionRenderOptions { Refraction = new NW.WaterRefraction(NW.WaterSource.Ripples(NField(false))) };
        ImageComparison.AssertSimilar(SkiaLive(skia, sOptions), NoSkiaLive(noSkia, nOptions), "a live session refraction");
    }

    //Live renders over an opaque background, so premultiplied and straight bytes agree; encoded as PNG
    private static byte[] SkiaLive(SSession session, skia::CodeBrix.Imaging.Drawing.SessionRenderOptions options)
    {
        var info = new SkiaSharp.SKImageInfo(160, 120, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul);
        using var bitmap = new SkiaSharp.SKBitmap(info);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap)) { session.Render(canvas, info, options); }
        return RawToPng(bitmap.Bytes);
    }

    private static byte[] NoSkiaLive(NSession session, noskia::CodeBrix.Imaging.Drawing.SessionRenderOptions options)
    {
        var info = new NCanvas.DrawingImageInfo(160, 120, NCanvas.DrawingColorType.Rgba8888, NCanvas.DrawingAlphaType.Premul);
        using var bitmap = new NCanvas.DrawingBitmap(info);
        using (var canvas = new NCanvas.DrawingCanvas(bitmap)) { session.Render(canvas, info, options); }
        return RawToPng(bitmap.Bytes);
    }

    private static byte[] RawToPng(byte[] rgba)
    {
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(rgba, 160, 120, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }
}
