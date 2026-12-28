extern alias graphicscore;
extern alias skia;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using SilverAssertions;
using Xunit;
using GImages = graphicscore::CodeBrix.Imaging.Drawing.Images;
using GL = graphicscore::CodeBrix.Imaging.Drawing.Lottie;
using GSession = graphicscore::CodeBrix.Imaging.Drawing.DrawingSession;
using GSessionOptions = graphicscore::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using GSvg = graphicscore::CodeBrix.Imaging.Drawing.Svg;
using SImages = skia::CodeBrix.Imaging.Drawing.Images;
using SL = skia::CodeBrix.Imaging.Drawing.Lottie;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SSvg = CodeBrix.Imaging.Drawing.Svg;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// The third leg of the three-way parity: the GraphicsCore flavour (CodeBrix.Imaging.Drawing.GraphicsCore,
/// alias <c>graphicscore</c>) against the Skia flavour (alias <c>skia</c>), in one process. The two compile
/// the SAME sources against two builds of Skia m159 (SkiaSharp's natives and CodeBrix.GraphicsCore's), so
/// they must export the same API (apart from the names of <see cref="GraphicsCoreNames" />) and draw the same
/// pictures - sessions, frames, masks, every SVG sample and every Lottie document - within the ordinary image tolerance and, measured on Linux x64, byte for byte
/// (<see cref="AssertSame" /> checks both). The GraphicsCore flavour against the NoSkia flavour is the
/// whole parity suite again: tests/CodeBrix.Imaging.Drawing.GraphicsCore.ParityTests.
/// </summary>
public class GraphicsCoreFlavourParityTests
{
    private static readonly string LottieAssets = Path.GetFullPath(Path.Combine(SvgTestAssets.AssetsDirectory, "..", "LottieAssets"));

    private static readonly string[] LottieDocuments =
    {
        "basics", "masks-mattes", "not-drawn", "repeater", "solid-image", "features-transforms", "features-shapes",
        "features-gradients", "features-trim-repeater", "features-masks-mattes", "features-keyframes-image",
    };

    //The public members whose names differ between the two flavours: what the Skia flavour names after
    //  SkiaSharp's types, the GraphicsCore flavour names after CodeBrix.GraphicsCore's Gfx types. The
    //  signatures are the same, and nothing else differs
    private static readonly Dictionary<string, string> GraphicsCoreNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ToGfxColor"] = "ToSKColor",
        ["ToGfxPoint"] = "ToSKPoint",
        ["ToGfxPointI"] = "ToSKPointI",
        ["ToGfxRect"] = "ToSKRect",
        ["ToGfxSize"] = "ToSKSize",
        ["ToGfxSizeI"] = "ToSKSizeI",
        ["ToGfxPath"] = "ToSkiaPath",
        ["FromGfxPath"] = "FromSkiaPath",
        ["FromGfxBitmap"] = "FromSkiaBitmap",
        ["GetBackgroundFillColorAsGfx"] = "GetBackgroundFillColorAsSkia",
        ["GetCalibrationSizeAsGfx"] = "GetCalibrationSizeAsSkia",
        ["GetColorAsGfx"] = "GetColorAsSkia",
        ["GetDefaultCalibrationSizeAsGfx"] = "GetDefaultCalibrationSizeAsSkia",
        ["GetDefaultExportSizeAsGfx"] = "GetDefaultExportSizeAsSkia",
        ["GetLastCanvasSizeAsGfx"] = "GetLastCanvasSizeAsSkia",
        ["GetLastDrawingRectAsGfx"] = "GetLastDrawingRectAsSkia",
        ["GetPointsAsGfx"] = "GetPointsAsSkia",
        ["GetSurfaceClearColorAsGfx"] = "GetSurfaceClearColorAsSkia",
    };

    //The ordinary image tolerance, and then the stronger statement: the two builds of Skia rasterise alike
    private static void AssertSame(byte[] skiaPng, byte[] graphicsCorePng, string label)
    {
        ImageComparison.AssertSimilar(skiaPng, graphicsCorePng, label + " (Skia flavour vs GraphicsCore flavour)");
        ImageComparison.Stats stats = ImageComparison.Compare(skiaPng, graphicsCorePng);
        Assert.True(stats.MaxDelta == 0, $"{label}: the GraphicsCore flavour drew different pixels from the Skia flavour ({stats}).");
    }

    [Fact]
    public void The_graphicscore_flavour_is_its_own_assembly_drawing_through_codebrix_graphicscore()
    {
        //Arrange
        MethodInfo skiaRender = typeof(SSession).GetMethods().First(m => m.Name == "Render" && m.GetParameters()[0].ParameterType.Name == "SKCanvas");
        MethodInfo graphicsCoreRender = typeof(GSession).GetMethods().First(m => m.Name == "Render" && m.GetParameters()[0].ParameterType.Name == "GfxCanvas");

        //Act
        Type skiaCanvas = skiaRender.GetParameters()[0].ParameterType;
        Type graphicsCoreCanvas = graphicsCoreRender.GetParameters()[0].ParameterType;

        //Assert
        typeof(SSession).Assembly.GetName().Name.Should().Be("CodeBrix.Imaging.Drawing");
        typeof(GSession).Assembly.GetName().Name.Should().Be("CodeBrix.Imaging.Drawing.GraphicsCore");
        typeof(SSvg.DrawingSvg).Assembly.GetName().Name.Should().Be("CodeBrix.Imaging.Drawing.Svg");
        typeof(GSvg.DrawingSvg).Assembly.GetName().Name.Should().Be("CodeBrix.Imaging.Drawing.GraphicsCore.Svg");
        skiaCanvas.FullName.Should().Be("SkiaSharp.SKCanvas");
        skiaCanvas.Assembly.GetName().Name.Should().Be("SkiaSharp");
        graphicsCoreCanvas.FullName.Should().Be("CodeBrix.GraphicsCore.Skia.GfxCanvas");
        graphicsCoreCanvas.Assembly.GetName().Name.Should().Be("CodeBrix.GraphicsCore");
    }

    [Fact]
    public void Both_skia_based_flavours_export_the_same_api()
    {
        //Act
        List<string> skia = Surface(typeof(SSession).Assembly);
        List<string> graphicsCore = Surface(typeof(GSession).Assembly);

        //Assert
        skia.Should().NotBeEmpty();
        graphicsCore.Should().Equal(skia);
    }

    [Fact]
    public void The_members_named_after_the_backend_types_say_gfx_in_the_graphicscore_flavour_and_sk_in_the_skia_flavour()
    {
        //Act
        List<string> skia = MemberNames(typeof(SSession).Assembly);
        List<string> graphicsCore = MemberNames(typeof(GSession).Assembly);

        //Assert - every name of the table is really exported by its flavour, and by no other
        foreach ((string gfxName, string skiaName) in GraphicsCoreNames)
        {
            graphicsCore.Should().Contain(gfxName);
            graphicsCore.Should().NotContain(skiaName);
            skia.Should().Contain(skiaName);
            skia.Should().NotContain(gfxName);
        }
    }

    [Fact]
    public void Both_skia_based_svg_assemblies_export_the_same_api()
    {
        //Act
        List<string> skia = Surface(typeof(SSvg.DrawingSvg).Assembly);
        List<string> graphicsCore = Surface(typeof(GSvg.DrawingSvg).Assembly);

        //Assert
        skia.Should().NotBeEmpty();
        graphicsCore.Should().Equal(skia);
    }

    [Fact]
    public void Session_scenarios_draw_the_same_pixels()
    {
        //Arrange
        byte[] background = SessionParityTests.CreateBackgroundPng(400, 300);
        var scenarios = new (string Label, Action<ISessionAdapter> Build, Func<ISessionAdapter, byte[]> Export)[]
        {
            ("highlighter strokes", SessionParityTests.BuildHighlighterScenario, s => s.ExportPng(new Size(400, 300))),
            ("shape catalog", SessionParityTests.BuildShapeCatalogScenario, s => s.ExportPng(new Size(400, 300))),
            ("shape catalog over transparency", SessionParityTests.BuildShapeCatalogScenario, s => s.ExportPng(new Size(320, 240), false)),
            ("background image with strokes", s =>
            {
                s.AddLayer("Notes", Color.FromRgb(240, 200, 20));
                s.SetBackgroundImage(background);
                s.SetStrokeWidth(35f);
                s.StrokeThrough(new (float, float)[] { (0.15f, 0.2f), (0.5f, 0.5f), (0.85f, 0.3f) });
                s.DrawArrow(200, 700, 500, 480, thickness: 20);
            }, s => s.ExportPng(new Size(400, 300))),
        };

        foreach ((string label, Action<ISessionAdapter> build, Func<ISessionAdapter, byte[]> export) in scenarios)
        {
            using var skia = new SkiaSessionAdapter();
            using var graphicsCore = new GraphicsCoreSessionAdapter();
            build(skia);
            build(graphicsCore);

            //Act + Assert
            AssertSame(export(skia), export(graphicsCore), label);
        }
    }

    [Fact]
    public void Frames_text_masks_and_overlays_draw_the_same_pixels()
    {
        //Arrange
        using var skia = new SkiaFrameAdapter(new Size(800, 600));
        using var graphicsCore = new GraphicsCoreFrameAdapter(new Size(800, 600));
        foreach (IFrameAdapter session in new IFrameAdapter[] { skia, graphicsCore })
        {
            FrameParityTests.BuildMaskScene(session);
            FrameParityTests.BuildGradientScene(session);
            session.RegisterFont(SvgTestAssets.TestFontPath);
            session.AddLayer("Text", Color.White);
            session.DrawText("Venus Rosette", 40, 110, 80, Color.FromRgb(242, 228, 242), 0, 0.02f);
            session.DrawText("EARTH YEARS  VENUS YEARS", 400, 200, 28, Color.FromRgb(160, 140, 178), 1, 0.2f);
            session.SetLayerOpacity("Top", 0.6f);
        }

        var size = new Size(400, 300);

        //Act + Assert
        AssertSame(skia.ExportPng(size, true), graphicsCore.ExportPng(size, true), "frame over its background");
        AssertSame(skia.ExportPng(size, false), graphicsCore.ExportPng(size, false), "frame over transparency");
        AssertSame(skia.ExportPngWithOverlay(size, true, "InstagramReelsAd", Color.FromRgba(255, 48, 96, 110)),
            graphicsCore.ExportPngWithOverlay(size, true, "InstagramReelsAd", Color.FromRgba(255, 48, 96, 110)), "safe-area overlay");
        skia.ExportPixels(size, false).Should().Equal(graphicsCore.ExportPixels(size, false));
        skia.ExportMask(size, "Top").Should().Equal(graphicsCore.ExportMask(size, "Top"));
    }

    /// <summary>Every sample SVG, every filter sample and every addition sample, as xUnit theory data.</summary>
    public static IEnumerable<object[]> SvgDocuments()
    {
        foreach (string name in SvgTestAssets.GetSampleNames()) yield return new object[] { SvgTestAssets.GetSvgPath(name) };
        foreach (string name in SvgTestAssets.GetFilterSampleNames()) yield return new object[] { SvgTestAssets.GetFilterSvgPath(name) };
        foreach (string path in Directory.GetFiles(SvgTestAssets.AdditionsDirectory, "*.svg").OrderBy(p => p, StringComparer.Ordinal))
        {
            yield return new object[] { path };
        }
    }

    [Theory]
    [MemberData(nameof(SvgDocuments))]
    public void Every_svg_document_draws_the_same_pixels(string path)
    {
        //Arrange
        using var skiaSvg = new SSvg.DrawingSvg();
        using var graphicsCoreSvg = new GSvg.DrawingSvg();
        skiaSvg.Load(path).Should().BeTrue();
        graphicsCoreSvg.Load(path).Should().BeTrue();

        //Act
        byte[] skiaPng = skiaSvg.RasterizeToPng(SvgTestAssets.RasterScale);
        byte[] graphicsCorePng = graphicsCoreSvg.RasterizeToPng(SvgTestAssets.RasterScale);

        //Assert
        AssertSame(skiaPng, graphicsCorePng, "SVG '" + Path.GetFileName(path) + "'");
        graphicsCoreSvg.Warnings.Select(w => w.Kind + ": " + w.Message).Should().Equal(skiaSvg.Warnings.Select(w => w.Kind + ": " + w.Message));
    }

    /// <summary>The Lottie documents and session times drawn, as xUnit theory data.</summary>
    public static IEnumerable<object[]> LottieDrawings()
    {
        foreach (string name in LottieDocuments)
        {
            foreach (double t in new[] { 0.2d, 1.1d }) yield return new object[] { name, t };
        }
    }

    [Theory]
    [MemberData(nameof(LottieDrawings))]
    public void Every_lottie_document_draws_the_same_pixels(string name, double time)
    {
        //Arrange
        string json = File.ReadAllText(Path.Combine(LottieAssets, name + ".json"));
        var frame = new Size(240, 240);
        byte[] checker = CheckerRgba();
        using var skia = new SSession(new SSessionOptions { CalibrationSize = frame, LayerOpacity = 255, BackgroundFillColor = Color.White });
        using var graphicsCore = new GSession(new GSessionOptions { CalibrationSize = frame, LayerOpacity = 255, BackgroundFillColor = Color.White });
        skia.AddLayer("Lottie", Color.White);
        graphicsCore.AddLayer("Lottie", Color.White);
        SL.DrawingLottieShape skiaShape = SL.DrawingLottieSessionExtensions.DrawLottie(skia, SL.DrawingLottie.FromJson(json), new RectangleF(0f, 0f, 240f, 240f));
        GL.DrawingLottieShape graphicsCoreShape = GL.DrawingLottieSessionExtensions.DrawLottie(graphicsCore, GL.DrawingLottie.FromJson(json), new RectangleF(0f, 0f, 240f, 240f));
        using SImages.ImageSource skiaPicture = SImages.ImageSource.FromRgba(checker, 64, 48);
        using GImages.ImageSource graphicsCorePicture = GImages.ImageSource.FromRgba(checker, 64, 48);
        skiaShape.SetImage("photo", skiaPicture);
        skiaShape.SetImage("picture", skiaPicture);
        graphicsCoreShape.SetImage("photo", graphicsCorePicture);
        graphicsCoreShape.SetImage("picture", graphicsCorePicture);

        //Act
        skia.Time = time;
        graphicsCore.Time = time;

        //Assert - over a background and over transparency
        AssertSame(skia.ExportPng(frame, true), graphicsCore.ExportPng(frame, true), $"Lottie '{name}' at {time} s over white");
        AssertSame(skia.ExportPng(frame, false), graphicsCore.ExportPng(frame, false), $"Lottie '{name}' at {time} s over transparency");
    }

    //A small two-colour checkerboard picture for the documents' image assets
    private static byte[] CheckerRgba()
    {
        var rgba = new byte[64 * 48 * 4];
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                bool dark = ((x / 8) + (y / 8)) % 2 == 0;
                int i = ((y * 64) + x) * 4;
                rgba[i] = dark ? (byte)40 : (byte)230;
                rgba[i + 1] = dark ? (byte)90 : (byte)200;
                rgba[i + 2] = dark ? (byte)160 : (byte)60;
                rgba[i + 3] = 255;
            }
        }
        return rgba;
    }

    private static List<string> MemberNames(Assembly assembly) => assembly.GetExportedTypes()
        .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Select(member => member.Name).Distinct().ToList();

    //The exported API as text, one line per public member, with the two flavours' backend types (SK*
    //  and Gfx*) and the member names of GraphicsCoreNames folded onto the Skia flavour's names
    private static List<string> Surface(Assembly assembly)
    {
        var lines = new List<string>();
        foreach (Type type in assembly.GetExportedTypes())
        {
            lines.Add("type " + type.FullName);
            foreach (MemberInfo member in type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                lines.Add(type.FullName + " " + Describe(member));
            }
        }
        lines.Sort(StringComparer.Ordinal);
        return lines;
    }

    private static string Describe(MemberInfo member) => member switch
    {
        MethodBase method => member.MemberType + " " + GraphicsCoreNames.GetValueOrDefault(member.Name, member.Name) + "(" + string.Join(", ", method.GetParameters().Select(p => Neutral(p.ParameterType)))
            + ")" + (method is MethodInfo info ? " : " + Neutral(info.ReturnType) : string.Empty),
        PropertyInfo property => "Property " + property.Name + " : " + Neutral(property.PropertyType),
        FieldInfo field => "Field " + field.Name + " : " + Neutral(field.FieldType),
        EventInfo e => "Event " + e.Name + " : " + Neutral(e.EventHandlerType),
        _ => member.MemberType + " " + member.Name,
    };

    private static string Neutral(Type type)
    {
        if (type.IsByRef) return Neutral(type.GetElementType()) + "&";
        if (type.IsArray) return Neutral(type.GetElementType()) + "[]";
        if (type.IsGenericParameter) return type.Name;
        string name = type.Namespace switch
        {
            "SkiaSharp" => "Skia:" + type.Name,
            "CodeBrix.GraphicsCore.Skia" when type.Name.StartsWith("Gfx", StringComparison.Ordinal) => "Skia:SK" + type.Name.Substring(3),
            _ => type.FullName ?? type.Name,
        };
        if (type.IsGenericType)
        {
            name = name.Substring(0, name.IndexOf('`')) + "<" + string.Join(",", type.GetGenericArguments().Select(Neutral)) + ">";
        }
        return name;
    }
}
