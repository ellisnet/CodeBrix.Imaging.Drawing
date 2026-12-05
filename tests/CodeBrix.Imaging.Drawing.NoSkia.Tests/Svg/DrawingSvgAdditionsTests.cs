using System;
using System.Linq;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers the static SVG additions: what a document declares about its size, the box of what it
/// draws and its natural source (ports of the reference crate's bounds tests), a shape fitted by a
/// source rectangle and clipped to the document, the opted-in mix-blend-mode, isolation and
/// non-scaling strokes, text along a path, and documents repainted under the render-time looks.
/// </summary>
public class DrawingSvgAdditionsTests
{
    //The four documents of the reference crate's natural-source tests
    private const string OriginAnchored = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""24"" height=""16"" viewBox=""0 0 24 16""><rect x=""0"" y=""0"" width=""24"" height=""16"" fill=""#ff0000""/></svg>";
    private const string Negative = @"<svg xmlns=""http://www.w3.org/2000/svg""><rect x=""-24"" y=""-16"" width=""24"" height=""16"" fill=""#ff0000""/></svg>";
    private const string Straddling = @"<svg xmlns=""http://www.w3.org/2000/svg""><rect x=""-12"" y=""-8"" width=""24"" height=""16"" fill=""#ff0000""/></svg>";
    private const string Offset = @"<svg xmlns=""http://www.w3.org/2000/svg""><rect x=""40"" y=""40"" width=""24"" height=""16"" fill=""#ff0000""/></svg>";

    private static DrawingSvg Load(string markup, DrawingSvgFeatures features = DrawingSvgFeatures.None)
    {
        var svg = new DrawingSvg { Features = features };
        svg.FromSvg(markup).Should().BeTrue();
        return svg;
    }

    private static DrawingSvg WithRoot(string attributes)
        => Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" " + attributes + @"><rect x=""-12"" y=""-8"" width=""24"" height=""16"" fill=""#00f""/></svg>");

    private static void Near(RectangleF? actual, float x, float y, float width, float height, float tolerance = 1e-3f)
    {
        actual.HasValue.Should().BeTrue();
        RectangleF r = actual.Value;
        r.X.Should().BeApproximately(x, tolerance);
        r.Y.Should().BeApproximately(y, tolerance);
        r.Width.Should().BeApproximately(width, tolerance);
        r.Height.Should().BeApproximately(height, tolerance);
    }

    private static DrawingSession CreateSession(Size size)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size, LayerOpacity = 255 });
        session.AddLayer("Svg", Color.White);
        return session;
    }

    private static Rgba32 At(DrawingSession session, Size size, int x, int y, SessionRenderOptions options = null)
    {
        byte[] pixels;
        if (options == null)
        {
            pixels = session.ExportPixels(size, includeBackground: false);
        }
        else
        {
            var info = new DrawingImageInfo(size.Width, size.Height, DrawingColorType.Rgba8888, DrawingAlphaType.Premul);
            using var bitmap = new DrawingBitmap(info);
            using (var canvas = new DrawingCanvas(bitmap)) { session.Render(canvas, info, options); }
            pixels = EffectProcessor.ReadStraight(bitmap);
        }
        int i = ((y * size.Width) + x) * 4;
        return new Rgba32(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
    }

    [Fact]
    public void DeclaresSize_follows_the_viewbox_or_a_width_and_height_that_are_not_percentages()
    {
        //Arrange
        string[] roots = { @"viewBox=""0 0 10 10""", @"width=""10"" height=""20px""", "", @"width=""10""", @"width=""100%"" height=""10""", @"viewBox=""0 0 0 10""" };

        //Act
        bool[] declared = roots.Select(r =>
        {
            using DrawingSvg svg = WithRoot(r);
            return svg.DeclaresSize;
        }).ToArray();

        //Assert
        declared.Should().Equal(true, true, false, false, false, false);
    }

    [Fact]
    public void NaturalSource_follows_the_rule_for_the_four_documents()
    {
        //Arrange
        using DrawingSvg anchored = Load(OriginAnchored);
        using DrawingSvg negative = Load(Negative);
        using DrawingSvg straddling = Load(Straddling);
        using DrawingSvg offset = Load(Offset);

        //Act / Assert
        anchored.NaturalSource.Should().BeNull("a document that declares its size shows its own box");
        Near(negative.NaturalSource, -24, -16, 24, 16);
        Near(straddling.NaturalSource, -12, -8, 24, 16);
        Near(offset.NaturalSource, 0, 0, 64, 56);
        DrawingRect b = anchored.Bounds;
        anchored.NaturalBounds.Should().Be(new RectangleF(b.Left, b.Top, b.Width, b.Height));
        Near(straddling.NaturalBounds, -12, -8, 24, 16);
        Near(straddling.DrawnBounds, -12, -8, 24, 16);
        negative.DrawnBounds.Value.Right.Should().BeLessThanOrEqualTo(0f);
    }

    [Fact]
    public void DrawnBounds_widen_strokes_by_their_outline_with_caps()
    {
        //Arrange
        using DrawingSvg butt = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><line x1=""10"" y1=""20"" x2=""30"" y2=""20"" stroke=""#000"" stroke-width=""4""/></svg>");
        using DrawingSvg square = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><line x1=""10"" y1=""20"" x2=""30"" y2=""20"" stroke=""#000"" stroke-width=""4"" stroke-linecap=""square""/></svg>");

        //Act / Assert
        Near(butt.DrawnBounds, 10, 18, 20, 4);
        Near(square.DrawnBounds, 8, 18, 24, 4);
    }

    [Fact]
    public void DrawnBounds_follow_a_rotation_and_are_null_when_nothing_is_drawn()
    {
        //Arrange
        using DrawingSvg turned = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><circle cx=""0"" cy=""0"" r=""10"" fill=""#0f0"" transform=""translate(50 50) rotate(30)""/></svg>");
        using DrawingSvg nothing = Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""10"" height=""10""><rect width=""10"" height=""10"" fill=""none""/></svg>");

        //Act / Assert: a turned circle's box is the circle's, not its turned box
        Near(turned.DrawnBounds, 40, 40, 20, 20, 0.05f);
        nothing.DrawnBounds.Should().BeNull();
        nothing.NaturalSource.Should().BeNull();
        nothing.DrawnBounds.Should().BeNull("the second call reads the kept answer");
    }

    [Fact]
    public void DrawnBounds_keep_inside_clips_and_mask_regions_and_leave_out_mask_content()
    {
        //Arrange
        using DrawingSvg clipped = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><clipPath id=""c""><rect x=""0"" y=""0"" width=""10"" height=""10""/></clipPath><rect x=""-20"" y=""-20"" width=""60"" height=""60"" clip-path=""url(#c)""/></svg>");
        using DrawingSvg masked = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><mask id=""m"" mask-type=""alpha"" maskUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100""><rect x=""-50"" y=""-50"" width=""300"" height=""300"" fill=""#fff""/></mask><rect x=""10"" y=""10"" width=""20"" height=""20"" fill=""#f00"" mask=""url(#m)""/></svg>");
        using DrawingSvg narrow = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><mask id=""m"" mask-type=""alpha"" maskUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""15"" height=""100""><rect x=""-50"" y=""-50"" width=""300"" height=""300"" fill=""#fff""/></mask><rect x=""10"" y=""10"" width=""20"" height=""20"" fill=""#f00"" mask=""url(#m)""/></svg>");

        //Act / Assert
        Near(clipped.DrawnBounds, 0, 0, 10, 10);
        Near(masked.DrawnBounds, 10, 10, 20, 20);
        Near(narrow.DrawnBounds, 10, 10, 5, 20);
    }

    [Fact]
    public void DrawnBounds_grow_by_a_blurs_reach()
    {
        //Arrange
        using DrawingSvg blurred = Load(@"<svg xmlns=""http://www.w3.org/2000/svg""><filter id=""b"" x=""-1"" y=""-1"" width=""3"" height=""3""><feGaussianBlur stdDeviation=""2""/></filter><rect x=""10"" y=""10"" width=""20"" height=""20"" fill=""#f00"" filter=""url(#b)""/></svg>");

        //Act / Assert: three standard deviations each side
        Near(blurred.DrawnBounds, 4, 4, 32, 32);
    }

    [Fact]
    public void A_shape_without_a_source_fits_the_document_box_as_before()
    {
        //Arrange
        using DrawingSvg svg = Load(OriginAnchored);

        //Act
        var shape = new DrawingSvgShape(svg, new RectangleF(10, 20, 96, 32));

        //Assert
        shape.Source.Should().BeNull();
        shape.ClipToDocument.Should().BeFalse();
        shape.ContentBounds.Should().Be(new RectangleF(34, 20, 48, 32));
    }

    [Fact]
    public void A_source_rectangle_is_fitted_into_the_destination_in_every_fit_mode()
    {
        //Arrange
        using DrawingSvg svg = Load(Negative);
        var stretch = new DrawingSvgShape(svg, new RectangleF(0, 0, 48, 32), DrawingSvgAspect.Stretch);
        var meet = new DrawingSvgShape(svg, new RectangleF(0, 0, 96, 32), DrawingSvgAspect.Meet);
        var none = new DrawingSvgShape(svg, new RectangleF(5, 5, 10, 10), DrawingSvgAspect.None);

        //Act
        stretch.Source = svg.NaturalSource;
        meet.Source = svg.NaturalSource;
        none.Source = svg.NaturalSource;

        //Assert
        stretch.MapToCalibrated(new PointF(-24, -16)).Should().Be(new PointF(0, 0));
        stretch.MapToCalibrated(new PointF(0, 0)).Should().Be(new PointF(48, 32));
        stretch.GetBounds().Should().Be(new RectangleF(0, 0, 48, 32));
        Near(meet.ContentBounds, 24, 0, 48, 32);
        none.MapToCalibrated(new PointF(-24, -16)).Should().Be(new PointF(5, 5));
    }

    [Fact]
    public void A_source_without_a_positive_size_counts_as_none()
    {
        //Arrange
        using DrawingSvg svg = Load(OriginAnchored);
        var plain = new DrawingSvgShape(svg, new RectangleF(0, 0, 48, 32));
        var flat = new DrawingSvgShape(svg, new RectangleF(0, 0, 48, 32)) { Source = new RectangleF(1, 1, 0, 5) };
        var bad = new DrawingSvgShape(svg, new RectangleF(0, 0, 48, 32)) { Source = new RectangleF(Single.NaN, 0, 5, 5) };

        //Act / Assert
        flat.ContentBounds.Should().Be(plain.ContentBounds);
        bad.ContentBounds.Should().Be(plain.ContentBounds);
        flat.Source.HasValue.Should().BeTrue();
    }

    [Fact]
    public void ClipToDocument_clips_art_that_bleeds_past_the_document_box()
    {
        //Arrange
        using DrawingSvg bleeding = Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""20"" height=""10""><rect x=""-10"" y=""0"" width=""40"" height=""10"" fill=""#f00""/></svg>");
        var size = new Size(80, 20);
        using DrawingSession session = CreateSession(size);
        DrawingSvgShape shape = session.DrawSvg(bleeding, new RectangleF(0, 0, 80, 20));

        //Act
        Rgba32 bleedOff = At(session, size, 10, 10);
        Rgba32 insideOff = At(session, size, 40, 10);
        shape.ClipToDocument = true;
        Rgba32 bleedOn = At(session, size, 10, 10);
        Rgba32 insideOn = At(session, size, 40, 10);

        //Assert: Meet places the 20 x 10 box at scale 2 from x 20 to 60
        bleedOff.Should().Be(new Rgba32(255, 0, 0, 255));
        bleedOn.A.Should().Be(0);
        insideOff.Should().Be(insideOn);
        shape.ContentBounds.Should().Be(new RectangleF(20, 0, 40, 20));
    }

    [Fact]
    public void A_session_draws_a_size_less_symbol_by_its_natural_source()
    {
        //Arrange
        using DrawingSvg svg = Load(Straddling);
        var size = new Size(96, 32);
        using DrawingSession session = CreateSession(size);
        var shape = new DrawingSvgShape(svg, new RectangleF(0, 0, 96, 32)) { Source = svg.NaturalSource, ClipToDocument = true };
        session.DrawShape(shape);

        //Act / Assert
        Near(shape.GetBounds(), 24, 0, 48, 32);
        shape.MapToCalibrated(new PointF(0, 0)).Should().Be(new PointF(48, 16));
        At(session, size, 26, 2).Should().Be(new Rgba32(255, 0, 0, 255));
        At(session, size, 70, 30).Should().Be(new Rgba32(255, 0, 0, 255));
        At(session, size, 20, 16).A.Should().Be(0);
    }

    private const string Blending =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""40"" height=""20"">
  <rect width=""40"" height=""20"" fill=""#ff0000""/>
  <rect id=""m"" x=""0"" width=""20"" height=""20"" fill=""#00ff00"" style=""mix-blend-mode: multiply""/>
  <g isolation=""isolate""><rect x=""20"" width=""20"" height=""20"" fill=""#808080"" style=""mix-blend-mode:screen""/></g>
</svg>";

    [Fact]
    public void MixBlendModes_are_drawn_only_when_switched_on()
    {
        //Arrange
        using DrawingSvg plain = Load(Blending);
        using DrawingSvg blended = Load(Blending, DrawingSvgFeatures.MixBlendModes);
        var size = new Size(40, 20);
        using DrawingSession a = CreateSession(size);
        using DrawingSession b = CreateSession(size);
        a.DrawSvg(plain, new RectangleF(0, 0, 40, 20));
        b.DrawSvg(blended, new RectangleF(0, 0, 40, 20));

        //Act
        Rgba32 asAuthored = At(a, size, 10, 10);
        Rgba32 multiplied = At(b, size, 10, 10);
        Rgba32 isolated = At(b, size, 30, 10);

        //Assert: green multiplied onto red is black; the isolated group's screen has nothing below it
        asAuthored.Should().Be(new Rgba32(0, 255, 0, 255));
        multiplied.Should().Be(new Rgba32(0, 0, 0, 255));
        isolated.Should().Be(new Rgba32(128, 128, 128, 255));
        blended.Features.Should().Be(DrawingSvgFeatures.MixBlendModes);
    }

    [Fact]
    public void A_non_scaling_stroke_keeps_its_width_in_drawing_units()
    {
        //Arrange: a 2-unit stroke in a document scaled 5 times by its viewBox and the fit
        const string markup = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""20"" height=""20"" viewBox=""0 0 10 10""><line x1=""0"" y1=""5"" x2=""10"" y2=""5"" stroke=""#000"" stroke-width=""2"" vector-effect=""non-scaling-stroke""/></svg>";
        using DrawingSvg plain = Load(markup);
        using DrawingSvg fixedWidth = Load(markup, DrawingSvgFeatures.NonScalingStrokes);
        var size = new Size(100, 100);
        using DrawingSession a = CreateSession(size);
        using DrawingSession b = CreateSession(size);
        a.DrawSvg(plain, new RectangleF(0, 0, 100, 100));
        b.DrawSvg(fixedWidth, new RectangleF(0, 0, 100, 100));

        //Act: the line runs along y = 50 (calibrated)
        int scaled = Enumerable.Range(0, 100).Count(y => At(a, size, 50, y).A > 128);
        int kept = Enumerable.Range(0, 100).Count(y => At(b, size, 50, y).A > 128);

        //Assert
        scaled.Should().Be(20, "2 units x 10 as authored");
        kept.Should().Be(2, "2 drawing units");
    }

    [Fact]
    public void Text_follows_its_path()
    {
        //Arrange
        using DrawingSvg svg = new DrawingSvg();
        svg.Fonts.RegisterFont(CodeBrix.Imaging.Drawing.TestSupport.SvgTestAssets.TestFontPath);
        svg.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""200"" height=""200""><path id=""p"" d=""M 20 180 L 180 20"" fill=""none""/><text font-family=""Open Sans"" font-size=""20""><textPath xlink:href=""#p"" startOffset=""50%"" text-anchor=""middle"">diagonal</textPath></text></svg>").Should().BeTrue();

        //Act
        RectangleF drawn = svg.DrawnBounds.Value;

        //Assert: the word lies along the diagonal around its middle, not on a horizontal baseline
        svg.Warnings.Should().NotContain(w => w.Kind == DrawingSvgWarningKind.TextOnPathUnsupported);
        drawn.Width.Should().BeGreaterThan(40f);
        drawn.Height.Should().BeGreaterThan(40f);
        (drawn.X + (drawn.Width / 2f)).Should().BeApproximately(100f, 12f);
        (drawn.Y + (drawn.Height / 2f)).Should().BeApproximately(100f, 12f);
    }

    private const string Painted =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""40"" height=""20"">
  <defs><linearGradient id=""g""><stop offset=""0"" stop-color=""#ff0000""/><stop offset=""1"" stop-color=""#0000ff""/></linearGradient></defs>
  <rect x=""2"" y=""2"" width=""16"" height=""16"" fill=""url(#g)""/>
  <rect x=""22"" y=""2"" width=""16"" height=""16"" fill=""#00ff00""/>
</svg>";

    [Fact]
    public void A_document_is_repainted_under_the_flat_and_line_looks()
    {
        //Arrange
        using DrawingSvg svg = Load(Painted);
        var size = new Size(80, 40);
        using DrawingSession session = CreateSession(size);
        session.DrawSvg(svg, new RectangleF(0, 0, 80, 40));
        var line = new LinePaint(new PathStrokeStyle(2f), Color.FromRgba(0, 0, 0, 255), Color.FromRgba(255, 255, 255, 255));

        //Act
        Rgba32 authored = At(session, size, 6, 20);
        Rgba32 flat = At(session, size, 6, 20, new SessionRenderOptions { Paint = SessionPaint.Flat });
        Rgba32 flatRight = At(session, size, 60, 20, new SessionRenderOptions { Paint = SessionPaint.Flat });
        Rgba32 paper = At(session, size, 20, 20, new SessionRenderOptions { Paint = SessionPaint.Line(line) });
        Rgba32 outline = At(session, size, 4, 20, new SessionRenderOptions { Paint = SessionPaint.Line(line) });

        //Assert: the gradient's average is an even purple; green stays green; the line look draws
        //  the paper colour inside and a black outline along the edge (x 4 calibrated)
        authored.R.Should().BeGreaterThan((byte)200);
        flat.R.Should().BeInRange((byte)120, (byte)136);
        flat.B.Should().BeInRange((byte)120, (byte)136);
        flatRight.Should().Be(new Rgba32(0, 255, 0, 255));
        paper.Should().Be(new Rgba32(255, 255, 255, 255));
        outline.R.Should().BeLessThan((byte)60);
        outline.A.Should().Be(255);
    }
}
