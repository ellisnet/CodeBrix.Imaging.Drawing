using System.IO;
using System.Linq;
using CodeBrix.Imaging.Drawing.TestSupport;
using SilverAssertions;
using Xunit;
using ShimPaint = CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp.SKPaint;
using ShimRect = CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp.SKRect;
using ShimTypeface = CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp.SKTypeface;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers what the SVG text code asks of the registered fonts: the exact width of a text, and which font each
/// part of a text is drawn with.
/// </summary>
public class ImagingSvgAssetLoaderTests
{
    //Roboto first; Open Sans has the letter o with an ogonek (U+01EB), which this Roboto lacks. Both have the acute
    //  accent (U+0301), neither has a joiner
    private static ImagingSvgAssetLoader CreateLoader()
    {
        var fonts = new SvgFontRegistry();
        fonts.RegisterFont(Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts", "Roboto-Regular.ttf"));
        fonts.RegisterFont(SvgTestAssets.TestFontPath);
        return new ImagingSvgAssetLoader(fonts);
    }

    private static ShimPaint Paint(string family, float size) => new ShimPaint
    {
        TextSize = size,
        Typeface = ShimTypeface.FromFamilyName(family, default, default, default),
    };

    private static float Measure(string text, float size, string family = "Open Sans")
    {
        var bounds = default(ShimRect);
        return CreateLoader().MeasureText(text, Paint(family, size), ref bounds);
    }

    private static float Kerning(string first, string second, float size)
        => Measure(first + second, size, "Roboto") - Measure(first, size, "Roboto") - Measure(second, size, "Roboto");

    [Theory]
    [InlineData("Al")]
    [InlineData("its start")]
    [InlineData("AVAVA")]
    [InlineData("two  spaces ")]
    public void The_width_of_a_text_is_not_rounded(string text)
    {
        //Arrange + Act - a text a hundred times as large is a hundred times as wide
        float width = Measure(text, 16f);
        float large = Measure(text, 1600f);

        //Assert
        width.Should().BeGreaterThan(0f);
        width.Should().BeApproximately(large / 100f, 0.01f);
    }

    [Theory]
    [InlineData("A", "V")]
    [InlineData("T", "o")]
    public void The_width_of_a_pair_shows_its_kerning(string first, string second)
    {
        //Arrange + Act
        float kerning = Kerning(first, second, 16f);
        float large = Kerning(first, second, 1600f);

        //Assert
        large.Should().BeLessThan(0f);
        kerning.Should().BeApproximately(large / 100f, 0.01f);
    }

    [Theory]
    [InlineData("a\u200Db")]
    [InlineData("a\u200Cb")]
    [InlineData("ab\uFE0F")]
    public void A_joiner_has_no_width(string text)
    {
        //Arrange + Act + Assert
        Measure(text, 16f).Should().BeApproximately(Measure("ab", 16f), 0.01f);
    }

    [Theory]
    //a mark that the font of the run has as well
    [InlineData("\u01EB\u0301")]
    //joiners after, between and in front of letters
    [InlineData("\u01EB\u200D")]
    [InlineData("\u01EB\u200D\u01EB")]
    [InlineData("\u01EB\u200C\u01EB")]
    [InlineData("\u200D\u01EB")]
    [InlineData("\u01EB\uFE0F")]
    public void A_mark_and_a_joiner_are_in_the_font_of_their_letter(string text)
    {
        //Arrange + Act
        var spans = CreateLoader().FindTypefaces(text, Paint("Roboto", 16f));

        //Assert
        spans.Select(span => span.Text).Should().Equal(new[] { text });
        spans[0].Typeface.FamilyName.Should().Be("Open Sans");
    }

    [Fact]
    public void Letters_are_in_the_first_font_that_has_them()
    {
        //Arrange + Act
        var spans = CreateLoader().FindTypefaces("a\u01EBa\u0301", Paint("Roboto", 16f));

        //Assert
        spans.Select(span => span.Text).Should().Equal(new[] { "a", "\u01EB", "a\u0301" });
        spans.Select(span => span.Typeface.FamilyName).Should().Equal(new[] { "Roboto", "Open Sans", "Roboto" });
    }
}
