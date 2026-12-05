using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
using CodeBrix.Imaging.Drawing.Svg;
using CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers a document's OWN animation (SMIL and the CSS subset): the evaluated values (ports of the
/// reference crate's SMIL and CSS host tests, on the same documents), and what a shape that plays
/// them draws - in both packages, from the one shared evaluator.
/// </summary>
public class DrawingSvgAnimationTests
{
    internal const string SmilBasics =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100"">
  <rect id=""fader"" x=""0"" y=""0"" width=""10"" height=""10"" fill=""#ff0000"" opacity=""0"">
    <animate attributeName=""opacity"" values=""0;1;0.5"" keyTimes=""0;0.25;1"" dur=""4s"" begin=""1s"" fill=""freeze""/>
  </rect>
  <rect id=""spinner"" x=""40"" y=""40"" width=""20"" height=""20"" fill=""#00ff00"">
    <animateTransform attributeName=""transform"" type=""rotate"" from=""0 50 50"" to=""360 50 50"" dur=""2s"" repeatCount=""indefinite""/>
  </rect>
  <rect id=""slider"" x=""0"" y=""80"" width=""10"" height=""10"" fill=""#0000ff"" transform=""translate(5 0)"">
    <animateTransform attributeName=""transform"" type=""translate"" from=""0 0"" to=""40 0"" dur=""4s"" additive=""sum"" fill=""remove""/>
  </rect>
  <circle id=""blinker"" cx=""80"" cy=""20"" r=""5"" fill=""#000000"">
    <set attributeName=""visibility"" to=""hidden"" begin=""2s"" dur=""1s""/>
    <animate attributeName=""fill"" from=""#000000"" to=""#ff0000"" dur=""2s"" fill=""freeze""/>
  </circle>
  <circle cx=""80"" cy=""60"" r=""5"" fill=""#000000"" stroke=""#000"" stroke-width=""1"">
    <animate attributeName=""stroke-width"" by=""4"" dur=""1s"" repeatCount=""3"" accumulate=""sum"" fill=""freeze""/>
  </circle>
  <rect id=""clicked"" x=""0"" y=""0"" width=""5"" height=""5"">
    <animate attributeName=""opacity"" from=""1"" to=""0"" dur=""1s"" begin=""click""/>
    <animate attributeName=""x"" from=""0"" to=""10"" dur=""1s""/>
  </rect>
</svg>";

    internal const string SmilMotion =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""200"" height=""100"">
  <path id=""track"" d=""M 0 0 L 100 0 L 100 100"" fill=""none"" stroke=""#999""/>
  <rect id=""car"" x=""-5"" y=""-5"" width=""10"" height=""10"" fill=""#e00"">
    <animateMotion dur=""4s"" rotate=""auto"" fill=""freeze""><mpath href=""#track""/></animateMotion>
  </rect>
  <circle id=""ball"" cx=""0"" cy=""0"" r=""3"" fill=""#00e"">
    <animateMotion values=""0,0; 10,0; 10,30"" dur=""3s"" calcMode=""linear""/>
  </circle>
</svg>";

    internal const string SmilTiming =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100"">
  <rect id=""eased"" x=""0"" y=""0"" width=""10"" height=""10"" fill=""#000"">
    <animate attributeName=""opacity"" values=""0;1"" keySplines=""0.42 0 0.58 1"" calcMode=""spline"" dur=""2s"" fill=""freeze""/>
  </rect>
  <rect id=""stepped"" x=""20"" y=""0"" width=""10"" height=""10"" fill=""#000"">
    <animate attributeName=""fill"" values=""#ff0000;#00ff00;#0000ff"" calcMode=""discrete"" dur=""3s"" fill=""freeze""/>
  </rect>
  <rect id=""paced"" x=""40"" y=""0"" width=""10"" height=""10"" fill=""#000"">
    <animate attributeName=""stroke-width"" values=""0;1;4"" calcMode=""paced"" dur=""4s"" fill=""freeze""/>
  </rect>
  <rect id=""pinger"" x=""0"" y=""40"" width=""10"" height=""10"" fill=""#000"">
    <animate id=""ping"" attributeName=""opacity"" from=""1"" to=""0"" dur=""1s"" begin=""0s;pong.end""/>
    <animate id=""pong"" attributeName=""opacity"" from=""0"" to=""1"" dur=""1s"" begin=""ping.end""/>
  </rect>
  <rect id=""limited"" x=""20"" y=""40"" width=""10"" height=""10"" fill=""#000"">
    <animate attributeName=""opacity"" from=""0"" to=""1"" dur=""1s"" repeatDur=""2.5s"" fill=""freeze""/>
  </rect>
  <rect id=""ended"" x=""40"" y=""40"" width=""10"" height=""10"" fill=""#000"">
    <animate attributeName=""opacity"" from=""0"" to=""1"" dur=""10s"" end=""2s"" fill=""freeze""/>
  </rect>
  <rect id=""toward"" x=""60"" y=""40"" width=""10"" height=""10"" fill=""#000"" opacity=""0.2"">
    <animate attributeName=""opacity"" to=""1"" dur=""2s"" begin=""1s""/>
  </rect>
</svg>";

    internal const string SmilMore =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100"">
  <path id=""lane"" d=""M 0 0 L 100 0"" fill=""none"" stroke=""#999""/>
  <rect id=""once"" x=""0"" y=""0"" width=""5"" height=""5"">
    <animate id=""first"" attributeName=""opacity"" from=""0"" to=""1"" dur=""1s"" begin=""0s;2s"" restart=""never""/>
  </rect>
  <rect id=""atleast"" x=""10"" y=""0"" width=""5"" height=""5"">
    <animate attributeName=""opacity"" from=""0"" to=""1"" dur=""4s"" end=""1s"" min=""2s"" fill=""freeze""/>
  </rect>
  <rect id=""stopper"" x=""20"" y=""0"" width=""5"" height=""5"">
    <animate attributeName=""opacity"" from=""0"" to=""1"" dur=""10s"" end=""first.end+0.5s"" fill=""freeze""/>
  </rect>
  <rect id=""keyed"" x=""-2"" y=""-2"" width=""4"" height=""4"">
    <animateMotion dur=""2s"" keyPoints=""0;1;0.5"" keyTimes=""0;0.5;1"" calcMode=""linear"" rotate=""auto-reverse"" path=""M 0 0 L 100 0"" fill=""freeze""/>
  </rect>
  <rect id=""flicker"" x=""30"" y=""0"" width=""5"" height=""5"">
    <set attributeName=""display"" to=""none"" begin=""1s"" dur=""1s""/>
  </rect>
  <rect id=""mixed"" x=""40"" y=""0"" width=""5"" height=""5"">
    <animate attributeName=""opacity"" from=""0"" to=""1"" dur=""1s"" begin=""mixed.click;3s""/>
  </rect>
  <rect id=""discrete"" x=""50"" y=""0"" width=""5"" height=""5"">
    <animate attributeName=""stroke-dasharray"" values=""1 1;2 2;4 4"" keyTimes=""0;0.8;0.9"" calcMode=""discrete"" dur=""10s""/>
  </rect>
</svg>";

    internal const string CssKeyframes =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100"" viewBox=""0 0 100 100"">
  <style>
    /* a spinner turning about its own centre */
    .spin { animation: spin 2s linear infinite; transform-origin: center; transform-box: fill-box; }
    @keyframes spin { from { transform: rotate(0deg); } to { transform: rotate(360deg); } }
    #pulse { animation-name: pulse; animation-duration: 1s; animation-iteration-count: 2; animation-direction: alternate; animation-timing-function: steps(4, end); animation-fill-mode: forwards; }
    @keyframes pulse { 0% { opacity: 0 } 100% { opacity: 1 } }
    g > .draw { animation: draw 4s cubic-bezier(0.42, 0, 0.58, 1) 1s both; }
    @keyframes draw { from { stroke-dashoffset: 100; } to { stroke-dashoffset: 0; stroke: #ff0000; } }
    #slide { animation: slide 2s linear; }
    @keyframes slide { 50% { transform: translate(10px, 20px); } }
    @media (prefers-reduced-motion) { .spin { animation: none; } }
    svg [data-x] { animation: spin 1s; }
  </style>
  <rect class=""spin"" x=""10"" y=""10"" width=""20"" height=""20"" fill=""#000""/>
  <rect id=""pulse"" x=""50"" y=""10"" width=""20"" height=""20"" fill=""#000""/>
  <g><path class=""draw"" d=""M 0 50 L 100 50"" stroke=""#000"" stroke-width=""2"" stroke-dasharray=""100 100"" fill=""none""/></g>
  <rect id=""slide"" x=""0"" y=""80"" width=""10"" height=""10"" fill=""#000""/>
</svg>";

    internal static DrawingSvg Load(string markup)
    {
        var svg = new DrawingSvg();
        svg.FromSvg(markup).Should().BeTrue();
        return svg;
    }

    //An element's override at a time; an empty one when nothing of it is animated then
    private static DrawingSvgPartOverride At(DrawingSvg svg, string id, double t)
        => svg.EvaluateAnimations(t).Get(id) ?? new DrawingSvgPartOverride();

    private static bool Maps(Matrix3x2? m, (float X, float Y) p, (float X, float Y) q)
    {
        if (!m.HasValue) { return false; }
        Vector2 r = Vector2.Transform(new Vector2(p.X, p.Y), m.Value);
        return Math.Abs(r.X - q.X) < 1e-3f && Math.Abs(r.Y - q.Y) < 1e-3f;
    }

    private static string Synthetic(DrawingSvg svg, int index)
        => svg.EvaluateAnimations(10).Parts.Keys.Concat(svg.EvaluateAnimations(0.5).Parts.Keys).Concat(svg.EvaluateAnimations(3).Parts.Keys)
            .Distinct().Where(i => i.StartsWith(DrawingSvg.SyntheticIdPrefix, StringComparison.Ordinal)).OrderBy(i => i, StringComparer.Ordinal).ElementAt(index);

    [Fact]
    public void Clock_parses_every_clock_value_form()
    {
        //Arrange
        string[] texts = { "02:30:03", "02:33", "3.2h", "45min", "30s", "5ms", "12.467", "soon" };

        //Act
        double?[] values = texts.Select(SmilClock.Clock).ToArray();

        //Assert
        values.Should().Equal(9003.0, 153.0, 11520.0, 2700.0, 30.0, 0.005, 12.467, null);
    }

    [Fact]
    public void EvaluateAnimations_follows_key_times_a_begin_offset_and_freeze()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilBasics);

        //Act / Assert: values 0;1;0.5 at keyTimes 0;0.25;1 over 4 s from 1 s
        At(svg, "fader", 0.5).Opacity.Should().BeNull("before its begin it has no effect");
        At(svg, "fader", 1.5).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f);
        At(svg, "fader", 2.0).Opacity.Value.Should().BeApproximately(1.0f, 1e-4f);
        At(svg, "fader", 3.5).Opacity.Value.Should().BeApproximately(0.75f, 1e-4f);
        At(svg, "fader", 10.0).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f);
    }

    [Fact]
    public void EvaluateAnimations_repeats_a_rotation_and_sums_a_translation()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilBasics);

        //Act
        Matrix3x2? spin = At(svg, "spinner", 0.5).Transform;
        Matrix3x2? spinLater = At(svg, "spinner", 2.5).Transform;
        Matrix3x2? slide = At(svg, "slider", 2.0).Transform;

        //Assert: 90 degrees about (50,50) maps (40,40) to (60,40); additive sum on translate(5 0)
        Maps(spin, (40, 40), (60, 40)).Should().BeTrue();
        Maps(spinLater, (40, 40), (60, 40)).Should().BeTrue("repeatCount indefinite");
        Maps(slide, (0, 0), (25, 0)).Should().BeTrue();
        At(svg, "slider", 5.0).Transform.Should().BeNull("fill=remove");
    }

    [Fact]
    public void EvaluateAnimations_plays_set_and_a_colour()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilBasics);

        //Act / Assert
        At(svg, "blinker", 2.5).Visibility.Should().Be(false);
        At(svg, "blinker", 3.5).Visibility.Should().BeNull("set ends with its dur (fill remove)");
        At(svg, "blinker", 1.0).Fill.Should().Be(Color.FromRgba(128, 0, 0, 255));
        At(svg, "blinker", 5.0).Fill.Should().Be(Color.FromRgba(255, 0, 0, 255));
        At(svg, "blinker", 5.0).HasFill.Should().BeTrue();
    }

    [Fact]
    public void EvaluateAnimations_accumulates_a_by_animation_on_an_element_without_an_id()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilBasics);
        string id = Synthetic(svg, 0);

        //Act / Assert: base 1, by 4 per second, accumulate sum, 3 repeats
        At(svg, id, 0.5).StrokeWidth.Value.Should().BeApproximately(3f, 1e-4f);
        At(svg, id, 1.5).StrokeWidth.Value.Should().BeApproximately(7f, 1e-4f);
        At(svg, id, 10.0).StrokeWidth.Value.Should().BeApproximately(13f, 1e-4f);
    }

    [Fact]
    public void Warnings_report_event_begins_and_attributes_that_cannot_be_animated()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilBasics);

        //Act
        string report = String.Join("\n", svg.Warnings.Select(w => w.Kind + ": " + w.Message));

        //Assert
        report.Should().Contain("click");
        report.Should().Contain("the attribute 'x' cannot be overridden");
        svg.Warnings.Should().Contain(w => w.Kind == DrawingSvgWarningKind.AnimationIgnored);
        At(svg, "clicked", 0.5).Opacity.Should().BeNull();
    }

    [Fact]
    public void EvaluateAnimations_moves_along_a_path_with_rotate_auto()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilMotion);

        //Act
        Matrix3x2? quarter = At(svg, "car", 1.0).Motion;
        Matrix3x2? threeQuarters = At(svg, "car", 3.0).Motion;
        Matrix3x2? end = At(svg, "car", 10.0).Motion;

        //Assert: path length 200, paced: 50 along = (50,0) heading 0; 150 along = (100,50) heading 90
        Maps(quarter, (0, 0), (50, 0)).Should().BeTrue();
        Maps(quarter, (1, 0), (51, 0)).Should().BeTrue();
        Maps(threeQuarters, (0, 0), (100, 50)).Should().BeTrue();
        Maps(threeQuarters, (1, 0), (100, 51)).Should().BeTrue("rotate=auto turns with the path");
        Maps(end, (0, 0), (100, 100)).Should().BeTrue();
    }

    [Fact]
    public void EvaluateAnimations_moves_through_values_linearly_per_segment()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilMotion);

        //Act / Assert: three points, two segments of 1.5 s each
        Maps(At(svg, "ball", 0.75).Motion, (0, 0), (5, 0)).Should().BeTrue();
        Maps(At(svg, "ball", 2.25).Motion, (0, 0), (10, 15)).Should().BeTrue();
        At(svg, "ball", 4.0).Motion.Should().BeNull();
    }

    [Fact]
    public void EvaluateAnimations_follows_spline_discrete_and_paced_modes()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilTiming);
        var ease = new CubicBezierEasing(0.42, 0.0, 0.58, 1.0);

        //Act / Assert
        At(svg, "eased", 0.5).Opacity.Value.Should().BeApproximately((float)ease.Evaluate(0.25), 1e-4f);
        Math.Abs(ease.Evaluate(0.25) - 0.1291).Should().BeLessThan(1e-3, "ease-in-out at 0.25 (hand value 0.129)");
        At(svg, "stepped", 0.5).Fill.Should().Be(Color.FromRgba(255, 0, 0, 255));
        At(svg, "stepped", 1.5).Fill.Should().Be(Color.FromRgba(0, 255, 0, 255));
        At(svg, "stepped", 2.9).Fill.Should().Be(Color.FromRgba(0, 0, 255, 255));
        At(svg, "stepped", 5.0).Fill.Should().Be(Color.FromRgba(0, 0, 255, 255));
        At(svg, "paced", 1.0).StrokeWidth.Value.Should().BeApproximately(1f, 1e-4f);
        At(svg, "paced", 2.0).StrokeWidth.Value.Should().BeApproximately(2f, 1e-4f);
        At(svg, "paced", 3.0).StrokeWidth.Value.Should().BeApproximately(3f, 1e-4f);
    }

    [Fact]
    public void EvaluateAnimations_follows_syncbase_chains_repeat_durations_ends_and_to_animations()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilTiming);

        //Act / Assert
        At(svg, "pinger", 1.25).Opacity.Value.Should().BeApproximately(0.25f, 1e-4f, "pong began at ping.end");
        At(svg, "pinger", 2.5).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f, "ping began again at pong.end");
        At(svg, "pinger", 10.5).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f, "the chain keeps going");
        At(svg, "limited", 2.25).Opacity.Value.Should().BeApproximately(0.25f, 1e-4f);
        At(svg, "limited", 5.0).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f, "frozen where repeatDur cut it");
        At(svg, "ended", 1.0).Opacity.Value.Should().BeApproximately(0.1f, 1e-4f);
        At(svg, "ended", 5.0).Opacity.Value.Should().BeApproximately(0.2f, 1e-4f, "frozen where end cut it");
        At(svg, "toward", 2.0).Opacity.Value.Should().BeApproximately(0.6f, 1e-4f, "to-animation from the base 0.2");
        At(svg, "toward", 4.0).Opacity.Should().BeNull();
    }

    [Fact]
    public void EvaluateAnimations_follows_restart_min_end_syncbases_key_points_display_and_mixed_begins()
    {
        //Arrange
        using DrawingSvg svg = Load(SmilMore);

        //Act / Assert
        At(svg, "once", 0.5).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f);
        At(svg, "once", 2.5).Opacity.Should().BeNull("restart=never: the 2 s begin is refused");
        At(svg, "atleast", 1.5).Opacity.Value.Should().BeApproximately(0.375f, 1e-4f, "min=2s keeps it active past end=1s");
        At(svg, "atleast", 5.0).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f, "frozen at the 2 s minimum");
        At(svg, "stopper", 1.0).Opacity.Value.Should().BeApproximately(0.1f, 1e-4f);
        At(svg, "stopper", 3.0).Opacity.Value.Should().BeApproximately(0.15f, 1e-4f, "ended at first.end + 0.5 s = 1.5 s");
        Maps(At(svg, "keyed", 0.5).Motion, (0, 0), (50, 0)).Should().BeTrue();
        Maps(At(svg, "keyed", 1.5).Motion, (0, 0), (75, 0)).Should().BeTrue();
        Maps(At(svg, "keyed", 0.5).Motion, (1, 0), (49, 0)).Should().BeTrue("rotate=auto-reverse");
        Maps(At(svg, "keyed", 9.0).Motion, (0, 0), (50, 0)).Should().BeTrue("frozen at the last key point");
        At(svg, "flicker", 1.5).Visible.Should().Be(false);
        At(svg, "flicker", 2.5).Visible.Should().BeNull();
        At(svg, "mixed", 1.0).Opacity.Should().BeNull();
        At(svg, "mixed", 3.5).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f, "the time-based begin of a mixed list plays");
        svg.Warnings.Should().Contain(w => w.Message.Contains("mixed.click"));
        At(svg, "discrete", 7.9).StrokeDashArray.Should().Equal(1f, 1f);
        At(svg, "discrete", 8.5).StrokeDashArray.Should().Equal(2f, 2f);
        At(svg, "discrete", 9.5).StrokeDashArray.Should().Equal(4f, 4f);
    }

    [Fact]
    public void EvaluateAnimations_turns_a_class_selected_spin_about_its_fill_box_centre()
    {
        //Arrange
        using DrawingSvg svg = Load(CssKeyframes);
        string id = Synthetic(svg, 0);

        //Act
        Matrix3x2? m = At(svg, id, 0.5).Transform;
        Matrix3x2? later = At(svg, id, 4.5).Transform;

        //Assert: 90 degrees about (20,20) maps (10,10) to (30,10); infinite
        Maps(m, (10, 10), (30, 10)).Should().BeTrue();
        Maps(later, (10, 10), (30, 10)).Should().BeTrue();
    }

    [Fact]
    public void EvaluateAnimations_follows_steps_alternate_and_fill_forwards()
    {
        //Arrange
        using DrawingSvg svg = Load(CssKeyframes);

        //Act / Assert: steps(4, end) - 0.3 -> 0.25; alternate second run 0.7 -> 0.5; ends at 0%
        At(svg, "pulse", 0.3).Opacity.Value.Should().BeApproximately(0.25f, 1e-4f);
        At(svg, "pulse", 1.3).Opacity.Value.Should().BeApproximately(0.5f, 1e-4f);
        At(svg, "pulse", 5.0).Opacity.Value.Should().BeApproximately(0f, 1e-4f);
    }

    [Fact]
    public void EvaluateAnimations_follows_a_child_combinator_cubic_bezier_delay_and_fill_both()
    {
        //Arrange
        using DrawingSvg svg = Load(CssKeyframes);
        string id = Synthetic(svg, 1);

        //Act / Assert
        At(svg, id, 0.0).StrokeDashOffset.Value.Should().BeApproximately(100f, 1e-4f, "backwards fill during the delay");
        At(svg, id, 3.0).StrokeDashOffset.Value.Should().BeApproximately(50f, 1e-4f, "ease-in-out is 0.5 at the half");
        At(svg, id, 3.0).Stroke.Should().Be(Color.FromRgba(128, 0, 0, 255), "from the static #000 to #ff0000");
        At(svg, id, 10.0).StrokeDashOffset.Value.Should().BeApproximately(0f, 1e-4f);
    }

    [Fact]
    public void EvaluateAnimations_gives_missing_end_keyframes_the_static_value()
    {
        //Arrange
        using DrawingSvg svg = Load(CssKeyframes);

        //Act / Assert: only a 50% keyframe: none -> translate(10,20) -> none, linear over 2 s
        Maps(At(svg, "slide", 0.5).Transform, (0, 0), (5, 10)).Should().BeTrue();
        Maps(At(svg, "slide", 1.0).Transform, (0, 0), (10, 20)).Should().BeTrue();
        Maps(At(svg, "slide", 1.5).Transform, (0, 0), (5, 10)).Should().BeTrue();
        At(svg, "slide", 3.0).Transform.Should().BeNull();
    }

    [Fact]
    public void Warnings_report_css_the_reader_does_not_use()
    {
        //Arrange
        using DrawingSvg svg = Load(CssKeyframes);

        //Act
        string report = String.Join("\n", svg.Warnings.Select(w => w.Message));

        //Assert
        report.Should().Contain("@media");
        report.Should().Contain("[data-x]");
        svg.CssAnimationCount.Should().Be(4);
        svg.SmilAnimationCount.Should().Be(0);
    }

    [Fact]
    public void Decompose_round_trips_and_mismatched_lists_interpolate_through_it()
    {
        //Arrange
        SvgAffine m = SvgAffine.Translate(7, -3) * SvgAffine.Rotate(0.6) * SvgAffine.Skew(0.3, 0) * SvgAffine.Scale(2, 0.5);

        //Act
        SvgAffine back = CssAnimation.Recompose(CssAnimation.Decompose(m));
        SvgAffine half = CssAnimation.LerpTransform(CssAnimation.ParseTransform("translate(10px, 0) rotate(0deg)", 0, 0),
            CssAnimation.ParseTransform("rotate(90deg) translate(10px, 0)", 0, 0), 0.5);

        //Assert
        m.ToCoefficients().Zip(back.ToCoefficients(), (x, y) => Math.Abs(x - y)).Max().Should().BeLessThan(1e-9);
        (double x0, double y0) = half.Apply(0, 0);
        (double x1, double y1) = half.Apply(1, 0);
        x0.Should().BeApproximately(5.0, 1e-9);
        y0.Should().BeApproximately(5.0, 1e-9);
        (Math.Atan2(y1 - y0, x1 - x0) * 180.0 / Math.PI).Should().BeApproximately(45.0, 1e-6);
    }

    [Fact]
    public void EvaluateAnimations_starts_missing_transform_keyframes_from_the_transform_attribute()
    {
        //Arrange
        using DrawingSvg svg = Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100""><style>#r { animation: up 2s linear; } @keyframes up { to { transform: translate(10px, 20px); } }</style><rect id=""r"" width=""5"" height=""5"" transform=""translate(30 0)""/></svg>");

        //Act / Assert: from the attribute translate(30,0) to translate(10,20); the half is (20,10)
        Maps(At(svg, "r", 0.0).Transform, (0, 0), (30, 0)).Should().BeTrue();
        Maps(At(svg, "r", 1.0).Transform, (0, 0), (20, 10)).Should().BeTrue();
    }

    [Fact]
    public void EvaluateAnimations_turns_a_to_only_full_turn_from_none()
    {
        //Arrange: the usual CSS spinner - only a `to` keyframe of a whole turn, no transform
        //  attribute, so the missing `from` is `none` and the turn interpolates angle by angle
        using DrawingSvg svg = Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100""><style>#s { animation: spin 2s linear infinite; transform-origin: 50px 50px; } @keyframes spin { to { transform: rotate(360deg); } }</style><rect id=""s"" x=""40"" y=""40"" width=""20"" height=""20""/></svg>");

        //Act / Assert: a quarter turn at 0.5 s about (50,50) maps (40,40) to (60,40)
        Maps(At(svg, "s", 0.5).Transform, (40, 40), (60, 40)).Should().BeTrue();
        Maps(At(svg, "s", 1.0).Transform, (40, 40), (60, 60)).Should().BeTrue();
    }

    [Fact]
    public void EvaluateAnimations_takes_an_elements_own_opacity_as_the_base()
    {
        //Arrange
        using DrawingSvg styled = Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""10"" height=""10""><g opacity=""0.5""><rect id=""r"" width=""5"" height=""5"" style=""fill:#000"" opacity=""0.4""><animate attributeName=""opacity"" to=""1"" dur=""2s""/></rect></g></svg>");

        //Act / Assert
        At(styled, "r", 1.0).Opacity.Value.Should().BeApproximately(0.7f, 1e-4f);
    }

    [Fact]
    public void AnimationDuration_is_the_end_of_every_animation_or_null_when_one_never_ends()
    {
        //Arrange
        using DrawingSvg forever = Load(SmilBasics);
        using DrawingSvg chain = Load(SmilTiming);
        using DrawingSvg finite = Load(SmilMotion);
        using DrawingSvg still = Load(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""10"" height=""10""><rect width=""5"" height=""5""/></svg>");

        //Act / Assert
        forever.AnimationDuration.Should().BeNull("an indefinite repeat");
        chain.AnimationDuration.Should().BeNull("a syncbase chain that never stops");
        finite.AnimationDuration.Should().Be(4.0);
        still.HasAnimations.Should().BeFalse();
        still.AnimationDuration.Should().Be(0.0);
        still.EvaluateAnimations(1).Parts.Count.Should().Be(0);
        finite.HasAnimations.Should().BeTrue();
    }
}
