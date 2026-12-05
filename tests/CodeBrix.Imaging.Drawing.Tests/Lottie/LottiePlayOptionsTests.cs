using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.Imaging.Drawing.Lottie;
using SilverAssertions;
using Xunit;
using static CodeBrix.Imaging.Drawing.Tests.Lottie.LottieTestSupport;

namespace CodeBrix.Imaging.Drawing.Tests.Lottie;

/// <summary>
/// Covers playback as a function of the session time - loop, ping-pong, hold, speed, the begin
/// time, the start offset, ranges, whole frames, markers (ports of the reference crate's host tests;
/// basics.json: frames 0..20 at 10 fps, a 2-second range).
/// </summary>
public class LottiePlayOptionsTests
{
    private static readonly DrawingLottie Basics = Load("basics");

    private static double Frame(LottiePlayOptions options, double time) => Basics.GetFrameAt(options, time);

    private static void ShouldBeNear(IEnumerable<double> actual, params double[] expected)
    {
        double[] a = actual.ToArray();
        a.Should().HaveCount(expected.Length);
        for (int i = 0; i < a.Length; i++) { a[i].Should().BeApproximately(expected[i], 1e-9); }
    }

    [Fact]
    public void Loop_repeats_the_range()
    {
        //Arrange
        var options = new LottiePlayOptions();

        //Act + Assert
        ShouldBeNear(new[] { 0d, 0.5d, 1.99d, 2d, 2.5d, 7.25d }.Select(t => Frame(options, t)), 0d, 5d, 19.9d, 0d, 5d, 12.5d);
    }

    [Fact]
    public void PingPong_plays_forwards_then_backwards()
    {
        //Arrange
        LottiePlayOptions options = LottiePlayOptions.Playing(LottiePlayback.PingPong);

        //Act + Assert
        ShouldBeNear(new[] { 0.5d, 1.5d, 2.5d, 3.9d, 4.5d }.Select(t => Frame(options, t)), 5d, 15d, 15d, 1d, 5d);
        double turn = Frame(options, 2d);
        turn.Should().BeApproximately(20d, 1e-5);
        turn.Should().BeLessThan(20d, "the turn shows the last frame just inside the exclusive out point");
    }

    [Fact]
    public void Hold_plays_once_and_holds_the_last_frame()
    {
        //Arrange
        var shape = new DrawingLottieShape(Basics, new RectangleF(0f, 0f, 100f, 100f), DrawingLottieAspect.Meet, LottiePlayOptions.Playing(LottiePlayback.Hold));

        //Act
        double mid = shape.GetFrameAt(1d);
        double end = shape.GetFrameAt(2d);
        double later = shape.GetFrameAt(60d);

        //Assert
        mid.Should().BeApproximately(10d, 1e-9);
        end.Should().BeLessThan(20d);
        end.Should().BeApproximately(20d, 1e-5);
        later.Should().Be(end);
        shape.IsFinished(1.99d).Should().BeFalse();
        shape.IsFinished(2d).Should().BeTrue();
        shape.IsFinished(60d).Should().BeTrue();
    }

    [Fact]
    public void Speed_scales_time_and_a_negative_speed_plays_backwards()
    {
        //Arrange
        var twice = new LottiePlayOptions { Speed = 2d };
        var backwards = new LottiePlayOptions { Speed = -1d };
        var frozen = new LottiePlayOptions { Speed = 0d, StartOffset = 0.7d };

        //Act + Assert
        ShouldBeNear(new[] { Frame(twice, 0.25d), Frame(twice, 1.5d), Frame(backwards, 0.5d), Frame(frozen, 99d) }, 5d, 10d, 15d, 7d);
        Action bad = () => twice.Speed = double.NaN;
        bad.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void BeginTime_and_StartOffset_place_playback_on_the_session_timeline()
    {
        //Arrange
        var options = new LottiePlayOptions { BeginTime = 3d, StartOffset = 0.5d };

        //Act + Assert
        ShouldBeNear(new[] { 0d, 2.99d, 3d, 3.5d, 4.5d }.Select(t => Frame(options, t)), 5d, 5d, 5d, 10d, 0d);
    }

    [Fact]
    public void Range_of_a_marker_plays_its_span()
    {
        //Arrange
        var options = new LottiePlayOptions { Range = LottieRange.Marker("second half") };

        //Act + Assert
        ShouldBeNear(new[] { 0d, 0.5d, 1d, 1.25d }.Select(t => Frame(options, t)), 10d, 15d, 10d, 12.5d);
    }

    [Fact]
    public void WholeFrames_rounds_the_frame_down()
    {
        //Arrange
        var options = new LottiePlayOptions { WholeFrames = true };

        //Act + Assert
        Frame(options, 0.57d).Should().Be(5d);
        Frame(options, 1d).Should().Be(10d);
    }

    [Fact]
    public void Clone_copies_every_option()
    {
        //Arrange
        var options = new LottiePlayOptions { Playback = LottiePlayback.PingPong, Speed = 0.5d, Range = LottieRange.Frames(2d, 8d), BeginTime = 1d, StartOffset = 0.25d, WholeFrames = true };

        //Act
        LottiePlayOptions copy = options.Clone();

        //Assert
        copy.Should().NotBeSameAs(options);
        copy.Should().Be(options);
        new LottiePlayOptions { Range = null }.Range.Should().Be(LottieRange.Whole);
    }
}
