using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;
using CodeBrix.Imaging.Drawing.Tests.Strokes;
using SilverAssertions;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Shapes;

/// <summary>
/// BrushStrokesShape in a session: what the stroke rasteriser computes is what is drawn, painting
/// on with the time (live renders after seeks equal fresh ones), opacity over the whole set, the
/// looks, masks reading the painted strokes, anchors following an element, and the checks.
/// </summary>
public class BrushStrokesShapeTests
{
    private static readonly Size Frame = new Size(96, 64);
    private static readonly SKImageInfo LiveInfo = new SKImageInfo(96, 64, SKColorType.Rgba8888, SKAlphaType.Premul);

    private static BrushStrokeSet Painting()
    {
        var records = new List<BrushStrokeRecord>();
        for (int i = 0; i < 12; i++)
        {
            records.Add(new BrushStrokeRecord(new PointF(10f + (i * 7f), 20f + ((i % 4) * 9f)), 26f, 8f, (i * 31f) - 40f,
                Color.FromRgba((byte)(40 + (i * 17)), (byte)(200 - (i * 11)), (byte)(90 + (i * 9)), 230))
            {
                Bend = ((i % 3) - 1) * 0.15f,
                Tip = (ushort)(i % 3),
                Seed = (uint)i,
                StartTime = i * 0.25f,
                EndTime = (i * 0.25f) + 0.5f,
            });
        }
        return new BrushStrokeSet(records);
    }

    private static (DrawingSession Session, BrushStrokesShape Shape) CreateSession(BrushStrokesOptions options = null)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Paint", Color.Black);
        var shape = new BrushStrokesShape(Painting(), options) { Tips = StrokeRasterizerTests.TestTips() };
        session.DrawBrushStrokes(shape);
        return (session, shape);
    }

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

    private static float Coverage(byte[] rgba)
    {
        float total = 0f;
        for (int i = 3; i < rgba.Length; i += 4) { total += rgba[i]; }
        return total;
    }

    [Fact]
    public void The_drawn_set_is_the_rasterisers_plane_image()
    {
        //Arrange
        (DrawingSession session, BrushStrokesShape shape) = CreateSession(new BrushStrokesOptions { HeadSoftness = 0.2f });
        session.Time = 1.6;

        //Act
        byte[] exported = session.ExportPlaneImage(Frame, includeBackground: false).ToRgba();
        byte[] computed = shape.RenderToPlaneImage(Frame, Matrix3x2.Identity, 1.6).ToRgba();

        //Assert
        int largest = 0;
        for (int i = 0; i < exported.Length; i += 4)
        {
            //Colour only counts where there is coverage to carry it
            int a = Math.Abs(exported[i + 3] - computed[i + 3]);
            largest = Math.Max(largest, a);
            if (computed[i + 3] > 32)
            {
                for (int c = 0; c < 3; c++) { largest = Math.Max(largest, Math.Abs(exported[i + c] - computed[i + c]) / 4); }
            }
        }
        largest.Should().BeLessThanOrEqualTo(1);
        Coverage(computed).Should().BeGreaterThan(64f * 255f);
    }

    [Fact]
    public void The_set_paints_itself_on_with_the_time_and_a_live_render_after_seeks_equals_a_fresh_one()
    {
        //Arrange
        (DrawingSession session, _) = CreateSession();
        var sizes = new List<float>();

        //Act
        foreach (double t in new[] { -1.0, 0.3, 1.2, 2.0, 9.0 })
        {
            session.Time = t;
            sizes.Add(Coverage(Live(session)));
        }
        session.Time = 0.8;
        byte[] afterSeeks = Live(session);
        (DrawingSession fresh, _) = CreateSession();
        fresh.Time = 0.8;

        //Assert
        sizes[0].Should().Be(0f);
        sizes.Should().BeInAscendingOrder();
        sizes[4].Should().BeGreaterThan(sizes[3]);
        afterSeeks.Should().Equal(Live(fresh));
    }

    [Fact]
    public void Below_full_opacity_the_set_is_drawn_whole_then_faded()
    {
        //Arrange
        var records = new[]
        {
            new BrushStrokeRecord(new PointF(40f, 32f), 50f, 20f, 0f, Color.FromRgb(255, 0, 0)),
            new BrushStrokeRecord(new PointF(40f, 32f), 50f, 20f, 90f, Color.FromRgb(0, 0, 255)),
        };
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Paint", Color.Black);
        var shape = new BrushStrokesShape(new BrushStrokeSet(records)) { Opacity = 0.5f };
        session.DrawBrushStrokes(shape);

        //Act
        byte[] rgba = session.ExportPlaneImage(Frame, includeBackground: false).ToRgba();
        int o = ((32 * Frame.Width) + 40) * 4;

        //Assert: the overlap shows only the later stroke's blue, at half alpha
        rgba[o].Should().BeLessThanOrEqualTo((byte)1);
        rgba[o + 2].Should().BeGreaterThanOrEqualTo((byte)254);
        ((int)rgba[o + 3]).Should().BeInRange(127, 128);
    }

    [Fact]
    public void A_line_look_leaves_the_set_out_and_a_flat_look_draws_it_without_its_tips()
    {
        //Arrange
        (DrawingSession session, _) = CreateSession();
        session.Time = 9.0;
        var noTips = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        noTips.AddLayer("Paint", Color.Black);
        noTips.DrawBrushStrokes(new BrushStrokesShape(Painting()));
        noTips.Time = 9.0;
        var line = new SessionRenderOptions { Paint = SessionPaint.Line(new LinePaint(new PathStrokeStyle(1f), Color.Black)) };

        //Act
        byte[] lineLook = Live(session, line);
        byte[] flat = Live(session, new SessionRenderOptions { Paint = SessionPaint.Flat });
        byte[] authored = Live(session);

        //Assert
        Coverage(lineLook).Should().Be(0f);
        flat.Should().Equal(Live(noTips));
        flat.Should().NotEqual(authored);
    }

    [Fact]
    public void A_hard_edged_mask_reads_the_strokes_painted_at_the_time()
    {
        //Arrange
        var records = new[]
        {
            new BrushStrokeRecord(new PointF(20f, 32f), 30f, 10f, 0f, Color.White) { StartTime = 0f, EndTime = 1f },
            new BrushStrokeRecord(new PointF(70f, 32f), 30f, 10f, 0f, Color.White) { StartTime = 5f, EndTime = 6f },
        };
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Paint", Color.Black);
        var shape = new BrushStrokesShape(new BrushStrokeSet(records));
        session.DrawBrushStrokes(shape);

        //Act
        session.Time = 2.0;
        DrawingPlane early = session.ExportMask(Frame, MaskMeaning.HardEdged);
        session.Time = 7.0;
        DrawingPlane late = session.ExportMask(Frame, MaskMeaning.HardEdged);

        //Assert
        early[20, 32].Should().Be(1f);
        early[70, 32].Should().Be(0f);
        late[70, 32].Should().Be(1f);
        shape.GetCoverageAreasAt(2.0, 0.25f).Count.Should().Be(1);
        shape.GetCoverageAreas(0.25f).Count.Should().Be(2);
    }

    [Fact]
    public void Strokes_anchored_to_an_element_move_with_it()
    {
        //Arrange
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        session.AddLayer("Paint", Color.Black);
        DrawingShape mover = session.DrawCircle(0f, 0f, 1f);
        mover.Opacity = 0f;
        session.Animations.Bind(mover, AnimatedProperty.Position, new PointTrack { { 0.0, new PointF(0f, 0f) }, { 1.0, new PointF(40f, 0f) } });
        var shape = new BrushStrokesShape(new BrushStrokeSet(new[] { new BrushStrokeRecord(new PointF(20f, 32f), 20f, 10f, 0f, Color.White) }))
        {
            Anchors = new[] { StrokeAnchor.FollowElement(mover) },
        };
        session.DrawBrushStrokes(shape);

        //Act
        session.Time = 0.0;
        byte[] start = Live(session);
        session.Time = 1.0;
        byte[] end = Live(session);

        //Assert
        start[(((32 * Frame.Width) + 20) * 4) + 3].Should().Be((byte)255);
        end[(((32 * Frame.Width) + 20) * 4) + 3].Should().Be((byte)0);
        end[(((32 * Frame.Width) + 60) * 4) + 3].Should().Be((byte)255);
    }

    [Fact]
    public void GetBounds_follows_the_fixed_anchors_and_the_checks_say_what_is_wrong()
    {
        //Arrange
        var set = new BrushStrokeSet(new[] { new BrushStrokeRecord(new PointF(20f, 30f), 20f, 6f, 0f, Color.White) });
        var shape = new BrushStrokesShape(set) { Anchors = new[] { StrokeAnchor.Fixed(DrawingTransform.Translate(100f, 0f)) } };
        var tooMany = new StrokeAnchor[BrushStrokesShape.MaxAnchors + 1];
        Array.Fill(tooMany, StrokeAnchor.Fixed(DrawingTransform.Identity));
        (DrawingSession session, _) = CreateSession();

        //Assert
        shape.GetBounds().Should().Be(new RectangleF(110f, 27f, 20f, 6f));
        new BrushStrokesShape(set).GetBounds().Should().Be(new RectangleF(10f, 27f, 20f, 6f));
        ((Action)(() => shape.Anchors = tooMany)).Should().Throw<ArgumentException>().WithMessage("*at most 256 anchors*");
        ((Action)(() => new BrushStrokesShape(set, new BrushStrokesOptions { HeadSoftness = 2f }))).Should().Throw<ArgumentException>().WithMessage("*head softness*");
        ((Action)(() => new BrushStrokesShape(set, new BrushStrokesOptions { TimeOffset = double.NaN }))).Should().Throw<ArgumentException>();
        ((Action)(() => new BrushStrokesShape(set, new BrushStrokesOptions { Flow = new StrokeFlow { Frequency = -1f } }))).Should().Throw<ArgumentException>();
        ((Action)(() => session.DrawBrushStrokes(null))).Should().Throw<ArgumentNullException>();
        ((Action)(() => new BrushStrokesShape(null))).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void A_time_offset_replays_the_set_later_and_a_still_painting_keeps_its_render_stamp()
    {
        //Arrange
        (_, BrushStrokesShape shape) = CreateSession(new BrushStrokesOptions { TimeOffset = 10.0 });

        //Act
        byte[] late = shape.RenderToPlaneImage(Frame, Matrix3x2.Identity, 11.2).ToRgba();
        byte[] early = new BrushStrokesShape(Painting()) { Tips = StrokeRasterizerTests.TestTips() }.RenderToPlaneImage(Frame, Matrix3x2.Identity, 1.2).ToRgba();

        //Assert
        late.Should().Equal(early);
        shape.GetRenderStamp(20.0).Should().Be(shape.GetRenderStamp(30.0));
        shape.GetRenderStamp(11.0).Should().NotBe(shape.GetRenderStamp(11.1));
    }
}
