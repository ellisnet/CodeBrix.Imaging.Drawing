extern alias noskia;
extern alias skia;

using System;
using System.Numerics;
using CodeBrix.Imaging;
using SilverAssertions;
using Xunit;
using NE = noskia::CodeBrix.Imaging.Drawing.Effects;
using NPl = noskia::CodeBrix.Imaging.Drawing.Planes;
using NRoot = noskia::CodeBrix.Imaging.Drawing;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SE = skia::CodeBrix.Imaging.Drawing.Effects;
using SPl = skia::CodeBrix.Imaging.Drawing.Planes;
using SRoot = skia::CodeBrix.Imaging.Drawing;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// The shared arithmetic of the looks and the layer post-process set, run through both assemblies
/// and compared BYTE FOR BYTE (no rasterizer is involved): the angled and iris wipes with both
/// profiles, a session wipe's transition, the caustics noise, the reference renderer's noise that
/// NoiseShape draws, an ownership map coloured with soft seams, and the frame operations.
/// </summary>
public class PostProcessPlaneParityTests
{
    private const int Width = 96;
    private const int Height = 64;

    private static byte[] Frame(int seed)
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

    private static byte[] FloatBytes(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Angled_and_iris_wipes_are_identical(int which)
    {
        //Arrange
        byte[] from = Frame(3), to = Frame(91);
        SPl.DrawingTransition s = which switch
        {
            0 => SPl.DrawingTransition.AngledWipe(37f, 12f),
            1 => SPl.DrawingTransition.AngledWipe(-120f, 20f, SPl.DrawingWipeProfile.Smooth),
            2 => SPl.DrawingTransition.Iris(new PointF(30f, 20f), 9f, SPl.DrawingWipeProfile.Smooth),
            _ => SPl.DrawingTransition.Wipe(SPl.DrawingTransitionDirection.Down, 7f, SPl.DrawingWipeProfile.Smooth),
        };
        NPl.DrawingTransition n = which switch
        {
            0 => NPl.DrawingTransition.AngledWipe(37f, 12f),
            1 => NPl.DrawingTransition.AngledWipe(-120f, 20f, NPl.DrawingWipeProfile.Smooth),
            2 => NPl.DrawingTransition.Iris(new PointF(30f, 20f), 9f, NPl.DrawingWipeProfile.Smooth),
            _ => NPl.DrawingTransition.Wipe(NPl.DrawingTransitionDirection.Down, 7f, NPl.DrawingWipeProfile.Smooth),
        };

        foreach (float fraction in new[] { 0.1f, 0.45f, 0.8f })
        {
            //Act
            var sBytes = new byte[from.Length];
            var nBytes = new byte[from.Length];
            s.Apply(from, to, sBytes, Width, Height, fraction);
            n.Apply(from, to, nBytes, Width, Height, fraction);
            byte[] sImage = s.Apply(SPl.DrawingPlaneImage.FromRgba(from, Width, Height), SPl.DrawingPlaneImage.FromRgba(to, Width, Height), fraction).ToRgba();
            byte[] nImage = n.Apply(NPl.DrawingPlaneImage.FromRgba(from, Width, Height), NPl.DrawingPlaneImage.FromRgba(to, Width, Height), fraction).ToRgba();

            //Assert
            sBytes.Should().Equal(nBytes);
            sImage.Should().Equal(nImage);
        }
    }

    [Fact]
    public void A_session_wipes_transition_is_identical()
    {
        //Arrange
        byte[] from = Frame(5), to = Frame(77);
        var sWipe = new SRoot.SessionWipe(0.6f, SRoot.WipeEdge.Line(200f), 30f);
        var nWipe = new NRoot.SessionWipe(0.6f, NRoot.WipeEdge.Line(200f), 30f);

        //Act
        var sBytes = new byte[from.Length];
        var nBytes = new byte[from.Length];
        sWipe.ToTransition().Apply(from, to, sBytes, Width, Height, sWipe.Progress);
        nWipe.ToTransition().Apply(from, to, nBytes, Width, Height, nWipe.Progress);

        //Assert
        sBytes.Should().Equal(nBytes);
    }

    [Fact]
    public void Caustics_noise_is_identical()
    {
        //Arrange
        var sPlane = new SPl.DrawingPlane(Width, Height);
        var nPlane = new NPl.DrawingPlane(Width, Height);

        //Act
        SPl.DrawingNoise.Fill(sPlane, SPl.DrawingNoiseKind.Caustics, 41, 0.07, z: 2.5, octaves: 3);
        NPl.DrawingNoise.Fill(nPlane, NPl.DrawingNoiseKind.Caustics, 41, 0.07, z: 2.5, octaves: 3);

        //Assert
        FloatBytes(sPlane.Data).Should().Equal(FloatBytes(nPlane.Data));
        SPl.DrawingNoise.Caustics(1.5, -2.25, 0.75, -9).Should().Be(NPl.DrawingNoise.Caustics(1.5, -2.25, 0.75, -9));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void The_noise_a_noise_shape_draws_is_identical(int kind)
    {
        //Arrange
        var sShape = new SS.NoiseShape(new RectangleF(0, 0, 100, 100), (SPl.DrawingNoiseKind)kind, 123456789012L, 0.09f,
            new SS.NoiseShapeOptions { Z = 0.4, Octaves = 4, Lacunarity = 2.1, Gain = 0.55, OffsetX = 1.5 });
        var nShape = new NS.NoiseShape(new RectangleF(0, 0, 100, 100), (NPl.DrawingNoiseKind)kind, 123456789012L, 0.09f,
            new NS.NoiseShapeOptions { Z = 0.4, Octaves = 4, Lacunarity = 2.1, Gain = 0.55, OffsetX = 1.5 });
        var sValues = new float[Width * Height];
        var nValues = new float[Width * Height];

        //Act
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                sValues[(y * Width) + x] = sShape.Evaluate((x * 0.77f) + 0.5f, (y * 1.13f) + 0.5f);
                nValues[(y * Width) + x] = nShape.Evaluate((x * 0.77f) + 0.5f, (y * 1.13f) + 0.5f);
            }
        }

        //Assert
        FloatBytes(sValues).Should().Equal(FloatBytes(nValues));
    }

    [Fact]
    public void An_ownership_map_coloured_with_soft_seams_is_identical()
    {
        //Arrange - the same hard-edged map in both assemblies (shared geometry), coloured with seams
        using var sSession = new SSession(new SSessionOptions { CalibrationSize = new Size(Width, Height) });
        sSession.AddLayer("Owners", Color.Black);
        sSession.DrawCircle(30, 30, 20, filled: true);
        sSession.DrawRectangle(40, 10, 40, 40, filled: true);
        using var nSession = new NSession(new NSessionOptions { CalibrationSize = new Size(Width, Height) });
        nSession.AddLayer("Owners", Color.Black);
        nSession.DrawCircle(30, 30, 20, filled: true);
        nSession.DrawRectangle(40, 10, 40, 40, filled: true);
        Color[] colors = { Color.FromRgb(230, 120, 40), Color.FromRgba(40, 90, 210, 200) };

        //Act
        byte[] sBytes = new SS.OwnershipShape(sSession.ExportOwnershipMap(new Size(Width, Height)), colors, new RectangleF(0, 0, Width, Height),
            new SS.OwnershipShapeOptions { SeamColor = Color.FromRgba(20, 10, 5, 230), SeamStrength = 1.6f, Unowned = Color.FromRgba(250, 250, 240, 128) }).ToRgba();
        byte[] nBytes = new NS.OwnershipShape(nSession.ExportOwnershipMap(new Size(Width, Height)), colors, new RectangleF(0, 0, Width, Height),
            new NS.OwnershipShapeOptions { SeamColor = Color.FromRgba(20, 10, 5, 230), SeamStrength = 1.6f, Unowned = Color.FromRgba(250, 250, 240, 128) }).ToRgba();

        //Assert
        sBytes.Should().Equal(nBytes);
    }

    [Fact]
    public void Frame_operations_are_identical()
    {
        //Arrange
        byte[] frame = Frame(17);
        SE.DrawingFrameOperations sOps = SE.DrawingFrameOperations.None.WithToneCurve(0.4f, 1.15f).WithGamma(0.9f)
            .WithVignette(new SE.FrameVignette(40f, 25f, 50f, 40f, 0.7f, 0.1f)).WithBloom(3f, 1.5f);
        NE.DrawingFrameOperations nOps = NE.DrawingFrameOperations.None.WithToneCurve(0.4f, 1.15f).WithGamma(0.9f)
            .WithVignette(new NE.FrameVignette(40f, 25f, 50f, 40f, 0.7f, 0.1f)).WithBloom(3f, 1.5f);

        //Act
        byte[] s = sOps.ApplyTo(SPl.DrawingPlaneImage.FromRgba(frame, Width, Height), 1.25f).ToRgba();
        byte[] n = nOps.ApplyTo(NPl.DrawingPlaneImage.FromRgba(frame, Width, Height), 1.25f).ToRgba();

        //Assert
        s.Should().Equal(n);
    }
}
