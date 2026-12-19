extern alias noskia;
extern alias skia;

using System;
using System.IO;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Formats.Png;
using CodeBrix.Imaging.PixelFormats;
#if GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif
using Xunit;
using NCanvas = noskia::CodeBrix.Imaging.Drawing.NoSkia;
using NE = noskia::CodeBrix.Imaging.Drawing.Effects;
using NF = noskia::CodeBrix.Imaging.Drawing.Fills;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NP = noskia::CodeBrix.Imaging.Drawing.Paths;
using NPl = noskia::CodeBrix.Imaging.Drawing.Planes;
using NRoot = noskia::CodeBrix.Imaging.Drawing;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SE = skia::CodeBrix.Imaging.Drawing.Effects;
using SF = skia::CodeBrix.Imaging.Drawing.Fills;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SP = skia::CodeBrix.Imaging.Drawing.Paths;
using SPl = skia::CodeBrix.Imaging.Drawing.Planes;
using SRoot = skia::CodeBrix.Imaging.Drawing;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Parity for what the looks and the layer post-process set DRAW: line and flat looks and the
/// effects switch, a layer's frame operations, transitions between layers, session wipes, noise and
/// ownership maps as elements and particles with the reference renderer's edge - each scene drawn
/// through both canvases and compared within the image tolerance.
/// </summary>
public class LooksAndPostProcessParityTests
{
    private static readonly Size Frame = new Size(240, 160);
    private static readonly SKImageInfo SInfo = new SKImageInfo(240, 160, SKColorType.Rgba8888, SKAlphaType.Premul);
    private static readonly NCanvas.DrawingImageInfo NInfo = new NCanvas.DrawingImageInfo(240, 160, NCanvas.DrawingColorType.Rgba8888, NCanvas.DrawingAlphaType.Premul);
    private static readonly Color Paper = Color.FromRgb(236, 232, 224);

    private static byte[] RawToPng(byte[] rgba)
    {
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(rgba, Frame.Width, Frame.Height, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    private static void Compare(byte[] skia, byte[] noSkia, string label)
        => ImageComparison.AssertSimilar(RawToPng(skia), RawToPng(noSkia), label);

    //Live renders over an opaque background, so premultiplied and straight bytes agree
    private static byte[] Live(SSession session, SRoot.SessionRenderOptions options)
    {
        using var bitmap = new SKBitmap(SInfo);
        using (var canvas = new SKCanvas(bitmap)) { session.Render(canvas, SInfo, options); }
        return bitmap.Bytes;
    }

    private static byte[] Live(NSession session, NRoot.SessionRenderOptions options)
    {
        using var bitmap = new NCanvas.DrawingBitmap(NInfo);
        using (var canvas = new NCanvas.DrawingCanvas(bitmap)) { session.Render(canvas, NInfo, options); }
        return bitmap.Bytes;
    }

    //A paper background, a gradient rectangle, an outlined circle, a filled ellipse in a turned
    //  group, a freehand-like polyline and a blurred square on a second layer with a shadow
    private static SSession SkiaScene()
    {
        var session = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Paper });
        session.AddLayer("Base", Color.FromRgb(70, 130, 200));
        session.DrawShape(new SS.RectangleShape(10, 10, 110, 70, new SF.LinearGradientFill(new PointF(10, 10), new PointF(120, 10), Color.FromRgb(200, 30, 30), Color.FromRgb(240, 220, 40))));
        session.DrawCircle(170, 50, 35, 5f, Color.FromRgb(30, 100, 60));
        var group = new SS.DrawingGroup();
        group.Add(new SS.EllipseShape(70, 120, 45, 22, 2f, Color.FromRgb(120, 60, 160), true));
        group.Transform = new SM.DrawingTransform(new PointF(0, 0), 15f, 1f, 1f, new PointF(70, 120));
        session.DrawShape(group);
        session.DrawPolyline(new[] { (150f, 140f), (180f, 100f), (220f, 145f) }, 4f, Color.FromRgb(40, 40, 40));
        session.ActiveLayer = session.AddLayer("Top", Color.FromRgb(240, 140, 30));
        session.DrawRectangle(185, 95, 40, 40, filled: true).Effects = SE.DrawingEffects.Blur(4f);
        session.ActiveLayer.Effects = SE.DrawingEffects.DropShadow(new PointF(6f, 6f), 3f, Color.FromRgba(0, 0, 0, 160));
        return session;
    }

    private static NSession NoSkiaScene()
    {
        var session = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Paper });
        session.AddLayer("Base", Color.FromRgb(70, 130, 200));
        session.DrawShape(new NS.RectangleShape(10, 10, 110, 70, new NF.LinearGradientFill(new PointF(10, 10), new PointF(120, 10), Color.FromRgb(200, 30, 30), Color.FromRgb(240, 220, 40))));
        session.DrawCircle(170, 50, 35, 5f, Color.FromRgb(30, 100, 60));
        var group = new NS.DrawingGroup();
        group.Add(new NS.EllipseShape(70, 120, 45, 22, 2f, Color.FromRgb(120, 60, 160), true));
        group.Transform = new NM.DrawingTransform(new PointF(0, 0), 15f, 1f, 1f, new PointF(70, 120));
        session.DrawShape(group);
        session.DrawPolyline(new[] { (150f, 140f), (180f, 100f), (220f, 145f) }, 4f, Color.FromRgb(40, 40, 40));
        session.ActiveLayer = session.AddLayer("Top", Color.FromRgb(240, 140, 30));
        session.DrawRectangle(185, 95, 40, 40, filled: true).Effects = NE.DrawingEffects.Blur(4f);
        session.ActiveLayer.Effects = NE.DrawingEffects.DropShadow(new PointF(6f, 6f), 3f, Color.FromRgba(0, 0, 0, 160));
        return session;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Looks_draw_alike(int look)
    {
        //Arrange
        using SSession skia = SkiaScene();
        using NSession noSkia = NoSkiaScene();
        var sOptions = new SRoot.SessionRenderOptions();
        var nOptions = new NRoot.SessionRenderOptions();
        switch (look)
        {
            case 0:
                sOptions.Paint = SRoot.SessionPaint.Line(new SRoot.LinePaint(new SP.PathStrokeStyle(2f), Color.FromRgb(20, 20, 20)));
                nOptions.Paint = NRoot.SessionPaint.Line(new NRoot.LinePaint(new NP.PathStrokeStyle(2f), Color.FromRgb(20, 20, 20)));
                break;
            case 1:
                sOptions.Paint = SRoot.SessionPaint.Line(new SRoot.LinePaint(new SP.PathStrokeStyle(1.5f).WithWidthMode(SP.StrokeWidthMode.Fixed), Color.FromRgb(20, 20, 20), Color.White));
                nOptions.Paint = NRoot.SessionPaint.Line(new NRoot.LinePaint(new NP.PathStrokeStyle(1.5f).WithWidthMode(NP.StrokeWidthMode.Fixed), Color.FromRgb(20, 20, 20), Color.White));
                break;
            case 2:
                sOptions.Paint = SRoot.SessionPaint.Flat;
                nOptions.Paint = NRoot.SessionPaint.Flat;
                break;
            default:
                sOptions.Effects = false;
                nOptions.Effects = false;
                sOptions.AuthoredLayers.Add("Top");
                nOptions.AuthoredLayers.Add("Top");
                sOptions.Paint = SRoot.SessionPaint.Flat;
                nOptions.Paint = NRoot.SessionPaint.Flat;
                break;
        }

        //Act + Assert
        Compare(Live(skia, sOptions), Live(noSkia, nOptions), "look " + look);
    }

    [Fact]
    public void A_layer_with_frame_operations_draws_alike()
    {
        //Arrange - vignette, bloom and tone curve on the top layer, gamma on the base
        using SSession skia = SkiaScene();
        using NSession noSkia = NoSkiaScene();
        skia.Layers[1].FrameOperations = SE.DrawingFrameOperations.None.WithToneCurve(0.3f, 1.1f)
            .WithVignette(new SE.FrameVignette(120f, 80f, 140f, 100f, 0.6f)).WithBloom(6f, 1.4f);
        skia.Layers[1].Effects = null;
        skia.Layers[0].FrameOperations = SE.DrawingFrameOperations.None.WithGamma(1.4f);
        noSkia.Layers[1].FrameOperations = NE.DrawingFrameOperations.None.WithToneCurve(0.3f, 1.1f)
            .WithVignette(new NE.FrameVignette(120f, 80f, 140f, 100f, 0.6f)).WithBloom(6f, 1.4f);
        noSkia.Layers[1].Effects = null;
        noSkia.Layers[0].FrameOperations = NE.DrawingFrameOperations.None.WithGamma(1.4f);

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "frame operations");
        Compare(Live(skia, null), Live(noSkia, null), "frame operations, live");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Layer_transitions_draw_alike(int which)
    {
        //Arrange
        using SSession skia = SkiaScene();
        using NSession noSkia = NoSkiaScene();
        SPl.DrawingTransition s = which switch
        {
            0 => SPl.DrawingTransition.Dissolve(),
            1 => SPl.DrawingTransition.AngledWipe(30f, 25f, SPl.DrawingWipeProfile.Smooth),
            2 => SPl.DrawingTransition.Iris(new PointF(120f, 80f), 15f),
            3 => SPl.DrawingTransition.FadeThroughColor(Color.FromRgb(250, 250, 250)),
            _ => SPl.DrawingTransition.Slide(SPl.DrawingTransitionDirection.Left),
        };
        NPl.DrawingTransition n = which switch
        {
            0 => NPl.DrawingTransition.Dissolve(),
            1 => NPl.DrawingTransition.AngledWipe(30f, 25f, NPl.DrawingWipeProfile.Smooth),
            2 => NPl.DrawingTransition.Iris(new PointF(120f, 80f), 15f),
            3 => NPl.DrawingTransition.FadeThroughColor(Color.FromRgb(250, 250, 250)),
            _ => NPl.DrawingTransition.Slide(NPl.DrawingTransitionDirection.Left),
        };
        skia.SetLayerTransition("Base", "Top", s, 0.4f);
        noSkia.SetLayerTransition("Base", "Top", n, 0.4f);

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "layer transition " + which);
    }

    [Fact]
    public void Noise_ownership_and_falloff_particles_draw_alike()
    {
        //Arrange
        using var sMapSession = new SSession(new SSessionOptions { CalibrationSize = new Size(24, 16) });
        sMapSession.AddLayer("Owners", Color.Black);
        sMapSession.DrawCircle(8, 8, 6, filled: true);
        sMapSession.DrawRectangle(12, 2, 10, 12, filled: true);
        using var nMapSession = new NSession(new NSessionOptions { CalibrationSize = new Size(24, 16) });
        nMapSession.AddLayer("Owners", Color.Black);
        nMapSession.DrawCircle(8, 8, 6, filled: true);
        nMapSession.DrawRectangle(12, 2, 10, 12, filled: true);
        Color[] colors = { Color.FromRgb(220, 90, 40), Color.FromRgb(40, 120, 220) };

        using SSession skia = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Paper });
        skia.AddLayer("Things", Color.Black);
        var sNoise = new SS.NoiseShape(new RectangleF(10, 10, 100, 70), SPl.DrawingNoiseKind.Gradient, 4, 0.05f, new SS.NoiseShapeOptions { Z = 0.3, Octaves = 3 });
        sNoise.Transform = new SM.DrawingTransform(new PointF(0, 0), 12f, 1f, 1f, new PointF(60, 45));
        skia.DrawShape(sNoise);
        skia.DrawShape(new SS.NoiseShape(new RectangleF(10, 90, 100, 60), SPl.DrawingNoiseKind.Caustics, 4, 0.06f, new SS.NoiseShapeOptions { Z = 1.0 }));
        skia.DrawShape(new SS.OwnershipShape(sMapSession.ExportOwnershipMap(new Size(24, 16)), colors, new RectangleF(130, 10, 96, 64),
            new SS.OwnershipShapeOptions { SeamColor = Color.Black, SeamStrength = 1.5f }));
        var sSystem = new SPl.DrawingParticleSystem(11);
        sSystem.AddEmitter(new SPl.DrawingParticleEmitter { X = 180f, Y = 120f, Burst = 12, Lifetime = 50.0, Speed = 30f, Spread = 360f, StartSize = 14f, EndSize = 14f, StartColor = Color.FromRgb(255, 210, 60), EndColor = Color.FromRgb(255, 210, 60) });
        skia.DrawParticles(sSystem, 0.6, 0.7f, SS.ParticleEdgeMode.Falloff);

        using NSession noSkia = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Paper });
        noSkia.AddLayer("Things", Color.Black);
        var nNoise = new NS.NoiseShape(new RectangleF(10, 10, 100, 70), NPl.DrawingNoiseKind.Gradient, 4, 0.05f, new NS.NoiseShapeOptions { Z = 0.3, Octaves = 3 });
        nNoise.Transform = new NM.DrawingTransform(new PointF(0, 0), 12f, 1f, 1f, new PointF(60, 45));
        noSkia.DrawShape(nNoise);
        noSkia.DrawShape(new NS.NoiseShape(new RectangleF(10, 90, 100, 60), NPl.DrawingNoiseKind.Caustics, 4, 0.06f, new NS.NoiseShapeOptions { Z = 1.0 }));
        noSkia.DrawShape(new NS.OwnershipShape(nMapSession.ExportOwnershipMap(new Size(24, 16)), colors, new RectangleF(130, 10, 96, 64),
            new NS.OwnershipShapeOptions { SeamColor = Color.Black, SeamStrength = 1.5f }));
        var nSystem = new NPl.DrawingParticleSystem(11);
        nSystem.AddEmitter(new NPl.DrawingParticleEmitter { X = 180f, Y = 120f, Burst = 12, Lifetime = 50.0, Speed = 30f, Spread = 360f, StartSize = 14f, EndSize = 14f, StartColor = Color.FromRgb(255, 210, 60), EndColor = Color.FromRgb(255, 210, 60) });
        noSkia.DrawParticles(nSystem, 0.6, 0.7f, NS.ParticleEdgeMode.Falloff);

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "noise, ownership, falloff particles");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Session_wipes_between_two_looks_draw_alike(int which)
    {
        //Arrange
        using SSession skia = SkiaScene();
        using NSession noSkia = NoSkiaScene();
        var sWipe = new SRoot.SessionWipe(0.45f, which == 0 ? SRoot.WipeEdge.Line(25f) : SRoot.WipeEdge.Circle(new PointF(100f, 70f)), 30f);
        var nWipe = new NRoot.SessionWipe(0.45f, which == 0 ? NRoot.WipeEdge.Line(25f) : NRoot.WipeEdge.Circle(new PointF(100f, 70f)), 30f);
        var sFlat = new SRoot.SessionRenderOptions { Paint = SRoot.SessionPaint.Flat };
        var nFlat = new NRoot.SessionRenderOptions { Paint = NRoot.SessionPaint.Flat };

        //Act
        using var sBitmap = new SKBitmap(SInfo);
        using (var canvas = new SKCanvas(sBitmap)) { sWipe.Render(canvas, SInfo, skia, sFlat, skia, null); }
        using var nBitmap = new NCanvas.DrawingBitmap(NInfo);
        using (var canvas = new NCanvas.DrawingCanvas(nBitmap)) { nWipe.Render(canvas, NInfo, noSkia, nFlat, noSkia, null); }

        //Assert
        Compare(sBitmap.Bytes, nBitmap.Bytes, "session wipe " + which);
    }
}
