using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CodeBrix.Imaging.Drawing.TestSupport;
using SilverAssertions;
using Xunit;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Renders the samples of tests/SvgAssets/Filters - feTile, feMorphology, feDisplacementMap,
/// feConvolveMatrix, feTurbulence, the lighting primitives, two documents combining them, and an
/// animated document whose filtered groups hold moving content (drawn at several times) - and
/// compares each with its committed reference, which this repository's managed renderer produced
/// (and a person checked by eye). Both packages run it: the shared managed filter code makes the
/// Skia package match the same references within the ordinary image tolerance. A missing reference
/// is written only when CREATE_SVG_FILTER_REFERENCES=1 is set (NoSkia suite); otherwise the test
/// fails.
/// </summary>
public class SvgFilterReferenceTests
{
    private const int Width = 480;
    private const int Height = 320;

    //Document times of the animated sample
    private static readonly double[] AnimationTimes = { 0.0, 1.3, 2.6 };

    /// <summary>Every rendering to compare, as xUnit theory data: the reference name, the sample and the time.</summary>
    public static IEnumerable<object[]> Renderings()
    {
        foreach (string name in SvgTestAssets.GetFilterSampleNames())
        {
            if (!name.StartsWith("anim-", StringComparison.Ordinal))
            {
                yield return new object[] { name, name, -1.0 };
                continue;
            }
            foreach (double t in AnimationTimes)
            {
                yield return new object[] { name + "-t" + t.ToString("0.##", CultureInfo.InvariantCulture), name, t };
            }
        }
    }

    //Draws a sample as a session element filling the frame, at a document time (or as loaded)
    internal static byte[] Render(string sampleName, double time)
    {
        var svg = new DrawingSvg();
        svg.Load(SvgTestAssets.GetFilterSvgPath(sampleName)).Should().BeTrue();
        var size = new Size(Width, Height);
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size, LayerOpacity = 255 });
        session.AddLayer("Svg", Color.White);
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, Width, Height));
        if (time >= 0)
        {
            shape.PlayDocumentAnimations = true;
            shape.Time = time;
        }
        return session.ExportPng(size, includeBackground: false);
    }

    [Theory]
    [MemberData(nameof(Renderings))]
    public void Every_filter_sample_matches_its_reference(string referenceName, string sampleName, double time)
    {
        //Arrange
        string referencePath = SvgTestAssets.GetFilterReferencePngPath(referenceName);

        //Act
        byte[] actual = Render(sampleName, time);
#if NOSKIA
        if (!File.Exists(referencePath) && Environment.GetEnvironmentVariable("CREATE_SVG_FILTER_REFERENCES") == "1")
        {
            File.WriteAllBytes(referencePath, actual);
        }
#endif

        //Assert
        File.Exists(referencePath).Should().BeTrue($"the reference {referenceName}.png is committed");
        ImageComparison.AssertSimilar(File.ReadAllBytes(referencePath), actual, $"SVG filter sample '{referenceName}'");
    }

    [Fact]
    public void Every_filter_sample_draws_without_warnings()
    {
        //Arrange + Act + Assert - every primitive the samples use is evaluated
        foreach (string name in SvgTestAssets.GetFilterSampleNames())
        {
            using var svg = new DrawingSvg();
            svg.Load(SvgTestAssets.GetFilterSvgPath(name)).Should().BeTrue();
            svg.RasterizeToPng(1f);
            svg.Warnings.Should().BeEmpty($"sample {name} uses only supported filter primitives");
        }
    }
}
