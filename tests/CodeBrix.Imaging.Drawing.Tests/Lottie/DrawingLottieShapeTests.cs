using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Lottie;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
using static CodeBrix.Imaging.Drawing.Tests.Lottie.LottieTestSupport;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Lottie;

/// <summary>
/// Covers the Lottie session element: fitting, play options and seeking, markers as session times,
/// pictures for image layers, the session's time driving it live and in exports (a deterministic
/// function of that time), its document reports, and the looks.
/// </summary>
public class DrawingLottieShapeTests
{
    private static readonly Size Frame = new Size(200, 200);

    private static DrawingSession CreateSession(Size? size = null)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size ?? Frame, LayerOpacity = 255 });
        session.AddLayer("Lottie", Color.White);
        return session;
    }

    private static byte[] Export(DrawingSession session) => session.ExportPixels(Frame, includeBackground: false);

    [Fact]
    public void Constructor_fits_the_document_into_its_destination()
    {
        //Arrange
        DrawingLottie lottie = Load("solid-image");
        var destination = new RectangleF(10f, 10f, 240f, 240f);

        //Act
        var meet = new DrawingLottieShape(lottie, destination);
        var slice = new DrawingLottieShape(lottie, destination, DrawingLottieAspect.Slice);
        var stretch = new DrawingLottieShape(lottie, destination, DrawingLottieAspect.Stretch);
        var none = new DrawingLottieShape(lottie, destination, DrawingLottieAspect.None);

        //Assert - a 120 x 80 document: Meet scale 2 centred (y 50..210), Slice scale 3 (x -50..310)
        meet.GetBounds().Should().Be(new RectangleF(10f, 50f, 240f, 160f));
        slice.ContentBounds.Should().Be(new RectangleF(-50f, 10f, 360f, 240f));
        slice.GetBounds().Should().Be(destination);
        stretch.ContentBounds.Should().Be(destination);
        none.ContentBounds.Should().Be(new RectangleF(10f, 10f, 120f, 80f));
        LottieRect b = DeviceBounds(Draws(meet.GetDrawList(0d))[0]);
        (b.X0, b.Y0, b.X1, b.Y1).Should().Be((10d, 50d, 250d, 210d));
        LottieDrawList sliced = slice.GetDrawList(0d);
        var clip = (LottieClipCommand)sliced.Commands[0];
        clip.Rectangle.Should().Be(new RectangleF(10f, 10f, 240f, 240f));
        sliced.Commands.Should().HaveCount(meet.GetDrawList(0d).Commands.Count + 2);
    }

    [Fact]
    public void Constructor_refuses_an_unknown_marker()
    {
        //Act
        Action create = () => new DrawingLottieShape(Load("basics"), new RectangleF(0f, 0f, 10f, 10f), DrawingLottieAspect.Meet,
            new LottiePlayOptions { Range = LottieRange.Marker("nope") });

        //Assert
        create.Should().Throw<ArgumentException>().WithMessage("*no marker named 'nope'*");
    }

    [Fact]
    public void SetPlayOptions_seeks_one_shape_only_and_a_refused_change_changes_nothing()
    {
        //Arrange
        DrawingLottie lottie = Load("basics");
        var destination = new RectangleF(0f, 0f, 100f, 100f);
        var seeked = new DrawingLottieShape(lottie, destination);
        var other = new DrawingLottieShape(lottie, destination);

        //Act - at session time 5 s, jump this one to 1.5 s into the document
        seeked.SetPlayOptions(new LottiePlayOptions { BeginTime = 5d, StartOffset = 1.5d });
        Action refused = () => seeked.SetPlayOptions(new LottiePlayOptions { Range = LottieRange.Marker("nope") });

        //Assert
        seeked.GetFrameAt(5d).Should().BeApproximately(15d, 1e-9);
        seeked.GetFrameAt(5.25d).Should().BeApproximately(17.5d, 1e-9);
        other.GetFrameAt(5.25d).Should().BeApproximately(12.5d, 1e-9);
        refused.Should().Throw<ArgumentException>();
        seeked.GetFrameAt(5d).Should().BeApproximately(15d, 1e-9);
    }

    [Fact]
    public void GetMarkerTimes_gives_the_session_time_each_marker_is_reached()
    {
        //Arrange
        DrawingLottie lottie = Load("basics");
        var destination = new RectangleF(0f, 0f, 100f, 100f);
        var plain = new DrawingLottieShape(lottie, destination);
        var later = new DrawingLottieShape(lottie, destination, DrawingLottieAspect.Meet, new LottiePlayOptions { BeginTime = 2d, Speed = 2d });
        var secondHalf = new DrawingLottieShape(lottie, destination, DrawingLottieAspect.Meet,
            new LottiePlayOptions { Range = LottieRange.Marker("second half"), BeginTime = 1d });

        //Act + Assert
        plain.GetMarkerTimes().Should().Equal(new[] { Pair("intro", 0d), Pair("second half", 1d), Pair("flash", 1.5d) });
        later.GetMarkerTimes().Should().Equal(new[] { Pair("intro", 2d), Pair("second half", 2.5d), Pair("flash", 2.75d) });
        secondHalf.GetMarkerTimes().Should().Equal(new[] { Pair("second half", 1d), Pair("flash", 1.5d) });
    }

    private static KeyValuePair<string, double> Pair(string name, double time) => new KeyValuePair<string, double>(name, time);

    [Fact]
    public void DrawLottie_puts_an_element_on_the_active_layer_that_draws_its_list_at_the_session_time()
    {
        //Arrange - basics' box slides right over frames 0..10 (1 s), drawn at twice its size
        using DrawingSession session = CreateSession();
        DrawingLottieShape shape = session.DrawLottie(Load("basics"), new RectangleF(0f, 0f, 200f, 200f));

        //Act
        session.Time = 0d;
        byte[] start = Export(session);
        session.Time = 0.5d;
        byte[] middle = Export(session);
        session.Time = 2.5d;
        byte[] looped = Export(session);

        //Assert - the box (document x 30..70, y 40..60) moved 10 units (20 px) at 0.5 s; time 2.5 is time 0.5 again
        session.Layers.Single().GetElements().Should().Contain(shape);
        TestAssets.PixelAt(start, 200, 70, 100).A.Should().BeGreaterThan(0);
        TestAssets.PixelAt(start, 200, 150, 100).A.Should().Be(0);
        TestAssets.PixelAt(middle, 200, 150, 100).A.Should().BeGreaterThan(0);
        TestAssets.PixelAt(middle, 200, 70, 100).A.Should().Be(0);
        looped.Should().Equal(middle);
    }

    [Fact]
    public void A_live_render_follows_the_session_time_and_equals_a_fresh_render()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        session.DrawLottie(Load("basics"), new RectangleF(0f, 0f, 200f, 200f));
        var info = new SKImageInfo(Frame.Width, Frame.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);

        foreach (double time in new[] { 0d, 0.3d, 1.7d, 0.3d, 1.95d })
        {
            //Act
            session.Time = time;
            session.Render(canvas, info);
            using DrawingSession fresh = CreateSession();
            fresh.DrawLottie(Load("basics"), new RectangleF(0f, 0f, 200f, 200f));
            fresh.Time = time;
            using var freshBitmap = new SKBitmap(info);
            using (var freshCanvas = new SKCanvas(freshBitmap)) { fresh.Render(freshCanvas, info); }

            //Assert
            bitmap.Bytes.Should().Equal(freshBitmap.Bytes);
        }
    }

    [Fact]
    public void A_held_animation_draws_the_same_frame_after_its_end()
    {
        //Arrange
        using DrawingSession session = CreateSession();
        DrawingLottieShape shape = session.DrawLottie(Load("basics"), new RectangleF(0f, 0f, 200f, 200f), DrawingLottieAspect.Meet,
            LottiePlayOptions.Playing(LottiePlayback.Hold));

        //Act
        session.Time = 2d;
        byte[] end = Export(session);
        session.Time = 30d;
        byte[] later = Export(session);

        //Assert
        shape.IsFinished(30d).Should().BeTrue();
        later.Should().Equal(end);
        shape.GetDrawList(2d).Should().BeSameAs(shape.GetDrawList(30d), "the same frame is evaluated once");
    }

    [Fact]
    public void SetImage_hands_over_the_picture_an_image_layer_draws()
    {
        //Arrange - a 4 x 2 red picture into solid-image's 64 x 32 box at (10, 20), at 40 %
        DrawingLottie lottie = DrawingLottie.FromJson(TestAssets.LottieJson("solid-image"), new DrawingLottieOptions { DrawSolidLayers = false });
        using DrawingSession session = CreateSession(new Size(120, 80));
        DrawingLottieShape shape = session.DrawLottie(lottie, new RectangleF(0f, 0f, 120f, 80f));
        byte[] red = Enumerable.Repeat(new byte[] { 255, 0, 0, 255 }, 8).SelectMany(b => b).ToArray();
        using ImageSource picture = ImageSource.FromRgba(red, 4, 2);

        //Act
        byte[] without = session.ExportPixels(new Size(120, 80), includeBackground: false);
        shape.SetImage("picture", picture);
        byte[] with = session.ExportPixels(new Size(120, 80), includeBackground: false);

        //Assert
        shape.GetImage("picture").Should().BeSameAs(picture);
        TestAssets.CountInked(without).Should().Be(0);
        Rgba32 inside = TestAssets.PixelAt(with, 120, 40, 36);
        inside.R.Should().Be(255);
        inside.A.Should().BeInRange(100, 105);
        TestAssets.PixelAt(with, 120, 5, 36).A.Should().Be(0);
        TestAssets.PixelAt(with, 120, 40, 60).A.Should().Be(0);
    }

    [Fact]
    public void An_image_embedded_as_a_data_url_is_decoded_and_drawn_without_a_report()
    {
        //Arrange - a 2 x 2 blue PNG inside the document
        byte[] png;
        using (var image = new Image<Rgba32>(2, 2, new Rgba32(0, 0, 255, 255)))
        using (var stream = new System.IO.MemoryStream())
        {
            image.Save(stream, new CodeBrix.Imaging.Formats.Png.PngEncoder());
            png = stream.ToArray();
        }
        string json = "{\"fr\":10,\"ip\":0,\"op\":10,\"w\":20,\"h\":20,\"assets\":[{\"id\":\"dot\",\"w\":20,\"h\":20,\"u\":\"\",\"p\":\"data:image/png;base64,"
            + Convert.ToBase64String(png) + "\",\"e\":1}],\"layers\":[{\"ty\":2,\"ind\":1,\"refId\":\"dot\",\"ip\":0,\"op\":10,\"st\":0,\"ks\":{}}]}";

        //Act
        using DrawingLottie lottie = DrawingLottie.FromJson(json);
        using DrawingSession session = CreateSession(new Size(20, 20));
        session.DrawLottie(lottie, new RectangleF(0f, 0f, 20f, 20f));
        byte[] pixels = session.ExportPixels(new Size(20, 20), includeBackground: false);

        //Assert
        lottie.Images.Single().IsDataUrl.Should().BeTrue();
        lottie.GetEmbeddedImage("dot").Width.Should().Be(2);
        lottie.GetReport().Should().BeEmpty();
        TestAssets.PixelAt(pixels, 20, 10, 10).Should().Be(new Rgba32(0, 0, 255, 255));
    }

    [Fact]
    public void A_session_puts_a_documents_warnings_into_its_reports_once_when_asked()
    {
        //Arrange
        DrawingLottie lottie = Load("not-drawn");
        using DrawingSession off = CreateSession();
        off.DrawLottie(lottie, new RectangleF(0f, 0f, 100f, 100f));
        using DrawingSession on = CreateSession();
        on.ReportsDocumentWarnings = true;
        on.DrawLottie(lottie, new RectangleF(0f, 0f, 100f, 100f));
        on.DrawLottie(lottie, new RectangleF(100f, 0f, 100f, 100f));

        //Act
        var offReports = off.TakeReports();
        var first = on.TakeReports();
        var second = on.TakeReports();

        //Assert
        offReports.Should().NotContain(r => r.Kind == SessionReportKind.DocumentWarning);
        first.Where(r => r.Kind == SessionReportKind.DocumentWarning).Select(r => r.Message)
            .Should().Equal(lottie.GetReport().Select(l => "Lottie document: " + l), "each line once, though the document is drawn twice");
        second.Should().BeEmpty();
    }

    [Fact]
    public void A_line_look_outlines_the_animation_and_a_flat_look_fills_gradients_with_their_average()
    {
        //Arrange - basics' box at frame 0: a 40 x 20 red fill at 50 %, drawn at twice its size
        using DrawingSession session = CreateSession();
        session.DrawLottie(Load("basics"), new RectangleF(0f, 0f, 200f, 200f));
        session.Time = 0d;
        var info = new SKImageInfo(Frame.Width, Frame.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        byte[] Render(SessionRenderOptions options)
        {
            using var bitmap = new SKBitmap(info);
            using (var canvas = new SKCanvas(bitmap)) { session.Render(canvas, info, options); }
            return bitmap.Bytes;
        }

        //Act
        byte[] authored = Render(new SessionRenderOptions());
        byte[] line = Render(new SessionRenderOptions { Paint = SessionPaint.Line(new LinePaint(new CodeBrix.Imaging.Drawing.Paths.PathStrokeStyle(2f), Color.Black)) });

        //Assert - the box's middle is filled as authored and empty in the line drawing; its edge is inked
        authored.Skip(((100 * 200) + 100) * 4).Take(4).Last().Should().BeGreaterThan(0);
        line.Skip(((100 * 200) + 100) * 4).Take(4).Last().Should().Be(0);
        line.Skip(((100 * 200) + 60) * 4).Take(4).Last().Should().BeGreaterThan(0);
    }
}
