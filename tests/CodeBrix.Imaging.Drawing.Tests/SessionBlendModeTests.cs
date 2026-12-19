using System;
using CodeBrix.Imaging.Drawing.Models;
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
/// Blend modes on elements, on layers and on a whole session at render time: each mode's
/// formula on known colours, the order with opacity, and Normal drawing exactly as before.
/// </summary>
public class SessionBlendModeTests
{
    private static readonly Size Frame = new Size(100, 100);
    private static readonly SKImageInfo LiveInfo = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);

    private static readonly Color Paper = Color.FromRgb(200, 200, 200);
    private static readonly Color Ink = Color.FromRgb(255, 128, 0);

    //A light-grey rectangle on the base layer and an orange one over half of it on a second layer
    private static DrawingSession CreateLayered(SessionBlendMode mode)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.Black });
        session.AddLayer("Paper", Paper);
        session.DrawRectangle(0, 0, 100, 100, filled: true);
        DrawingLayer ink = session.AddLayer("Ink", Ink);
        session.ActiveLayer = ink;
        session.DrawRectangle(50, 0, 50, 100, filled: true);
        ink.BlendMode = mode;
        return session;
    }

    private static Rgba32 At(byte[] rgba, int x, int y) => TestAssets.PixelAt(rgba, 100, x, y);

    private static void ShouldBeNear(Rgba32 pixel, int r, int g, int b)
    {
        Math.Abs(pixel.R - r).Should().BeLessThanOrEqualTo(2);
        Math.Abs(pixel.G - g).Should().BeLessThanOrEqualTo(2);
        Math.Abs(pixel.B - b).Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public void Blend_modes_are_Normal_by_default()
    {
        //Assert
        new DrawingLayer("Layer", Color.White).BlendMode.Should().Be(SessionBlendMode.Normal);
        new RectangleShape(0, 0, 1, 1).BlendMode.Should().Be(SessionBlendMode.Normal);
        new SessionRenderOptions().BlendMode.Should().Be(SessionBlendMode.Normal);
        new SessionRenderOptions().Opacity.Should().Be(1f);
    }

    [Fact]
    public void Undefined_modes_and_opacities_are_rejected()
    {
        //Act
        Action layer = () => new DrawingLayer("Layer", Color.White).BlendMode = (SessionBlendMode)99;
        Action element = () => new RectangleShape(0, 0, 1, 1).BlendMode = (SessionBlendMode)99;
        Action options = () => new SessionRenderOptions().BlendMode = (SessionBlendMode)(-1);
        Action opacity = () => new SessionRenderOptions().Opacity = 1.5f;

        //Assert
        layer.Should().Throw<ArgumentOutOfRangeException>();
        element.Should().Throw<ArgumentOutOfRangeException>();
        options.Should().Throw<ArgumentOutOfRangeException>();
        opacity.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Normal_set_explicitly_draws_exactly_as_before()
    {
        //Arrange
        using DrawingSession plain = CreateLayered(SessionBlendMode.Normal);
        using DrawingSession explicitNormal = CreateLayered(SessionBlendMode.Normal);
        explicitNormal.Layers[1].GetElements()[0].BlendMode = SessionBlendMode.Normal;
        plain.Layers[1].BlendMode.Should().Be(SessionBlendMode.Normal);

        //Assert
        explicitNormal.ExportPixels(Frame).Should().Equal(plain.ExportPixels(Frame));
        explicitNormal.Layers[1].GetElements()[0].IsDynamic.Should().BeFalse();
    }

    [Theory]
    [InlineData(SessionBlendMode.Normal, 255, 128, 0)]
    [InlineData(SessionBlendMode.Multiply, 200, 100, 0)]
    [InlineData(SessionBlendMode.Screen, 255, 228, 200)]
    [InlineData(SessionBlendMode.Darken, 200, 128, 0)]
    [InlineData(SessionBlendMode.Lighten, 255, 200, 200)]
    [InlineData(SessionBlendMode.Add, 255, 255, 200)]
    [InlineData(SessionBlendMode.Overlay, 255, 200, 145)]
    public void A_layer_blends_with_the_layers_below_by_its_mode(SessionBlendMode mode, int r, int g, int b)
    {
        //Arrange
        using DrawingSession session = CreateLayered(mode);

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert - over the paper the formula; where the ink layer has nothing, the paper alone
        ShouldBeNear(At(frame, 75, 50), r, g, b);
        ShouldBeNear(At(frame, 25, 50), 200, 200, 200);
    }

    [Fact]
    public void A_blended_layer_composites_at_its_opacity_and_the_live_render_matches_the_export()
    {
        //Arrange
        using DrawingSession session = CreateLayered(SessionBlendMode.Multiply);
        session.Layers[1].Opacity = 0.5f;

        //Act
        byte[] frame = session.ExportPixels(Frame);
        using var bitmap = new SKBitmap(LiveInfo);
        using (var canvas = new SKCanvas(bitmap)) { session.Render(canvas, LiveInfo); }

        //Assert - half way between the paper and the multiplied colour
        ShouldBeNear(At(frame, 75, 50), 200, 150, 100);
        Rgba32 live = TestAssets.PixelAt(bitmap.Bytes, 100, 75, 50);
        ShouldBeNear(live, 200, 150, 100);
    }

    [Fact]
    public void Changing_a_layer_blend_mode_recomposites_the_live_render()
    {
        //Arrange
        using DrawingSession session = CreateLayered(SessionBlendMode.Normal);
        using var bitmap = new SKBitmap(LiveInfo);
        using var canvas = new SKCanvas(bitmap);
        session.Render(canvas, LiveInfo);
        int redraws = session.Renderer.LayerFullRedrawCount;

        //Act
        session.Layers[1].BlendMode = SessionBlendMode.Multiply;
        session.Render(canvas, LiveInfo);

        //Assert - the new composite, without redrawing any layer's elements
        ShouldBeNear(TestAssets.PixelAt(bitmap.Bytes, 100, 75, 50), 200, 100, 0);
        session.Renderer.LayerFullRedrawCount.Should().Be(redraws);
    }

    [Fact]
    public void An_element_blends_with_the_elements_before_it_on_its_layer_and_never_with_other_layers()
    {
        //Arrange - the paper on its own layer; on the ink layer a yellow rectangle, then an orange
        //  one that multiplies with it
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.Black });
        session.AddLayer("Paper", Paper);
        session.DrawRectangle(0, 0, 100, 100, filled: true);
        session.ActiveLayer = session.AddLayer("Ink", Ink);
        session.DrawRectangle(0, 50, 100, 50, filled: true, color: Color.FromRgb(255, 255, 0));
        DrawingShape multiplied = session.DrawRectangle(50, 0, 50, 100, filled: true);
        multiplied.BlendMode = SessionBlendMode.Multiply;

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert - over the yellow: multiplied; over nothing on its layer: its own colour (the paper is another layer)
        ShouldBeNear(At(frame, 75, 75), 255, 128, 0);
        ShouldBeNear(At(frame, 75, 25), 255, 128, 0);
        ShouldBeNear(At(frame, 25, 75), 255, 255, 0);
        multiplied.IsDynamic.Should().BeTrue();
    }

    [Fact]
    public void A_blended_element_is_put_down_at_its_opacity()
    {
        //Arrange - white under a half-opaque multiplied orange on one layer
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.Black });
        session.AddLayer("Ink", Ink);
        session.DrawRectangle(0, 0, 100, 100, filled: true, color: Color.White);
        DrawingShape multiplied = session.DrawRectangle(50, 0, 50, 100, filled: true, color: Color.FromRgb(0, 0, 0));
        multiplied.BlendMode = SessionBlendMode.Multiply;
        multiplied.Opacity = 0.5f;

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert - white x black multiplied is black, put down at half: mid grey
        ShouldBeNear(At(frame, 75, 50), 128, 128, 128);
    }

    [Fact]
    public void Render_options_blend_the_whole_picture_over_the_canvas_and_leave_the_overlays_alone()
    {
        //Arrange - a red square with no background, rendered over a grey canvas
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Ink", Color.Red);
        session.DrawRectangle(20, 20, 40, 40, filled: true);
        using var bitmap = new SKBitmap(LiveInfo);
        using var canvas = new SKCanvas(bitmap);

        //Act
        canvas.Clear(new SKColor(128, 128, 128, 255));
        session.Render(canvas, LiveInfo, new SessionRenderOptions { BlendMode = SessionBlendMode.Multiply }, clearCanvas: false);
        Rgba32 multiplied = TestAssets.PixelAt(bitmap.Bytes, 100, 40, 40);
        Rgba32 untouched = TestAssets.PixelAt(bitmap.Bytes, 100, 5, 5);
        canvas.Clear(new SKColor(128, 128, 128, 255));
        session.Render(canvas, LiveInfo, new SessionRenderOptions { Opacity = 0.5f }, clearCanvas: false);
        Rgba32 faded = TestAssets.PixelAt(bitmap.Bytes, 100, 40, 40);

        //Assert
        ShouldBeNear(multiplied, 128, 0, 0);
        ShouldBeNear(untouched, 128, 128, 128);
        ShouldBeNear(faded, 192, 64, 64);
    }

    [Fact]
    public void Default_render_options_render_exactly_as_a_render_without_them()
    {
        //Arrange
        using DrawingSession session = CreateLayered(SessionBlendMode.Screen);
        using var plainBitmap = new SKBitmap(LiveInfo);
        using var optionBitmap = new SKBitmap(LiveInfo);
        using var nullBitmap = new SKBitmap(LiveInfo);

        //Act
        using (var canvas = new SKCanvas(plainBitmap)) { session.Render(canvas, LiveInfo); }
        using (var canvas = new SKCanvas(optionBitmap)) { session.Render(canvas, LiveInfo, new SessionRenderOptions()); }
        using (var canvas = new SKCanvas(nullBitmap)) { session.Render(canvas, LiveInfo, (SessionRenderOptions)null); }

        //Assert
        optionBitmap.Bytes.Should().Equal(plainBitmap.Bytes);
        nullBitmap.Bytes.Should().Equal(plainBitmap.Bytes);
    }

    [Fact]
    public void A_zero_opacity_render_draws_no_picture()
    {
        //Arrange
        using DrawingSession session = CreateLayered(SessionBlendMode.Normal);
        using var bitmap = new SKBitmap(LiveInfo);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(new SKColor(10, 20, 30, 255));

        //Act
        session.Render(canvas, LiveInfo, new SessionRenderOptions { Opacity = 0f }, clearCanvas: false);

        //Assert
        ShouldBeNear(TestAssets.PixelAt(bitmap.Bytes, 100, 75, 50), 10, 20, 30);
    }
}
