using System;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Painting;
using CodeBrix.Imaging.Drawing.SafeAreas;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;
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

/// <summary>DrawingLayer.StartTime / EndTime: outside its window a layer is skipped everywhere, as a hidden layer is.</summary>
public class DrawingLayerTimeWindowTests
{
    private static readonly Size Frame = new Size(100, 100);
    private static readonly SKImageInfo LiveInfo = new SKImageInfo(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);

    //Two layers; the second (a big translucent disc) is the one with a window
    private static DrawingSession CreateSession(bool withSecond, bool transparent = false)
    {
        var session = new DrawingSession(new DrawingSessionOptions
        {
            CalibrationSize = Frame,
            LayerOpacity = 255,
            BackgroundFillColor = transparent ? Color.Transparent : Color.Black,
        });
        session.AddLayer("Base", Color.Red);
        session.DrawRectangle(10, 10, 40, 30, filled: true);
        session.DrawLine(5, 90, 95, 60, thickness: 4);
        if (withSecond)
        {
            DrawingLayer second = session.AddLayer("Second", Color.FromRgba(40, 200, 255, 180));
            session.ActiveLayer = second;
            session.DrawCircle(60, 60, 30, filled: true);
            second.IsSafeAreaChecked = true;
        }
        return session;
    }

    private static byte[] RenderLive(DrawingSession session)
    {
        using var bitmap = new SKBitmap(LiveInfo);
        using var canvas = new SKCanvas(bitmap);
        session.Render(canvas, LiveInfo);
        return bitmap.Bytes;
    }

    [Fact]
    public void A_layer_has_no_time_window_by_default()
    {
        //Arrange
        var layer = new DrawingLayer("Layer", Color.White);

        //Assert
        layer.StartTime.Should().BeNull();
        layer.EndTime.Should().BeNull();
        layer.IsVisibleAt(-1e9).Should().BeTrue();
        layer.IsVisibleAt(0).Should().BeTrue();
        layer.IsVisibleAt(1e9).Should().BeTrue();
    }

    [Fact]
    public void IsVisibleAt_takes_the_start_and_not_the_end_and_needs_IsVisible()
    {
        //Arrange
        var layer = new DrawingLayer("Layer", Color.White) { StartTime = 1, EndTime = 2 };

        //Assert
        layer.IsVisibleAt(0.999).Should().BeFalse();
        layer.IsVisibleAt(1).Should().BeTrue();
        layer.IsVisibleAt(1.999).Should().BeTrue();
        layer.IsVisibleAt(2).Should().BeFalse();
        layer.IsVisible = false;
        layer.IsVisibleAt(1.5).Should().BeFalse();
    }

    [Fact]
    public void A_time_window_rejects_NaN()
    {
        //Arrange
        var layer = new DrawingLayer("Layer", Color.White);

        //Act
        Action start = () => layer.StartTime = Double.NaN;
        Action end = () => layer.EndTime = Double.NaN;

        //Assert
        start.Should().Throw<ArgumentOutOfRangeException>();
        end.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_layer_outside_its_window_exports_exactly_like_a_session_without_it(bool transparent)
    {
        //Arrange
        using DrawingSession windowed = CreateSession(true, transparent);
        windowed.Layers[1].StartTime = 1;
        windowed.Layers[1].EndTime = 2;
        using DrawingSession without = CreateSession(false, transparent);
        using DrawingSession with = CreateSession(true, transparent);

        //Act + Assert
        foreach (double time in new[] { 0.0, 2.0, 5.0 })
        {
            windowed.Time = time;
            windowed.ExportPixels(Frame).Should().Equal(without.ExportPixels(Frame));
        }
        windowed.Time = 1.5;
        windowed.ExportPixels(Frame).Should().Equal(with.ExportPixels(Frame));
    }

    [Fact]
    public void A_layer_outside_its_window_is_left_out_of_masks_ownership_maps_and_safe_area_checks()
    {
        //Arrange
        using DrawingSession windowed = CreateSession(true, true);
        windowed.Layers[1].EndTime = 1;
        windowed.Time = 3;
        using DrawingSession without = CreateSession(false, true);
        var guide = new SafeAreaGuide("Edges", SafeAreaMargins.Uniform(0.2f));

        //Assert
        foreach (MaskMeaning meaning in new[] { MaskMeaning.Coverage, MaskMeaning.VisibleAlpha, MaskMeaning.HardEdged })
        {
            windowed.ExportMask(Frame, meaning).Data.Should().Equal(without.ExportMask(Frame, meaning).Data);
        }
        DrawingOwnershipMap map = windowed.ExportOwnershipMap(Frame);
        map.ElementCount.Should().Be(2);
        windowed.CheckSafeArea(guide).Count.Should().Be(0);
        windowed.Time = 0.5;
        windowed.CheckSafeArea(guide).Count.Should().BeGreaterThan(0);
    }

    [Fact]
    public void Live_renders_follow_the_window_across_seeks_and_match_fresh_renders()
    {
        //Arrange
        using DrawingSession session = CreateSession(true);
        session.Layers[1].StartTime = 1;
        using DrawingSession without = CreateSession(false);
        using DrawingSession with = CreateSession(true);

        //Act
        session.Time = 0;
        byte[] before = RenderLive(session);
        session.Time = 1.25;
        byte[] inside = RenderLive(session);
        session.Time = 0.5;
        byte[] back = RenderLive(session);

        //Assert
        before.Should().Equal(RenderLive(without));
        inside.Should().Equal(RenderLive(with));
        back.Should().Equal(RenderLive(without));
    }

    [Fact]
    public void A_matte_layer_ignores_its_own_window()
    {
        //Arrange - content kept only where the matte layer's disc is, the matte outside its window
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.Black });
        DrawingLayer content = session.AddLayer("Content", Color.Red);
        session.DrawRectangle(0, 0, 100, 100, filled: true);
        DrawingLayer matte = session.AddLayer("Matte", Color.White);
        session.ActiveLayer = matte;
        session.DrawCircle(50, 50, 20, filled: true);
        content.Mask = DrawingMask.FromLayer(matte);
        matte.StartTime = 10;

        //Act
        byte[] frame = session.ExportPixels(Frame);

        //Assert - red inside the disc, black outside, no white disc drawn
        TestAssets.PixelAt(frame, 100, 50, 50).R.Should().Be(255);
        TestAssets.PixelAt(frame, 100, 50, 50).G.Should().Be(0);
        TestAssets.PixelAt(frame, 100, 5, 5).R.Should().Be(0);
    }
}
