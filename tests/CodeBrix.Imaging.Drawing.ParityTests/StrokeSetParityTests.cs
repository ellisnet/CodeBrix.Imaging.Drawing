extern alias noskia;
extern alias skia;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using SilverAssertions;
using Xunit;
using NFo = noskia::CodeBrix.Imaging.Drawing.Formations;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NP = noskia::CodeBrix.Imaging.Drawing.Paths;
using NPa = noskia::CodeBrix.Imaging.Drawing.Painting;
using NPl = noskia::CodeBrix.Imaging.Drawing.Planes;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using NStr = noskia::CodeBrix.Imaging.Drawing.Strokes;
using SFo = skia::CodeBrix.Imaging.Drawing.Formations;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SP = skia::CodeBrix.Imaging.Drawing.Paths;
using SPa = skia::CodeBrix.Imaging.Drawing.Painting;
using SPl = skia::CodeBrix.Imaging.Drawing.Planes;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SStr = skia::CodeBrix.Imaging.Drawing.Strokes;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Stroke sets and painting planning through both assemblies. The stroke rasteriser's output
/// (RenderToPlaneImage) and every planning and colour result - direction fields, detail maps, stroke
/// layout, the painting timeline, colour rules, brush tips - are compared EXACTLY (SHA-256 of the
/// float bits, or round-trip text); a session's drawn stroke set within the image tolerance.
/// </summary>
public class StrokeSetParityTests
{
    private static readonly Size Frame = new Size(160, 120);

    //One record's values, made once and given to both assemblies
    private readonly struct Spec
    {
        internal Spec(float x, float y, float length, float width, float angle, float bend, float profile, Color color, float load, ushort tip,
            ushort first, ushort second, float blend, float start, float end, uint seed)
        {
            X = x;
            Y = y;
            Length = length;
            Width = width;
            Angle = angle;
            Bend = bend;
            Profile = profile;
            Color = color;
            Load = load;
            Tip = tip;
            First = first;
            Second = second;
            Blend = blend;
            Start = start;
            End = end;
            Seed = seed;
        }

        internal float X { get; }
        internal float Y { get; }
        internal float Length { get; }
        internal float Width { get; }
        internal float Angle { get; }
        internal float Bend { get; }
        internal float Profile { get; }
        internal Color Color { get; }
        internal float Load { get; }
        internal ushort Tip { get; }
        internal ushort First { get; }
        internal ushort Second { get; }
        internal float Blend { get; }
        internal float Start { get; }
        internal float End { get; }
        internal uint Seed { get; }
    }

    private static List<Spec> Specs(int count, long seed)
    {
        var random = new SPl.DrawingRandom(seed);
        var specs = new List<Spec>();
        for (int i = 0; i < count; i++)
        {
            float start = (float)random.Uniform(0, 2);
            specs.Add(new Spec((float)random.Uniform(-10, 170), (float)random.Uniform(-10, 130), (float)random.Uniform(6, 50), (float)random.Uniform(0.3, 12),
                (float)random.Uniform(-180, 180), (float)random.Uniform(-0.3, 0.3), random.NextInt(3) switch { 0 => 2f, 1 => 4f, _ => 5.5f },
                Color.FromRgba((byte)random.NextInt(256), (byte)random.NextInt(256), (byte)random.NextInt(256), (byte)random.NextInt(100, 256)),
                (float)random.Uniform(0.4, 1), (ushort)random.NextInt(3), (ushort)random.NextInt(3), (ushort)random.NextInt(3), (float)random.Uniform(0, 1),
                start, start + (float)random.Uniform(0, 1.5), (uint)random.NextInt(1 << 30)));
        }
        return specs;
    }

    private static SStr.BrushStrokeRecord SRecord(Spec s) => new SStr.BrushStrokeRecord(new PointF(s.X, s.Y), s.Length, s.Width, s.Angle, s.Color)
    {
        Bend = s.Bend, Profile = s.Profile, Load = s.Load, Tip = s.Tip, FirstAnchor = s.First, SecondAnchor = s.Second, AnchorBlend = s.Blend,
        StartTime = s.Start, EndTime = s.End, Seed = s.Seed,
    };

    private static NStr.BrushStrokeRecord NRecord(Spec s) => new NStr.BrushStrokeRecord(new PointF(s.X, s.Y), s.Length, s.Width, s.Angle, s.Color)
    {
        Bend = s.Bend, Profile = s.Profile, Load = s.Load, Tip = s.Tip, FirstAnchor = s.First, SecondAnchor = s.Second, AnchorBlend = s.Blend,
        StartTime = s.Start, EndTime = s.End, Seed = s.Seed,
    };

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

    private static byte[] SourceBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = ((y * w) + x) * 4;
                rgba[o] = (byte)(x * 255 / (w - 1));
                rgba[o + 1] = (byte)((y * 255 / (h - 1)) ^ (x & 31));
                rgba[o + 2] = (byte)((x * y) & 255);
                rgba[o + 3] = (byte)((x / 5 + y / 5) % 6 == 0 ? 0 : 255);
            }
        }
        return rgba;
    }

    private static Color[] Pigments() => new[]
    {
        Color.FromRgb(22, 38, 110), Color.FromRgb(60, 110, 190), Color.FromRgb(240, 236, 220), Color.FromRgb(232, 170, 40), Color.FromRgb(200, 90, 40),
    };

    private static string Hash(float[] values) => Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(values.AsSpan())));

    private static string Hash(SPl.DrawingPlaneImage image)
        => Hash(image.R.Data) + Hash(image.G.Data) + Hash(image.B.Data) + Hash(image.A.Data);

    private static string Hash(NPl.DrawingPlaneImage image)
        => Hash(image.R.Data) + Hash(image.G.Data) + Hash(image.B.Data) + Hash(image.A.Data);

    private static string Text(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static (SS.BrushStrokesShape S, NS.BrushStrokesShape N) Shapes(int config)
    {
        List<Spec> specs = Specs(300, 7 + config);
        var sRecords = new List<SStr.BrushStrokeRecord>();
        var nRecords = new List<NStr.BrushStrokeRecord>();
        foreach (Spec s in specs)
        {
            sRecords.Add(SRecord(s));
            nRecords.Add(NRecord(s));
        }
        var sSet = new SStr.BrushStrokeSet(sRecords);
        var nSet = new NStr.BrushStrokeSet(nRecords);
        var sOptions = new SS.BrushStrokesOptions { HeadSoftness = config == 0 ? 0.15f : 0f, TipMirroring = config != 3 };
        var nOptions = new NS.BrushStrokesOptions { HeadSoftness = config == 0 ? 0.15f : 0f, TipMirroring = config != 3 };
        if (config == 1)
        {
            sOptions.Boil = new SStr.StrokeBoil { Rate = 9f, Offset = 1.5f, Turn = 4f, Size = 0.07f, Seed = 3 };
            nOptions.Boil = new NStr.StrokeBoil { Rate = 9f, Offset = 1.5f, Turn = 4f, Size = 0.07f, Seed = 3 };
            sOptions.Flow = new SStr.StrokeFlow { Seed = 5, Frequency = 0.02f, Speed = 0.3f, Turn = 25f };
            nOptions.Flow = new NStr.StrokeFlow { Seed = 5, Frequency = 0.02f, Speed = 0.3f, Turn = 25f };
        }
        if (config == 2)
        {
            var weights = new float[specs.Count];
            for (int i = 0; i < weights.Length; i++) { weights[i] = (i % 5) / 4f; }
            sSet = sSet.WithOwnWeights(weights);
            nSet = nSet.WithOwnWeights(weights);
        }
        var sShape = new SS.BrushStrokesShape(sSet, sOptions) { Tips = STips() };
        var nShape = new NS.BrushStrokesShape(nSet, nOptions) { Tips = NTips() };
        if (config == 2)
        {
            byte[] source = SourceBytes(40, 30);
            sShape.Pickup = new SStr.StrokePickup(SStr.StrokeColorSource.FromRgba(source, 40, 30), new RectangleF(0f, 0f, 160f, 120f))
            {
                Taps = 3,
                OwnWeight = 0.6f,
                Rules = new SPa.ColorRules
                {
                    Palette = new SPa.PaintPalette(Pigments()) { Snap = 0.8f, Mode = SPa.PaletteMode.MixOfTwo },
                    Broken = new SPa.BrokenColor { Hue = 15f, Chroma = 0.2f, Lightness = 0.05f, Seed = 9 },
                },
            };
            nShape.Pickup = new NStr.StrokePickup(NStr.StrokeColorSource.FromRgba(source, 40, 30), new RectangleF(0f, 0f, 160f, 120f))
            {
                Taps = 3,
                OwnWeight = 0.6f,
                Rules = new NPa.ColorRules
                {
                    Palette = new NPa.PaintPalette(Pigments()) { Snap = 0.8f, Mode = NPa.PaletteMode.MixOfTwo },
                    Broken = new NPa.BrokenColor { Hue = 15f, Chroma = 0.2f, Lightness = 0.05f, Seed = 9 },
                },
            };
        }
        if (config == 3)
        {
            sShape.Anchors = new[] { SStr.StrokeAnchor.Fixed(new SM.DrawingTransform(new PointF(10f, -4f), 12f, 1.1f, 0.9f)), SStr.StrokeAnchor.Fixed(SM.DrawingTransform.Translate(-20f, 15f)) };
            nShape.Anchors = new[] { NStr.StrokeAnchor.Fixed(new NM.DrawingTransform(new PointF(10f, -4f), 12f, 1.1f, 0.9f)), NStr.StrokeAnchor.Fixed(NM.DrawingTransform.Translate(-20f, 15f)) };
        }
        return (sShape, nShape);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_stroke_rasteriser_gives_the_same_bits(int config)
    {
        //Arrange
        (SS.BrushStrokesShape s, NS.BrushStrokesShape n) = Shapes(config);
        Matrix3x2 transform = Matrix3x2.CreateRotation(0.05f) * Matrix3x2.CreateScale(1.05f, 0.97f) * Matrix3x2.CreateTranslation(2.5f, -1.25f);

        foreach (double t in new[] { 0.6, 1.4, 4.0 })
        {
            //Act
            SPl.DrawingPlaneImage si = s.RenderToPlaneImage(Frame, transform, t);
            NPl.DrawingPlaneImage ni = n.RenderToPlaneImage(Frame, transform, t);

            //Assert
            Hash(si).Should().Be(Hash(ni));
            si.ToRgba().Should().Equal(ni.ToRgba());
        }
    }

    [Fact]
    public void A_drawn_stroke_set_matches_within_the_image_tolerance()
    {
        //Arrange
        (SS.BrushStrokesShape s, NS.BrushStrokesShape n) = Shapes(2);
        var skia = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(236, 232, 224) });
        skia.AddLayer("Paint", Color.Black);
        skia.DrawBrushStrokes(s).Opacity = 0.8f;
        var noSkia = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(236, 232, 224) });
        noSkia.AddLayer("Paint", Color.Black);
        noSkia.DrawBrushStrokes(n).Opacity = 0.8f;
        skia.Time = 1.3;
        noSkia.Time = 1.3;

        //Act + Assert
        ImageComparison.AssertSimilar(skia.ExportPng(new Size(160, 120)), noSkia.ExportPng(new Size(160, 120)), "stroke set");
        ImageComparison.AssertSimilar(skia.ExportPng(new Size(320, 240)), noSkia.ExportPng(new Size(320, 240)), "stroke set at twice the size");
    }

    [Fact]
    public void Brush_tips_and_colour_rules_are_identical()
    {
        //Arrange
        SStr.BrushTips st = STips();
        NStr.BrushTips nt = NTips();
        var sRules = new SPa.ColorRules { Palette = new SPa.PaintPalette(Pigments()) { Snap = 0.7f, Mode = SPa.PaletteMode.MixOfTwo }, Broken = new SPa.BrokenColor { Hue = 18f, Chroma = 0.15f, Lightness = 0.04f, Seed = 2 } };
        var nRules = new NPa.ColorRules { Palette = new NPa.PaintPalette(Pigments()) { Snap = 0.7f, Mode = NPa.PaletteMode.MixOfTwo }, Broken = new NPa.BrokenColor { Hue = 18f, Chroma = 0.15f, Lightness = 0.04f, Seed = 2 } };
        var nearestS = new SPa.ColorRules { Palette = new SPa.PaintPalette(Pigments()) };
        var nearestN = new NPa.ColorRules { Palette = new NPa.PaintPalette(Pigments()) };

        //Assert
        st.MipLevels.Should().Be(nt.MipLevels);
        for (int tip = 0; tip < 2; tip++)
        {
            for (int level = 0; level < st.MipLevels; level++) { st.GetTexels(tip, level).Should().Equal(nt.GetTexels(tip, level)); }
        }
        for (uint i = 0; i < 300; i++)
        {
            Color c = Color.FromRgba((byte)((i * 53) % 256), (byte)(((i * 101) + 17) % 256), (byte)(((i * 197) + 99) % 256), (byte)(i % 256));
            sRules.Apply(c, i * 2654435761u).Should().Be(nRules.Apply(c, i * 2654435761u));
            nearestS.Apply(c, i).Should().Be(nearestN.Apply(c, i));
            var f = new Vector4(i / 300f, (300 - i) / 300f, (i % 17) / 16f, 1f);
            sRules.ApplyFloat(f, i).Should().Be(nRules.ApplyFloat(f, i));
        }
    }

    private static byte[] PictureBytes(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int o = ((y * w) + x) * 4;
                bool disc = ((x - 30) * (x - 30)) + ((y - 24) * (y - 24)) < 200;
                byte v = (byte)(disc ? 230 : (x * 3) + (y % 7) * 9);
                rgba[o] = v;
                rgba[o + 1] = (byte)(255 - v);
                rgba[o + 2] = (byte)(y * 4);
                rgba[o + 3] = 255;
            }
        }
        return rgba;
    }

    private static string FieldText(SPa.DirectionField f)
    {
        var sb = new StringBuilder();
        for (int y = 0; y < 12; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                sb.Append(Text(f.AngleAt(x * 5.3f, y * 4.1f))).Append(',').Append(Text(f.StrengthAt(x * 5.3f, y * 4.1f))).Append(';');
            }
        }
        (float a, float b) = f.StrokePose(new PointF(41f, 22f), 18f);
        sb.Append(Text(a)).Append(Text(b));
        foreach (PointF p in f.Trace(new PointF(30f, 20f), 1.5f, 40)) { sb.Append(Text(p.X)).Append(Text(p.Y)); }
        return sb.ToString();
    }

    private static string FieldText(NPa.DirectionField f)
    {
        var sb = new StringBuilder();
        for (int y = 0; y < 12; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                sb.Append(Text(f.AngleAt(x * 5.3f, y * 4.1f))).Append(',').Append(Text(f.StrengthAt(x * 5.3f, y * 4.1f))).Append(';');
            }
        }
        (float a, float b) = f.StrokePose(new PointF(41f, 22f), 18f);
        sb.Append(Text(a)).Append(Text(b));
        foreach (PointF p in f.Trace(new PointF(30f, 20f), 1.5f, 40)) { sb.Append(Text(p.X)).Append(Text(p.Y)); }
        return sb.ToString();
    }

    [Fact]
    public void Direction_fields_and_detail_maps_are_identical()
    {
        //Arrange
        byte[] bytes = PictureBytes(64, 48);
        var rect = new RectangleF(0f, 0f, 80f, 50f);
        SPl.DrawingPlaneImage sp = SPl.DrawingPlaneImage.FromRgba(bytes, 64, 48);
        NPl.DrawingPlaneImage np = NPl.DrawingPlaneImage.FromRgba(bytes, 64, 48);
        SP.PathGeometry sPath = new SP.PathGeometryBuilder().MoveTo(new PointF(0f, 10f)).QuadraticTo(new PointF(40f, 60f), new PointF(80f, 5f)).Build();
        NP.PathGeometry nPath = new NP.PathGeometryBuilder().MoveTo(new PointF(0f, 10f)).QuadraticTo(new PointF(40f, 60f), new PointF(80f, 5f)).Build();
        var sGuides = new[] { SPa.DirectionGuide.Along(sPath, 25f), SPa.DirectionGuide.Around(new PointF(40f, 25f), 30f, 15f, 2f), SPa.DirectionGuide.Radial(new PointF(70f, 40f), 20f), SPa.DirectionGuide.Fixed(10f, new PointF(0f, 0f), float.PositiveInfinity, 0.05f) };
        var nGuides = new[] { NPa.DirectionGuide.Along(nPath, 25f), NPa.DirectionGuide.Around(new PointF(40f, 25f), 30f, 15f, 2f), NPa.DirectionGuide.Radial(new PointF(70f, 40f), 20f), NPa.DirectionGuide.Fixed(10f, new PointF(0f, 0f), float.PositiveInfinity, 0.05f) };

        //Act
        SPa.DirectionField sPicture = SPa.DirectionField.FromPicture(sp, rect, new SPa.PictureFieldOptions { FieldSize = new Size(40, 30), Smoothing = 1.5f });
        NPa.DirectionField nPicture = NPa.DirectionField.FromPicture(np, rect, new NPa.PictureFieldOptions { FieldSize = new Size(40, 30), Smoothing = 1.5f });
        SPa.DirectionField sNoise = SPa.DirectionField.FromNoise(new Size(20, 12), rect, SPl.DrawingNoiseKind.Gradient, 4, 0.04, new SPa.NoiseFieldOptions { Z = 0.7, Octaves = 3, Turns = 0.8f, BaseAngle = 12f });
        NPa.DirectionField nNoise = NPa.DirectionField.FromNoise(new Size(20, 12), rect, NPl.DrawingNoiseKind.Gradient, 4, 0.04, new NPa.NoiseFieldOptions { Z = 0.7, Octaves = 3, Turns = 0.8f, BaseAngle = 12f });
        SPa.DirectionField sGuided = SPa.DirectionField.FromGuides(new Size(32, 20), rect, sGuides);
        NPa.DirectionField nGuided = NPa.DirectionField.FromGuides(new Size(32, 20), rect, nGuides);
        var sWeight = new SPl.DrawingPlane(10, 8);
        var nWeight = new NPl.DrawingPlane(10, 8);
        sWeight.Fill((x, y) => ((x + y) % 5) / 4f);
        nWeight.Fill((x, y) => ((x + y) % 5) / 4f);
        SPl.DrawingPlane sDetail = SPa.DetailMap.FromPictureEdges(sp, new SPa.EdgeDetailOptions { Smoothing = 1.5f, FullDetailPercentile = 0.8f });
        NPl.DrawingPlane nDetail = NPa.DetailMap.FromPictureEdges(np, new NPa.EdgeDetailOptions { Smoothing = 1.5f, FullDetailPercentile = 0.8f });

        //Assert
        FieldText(sPicture).Should().Be(FieldText(nPicture));
        FieldText(sNoise).Should().Be(FieldText(nNoise));
        FieldText(sGuided).Should().Be(FieldText(nGuided));
        FieldText(sPicture.Blend(sNoise, sWeight).Rotated(17f)).Should().Be(FieldText(nPicture.Blend(nNoise, nWeight).Rotated(17f)));
        Hash(sDetail.Data).Should().Be(Hash(nDetail.Data));
    }

    private static string RecordsText(IEnumerable<SStr.BrushStrokeRecord> records)
    {
        var sb = new StringBuilder();
        foreach (SStr.BrushStrokeRecord r in records)
        {
            sb.Append(Text(r.Center.X)).Append(Text(r.Center.Y)).Append(Text(r.Length)).Append(Text(r.Width)).Append(Text(r.Angle)).Append(Text(r.Bend))
                .Append(r.Color.ToRgba32().PackedValue).Append(Text(r.StartTime)).Append(Text(r.EndTime)).Append(r.Seed).Append('|');
        }
        return sb.ToString();
    }

    private static string RecordsText(IEnumerable<NStr.BrushStrokeRecord> records)
    {
        var sb = new StringBuilder();
        foreach (NStr.BrushStrokeRecord r in records)
        {
            sb.Append(Text(r.Center.X)).Append(Text(r.Center.Y)).Append(Text(r.Length)).Append(Text(r.Width)).Append(Text(r.Angle)).Append(Text(r.Bend))
                .Append(r.Color.ToRgba32().PackedValue).Append(Text(r.StartTime)).Append(Text(r.EndTime)).Append(r.Seed).Append('|');
        }
        return sb.ToString();
    }

    [Fact]
    public void Stroke_layout_and_the_painting_timeline_are_identical()
    {
        //Arrange
        byte[] bytes = PictureBytes(64, 48);
        var rect = new RectangleF(0f, 0f, 128f, 96f);
        SPl.DrawingPlaneImage sp = SPl.DrawingPlaneImage.FromRgba(bytes, 64, 48);
        NPl.DrawingPlaneImage np = NPl.DrawingPlaneImage.FromRgba(bytes, 64, 48);
        SFo.FormationArea sArea = SFo.FormationArea.FromGeometry(SP.PathGeometry.Circle(new PointF(64f, 48f), 45f));
        NFo.FormationArea nArea = NFo.FormationArea.FromGeometry(NP.PathGeometry.Circle(new PointF(64f, 48f), 45f));
        SPa.DirectionField sField = SPa.DirectionField.FromPicture(sp, rect);
        NPa.DirectionField nField = NPa.DirectionField.FromPicture(np, rect);
        SPl.DrawingPlane sDetail = SPa.DetailMap.FromPictureEdges(sp, 1f);
        NPl.DrawingPlane nDetail = NPa.DetailMap.FromPictureEdges(np, 1f);
        Color ColorAt(float x, float y) => Color.FromRgb((byte)(x * 2f), (byte)(y * 2f), (byte)((x + y) % 256f));
        var sOptions = new SPa.StrokeLayoutOptions { Sizes = new List<SPa.StrokeSize> { new SPa.StrokeSize(14f, 5f, 7f) { Variation = 0.2f }, new SPa.StrokeSize(7f, 2.5f, 3.5f) { MinDetail = 0.3f } }, Seed = 21 };
        var nOptions = new NPa.StrokeLayoutOptions { Sizes = new List<NPa.StrokeSize> { new NPa.StrokeSize(14f, 5f, 7f) { Variation = 0.2f }, new NPa.StrokeSize(7f, 2.5f, 3.5f) { MinDetail = 0.3f } }, Seed = 21 };

        //Act
        var sBands = SPa.StrokeLayout.Fill(sArea, sField, sDetail, rect, ColorAt, sOptions);
        var nBands = NPa.StrokeLayout.Fill(nArea, nField, nDetail, rect, ColorAt, nOptions);
        var sTimeline = new SPa.PaintingTimeline()
            .AddStage(new SPa.PaintingStage("block-in", 0.0, 8.0, 0.3, 0.9).WithOrder(SPa.StrokeOrder.Positional(new SFo.DirectionalArrivalOrder(30f, 0.2f))))
            .AddStage(new SPa.PaintingStage("detail", 6.0, 12.0, 0.2, 0.4).WithOrder(SPa.StrokeOrder.DarkToLight).WithProfile(new SFo.ArrivalRateProfile { StartRate = 0.3 }));
        var nTimeline = new NPa.PaintingTimeline()
            .AddStage(new NPa.PaintingStage("block-in", 0.0, 8.0, 0.3, 0.9).WithOrder(NPa.StrokeOrder.Positional(new NFo.DirectionalArrivalOrder(30f, 0.2f))))
            .AddStage(new NPa.PaintingStage("detail", 6.0, 12.0, 0.2, 0.4).WithOrder(NPa.StrokeOrder.DarkToLight).WithProfile(new NFo.ArrivalRateProfile { StartRate = 0.3 }));
        SStr.BrushStrokeSet sSet = sTimeline.Schedule(sBands, 5);
        NStr.BrushStrokeSet nSet = nTimeline.Schedule(nBands, 5);

        //Assert
        sBands.Count.Should().Be(2);
        sBands[0].Count.Should().BeGreaterThan(50);
        RecordsText(sBands[0]).Should().Be(RecordsText(nBands[0]));
        RecordsText(sBands[1]).Should().Be(RecordsText(nBands[1]));
        RecordsText(sSet.Records).Should().Be(RecordsText(nSet.Records));
    }
}
