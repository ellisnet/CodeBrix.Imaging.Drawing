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
/// Renders the samples of tests/SvgAssets/Additions - documents that animate themselves (drawn
/// at several times) and the opted-in static additions (mix-blend-mode, non-scaling strokes,
/// text along paths) - and compares each with its committed reference, which this repository's
/// managed renderer produced (and a person checked by eye). Both packages run it: the NoSkia
/// package must match its own references within the ordinary image tolerance, the Skia package
/// within the same tolerance. A missing reference is written only when
/// CREATE_SVG_ADDITION_REFERENCES=1 is set (NoSkia suite); otherwise the test fails.
/// </summary>
public class SvgAdditionsReferenceTests
{
    //Name, features, output size, document times (null: drawn as loaded)
    private static readonly (string Name, DrawingSvgFeatures Features, int Width, int Height, double[] Times)[] Samples =
    {
        ("anim-smil-orbit", DrawingSvgFeatures.None, 480, 320, new[] { 0.0, 0.7, 1.9, 3.1 }),
        ("anim-css-spinner", DrawingSvgFeatures.None, 480, 320, new[] { 0.0, 0.3, 0.75, 1.1 }),
        ("blend-modes", DrawingSvgFeatures.MixBlendModes, 480, 240, null),
        ("non-scaling-stroke", DrawingSvgFeatures.NonScalingStrokes, 480, 240, null),
        ("text-path", DrawingSvgFeatures.None, 480, 320, null),
    };

    /// <summary>Every rendering to compare, as xUnit theory data: the reference name, the sample and the time.</summary>
    public static IEnumerable<object[]> Renderings()
    {
        foreach (var sample in Samples)
        {
            if (sample.Times == null)
            {
                yield return new object[] { sample.Name, sample.Name, -1.0 };
                continue;
            }
            foreach (double t in sample.Times)
            {
                yield return new object[] { sample.Name + "-t" + t.ToString("0.##", CultureInfo.InvariantCulture), sample.Name, t };
            }
        }
    }

    //Draws a sample as a session element filling the frame, at a document time (or as loaded)
    internal static byte[] Render(string sampleName, double time)
    {
        var sample = Array.Find(Samples, s => s.Name == sampleName);
        var svg = new DrawingSvg { Features = sample.Features };
        svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        svg.Load(SvgTestAssets.GetAdditionSvgPath(sampleName)).Should().BeTrue();
        var size = new Size(sample.Width, sample.Height);
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size, LayerOpacity = 255 });
        session.AddLayer("Svg", Color.White);
        DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(0, 0, sample.Width, sample.Height));
        if (time >= 0)
        {
            shape.PlayDocumentAnimations = true;
            shape.Time = time;
        }
        return session.ExportPng(size, includeBackground: false);
    }

    [Theory]
    [MemberData(nameof(Renderings))]
    public void Every_addition_sample_matches_its_reference(string referenceName, string sampleName, double time)
    {
        //Arrange
        string referencePath = SvgTestAssets.GetAdditionReferencePngPath(referenceName);

        //Act
        byte[] actual = Render(sampleName, time);
#if NOSKIA
        if (!File.Exists(referencePath) && Environment.GetEnvironmentVariable("CREATE_SVG_ADDITION_REFERENCES") == "1")
        {
            File.WriteAllBytes(referencePath, actual);
        }
#endif

        //Assert
        File.Exists(referencePath).Should().BeTrue($"the reference {referenceName}.png is committed");
        ImageComparison.AssertSimilar(File.ReadAllBytes(referencePath), actual, $"SVG addition '{referenceName}'");
    }
}
