using System;
using System.IO;
using System.Linq;
using CodeBrix.Imaging.Fonts;
using CodeBrix.Imaging.Drawing.TestSupport;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.Svg;
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers the registry's second job. Its first is supplying typefaces for rendering; its
/// second is handing the font file itself back, so a consumer that re-emits a picture into a
/// container with its own font support - a PDF writer embedding the face behind a text run -
/// can embed the very bytes the outlines were measured from. Resolution follows exactly the
/// rules rendering follows, fallback included, or the embedded face would not be the face
/// that was drawn.
/// </summary>
public class SvgFontRegistryTests
{
    private const string TestFontFamily = "Open Sans";

    private static byte[] TestFontBytes => File.ReadAllBytes(SvgTestAssets.TestFontPath);

    [Fact]
    public void A_font_registered_from_a_file_hands_that_file_back()
    {
        //Arrange
        var registry = new SvgFontRegistry();
        registry.RegisterFont(SvgTestAssets.TestFontPath).Should().Be(TestFontFamily);

        //Act
        bool found = registry.TryGetFontData(TestFontFamily, out byte[] data, out string resolvedFamilyName);

        //Assert
        found.Should().BeTrue();
        data.Should().Equal(TestFontBytes);
        resolvedFamilyName.Should().Be(TestFontFamily);
    }

    [Fact]
    public void A_font_registered_from_bytes_or_a_stream_hands_the_same_bytes_back()
    {
        //Arrange
        byte[] expected = TestFontBytes;
        var fromBytes = new SvgFontRegistry();
        var fromStream = new SvgFontRegistry();
        fromBytes.RegisterFont(expected);
        using (FileStream stream = File.OpenRead(SvgTestAssets.TestFontPath))
        {
            fromStream.RegisterFont(stream);
        }

        //Act
        fromBytes.TryGetFontData(TestFontFamily, out byte[] bytesData, out _).Should().BeTrue();
        fromStream.TryGetFontData(TestFontFamily, out byte[] streamData, out _).Should().BeTrue();

        //Assert
        bytesData.Should().Equal(expected);
        streamData.Should().Equal(expected);
    }

    [Fact]
    public void An_unregistered_family_resolves_to_the_fallback_rendering_would_use()
    {
        //Arrange
        var registry = new SvgFontRegistry();
        registry.RegisterFont(SvgTestAssets.TestFontPath);

        //Act - rendering falls back to the first registered font, and so does this
        bool found = registry.TryGetFontData("Nothing Like This", out byte[] data, out string resolvedFamilyName);

        //Assert
        found.Should().BeTrue();
        data.Should().Equal(TestFontBytes);
        resolvedFamilyName.Should().Be(TestFontFamily);
    }

    [Fact]
    public void A_css_family_list_resolves_candidate_by_candidate()
    {
        //Arrange
        var registry = new SvgFontRegistry();
        registry.RegisterFont(SvgTestAssets.TestFontPath);

        //Act
        bool found = registry.TryGetFontData(
            "Nonexistent, 'Open Sans', sans-serif", out byte[] data, out string resolvedFamilyName);

        //Assert
        found.Should().BeTrue();
        data.Should().Equal(TestFontBytes);
        resolvedFamilyName.Should().Be(TestFontFamily);
    }

    [Fact]
    public void An_override_name_resolves_to_the_font_it_was_registered_for()
    {
        //Arrange
        var registry = new SvgFontRegistry();
        registry.RegisterFont(SvgTestAssets.TestFontPath, "Document Body").Should().Be("Document Body");

        //Act
        bool found = registry.TryGetFontData("Document Body", out byte[] data, out string resolvedFamilyName);

        //Assert - the override is how the document asks for it; the embedded name is what
        //  the outlines were measured under, which is what a text command records
        found.Should().BeTrue();
        data.Should().Equal(TestFontBytes);
        resolvedFamilyName.Should().Be(TestFontFamily);
    }

    [Fact]
    public void An_empty_registry_resolves_nothing()
    {
        //Arrange
        var registry = new SvgFontRegistry();

        //Act
        bool found = registry.TryGetFontData(TestFontFamily, out byte[] data, out string resolvedFamilyName);

        //Assert
        found.Should().BeFalse();
        data.Should().BeNull();
        resolvedFamilyName.Should().BeNull();
    }

    [Fact]
    public void The_bytes_handed_out_are_a_copy()
    {
        //Arrange
        var registry = new SvgFontRegistry();
        registry.RegisterFont(SvgTestAssets.TestFontPath);

        //Act - a caller that writes into what it was given must not corrupt the registry
        registry.TryGetFontData(TestFontFamily, out byte[] first, out _).Should().BeTrue();
        first[0] = 0xFF;
        registry.TryGetFontData(TestFontFamily, out byte[] second, out _).Should().BeTrue();

        //Assert
        second.Should().Equal(TestFontBytes);
    }

    [Fact]
    public void A_registered_font_is_still_matchable_and_countable()
    {
        //Arrange
        var registry = new SvgFontRegistry();

        //Act
        registry.RegisterFont(SvgTestAssets.TestFontPath, "Body");

        //Assert - registering through the retained buffer changed none of the old behavior
        registry.Count.Should().Be(1);
        registry.GetRegisteredFamilyNames().Should().Equal(new[] { "Body" });
        registry.TryFindFamily("Body", out CodeBrix.Imaging.Fonts.FontFamily byOverride).Should().BeTrue();
        byOverride.Name.Should().Be(TestFontFamily);
        registry.TryFindFamily(TestFontFamily, out CodeBrix.Imaging.Fonts.FontFamily byEmbedded).Should().BeTrue();
        byEmbedded.Name.Should().Be(TestFontFamily);
        registry.TryFindFamily("Nothing Like This", out _).Should().BeFalse();
    }

    //The first row holding any ink of a one-line SVG run in Roboto (whose box reaches 263 units
    //  above its ascender), drawn at 100 units: "a b", a no-break space, "c"
    private static int TopInkRow(bool legacy)
    {
        using var svg = new DrawingSvg();
        svg.Fonts.UseLegacyEmptyGlyphLayout = legacy;
        svg.Fonts.RegisterFont(Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts", "Roboto-Regular.ttf"));
        svg.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""400"" height=""200"" viewBox=""0 0 400 200"">
  <text x=""10"" y=""140"" font-family=""Roboto"" font-size=""100"">a b&#160;c</text>
</svg>").Should().BeTrue();
        using DrawingBitmap bitmap = svg.RasterizeToBitmap(1f);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 0) { return y; }
            }
        }
        return -1;
    }

    [Fact]
    public void UseLegacyEmptyGlyphLayout_is_off_by_default_and_reproduces_the_old_lowered_run()
    {
        //Arrange + Act
        int currentTop = TopInkRow(false);
        int legacyTop = TopInkRow(true);

        //Assert - the old rule lowers the run by the box's 263 units above the ascender (12.8 here)
        new SvgFontRegistry().UseLegacyEmptyGlyphLayout.Should().BeFalse();
        (legacyTop - currentTop).Should().BeInRange(12, 14);
    }

    [Fact]
    public void UseLegacyEmptyGlyphLayout_is_set_before_the_first_font()
    {
        //Arrange
        var registry = new SvgFontRegistry();
        registry.RegisterFont(SvgTestAssets.TestFontPath);

        //Act
        Action change = () => registry.UseLegacyEmptyGlyphLayout = true;
        Action same = () => registry.UseLegacyEmptyGlyphLayout = false;

        //Assert
        change.Should().Throw<InvalidOperationException>();
        same.Should().NotThrow();
    }

    private static string RobotoStatic => Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts", "Roboto-Regular.ttf");

    private static string RobotoVariable => Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts", "Roboto.ttf");

    //One line of Roboto text with the given attributes, rasterised with the fonts the action registers
    private static byte[] Text(Action<SvgFontRegistry> register, string attributes = "")
    {
        using var svg = new DrawingSvg();
        register(svg.Fonts);
        svg.FromSvg($@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""300"" height=""60"" viewBox=""0 0 300 60"">
  <text x=""10"" y=""45"" font-family=""Roboto"" font-size=""36"" {attributes}>Hamburg</text>
</svg>").Should().BeTrue();
        return svg.RasterizeToPng(1f);
    }

    [Fact]
    public void RegisterFont_replaces_a_face_of_the_same_family_weight_width_and_slope_and_reports_both_sources()
    {
        //Arrange - the static and the variable Roboto both declare "Roboto", weight 400, upright
        using var svg = new DrawingSvg();

        //Act
        svg.Fonts.RegisterFont(RobotoStatic);
        svg.Fonts.RegisterFont(RobotoVariable);
        svg.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""10"" height=""10""><rect width=""5"" height=""5""/></svg>").Should().BeTrue();

        //Assert - one face is left (the later file), and the replacement is reported where the
        //  document's warnings are read
        svg.Fonts.Count.Should().Be(1);
        svg.Fonts.Warnings.Should().HaveCount(1);
        svg.Fonts.Warnings[0].Should().Contain("Roboto.ttf").And.Contain("Roboto-Regular.ttf").And.Contain("replaces");
        svg.Fonts.TryGetFontData("Roboto", out byte[] data, out _).Should().BeTrue();
        data.Should().Equal(File.ReadAllBytes(RobotoVariable));
        svg.Warnings.Count(w => w.Kind == DrawingSvgWarningKind.FontReplaced).Should().Be(1);
        svg.Warnings.Single(w => w.Kind == DrawingSvgWarningKind.FontReplaced).Message.Should().Be(svg.Fonts.Warnings[0]);
    }

    [Fact]
    public void RegisterFont_the_same_file_under_a_second_name_adds_the_name_without_a_warning()
    {
        //Arrange
        var registry = new SvgFontRegistry();

        //Act
        registry.RegisterFont(SvgTestAssets.TestFontPath, "Body");
        registry.RegisterFont(SvgTestAssets.TestFontPath, "Heading");

        //Assert
        registry.Count.Should().Be(1);
        registry.Warnings.Should().BeEmpty();
        registry.GetRegisteredFamilyNames().Should().Equal(new[] { "Body", "Heading" });
        registry.TryFindFamily("Body", out _).Should().BeTrue();
        registry.TryFindFamily("Heading", out _).Should().BeTrue();
    }

    [Fact]
    public void Bold_text_finds_a_separately_registered_bold_face_of_its_family()
    {
        //Arrange - a static regular face and a fixed bold face (the variable file at wght 700) of
        //  one family, and the bold face alone
        Action<SvgFontRegistry> both = fonts =>
        {
            fonts.RegisterFont(RobotoStatic);
            fonts.RegisterFont(RobotoVariable, null, new[] { FontVariation.Weight(700f) });
        };
        Action<SvgFontRegistry> boldOnly = fonts => fonts.RegisterFont(RobotoVariable, null, new[] { FontVariation.Weight(700f) });
        Action<SvgFontRegistry> regularOnly = fonts => fonts.RegisterFont(RobotoStatic);

        //Act
        byte[] bold = Text(both, @"font-weight=""bold""");
        byte[] semiBold = Text(both, @"font-weight=""600""");
        byte[] medium = Text(both, @"font-weight=""500""");
        byte[] light = Text(both, @"font-weight=""300""");

        //Assert - CSS matching: 600 and 700 take the bold face; 500 and 300 the regular one
        bold.Should().Equal(Text(boldOnly));
        semiBold.Should().Equal(Text(boldOnly));
        medium.Should().Equal(Text(regularOnly));
        light.Should().Equal(Text(regularOnly));
        bold.SequenceEqual(medium).Should().BeFalse();
    }

    [Fact]
    public void A_variable_font_without_axis_values_serves_the_weight_width_and_slope_svg_text_asks_for()
    {
        //Arrange
        Action<SvgFontRegistry> variable = fonts => fonts.RegisterFont(RobotoVariable);
        Action<SvgFontRegistry> at700 = fonts => fonts.RegisterFont(RobotoVariable, null, new[] { FontVariation.Weight(700f) });
        Action<SvgFontRegistry> at300 = fonts => fonts.RegisterFont(RobotoVariable, null, new[] { FontVariation.Weight(300f) });
        Action<SvgFontRegistry> condensed = fonts => fonts.RegisterFont(RobotoVariable, null, new[] { FontVariation.Width(75f) });

        //Act
        byte[] plain = Text(variable);
        byte[] bold = Text(variable, @"font-weight=""700""");
        byte[] light = Text(variable, @"font-weight=""300""");
        byte[] narrow = Text(variable, @"font-stretch=""condensed""");
        byte[] heaviest = Text(variable, @"font-weight=""900""");

        //Assert - the requested instance, exactly as if that instance had been registered; the
        //  default request draws the default instance itself
        bold.Should().Equal(Text(at700));
        light.Should().Equal(Text(at300));
        narrow.Should().Equal(Text(condensed));
        plain.Should().Equal(Text(fonts => fonts.RegisterFont(RobotoVariable, null, Array.Empty<FontVariation>())));
        plain.SequenceEqual(bold).Should().BeFalse();
        heaviest.SequenceEqual(bold).Should().BeFalse();
    }

    [Fact]
    public void UseLegacyVariableFontInstances_draws_the_default_instance_whatever_the_text_asks_for()
    {
        //Arrange
        Action<SvgFontRegistry> legacy = fonts =>
        {
            fonts.UseLegacyVariableFontInstances = true;
            fonts.RegisterFont(RobotoVariable);
        };

        //Act
        byte[] plain = Text(legacy);
        byte[] bold = Text(legacy, @"font-weight=""700""");

        //Assert
        new SvgFontRegistry().UseLegacyVariableFontInstances.Should().BeFalse();
        bold.Should().Equal(plain);
        Text(fonts => fonts.RegisterFont(RobotoVariable), @"font-weight=""700""").SequenceEqual(plain).Should().BeFalse();
    }

    [Fact]
    public void RegisterFont_with_axis_values_checks_them_and_lists_the_axes()
    {
        //Arrange
        var registry = new SvgFontRegistry();

        //Act
        Action outside = () => registry.RegisterFont(RobotoVariable, null, new[] { FontVariation.Weight(1200f) });
        Action notVariable = () => registry.RegisterFont(SvgTestAssets.TestFontPath, null, new[] { FontVariation.Weight(700f) });
        registry.RegisterFont(File.ReadAllBytes(RobotoVariable), "Roboto Bold", new[] { FontVariation.Weight(700f) });

        //Assert
        outside.Should().Throw<ArgumentException>().WithMessage("*outside the font's 'wght' axis, which runs from 100 to 900*");
        notVariable.Should().Throw<ArgumentException>().WithMessage("*not a variable font*");
        registry.Count.Should().Be(1);
        registry.GetVariationAxes("Roboto Bold").Select(a => a.Tag).Should().Equal(new[] { "wght", "wdth" });
        registry.GetVariations("Roboto Bold").Should().Equal(new[] { FontVariation.Weight(700f) });
        registry.GetNamedInstances("Roboto Bold").Should().NotBeEmpty();
        Action unknown = () => registry.GetVariationAxes("Nothing");
        unknown.Should().Throw<ArgumentException>();
    }
}
