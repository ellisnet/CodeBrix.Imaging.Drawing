using System;
using System.Linq;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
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
/// Covers a session element that plays its document's OWN animation: on by default at the
/// session's time (switched off: the static picture, as earlier versions drew it), the animated values drawn as the compiler resolves a static document
/// (inherited fills and visibility), the clock controls, part overrides on top, seeking, the
/// incremental recompile against a full one, and the session's document reports.
/// </summary>
public class DrawingSvgDocumentAnimationTests
{
    private static readonly Size Frame = new Size(200, 200);

    private static DrawingSession CreateSession(Size? size = null)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size ?? Frame, LayerOpacity = 255 });
        session.AddLayer("Svg", Color.White);
        return session;
    }

    //The colour at a point given in calibrated units, over transparency
    private static Rgba32 At(DrawingSession session, int x, int y, Size? size = null)
    {
        Size s = size ?? Frame;
        byte[] pixels = session.ExportPixels(s, includeBackground: false);
        int i = ((y * s.Width) + x) * 4;
        return new Rgba32(pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]);
    }

    private static byte[] Export(DrawingSession session) => session.ExportPixels(Frame, includeBackground: false);

    [Fact]
    public void A_shape_plays_its_documents_animation_by_default_and_draws_the_static_state_when_switched_off()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession session = CreateSession();
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        using DrawingSession offSession = CreateSession();
        DrawingSvgShape off = offSession.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        off.PlayDocumentAnimations = false;

        //Act
        session.Time = 0;
        byte[] atStart = Export(session);
        session.Time = 1.5;
        byte[] playing = Export(session);
        offSession.Time = 0;
        byte[] still = Export(offSession);
        offSession.Time = 1.5;
        off.Time = 1.5;
        byte[] stillLater = Export(offSession);

        //Assert - switched off, the earlier default: the static picture at every time
        shape.PlayDocumentAnimations.Should().BeTrue();
        off.PlayDocumentAnimations.Should().BeFalse();
        stillLater.Should().Equal(still);
        playing.SequenceEqual(atStart).Should().BeFalse();
        playing.SequenceEqual(still).Should().BeFalse();
        svg.HasAnimations.Should().BeTrue();
    }

    //The shape drawn on a canvas of its own, outside any session
    private static byte[] DrawAlone(DrawingSvgShape shape)
    {
        var info = new DrawingImageInfo(Frame.Width, Frame.Height, DrawingColorType.Rgba8888, DrawingAlphaType.Premul);
        using var bitmap = new DrawingBitmap(info);
        using (var canvas = new DrawingCanvas(bitmap)) { shape.Draw(canvas, DrawingColors.Black); }
        return bitmap.Bytes;
    }

    [Fact]
    public void A_shape_drawn_outside_a_session_draws_the_document_as_loaded_until_asked_to_play()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        var shape = new DrawingSvgShape(svg, new RectangleF(0, 0, 200, 200));
        var stillShape = new DrawingSvgShape(svg, new RectangleF(0, 0, 200, 200)) { PlayDocumentAnimations = false };

        //Act
        byte[] alone = DrawAlone(shape);
        byte[] still = DrawAlone(stillShape);
        shape.Time = 1.5;
        byte[] timed = DrawAlone(shape);

        //Assert - no clock outside a session: the static picture, as earlier versions drew it,
        //  until a time is given
        shape.PlayDocumentAnimations.Should().BeTrue();
        alone.Should().Equal(still);
        timed.SequenceEqual(still).Should().BeFalse();
    }

    [Fact]
    public void A_shape_follows_the_session_time_live_and_in_exports_without_a_binding()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession followed = CreateSession();
        followed.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        using DrawingSession bound = CreateSession();
        bound.DrawSvg(svg, new RectangleF(0, 0, 200, 200)).BindDocumentAnimations(bound.Animations);
        var info = new DrawingImageInfo(Frame.Width, Frame.Height, DrawingColorType.Rgba8888, DrawingAlphaType.Premul);
        using var liveBitmap = new DrawingBitmap(info);
        using var liveCanvas = new DrawingCanvas(liveBitmap);
        using var boundBitmap = new DrawingBitmap(info);
        using var boundCanvas = new DrawingCanvas(boundBitmap);

        foreach (double time in new[] { 0.0, 1.0, 2.5, 1.25 })
        {
            //Act
            followed.Time = time;
            bound.Time = time;
            followed.Render(liveCanvas, info);
            bound.Render(boundCanvas, info);

            //Assert - the same frames as the explicit binding, the live cache redrawn as it changes
            Export(followed).Should().Equal(Export(bound));
            liveBitmap.Bytes.Should().Equal(boundBitmap.Bytes);
        }
    }

    [Fact]
    public void Time_set_on_the_shape_takes_the_clock_from_the_session()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession session = CreateSession();
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        using DrawingSession reference = CreateSession();
        reference.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        reference.Time = 1.0;
        byte[] atOne = Export(reference);

        //Act
        shape.Time = 1.0;
        session.Time = 3.0;
        byte[] held = Export(session);

        //Assert
        held.Should().Equal(atOne);
    }

    [Fact]
    public void BindDocumentAnimations_plays_the_document_at_the_sessions_time()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession session = CreateSession();
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        shape.BindDocumentAnimations(session.Animations);

        //Act: the slider (document x 0..10, y 80..90, translate(5 0)) slides 40 units over 4 s,
        //  drawn at twice the size
        session.Time = 0;
        Rgba32 startLeft = At(session, 12, 170);
        session.Time = 2;
        Rgba32 halfLeft = At(session, 12, 170);
        Rgba32 halfRight = At(session, 52, 170);

        //Assert
        shape.PlayDocumentAnimations.Should().BeTrue();
        shape.Time.Should().Be(2.0);
        startLeft.Should().Be(new Rgba32(0, 0, 255, 255));
        halfLeft.A.Should().Be(0);
        halfRight.Should().Be(new Rgba32(0, 0, 255, 255));
    }

    [Fact]
    public void An_animated_colour_on_a_group_reaches_only_elements_that_do_not_set_their_own()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""40"" height=""10""><g id=""g"" fill=""#00ff00""><rect width=""5"" height=""5"" fill=""#000""/><rect x=""10"" width=""5"" height=""5""/><g style=""fill:#ff0000""><rect x=""20"" width=""5"" height=""5""/></g><g class=""own""><rect x=""30"" width=""5"" height=""5""/></g><animate attributeName=""fill"" from=""#000000"" to=""#0000ff"" dur=""1s"" fill=""freeze""/></g><style>.own { fill: #ffff00 }</style></svg>");
        var size = new Size(40, 10);
        using DrawingSession session = CreateSession(size);
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 40, 10));
        shape.PlayDocumentAnimations = true;

        //Act
        shape.Time = 2.0;

        //Assert: own fill attribute, inherited (animated), own style, own CSS rule
        At(session, 2, 2, size).Should().Be(new Rgba32(0, 0, 0, 255));
        At(session, 12, 2, size).Should().Be(new Rgba32(0, 0, 255, 255));
        At(session, 22, 2, size).Should().Be(new Rgba32(255, 0, 0, 255));
        At(session, 32, 2, size).Should().Be(new Rgba32(255, 255, 0, 255));
    }

    [Fact]
    public void An_animated_visibility_on_a_group_spares_children_that_set_their_own()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""20"" height=""10""><g id=""g""><rect width=""5"" height=""5""/><rect x=""10"" width=""5"" height=""5"" visibility=""visible""/><set attributeName=""visibility"" to=""hidden"" begin=""1s""/></g></svg>");
        var size = new Size(20, 10);
        using DrawingSession session = CreateSession(size);
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 20, 10));
        shape.PlayDocumentAnimations = true;

        //Act
        shape.Time = 0.5;
        Rgba32 before = At(session, 2, 2, size);
        shape.Time = 2.0;
        Rgba32 hidden = At(session, 2, 2, size);
        Rgba32 kept = At(session, 12, 2, size);

        //Assert
        before.A.Should().Be(255);
        hidden.A.Should().Be(0);
        kept.A.Should().Be(255, "the child that sets visibility=visible stays");
    }

    [Fact]
    public void An_animation_of_an_element_inside_used_content_plays_on_every_instance()
    {
        //Arrange (the reference crate cannot reach such ids; this library can)
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(
@"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""20"" height=""10""><defs><g id=""wheel""><rect id=""spoke"" width=""5"" height=""5"" fill=""#ff0000""/></g></defs><use id=""w1"" xlink:href=""#wheel""/><use id=""w2"" xlink:href=""#wheel"" x=""10""/><animate href=""#spoke"" attributeName=""fill"" to=""#0000ff"" dur=""1s"" fill=""freeze""/></svg>");
        var size = new Size(20, 10);
        using DrawingSession session = CreateSession(size);
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 20, 10));
        shape.PlayDocumentAnimations = true;

        //Act
        shape.Time = 5;

        //Assert
        At(session, 2, 2, size).Should().Be(new Rgba32(0, 0, 255, 255));
        At(session, 12, 2, size).Should().Be(new Rgba32(0, 0, 255, 255));
        svg.Warnings.Should().NotContain(w => w.Kind == DrawingSvgWarningKind.AnimationIgnored);
    }

    [Fact]
    public void Incremental_frames_draw_exactly_what_a_full_recompile_draws()
    {
        foreach (string markup in new[] { DrawingSvgAnimationTests.SmilBasics, DrawingSvgAnimationTests.CssKeyframes, DrawingSvgAnimationTests.SmilMore, DrawingSvgAnimationTests.SmilMotion })
        {
            //Arrange
            using DrawingSvg incremental = DrawingSvgAnimationTests.Load(markup);
            using DrawingSvg full = DrawingSvgAnimationTests.Load(markup);
            full.AnimationIncremental = false;
            using DrawingSession a = CreateSession();
            using DrawingSession b = CreateSession();
            DrawingSvgShape sa = a.DrawSvg(incremental, new RectangleF(0, 0, 200, 200));
            DrawingSvgShape sb = b.DrawSvg(full, new RectangleF(0, 0, 200, 200));
            sa.PlayDocumentAnimations = true;
            sb.PlayDocumentAnimations = true;

            foreach (double t in new[] { 0.0, 0.3, 0.9, 1.7, 2.5, 3.1, 4.6, 8.2, 9.5 })
            {
                //Act
                sa.Time = t;
                sb.Time = t;

                //Assert
                Export(a).Should().Equal(Export(b));
            }
        }
    }

    [Fact]
    public void A_frame_is_a_function_of_time_whatever_was_drawn_before()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.CssKeyframes);
        using DrawingSvg fresh = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.CssKeyframes);
        using DrawingSession a = CreateSession();
        using DrawingSession b = CreateSession();
        DrawingSvgShape seeking = a.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        DrawingSvgShape direct = b.DrawSvg(fresh, new RectangleF(0, 0, 200, 200));
        seeking.PlayDocumentAnimations = true;
        direct.PlayDocumentAnimations = true;

        //Act
        seeking.Time = 3.7;
        Export(a);
        seeking.Time = 0.6;
        Export(a);
        seeking.Time = 1.25;
        direct.Time = 1.25;

        //Assert
        Export(a).Should().Equal(Export(b));
    }

    [Fact]
    public void GetDocumentTime_applies_the_offset_speed_loop_and_hold()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilMotion);
        var shape = new DrawingSvgShape(svg, new RectangleF(0, 0, 200, 100));

        //Act
        double plain = shape.GetDocumentTime(3);
        shape.DocumentTimeOffset = 1;
        shape.DocumentTimeScale = 2;
        double offsetScaled = shape.GetDocumentTime(3);
        shape.LoopDocumentAnimations = true;
        double looped = shape.GetDocumentTime(3.5);
        shape.DocumentTimeHold = 0.25;
        double held = shape.GetDocumentTime(100);

        //Assert
        plain.Should().Be(3.0);
        offsetScaled.Should().Be(4.0);
        looped.Should().Be(1.0, "(3.5 - 1) x 2 = 5 wraps over the 4 s duration");
        held.Should().Be(0.25);
    }

    [Fact]
    public void A_held_document_draws_the_frame_of_its_hold_time()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSvg other = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession a = CreateSession();
        using DrawingSession b = CreateSession();
        DrawingSvgShape held = a.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        DrawingSvgShape timed = b.DrawSvg(other, new RectangleF(0, 0, 200, 200));
        held.PlayDocumentAnimations = true;
        timed.PlayDocumentAnimations = true;

        //Act
        held.DocumentTimeHold = 1.5;
        held.Time = 9;
        timed.Time = 1.5;

        //Assert
        Export(a).Should().Equal(Export(b));
    }

    [Fact]
    public void A_part_override_applies_on_top_of_the_documents_own_animation()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession session = CreateSession();
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        shape.PlayDocumentAnimations = true;
        shape.Time = 2;

        //Act: the slider is at document x 25..35 at 2 s; the part moves it up 30 units
        shape.GetPart("slider").Translation = new PointF(0, -30);
        RectangleF bounds = shape.GetPartBounds("slider").Value;

        //Assert
        At(session, 60, 110).Should().Be(new Rgba32(0, 0, 255, 255));
        At(session, 60, 170).A.Should().Be(0);
        bounds.X.Should().BeApproximately(50f, 0.01f);
        bounds.Y.Should().BeApproximately(100f, 0.01f);
    }

    [Fact]
    public void A_time_where_nothing_is_animated_draws_the_static_picture()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100""><rect id=""r"" width=""50"" height=""50"" fill=""#ff0000""><animate attributeName=""fill"" to=""#0000ff"" begin=""1s"" dur=""1s""/></rect></svg>");
        using DrawingSession a = CreateSession();
        using DrawingSession b = CreateSession();
        DrawingSvgShape playing = a.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        b.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        playing.PlayDocumentAnimations = true;

        //Act
        playing.Time = 0.5;
        byte[] before = Export(a);
        playing.Time = 1.5;
        byte[] during = Export(a);
        playing.Time = 3;
        byte[] after = Export(a);

        //Assert
        before.Should().Equal(Export(b));
        after.Should().Equal(Export(b));
        during.SequenceEqual(before).Should().BeFalse();
    }

    [Fact]
    public void ReportsDocumentWarnings_puts_a_documents_warnings_into_the_sessions_reports()
    {
        //Arrange
        using DrawingSvg svg = DrawingSvgAnimationTests.Load(DrawingSvgAnimationTests.SmilBasics);
        using DrawingSession quiet = CreateSession();
        using DrawingSession reporting = CreateSession();
        quiet.DrawSvg(svg, new RectangleF(0, 0, 200, 200));
        reporting.DrawSvg(svg, new RectangleF(0, 0, 200, 200));

        //Act
        reporting.ReportsDocumentWarnings = true;
        var first = reporting.TakeReports();
        var second = reporting.TakeReports();

        //Assert
        quiet.TakeReports().Count.Should().Be(0);
        first.Count.Should().Be(svg.Warnings.Count);
        first.Should().OnlyContain(r => r.Kind == SessionReportKind.DocumentWarning && r.Message.StartsWith("SVG document: AnimationIgnored: ", StringComparison.Ordinal));
        second.Count.Should().Be(0, "each report is made once");
    }
}
