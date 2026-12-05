using System;
using System.IO;
using System.Reflection;
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
using CodeBrix.Imaging.Drawing.TestSupport;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// The NoSkia package's obsolete earlier name of <see cref="SvgFontRegistry"/>: code written
/// against it must keep compiling (with an obsolete warning) and behave exactly as before. This
/// is the one place the repository uses the old name, on purpose.
/// </summary>
public class NoSkiaFontRegistryTests
{
    private const string Svg = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""320"" height=""120"">
  <text x=""10"" y=""80"" font-family=""Body"" font-size=""48"">Old name</text>
</svg>";

#pragma warning disable CS0618 //Deliberately the obsolete name: it must still compile and work
    [Fact]
    public void The_obsolete_name_still_compiles_registers_fonts_and_reaches_the_documents_registry()
    {
        //Arrange
        var standalone = new NoSkiaFontRegistry();
        using var oldStyle = new DrawingSvg();
        using var newStyle = new DrawingSvg();

        //Act
        string name = standalone.RegisterFont(SvgTestAssets.TestFontPath);
        SvgFontRegistry asNewName = standalone;
        NoSkiaFontRegistry documentFonts = oldStyle.Fonts;
        documentFonts.RegisterFont(File.ReadAllBytes(SvgTestAssets.TestFontPath), "Body");
        oldStyle.FromSvg(Svg);
        newStyle.Fonts.RegisterFont(File.ReadAllBytes(SvgTestAssets.TestFontPath), "Body");
        newStyle.FromSvg(Svg);

        //Assert - one registry under two names; the document draws exactly as with the new name
        name.Should().Be("Open Sans");
        standalone.Count.Should().Be(1);
        asNewName.GetRegisteredFamilyNames().Should().Equal(standalone.GetRegisteredFamilyNames());
        oldStyle.Fonts.GetRegisteredFamilyNames().Should().Equal("Body");
        documentFonts.Equals(oldStyle.Fonts).Should().BeTrue();
        documentFonts.TryGetFontData("Body", out byte[] data, out _).Should().BeTrue();
        data.Should().Equal(File.ReadAllBytes(SvgTestAssets.TestFontPath));
        oldStyle.RasterizeToPng().Should().Equal(newStyle.RasterizeToPng());
        ((NoSkiaFontRegistry)(SvgFontRegistry)null).Should().BeNull();
    }
#pragma warning restore CS0618

    [Fact]
    public void The_obsolete_name_is_marked_as_a_warning_pointing_at_the_new_one()
    {
        //Act
        ObsoleteAttribute obsolete = Type.GetType("CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering.NoSkiaFontRegistry, CodeBrix.Imaging.Drawing.NoSkia.Svg")
            .GetCustomAttribute<ObsoleteAttribute>();

        //Assert
        obsolete.Should().NotBeNull();
        obsolete.Message.Should().Be("Use SvgFontRegistry.");
        obsolete.IsError.Should().BeFalse();
    }
}
