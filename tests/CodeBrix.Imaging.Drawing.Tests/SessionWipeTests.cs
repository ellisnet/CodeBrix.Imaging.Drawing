using System;
using CodeBrix.Imaging.Drawing.Paths;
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

namespace CodeBrix.Imaging.Drawing.Tests;

/// <summary>
/// SessionWipe (ported from the reference crate's wipe tests): a wipe between two renders - two
/// sessions or one session in two looks - at any angle or as an iris, hard or with a soft band.
/// </summary>
public class SessionWipeTests
{
    private static readonly SKImageInfo Info = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);

    private static DrawingSession Filled(Color color)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(100, 100), LayerOpacity = 255 });
        session.AddLayer("Fill", color);
        session.DrawRectangle(0, 0, 100, 100, filled: true);
        return session;
    }

    private static byte[] Draw(Action<SKCanvas> draw)
    {
        using var bitmap = new SKBitmap(Info);
        using (var canvas = new SKCanvas(bitmap)) { draw(canvas); }
        return EffectProcessor.ReadStraight(bitmap);
    }

    private static Rgba32 At(byte[] rgba, int x, int y) => TestAssets.PixelAt(rgba, 100, x, y);

    [Fact]
    public void A_new_wipe_goes_left_to_right_from_progress_0_with_a_48_pixel_band()
    {
        //Arrange
        var wipe = new SessionWipe();

        //Assert
        wipe.Progress.Should().Be(0f);
        wipe.Softness.Should().Be(48f);
        wipe.Edge.Should().Be(WipeEdge.Line(0f));
    }

    [Fact]
    public void Invalid_values_are_rejected()
    {
        //Act
        Action progress = () => new SessionWipe().Progress = float.NaN;
        Action softness = () => new SessionWipe().Softness = -1f;
        Action angle = () => WipeEdge.Line(float.PositiveInfinity);
        Action center = () => WipeEdge.Circle(new PointF(float.NaN, 0f));

        //Assert
        progress.Should().Throw<ArgumentOutOfRangeException>();
        softness.Should().Throw<ArgumentOutOfRangeException>();
        angle.Should().Throw<ArgumentOutOfRangeException>();
        center.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void A_wipe_at_its_ends_draws_only_one_render_exactly()
    {
        //Arrange
        using DrawingSession red = Filled(Color.Red);
        using DrawingSession blue = Filled(Color.Blue);

        //Act
        byte[] start = Draw(c => new SessionWipe(0f, WipeEdge.Line(30f)).Render(c, Info, red, null, blue, null));
        byte[] end = Draw(c => new SessionWipe(1f, WipeEdge.Line(30f)).Render(c, Info, red, null, blue, null));

        //Assert
        start.Should().Equal(Draw(c => red.Render(c, Info)));
        end.Should().Equal(Draw(c => blue.Render(c, Info)));
    }

    [Fact]
    public void A_hard_wipe_cuts_the_two_renders_at_the_edge()
    {
        //Arrange
        using DrawingSession red = Filled(Color.Red);
        using DrawingSession blue = Filled(Color.Blue);

        //Act
        byte[] frame = Draw(c => new SessionWipe(0.5f, WipeEdge.Line(0f), 0f).Render(c, Info, red, null, blue, null));

        //Assert - the second where the edge has passed (the left half)
        At(frame, 10, 50).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 49, 50).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 50, 50).Should().Be(new Rgba32(255, 0, 0, 255));
    }

    [Fact]
    public void A_soft_wipe_cross_fades_across_its_band()
    {
        //Arrange - left to right over 0..100 with a 20 pixel band, half way: the band is 40..60
        using DrawingSession red = Filled(Color.Red);
        using DrawingSession blue = Filled(Color.Blue);

        //Act
        byte[] frame = Draw(c => new SessionWipe(0.5f, WipeEdge.Line(0f), 20f).Render(c, Info, red, null, blue, null));

        //Assert - opaque everywhere, blue before the band, red after it, a mix in the middle
        At(frame, 30, 50).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 70, 50).Should().Be(new Rgba32(255, 0, 0, 255));
        //  pixel 50's centre is 9.5 of 20 pixels into the band: the second's weight is smoothstep(0.475)
        Rgba32 middle = At(frame, 50, 50);
        double w = 0.475 * 0.475 * (3.0 - (2.0 * 0.475));
        middle.A.Should().Be(255);
        Math.Abs(middle.R - (255.0 * (1.0 - w))).Should().BeLessThanOrEqualTo(2.0);
        Math.Abs(middle.B - (255.0 * w)).Should().BeLessThanOrEqualTo(2.0);
        At(frame, 45, 50).B.Should().BeGreaterThan(At(frame, 55, 50).B);
    }

    [Fact]
    public void An_iris_grows_from_its_centre_with_the_second_render_inside()
    {
        //Arrange
        using DrawingSession red = Filled(Color.Red);
        using DrawingSession blue = Filled(Color.Blue);
        var wipe = new SessionWipe(0.5f, WipeEdge.Circle(new PointF(50f, 50f)), 10f);

        //Act
        byte[] frame = Draw(c => wipe.Render(c, Info, red, null, blue, null));

        //Assert
        At(frame, 50, 50).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 0, 0).Should().Be(new Rgba32(255, 0, 0, 255));
        wipe.ToTransition().Kind.Should().Be(DrawingTransitionKind.Iris);
        wipe.ToTransition().Profile.Should().Be(DrawingWipeProfile.Smooth);
    }

    [Fact]
    public void One_session_can_wipe_from_one_look_into_another()
    {
        //Arrange - an outlined drawing wiping into the filled one
        using DrawingSession session = Filled(Color.Green);
        var lines = new SessionRenderOptions { Paint = SessionPaint.Line(new LinePaint(new PathStrokeStyle(2f), Color.Black)) };

        //Act
        byte[] frame = Draw(c => new SessionWipe(0.5f, WipeEdge.Line(0f), 0f).Render(c, Info, session, lines, session, null));

        //Assert - filled on the left, the line drawing (empty inside) on the right
        At(frame, 25, 50).Should().Be(new Rgba32(0, 128, 0, 255));
        At(frame, 75, 50).A.Should().Be(0);
    }

    [Fact]
    public void The_second_sessions_blend_mode_and_opacity_apply_to_its_part()
    {
        //Arrange
        using DrawingSession red = Filled(Color.Red);
        using DrawingSession blue = Filled(Color.Blue);
        var faded = new SessionRenderOptions { Opacity = 0.5f };

        //Act
        byte[] frame = Draw(c => new SessionWipe(0.5f, WipeEdge.Line(180f), 0f).Render(c, Info, red, null, blue, faded));

        //Assert - right to left: the right half is half blue over transparency, the left half red
        Rgba32 right = At(frame, 80, 50);
        right.B.Should().Be(255);
        Math.Abs(right.A - 128).Should().BeLessThanOrEqualTo(1);
        At(frame, 20, 50).Should().Be(new Rgba32(255, 0, 0, 255));
    }

    [Fact]
    public void Render_with_actions_wipes_between_any_two_pictures()
    {
        //Act
        byte[] frame = Draw(c => new SessionWipe(0.5f, WipeEdge.Line(90f), 0f).Render(c, Info,
            first => first.Clear(new SKColor(255, 255, 0, 255)),
            second => second.Clear(new SKColor(0, 255, 255, 255))));

        //Assert - top to bottom: the top half is the second picture
        At(frame, 50, 20).Should().Be(new Rgba32(0, 255, 255, 255));
        At(frame, 50, 80).Should().Be(new Rgba32(255, 255, 0, 255));
    }
}
