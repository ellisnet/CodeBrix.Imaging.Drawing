extern alias noskia;
extern alias skia;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Formats.Png;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;
using NA = noskia::CodeBrix.Imaging.Drawing.Animation;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using NSvg = CodeBrix.Imaging.Drawing.NoSkia.Svg;
using SA = skia::CodeBrix.Imaging.Drawing.Animation;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SSvg = CodeBrix.Imaging.Drawing.Svg;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Parity between the two packages' OWN SVG renderers - the Skia flavour's
/// CodeBrix.Imaging.Drawing.Svg and the NoSkia flavour's CodeBrix.Imaging.Drawing.NoSkia.Svg,
/// which compile the same scene compiler and the same facade source. Everything the shared code
/// COMPUTES must agree EXACTLY (round-trip text of every value): document bounds, declared sizes,
/// the whole scene tree, part bounds under overrides, the warnings and their messages, and the
/// public API itself. What the two backends DRAW (the sample documents, an embedded image,
/// positioned-glyph text, an SVG session element animated per part) is compared within the
/// repository's image tolerance. The comparison against the CodeBrix.SkiaSvg stack in
/// <see cref="SvgParityTests"/> stays as it is.
/// </summary>
public class SvgFlavourParityTests
{
    private static readonly Size Frame = new Size(400, 200);

    private const string PartsMarkup =
@"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""200"" height=""100"" viewBox=""0 0 200 100"">
  <defs><rect id=""tile"" width=""10"" height=""10"" fill=""#ffff00""/>
    <linearGradient id=""g"" x1=""0"" x2=""1""><stop offset=""0"" stop-color=""#ff8040""/><stop offset=""1"" stop-color=""#4080ff""/></linearGradient>
    <filter id=""glow"" x=""-50%"" y=""-50%"" width=""200%"" height=""200%""><feGaussianBlur stdDeviation=""3""/></filter>
  </defs>
  <rect id=""back"" x=""0"" y=""0"" width=""200"" height=""100"" fill=""#202030""/>
  <circle id=""halo"" cx=""110"" cy=""60"" r=""12"" fill=""#ffd060"" filter=""url(#glow)""/>
  <g id=""left"">
    <rect id=""arm"" x=""40"" y=""45"" width=""40"" height=""10"" fill=""url(#g)""/>
    <circle id=""dot"" cx=""40"" cy=""50"" r=""8"" fill=""#ffffff""/>
  </g>
  <rect id=""right"" x=""140"" y=""30"" width=""20"" height=""40"" rx=""4"" fill=""#00ff00""/>
  <path id=""line"" d=""M 10 90 C 60 60 140 120 190 90"" stroke=""#40a0ff"" stroke-width=""4"" fill=""none""/>
  <use id=""tileA"" xlink:href=""#tile"" x=""10"" y=""10""/>
  <use id=""tileB"" xlink:href=""#tile"" x=""180"" y=""10""/>
  <text id=""label"" x=""100"" y=""20"" text-anchor=""middle"" font-family=""Open Sans"" font-size=""14"" fill=""#ffffff"">Parts</text>
</svg>";

    private const string DegradingMarkup =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""200"" height=""100"" viewBox=""0 0 200 100"">
  <defs>
    <filter id=""m""><feMorphology operator=""dilate"" radius=""2""/></filter>
    <filter id=""t""><feTurbulence baseFrequency=""0.05"" numOctaves=""2""/></filter>
    <filter id=""l""><feDiffuseLighting kernelUnitLength=""2""><feDistantLight azimuth=""45"" elevation=""45""/></feDiffuseLighting></filter>
  </defs>
  <rect x=""10"" y=""10"" width=""50"" height=""50"" fill=""red"" filter=""url(#m)""/>
  <rect x=""70"" y=""10"" width=""50"" height=""50"" fill=""green"" filter=""url(#t)""/>
  <rect x=""130"" y=""10"" width=""50"" height=""50"" fill=""blue"" filter=""url(#l)""/>
  <text x=""10"" y=""90"" font-size=""16"">Hello</text>
</svg>";

    /// <summary>The sample names, as xUnit theory data.</summary>
    public static IEnumerable<object[]> SampleNames()
    {
        foreach (string name in SvgTestAssets.GetSampleNames())
        {
            yield return new object[] { name };
        }
    }

    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string Rect(float left, float top, float right, float bottom) => $"[{F(left)},{F(top)},{F(right)},{F(bottom)}]";

    private static string Matrix(Matrix3x2 m) => $"[{F(m.M11)},{F(m.M12)},{F(m.M21)},{F(m.M22)},{F(m.M31)},{F(m.M32)}]";

    private static string RectF(RectangleF r) => $"[{F(r.X)},{F(r.Y)},{F(r.Width)},{F(r.Height)}]";

    private static SSvg.DrawingSvg LoadSkia(string markup, bool fonts = true)
    {
        var svg = new SSvg.DrawingSvg();
        if (fonts) { svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath); }
        svg.FromSvg(markup).Should().BeTrue();
        return svg;
    }

    private static NSvg.DrawingSvg LoadNoSkia(string markup, bool fonts = true)
    {
        var svg = new NSvg.DrawingSvg();
        if (fonts) { svg.Fonts.RegisterFont(SvgTestAssets.TestFontPath); }
        svg.FromSvg(markup).Should().BeTrue();
        return svg;
    }

    //Everything the shared scene compiler and facade compute, as round-trip text
    private static string DescribeSkia(SSvg.DrawingSvg svg)
    {
        var text = new StringBuilder();
        text.AppendLine($"bounds {Rect(svg.Bounds.Left, svg.Bounds.Top, svg.Bounds.Right, svg.Bounds.Bottom)}");
        text.AppendLine($"declared {svg.DeclaredWidth} x {svg.DeclaredHeight}");
        foreach (SSvg.DrawingSvgNode node in svg.Scene.Traverse())
        {
            text.AppendLine($"{node.Kind} id={node.Id} el={node.ElementName} href={node.Href} visible={node.IsVisible} renderable={node.IsRenderable} "
                + $"geometry={Rect(node.GeometryBounds.Left, node.GeometryBounds.Top, node.GeometryBounds.Right, node.GeometryBounds.Bottom)} "
                + $"document={Rect(node.DocumentBounds.Left, node.DocumentBounds.Top, node.DocumentBounds.Right, node.DocumentBounds.Bottom)} "
                + $"transform={Matrix(node.Transform)} total={Matrix(node.TotalTransform)} children={node.Children.Count}");
        }
        return text.ToString();
    }

    private static string DescribeNoSkia(NSvg.DrawingSvg svg)
    {
        var text = new StringBuilder();
        text.AppendLine($"bounds {Rect(svg.Bounds.Left, svg.Bounds.Top, svg.Bounds.Right, svg.Bounds.Bottom)}");
        text.AppendLine($"declared {svg.DeclaredWidth} x {svg.DeclaredHeight}");
        foreach (NSvg.DrawingSvgNode node in svg.Scene.Traverse())
        {
            text.AppendLine($"{node.Kind} id={node.Id} el={node.ElementName} href={node.Href} visible={node.IsVisible} renderable={node.IsRenderable} "
                + $"geometry={Rect(node.GeometryBounds.Left, node.GeometryBounds.Top, node.GeometryBounds.Right, node.GeometryBounds.Bottom)} "
                + $"document={Rect(node.DocumentBounds.Left, node.DocumentBounds.Top, node.DocumentBounds.Right, node.DocumentBounds.Bottom)} "
                + $"transform={Matrix(node.Transform)} total={Matrix(node.TotalTransform)} children={node.Children.Count}");
        }
        return text.ToString();
    }

    private static List<string> Warnings(IEnumerable<object> warnings) => warnings.Select(w => w.ToString()).ToList();

    private static byte[] RawToPng(byte[] rgba)
    {
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(rgba, Frame.Width, Frame.Height, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    [Theory]
    [MemberData(nameof(SampleNames))]
    public void Every_sample_renders_alike_in_both_flavours(string sampleName)
    {
        //Arrange
        string path = SvgTestAssets.GetSvgPath(sampleName);
        using var skiaSvg = new SSvg.DrawingSvg();
        skiaSvg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        using var noSkiaSvg = new NSvg.DrawingSvg();
        noSkiaSvg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);

        //Act
        skiaSvg.Load(path).Should().BeTrue();
        noSkiaSvg.Load(path).Should().BeTrue();
        byte[] skiaPng = skiaSvg.RasterizeToPng(SvgTestAssets.RasterScale);
        byte[] noSkiaPng = noSkiaSvg.RasterizeToPng(SvgTestAssets.RasterScale);

        //Assert
        (double maxMean, double maxFraction) = SvgTestAssets.GetFlavourTolerance(sampleName);
        ImageComparison.AssertSimilar(skiaPng, noSkiaPng, $"SVG sample '{sampleName}' (Skia flavour vs NoSkia flavour)",
            maxMean, maxFraction);
    }

    [Theory]
    [MemberData(nameof(SampleNames))]
    public void Every_sample_compiles_to_the_same_scene_and_warnings_in_both_flavours(string sampleName)
    {
        //Arrange
        string markup = File.ReadAllText(SvgTestAssets.GetSvgPath(sampleName));
        using SSvg.DrawingSvg skiaSvg = LoadSkia(markup);
        using NSvg.DrawingSvg noSkiaSvg = LoadNoSkia(markup);

        //Act
        skiaSvg.RasterizeToPng(1f);
        noSkiaSvg.RasterizeToPng(1f);

        //Assert
        DescribeSkia(skiaSvg).Should().Be(DescribeNoSkia(noSkiaSvg));
        Warnings(skiaSvg.Warnings).Should().Equal(Warnings(noSkiaSvg.Warnings));
    }

    [Fact]
    public void Degradations_are_reported_alike_and_at_the_same_moment()
    {
        //Arrange - no fonts registered, and a lighting primitive whose kernelUnitLength is not
        //  honoured (the filter primitives themselves are drawn by both packages)
        using SSvg.DrawingSvg skiaSvg = LoadSkia(DegradingMarkup, fonts: false);
        using NSvg.DrawingSvg noSkiaSvg = LoadNoSkia(DegradingMarkup, fonts: false);
        List<string> skiaAtLoad = Warnings(skiaSvg.Warnings);
        List<string> noSkiaAtLoad = Warnings(noSkiaSvg.Warnings);

        //Act
        skiaSvg.RasterizeToPng(1f);
        noSkiaSvg.RasterizeToPng(1f);

        //Assert - filters report on the first render in both; the rest at load
        skiaAtLoad.Should().Equal(noSkiaAtLoad);
        skiaAtLoad.Should().HaveCount(1);
        Warnings(skiaSvg.Warnings).OrderBy(w => w, StringComparer.Ordinal)
            .Should().Equal(Warnings(noSkiaSvg.Warnings).OrderBy(w => w, StringComparer.Ordinal));
        skiaSvg.Warnings.Select(w => (int)w.Kind).Distinct().Count().Should().Be(2);
        ImageComparison.AssertSimilar(skiaSvg.RasterizeToPng(2f), noSkiaSvg.RasterizeToPng(2f), "degraded filters, no fonts");
    }

    [Fact]
    public void Positioned_glyph_text_and_an_embedded_image_render_alike()
    {
        //Arrange - a picture the CodeBrix.Imaging codec encodes, embedded as a data URI
        using var picture = new Image<Rgba32>(24, 16);
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 24; x++)
            {
                picture[x, y] = new Rgba32((byte)(x * 10), (byte)(y * 15), (byte)(255 - (x * 10)), (byte)(128 + (y * 8)));
            }
        }
        using var stream = new MemoryStream();
        picture.Save(stream, new PngEncoder());
        string markup =
$@"<svg xmlns=""http://www.w3.org/2000/svg"" xmlns:xlink=""http://www.w3.org/1999/xlink"" width=""240"" height=""120"" viewBox=""0 0 240 120"">
  <image x=""130"" y=""10"" width=""96"" height=""64"" xlink:href=""data:image/png;base64,{Convert.ToBase64String(stream.ToArray())}""/>
  <text x=""10"" y=""40"" font-family=""Open Sans"" font-size=""22"" fill=""#204060"">AVATAR fi</text>
  <text x=""120"" y=""100"" text-anchor=""middle"" font-family=""Open Sans"" font-size=""18"" fill=""#a02040"">Centred run</text>
</svg>";
        using var skiaSvg = new SSvg.DrawingSvg { TextEmission = SSvg.DrawingSvgTextEmission.PositionedGlyphs };
        skiaSvg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        using var noSkiaSvg = new NSvg.DrawingSvg { TextEmission = NSvg.DrawingSvgTextEmission.PositionedGlyphs };
        noSkiaSvg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);

        //Act
        skiaSvg.FromSvg(markup).Should().BeTrue();
        noSkiaSvg.FromSvg(markup).Should().BeTrue();

        //Assert
        ImageComparison.AssertSimilar(skiaSvg.RasterizeToPng(2f), noSkiaSvg.RasterizeToPng(2f),
            "positioned glyphs and an embedded image");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.7)]
    [InlineData(1.5)]
    public void An_svg_element_animated_per_part_draws_alike_and_places_its_parts_identically(double time)
    {
        //Arrange
        using SSvg.DrawingSvg skiaSvg = LoadSkia(PartsMarkup);
        using NSvg.DrawingSvg noSkiaSvg = LoadNoSkia(PartsMarkup);
        using var skiaSession = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        skiaSession.AddLayer("Svg", Color.White);
        using var noSkiaSession = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        noSkiaSession.AddLayer("Svg", Color.White);
        SSvg.DrawingSvgShape skiaShape = SSvg.DrawingSvgSessionExtensions.DrawSvg(skiaSession, skiaSvg, new RectangleF(0, 0, 400, 200));
        NSvg.DrawingSvgShape noSkiaShape = NSvg.DrawingSvgSessionExtensions.DrawSvg(noSkiaSession, noSkiaSvg, new RectangleF(0, 0, 400, 200));
        skiaShape.BindPart(skiaSession.Animations, "left", SM.AnimatedProperty.Rotation, new SA.FloatTrack { { 0, 0f }, { 2, 120f } });
        noSkiaShape.BindPart(noSkiaSession.Animations, "left", NM.AnimatedProperty.Rotation, new NA.FloatTrack { { 0, 0f }, { 2, 120f } });
        skiaShape.BindPart(skiaSession.Animations, "right", SM.AnimatedProperty.Position, new SA.PointTrack { { 0, new PointF(0, 0) }, { 2, new PointF(-60, 10) } });
        noSkiaShape.BindPart(noSkiaSession.Animations, "right", NM.AnimatedProperty.Position, new NA.PointTrack { { 0, new PointF(0, 0) }, { 2, new PointF(-60, 10) } });
        skiaShape.BindPart(skiaSession.Animations, "line", SM.AnimatedProperty.TrimEnd, new SA.FloatTrack { { 0, 0f }, { 2, 1f } });
        noSkiaShape.BindPart(noSkiaSession.Animations, "line", NM.AnimatedProperty.TrimEnd, new NA.FloatTrack { { 0, 0f }, { 2, 1f } });
        skiaShape.BindPart(skiaSession.Animations, "tileB", SM.AnimatedProperty.Opacity, new SA.FloatTrack { { 0, 1f }, { 2, 0.2f } });
        noSkiaShape.BindPart(noSkiaSession.Animations, "tileB", NM.AnimatedProperty.Opacity, new NA.FloatTrack { { 0, 1f }, { 2, 0.2f } });
        skiaShape.BindPart(skiaSession.Animations, "halo", SM.AnimatedProperty.Position, new SA.PointTrack { { 0, new PointF(0, 0) }, { 2, new PointF(-30, -30) } });
        noSkiaShape.BindPart(noSkiaSession.Animations, "halo", NM.AnimatedProperty.Position, new NA.PointTrack { { 0, new PointF(0, 0) }, { 2, new PointF(-30, -30) } });
        skiaShape.GetPart("dot").ScaleX = 1.5f;
        noSkiaShape.GetPart("dot").ScaleX = 1.5f;

        //Act
        skiaSession.Time = time;
        noSkiaSession.Time = time;
        byte[] skiaFrame = skiaSession.ExportPixels(Frame, includeBackground: false);
        byte[] noSkiaFrame = noSkiaSession.ExportPixels(Frame, includeBackground: false);

        //Assert
        foreach (string id in new[] { "back", "halo", "left", "arm", "dot", "right", "line", "tileA", "tileB", "tile", "label" })
        {
            RectangleF? skiaBounds = skiaShape.GetPartBounds(id);
            RectangleF? noSkiaBounds = noSkiaShape.GetPartBounds(id);
            RectF(skiaBounds.Value).Should().Be(RectF(noSkiaBounds.Value), id);
        }
        skiaShape.GetPartIds().Should().Equal(noSkiaShape.GetPartIds());
        RectF(skiaShape.ContentBounds).Should().Be(RectF(noSkiaShape.ContentBounds));
        ImageComparison.AssertSimilar(RawToPng(skiaFrame), RawToPng(noSkiaFrame), $"SVG element at t={time}");
    }

    private const string SelfAnimatingMarkup =
@"<svg xmlns=""http://www.w3.org/2000/svg"" width=""200"" height=""100"" viewBox=""0 0 200 100"">
  <style>
    .spin { animation: spin 2s linear infinite; transform-box: fill-box; transform-origin: center; }
    @keyframes spin { to { transform: rotate(360deg); } }
    #pulse { animation: pulse 1s ease-in-out infinite alternate; }
    @keyframes pulse { from { opacity: 0.2; fill: #ff4040; } to { opacity: 1; fill: #40ff40; } }
  </style>
  <path id=""track"" d=""M 20 80 C 60 10 140 10 180 80"" fill=""none"" stroke=""#808080""/>
  <rect class=""spin"" x=""30"" y=""20"" width=""24"" height=""24"" fill=""#4060ff""/>
  <circle id=""pulse"" cx=""100"" cy=""60"" r=""14""/>
  <g id=""group"" fill=""#ffffff""><rect x=""140"" y=""20"" width=""20"" height=""20""/><rect x=""165"" y=""20"" width=""20"" height=""20"" fill=""#000""/>
    <animate attributeName=""fill"" values=""#ff0000;#0000ff;#ff0000"" dur=""3s"" repeatCount=""indefinite""/></g>
  <polygon id=""car"" points=""-6,-4 6,0 -6,4"" fill=""#ffa000""><animateMotion dur=""3s"" rotate=""auto"" repeatCount=""indefinite"" keyPoints=""0;1"" keyTimes=""0;1"" calcMode=""linear""><mpath href=""#track""/></animateMotion></polygon>
  <line x1=""10"" y1=""95"" x2=""190"" y2=""95"" stroke=""#ffffff"" stroke-width=""3"" stroke-dasharray=""10 5"">
    <animate attributeName=""stroke-dashoffset"" from=""0"" to=""30"" dur=""1s"" repeatCount=""indefinite""/>
    <animate attributeName=""stroke-width"" values=""1;4;1"" dur=""2s"" repeatCount=""indefinite""/></line>
</svg>";

    //Every part's evaluated override at a time, as round-trip text
    private static string DescribeFrame(IEnumerable<KeyValuePair<string, object>> parts)
    {
        var text = new StringBuilder();
        foreach (KeyValuePair<string, object> kv in parts.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            text.Append(kv.Key).Append(':');
            foreach (PropertyInfo property in kv.Value.GetType().GetProperties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                object value = property.GetValue(kv.Value);
                string shown = value switch
                {
                    null => "-",
                    float f => F(f),
                    Matrix3x2 m => Matrix(m),
                    IEnumerable<float> list => "[" + String.Join(",", list.Select(F)) + "]",
                    _ => value.ToString(),
                };
                text.Append(' ').Append(property.Name).Append('=').Append(shown);
            }
            text.AppendLine();
        }
        return text.ToString();
    }

    [Fact]
    public void A_documents_own_animation_evaluates_identically_in_both_flavours()
    {
        //Arrange
        var markups = new List<string> { SelfAnimatingMarkup };
        markups.AddRange(new[] { "anim-smil-orbit", "anim-css-spinner" }.Select(n => File.ReadAllText(SvgTestAssets.GetAdditionSvgPath(n))));

        foreach (string markup in markups)
        {
            using SSvg.DrawingSvg skiaSvg = LoadSkia(markup);
            using NSvg.DrawingSvg noSkiaSvg = LoadNoSkia(markup);
            for (double t = 0; t < 4.0; t += 0.37)
            {
                //Act
                string skia = DescribeFrame(skiaSvg.EvaluateAnimations(t).Parts.Select(kv => new KeyValuePair<string, object>(kv.Key, kv.Value)));
                string noSkia = DescribeFrame(noSkiaSvg.EvaluateAnimations(t).Parts.Select(kv => new KeyValuePair<string, object>(kv.Key, kv.Value)));

                //Assert
                skia.Should().Be(noSkia, $"t={t}");
                skia.Length.Should().BeGreaterThan(0);
            }
            skiaSvg.HasAnimations.Should().Be(noSkiaSvg.HasAnimations);
            skiaSvg.SmilAnimationCount.Should().Be(noSkiaSvg.SmilAnimationCount);
            skiaSvg.CssAnimationCount.Should().Be(noSkiaSvg.CssAnimationCount);
            skiaSvg.AnimationDuration.Should().Be(noSkiaSvg.AnimationDuration);
            Warnings(skiaSvg.Warnings).Should().Equal(Warnings(noSkiaSvg.Warnings));
        }
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.45)]
    [InlineData(1.3)]
    [InlineData(2.2)]
    [InlineData(2.95)]
    public void A_self_animating_document_draws_alike_in_both_flavours(double time)
    {
        //Arrange
        using SSvg.DrawingSvg skiaSvg = LoadSkia(SelfAnimatingMarkup);
        using NSvg.DrawingSvg noSkiaSvg = LoadNoSkia(SelfAnimatingMarkup);
        using var skiaSession = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        skiaSession.AddLayer("Svg", Color.White);
        using var noSkiaSession = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255 });
        noSkiaSession.AddLayer("Svg", Color.White);
        SSvg.DrawingSvgShape skiaShape = SSvg.DrawingSvgSessionExtensions.DrawSvg(skiaSession, skiaSvg, new RectangleF(0, 0, 400, 200));
        NSvg.DrawingSvgShape noSkiaShape = NSvg.DrawingSvgSessionExtensions.DrawSvg(noSkiaSession, noSkiaSvg, new RectangleF(0, 0, 400, 200));
        skiaShape.BindDocumentAnimations(skiaSession.Animations);
        noSkiaShape.BindDocumentAnimations(noSkiaSession.Animations);

        //Act
        skiaSession.Time = time;
        noSkiaSession.Time = time;
        byte[] skiaFrame = skiaSession.ExportPixels(Frame, includeBackground: false);
        byte[] noSkiaFrame = noSkiaSession.ExportPixels(Frame, includeBackground: false);

        //Assert
        RectF(skiaShape.GetPartBounds("pulse").Value).Should().Be(RectF(noSkiaShape.GetPartBounds("pulse").Value));
        RectF(skiaShape.GetPartBounds("car").Value).Should().Be(RectF(noSkiaShape.GetPartBounds("car").Value));
        ImageComparison.AssertSimilar(RawToPng(skiaFrame), RawToPng(noSkiaFrame), $"self-animating document at t={time}");
    }

    [Fact]
    public void The_document_box_and_drawn_bounds_are_identical_in_both_flavours()
    {
        //Arrange
        var markups = new List<string>
        {
            @"<svg xmlns=""http://www.w3.org/2000/svg""><rect x=""-12"" y=""-8"" width=""24"" height=""16"" fill=""#f00""/></svg>",
            @"<svg xmlns=""http://www.w3.org/2000/svg""><line x1=""10"" y1=""20"" x2=""30"" y2=""20"" stroke=""#000"" stroke-width=""4"" stroke-linecap=""square""/></svg>",
            @"<svg xmlns=""http://www.w3.org/2000/svg""><filter id=""b""><feGaussianBlur stdDeviation=""2""/></filter><rect x=""10"" y=""10"" width=""20"" height=""20"" filter=""url(#b)""/></svg>",
        };
        markups.AddRange(SvgTestAssets.GetSampleNames().Select(n => File.ReadAllText(SvgTestAssets.GetSvgPath(n))));
        markups.AddRange(new[] { "blend-modes", "non-scaling-stroke", "text-path" }.Select(n => File.ReadAllText(SvgTestAssets.GetAdditionSvgPath(n))));

        foreach (string markup in markups)
        {
            using SSvg.DrawingSvg skiaSvg = LoadSkia(markup);
            using NSvg.DrawingSvg noSkiaSvg = LoadNoSkia(markup);

            //Act
            string skia = $"{skiaSvg.DeclaresSize} {(skiaSvg.DrawnBounds is RectangleF a ? RectF(a) : "-")} {(skiaSvg.NaturalSource is RectangleF b ? RectF(b) : "-")} {RectF(skiaSvg.NaturalBounds)}";
            string noSkia = $"{noSkiaSvg.DeclaresSize} {(noSkiaSvg.DrawnBounds is RectangleF c ? RectF(c) : "-")} {(noSkiaSvg.NaturalSource is RectangleF d ? RectF(d) : "-")} {RectF(noSkiaSvg.NaturalBounds)}";

            //Assert
            skia.Should().Be(noSkia);
        }
    }

    [Fact]
    public void Variable_font_instances_lay_out_identically_and_draw_alike_in_both_flavours()
    {
        //Arrange - a variable font registered without axis values serves each weight, width and
        //  slope the text asks for; the glyph outlines are the shared loader's
        string fonts = Path.Combine(SvgTestAssets.AssetsDirectory, "Fonts");
        const string markup = @"<svg xmlns=""http://www.w3.org/2000/svg"" width=""360"" height=""200"" viewBox=""0 0 360 200"">
  <text x=""10"" y=""40"" font-family=""Roboto"" font-size=""30"" font-weight=""100"">Thin 100</text>
  <text x=""10"" y=""80"" font-family=""Roboto"" font-size=""30"" font-weight=""bold"">Bold 700</text>
  <text x=""10"" y=""120"" font-family=""Roboto"" font-size=""30"" font-weight=""900"" font-stretch=""condensed"">Black condensed</text>
  <text x=""10"" y=""160"" font-family=""Roboto"" font-size=""30"" font-weight=""500"">Medium 500</text>
</svg>";
        using var skiaSvg = new SSvg.DrawingSvg();
        skiaSvg.Fonts.RegisterFont(Path.Combine(fonts, "Roboto-Regular.ttf"));
        skiaSvg.Fonts.RegisterFont(Path.Combine(fonts, "Roboto.ttf"));
        using var noSkiaSvg = new NSvg.DrawingSvg();
        noSkiaSvg.Fonts.RegisterFont(Path.Combine(fonts, "Roboto-Regular.ttf"));
        noSkiaSvg.Fonts.RegisterFont(Path.Combine(fonts, "Roboto.ttf"));

        //Act
        skiaSvg.FromSvg(markup).Should().BeTrue();
        noSkiaSvg.FromSvg(markup).Should().BeTrue();

        //Assert - the ink of every glyph exactly; the replacement reported alike; drawn alike
        RectF(skiaSvg.DrawnBounds.Value).Should().Be(RectF(noSkiaSvg.DrawnBounds.Value));
        Warnings(skiaSvg.Warnings).Should().Equal(Warnings(noSkiaSvg.Warnings));
        skiaSvg.Fonts.Warnings.Should().Equal(noSkiaSvg.Fonts.Warnings);
        ImageComparison.AssertSimilar(skiaSvg.RasterizeToPng(2f), noSkiaSvg.RasterizeToPng(2f), "variable-font SVG text (Skia flavour vs NoSkia flavour)");
    }

    [Theory]
    [InlineData("blend-modes", 1)]
    [InlineData("non-scaling-stroke", 2)]
    [InlineData("text-path", 0)]
    public void The_opted_in_static_additions_draw_alike_in_both_flavours(string sampleName, int features)
    {
        //Arrange
        string path = SvgTestAssets.GetAdditionSvgPath(sampleName);
        using var skiaSvg = new SSvg.DrawingSvg { Features = (SSvg.DrawingSvgFeatures)features };
        skiaSvg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        using var noSkiaSvg = new NSvg.DrawingSvg { Features = (NSvg.DrawingSvgFeatures)features };
        noSkiaSvg.Fonts.RegisterFont(SvgTestAssets.TestFontPath);

        //Act
        skiaSvg.Load(path).Should().BeTrue();
        noSkiaSvg.Load(path).Should().BeTrue();

        //Assert
        ImageComparison.AssertSimilar(skiaSvg.RasterizeToPng(2f), noSkiaSvg.RasterizeToPng(2f), $"addition '{sampleName}' (Skia flavour vs NoSkia flavour)");
        DescribeSkia(skiaSvg).Should().Be(DescribeNoSkia(noSkiaSvg));
    }

    //A type as the consumer reads it, with the engine types of each flavour folded onto one name
    private static string Neutral(Type type)
    {
        if (type.IsByRef) { return Neutral(type.GetElementType()) + "&"; }
        if (type.IsArray) { return Neutral(type.GetElementType()) + "[]"; }
        if (type.IsGenericType)
        {
            string name = type.Name.Substring(0, type.Name.IndexOf('`'));
            return $"{name}<{String.Join(",", type.GetGenericArguments().Select(Neutral))}>";
        }
        if (type.Namespace == "SkiaSharp" && type.Name.StartsWith("SK", StringComparison.Ordinal))
        {
            return "Drawing" + type.Name.Substring(2);
        }
        if (type.Namespace == "CodeBrix.GraphicsCore.Skia" && type.Name.StartsWith("Gfx", StringComparison.Ordinal))
        {
            return "Drawing" + type.Name.Substring(3);
        }
        return type.Name;
    }

    //The NoSkia package's one documented extra: the obsolete earlier name of SvgFontRegistry
    private const string ObsoleteNoSkiaRegistry = "CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering.NoSkiaFontRegistry";

    private static List<string> Surface(Assembly assembly)
    {
        var lines = new List<string>();
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (Type type in assembly.GetExportedTypes())
        {
            if (type.FullName == ObsoleteNoSkiaRegistry) { continue; }
            string typeName = Neutral(type);
            lines.Add($"type {typeName} : {(type.BaseType == null ? "-" : Neutral(type.BaseType))}");
            foreach (MemberInfo member in type.GetMembers(Flags))
            {
                switch (member)
                {
                    case MethodBase method when !(method is MethodInfo info && info.IsSpecialName):
                        lines.Add($"{typeName}.{(method.IsConstructor ? ".ctor" : method.Name)}("
                            + String.Join(",", method.GetParameters().Select(p => Neutral(p.ParameterType) + " " + p.Name))
                            + ")" + (method is MethodInfo m ? " : " + Neutral(m.ReturnType) : ""));
                        break;
                    case PropertyInfo property:
                        lines.Add($"{typeName}.{property.Name} : {Neutral(property.PropertyType)} {(property.CanWrite && property.SetMethod.IsPublic ? "get/set" : "get")}");
                        break;
                    case FieldInfo field:
                        lines.Add($"{typeName}.{field.Name} = {(field.IsStatic ? field.GetValue(null) : Neutral(field.FieldType))}");
                        break;
                }
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    [Fact]
    public void Both_flavours_export_the_same_svg_api()
    {
        //Arrange
        Assembly skiaAssembly = typeof(SSvg.DrawingSvg).Assembly;
        Assembly noSkiaAssembly = typeof(NSvg.DrawingSvg).Assembly;

        //Act
        List<string> skia = Surface(skiaAssembly);
        List<string> noSkia = Surface(noSkiaAssembly);

        //Assert - the same types and members (the font registry is SvgFontRegistry in both); only
        //  the namespaces and the engine types differ, as for the rest of the toolkit. The NoSkia
        //  package also keeps the obsolete earlier name NoSkiaFontRegistry - and nothing else extra
        skia.Should().Equal(noSkia);
        noSkiaAssembly.GetExportedTypes().Select(t => t.FullName).Where(n => n.EndsWith("FontRegistry", StringComparison.Ordinal))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Should().Equal(ObsoleteNoSkiaRegistry, "CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering.SvgFontRegistry");
        skiaAssembly.GetExportedTypes().Select(t => t.FullName).Where(n => n.EndsWith("FontRegistry", StringComparison.Ordinal))
            .Should().Equal("CodeBrix.Imaging.Drawing.Svg.Rendering.SvgFontRegistry");
        skiaAssembly.GetExportedTypes().Select(t => t.Namespace).Distinct().OrderBy(n => n, StringComparer.Ordinal)
            .Should().Equal("CodeBrix.Imaging.Drawing.Svg", "CodeBrix.Imaging.Drawing.Svg.Rendering");
    }
}
