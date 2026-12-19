using System;
using CodeBrix.Imaging.Drawing.Animation;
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
/// Transitions between two layers of a session (the reference crate's layer transitions): the
/// planes' formulas on the incoming layer (dissolve, wipes of every shape, fade through a colour),
/// whole-pixel slides and pushes, fractions fixed or following the session's time.
/// </summary>
public class DrawingSessionLayerTransitionTests
{
    private static readonly Size Frame = new Size(100, 60);
    private static readonly SKImageInfo LiveInfo = new SKImageInfo(100, 60, SKColorType.Rgba8888, SKAlphaType.Premul);

    //A red layer A under a blue layer B, both covering the frame
    private static DrawingSession CreateSession()
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("A", Color.FromRgb(255, 0, 0));
        session.DrawRectangle(0, 0, 100, 60, filled: true);
        session.ActiveLayer = session.AddLayer("B", Color.FromRgb(0, 0, 255));
        session.DrawRectangle(0, 0, 100, 60, filled: true);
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
    public void SetLayerTransition_rejects_unknown_layers_and_a_NaN_fraction()
    {
        //Arrange
        using DrawingSession session = CreateSession();

        //Act
        Action unknown = () => session.SetLayerTransition("A", "C", DrawingTransition.Dissolve(), 0.5f);
        Action nan = () => session.SetLayerTransition("A", "B", DrawingTransition.Dissolve(), float.NaN);
        Action noTransition = () => session.SetLayerTransition("A", "B", null, 0.5f);

        //Assert
        unknown.Should().Throw<ArgumentException>();
        nan.Should().Throw<ArgumentOutOfRangeException>();
        noTransition.Should().Throw<ArgumentNullException>();
        session.HasLayerTransition.Should().BeFalse();
    }

    [Fact]
    public void A_dissolve_weighs_the_incoming_layer_by_the_fraction()
    {
        //Arrange
        using DrawingSession session = CreateSession();

        //Act
        session.SetLayerTransition("A", "B", DrawingTransition.Dissolve(), 0f);
        byte[] start = session.ExportPixels(Frame);
        session.SetLayerTransition("A", "B", DrawingTransition.Dissolve(), 0.25f);
        byte[] quarter = session.ExportPixels(Frame);
        session.SetLayerTransition("A", "B", DrawingTransition.Dissolve(), 1f);
        byte[] end = session.ExportPixels(Frame);

        //Assert
        At(start, 50, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        Rgba32 q = At(quarter, 50, 30);
        Math.Abs(q.R - 191).Should().BeLessThanOrEqualTo(1);
        Math.Abs(q.B - 64).Should().BeLessThanOrEqualTo(1);
        At(end, 50, 30).Should().Be(new Rgba32(0, 0, 255, 255));
    }

    [Fact]
    public void A_hard_wipe_shows_the_incoming_layer_behind_the_edge()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.SetLayerTransition("A", "B", DrawingTransition.Wipe(DrawingTransitionDirection.Right), 0.5f);

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert
        At(frame, 10, 30).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 49, 30).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 50, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        At(frame, 90, 30).Should().Be(new Rgba32(255, 0, 0, 255));
    }

    [Fact]
    public void An_iris_shows_the_incoming_layer_inside_the_circle()
    {
        //Arrange - the centre in calibrated units
        using DrawingSession session = CreateSession();
        session.SetLayerTransition("A", "B", DrawingTransition.Iris(new PointF(50f, 30f), 4f, DrawingWipeProfile.Smooth), 0.4f);

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert
        At(frame, 50, 30).Should().Be(new Rgba32(0, 0, 255, 255));
        At(frame, 0, 0).Should().Be(new Rgba32(255, 0, 0, 255));
    }

    [Fact]
    public void A_fade_through_a_colour_shows_the_colour_in_the_middle()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        DrawingTransition fade = DrawingTransition.FadeThroughColor(Color.White);

        //Act
        session.SetLayerTransition("A", "B", fade, 0.25f);
        byte[] early = session.ExportPixels(Frame);
        session.SetLayerTransition("A", "B", fade, 0.5f);
        byte[] middle = session.ExportPixels(Frame);
        session.SetLayerTransition("A", "B", fade, 0.75f);
        byte[] late = session.ExportPixels(Frame);

        //Assert - half the colour over the outgoing; the colour; half the colour over the incoming
        Rgba32 e = At(early, 50, 30);
        e.R.Should().Be(255);
        Math.Abs(e.G - 128).Should().BeLessThanOrEqualTo(1);
        At(middle, 50, 30).Should().Be(new Rgba32(255, 255, 255, 255));
        Rgba32 l = At(late, 50, 30);
        Math.Abs(l.R - 128).Should().BeLessThanOrEqualTo(1);
        l.B.Should().Be(255);
    }

    [Fact]
    public void A_slide_moves_the_incoming_layer_in_by_whole_pixels()
    {
        //Arrange - half way: the incoming layer covers the left half
        using DrawingSession session = CreateSession();
        session.Layers[1].Clear();
        session.ActiveLayer = session.Layers[1];
        session.DrawRectangle(0, 0, 50, 60, filled: true);
        session.SetLayerTransition("A", "B", DrawingTransition.Slide(DrawingTransitionDirection.Right), 0.5f);

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert - the blue left half of B has moved 50 pixels right of where it started (-100 + 50)
        At(frame, 10, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        At(frame, 60, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        At(frame, 30, 30).Should().Be(new Rgba32(255, 0, 0, 255));
    }

    [Fact]
    public void A_push_moves_both_layers()
    {
        //Arrange - B blue on its left half only; A red with a green right half
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.Black });
        session.AddLayer("A", Color.FromRgb(255, 0, 0));
        session.DrawRectangle(0, 0, 50, 60, filled: true);
        session.DrawRectangle(50, 0, 50, 60, filled: true, color: Color.FromRgb(0, 255, 0));
        session.ActiveLayer = session.AddLayer("B", Color.FromRgb(0, 0, 255));
        session.DrawRectangle(0, 0, 100, 60, filled: true);
        session.SetLayerTransition("A", "B", DrawingTransition.Push(DrawingTransitionDirection.Left), 0.3f);

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert - A moved 30 pixels left (its green half now starts at 20), B entered from the right edge
        At(frame, 10, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        At(frame, 25, 30).Should().Be(new Rgba32(0, 255, 0, 255));
        At(frame, 80, 30).Should().Be(new Rgba32(0, 0, 255, 255));
    }

    [Fact]
    public void A_fraction_function_follows_the_session_time_and_the_live_render_matches_the_export()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        var track = new FloatTrack();
        track.Add(0.0, 0f);
        track.Add(2.0, 1f);
        session.SetLayerTransition("A", "B", DrawingTransition.Dissolve(), track);

        //Act
        session.Time = 0.0;
        byte[] start = Live(session);
        session.Time = 1.0;
        byte[] middleLive = Live(session);
        byte[] middleExport = session.ExportPixels(Frame);
        session.Time = 2.0;
        byte[] end = Live(session);

        //Assert
        At(start, 50, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        At(middleLive, 50, 30).Should().Be(At(middleExport, 50, 30));
        Math.Abs(At(middleLive, 50, 30).R - 128).Should().BeLessThanOrEqualTo(1);
        At(end, 50, 30).Should().Be(new Rgba32(0, 0, 255, 255));
    }

    [Fact]
    public void Clearing_the_transition_draws_exactly_as_before()
    {
        //Arrange
        using DrawingSession plain = CreateSession();
        using DrawingSession session = CreateSession();
        byte[] before = Live(plain);
        session.SetLayerTransition("A", "B", DrawingTransition.Wipe(DrawingTransitionDirection.Down, 5f), 0.5f);
        Live(session);

        //Act
        session.ClearLayerTransition();

        //Assert
        session.HasLayerTransition.Should().BeFalse();
        Live(session).Should().Equal(before);
        session.ExportPixels(Frame).Should().Equal(plain.ExportPixels(Frame));
    }

    [Theory]
    [InlineData(0f, 0, 0, 255)]
    [InlineData(1f, 255, 0, 0)]
    public void An_incoming_layer_below_the_outgoing_one_is_shown_over_it(float fraction, int red, int green, int blue)
    {
        //Arrange - B (blue) is above A (red); the transition goes from B to A
        using DrawingSession session = CreateSession();
        session.SetLayerTransition("B", "A", DrawingTransition.Dissolve(), fraction);

        //Act
        byte[] export = session.ExportPixels(Frame);
        byte[] live = Live(session);

        //Assert - 0 = only the outgoing layer, 1 = only the incoming one, live and exported alike
        At(export, 50, 30).Should().Be(new Rgba32((byte)red, (byte)green, (byte)blue, 255));
        At(live, 50, 30).Should().Be(new Rgba32((byte)red, (byte)green, (byte)blue, 255));
    }

    [Fact]
    public void A_fade_through_a_colour_to_a_lower_layer_covers_the_outgoing_layer_with_the_colour()
    {
        //Arrange - from B (blue, above) to A (red, below) through white, at the middle
        using DrawingSession session = CreateSession();
        session.SetLayerTransition("B", "A", DrawingTransition.FadeThroughColor(Color.White), 0.5f);

        //Act
        byte[] export = session.ExportPixels(Frame);

        //Assert
        At(export, 50, 30).Should().Be(new Rgba32(255, 255, 255, 255));
    }

    [Fact]
    public void An_incoming_layer_below_the_outgoing_one_keeps_the_layers_above_both_on_top()
    {
        //Arrange - a green strip on a third layer above both
        using DrawingSession session = CreateSession();
        session.ActiveLayer = session.AddLayer("C", Color.FromRgb(0, 255, 0));
        session.DrawRectangle(0, 0, 20, 60, filled: true);
        session.SetLayerTransition("B", "A", DrawingTransition.Dissolve(), 1f);

        //Act
        byte[] export = session.ExportPixels(Frame);

        //Assert
        At(export, 10, 30).Should().Be(new Rgba32(0, 255, 0, 255));
        At(export, 60, 30).Should().Be(new Rgba32(255, 0, 0, 255));
    }
}
