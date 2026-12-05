using System;
using System.Linq;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// The filter primitives both packages evaluate with shared managed code (feTile, feMorphology,
/// feDisplacementMap, feConvolveMatrix, feTurbulence, feDiffuseLighting, feSpecularLighting) as
/// documents use them: results feeding other primitives, primitive subregions, the
/// color-interpolation-filters of the lighting colour, and filtered content under a translation.
/// Linked into both suites.
/// </summary>
public class DrawingSvgFilterPrimitivesTests
{
    private static Image<Rgba32> Render(string markup, float scale = 1f)
    {
        using var svg = new DrawingSvg();
        svg.FromSvg(markup).Should().BeTrue();
        return Image.Load<Rgba32>(svg.RasterizeToPng(scale));
    }

    private static string Document(string defs, string body, int width = 100, int height = 100)
        => $@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""{width}"" height=""{height}"" viewBox=""0 0 {width} {height}"">
  <defs>{defs}</defs>
  {body}
</svg>";

    [Fact]
    public void A_dilated_result_feeds_a_composite_that_keeps_only_the_ring()
    {
        //Arrange - dilate by 5, then cut the original shape out: a 5-unit outline is left
        string markup = Document(
            @"<filter id=""f"" x=""-50%"" y=""-50%"" width=""200%"" height=""200%"">
                <feMorphology operator=""dilate"" radius=""5"" result=""fat""/>
                <feComposite in=""fat"" in2=""SourceGraphic"" operator=""out""/>
              </filter>",
            @"<rect x=""30"" y=""30"" width=""40"" height=""40"" fill=""#0000ff"" filter=""url(#f)""/>");

        //Act
        using Image<Rgba32> image = Render(markup);

        //Assert
        image[50, 50].A.Should().Be(0);
        image[27, 50].Should().Be(new Rgba32(0, 0, 255, 255));
        image[50, 73].Should().Be(new Rgba32(0, 0, 255, 255));
        image[20, 50].A.Should().Be(0);
    }

    [Fact]
    public void Turbulence_fills_its_primitive_subregion_and_nothing_else()
    {
        //Arrange
        string markup = Document(
            @"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100"">
                <feTurbulence type=""fractalNoise"" baseFrequency=""0.1"" x=""20"" y=""30"" width=""40"" height=""20""/>
              </filter>",
            @"<rect width=""100"" height=""100"" fill=""#000"" filter=""url(#f)""/>");

        //Act
        using Image<Rgba32> image = Render(markup);

        //Assert - fractal noise sits around mid grey and half alpha inside, nothing outside
        image[40, 40].A.Should().BeGreaterThan((byte)0);
        image[10, 10].A.Should().Be(0);
        image[70, 40].A.Should().Be(0);
        image[40, 60].A.Should().Be(0);
    }

    [Theory]
    [InlineData("sRGB", 64, 64)]
    [InlineData("linearRGB", 85, 100)]
    public void Lighting_color_is_used_in_the_primitive_colour_space(string space, int low, int high)
    {
        //Arrange - a flat surface lit from straight above: colour = kd * lighting-color. In sRGB that is
        //  0.5 * 128 = 64; in linearRGB the colour (128) is first linear (55), halved, and the result is
        //  converted back to sRGB at the end of the filter (about 92)
        string markup = Document(
            $@"<filter id=""f"" color-interpolation-filters=""{space}"">
                <feDiffuseLighting diffuseConstant=""0.5"" lighting-color=""#808080""><feDistantLight azimuth=""0"" elevation=""90""/></feDiffuseLighting>
              </filter>",
            @"<rect x=""10"" y=""10"" width=""80"" height=""80"" fill=""#000"" filter=""url(#f)""/>");

        //Act
        using Image<Rgba32> image = Render(markup);

        //Assert
        Rgba32 pixel = image[50, 50];
        pixel.A.Should().Be(255);
        ((int)pixel.R).Should().BeInRange(low - 1, high);
        pixel.G.Should().Be(pixel.R);
    }

    [Fact]
    public void A_filtered_element_under_a_translation_is_drawn_where_it_is()
    {
        //Arrange - the same lit, dilated drawing, once in place and once moved by (40, 30)
        const string defs = @"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""60"" height=""60"">
            <feMorphology operator=""dilate"" radius=""2"" result=""fat""/>
            <feDiffuseLighting in=""fat"" surfaceScale=""3""><fePointLight x=""10"" y=""10"" z=""30""/></feDiffuseLighting>
            <feComposite in2=""fat"" operator=""in""/>
          </filter>";
        const string shape = @"<circle cx=""30"" cy=""30"" r=""15"" fill=""#000"" filter=""url(#f)""/>";
        string placed = Document(defs, shape, 120, 100);
        string moved = Document(defs, @"<g transform=""translate(40 30)"">" + shape + "</g>", 120, 100);

        //Act
        using Image<Rgba32> a = Render(placed, 2f);
        using Image<Rgba32> b = Render(moved, 2f);

        //Assert - every pixel of the first drawing is found 80 / 60 device pixels further on
        int worst = 0;
        for (int y = 0; y < 120; y++)
        {
            for (int x = 0; x < 120; x++)
            {
                Rgba32 p = a[x, y], q = b[x + 80, y + 60];
                worst = Math.Max(worst, Math.Max(Math.Max(Math.Abs(p.R - q.R), Math.Abs(p.G - q.G)),
                    Math.Max(Math.Abs(p.B - q.B), Math.Abs(p.A - q.A))));
            }
        }
        worst.Should().BeLessThanOrEqualTo(2);
    }

    [Fact]
    public void A_tile_repeats_its_input_subregion_across_the_filter_region()
    {
        //Arrange - a 10 x 10 cell: red square in its top-left quarter
        string markup = Document(
            @"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100"">
                <feFlood flood-color=""#ff0000"" x=""0"" y=""0"" width=""5"" height=""5"" result=""dot""/>
                <feOffset in=""dot"" x=""0"" y=""0"" width=""10"" height=""10"" result=""cell""/>
                <feTile in=""cell""/>
              </filter>",
            @"<rect width=""100"" height=""100"" fill=""#000"" filter=""url(#f)""/>");

        //Act
        using Image<Rgba32> image = Render(markup);

        //Assert
        image[2, 2].Should().Be(new Rgba32(255, 0, 0, 255));
        image[72, 92].Should().Be(new Rgba32(255, 0, 0, 255));
        image[77, 92].A.Should().Be(0);
        image[72, 97].A.Should().Be(0);
    }

    [Fact]
    public void Morphology_with_one_zero_radius_works_along_the_other_axis()
    {
        //Arrange - radius "6 0" erodes only horizontally (what browsers do)
        string markup = Document(
            @"<filter id=""f""><feMorphology operator=""erode"" radius=""6 0""/></filter>",
            @"<rect x=""20"" y=""20"" width=""60"" height=""60"" fill=""#00ff00"" filter=""url(#f)""/>");

        //Act
        using Image<Rgba32> image = Render(markup);

        //Assert
        image[22, 50].A.Should().Be(0);
        image[30, 50].A.Should().Be(255);
        image[50, 21].A.Should().Be(255);
    }

    [Fact]
    public void DrawnBounds_of_a_turbulence_filter_reach_the_filter_region()
    {
        //Arrange - a 10 x 10 square whose filter paints noise over a 60 x 40 region
        using var svg = new DrawingSvg();
        svg.FromSvg(Document(
            @"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""20"" y=""30"" width=""60"" height=""40"">
                <feTurbulence baseFrequency=""0.1""/>
              </filter>",
            @"<rect x=""45"" y=""45"" width=""10"" height=""10"" fill=""#000"" filter=""url(#f)""/>")).Should().BeTrue();

        //Act
        RectangleF? drawn = svg.DrawnBounds;

        //Assert
        drawn.Should().Be(new RectangleF(20, 30, 60, 40));
    }

    [Theory]
    [InlineData(0.5f, 1f, 1)]
    [InlineData(1.5f, 1f, 2)]
    [InlineData(0.25f, 1f, 0)]
    [InlineData(0.25f, 2f, 1)]
    [InlineData(0.75f, 2f, 2)]
    public void A_fractional_morphology_radius_is_kept_and_rounded_at_device_scale(float radius, float scale, int pixels)
    {
        //Arrange - a square from 40 to 60 units, dilated by a radius in user units
        string markup = Document(
            $@"<filter id=""f"" x=""-50%"" y=""-50%"" width=""200%"" height=""200%"">
                <feMorphology operator=""dilate"" radius=""{radius.ToString(System.Globalization.CultureInfo.InvariantCulture)}""/>
              </filter>",
            @"<rect x=""40"" y=""40"" width=""20"" height=""20"" fill=""#0000ff"" filter=""url(#f)""/>");
        int edge = (int)(40 * scale);

        //Act
        using Image<Rgba32> image = Render(markup, scale);

        //Assert - the square grows by the radius rounded in device pixels
        int middle = (int)(50 * scale);
        image[edge - pixels, middle].Should().Be(new Rgba32(0, 0, 255, 255));
        image[edge - pixels - 1, middle].A.Should().Be(0);
    }

    [Theory]
    [InlineData("feConvolveMatrix order=\"3\" kernelMatrix=\"0 0 0 0 1 0 0 0 0\"", "", false)]
    [InlineData("feConvolveMatrix order=\"3\" kernelMatrix=\"0 0 0 0 1 0 0 0 0\"", " kernelUnitLength=\"2\"", true)]
    [InlineData("feConvolveMatrix order=\"3\" kernelMatrix=\"0 0 0 0 1 0 0 0 0\"", " kernelUnitLength=\"0\"", false)]
    [InlineData("feDiffuseLighting", "", false)]
    [InlineData("feDiffuseLighting", " kernelUnitLength=\"1.5 2\"", true)]
    [InlineData("feDiffuseLighting", " kernelUnitLength=\"-1\"", false)]
    public void Kernel_unit_length_is_reported_as_ignored_only_when_the_primitive_gives_a_valid_one(string primitive, string attribute,
        bool reported)
    {
        //Arrange - an invalid kernelUnitLength counts as unspecified (the compiler drops it)
        string element = primitive.StartsWith("feDiffuseLighting", StringComparison.Ordinal)
            ? $@"<feDiffuseLighting{attribute}><feDistantLight azimuth=""45"" elevation=""45""/></feDiffuseLighting>"
            : $@"<{primitive}{attribute}/>";
        string markup = Document(
            $@"<filter id=""f"">{element}</filter>",
            @"<rect x=""20"" y=""20"" width=""60"" height=""60"" fill=""#0000ff"" filter=""url(#f)""/>");
        using var svg = new DrawingSvg();
        svg.FromSvg(markup).Should().BeTrue();

        //Act
        svg.RasterizeToPng(1f);

        //Assert
        svg.Warnings.Any(w => w.Kind == DrawingSvgWarningKind.FilterAttributeIgnored).Should().Be(reported);
    }
}
