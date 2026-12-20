using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.SvgParse;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers the restore of an element's attribute after a document animation's override ends - the
/// <see cref="SvgElement.CaptureAttribute(string)"/> snapshot the document animation takes before
/// its first override and the <see cref="SvgElement.RestoreAttribute(SvgAttributeSnapshot)"/> it
/// puts back afterwards: the stored value goes back (or the attribute is removed again when the
/// element did not set it), and so does the state of a typed property that keeps a backing field
/// besides the attribute collection - the geometry of circle, ellipse, rect and line - which the
/// collection alone left at the animated value.
/// </summary>
public class SvgElementAttributesTests
{
    private const string Shapes =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"200\">"
        + "<circle id=\"circle\" cx=\"50\" r=\"10\" fill=\"red\"/>"
        + "<ellipse id=\"ellipse\" cx=\"60\" rx=\"20\" ry=\"8\"/>"
        + "<rect id=\"rect\" y=\"10\" width=\"30\" height=\"40\" rx=\"4\"/>"
        + "<line id=\"line\" x1=\"5\" x2=\"90\" y2=\"30\" stroke=\"black\"/>"
        + "</svg>";

    private static SvgElement Element(string id)
        => SvgDocument.FromSvg<SvgDocument>(Shapes).GetElementById(id);

    private static SvgUnit Unit(SvgElement element, string name)
        => (SvgUnit)element.GetAnimationValue(name);

    [Theory]
    [InlineData("circle", "r", 10f)]
    [InlineData("circle", "cx", 50f)]
    [InlineData("ellipse", "cx", 60f)]
    [InlineData("ellipse", "rx", 20f)]
    [InlineData("ellipse", "ry", 8f)]
    [InlineData("rect", "y", 10f)]
    [InlineData("rect", "width", 30f)]
    [InlineData("rect", "height", 40f)]
    [InlineData("rect", "rx", 4f)]
    [InlineData("line", "x1", 5f)]
    [InlineData("line", "x2", 90f)]
    [InlineData("line", "y2", 30f)]
    public void Restore_puts_back_geometry_the_element_set(string id, string name, float expected)
    {
        //Arrange
        SvgElement element = Element(id);
        element.TryGetAttribute(name, out string before).Should().BeTrue();
        SvgAttributeSnapshot original = element.CaptureAttribute(name);

        //Act
        element.TrySetAnimationValue(name, "77");
        float animated = Unit(element, name).Value;
        element.RestoreAttribute(original);

        //Assert
        animated.Should().Be(77f);
        Unit(element, name).Value.Should().Be(expected);
        element.TryGetAttribute(name, out string after).Should().BeTrue();
        after.Should().Be(before);
    }

    [Theory]
    [InlineData("circle", "cy")]
    [InlineData("ellipse", "cy")]
    [InlineData("rect", "x")]
    [InlineData("line", "y1")]
    public void Restore_puts_back_geometry_the_element_did_not_set_and_removes_the_attribute_again(string id, string name)
    {
        //Arrange
        SvgElement element = Element(id);
        element.TryGetAttribute(name, out _).Should().BeFalse();
        SvgAttributeSnapshot original = element.CaptureAttribute(name);

        //Act
        element.TrySetAnimationValue(name, "33");
        float animated = Unit(element, name).Value;
        element.RestoreAttribute(original);

        //Assert
        original.IsPresent.Should().BeFalse();
        animated.Should().Be(33f);
        Unit(element, name).Value.Should().Be(0f);
        element.TryGetAttribute(name, out _).Should().BeFalse();
    }

    [Fact]
    public void Restore_of_a_rectangles_corner_radius_keeps_the_radius_the_other_one_implies()
    {
        //Arrange - ry is not set, so it reports rx's value
        SvgElement element = Element("rect");
        SvgAttributeSnapshot original = element.CaptureAttribute("ry");

        //Act
        element.TrySetAnimationValue("ry", "9");
        element.RestoreAttribute(original);

        //Assert
        Unit(element, "ry").Value.Should().Be(4f);
        Unit(element, "rx").Value.Should().Be(4f);
        element.TryGetAttribute("ry", out _).Should().BeFalse();
    }

    [Fact]
    public void Restore_puts_back_the_same_instance_of_a_presentation_attribute()
    {
        //Arrange
        var element = (SvgCircle)Element("circle");
        SvgPaintServer fill = element.Fill;
        SvgAttributeSnapshot original = element.CaptureAttribute("fill");

        //Act
        element.TrySetAnimationValue("fill", "#00ff00");
        element.RestoreAttribute(original);

        //Assert
        element.Fill.Should().BeSameAs(fill);
    }

    [Fact]
    public void Restore_removes_a_presentation_attribute_the_element_did_not_set()
    {
        //Arrange
        SvgElement element = Element("rect");
        SvgAttributeSnapshot original = element.CaptureAttribute("stroke");

        //Act
        element.TrySetAnimationValue("stroke", "#0000ff");
        bool whileAnimated = element.TryGetAttribute("stroke", out _);
        element.RestoreAttribute(original);

        //Assert
        whileAnimated.Should().BeTrue();
        element.TryGetAttribute("stroke", out _).Should().BeFalse();
    }

    [Fact]
    public void Apply_redraws_the_documents_geometry_once_an_override_of_it_ends()
    {
        //Arrange - a document with an animation, so that the runner exists; the frames below set
        //  the circle's radius directly, as an override of its geometry would
        const string markup =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"200\">"
            + "<circle id=\"c\" cx=\"100\" cy=\"100\" r=\"10\" fill=\"red\">"
            + "<animate attributeName=\"opacity\" from=\"0\" to=\"1\" dur=\"1s\"/></circle></svg>";
        SvgDocumentReading reading = SvgAnimationReader.Read(markup, false);
        SvgDocument document = SvgDocument.FromSvg<SvgDocument>(reading.PreparedMarkup);
        var warnings = new List<string>();
        SvgDocumentAnimation animation = SvgDocumentAnimation.Create(reading, document,
            new ImagingSvgAssetLoader(new SvgFontRegistry()), (kind, message) => warnings.Add(message));
        float Width() => animation.Scene.Traverse().First(n => n.ElementId == "c").TransformedBounds.Width;
        float before = Width();

        //Act
        animation.Apply(new Dictionary<string, Dictionary<string, string>> { ["c"] = new Dictionary<string, string> { ["r"] = "40" } });
        float overridden = Width();
        animation.Apply(new Dictionary<string, Dictionary<string, string>>());
        float after = Width();

        //Assert
        warnings.Should().BeEmpty();
        before.Should().BeApproximately(20f, 0.01f);
        overridden.Should().BeApproximately(80f, 0.01f);
        after.Should().BeApproximately(20f, 0.01f);
    }
}
