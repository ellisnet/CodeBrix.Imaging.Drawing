using System;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Models;

/// <summary>
/// Values bound as functions of the time: colors (elements, groups, layers), on/off (a layer's
/// visibility), and the float and point functions reaching every property their tracks reach.
/// </summary>
public class DrawingAnimationsFunctionBindingTests
{
    private static readonly Color Blue = Color.FromRgb(0, 0, 255);
    private static readonly Color Yellow = Color.FromRgb(255, 255, 0);

    private static Rgba32 Px(Color color) => color.ToPixel<Rgba32>();

    [Fact]
    public void A_color_function_binds_like_a_color_track_and_follows_seeks()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var layer = new DrawingLayer("Sky", Color.Black);
        Func<double, Color> mix = t => ColorMix.Mix(Blue, Yellow, (float)(t / 10.0), ColorInterpolation.Oklab);
        animations.Bind(layer, AnimatedProperty.Color, mix);

        //Act + Assert
        animations.Apply(5);
        Px(layer.Color).Should().Be(Px(mix(5)));
        animations.Apply(10);
        Px(layer.Color).Should().Be(Px(Yellow));
        animations.Apply(2.5);
        Px(layer.Color).Should().Be(Px(mix(2.5)));
    }

    [Fact]
    public void A_color_function_reaches_groups_tints_and_effect_colors()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var group = new DrawingGroup();
        DrawingElement asElement = new DrawingGroup();
        var layer = new DrawingLayer("Layer", Color.White);
        Color c = Color.FromRgb(1, 2, 3);

        //Act
        animations.Bind(group, AnimatedProperty.Color, t => c);
        animations.Bind(asElement, AnimatedProperty.Color, t => c);
        animations.Bind(group, AnimatedProperty.GlowColor, t => c);
        animations.Bind(layer, AnimatedProperty.ShadowColor, t => c);
        animations.Apply(1);

        //Assert
        Px(group.ContentColor.Value).Should().Be(Px(c));
        Px(((DrawingGroup)asElement).ContentColor.Value).Should().Be(Px(c));
        Px(group.Effects.GlowColor).Should().Be(Px(c));
        Px(layer.Effects.ShadowColor).Should().Be(Px(c));
    }

    [Fact]
    public void A_color_function_is_refused_where_a_color_track_is()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var layer = new DrawingLayer("Layer", Color.White);
        var circle = new CircleShape(0, 0, 1);

        //Act
        Action onLayerOpacity = () => animations.Bind(layer, AnimatedProperty.Opacity, (Func<double, Color>)(t => Blue));
        Action onCircleTint = () => animations.Bind(circle, AnimatedProperty.Tint, (Func<double, Color>)(t => Blue));
        Action byTrack = () => animations.Bind(layer, AnimatedProperty.Opacity, new ColorTrack { { 0, Blue } });

        //Assert
        string message = onLayerOpacity.Should().Throw<ArgumentException>().Which.Message;
        message.Should().Be(byTrack.Should().Throw<ArgumentException>().Which.Message);
        onCircleTint.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void A_bool_function_switches_a_layer_and_binds_only_to_IsVisible()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var layer = new DrawingLayer("Blink", Color.White);
        animations.Bind(layer, AnimatedProperty.IsVisible, t => t < 1.0 || t >= 2.0);

        //Act + Assert
        animations.Apply(0.5);
        layer.IsVisible.Should().BeTrue();
        animations.Apply(1.5);
        layer.IsVisible.Should().BeFalse();
        animations.Apply(2);
        layer.IsVisible.Should().BeTrue();
        Action wrong = () => animations.Bind(layer, AnimatedProperty.Opacity, (Func<double, bool>)(t => true));
        wrong.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Function_binds_reject_nulls()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var layer = new DrawingLayer("Layer", Color.White);

        //Act
        Action color = () => animations.Bind(layer, AnimatedProperty.Color, (Func<double, Color>)null);
        Action visible = () => animations.Bind(layer, AnimatedProperty.IsVisible, (Func<double, bool>)null);
        Action noLayer = () => animations.Bind((DrawingLayer)null, AnimatedProperty.Color, (Func<double, Color>)(t => Blue));

        //Assert
        color.Should().Throw<ArgumentNullException>();
        visible.Should().Throw<ArgumentNullException>();
        noLayer.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void A_float_function_reaches_every_float_property_a_track_does()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var path = new PathShape(PathGeometry.Line(new PointF(0, 0), new PointF(100, 0)));
        var stroke = new BrushStrokeShape(50, 50, 40, 10, 0);
        var circle = new CircleShape(0, 0, 5);

        //Act
        animations.Bind(path, AnimatedProperty.TrimEnd, t => (float)t);
        animations.Bind(stroke, AnimatedProperty.Progress, t => (float)t * 2f);
        animations.Bind(circle, AnimatedProperty.BlurRadius, t => -3f);
        animations.Apply(0.25);

        //Assert
        path.TrimEnd.Should().Be(0.25f);
        stroke.Progress.Should().Be(0.5f);
        circle.Effects.BlurRadius.Should().Be(0f);
        animations.Apply(0.75);
        stroke.Progress.Should().Be(1f);
    }

    [Fact]
    public void A_point_function_reaches_the_anchor_and_the_shadow_offset()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var circle = new CircleShape(0, 0, 5);

        //Act
        animations.Bind(circle, AnimatedProperty.Anchor, t => new PointF((float)t, 2f));
        animations.Bind(circle, AnimatedProperty.ShadowOffset, t => new PointF(3f, (float)t));
        animations.Apply(4);

        //Assert
        circle.Transform.Anchor.Should().Be(new PointF(4f, 2f));
        circle.Effects.ShadowOffset.Should().Be(new PointF(3f, 4f));
    }

    [Fact]
    public void Combining_function_binds_still_take_only_transform_parts_and_opacity()
    {
        //Arrange
        var animations = new DrawingAnimations();
        var path = new PathShape(PathGeometry.Line(new PointF(0, 0), new PointF(100, 0)));

        //Act
        Action trim = () => animations.Bind(path, AnimatedProperty.TrimEnd, t => 0.5f, BindingMode.Add);
        Action anchor = () => animations.Bind(path, AnimatedProperty.Anchor, t => new PointF(1, 1), BindingMode.Multiply);

        //Assert
        trim.Should().Throw<ArgumentException>();
        anchor.Should().Throw<ArgumentException>();
    }
}
