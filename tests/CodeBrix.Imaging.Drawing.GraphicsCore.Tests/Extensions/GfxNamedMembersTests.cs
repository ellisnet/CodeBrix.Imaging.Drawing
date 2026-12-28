using CodeBrix.GraphicsCore.Skia;
using CodeBrix.Imaging.Drawing.Extensions;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.Drawing.Shapes;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Extensions;

/// <summary>
/// The public members this flavour names after CodeBrix.GraphicsCore's Gfx types, where the Skia flavour
/// names them after SkiaSharp's (ToGfxColor for ToSKColor, GetColorAsGfx for GetColorAsSkia, ...). The
/// linked suite reaches some of them through internal members with the Skia flavour's names; these tests
/// call the public names, as an application does.
/// </summary>
public class GfxNamedMembersTests
{
    [Fact]
    public void Color_converts_to_a_gfx_color_and_back()
    {
        //Arrange
        Color color = Color.FromRgba(12, 34, 56, 200);

        //Act
        GfxColor converted = color.ToGfxColor();

        //Assert
        converted.Should().Be(new GfxColor(12, 34, 56, 200));
        converted.ToImagingColor().Should().Be(color);
    }

    [Fact]
    public void Sizes_and_points_convert_to_gfx_types_and_back()
    {
        //Arrange
        var size = new Size(1000, 500);
        var sizeF = new SizeF(12.5f, 7.25f);
        var point = new Point(3, 9);
        var pointF = new PointF(3.5f, 9.75f);

        //Act
        GfxSizeI gfxSizeI = size.ToGfxSizeI();
        GfxSize gfxSize = sizeF.ToGfxSize();
        GfxPointI gfxPointI = point.ToGfxPointI();
        GfxPoint gfxPoint = pointF.ToGfxPoint();

        //Assert
        gfxSizeI.Should().Be(new GfxSizeI(1000, 500));
        gfxSize.Should().Be(new GfxSize(12.5f, 7.25f));
        gfxPointI.Should().Be(new GfxPointI(3, 9));
        gfxPoint.Should().Be(new GfxPoint(3.5f, 9.75f));
        gfxSizeI.ToImagingSize().Should().Be(size);
        gfxSize.ToImagingSizeF().Should().Be(sizeF);
        gfxPointI.ToImagingPoint().Should().Be(point);
        gfxPoint.ToImagingPointF().Should().Be(pointF);
    }

    [Fact]
    public void RectangleF_to_gfx_rect_maps_xywh_to_ltrb()
    {
        //Arrange
        var rect = new RectangleF(10f, 20f, 30f, 40f);

        //Act
        GfxRect converted = rect.ToGfxRect();

        //Assert
        converted.Should().Be(new GfxRect(10f, 20f, 40f, 60f));
        converted.ToImagingRectangleF().Should().Be(rect);
    }

    [Fact]
    public void Options_and_session_read_their_colors_and_sizes_as_gfx_types()
    {
        //Arrange
        var options = new DrawingSessionOptions
        {
            CalibrationSize = new Size(1600, 900),
            BackgroundFillColor = Color.FromRgb(1, 2, 3),
            SurfaceClearColor = Color.FromRgb(4, 5, 6),
        };

        //Act
        using var session = new DrawingSession(options);

        //Assert
        options.GetCalibrationSizeAsGfx().Should().Be(new GfxSizeI(1600, 900));
        options.GetBackgroundFillColorAsGfx().Should().Be(new GfxColor(1, 2, 3));
        options.GetSurfaceClearColorAsGfx().Should().Be(new GfxColor(4, 5, 6));
        DrawingSessionOptions.GetDefaultCalibrationSizeAsGfx().ToImagingSize().Should().Be(DrawingSessionOptions.DefaultCalibrationSize);
        session.GetCalibrationSizeAsGfx().Should().Be(new GfxSizeI(1600, 900));
        session.GetBackgroundFillColorAsGfx().Should().Be(new GfxColor(1, 2, 3));
        session.GetSurfaceClearColorAsGfx().Should().Be(new GfxColor(4, 5, 6));
        session.GetDefaultExportSizeAsGfx().ToImagingSize().Should().Be(session.DefaultExportSize);
    }

    [Fact]
    public void Renderer_reads_its_colors_and_sizes_as_gfx_types()
    {
        //Arrange
        using var renderer = new DrawingRenderer(new Size(1600, 900));

        //Act + Assert
        renderer.GetCalibrationSizeAsGfx().ToImagingSize().Should().Be(renderer.CalibrationSize);
        renderer.GetBackgroundFillColorAsGfx().ToImagingColor().Should().Be(renderer.BackgroundFillColor);
        renderer.GetSurfaceClearColorAsGfx().ToImagingColor().Should().Be(renderer.SurfaceClearColor);
        renderer.GetLastDrawingRectAsGfx().ToImagingRectangleF().Should().Be(renderer.LastDrawingRect);
        renderer.GetLastCanvasSizeAsGfx().ToImagingSize().Should().Be(renderer.LastCanvasSize);
    }

    [Fact]
    public void Layer_and_shapes_read_their_colors_and_points_as_gfx_types()
    {
        //Arrange
        var layer = new DrawingLayer("Notes", Color.Magenta);
        var circle = new CircleShape(100, 100, 50, 5, Color.Blue);
        var polyline = new PolylineShape(new[] { new PointF(1f, 2f), new PointF(3f, 4f) }, 5, Color.Red);

        //Act
        GfxPoint[] points = polyline.GetPointsAsGfx();

        //Assert
        layer.GetColorAsGfx().Should().Be(GfxColors.Magenta);
        circle.GetColorAsGfx().Should().Be(GfxColors.Blue);
        points.Should().Equal(new GfxPoint(1f, 2f), new GfxPoint(3f, 4f));
    }

    [Fact]
    public void Path_geometry_round_trips_through_a_gfx_path()
    {
        //Arrange
        PathGeometry geometry = new PathGeometryBuilder().MoveTo(0f, 0f).LineTo(10f, 0f).LineTo(10f, 10f).Close().Build();

        //Act
        using GfxPath path = geometry.ToGfxPath();
        PathGeometry back = PathGeometry.FromGfxPath(path);

        //Assert
        path.Bounds.Should().Be(new GfxRect(0f, 0f, 10f, 10f));
        back.ToString().Should().Be(geometry.ToString());
    }

    [Fact]
    public void Image_source_copies_a_gfx_bitmap()
    {
        //Arrange
        using var bitmap = new GfxBitmap(new GfxImageInfo(3, 2, GfxColorType.Rgba8888, GfxAlphaType.Premul));
        bitmap.Erase(GfxColors.Red);

        //Act
        using ImageSource source = ImageSource.FromGfxBitmap(bitmap);

        //Assert
        source.Size.Should().Be(new Size(3, 2));
    }
}
