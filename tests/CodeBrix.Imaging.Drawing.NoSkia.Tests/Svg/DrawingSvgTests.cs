using System;
using System.IO;
using System.Text;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.SvgParse;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers the renderer facade itself: what a load reports, what it exposes afterwards, that
/// replaying onto a caller's canvas honors the transform already on it, and the lifetime
/// guarantee - a picture handed out keeps working, text included, after the renderer that
/// produced it has been disposed.
/// </summary>
public class DrawingSvgTests
{
    private const string TextMarkup =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""200"" height=""60"" viewBox=""0 0 200 60"">
  <rect x=""0"" y=""0"" width=""200"" height=""60"" fill=""#fefbf3""/>
  <text x=""10"" y=""40"" font-family=""Open Sans"" font-size=""24"" fill=""#204060"">Hello</text>
</svg>";

    private static DrawingBitmap Render(DrawingRect bounds, Action<DrawingCanvas> draw)
    {
        var bitmap = new DrawingBitmap(new DrawingImageInfo(
            (int)MathF.Ceiling(bounds.Width), (int)MathF.Ceiling(bounds.Height),
            DrawingColorType.Rgba8888, DrawingAlphaType.Premul));
        using var canvas = new DrawingCanvas(bitmap);
        canvas.Translate(-bounds.Left, -bounds.Top);
        draw(canvas);
        return bitmap;
    }

    [Fact]
    public void A_new_renderer_has_loaded_nothing()
    {
        //Arrange + Act
        using var svg = new DrawingSvg();

        //Assert
        svg.IsLoaded.Should().BeFalse();
        svg.Picture.Should().BeNull();
        svg.Scene.Should().BeNull();
        svg.Bounds.Should().Be(DrawingRect.Empty);
        svg.DeclaredWidth.Should().Be(SvgUnit.None);
        svg.DeclaredHeight.Should().Be(SvgUnit.None);
        svg.Warnings.Should().BeEmpty();
        svg.TextEmission.Should().Be(DrawingSvgTextEmission.Runs);
    }

    [Fact]
    public void Loading_from_a_stream_a_file_and_markup_all_report_the_same_document()
    {
        //Arrange
        string path = SvgTestAssets.GetSvgPath("basic-shapes");
        string markup = File.ReadAllText(path);

        //Act
        using var fromPath = new DrawingSvg();
        using var fromStream = new DrawingSvg();
        using var fromMarkup = new DrawingSvg();
        using FileStream stream = File.OpenRead(path);

        //Assert
        fromPath.Load(path).Should().BeTrue();
        fromStream.Load(stream).Should().BeTrue();
        fromMarkup.FromSvg(markup).Should().BeTrue();
        fromStream.Bounds.Should().Be(fromPath.Bounds);
        fromMarkup.Bounds.Should().Be(fromPath.Bounds);
        fromPath.Scene.Should().NotBeNull();
    }

    [Fact]
    public void A_load_that_fails_leaves_the_renderer_empty()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.Load(SvgTestAssets.GetSvgPath("basic-shapes")).Should().BeTrue();

        //Act
        svg.FromSvg("<not-svg/>").Should().BeFalse();

        //Assert - the previous document is gone rather than silently still in place
        svg.IsLoaded.Should().BeFalse();
        svg.Picture.Should().BeNull();
        svg.Scene.Should().BeNull();
        svg.Bounds.Should().Be(DrawingRect.Empty);
    }

    [Fact]
    public void A_missing_argument_is_refused_rather_than_treated_as_an_empty_document()
    {
        //Arrange
        using var svg = new DrawingSvg();

        //Act + Assert
        Assert.Throws<ArgumentNullException>(() => svg.Load((Stream)null));
        Assert.Throws<ArgumentException>(() => svg.Load((string)null));
        Assert.Throws<ArgumentException>(() => svg.FromSvg("   "));
        Assert.Throws<InvalidOperationException>(() => svg.Render(
            new DrawingCanvas(new DrawingBitmap(new DrawingImageInfo(
                4, 4, DrawingColorType.Rgba8888, DrawingAlphaType.Premul)))));
        Assert.Throws<InvalidOperationException>(() => svg.RasterizeToBitmap());
    }

    [Fact]
    public void Rendering_honors_the_transform_the_canvas_already_carries()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        svg.FromSvg(TextMarkup).Should().BeTrue();

        //Act - the same document at scale 2, once through the renderer's own rasterizer and
        //  once by replaying onto a canvas that was already scaled
        using DrawingBitmap rasterized = svg.RasterizeToBitmap(2f);
        var bitmap = new DrawingBitmap(new DrawingImageInfo(
            rasterized.Width, rasterized.Height, DrawingColorType.Rgba8888, DrawingAlphaType.Premul));
        using (var canvas = new DrawingCanvas(bitmap))
        {
            canvas.Scale(2f);
            svg.Render(canvas);
        }

        //Assert
        using (bitmap)
        {
            bitmap.Bytes.Should().Equal(rasterized.Bytes);
        }
        Assert.Throws<ArgumentNullException>(() => svg.Render(null));
    }

    [Fact]
    public void A_picture_keeps_drawing_its_text_after_the_renderer_is_disposed()
    {
        //Arrange
        var svg = new DrawingSvg();
        svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        svg.FromSvg(TextMarkup).Should().BeTrue();
        DrawingPicture picture = svg.Picture;
        DrawingSvgScene scene = svg.Scene;
        DrawingRect bounds = svg.Bounds;
        using DrawingBitmap before = Render(bounds, canvas => canvas.DrawPicture(picture));

        //Act
        svg.Dispose();
        using DrawingBitmap after = Render(bounds, canvas => canvas.DrawPicture(picture));

        //Assert - the outliner the text commands carry holds the font registry itself, so
        //  disposal takes nothing away from a picture the caller is already holding
        after.Bytes.Should().Equal(before.Bytes);
        scene.Root.Should().NotBeNull();
        scene.Traverse().Should().NotBeEmpty();
        svg.Picture.Should().BeSameAs(picture);
    }

    [Fact]
    public void A_reload_replaces_the_picture_and_the_scene()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.Load(SvgTestAssets.GetSvgPath("basic-shapes")).Should().BeTrue();
        DrawingPicture first = svg.Picture;
        DrawingSvgScene firstScene = svg.Scene;

        //Act
        svg.Load(SvgTestAssets.GetSvgPath("paths-curves")).Should().BeTrue();

        //Assert
        svg.Picture.Should().NotBeSameAs(first);
        svg.Scene.Should().NotBeSameAs(firstScene);
    }

    [Fact]
    public void Rasterizing_needs_a_positive_scale()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.Load(SvgTestAssets.GetSvgPath("basic-shapes")).Should().BeTrue();

        //Act + Assert
        Assert.Throws<ArgumentOutOfRangeException>(() => svg.RasterizeToBitmap(0f));
        Assert.Throws<ArgumentOutOfRangeException>(() => svg.RasterizeToBitmap(-1f));
    }

    [Fact]
    public void A_background_color_is_painted_behind_the_document()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""20"" height=""20"" viewBox=""0 0 20 20"">
  <rect x=""5"" y=""5"" width=""10"" height=""10"" fill=""#ff0000""/>
</svg>").Should().BeTrue();

        //Act
        using DrawingBitmap bitmap = svg.RasterizeToBitmap(1f, DrawingColors.White);

        //Assert
        bitmap.GetPixel(0, 0).Should().Be(DrawingColors.White);
        bitmap.GetPixel(10, 10).Should().Be(new DrawingColor(255, 0, 0, 255));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void A_filtered_element_under_a_translation_is_drawn_where_it_is(float scale)
    {
        //Arrange - the filter's SourceGraphic reaches the evaluator as a picture input, which
        //  must be replayed under the layer's translation, not just its scale
        using var svg = new DrawingSvg();
        svg.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""100"" height=""100"" viewBox=""0 0 100 100"">
  <defs><filter id=""g"" x=""-50%"" y=""-50%"" width=""200%"" height=""200%""><feGaussianBlur stdDeviation=""2""/></filter></defs>
  <g transform=""translate(0 40)""><circle cx=""50"" cy=""30"" r=""15"" fill=""#ff0000"" filter=""url(#g)""/></g>
</svg>").Should().BeTrue();

        //Act
        using DrawingBitmap bitmap = svg.RasterizeToBitmap(scale);

        //Assert
        bitmap.GetPixel((int)(50 * scale), (int)(70 * scale)).Alpha.Should().Be(255);
        bitmap.GetPixel((int)(50 * scale), (int)(30 * scale)).Alpha.Should().Be(0);
    }

    [Fact]
    public void Png_bytes_are_a_png()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.Load(SvgTestAssets.GetSvgPath("basic-shapes")).Should().BeTrue();

        //Act
        byte[] png = svg.RasterizeToPng(1f);

        //Assert
        png.Should().NotBeEmpty();
        Encoding.ASCII.GetString(png, 1, 3).Should().Be("PNG");
    }

    [Theory]
    //positions on the child elements (large letters: between two pixels a small one has much less ink)
    [InlineData(
        @"<tspan x=""0"">I</tspan>I<tspan x=""40"">I</tspan>I<tspan x=""80"">I</tspan>",
        @"<tspan x=""0"">I</tspan><tspan x=""40"">I</tspan><tspan x=""80"">I</tspan>",
        @"style=""font-size: 32px""",
        5,
        3)]
    //a list of positions on the text element
    [InlineData(
        @"<tspan>I</tspan>I<tspan>I</tspan>I<tspan>I</tspan>",
        @"<tspan>I</tspan><tspan>I</tspan><tspan>I</tspan>",
        @"x=""0 20""",
        5,
        3)]
    //a length that the letters are spread over
    [InlineData(
        @"<tspan dx=""0"">I</tspan>I<tspan>I</tspan>I<tspan>I</tspan>",
        @"<tspan dx=""0"">I</tspan><tspan>I</tspan><tspan>I</tspan>",
        @"textLength=""80""",
        5,
        3)]
    public void Text_between_two_child_elements_is_drawn(string body, string bodyWithoutIt, string attributes, int letters, int lettersWithoutIt)
    {
        //Arrange
        const string Text = @"<text y=""50"" font-size=""16"" {0}>{1}</text>";

        //Act
        using DrawingBitmap bitmap = DrawText(string.Format(Text, attributes, body));
        using DrawingBitmap bitmapWithoutIt = DrawText(string.Format(Text, attributes, bodyWithoutIt));

        //Assert - every letter has about the same ink, so the letters between the elements add theirs
        double inkOfOne = CountInk(bitmapWithoutIt) / (double)lettersWithoutIt;
        inkOfOne.Should().BeGreaterThan(0);
        (CountInk(bitmap) / inkOfOne).Should().BeGreaterThan(letters - 0.75);
    }

    [Theory]
    //the space at the end of a child element stays when text follows it
    [InlineData(@"<text x=""5"" y=""50""><tspan>   Log   </tspan><tspan>in</tspan></text>")]
    [InlineData(@"<text x=""5"" y=""50""><tspan>Log </tspan>in</text>")]
    [InlineData(@"<text x=""5"" y=""50""><tspan>Log</tspan><tspan> </tspan><tspan>in</tspan></text>")]
    [InlineData(@"<text x=""5"" y=""50""><tspan><tspan>Log </tspan></tspan><tspan>in</tspan></text>")]
    [InlineData(@"<text><tspan x=""5"" y=""50"">   Log   </tspan><tspan>in</tspan></text>")]
    //and is one space with the white space that follows it
    [InlineData(@"<text x=""5"" y=""50""><tspan>Log </tspan> in</text>")]
    [InlineData(@"<text x=""5"" y=""50""><tspan>Log </tspan><tspan> in</tspan></text>")]
    [InlineData(@"<text x=""5"" y=""50""><tspan>   Log   </tspan>   <tspan>   in   </tspan>   </text>")]
    public void White_space_at_the_end_of_a_child_element_is_one_space_before_the_text_that_follows(string text)
    {
        //Arrange
        const string Group = @"<g font-size=""24"">{0}</g>";

        //Act
        using DrawingBitmap bitmap = DrawText(string.Format(Group, text));
        using DrawingBitmap oneSpace = DrawText(string.Format(Group, @"<text x=""5"" y=""50"">Log in</text>"));
        using DrawingBitmap noSpace = DrawText(string.Format(Group, @"<text x=""5"" y=""50"">Login</text>"));

        //Assert - as wide as "Log in", which is wider than "Login" by the space
        (int left, int right) = InkColumns(bitmap);
        (int Left, int Right) expected = InkColumns(oneSpace);
        (expected.Right - InkColumns(noSpace).Right).Should().BeGreaterThanOrEqualTo(4);
        left.Should().BeInRange(expected.Left - 1, expected.Left + 1);
        right.Should().BeInRange(expected.Right - 1, expected.Right + 1);
    }

    [Theory]
    //an element with a position or a shift of its own: the space before it, or at its start, stays
    [InlineData(@"<tspan>I </tspan><tspan dy=""5"">I</tspan>", @"<tspan>I </tspan><tspan dy=""5"">I</tspan>")]
    [InlineData(@"<tspan>I</tspan><tspan dy=""5""> I</tspan>", @"<tspan>I</tspan><tspan dy=""5""> I</tspan>")]
    [InlineData(@"I<tspan dx=""3""> I </tspan> I", @"I<tspan dx=""3""> I </tspan>I")]
    [InlineData(@"<tspan>I </tspan><tspan baseline-shift=""super""> I</tspan>", @"<tspan>I </tspan><tspan baseline-shift=""super"">I</tspan>")]
    [InlineData(@"<tspan>I </tspan><tspan y=""70"">I</tspan>", @"<tspan>I </tspan><tspan y=""70"">I</tspan>")]
    //the values of x belong to the characters that are left, a space among them
    [InlineData(@"<tspan>I</tspan><tspan x=""50""> I</tspan>", @"<tspan>I</tspan><tspan x=""50""> I</tspan>")]
    [InlineData(@"<tspan>I </tspan><tspan x=""50""> I</tspan>", @"<tspan>I </tspan><tspan x=""50"">I</tspan>")]
    [InlineData(@"<tspan dx=""0 0 9"">I </tspan> <tspan> I</tspan>", @"<tspan dx=""0 0 9"">I </tspan><tspan>I</tspan>")]
    //elements inside others, a links, elements that are empty or not drawn
    [InlineData(@"I <a><tspan>I</tspan></a>", @"I <a><tspan>I</tspan></a>")]
    [InlineData(@"<a>I </a><a> I</a>", @"<a>I </a><a>I</a>")]
    [InlineData(@"<tspan>I </tspan><tspan/><tspan> I</tspan>", @"<tspan>I </tspan><tspan/><tspan>I</tspan>")]
    [InlineData(@"<tspan>I </tspan><tspan display=""none"">M</tspan><tspan>I</tspan>", @"<tspan>I </tspan><tspan>I</tspan>")]
    [InlineData(@"<tspan>I </tspan><tspan systemLanguage=""xx"">M</tspan>I", @"<tspan>I </tspan>I")]
    //the no-break space is no white space
    [InlineData(@"I<tspan>&#160;&#160; I</tspan>", @"I<tspan>&#160;&#160; I</tspan>")]
    [InlineData(@"&#160;I", @"&#160;I")]
    //white space alone inside an a element, beside its child elements and between comments
    [InlineData(@"I<a> </a>I", @"I<a> </a>I")]
    [InlineData(@"I<a> <tspan>I</tspan></a>", @"I<a> <tspan>I</tspan></a>")]
    [InlineData(@"I<a><tspan>I</tspan> </a>I", @"I<a><tspan>I</tspan> </a>I")]
    [InlineData(@"I<a><a> </a></a>I", @"I<a><a> </a></a>I")]
    [InlineData(@"<tspan>I<a> </a>I</tspan>", @"<tspan>I<a> </a>I</tspan>")]
    [InlineData(@"I<a><!-- a --> <!-- b --></a>I", @"I<a> </a>I")]
    [InlineData(@"I <a> </a> I", @"I <a></a>I")]
    //title and desc are not text, wherever they stand
    [InlineData(@"I<title>M</title>I", @"I<tspan/>I")]
    [InlineData(@"<tspan>I<desc>M</desc></tspan>I", @"<tspan>I</tspan>I")]
    [InlineData(@"I<a> <title>M</title> <tspan>I</tspan> </a>I", @"I<a> <tspan>I</tspan> </a>I")]
    [InlineData(@"<a> <title>M</title> <tspan>I</tspan> </a>", @"<a><tspan>I</tspan></a>")]
    //nor is what stands in metadata, script, style, an animation element or an element that has no place in a text
    [InlineData(@"I<metadata>M</metadata>I", @"I<tspan/>I")]
    [InlineData(@"I<script>M</script>I", @"I<tspan/>I")]
    [InlineData(@"I<style>M</style>I", @"I<tspan/>I")]
    [InlineData(@"I<set attributeName=""opacity"" to=""1"">M</set>I", @"I<tspan/>I")]
    [InlineData(@"I<animate attributeName=""opacity"" from=""1"" to=""1"" dur=""1s"">M</animate>I", @"I<tspan/>I")]
    [InlineData(@"<a><metadata>M</metadata><tspan>I</tspan></a>", @"<a><tspan>I</tspan></a>")]
    [InlineData(@"<tspan>I <style>M</style></tspan> <script>M</script> I", @"<tspan>I </tspan>I")]
    [InlineData(@"I<rect>M</rect>I", @"I<tspan/>I")]
    [InlineData(@"I<defs>M</defs>I", @"I<tspan/>I")]
    //altGlyph is text, and the space before it stays
    [InlineData(@"I <altGlyph>M</altGlyph>", @"I <altGlyph>M</altGlyph>")]
    [InlineData(@"<tspan>I </tspan><altGlyph>M</altGlyph>", @"<tspan>I </tspan><altGlyph>M</altGlyph>")]
    [InlineData(@"<a>I </a> <altGlyph> M</altGlyph>", @"<a>I </a><altGlyph>M</altGlyph>")]
    public void White_space_is_collapsed_over_the_whole_text(string body, string collapsed)
    {
        //Arrange - the same text with the white space that is left, and all of it kept
        const string TextPath = @"<path id=""p"" d=""M5 90H100"" fill=""none""/>";
        var documents = new[]
        {
            @"<text x=""5"" y=""40"" font-size=""16""{1}>{0}</text>",
            @"<text x=""95"" y=""40"" text-anchor=""end"" font-size=""16""{1}>{0}</text>",
            @"<text x=""5"" y=""40"" textLength=""60"" font-size=""16""{1}>{0}</text>",
            @"<text x=""40"" y=""5"" writing-mode=""tb"" font-size=""16""{1}>{0}</text>",
            @"<text x=""5"" y=""40"" text-decoration=""underline"" font-size=""16""{1}>{0}</text>",
            TextPath + @"<text font-size=""16""{1}><textPath xlink:href=""#p""{1}>{0}</textPath></text>",
            TextPath + @"<text x=""5"" y=""40"" font-size=""16""{1}>I<textPath xlink:href=""#p""{1}>{0}</textPath></text>"
        };

        foreach (string document in documents)
        {
            string spaceBefore = document.Contains(">I<", StringComparison.Ordinal) ? " " : "";

            //Act
            using DrawingBitmap actual = DrawText(string.Format(document, "  " + body + "  ", ""));
            using DrawingBitmap expected = DrawText(string.Format(document, spaceBefore + collapsed, @" xml:space=""preserve"""));

            //Assert
            CountDifferentPixels(actual, expected).Should().Be(0, document);
            if (document == documents[0]) { CountInk(expected).Should().BeGreaterThan(0); }
        }
    }

    [Fact]
    public void Default_and_preserved_white_space_in_one_text_are_as_wide_as_the_text_in_one_piece()
    {
        //Arrange + Act
        using DrawingBitmap whole = DrawText(@"<text x=""0"" y=""40"" font-size=""11"" xml:space=""preserve"">  Text  Text   Text  </text>");
        using DrawingBitmap parts = DrawText(@"<text x=""0"" y=""40"" font-size=""11"" xml:space=""preserve"">  Text  <tspan xml:space=""default"">  Text  </tspan>  Text  </text>");

        //Assert
        (int left, int right) = InkColumns(parts);
        (int Left, int Right) expected = InkColumns(whole);
        left.Should().BeInRange(expected.Left - 1, expected.Left + 1);
        right.Should().BeInRange(expected.Right - 1, expected.Right + 1);
    }

    [Fact]
    public void Tref_takes_all_character_data_of_the_element_it_names()
    {
        //Arrange - the title of the referenced text is character data, a title of the tref itself is not
        const string Text = @"<defs><text id=""r"">A<title>B</title><tspan>C</tspan></text></defs><text x=""5"" y=""50"" font-size=""24"">{0}</text>";

        //Act
        using DrawingBitmap reference = DrawText(string.Format(Text, @"<tref xlink:href=""#r""/>"));
        using DrawingBitmap letters = DrawText(string.Format(Text, "ABC"));
        using DrawingBitmap withTitle = DrawText(string.Format(Text, @"I<tref xlink:href=""#r""> <title>M</title> </tref>I"));
        using DrawingBitmap withoutTitle = DrawText(string.Format(Text, @"I<tref xlink:href=""#r""/>I"));

        //Assert
        CountInk(letters).Should().BeGreaterThan(0);
        CountDifferentPixels(reference, letters).Should().Be(0);
        CountDifferentPixels(withTitle, withoutTitle).Should().Be(0);
    }

    [Theory]
    //no content at all, and content that draws nothing
    [InlineData(@"width=""10"" height=""10""", "")]
    [InlineData(@"width=""10"" height=""10""", @"<rect width=""5"" height=""5"" fill=""none""/>")]
    //a tile of infinite size, for which there is no shader: the paint must not fall back to its plain color
    [InlineData(@"width=""1e39"" height=""10""", @"<rect width=""5"" height=""5""/>")]
    [InlineData(@"width=""10"" height=""1e39""", @"<rect width=""5"" height=""5""/>")]
    [InlineData(@"width=""1e39"" height=""1e39""", @"<rect width=""5"" height=""5""/>")]
    public void A_pattern_that_gives_no_tile_paints_nothing(string size, string content)
    {
        //Arrange + Act
        using DrawingBitmap bitmap = DrawText($@"<pattern id=""p"" {size} patternUnits=""userSpaceOnUse"">{content}</pattern><rect width=""80"" height=""80"" fill=""url(#p)""/>");

        //Assert
        CountInk(bitmap).Should().Be(0);
    }

    [Theory]
    [InlineData("optimizeSpeed", true)]
    [InlineData("pixelated", true)]
    [InlineData("auto", false)]
    public void An_feImage_picture_is_enlarged_with_the_quality_the_document_asks_for(string rendering, bool hardEdge)
    {
        //Arrange - a picture of one black and one white pixel, enlarged to the whole document
        using var pixels = new DrawingSvg();
        pixels.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""2"" height=""1""><rect width=""1"" height=""1""/><rect x=""1"" width=""1"" height=""1"" fill=""white""/></svg>").Should().BeTrue();
        string link = "data:image/png;base64," + Convert.ToBase64String(pixels.RasterizeToPng());

        //Act
        using DrawingBitmap bitmap = DrawText(
            @"<filter id=""f"" filterUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100"" color-interpolation-filters=""sRGB"">"
            + $@"<feImage image-rendering=""{rendering}"" preserveAspectRatio=""none"" xlink:href=""{link}""/></filter>"
            + @"<rect width=""100"" height=""100"" filter=""url(#f)""/>");

        //Assert - between the two pixels there are greys only when the enlargement is smooth
        int greys = 0;
        for (int x = 0; x < bitmap.Width; x++)
        {
            byte red = bitmap.GetPixel(x, 50).Red;
            if (red > 20 && red < 235) { greys++; }
        }
        bitmap.GetPixel(2, 50).Red.Should().BeLessThan(20);
        bitmap.GetPixel(97, 50).Red.Should().BeGreaterThan(235);
        if (hardEdge) { greys.Should().BeLessThanOrEqualTo(1); }
        else { greys.Should().BeGreaterThan(10); }
    }

    [Fact]
    public void A_mask_applies_to_the_filtered_element_in_a_recording_by_parts_too()
    {
        //Arrange - the blur reaches past the edge of the mask, which cuts it off
        const string Body = @"<filter id=""f""><feGaussianBlur stdDeviation=""6""/></filter>"
            + @"<mask id=""m"" maskUnits=""userSpaceOnUse"" x=""0"" y=""0"" width=""100"" height=""100""><rect width=""50"" height=""100"" fill=""white""/></mask>"
            + @"<path d=""M5 95H95"" stroke=""black"" vector-effect=""non-scaling-stroke""/>"
            + @"<rect x=""20"" y=""20"" width=""60"" height=""60"" opacity=""0.9"" filter=""url(#f)"" mask=""url(#m)""/>";

        //Act - a document that uses an opted-in feature is recorded part by part
        using DrawingBitmap whole = DrawText(Body);
        using DrawingBitmap parts = DrawText(Body, DrawingSvgFeatures.NonScalingStrokes);

        //Assert
        CountInk(whole).Should().BeGreaterThan(0);
        whole.GetPixel(53, 50).Alpha.Should().Be(0);
        CountDifferentPixels(parts, whole).Should().Be(0);
    }

    //Text of the test font on a transparent 100 x 100 document
    private static DrawingBitmap DrawText(string body, DrawingSvgFeatures features = DrawingSvgFeatures.None)
    {
        using var svg = new DrawingSvg { Features = features };
        svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        svg.FromSvg(@"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""100"" height=""100"" viewBox=""0 0 100 100"" font-family=""Open Sans"">"
            + body + "</svg>").Should().BeTrue();
        return Render(new DrawingRect(0, 0, 100, 100), svg.Render);
    }

    private static int CountInk(DrawingBitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 100) { count++; }
            }
        }
        return count;
    }

    private static (int Left, int Right) InkColumns(DrawingBitmap bitmap)
    {
        (int left, int right) = (bitmap.Width, -1);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 100) { (left, right) = (Math.Min(left, x), Math.Max(right, x)); }
            }
        }
        return (left, right);
    }

    private static int CountDifferentPixels(DrawingBitmap first, DrawingBitmap second)
    {
        int count = 0;
        for (int y = 0; y < first.Height; y++)
        {
            for (int x = 0; x < first.Width; x++)
            {
                if (first.GetPixel(x, y) != second.GetPixel(x, y)) { count++; }
            }
        }
        return count;
    }
}
