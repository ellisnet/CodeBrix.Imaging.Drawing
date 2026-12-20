using System;
using System.IO;
using CodeBrix.Imaging.Drawing.TestSupport;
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
/// Covers the SVG-font lookup's handling of a font source in ANOTHER document. A
/// font-face-uri or a CSS @font-face src naming a document that cannot be read (missing, no
/// access) is an unusable font source, as in a browser: the text falls back to the next font
/// in its family list, and the document still loads and renders instead of failing whole.
/// </summary>
public class SvgFontTextRendererTests
{
    private const string MissingFontFaceUriSvg = @"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""200"" height=""60"">
  <defs>
    <font-face font-family=""MissingSvgFont"">
      <font-face-src>
        <font-face-uri xlink:href=""no-such-font.svg#ascii"" />
      </font-face-src>
    </font-face>
  </defs>
  <text x=""10"" y=""40"" font-family=""MissingSvgFont, Open Sans"" font-size=""24"" fill=""black"">Fallback</text>
</svg>";

    private const string MissingCssFontFaceSvg = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""200"" height=""60"">
  <defs>
    <style type=""text/css""><![CDATA[
      @font-face {
        font-family: 'MissingSvgFont';
        src: url('no-such-font.svg#ascii') format('svg');
      }
    ]]></style>
  </defs>
  <text x=""10"" y=""40"" font-family=""MissingSvgFont, Open Sans"" font-size=""24"" fill=""black"">Fallback</text>
</svg>";

    //Writes the markup to a file of its own folder (so the relative font reference resolves to
    //  a file beside it that does not exist), loads it from that path and renders it
    private static void LoadAndRender(string markup)
    {
        string directory = Path.Combine(Path.GetTempPath(), "CodeBrix.Imaging.Drawing.Tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string svgPath = Path.Combine(directory, "missing-font.svg");
            File.WriteAllText(svgPath, markup);
            using var svg = new DrawingSvg();
            svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);

            //Act
            bool loaded = svg.Load(svgPath);

            //Assert
            loaded.Should().BeTrue();
            svg.Bounds.Width.Should().Be(200f);
            using DrawingBitmap bitmap = svg.RasterizeToBitmap(1f);
            HasInk(bitmap).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static bool HasInk(DrawingBitmap bitmap)
    {
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).Alpha > 0) { return true; }
            }
        }
        return false;
    }

    [Fact]
    public void A_font_face_uri_naming_a_missing_document_falls_back_to_the_next_font_and_renders()
    {
        //Arrange + Act + Assert
        LoadAndRender(MissingFontFaceUriSvg);
    }

    [Fact]
    public void A_css_font_face_src_naming_a_missing_document_falls_back_to_the_next_font_and_renders()
    {
        //Arrange + Act + Assert
        LoadAndRender(MissingCssFontFaceSvg);
    }
}
