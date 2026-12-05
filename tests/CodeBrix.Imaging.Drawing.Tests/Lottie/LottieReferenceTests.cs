using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Lottie;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Lottie;

/// <summary>
/// Draws the feature documents of tests/LottieAssets (written for this repository) as session
/// elements at chosen times and compares each with its committed reference in
/// tests/LottieAssets/References, which this repository's managed renderer produced and a person
/// checked by eye. Both packages run it, each within the ordinary image tolerance. A missing
/// reference is written only by the NoSkia suite when CREATE_LOTTIE_REFERENCES=1 is set; otherwise
/// the test fails.
/// </summary>
public class LottieReferenceTests
{
    private static readonly (string Name, double[] Times)[] Samples =
    {
        ("features-transforms", new[] { 0.4, 1.3 }),
        ("features-shapes", new[] { 0.4, 1.3 }),
        ("features-gradients", new[] { 0.4, 1.3 }),
        ("features-trim-repeater", new[] { 0.4, 1.3 }),
        ("features-masks-mattes", new[] { 0.4, 1.3 }),
        ("features-keyframes-image", new[] { 0.4, 1.3 }),
    };

    /// <summary>Every rendering to compare, as xUnit theory data: the reference name, the document and the session time.</summary>
    public static IEnumerable<object[]> Renderings()
    {
        foreach (var sample in Samples)
        {
            foreach (double t in sample.Times)
            {
                yield return new object[] { sample.Name + "-t" + t.ToString("0.0", CultureInfo.InvariantCulture), sample.Name, t };
            }
        }
    }

    /// <summary>The picture the keyframes document's image layer is given: a 64 x 48 checker with a red diagonal.</summary>
    internal static ImageSource CheckerPicture()
    {
        var rgba = new byte[64 * 48 * 4];
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int i = ((y * 64) + x) * 4;
                bool check = ((x / 8) + (y / 8)) % 2 == 0;
                bool diagonal = Math.Abs(x - (y * 4 / 3)) < 3;
                rgba[i] = (byte)(diagonal ? 220 : check ? 60 : 200);
                rgba[i + 1] = (byte)(diagonal ? 40 : check ? 120 : 210);
                rgba[i + 2] = (byte)(diagonal ? 40 : check ? 200 : 230);
                rgba[i + 3] = 255;
            }
        }
        return ImageSource.FromRgba(rgba, 64, 48);
    }

    //Draws a document filling a 240 x 240 frame (over white) at a session time
    internal static byte[] Render(string name, double time)
    {
        DrawingLottie lottie = DrawingLottie.FromJson(TestAssets.LottieJson(name));
        var size = new Size(240, 240);
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = size, LayerOpacity = 255, BackgroundFillColor = Color.White });
        session.AddLayer("Lottie", Color.White);
        DrawingLottieShape shape = session.DrawLottie(lottie, new RectangleF(0f, 0f, 240f, 240f));
        using ImageSource picture = CheckerPicture();
        shape.SetImage("photo", picture);
        session.Time = time;
        return session.ExportPng(size);
    }

    [Theory]
    [MemberData(nameof(Renderings))]
    public void Every_feature_document_matches_its_reference(string referenceName, string name, double time)
    {
        //Arrange
        string referencePath = Path.Combine(TestAssets.LottieAssetsDirectory, "References", referenceName + ".png");

        //Act
        byte[] actual = Render(name, time);
#if NOSKIA
        if (!File.Exists(referencePath) && Environment.GetEnvironmentVariable("CREATE_LOTTIE_REFERENCES") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(referencePath));
            File.WriteAllBytes(referencePath, actual);
        }
#endif

        //Assert
        File.Exists(referencePath).Should().BeTrue($"the reference {referenceName}.png is committed");
        ImageComparison.AssertSimilar(File.ReadAllBytes(referencePath), actual, $"Lottie document '{referenceName}'");
    }
}
