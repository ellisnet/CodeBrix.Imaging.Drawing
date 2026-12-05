extern alias noskia;
extern alias skia;

using System.Linq;
using System.Text;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
using NA = noskia::CodeBrix.Imaging.Drawing.Animation;
using NF = noskia::CodeBrix.Imaging.Drawing.Fills;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NP = noskia::CodeBrix.Imaging.Drawing.Paths;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NT = noskia::CodeBrix.Imaging.Drawing.Text;
using SA = skia::CodeBrix.Imaging.Drawing.Animation;
using SF = skia::CodeBrix.Imaging.Drawing.Fills;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SP = skia::CodeBrix.Imaging.Drawing.Paths;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using ST = skia::CodeBrix.Imaging.Drawing.Text;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Parity for the computed parts of the small additions: point reduction, sketched and boiled
/// paths, color mixing in every space and perceptual ramps, painted-on brushstroke outlines,
/// missing-character reports and layer time windows are shared managed arithmetic, so the two
/// assemblies must agree EXACTLY (paths as SVG path data with round-trip floats, colors as bytes).
/// </summary>
public class SketchAndColorParityTests
{
    private const string Signature =
        "M 40 120 C 80 40, 140 40, 160 120 S 240 200, 280 120 Q 320 60 360 120 T 440 120 A 40 30 15 1 1 520 120 L 560 80 Z m 20 20 h 30 v 30 z";

    private static readonly Color[] Colors =
    {
        Color.Black, Color.White, Color.FromRgb(0, 0, 255), Color.FromRgb(255, 255, 0), Color.FromRgba(255, 0, 0, 40),
        Color.FromRgb(30, 200, 90), Color.FromRgba(120, 20, 200, 0), Color.FromRgb(128, 128, 128),
    };

    [Fact]
    public void Point_reduction_computes_identically()
    {
        //Arrange
        string dense = string.Join(" ", Enumerable.Range(0, 400).Select(k =>
            (k == 0 ? "M " : "L ") + (300 + (150 * System.Math.Cos(k / 400.0 * System.Math.Tau) * (1 + (0.04 * System.Math.Sin(k * 0.21))))).ToString("R")
            + " " + (200 + (150 * System.Math.Sin(k / 400.0 * System.Math.Tau))).ToString("R"))) + " Z " + Signature;
        SP.PathGeometry s = SP.PathGeometry.Parse(dense);
        NP.PathGeometry n = NP.PathGeometry.Parse(dense);

        //Act + Assert
        foreach (float tolerance in new[] { 0.01f, 0.5f, 3f, 50f })
        {
            s.ReducePoints(tolerance).ToSvgPathData().Should().Be(n.ReducePoints(tolerance).ToSvgPathData());
        }
    }

    [Fact]
    public void Sketches_and_boiled_sketches_compute_identically()
    {
        //Arrange
        SP.PathGeometry s = SP.PathGeometry.Parse(Signature);
        NP.PathGeometry n = NP.PathGeometry.Parse(Signature);

        //Act + Assert
        foreach (double time in new[] { 0.0, 0.42, 1.37, 9.9 })
        {
            var sOptions = new SP.SketchOptions { Roughness = 3.5f, WobbleLength = 22f, Passes = 3, Seed = 7, CornerAngle = 25f }.Boiled(time, 10f);
            var nOptions = new NP.SketchOptions { Roughness = 3.5f, WobbleLength = 22f, Passes = 3, Seed = 7, CornerAngle = 25f }.Boiled(time, 10f);
            sOptions.Seed.Should().Be(nOptions.Seed);
            s.Sketch(sOptions).ToSvgPathData().Should().Be(n.Sketch(nOptions).ToSvgPathData());
        }
    }

    [Fact]
    public void Color_mixes_and_perceptual_ramps_compute_identically()
    {
        //Arrange
        var sSpaces = new[] { SF.ColorInterpolation.Srgb, SF.ColorInterpolation.LinearRgb, SF.ColorInterpolation.Oklab, SF.ColorInterpolation.Oklch };
        var nSpaces = new[] { NF.ColorInterpolation.Srgb, NF.ColorInterpolation.LinearRgb, NF.ColorInterpolation.Oklab, NF.ColorInterpolation.Oklch };

        //Act + Assert
        for (int k = 0; k < sSpaces.Length; k++)
        {
            for (int a = 0; a < Colors.Length; a++)
            {
                for (int b = 0; b < Colors.Length; b++)
                {
                    for (int i = 0; i <= 16; i++)
                    {
                        float t = i / 16f;
                        SF.ColorMix.Mix(Colors[a], Colors[b], t, sSpaces[k]).ToPixel<Rgba32>()
                            .Should().Be(NF.ColorMix.Mix(Colors[a], Colors[b], t, nSpaces[k]).ToPixel<Rgba32>());
                    }
                }
            }
            var sRamp = new SA.ColorRamp(Colors).WithInterpolation(sSpaces[k]);
            var nRamp = new NA.ColorRamp(Colors).WithInterpolation(nSpaces[k]);
            for (int i = 0; i <= 200; i++)
            {
                sRamp.At(i / 200.0).ToPixel<Rgba32>().Should().Be(nRamp.At(i / 200.0).ToPixel<Rgba32>());
            }
        }
    }

    [Fact]
    public void Painted_on_brushstrokes_compute_identically()
    {
        //Arrange
        var s = new SS.BrushStrokeShape(120, 80, 140, 26, 33f, 0.12f, 3f);
        var n = new NS.BrushStrokeShape(120, 80, 140, 26, 33f, 0.12f, 3f);

        //Act + Assert
        foreach (float progress in new[] { 0f, 0.01f, 0.3f, 0.5f, 0.77f, 1f })
        {
            s.Progress = progress;
            n.Progress = progress;
            Describe(s.GetDrawnPoints()).Should().Be(Describe(n.GetDrawnPoints()));
            s.GetBounds().Should().Be(n.GetBounds());
            s.GetOutline().ToSvgPathData().Should().Be(n.GetOutline().ToSvgPathData());
        }
    }

    [Fact]
    public void Missing_characters_and_their_drawn_glyphs_compute_identically()
    {
        //Arrange
        var sFonts = new ST.FontRegistry();
        sFonts.RegisterFont(SvgTestAssets.TestFontPath);
        var nFonts = new NT.FontRegistry();
        nFonts.RegisterFont(SvgTestAssets.TestFontPath);
        const string text = "Tofu 日本 and ა \U0001F600.";

        //Act
        string sMissing = string.Join(";", sFonts.GetMissingCharacters(text).Select(m => m.ToString()));
        string nMissing = string.Join(";", nFonts.GetMissingCharacters(text).Select(m => m.ToString()));
        var sShape = new SS.TextShape(text, 10, 80, 30, sFonts, (Color?)null, ST.TextAlign.Left, 0f, null, true, ST.MissingCharacterMode.ShowTofu);
        var nShape = new NS.TextShape(text, 10, 80, 30, nFonts, (Color?)null, NT.TextAlign.Left, 0f, null, true, NT.MissingCharacterMode.ShowTofu);
        ST.TextLayoutResult sLayout = ST.TextLayoutEngine.Layout(sFonts, text, 24f, null, new ST.TextLayoutOptions { MaxWidth = 160, MissingCharacters = ST.MissingCharacterMode.ShowTofu });
        NT.TextLayoutResult nLayout = NT.TextLayoutEngine.Layout(nFonts, text, 24f, null, new NT.TextLayoutOptions { MaxWidth = 160, MissingCharacters = NT.MissingCharacterMode.ShowTofu });

        //Assert
        sMissing.Should().Be(nMissing);
        sMissing.Should().NotBeEmpty();
        sShape.GetOutline().ToSvgPathData().Should().Be(nShape.GetOutline().ToSvgPathData());
        sShape.Width.Should().Be(nShape.Width);
        sLayout.GetOutline().ToSvgPathData().Should().Be(nLayout.GetOutline().ToSvgPathData());
        string.Join(";", sLayout.MissingCharacters.Select(m => m.ToString())).Should().Be(string.Join(";", nLayout.MissingCharacters.Select(m => m.ToString())));
    }

    [Fact]
    public void Layer_time_windows_compute_identically()
    {
        //Arrange
        var s = new SM.DrawingLayer("L", Color.White) { StartTime = 0.5, EndTime = 2.25 };
        var n = new NM.DrawingLayer("L", Color.White) { StartTime = 0.5, EndTime = 2.25 };

        //Act + Assert
        foreach (double t in new[] { -1, 0, 0.4999, 0.5, 1, 2.2499, 2.25, 9 })
        {
            s.IsVisibleAt(t).Should().Be(n.IsVisibleAt(t));
        }
    }

    private static string Describe(PointF[] points)
    {
        var text = new StringBuilder();
        foreach (PointF p in points) { text.Append(p.X.ToString("R")).Append(',').Append(p.Y.ToString("R")).Append(';'); }
        return text.ToString();
    }
}
