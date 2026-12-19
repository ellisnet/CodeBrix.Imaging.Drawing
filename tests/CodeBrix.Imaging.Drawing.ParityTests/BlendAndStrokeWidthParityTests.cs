extern alias noskia;
extern alias skia;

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
using NF = noskia::CodeBrix.Imaging.Drawing.Fills;
using NM = noskia::CodeBrix.Imaging.Drawing.Models;
using NP = noskia::CodeBrix.Imaging.Drawing.Paths;
using NRoot = noskia::CodeBrix.Imaging.Drawing;
using NS = noskia::CodeBrix.Imaging.Drawing.Shapes;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using NT = noskia::CodeBrix.Imaging.Drawing.Text;
using SF = skia::CodeBrix.Imaging.Drawing.Fills;
using SM = skia::CodeBrix.Imaging.Drawing.Models;
using SP = skia::CodeBrix.Imaging.Drawing.Paths;
using SRoot = skia::CodeBrix.Imaging.Drawing;
using SS = skia::CodeBrix.Imaging.Drawing.Shapes;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using ST = skia::CodeBrix.Imaging.Drawing.Text;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Parity for what the small additions DRAW: blend modes on layers and elements, a session's
/// picture blended and faded over a canvas at render time, fixed-width and output-pixel strokes
/// under element, layer and camera scaling, perceptual gradients, missing-character boxes, sketched
/// paths, painted-on brushstrokes and layer time windows - each scene drawn through both canvases
/// and compared within the image tolerance.
/// </summary>
public class BlendAndStrokeWidthParityTests
{
    private static readonly Size Frame = new Size(320, 200);

    private static byte[] RawToPng(byte[] rgba, Size size)
    {
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(rgba, size.Width, size.Height, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    private static void Compare(byte[] skia, byte[] noSkia, string label)
        => ImageComparison.AssertSimilar(RawToPng(skia, Frame), RawToPng(noSkia, Frame), label);

    private static SSession SkiaSession()
    {
        var session = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(236, 232, 224) });
        session.AddLayer("Paper", Color.FromRgb(70, 130, 200));
        session.DrawRectangle(20, 20, 180, 160, filled: true);
        session.DrawCircle(230, 100, 70, filled: true, color: Color.FromRgb(240, 200, 40));
        return session;
    }

    private static NSession NoSkiaSession()
    {
        var session = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = Color.FromRgb(236, 232, 224) });
        session.AddLayer("Paper", Color.FromRgb(70, 130, 200));
        session.DrawRectangle(20, 20, 180, 160, filled: true);
        session.DrawCircle(230, 100, 70, filled: true, color: Color.FromRgb(240, 200, 40));
        return session;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void Blended_layers_and_elements_draw_alike(int mode)
    {
        //Arrange - an ink layer in the mode over the paper, holding an element in the mode over another
        using SSession skia = SkiaSession();
        skia.ActiveLayer = skia.AddLayer("Ink", Color.FromRgb(220, 60, 90));
        skia.ActiveLayer.BlendMode = (SRoot.SessionBlendMode)mode;
        skia.DrawCircle(120, 100, 60, filled: true);
        skia.DrawRectangle(100, 40, 160, 60, filled: true, color: Color.FromRgb(30, 180, 120)).BlendMode = (SRoot.SessionBlendMode)mode;
        skia.ActiveLayer.Opacity = 0.8f;
        using NSession noSkia = NoSkiaSession();
        noSkia.ActiveLayer = noSkia.AddLayer("Ink", Color.FromRgb(220, 60, 90));
        noSkia.ActiveLayer.BlendMode = (NRoot.SessionBlendMode)mode;
        noSkia.DrawCircle(120, 100, 60, filled: true);
        noSkia.DrawRectangle(100, 40, 160, 60, filled: true, color: Color.FromRgb(30, 180, 120)).BlendMode = (NRoot.SessionBlendMode)mode;
        noSkia.ActiveLayer.Opacity = 0.8f;

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "blend mode " + mode);
        Compare(skia.ExportPixels(Frame, false), noSkia.ExportPixels(Frame, false), "blend mode " + mode + " over transparency");
    }

    [Fact]
    public void A_session_picture_blended_and_faded_over_a_canvas_draws_alike()
    {
        //Arrange
        using SSession skia = SkiaSession();
        using NSession noSkia = NoSkiaSession();
        var info = new SKImageInfo(Frame.Width, Frame.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var nInfo = new NCanvas.DrawingImageInfo(Frame.Width, Frame.Height, NCanvas.DrawingColorType.Rgba8888, NCanvas.DrawingAlphaType.Premul);

        //Act
        using var sBitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(sBitmap))
        {
            canvas.Clear(new SKColor(90, 40, 140, 255));
            skia.Render(canvas, info, new SRoot.SessionRenderOptions { BlendMode = SRoot.SessionBlendMode.Multiply, Opacity = 0.7f }, clearCanvas: false);
        }
        using var nBitmap = new NCanvas.DrawingBitmap(nInfo);
        using (var canvas = new NCanvas.DrawingCanvas(nBitmap))
        {
            canvas.Clear(new NCanvas.DrawingColor(90, 40, 140, 255));
            noSkia.Render(canvas, nInfo, new NRoot.SessionRenderOptions { BlendMode = NRoot.SessionBlendMode.Multiply, Opacity = 0.7f }, clearCanvas: false);
        }

        //Assert - every pixel is opaque, so the two byte layouts agree
        Compare(sBitmap.Bytes, nBitmap.Bytes, "session multiply at 0.7 over a canvas");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Strokes_in_every_width_mode_draw_alike_under_scaling_and_a_camera(int mode)
    {
        //Arrange - a dashed star scaled unevenly, on a turned, scaled layer, under a zoomed camera
        using SSession skia = SkiaSession();
        var sStyle = new SP.PathStrokeStyle(2.5f, SP.PathStrokeCap.Butt, SP.PathStrokeJoin.Miter, 4f, new[] { 9f, 5f }, 2f, (SP.StrokeWidthMode)mode);
        var sStar = new SS.PathShape(SP.PathGeometry.Star(new PointF(160, 100), 70, 30, 6), sStyle, Color.FromRgb(20, 20, 60));
        sStar.Transform = new SM.DrawingTransform(new PointF(0, 0), 10f, 1.8f, 0.7f, new PointF(160, 100));
        skia.DrawShape(sStar);
        skia.ActiveLayer.Transform = new SM.DrawingTransform(new PointF(0, 0), -8f, 1.2f, 1.2f, new PointF(160, 100));
        skia.Camera = new SM.DrawingCamera { Zoom = 1.4f, Rotation = 5f };
        using NSession noSkia = NoSkiaSession();
        var nStyle = new NP.PathStrokeStyle(2.5f, NP.PathStrokeCap.Butt, NP.PathStrokeJoin.Miter, 4f, new[] { 9f, 5f }, 2f, (NP.StrokeWidthMode)mode);
        var nStar = new NS.PathShape(NP.PathGeometry.Star(new PointF(160, 100), 70, 30, 6), nStyle, Color.FromRgb(20, 20, 60));
        nStar.Transform = new NM.DrawingTransform(new PointF(0, 0), 10f, 1.8f, 0.7f, new PointF(160, 100));
        noSkia.DrawShape(nStar);
        noSkia.ActiveLayer.Transform = new NM.DrawingTransform(new PointF(0, 0), -8f, 1.2f, 1.2f, new PointF(160, 100));
        noSkia.Camera = new NM.DrawingCamera { Zoom = 1.4f, Rotation = 5f };

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "width mode " + mode);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Perceptual_gradients_draw_alike(int space)
    {
        //Arrange
        using SSession skia = SkiaSession();
        var sFill = new SF.LinearGradientFill(new PointF(20, 0), new PointF(300, 0), new[]
        {
            new SF.ColorStop(0f, Color.FromRgb(0, 0, 255)), new SF.ColorStop(0.6f, Color.FromRgb(255, 255, 0)), new SF.ColorStop(1f, Color.FromRgba(255, 0, 80, 60)),
        }).WithInterpolation((SF.ColorInterpolation)space);
        skia.DrawShape(new SS.RectangleShape(20, 30, 280, 140, sFill));
        using NSession noSkia = NoSkiaSession();
        var nFill = new NF.LinearGradientFill(new PointF(20, 0), new PointF(300, 0), new[]
        {
            new NF.ColorStop(0f, Color.FromRgb(0, 0, 255)), new NF.ColorStop(0.6f, Color.FromRgb(255, 255, 0)), new NF.ColorStop(1f, Color.FromRgba(255, 0, 80, 60)),
        }).WithInterpolation((NF.ColorInterpolation)space);
        noSkia.DrawShape(new NS.RectangleShape(20, 30, 280, 140, nFill));

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "gradient space " + space);
    }

    [Fact]
    public void Sketches_brushstrokes_painted_on_tofu_text_and_layer_windows_draw_alike()
    {
        //Arrange
        const string text = "Tofu 日本 ა!";
        var sketch = "M 30 160 L 120 40 L 210 160 Z M 240 60 C 300 60, 300 160, 240 160";
        using SSession skia = SkiaSession();
        skia.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        skia.DrawShape(new SS.PathShape(SP.PathGeometry.Parse(sketch).Sketch(new SP.SketchOptions { Roughness = 4f, Seed = 3 }.Boiled(0.35, 10f)),
            new SP.PathStrokeStyle(2f), Color.FromRgb(30, 30, 30)));
        skia.DrawBrushStroke(160, 100, 200, 30, 12f, 0.08f, Color.FromRgb(200, 60, 40)).Progress = 0.55f;
        skia.DrawText(text, 20, 190, 26, null, ST.TextAlign.Left, 0f, null, true, ST.MissingCharacterMode.ShowTofu);
        skia.ActiveLayer = skia.AddLayer("Late", Color.Black);
        skia.DrawRectangle(0, 0, 320, 200, filled: true);
        skia.ActiveLayer.StartTime = 1;
        using NSession noSkia = NoSkiaSession();
        noSkia.Fonts.RegisterFont(SvgTestAssets.TestFontPath);
        noSkia.DrawShape(new NS.PathShape(NP.PathGeometry.Parse(sketch).Sketch(new NP.SketchOptions { Roughness = 4f, Seed = 3 }.Boiled(0.35, 10f)),
            new NP.PathStrokeStyle(2f), Color.FromRgb(30, 30, 30)));
        noSkia.DrawBrushStroke(160, 100, 200, 30, 12f, 0.08f, Color.FromRgb(200, 60, 40)).Progress = 0.55f;
        noSkia.DrawText(text, 20, 190, 26, null, NT.TextAlign.Left, 0f, null, true, NT.MissingCharacterMode.ShowTofu);
        noSkia.ActiveLayer = noSkia.AddLayer("Late", Color.Black);
        noSkia.DrawRectangle(0, 0, 320, 200, filled: true);
        noSkia.ActiveLayer.StartTime = 1;

        //Act + Assert
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "sketch, brushstroke, tofu (layer not yet shown)");
        skia.Time = 1;
        noSkia.Time = 1;
        Compare(skia.ExportPixels(Frame), noSkia.ExportPixels(Frame), "the late layer shown");
    }
}
