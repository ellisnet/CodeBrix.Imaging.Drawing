using System;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Painting;
using CodeBrix.Imaging.Drawing.Paths;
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

namespace CodeBrix.Imaging.Drawing.Tests;

/// <summary>
/// The render-time looks (SessionRenderOptions.Paint, Effects, AuthoredLayers; ported from the
/// reference crate's looks tests): line drawings, flat colours, effects off, layer exceptions and
/// masks keeping their coverage - all without changing the scene or the authored render.
/// </summary>
public class SessionPaintTests
{
    private static readonly Size Frame = new Size(100, 100);
    private static readonly SKImageInfo LiveInfo = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);

    private static readonly Color Ink = Color.FromRgb(20, 40, 200);

    private static DrawingSession CreateSession()
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("A", Ink);
        return session;
    }

    private static SessionRenderOptions Line(float width, Color? paper = null, StrokeWidthMode mode = StrokeWidthMode.ScalesWithElement)
        => new SessionRenderOptions
        {
            Paint = SessionPaint.Line(new LinePaint(new PathStrokeStyle(width).WithWidthMode(mode), Color.Black, paper)),
        };

    private static byte[] Live(DrawingSession session, SessionRenderOptions options = null)
    {
        using var bitmap = new SKBitmap(LiveInfo);
        using (var canvas = new SKCanvas(bitmap))
        {
            if (options == null) { session.Render(canvas, LiveInfo); }
            else { session.Render(canvas, LiveInfo, options); }
        }
        return EffectProcessor.ReadStraight(bitmap);
    }

    private static Rgba32 At(byte[] rgba, int x, int y) => TestAssets.PixelAt(rgba, Frame.Width, x, y);

    //The number of inked pixels along a row between two columns
    private static int InkedRun(byte[] rgba, int y, int x0, int x1)
    {
        int count = 0;
        for (int x = x0; x < x1; x++)
        {
            if (At(rgba, x, y).A > 128) { count++; }
        }
        return count;
    }

    [Fact]
    public void The_default_options_draw_the_session_as_before()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.DrawCircle(50, 50, 30, filled: true);
        session.DrawLine(10, 90, 90, 90, 6f, Color.Red);

        //Assert
        new SessionRenderOptions().HasLook.Should().BeFalse();
        new SessionRenderOptions().Paint.Should().BeSameAs(SessionPaint.AsAuthored);
        new SessionRenderOptions().Effects.Should().BeTrue();
        Live(session, new SessionRenderOptions()).Should().Equal(Live(session));
    }

    [Fact]
    public void Line_paint_outlines_every_fill_and_redraws_every_stroke_without_changing_the_scene()
    {
        //Arrange - a filled circle and a 6-wide red line
        using DrawingSession session = CreateSession();
        DrawingShape circle = session.DrawCircle(50, 45, 30, filled: true);
        session.DrawLine(10, 90, 90, 90, 6f, Color.Red);
        byte[] before = Live(session);

        //Act
        byte[] lines = Live(session, Line(2f));

        //Assert - the circle's inside is empty, its edge black; the line is black and 2 wide
        At(lines, 50, 45).A.Should().Be(0);
        Rgba32 edge = At(lines, 20, 45);
        edge.A.Should().BeGreaterThan(100);
        edge.R.Should().BeLessThan(40);
        InkedRun(lines, 45, 15, 25).Should().BeLessThanOrEqualTo(3);
        At(lines, 50, 90).R.Should().BeLessThan(40);
        At(lines, 50, 92).A.Should().BeLessThan(100);
        circle.IsDynamic.Should().BeFalse();
        Live(session).Should().Equal(before);
    }

    [Fact]
    public void Line_paint_with_a_paper_colour_fills_every_filled_shape_under_its_outline()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.DrawCircle(50, 50, 30, filled: true);
        session.DrawCircle(50, 50, 45, 4f, Color.Red);

        //Act
        byte[] paper = Live(session, Line(2f, Color.White));

        //Assert - the filled circle is paper inside; the outlined circle has no paper inside it
        At(paper, 50, 50).Should().Be(new Rgba32(255, 255, 255, 255));
        At(paper, 50, 12).A.Should().Be(0);
    }

    [Fact]
    public void A_fixed_width_line_style_keeps_one_line_weight_under_the_elements_scaling()
    {
        //Arrange - two outlined squares, one in a group scaled three times
        using DrawingSession session = CreateSession();
        session.DrawRectangle(10, 10, 20, 20);
        var group = new DrawingGroup();
        group.Add(new RectangleShape(15, 15, 10, 10));
        group.Transform = new DrawingTransform(new PointF(45f, 45f), 0f, 3f, 3f, new PointF(20f, 20f));
        session.DrawShape(group);

        //Act
        byte[] scaled = Live(session, Line(2f));
        byte[] fixedWidth = Live(session, Line(2f, null, StrokeWidthMode.Fixed));

        //Assert - scaling with the element the grouped square's left edge is three times as wide
        int plainEdge = InkedRun(scaled, 20, 5, 15);
        int groupedScaled = InkedRun(scaled, 65, 45, 60);
        int groupedFixed = InkedRun(fixedWidth, 65, 45, 60);
        groupedScaled.Should().BeGreaterThan(plainEdge + 2);
        Math.Abs(groupedFixed - plainEdge).Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public void Flat_paint_fills_a_gradient_with_its_average_and_keeps_outlines_as_authored()
    {
        //Arrange - a black-to-white gradient rectangle and a red outline
        using DrawingSession session = CreateSession();
        session.DrawShape(new RectangleShape(0, 0, 100, 50, new LinearGradientFill(new PointF(0, 0), new PointF(100, 0), Color.Black, Color.White)));
        session.DrawRectangle(20, 70, 60, 20, 4f, Color.Red);
        byte[] authored = Live(session);

        //Act
        byte[] flat = Live(session, new SessionRenderOptions { Paint = SessionPaint.Flat });

        //Assert - one grey (the ramp's average) everywhere in the rectangle; the outline unchanged
        Rgba32 left = At(flat, 5, 25), right = At(flat, 95, 25);
        left.Should().Be(right);
        Math.Abs(left.R - 128).Should().BeLessThanOrEqualTo(1);
        At(flat, 50, 70).Should().Be(At(authored, 50, 70));
    }

    [Fact]
    public void A_picture_is_left_out_of_a_line_drawing_and_becomes_its_average_colour_when_flat()
    {
        //Arrange - a 2 x 1 picture, one opaque red pixel and one transparent one, and a circle
        using DrawingSession session = CreateSession();
        using ImageSource picture = ImageSource.FromRgba(new byte[] { 255, 0, 0, 255, 0, 0, 0, 0 }, 2, 1);
        session.DrawImage(picture, new RectangleF(0, 0, 40, 40));
        session.DrawCircle(70, 70, 20, filled: true);

        //Act
        byte[] lines = Live(session, Line(2f));
        byte[] flat = Live(session, new SessionRenderOptions { Paint = SessionPaint.Flat });

        //Assert - lines: no picture; flat: pure red at half alpha over the whole picture
        At(lines, 20, 20).A.Should().Be(0);
        At(lines, 50, 70).A.Should().BeGreaterThan(100);
        Rgba32 average = At(flat, 20, 20);
        average.R.Should().Be(255);
        average.G.Should().Be(0);
        Math.Abs(average.A - 128).Should().BeLessThanOrEqualTo(1);
        At(flat, 35, 20).Should().Be(average);
    }

    [Fact]
    public void An_ownership_map_is_left_out_of_a_line_drawing_and_flat_is_its_owners_colours_by_area()
    {
        //Arrange - a map whose left half is owned by a rectangle (blue), the right half nobody's (white)
        using var source = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(10, 10) });
        source.AddLayer("Owners", Color.Black);
        source.DrawRectangle(0, 0, 5, 10, filled: true);
        DrawingOwnershipMap map = source.ExportOwnershipMap(new Size(10, 10));
        using DrawingSession session = CreateSession();
        session.DrawShape(new OwnershipShape(map, new[] { Color.FromRgb(0, 0, 255) }, new RectangleF(0, 0, 100, 100),
            new OwnershipShapeOptions { Unowned = Color.White }));

        //Act
        byte[] lines = Live(session, Line(2f));
        byte[] flat = Live(session, new SessionRenderOptions { Paint = SessionPaint.Flat });

        //Assert - half blue, half white: (0.5, 0.5, 1)
        At(lines, 50, 50).A.Should().Be(0);
        Rgba32 average = At(flat, 20, 50);
        Math.Abs(average.R - 128).Should().BeLessThanOrEqualTo(1);
        average.B.Should().Be(255);
        At(flat, 80, 50).Should().Be(average);
    }

    [Fact]
    public void The_effects_switch_drops_blur_glow_and_shadow_but_keeps_a_layers_frame_operations()
    {
        //Arrange - a blurred square on a layer with a shadow and a gamma
        using DrawingSession session = CreateSession();
        DrawingShape square = session.DrawRectangle(30, 30, 40, 40, filled: true, color: Color.FromRgb(100, 100, 100));
        square.Effects = DrawingEffects.Blur(8f);
        session.Layers[0].Effects = DrawingEffects.DropShadow(new PointF(10f, 10f), 2f, Color.Black);
        session.Layers[0].FrameOperations = DrawingFrameOperations.None.WithGamma(2f);

        //Act
        byte[] authored = Live(session);
        byte[] plain = Live(session, new SessionRenderOptions { Effects = false });

        //Assert - sharp edges, no shadow, but the gamma still darkens the grey
        At(authored, 31, 50).Should().NotBe(At(plain, 31, 50));
        At(plain, 31, 50).A.Should().Be(255);
        At(plain, 28, 50).A.Should().Be(0);
        At(plain, 75, 75).A.Should().Be(0);
        At(plain, 50, 50).R.Should().Be(PlaneKernels.UnitToByte(MathF.Pow(100f / 255f, 2f)));
    }

    [Fact]
    public void A_layer_named_as_an_exception_is_drawn_as_authored()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.DrawCircle(25, 50, 20, filled: true);
        session.ActiveLayer = session.AddLayer("Keep", Color.FromRgb(200, 30, 30));
        session.DrawCircle(75, 50, 20, filled: true);
        SessionRenderOptions options = Line(2f);
        options.AuthoredLayers.Add("Keep");

        //Act
        byte[] frame = Live(session, options);

        //Assert - layer A outlined, layer Keep filled
        At(frame, 25, 50).A.Should().Be(0);
        At(frame, 75, 50).Should().Be(new Rgba32(200, 30, 30, 255));
    }

    [Fact]
    public void A_mask_keeps_its_coverage_in_every_look()
    {
        //Arrange - a layer masked inside its left half
        using DrawingSession session = CreateSession();
        session.DrawCircle(50, 50, 30, filled: true);
        session.Layers[0].Mask = DrawingMask.Inside(PathGeometry.Rectangle(new RectangleF(0, 0, 50, 100)));

        //Act
        byte[] lines = Live(session, Line(2f));
        byte[] flat = Live(session, new SessionRenderOptions { Paint = SessionPaint.Flat });

        //Assert - the outline shows on the left only; the flat circle is cut at the mask's edge
        At(lines, 20, 50).A.Should().BeGreaterThan(100);
        At(lines, 80, 50).A.Should().Be(0);
        At(flat, 40, 50).Should().Be(new Rgba32(20, 40, 200, 255));
        At(flat, 60, 50).A.Should().Be(0);
    }

    [Fact]
    public void Line_paint_draws_text_as_outlined_letters()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.Fonts.RegisterFont(TestAssets.OpenSansPath);
        session.DrawText("HO", 10, 80, 70);

        //Act
        int filled = TestAssets.CountInked(Live(session));
        int outlined = TestAssets.CountInked(Live(session, Line(1f)));

        //Assert
        outlined.Should().BeGreaterThan(0);
        outlined.Should().BeLessThan(filled * 3 / 4);
    }

    [Fact]
    public void A_look_render_leaves_the_live_caches_with_the_authored_drawing()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.DrawCircle(50, 50, 30, filled: true);
        using DrawingSession fresh = CreateSession();
        fresh.DrawCircle(50, 50, 30, filled: true);
        Live(session);

        //Act
        Live(session, Line(3f));
        byte[] after = Live(session);

        //Assert
        after.Should().Equal(Live(fresh));
    }

    [Fact]
    public void Noise_and_particles_are_left_out_of_a_line_drawing_and_particles_stay_as_authored_when_flat()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.DrawShape(new NoiseShape(new RectangleF(0, 0, 40, 40), DrawingNoiseKind.Value, 3, 0.2f));
        var system = new DrawingParticleSystem(5);
        system.AddEmitter(new DrawingParticleEmitter { X = 70f, Y = 70f, Burst = 5, Lifetime = 50.0, Speed = 0f, StartSize = 8f, EndSize = 8f,
            StartColor = Color.Red, EndColor = Color.Red, StartOpacity = 1f, EndOpacity = 1f });
        session.DrawParticles(system, 1.0, 0f);
        byte[] authored = Live(session);

        //Act
        byte[] lines = Live(session, Line(2f));
        byte[] flat = Live(session, new SessionRenderOptions { Paint = SessionPaint.Flat });

        //Assert
        TestAssets.CountInked(lines).Should().Be(0);
        At(flat, 70, 70).Should().Be(At(authored, 70, 70));
        At(flat, 10, 10).Should().Be(At(flat, 30, 30));
    }
}
