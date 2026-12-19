using System;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Shapes;

/// <summary>
/// NoiseShape: the reference renderer's on-screen noise computed per output pixel - its value at
/// each pixel centre in the shape's own coordinates, mapped through the ramp.
/// </summary>
public class NoiseShapeTests
{
    private static readonly SKImageInfo Info = new SKImageInfo(40, 30, SKColorType.Rgba8888, SKAlphaType.Premul);

    private static DrawingSession CreateSession()
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(40, 30), LayerOpacity = 255 });
        session.AddLayer("Noise", Color.Black);
        return session;
    }

    private static byte[] Live(DrawingSession session)
    {
        using var bitmap = new SKBitmap(Info);
        using (var canvas = new SKCanvas(bitmap)) { session.Render(canvas, Info); }
        return EffectProcessor.ReadStraight(bitmap);
    }

    [Fact]
    public void Invalid_arguments_are_rejected()
    {
        //Act
        Action empty = () => new NoiseShape(new RectangleF(0, 0, 0, 10), DrawingNoiseKind.Value, 1, 0.1f);
        Action kind = () => new NoiseShape(new RectangleF(0, 0, 10, 10), (DrawingNoiseKind)9, 1, 0.1f);
        Action frequency = () => new NoiseShape(new RectangleF(0, 0, 10, 10), DrawingNoiseKind.Value, 1, 0f);
        Action octaves = () => new NoiseShapeOptions { Octaves = 31 };
        Action z = () => new NoiseShape(new RectangleF(0, 0, 10, 10), DrawingNoiseKind.Value, 1, 0.1f).Z = double.NaN;

        //Assert
        empty.Should().Throw<ArgumentOutOfRangeException>();
        kind.Should().Throw<ArgumentOutOfRangeException>();
        frequency.Should().Throw<ArgumentOutOfRangeException>();
        octaves.Should().Throw<ArgumentOutOfRangeException>();
        z.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Evaluate_is_the_shader_noise_at_the_point()
    {
        //Arrange
        var options = new NoiseShapeOptions { Z = 0.75, Octaves = 3, Lacunarity = 1.9, Gain = 0.6, OffsetX = 3.0, OffsetY = -2.0 };
        var shape = new NoiseShape(new RectangleF(0, 0, 50, 50), DrawingNoiseKind.Gradient, (7L << 32) + 11, 0.13f, options);

        //Act
        float value = shape.Evaluate(12.25f, 30.5f);

        //Assert
        value.Should().Be(ShaderNoise.Value(DrawingNoiseKind.Gradient, 11u ^ 7u, 12.25f, 30.5f, 0.13f, true, 0.75f, 3, 1.9f, 0.6f, 3f, -2f));
    }

    [Fact]
    public void Evaluate_of_the_caustics_kind_is_the_planes_caustics_pattern()
    {
        //Arrange
        var shape = new NoiseShape(new RectangleF(0, 0, 50, 50), DrawingNoiseKind.Caustics, 4, 0.08f, new NoiseShapeOptions { Z = 1.25 });

        //Act + Assert
        for (int i = 0; i < 50; i++)
        {
            float x = (i * 0.9f) + 0.5f, y = (i * 0.7f) + 0.5f;
            shape.Evaluate(x, y).Should().Be((float)DrawingNoise.Caustics(x * 0.08f, y * 0.08f, 1.25, 4));
        }
    }

    [Fact]
    public void The_pattern_differs_from_the_planes_value_noise()
    {
        //Arrange
        var shape = new NoiseShape(new RectangleF(0, 0, 50, 50), DrawingNoiseKind.Value, 5, 1f);
        int differ = 0;

        //Act
        for (int i = 0; i < 100; i++)
        {
            float x = (i * 0.37f) + 0.1f, y = (i * 0.23f) + 0.2f;
            if (Math.Abs(shape.Evaluate(x, y) - DrawingNoise.Value(x, y, 5)) > 0.05) { differ++; }
        }

        //Assert
        differ.Should().BeGreaterThan(50);
    }

    [Fact]
    public void Each_pixel_shows_the_ramp_colour_of_the_value_at_its_centre()
    {
        //Arrange - calibrated units are output pixels; a red-to-blue ramp
        using DrawingSession session = CreateSession();
        var ramp = new ColorRamp(Color.FromRgb(255, 0, 0), Color.FromRgb(0, 0, 255));
        var shape = new NoiseShape(new RectangleF(0, 0, 40, 30), DrawingNoiseKind.Value, 21, 0.15f, new NoiseShapeOptions { Ramp = ramp });
        session.DrawShape(shape);

        //Act
        byte[] frame = Live(session);

        //Assert
        foreach ((int x, int y) in new[] { (3, 4), (20, 15), (37, 26), (11, 22) })
        {
            float t = Math.Clamp((shape.Evaluate(x + 0.5f, y + 0.5f) * 0.5f) + 0.5f, 0f, 1f);
            Rgba32 pixel = TestAssets.PixelAt(frame, 40, x, y);
            Math.Abs(pixel.R - (255f * (1f - t))).Should().BeLessThanOrEqualTo(2f);
            Math.Abs(pixel.B - (255f * t)).Should().BeLessThanOrEqualTo(2f);
            pixel.A.Should().Be(255);
        }
    }

    [Fact]
    public void Setting_z_redraws_the_live_render_as_a_fresh_one()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        var shape = new NoiseShape(new RectangleF(0, 0, 40, 30), DrawingNoiseKind.Gradient, 3, 0.1f, new NoiseShapeOptions { Z = 0.0 });
        session.DrawShape(shape);
        byte[] first = Live(session);

        //Act
        shape.Z = 2.5;
        byte[] moved = Live(session);
        using DrawingSession fresh = CreateSession();
        fresh.DrawShape(shape.WithZ(2.5));

        //Assert
        moved.Should().NotEqual(first);
        moved.Should().Equal(Live(fresh));
        shape.IsDynamic.Should().BeTrue();
        shape.GetOptions().Z.Should().Be(2.5);
    }

    [Fact]
    public void A_transformed_noise_shape_follows_its_transform()
    {
        //Arrange - the shape moved 10 units right: the pixel at x + 10 shows the value at x
        using DrawingSession session = CreateSession();
        var shape = new NoiseShape(new RectangleF(0, 0, 20, 30), DrawingNoiseKind.Value, 8, 0.2f);
        shape.Transform = DrawingTransform.Translate(10f, 0f);
        session.DrawShape(shape);

        //Act
        byte[] frame = Live(session);

        //Assert
        float t = Math.Clamp((shape.Evaluate(5.5f, 12.5f) * 0.5f) + 0.5f, 0f, 1f);
        Math.Abs(TestAssets.PixelAt(frame, 40, 15, 12).R - (255f * t)).Should().BeLessThanOrEqualTo(2f);
        TestAssets.PixelAt(frame, 40, 5, 12).A.Should().Be(0);
    }
}
