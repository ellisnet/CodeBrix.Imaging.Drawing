using System;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Rendering;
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

namespace CodeBrix.Imaging.Drawing.Tests.Effects;

/// <summary>
/// A layer's frame operations: the planes' tone curve, gamma, vignette and the reference
/// renderer's bloom (one blur times a gain, added), applied to the layer's content after its
/// blur and before its glow and shadow, in exports and the live render alike.
/// </summary>
public class DrawingFrameOperationsTests
{
    private static readonly Size Frame = new Size(100, 80);
    private static readonly SKImageInfo LiveInfo = new SKImageInfo(100, 80, SKColorType.Rgba8888, SKAlphaType.Premul);

    private static DrawingSession CreateSession(Color fill)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Content", fill);
        session.DrawRectangle(0, 0, 100, 80, filled: true);
        return session;
    }

    private static Rgba32 At(byte[] rgba, int x, int y) => TestAssets.PixelAt(rgba, Frame.Width, x, y);

    private static byte[] Live(DrawingSession session)
    {
        using var bitmap = new SKBitmap(LiveInfo);
        using (var canvas = new SKCanvas(bitmap)) { session.Render(canvas, LiveInfo); }
        return EffectProcessor.ReadStraight(bitmap);
    }

    [Fact]
    public void A_layer_has_no_frame_operations_by_default()
    {
        //Assert
        new DrawingLayer("Layer", Color.White).FrameOperations.Should().BeNull();
        DrawingFrameOperations.None.IsEmpty.Should().BeTrue();
        DrawingFrameOperations.None.WithGamma(2f).IsEmpty.Should().BeFalse();
        DrawingFrameOperations.None.WithGamma(2f).WithoutGamma().IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Invalid_values_are_rejected()
    {
        //Act
        Action gamma = () => DrawingFrameOperations.None.WithGamma(0f);
        Action bloom = () => DrawingFrameOperations.None.WithBloom(-1f, 1f);
        Action radius = () => new FrameVignette(0f, 0f, 0f, 10f, 1f);
        Action tone = () => new FrameToneCurve(float.NaN, 1f);
        Action scale = () => DrawingFrameOperations.None.WithGamma(2f).ApplyTo(new DrawingPlaneImage(2, 2), 0f);

        //Assert
        gamma.Should().Throw<ArgumentOutOfRangeException>();
        bloom.Should().Throw<ArgumentOutOfRangeException>();
        radius.Should().Throw<ArgumentOutOfRangeException>();
        tone.Should().Throw<ArgumentOutOfRangeException>();
        scale.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void ApplyTo_tone_curve_and_gamma_are_the_planes_operations()
    {
        //Arrange
        var image = new DrawingPlaneImage(4, 3).Fill(0.2f, 0.5f, 0.9f, 1f);
        DrawingPlaneImage expected = image.Clone().ApplyToneCurve(0.3f, 1.1f).ApplyGamma(0.8f);

        //Act
        DrawingFrameOperations.None.WithToneCurve(0.3f, 1.1f).WithGamma(0.8f).ApplyTo(image);

        //Assert
        image.ToRgba().Should().Equal(expected.ToRgba());
        image.R[1, 1].Should().Be(expected.R[1, 1]);
    }

    [Fact]
    public void ApplyTo_vignette_is_measured_at_pixel_centres()
    {
        //Arrange - centre on the middle of pixel (10, 5): that pixel keeps its colour
        var image = new DrawingPlaneImage(21, 11).Fill(1f, 1f, 1f, 1f);

        //Act
        DrawingFrameOperations.None.WithVignette(new FrameVignette(10.5f, 5.5f, 10f, 10f, 1f)).ApplyTo(image);

        //Assert
        image.R[10, 5].Should().Be(1f);
        image.R[0, 5].Should().Be(image.R[20, 5]);
        image.R[0, 5].Should().BeLessThan(0.1f);
        image.A[0, 5].Should().Be(1f);
    }

    [Fact]
    public void ApplyTo_bloom_adds_blurred_light_around_bright_content()
    {
        //Arrange - one white pixel in a transparent image
        var image = new DrawingPlaneImage(21, 21);
        image.SetPixel(10, 10, new System.Numerics.Vector4(1f, 1f, 1f, 1f));

        //Act
        DrawingFrameOperations.None.WithBloom(2f, 3f).ApplyTo(image);

        //Assert - the pixel stays white and opaque; the light spreads, fading with distance
        image.A[10, 10].Should().Be(1f);
        image.A[12, 10].Should().BeGreaterThan(0f);
        image.A[12, 10].Should().BeGreaterThan(image.A[15, 10]);
        image.R[12, 10].Should().BeGreaterThan(0.99f);
    }

    [Fact]
    public void A_toned_layer_exports_its_content_through_the_tone_curve()
    {
        //Arrange
        using DrawingSession session = CreateSession(Color.FromRgb(128, 64, 200));
        session.Layers[0].FrameOperations = DrawingFrameOperations.None.WithToneCurve(0.5f, 1.2f);
        float Tone(byte v) => (v / 255f) / (1f + (0.5f * (v / 255f))) * 1.2f;

        //Act
        byte[] frame = session.ExportPixels(Frame, false);

        //Assert
        Rgba32 p = At(frame, 50, 40);
        p.R.Should().Be(PlaneKernels.UnitToByte(Tone(128)));
        p.G.Should().Be(PlaneKernels.UnitToByte(Tone(64)));
        p.B.Should().Be(PlaneKernels.UnitToByte(Tone(200)));
        p.A.Should().Be(255);
    }

    [Fact]
    public void A_vignette_darkens_the_layer_towards_the_frame_edges()
    {
        //Arrange
        using DrawingSession session = CreateSession(Color.White);
        session.Layers[0].FrameOperations = DrawingFrameOperations.None.WithVignette(new FrameVignette(50f, 40f, 60f, 50f, 0.8f, 0.2f));

        //Act
        byte[] frame = session.ExportPixels(Frame, false);

        //Assert
        At(frame, 50, 40).R.Should().BeGreaterThan(250);
        At(frame, 0, 0).R.Should().BeLessThan(At(frame, 25, 20).R);
        At(frame, 0, 0).R.Should().BeGreaterThanOrEqualTo(51);
        At(frame, 0, 0).A.Should().Be(255);
    }

    [Fact]
    public void A_bloom_spreads_light_past_the_content_and_is_not_drawn_on_a_glowing_layer()
    {
        //Arrange
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Light", Color.White);
        session.DrawRectangle(45, 35, 10, 10, filled: true);
        session.Layers[0].FrameOperations = DrawingFrameOperations.None.WithBloom(3f, 2f);

        //Act
        byte[] bloomed = session.ExportPixels(Frame, false);
        session.Layers[0].Effects = DrawingEffects.Glow(0.5f, Color.FromRgba(0, 0, 0, 1), 0.01f);
        byte[] glowing = session.ExportPixels(Frame, false);

        //Assert
        At(bloomed, 58, 40).A.Should().BeGreaterThan(0);
        At(bloomed, 50, 40).R.Should().Be(255);
        At(glowing, 58, 40).A.Should().Be(0);
    }

    [Fact]
    public void The_live_render_matches_the_export_and_follows_changes()
    {
        //Arrange
        using DrawingSession session = CreateSession(Color.FromRgb(90, 160, 220));
        session.Layers[0].FrameOperations = DrawingFrameOperations.None.WithGamma(1.8f);
        byte[] first = Live(session);

        //Act
        session.Layers[0].FrameOperations = DrawingFrameOperations.None.WithGamma(0.6f);
        byte[] changed = Live(session);
        byte[] export = session.ExportPixels(Frame, false);

        //Assert
        At(changed, 30, 30).Should().Be(At(export, 30, 30));
        At(changed, 30, 30).R.Should().BeGreaterThan(At(first, 30, 30).R);
    }

    [Fact]
    public void No_frame_operations_draw_exactly_as_before()
    {
        //Arrange
        using DrawingSession plain = CreateSession(Color.FromRgb(90, 160, 220));
        using DrawingSession empty = CreateSession(Color.FromRgb(90, 160, 220));
        empty.Layers[0].FrameOperations = DrawingFrameOperations.None;

        //Assert
        empty.ExportPixels(Frame).Should().Equal(plain.ExportPixels(Frame));
        Live(empty).Should().Equal(Live(plain));
    }
}
