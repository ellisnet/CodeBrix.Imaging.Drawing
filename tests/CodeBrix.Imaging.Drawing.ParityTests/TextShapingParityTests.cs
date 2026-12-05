extern alias noskia;
extern alias skia;

using System.Collections.Generic;
using System.IO;
using System.Text;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Fonts;
using CodeBrix.Imaging.Formats.Png;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
using NC = noskia::CodeBrix.Imaging.Drawing.Captions;
using NL = noskia::CodeBrix.Imaging.Drawing.Layout;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NP = noskia::CodeBrix.Imaging.Drawing.Paths;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NSafe = noskia::CodeBrix.Imaging.Drawing.SafeAreas;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using NT = noskia::CodeBrix.Imaging.Drawing.Text;
using SC = skia::CodeBrix.Imaging.Drawing.Captions;
using SL = skia::CodeBrix.Imaging.Drawing.Layout;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SP = skia::CodeBrix.Imaging.Drawing.Paths;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using SSafe = skia::CodeBrix.Imaging.Drawing.SafeAreas;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using ST = skia::CodeBrix.Imaging.Drawing.Text;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Parity for whole-paragraph shaping (marks on their bases, right-to-left runs), variable-font
/// instances and the frame placement of captions. Everything they COMPUTE is shared managed code,
/// so the two assemblies must agree EXACTLY (round-trip float text of every layout value and
/// outline); what they DRAW is compared within the image tolerance.
/// </summary>
public class TextShapingParityTests
{
    private static readonly Size Frame = new Size(480, 320);
    private static readonly string RobotoPath = Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts", "Roboto-Regular.ttf");
    private static readonly string RobotoVariablePath = Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts", "Roboto.ttf");
    private const string Hebrew = "\u05E9\u05DC\u05D5\u05DD \u05E2\u05D5\u05DC\u05DD \u05D9\u05E4\u05D4";
    private const string Paragraph = "Kerned WAVE To typography: office affinity, x\u0301 q\u0303 e\u0301, flows on until it is trimmed away.";
    private const string Srt = "1\n00:00:00,500 --> 00:00:03,000\nCaptions against the frame,\nwrapped and boxed\n\n2\n00:00:02,000 --> 00:00:04,000\nA second cue\n";

    private static ST.FontRegistry SkiaFonts()
    {
        var fonts = new ST.FontRegistry();
        fonts.RegisterFont(RobotoPath);
        fonts.RegisterFont(SvgTestAssets.TestFontPath);
        fonts.RegisterFont(RobotoVariablePath, "Light", new[] { FontVariation.Weight(250) });
        fonts.RegisterFont(RobotoVariablePath, "Narrow Black", new[] { FontVariation.Weight(900), FontVariation.Width(75) });
        return fonts;
    }

    private static NT.FontRegistry NoSkiaFonts()
    {
        var fonts = new NT.FontRegistry();
        fonts.RegisterFont(RobotoPath);
        fonts.RegisterFont(SvgTestAssets.TestFontPath);
        fonts.RegisterFont(RobotoVariablePath, "Light", new[] { FontVariation.Weight(250) });
        fonts.RegisterFont(RobotoVariablePath, "Narrow Black", new[] { FontVariation.Weight(900), FontVariation.Width(75) });
        return fonts;
    }

    private static string R(float value) => value.ToString("R");

    private static string R(RectangleF? r) => r.HasValue ? $"{R(r.Value.X)},{R(r.Value.Y)},{R(r.Value.Width)},{R(r.Value.Height)}" : "none";

    private static string Describe(ST.TextLayoutResult layout)
    {
        var text = new StringBuilder();
        text.Append(R(layout.Width)).Append('x').Append(R(layout.Height)).Append('|').Append(R(layout.ContentBounds)).Append('|')
            .Append(R(layout.InkBounds)).Append('|').Append(layout.IsTruncated).Append(layout.ShownTextLength).Append(layout.WordCount).Append('|');
        foreach (ST.TextLineMetrics line in layout.Lines)
        {
            text.Append(line.TextIndex).Append('+').Append(line.TextLength).Append(' ').Append(R(line.Top)).Append(' ').Append(R(line.Height)).Append(' ')
                .Append(R(line.BaselineOffset)).Append(' ').Append(R(line.Left)).Append(' ').Append(R(line.Width)).Append(';');
        }
        foreach (ST.TextCluster c in layout.Clusters)
        {
            text.Append(c.TextIndex).Append('+').Append(c.TextLength).Append(c.Text).Append(c.WordIndex).Append(' ').Append(R(c.Origin.X)).Append(',')
                .Append(R(c.Origin.Y)).Append(' ').Append(R(c.Advance)).Append(' ').Append(R(c.InkBounds)).Append(' ').Append(c.GetOutline().ToSvgPathData()).Append(';');
        }
        return text.ToString();
    }

    private static string Describe(NT.TextLayoutResult layout)
    {
        var text = new StringBuilder();
        text.Append(R(layout.Width)).Append('x').Append(R(layout.Height)).Append('|').Append(R(layout.ContentBounds)).Append('|')
            .Append(R(layout.InkBounds)).Append('|').Append(layout.IsTruncated).Append(layout.ShownTextLength).Append(layout.WordCount).Append('|');
        foreach (NT.TextLineMetrics line in layout.Lines)
        {
            text.Append(line.TextIndex).Append('+').Append(line.TextLength).Append(' ').Append(R(line.Top)).Append(' ').Append(R(line.Height)).Append(' ')
                .Append(R(line.BaselineOffset)).Append(' ').Append(R(line.Left)).Append(' ').Append(R(line.Width)).Append(';');
        }
        foreach (NT.TextCluster c in layout.Clusters)
        {
            text.Append(c.TextIndex).Append('+').Append(c.TextLength).Append(c.Text).Append(c.WordIndex).Append(' ').Append(R(c.Origin.X)).Append(',')
                .Append(R(c.Origin.Y)).Append(' ').Append(R(c.Advance)).Append(' ').Append(R(c.InkBounds)).Append(' ').Append(c.GetOutline().ToSvgPathData()).Append(';');
        }
        return text.ToString();
    }

    private static List<ST.TextLayoutResult> SkiaLayouts(ST.FontRegistry fonts)
    {
        ST.TextLayoutOptions Whole() => new ST.TextLayoutOptions { Shaping = ST.TextShapingMode.WholeParagraph };
        ST.TextLayoutOptions justified = Whole();
        justified.MaxWidth = 360;
        justified.Align = ST.TextAlign.Justify;
        ST.TextLayoutOptions trimmed = Whole();
        trimmed.MaxWidth = 300;
        trimmed.MaxLines = 2;
        trimmed.Trimming = ST.TextTrimming.WordEllipsis;
        ST.TextLayoutOptions rightToLeft = Whole();
        rightToLeft.MaxWidth = 180;
        rightToLeft.Align = ST.TextAlign.Right;
        ST.TextLayoutOptions tofu = Whole();
        tofu.MissingCharacters = ST.MissingCharacterMode.ShowTofu;
        return new List<ST.TextLayoutResult>
        {
            ST.TextLayoutEngine.Layout(fonts, Paragraph, 30, null, justified),
            ST.TextLayoutEngine.Layout(fonts, Paragraph, 26, "Open Sans", trimmed),
            ST.TextLayoutEngine.Layout(fonts, Hebrew, 34, "Open Sans", rightToLeft),
            ST.TextLayoutEngine.Layout(fonts, "ab " + Hebrew + " cd", 24, "Open Sans", Whole()),
            ST.TextLayoutEngine.Layout(fonts, "A " + Hebrew + " B", 24, null, tofu),
            ST.TextLayoutEngine.Layout(fonts, new[]
            {
                new ST.TextRunDescriptor(Hebrew + " ", 30, "Open Sans") { Tracking = 0.08f },
                new ST.TextRunDescriptor("Light run ", 30, "Light"),
                new ST.TextRunDescriptor("NARROW BLACK", 30, "Narrow Black"),
            }, Whole()),
        };
    }

    private static List<NT.TextLayoutResult> NoSkiaLayouts(NT.FontRegistry fonts)
    {
        NT.TextLayoutOptions Whole() => new NT.TextLayoutOptions { Shaping = NT.TextShapingMode.WholeParagraph };
        NT.TextLayoutOptions justified = Whole();
        justified.MaxWidth = 360;
        justified.Align = NT.TextAlign.Justify;
        NT.TextLayoutOptions trimmed = Whole();
        trimmed.MaxWidth = 300;
        trimmed.MaxLines = 2;
        trimmed.Trimming = NT.TextTrimming.WordEllipsis;
        NT.TextLayoutOptions rightToLeft = Whole();
        rightToLeft.MaxWidth = 180;
        rightToLeft.Align = NT.TextAlign.Right;
        NT.TextLayoutOptions tofu = Whole();
        tofu.MissingCharacters = NT.MissingCharacterMode.ShowTofu;
        return new List<NT.TextLayoutResult>
        {
            NT.TextLayoutEngine.Layout(fonts, Paragraph, 30, null, justified),
            NT.TextLayoutEngine.Layout(fonts, Paragraph, 26, "Open Sans", trimmed),
            NT.TextLayoutEngine.Layout(fonts, Hebrew, 34, "Open Sans", rightToLeft),
            NT.TextLayoutEngine.Layout(fonts, "ab " + Hebrew + " cd", 24, "Open Sans", Whole()),
            NT.TextLayoutEngine.Layout(fonts, "A " + Hebrew + " B", 24, null, tofu),
            NT.TextLayoutEngine.Layout(fonts, new[]
            {
                new NT.TextRunDescriptor(Hebrew + " ", 30, "Open Sans") { Tracking = 0.08f },
                new NT.TextRunDescriptor("Light run ", 30, "Light"),
                new NT.TextRunDescriptor("NARROW BLACK", 30, "Narrow Black"),
            }, Whole()),
        };
    }

    [Fact]
    public void Whole_paragraph_layout_geometry_is_identical()
    {
        //Arrange
        List<ST.TextLayoutResult> skia = SkiaLayouts(SkiaFonts());
        List<NT.TextLayoutResult> noSkia = NoSkiaLayouts(NoSkiaFonts());

        //Assert
        for (int i = 0; i < skia.Count; i++)
        {
            Describe(noSkia[i]).Should().Be(Describe(skia[i]), "layout case " + i);
        }
    }

    [Fact]
    public void Whole_paragraph_lines_pieces_and_text_along_a_path_are_identical()
    {
        //Arrange
        ST.FontRegistry skiaFonts = SkiaFonts();
        NT.FontRegistry noSkiaFonts = NoSkiaFonts();
        const string Wave = "M 20 200 C 120 60, 260 60, 360 200 S 560 340, 660 200";

        //Act
        string skia = new SS.TextShape(Hebrew, 10, 80, 40, skiaFonts, (Color?)null, ST.TextAlign.Center, 0.1f, "Open Sans", true,
                ST.MissingCharacterMode.FontDefault, ST.TextShapingMode.WholeParagraph).GetOutline().ToSvgPathData() + "|"
            + new SS.TextShape("x\u0301 office", 10, 80, 40, skiaFonts, (Color?)null, ST.TextAlign.Left, 0f, "Light", true,
                ST.MissingCharacterMode.ShowTofu, ST.TextShapingMode.WholeParagraph).GetOutline().ToSvgPathData() + "|"
            + ST.TextLayoutEngine.Layout(skiaFonts, Hebrew, 30, "Open Sans", new ST.TextLayoutOptions { Shaping = ST.TextShapingMode.WholeParagraph })
                .GetOutlineAlongPath(SP.PathGeometry.Parse(Wave), 15f, -4f).ToSvgPathData() + "|"
            + ST.TextLayoutEngine.Layout(skiaFonts, "Pieces x\u0301", 30, null, new ST.TextLayoutOptions { Shaping = ST.TextShapingMode.WholeParagraph })
                .GetPieces(ST.TextUnit.Word)[1].GetOutline().ToSvgPathData();
        string noSkia = new NS.TextShape(Hebrew, 10, 80, 40, noSkiaFonts, (Color?)null, NT.TextAlign.Center, 0.1f, "Open Sans", true,
                NT.MissingCharacterMode.FontDefault, NT.TextShapingMode.WholeParagraph).GetOutline().ToSvgPathData() + "|"
            + new NS.TextShape("x\u0301 office", 10, 80, 40, noSkiaFonts, (Color?)null, NT.TextAlign.Left, 0f, "Light", true,
                NT.MissingCharacterMode.ShowTofu, NT.TextShapingMode.WholeParagraph).GetOutline().ToSvgPathData() + "|"
            + NT.TextLayoutEngine.Layout(noSkiaFonts, Hebrew, 30, "Open Sans", new NT.TextLayoutOptions { Shaping = NT.TextShapingMode.WholeParagraph })
                .GetOutlineAlongPath(NP.PathGeometry.Parse(Wave), 15f, -4f).ToSvgPathData() + "|"
            + NT.TextLayoutEngine.Layout(noSkiaFonts, "Pieces x\u0301", 30, null, new NT.TextLayoutOptions { Shaping = NT.TextShapingMode.WholeParagraph })
                .GetPieces(NT.TextUnit.Word)[1].GetOutline().ToSvgPathData();

        //Assert
        noSkia.Should().Be(skia);
    }

    [Fact]
    public void Tabs_soft_hyphens_missing_character_boxes_and_long_paragraphs_lay_out_identically()
    {
        //Arrange
        ST.FontRegistry skiaFonts = SkiaFonts();
        NT.FontRegistry noSkiaFonts = NoSkiaFonts();
        var paragraph = new StringBuilder();
        while (paragraph.Length < 2000) { paragraph.Append("Tab\tstops, soft\u00ADhyphens, \u00C5ngstr\u00F6m and \u65E5 boxes in a long paragraph. "); }
        string[] texts = { "a\tb c\t\td", "Silben\u00ADtrennung super\u00ADcali\u00ADfragilistic", "A\u65E5B", paragraph.ToString() };
        var skia = new StringBuilder();
        var noSkia = new StringBuilder();

        //Act
        foreach (string text in texts)
        {
            foreach (string family in new[] { "Roboto", "Open Sans" })
            {
                skia.Append(Describe(ST.TextLayoutEngine.Layout(skiaFonts, text, 24, family, new ST.TextLayoutOptions
                {
                    MaxWidth = 300, Align = ST.TextAlign.Center, MissingCharacters = ST.MissingCharacterMode.ShowTofu, Shaping = ST.TextShapingMode.WholeParagraph,
                })));
                noSkia.Append(Describe(NT.TextLayoutEngine.Layout(noSkiaFonts, text, 24, family, new NT.TextLayoutOptions
                {
                    MaxWidth = 300, Align = NT.TextAlign.Center, MissingCharacters = NT.MissingCharacterMode.ShowTofu, Shaping = NT.TextShapingMode.WholeParagraph,
                })));
                skia.Append(new SS.TextShape(text.Substring(0, System.Math.Min(60, text.Length)), 0, 50, 24, skiaFonts, (Color?)null, ST.TextAlign.Right, 0.05f, family, true,
                    ST.MissingCharacterMode.ShowTofu, ST.TextShapingMode.WholeParagraph).GetOutline().ToSvgPathData());
                noSkia.Append(new NS.TextShape(text.Substring(0, System.Math.Min(60, text.Length)), 0, 50, 24, noSkiaFonts, (Color?)null, NT.TextAlign.Right, 0.05f, family, true,
                    NT.MissingCharacterMode.ShowTofu, NT.TextShapingMode.WholeParagraph).GetOutline().ToSvgPathData());
            }
        }

        //Assert
        noSkia.ToString().Should().Be(skia.ToString());
    }

    [Fact]
    public void Variable_font_instances_measure_and_list_identically()
    {
        //Arrange
        ST.FontRegistry skiaFonts = SkiaFonts();
        NT.FontRegistry noSkiaFonts = NoSkiaFonts();
        var skia = new StringBuilder();
        var noSkia = new StringBuilder();

        //Act
        foreach (string family in new[] { "Roboto", "Light", "Narrow Black" })
        {
            skia.Append(R(skiaFonts.MeasureText("Animate the axes", 48, 0.02f, family))).Append(';')
                .Append(new SS.TextShape("Wave", 0, 0, 80, skiaFonts, familyName: family).GetOutline().ToSvgPathData()).Append(';');
            noSkia.Append(R(noSkiaFonts.MeasureText("Animate the axes", 48, 0.02f, family))).Append(';')
                .Append(new NS.TextShape("Wave", 0, 0, 80, noSkiaFonts, familyName: family).GetOutline().ToSvgPathData()).Append(';');
        }
        foreach (FontVariationAxis axis in skiaFonts.GetVariationAxes("Light")) { skia.Append(axis).Append(';'); }
        foreach (FontVariationAxis axis in noSkiaFonts.GetVariationAxes("Light")) { noSkia.Append(axis).Append(';'); }
        foreach (FontNamedInstance instance in skiaFonts.GetNamedInstances("Light")) { skia.Append(instance.Name).Append(';'); }
        foreach (FontNamedInstance instance in noSkiaFonts.GetNamedInstances("Light")) { noSkia.Append(instance.Name).Append(';'); }

        //Assert
        noSkia.ToString().Should().Be(skia.ToString());
    }

    [Fact]
    public void Frame_placed_whole_paragraph_captions_place_identically()
    {
        //Arrange
        var skiaStyle = new SC.CaptionStyle { Placement = SC.CaptionPlacement.Frame, Margin = 0.5f, Shaping = ST.TextShapingMode.WholeParagraph };
        var noSkiaStyle = new NC.CaptionStyle { Placement = NC.CaptionPlacement.Frame, Margin = 0.5f, Shaping = NT.TextShapingMode.WholeParagraph };
        var skiaPresenter = new SC.CaptionPresenter(SC.CaptionTrack.Parse(Srt), SkiaFonts(), new SL.DrawingLayout(Frame, SSafe.SafeAreaGuides.BroadcastTitleSafe), skiaStyle);
        var noSkiaPresenter = new NC.CaptionPresenter(NC.CaptionTrack.Parse(Srt), NoSkiaFonts(), new NL.DrawingLayout(Frame, NSafe.SafeAreaGuides.BroadcastTitleSafe), noSkiaStyle);
        var skia = new StringBuilder();
        var noSkia = new StringBuilder();

        //Act
        foreach (double t in new[] { 0.2, 1.0, 2.5, 3.5 })
        {
            foreach (SM.DrawingElement e in ((SS.DrawingGroup)skiaPresenter.GetShapeAt(t)).GetChildren()) { skia.Append(R(e.GetTransformedBounds())).Append(';'); }
            foreach (NM.DrawingElement e in ((NS.DrawingGroup)noSkiaPresenter.GetShapeAt(t)).GetChildren()) { noSkia.Append(R(e.GetTransformedBounds())).Append(';'); }
            skia.Append('|');
            noSkia.Append('|');
        }
        skia.Append(Describe(skiaPresenter.GetCueLayout(0)));
        noSkia.Append(Describe(noSkiaPresenter.GetCueLayout(0)));

        //Assert
        noSkia.ToString().Should().Be(skia.ToString());
    }

    private static byte[] RawToPng(byte[] rgba)
    {
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(rgba, Frame.Width, Frame.Height, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    private static byte[] DrawSkia(bool background)
    {
        using var session = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(24, 26, 40), Fonts = SkiaFonts() });
        session.AddLayer("Text", Color.White);
        var whole = new ST.TextLayoutOptions { MaxWidth = 440, Align = ST.TextAlign.Center, Shaping = ST.TextShapingMode.WholeParagraph };
        session.DrawShape(new SS.TextBlockShape(session.LayoutText(Paragraph, 26, options: whole), 20, 10, Color.FromRgb(255, 220, 140)) { RevealCount = 40.5f, RevealSoftness = 2f });
        session.DrawShape(new SS.TextBlockShape(session.LayoutText(Hebrew, 34, "Open Sans", whole), 20, 110, Color.White) { RevealCount = 6.5f });
        session.DrawText("Narrow Black", 30, 200, 40, Color.FromRgb(140, 220, 255), ST.TextAlign.Left, 0f, "Narrow Black", true,
            ST.MissingCharacterMode.FontDefault, ST.TextShapingMode.WholeParagraph);
        session.DrawCaptions(SC.CaptionTrack.Parse(Srt), style: new SC.CaptionStyle { Placement = SC.CaptionPlacement.Frame, Shaping = ST.TextShapingMode.WholeParagraph });
        session.Time = 2.5;
        return session.ExportPixels(Frame, background);
    }

    private static byte[] DrawNoSkia(bool background)
    {
        using var session = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(24, 26, 40), Fonts = NoSkiaFonts() });
        session.AddLayer("Text", Color.White);
        var whole = new NT.TextLayoutOptions { MaxWidth = 440, Align = NT.TextAlign.Center, Shaping = NT.TextShapingMode.WholeParagraph };
        session.DrawShape(new NS.TextBlockShape(session.LayoutText(Paragraph, 26, options: whole), 20, 10, Color.FromRgb(255, 220, 140)) { RevealCount = 40.5f, RevealSoftness = 2f });
        session.DrawShape(new NS.TextBlockShape(session.LayoutText(Hebrew, 34, "Open Sans", whole), 20, 110, Color.White) { RevealCount = 6.5f });
        session.DrawText("Narrow Black", 30, 200, 40, Color.FromRgb(140, 220, 255), NT.TextAlign.Left, 0f, "Narrow Black", true,
            NT.MissingCharacterMode.FontDefault, NT.TextShapingMode.WholeParagraph);
        session.DrawCaptions(NC.CaptionTrack.Parse(Srt), style: new NC.CaptionStyle { Placement = NC.CaptionPlacement.Frame, Shaping = NT.TextShapingMode.WholeParagraph });
        session.Time = 2.5;
        return session.ExportPixels(Frame, background);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Whole_paragraph_text_variable_fonts_and_frame_captions_draw_alike(bool background)
    {
        //Act
        byte[] skia = DrawSkia(background);
        byte[] noSkia = DrawNoSkia(background);

        //Assert
        ImageComparison.AssertSimilar(RawToPng(skia), RawToPng(noSkia), background ? "shaped text over background" : "shaped text over transparency");
    }
}
