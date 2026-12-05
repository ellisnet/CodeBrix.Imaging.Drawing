using System;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;
using CodeBrix.Imaging.Drawing.Lottie;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;
using SilverAssertions;
using Xunit;
using static CodeBrix.Imaging.Drawing.Tests.Lottie.LottieTestSupport;

namespace CodeBrix.Imaging.Drawing.Tests.Lottie;

/// <summary>
/// Covers reading a Lottie document (size, timing, markers, images, errors, the tolerant reading and
/// its report) and its draw list at known frames - values computed by hand from the JSON. Ports of
/// the reference crate's host tests on the same documents (tests/LottieAssets).
/// </summary>
public class DrawingLottieTests
{
    [Fact]
    public void FromJson_reads_size_frame_rate_points_and_duration()
    {
        //Arrange + Act
        DrawingLottie lottie = Load("basics");

        //Assert
        (lottie.Width, lottie.Height, lottie.FrameRate).Should().Be((100d, 100d, 10d));
        (lottie.InPoint, lottie.OutPoint, lottie.FrameCount).Should().Be((0d, 20d, 20d));
        lottie.Duration.Should().BeApproximately(2d, 1e-12);
        lottie.GetReport().Should().BeEmpty();
    }

    [Fact]
    public void FromJson_reads_markers()
    {
        //Arrange
        DrawingLottie lottie = Load("basics");

        //Act
        var markers = lottie.Markers;

        //Assert
        markers.Should().HaveCount(3);
        markers[1].Should().Be(new LottieMarker("second half", 10d, 10d));
        LottieMarker flash = lottie.GetMarker("flash");
        (flash.Frame, flash.Duration, flash.EndFrame).Should().Be((15d, 0d, 15d));
        lottie.GetMarker("missing").Should().BeNull();
    }

    [Fact]
    public void FromJson_reads_a_file_the_reference_reader_refuses_and_reports_what_is_not_drawn()
    {
        //Arrange + Act
        DrawingLottie lottie = Load("not-drawn");

        //Assert
        foreach (DrawingLottieWarningKind kind in new[]
        {
            DrawingLottieWarningKind.TextLayerNotDrawn, DrawingLottieWarningKind.LayerTypeNotDrawn, DrawingLottieWarningKind.BlendModeIgnored,
            DrawingLottieWarningKind.ShapeModifierIgnored, DrawingLottieWarningKind.UnknownShapeRemoved, DrawingLottieWarningKind.EffectIgnored,
            DrawingLottieWarningKind.MotionBlurIgnored, DrawingLottieWarningKind.AutoOrientIgnored, DrawingLottieWarningKind.MotionPathApproximated,
            DrawingLottieWarningKind.ExpressionIgnored, DrawingLottieWarningKind.GradientHighlightIgnored, DrawingLottieWarningKind.TrimIndividuallyApproximated,
            DrawingLottieWarningKind.LayerStyleIgnored, DrawingLottieWarningKind.EasingApproximated, DrawingLottieWarningKind.ThreeDimensionalIgnored,
            DrawingLottieWarningKind.TimeRemapIgnored,
        })
        {
            Has(lottie, kind).Should().BeTrue($"{kind} should be reported");
        }
        foreach (DrawingLottieWarningKind kind in new[]
        {
            DrawingLottieWarningKind.LumaMatteApproximated, DrawingLottieWarningKind.MaskApproximated,
            DrawingLottieWarningKind.ImageNeedsPixels, DrawingLottieWarningKind.RepeaterCopiesLimited,
        })
        {
            Has(lottie, kind).Should().BeFalse($"{kind} is not used by the document");
        }
        lottie.GetReport().Should().Contain(l => l.StartsWith("TextLayerNotDrawn: layer 'title' is a text layer", StringComparison.Ordinal));
        lottie.GetReport().Should().Contain(l => l.Contains("'camera'") && l.Contains("type 13"));
        lottie.GetReport().Should().Contain(l => l.Contains("'sound'") && l.Contains("removed"));
        lottie.GetReport().Should().Contain(l => l.Contains("'inner multiply' of precomposition 'inner'"));
    }

    [Fact]
    public void FromJson_draws_dashes_the_even_odd_rule_a_gradients_opacity_and_a_split_group_position_without_reporting_them()
    {
        //Arrange - the reference renderer reports these four as not drawn as written; here they are drawn
        DrawingLottie lottie = Load("not-drawn");

        //Act
        LottieDrawList list = List(lottie, 0d);
        var draws = Draws(list);

        //Assert
        lottie.GetReport().Should().NotContain(l => l.StartsWith("StrokeDashesIgnored", StringComparison.Ordinal)
            || l.StartsWith("EvenOddFillApproximated", StringComparison.Ordinal)
            || l.StartsWith("GradientOpacityIgnored", StringComparison.Ordinal)
            || l.StartsWith("SplitPositionApproximated", StringComparison.Ordinal));
        draws.OfType<LottieStrokeCommand>().Should().Contain(s => s.Stroke.DashPattern != null && s.Stroke.DashPattern.SequenceEqual(new[] { 4f, 2f }));
        draws.OfType<LottieFillCommand>().Should().Contain(f => f.FillRule == CodeBrix.Imaging.Drawing.Paths.PathFillRule.EvenOdd);
        LottieRadialGradient radial = draws.OfType<LottieFillCommand>().Select(f => f.Paint).OfType<LottieRadialGradient>().Single();
        radial.Stops.Select(s => s.Color.ToRgba32().A).Should().Equal(new byte[] { 128, 128 });
    }

    [Fact]
    public void FromJson_reports_luma_mattes_and_mask_modes()
    {
        //Arrange + Act
        DrawingLottie lottie = Load("masks-mattes");
        var report = lottie.GetReport();

        //Assert
        Has(lottie, DrawingLottieWarningKind.LumaMatteApproximated).Should().BeTrue();
        string mask = report.Single(l => l.StartsWith("MaskApproximated", StringComparison.Ordinal));
        mask.Should().Contain("'subtracted'").And.Contain("mode subtract").And.Contain("inverted").And.Contain("opacity").And.Contain("expansion");
        report.Should().HaveCount(2, "the add mask and the none mask are drawn as written");
    }

    [Fact]
    public void Images_lists_each_asset_with_its_location_and_size()
    {
        //Arrange + Act
        DrawingLottie lottie = Load("solid-image");

        //Assert
        lottie.Images.Should().Equal(new[] { new LottieImageAsset("picture", new SizeF(64f, 32f), "images/picture.png", false) });
        Has(lottie, DrawingLottieWarningKind.ImageNeedsPixels).Should().BeTrue();
    }

    [Fact]
    public void Load_reads_bytes_with_a_byte_order_mark()
    {
        //Arrange
        byte[] json = Encoding.UTF8.GetBytes(TestAssets.LottieJson("basics"));
        byte[] bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(json).ToArray();

        //Act
        DrawingLottie lottie = DrawingLottie.Load(bytes);

        //Assert
        lottie.FrameCount.Should().Be(20d);
    }

    [Fact]
    public void Load_refuses_a_dotlottie_archive_and_says_what_to_do()
    {
        //Arrange
        byte[] zip = Encoding.ASCII.GetBytes("PK\u0003\u0004\u0014\u0000\u0000\u0000manifest.json");

        //Act
        Action load = () => DrawingLottie.Load(zip);

        //Assert
        load.Should().Throw<FormatException>().WithMessage("*dotLottie*unpack it*");
    }

    [Theory]
    [InlineData("{ not json", "not valid JSON")]
    [InlineData("[1, 2]", "not an object")]
    [InlineData("{\"ip\":0,\"op\":10,\"w\":10,\"h\":10,\"layers\":[]}", "no number \"fr\"")]
    [InlineData("{\"fr\":0,\"ip\":0,\"op\":10,\"w\":10,\"h\":10,\"layers\":[]}", "must be greater than 0")]
    [InlineData("{\"fr\":30,\"ip\":10,\"op\":10,\"w\":10,\"h\":10,\"layers\":[]}", "is not after its in point")]
    [InlineData("{\"fr\":30,\"ip\":0,\"op\":10,\"w\":10.5,\"h\":10,\"layers\":[]}", "whole numbers")]
    [InlineData("{\"fr\":30,\"ip\":0,\"op\":10,\"w\":10,\"h\":10}", "no \"layers\" array")]
    [InlineData("{\"fr\":30,\"ip\":0,\"op\":10,\"w\":10,\"h\":10,\"layers\":[{\"ty\":4,\"ks\":{},\"shapes\":[]}]}", "could not be read")]
    public void FromJson_errors_say_what_is_wrong(string json, string expected)
    {
        //Act
        Action read = () => DrawingLottie.FromJson(json);

        //Assert
        read.Should().Throw<FormatException>().Which.Message.Should().Contain(expected);
    }

    [Fact]
    public void FromJson_limits_repeaters_by_the_load_options()
    {
        //Arrange
        string json = TestAssets.LottieJson("repeater").Replace("\"c\":{\"a\":0,\"k\":3}", "\"c\":{\"a\":0,\"k\":5000}");

        //Act
        DrawingLottie lottie = DrawingLottie.FromJson(json, new DrawingLottieOptions { MaxRepeaterCopies = 100 });
        LottieDrawList list = List(lottie, 0d);

        //Assert
        Has(lottie, DrawingLottieWarningKind.RepeaterCopiesLimited).Should().BeTrue();
        list.DrawCount.Should().Be(100);
    }

    [Fact]
    public void ResolveRange_clamps_frames_and_finds_markers()
    {
        //Arrange
        DrawingLottie lottie = Load("basics");

        //Act
        var whole = lottie.ResolveRange(LottieRange.Whole);
        var frames = lottie.ResolveRange(LottieRange.Frames(-5d, 12d));
        var span = lottie.ResolveRange(LottieRange.Marker("second half"));
        var point = lottie.ResolveRange(LottieRange.Marker("flash"));
        Action unknown = () => lottie.ResolveRange(LottieRange.Marker("outro"));
        Action empty = () => lottie.ResolveRange(LottieRange.Frames(8d, 8d));

        //Assert
        whole.Should().Be((0d, 20d));
        frames.Should().Be((0d, 12d));
        span.Should().Be((10d, 20d));
        point.Should().Be((15d, 20d));
        unknown.Should().Throw<ArgumentException>().Which.Message.Should().Contain("no marker named 'outro'").And.Contain("intro, second half, flash");
        empty.Should().Throw<ArgumentException>().Which.Message.Should().Contain("holds no frames");
    }

    [Fact]
    public void FromJson_reads_documents_the_reference_reader_refuses_or_panics_on()
    {
        //Arrange - whole numbers written as floats, a shape group rotation split into x / y / z, a first
        //  keyframe with an empty value, and a layer transform without a rotation
        const string json = @"{""fr"":30.0,""ip"":0.0,""op"":30.0,""w"":100.0,""h"":50.0,""layers"":[
      {""ty"":4.0,""ind"":1.0,""ip"":0,""op"":30,""st"":0,""ks"":{""p"":{""a"":0,""k"":[0,0]},
        ""o"":{""a"":1,""k"":[{""t"":0,""s"":[]},{""t"":10,""s"":[50]},{""t"":20,""s"":[100]}]}},
       ""shapes"":[{""ty"":""gr"",""it"":[
         {""ty"":""rc"",""p"":{""a"":0,""k"":[10,10]},""s"":{""a"":0,""k"":[20,20]},""r"":{""a"":0,""k"":0}},
         {""ty"":""fl"",""c"":{""a"":0,""k"":[0,0,0,1]},""o"":{""a"":0,""k"":100},""r"":1.0},
         {""ty"":""tr"",""p"":{""a"":0,""k"":[0,0]},""r"":{""x"":{""a"":0,""k"":0},""y"":{""a"":0,""k"":0},""z"":{""a"":0,""k"":90}}}]}]}]}";

        //Act
        DrawingLottie lottie = DrawingLottie.FromJson(json);
        LottieDrawList list = List(lottie, 10d);

        //Assert
        (lottie.Width, lottie.Height).Should().Be((100d, 50d));
        var fill = (LottieFillCommand)Draws(list)[0];
        At(fill.TransformData.Apply(new LottiePoint(1d, 0d)), 0d, 1d).Should().BeTrue("the group turned by its z rotation");
        ((double)fill.Opacity).Should().BeApproximately(0.5d, 1e-6, "the empty first keyframe dropped: 50 at frame 10");
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"bm\":16")]
    public void FromJson_reads_documents_on_which_the_reference_reader_panics(string extra)
    {
        //Arrange - no layer rotation; the "add" blend mode; per-dimension easing handles on a scalar keyframe
        string json = "{\"fr\":30,\"ip\":0,\"op\":30,\"w\":10,\"h\":10,\"layers\":[{\"ty\":4,\"ip\":0,\"op\":30,\"st\":0" + extra
            + ",\"ks\":{\"p\":{\"a\":0,\"k\":[0,0]},\"r\":{\"a\":1,\"k\":[{\"t\":0,\"s\":[0],\"o\":{\"x\":[0.1,0.2],\"y\":[0,0]},\"i\":{\"x\":[0.9,0.8],\"y\":[1,1]}},{\"t\":30,\"s\":[90]}]}},\"shapes\":[]}]}";

        //Act
        Action read = () => DrawingLottie.FromJson(json);

        //Assert
        read.Should().NotThrow();
    }

    [Fact]
    public void GetDrawList_at_frame_5_moves_fades_and_turns_basics_as_the_json_says()
    {
        //Arrange
        LottieDrawList list = List(Load("basics"), 5d);

        //Act
        var d = Draws(list);

        //Assert - the frame clip, the spinner's stroke (bottom layer first), the box's fill
        list.Commands.Should().HaveCount(4);
        ((LottieClipCommand)list.Commands[0]).Rectangle.Should().Be(new RectangleF(0f, 0f, 100f, 100f));
        list.Commands[3].Should().BeSameAs(LottiePopCommand.Instance);
        var stroke = (LottieStrokeCommand)d[0];
        double h = 10d * Math.Sqrt(0.5d);
        At(stroke.TransformData.Apply(new LottiePoint(10d, 0d)), 50d + h, 50d + h).Should().BeTrue("rotation eased 0 -> 90 over frames 0..10 with symmetric handles is 45 degrees at frame 5");
        ((LottieSolidPaint)stroke.Stroke.Paint).Color.Should().Be(Color.FromRgb(0, 0, 255));
        ((double)stroke.Stroke.Opacity).Should().BeApproximately(0.8d, 1e-6);
        stroke.Stroke.Width.Should().Be(4f);
        stroke.Stroke.MiterLimit.Should().Be(4f);
        (stroke.Stroke.Cap, stroke.Stroke.Join).Should().Be((LottieLineCap.Round, LottieLineJoin.Bevel));
        var fill = (LottieFillCommand)d[1];
        At(fill.TransformData.Apply(new LottiePoint(0d, 0d)), 10d, 0d).Should().BeTrue("position linear (0,0) -> (20,0) over frames 0..10");
        ((LottieSolidPaint)fill.Paint).Color.Should().Be(Color.FromRgb(255, 0, 0));
        ((double)fill.Opacity).Should().BeApproximately(0.5d, 1e-6);
        LottieRect b = DeviceBounds(fill);
        (b.X0, b.Y0, b.X1, b.Y1).Should().Be((40d, 40d, 80d, 60d));
    }

    [Fact]
    public void GetDrawList_holds_a_colour_keyframe_and_ends_its_motion()
    {
        //Arrange
        DrawingLottie lottie = Load("basics");

        //Act
        var before = List(lottie, 9.9d);
        var after = List(lottie, 10d);
        var late = List(lottie, 15d);

        //Assert
        SolidOf(Draws(before)[1]).Should().Be(Color.FromRgb(255, 0, 0), "a hold keyframe keeps red until frame 10");
        SolidOf(Draws(after)[1]).Should().Be(Color.FromRgb(0, 255, 0));
        At(TransformOf(Draws(late)[1]).Apply(new LottiePoint(0d, 0d)), 20d, 0d).Should().BeTrue();
        At(TransformOf(Draws(late)[0]).Apply(new LottiePoint(10d, 0d)), 50d, 60d).Should().BeTrue("90 degrees after frame 10");
    }

    [Fact]
    public void GetDrawList_turns_solid_layers_into_rectangles_and_images_into_image_commands()
    {
        //Arrange
        DrawingLottie lottie = Load("solid-image");

        //Act
        LottieDrawList list = List(lottie, 0d);
        var d = Draws(list);

        //Assert - the frame clip, the backdrop (bottom), the image clip, the image
        d.Should().HaveCount(2);
        var fill = (LottieFillCommand)d[0];
        (SolidOf(fill), fill.Opacity).Should().Be((Color.FromRgb(0, 255, 0), 1f));
        LottieRect r = DeviceBounds(fill);
        (r.X0, r.Y0, r.X1, r.Y1).Should().Be((0d, 0d, 120d, 80d));
        var image = (LottieImageCommand)d[1];
        (image.AssetId, image.Size).Should().Be(("picture", (SizeF?)new SizeF(64f, 32f)));
        ((double)image.Opacity).Should().BeApproximately(0.4d, 1e-6);
        LottieAffine place = image.ImageTransformData(128, 64);
        At(place.Apply(new LottiePoint(128d, 64d)), 74d, 52d).Should().BeTrue("a 128 x 64 picture is fitted into the authored 64 x 32 box at (10, 20)");
        At(place.Apply(new LottiePoint(0d, 0d)), 10d, 20d).Should().BeTrue();
        list.ClipCount.Should().Be(2, "the frame and the image's authored box");
    }

    [Fact]
    public void GetDrawList_leaves_solid_layers_undrawn_when_the_options_say_so()
    {
        //Act
        DrawingLottie lottie = DrawingLottie.FromJson(TestAssets.LottieJson("solid-image"), new DrawingLottieOptions { DrawSolidLayers = false });

        //Assert
        List(lottie, 0d).DrawCount.Should().Be(1);
        Has(lottie, DrawingLottieWarningKind.LayerTypeNotDrawn).Should().BeTrue();
    }

    [Fact]
    public void GetDrawList_fades_repeater_copies_in_groups_that_fold_into_their_draws()
    {
        //Arrange
        DrawingLottie lottie = Load("repeater");

        //Act
        LottieDrawList raw = List(lottie, 0d, false);
        LottieDrawList folded = List(lottie, 0d, true);

        //Assert - 3 copies 30 apart, opacity 100 % -> 50 %: copy i at 1 - 0.25 i; "below": copy 2 painted first
        (raw.GroupCount, raw.DrawCount).Should().Be((2, 3));
        (folded.GroupCount, folded.DrawCount, folded.FoldedGroups).Should().Be((0, 3, 2));
        folded.Commands.Should().HaveCount(5, "frame clip, three fills, pop - no clip kept: each copy lies inside the group's area");
        Draws(folded).Select(c => (DeviceBounds(c).X0, (double)OpacityOf(c))).Should().Equal(new[] { (75d, 0.5d), (45d, 0.75d), (15d, 1d) });
        EffectiveDraws(raw).Should().Equal(EffectiveDraws(folded));
    }

    [Fact]
    public void GetDrawList_clips_masks_and_composites_mattes_in_their_groups()
    {
        //Arrange
        LottieDrawList list = List(Load("masks-mattes"), 0d);

        //Act
        var kinds = list.Commands.Select(c => c switch
        {
            LottieGroupCommand g => "group " + g.BlendMode,
            LottieClipCommand => "clip",
            LottieFillCommand { Paint: LottieSolidPaint p } => $"fill {p.Color.ToRgba32().R},{p.Color.ToRgba32().G},{p.Color.ToRgba32().B}",
            LottiePopCommand => "pop",
            _ => c.Kind.ToString(),
        }).ToArray();

        //Assert - bottom layer first; the "none" mask is gone, the subtract mask clips to its inside
        kinds.Should().Equal(new[]
        {
            "clip", "clip", "fill 0,255,0", "pop", "clip", "fill 0,0,0", "pop", "group Normal", "fill 255,255,255", "group SourceIn", "fill 0,0,255", "pop", "pop",
            "group Normal", "fill 255,255,255", "group SourceIn", "fill 255,128,0", "pop", "pop", "pop",
        });
    }

    [Fact]
    public void GetDrawList_draws_the_rest_of_a_file_with_top_level_blend_modes()
    {
        //Arrange
        DrawingLottie lottie = Load("not-drawn");

        //Act
        LottieDrawList list = List(lottie, 0d);

        //Assert
        list.Commands.OfType<LottieGroupCommand>().Select(g => g.BlendMode).Should().Equal(new[] { LottieBlendMode.Add, LottieBlendMode.Multiply },
            "the nested multiply and the hard mix are not applied");
        var fills = Draws(list).OfType<LottieFillCommand>().Where(f => f.Paint is LottieSolidPaint).ToList();
        fills.Should().NotContain(f => SolidOf(f) == Color.FromRgb(255, 0, 0), "the hidden red fill is removed");
        LottieFillCommand yellow = fills.Single(f => SolidOf(f) == Color.FromRgb(255, 255, 0));
        At(yellow.TransformData.Apply(new LottiePoint(0d, 0d)), 100d, 30d).Should().BeTrue("parented to the text layer kept as a null: (100,20) + (0,10)");
        fills.Should().Contain(f => SolidOf(f) == Color.FromRgb(255, 0, 255), "the precomposition's content is drawn");
    }

    [Fact]
    public void GetDrawList_plays_old_format_keyframes_and_reduces_per_dimension_easing()
    {
        //Arrange - "hard mix": rotation 0 at frame 0 (handles reduced to o (0.2, 0) / i (0.8, 1),
        //  symmetric: half way at frame 15), 30 at frame 30 with end value 45, a last keyframe at 60
        //  without "s" (completed from the previous "e"): linear 30 -> 45 between frames 30 and 60
        DrawingLottie lottie = Load("not-drawn");
        double Angle(double frame)
        {
            LottieDrawList list = List(lottie, frame);
            LottieAffine t = Draws(list).OfType<LottieFillCommand>().Single(f => SolidOf(f) == Color.FromRgb(0, 255, 255)).TransformData;
            LottiePoint p0 = t.Apply(new LottiePoint(0d, 0d));
            LottiePoint p1 = t.Apply(new LottiePoint(1d, 0d));
            return Math.Atan2(p1.Y - p0.Y, p1.X - p0.X) * 180d / Math.PI;
        }

        //Act
        double a = Angle(15d);
        double b = Angle(45d);

        //Assert
        a.Should().BeApproximately(15d, 1e-3);
        b.Should().BeApproximately(37.5d, 1e-6);
    }

    [Fact]
    public void GetDrawList_turns_a_gradient_into_plain_stops()
    {
        //Arrange - the "adds" layer's radial gradient: centre (100,100), end (115,100), white -> black
        //  at its own opacity of 50 %
        LottieDrawList list = List(Load("not-drawn"), 0d);

        //Act
        LottieRadialGradient gradient = Draws(list).OfType<LottieFillCommand>().Select(f => f.Paint).OfType<LottieRadialGradient>().Single();

        //Assert
        (gradient.Center, gradient.Radius).Should().Be((new PointF(100f, 100f), 15f));
        gradient.Stops.Should().Equal(new[]
        {
            new LottieGradientStop(0f, Color.FromRgba(255, 255, 255, 128)),
            new LottieGradientStop(1f, Color.FromRgba(0, 0, 0, 128)),
        });
    }

    [Fact]
    public void GetDrawList_keeps_an_empty_matte_content_group_because_it_clears_the_matte()
    {
        //Arrange - the matted layer drawn with nothing inside its SourceIn group
        string json = TestAssets.LottieJson("masks-mattes").Replace("{\"ty\":\"fl\",\"c\":{\"a\":0,\"k\":[1,0.5,0,1]},\"o\":{\"a\":0,\"k\":100},\"r\":1}",
            "{\"ty\":\"fl\",\"c\":{\"a\":0,\"k\":[1,0.5,0,1]},\"o\":{\"a\":0,\"k\":0},\"r\":1}");

        //Act
        LottieDrawList list = List(DrawingLottie.FromJson(json), 0d);

        //Assert
        list.Commands.OfType<LottieGroupCommand>().Count(g => g.BlendMode == LottieBlendMode.SourceIn).Should().Be(2);
    }

    [Fact]
    public void GetDrawList_with_a_transform_and_alpha_maps_every_draw()
    {
        //Arrange
        DrawingLottie lottie = Load("basics");

        //Act
        LottieDrawList list = lottie.GetDrawList(5d, Matrix3x2.CreateScale(2f) * Matrix3x2.CreateTranslation(10f, 20f), 0.5f);

        //Assert
        var fill = (LottieFillCommand)Draws(list)[1];
        LottieRect b = DeviceBounds(fill);
        (b.X0, b.Y0, b.X1, b.Y1).Should().Be((90d, 100d, 170d, 140d));
        ((double)fill.Opacity).Should().BeApproximately(0.25d, 1e-6);
        Vector2.Transform(new Vector2(0f, 0f), fill.Transform).Should().Be(new Vector2(30f, 20f));
    }

    [Fact]
    public async Task GetDrawList_of_a_precomposition_that_holds_itself_draws_its_content_once_and_returns()
    {
        //Arrange - "loop" holds two layers that show "loop" again and one box: without a guard the
        //  layers to visit double at every level
        const string box = "{\"ty\":\"rc\",\"p\":{\"a\":0,\"k\":[50,50]},\"s\":{\"a\":0,\"k\":[40,40]},\"r\":{\"a\":0,\"k\":0}},"
            + "{\"ty\":\"fl\",\"c\":{\"a\":0,\"k\":[1,0,0,1]},\"o\":{\"a\":0,\"k\":100},\"r\":1}";
        const string transform = "\"ks\":{\"a\":{\"a\":0,\"k\":[0,0]},\"p\":{\"a\":0,\"k\":[0,0]},\"s\":{\"a\":0,\"k\":[100,100]},\"r\":{\"a\":0,\"k\":0},\"o\":{\"a\":0,\"k\":100}}";
        static string Instance(int index) => "{\"ty\":0,\"ind\":" + index + ",\"refId\":\"loop\",\"w\":100,\"h\":100,\"ip\":0,\"op\":30,\"st\":0," + transform + "}";
        string json = "{\"v\":\"5.7.0\",\"fr\":30,\"ip\":0,\"op\":30,\"w\":100,\"h\":100,\"assets\":[{\"id\":\"loop\",\"layers\":["
            + Instance(1) + "," + Instance(2) + ",{\"ty\":4,\"ind\":3,\"ip\":0,\"op\":30,\"st\":0," + transform + ",\"shapes\":[" + box + "]}]}],"
            + "\"layers\":[" + Instance(1) + "]}";
        DrawingLottie lottie = DrawingLottie.FromJson(json);

        //Act
        LottieDrawList list = await Task.Run(() => List(lottie, 0d), TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        //Assert
        Draws(list).Should().HaveCount(1);
    }
}
