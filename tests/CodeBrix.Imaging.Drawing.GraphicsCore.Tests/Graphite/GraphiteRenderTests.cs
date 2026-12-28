using System;
using System.IO;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Lottie;
using CodeBrix.Imaging.Drawing.Svg;
using CodeBrix.Imaging.Drawing.Text;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;
using CodeBrix.Imaging.Formats.Png;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Graphite;

/// <summary>
/// What only the GraphicsCore flavour can do: a drawing session rendered STRAIGHT onto a GPU surface - Skia's
/// Graphite renderer on a WebGPU (Dawn) device - through the ordinary <see cref="DrawingSession.Render(GfxCanvas, GfxImageInfo, bool)" />.
/// The GPU rasterises edges its own way, so the read-back is compared with the CPU (raster) render of the same
/// session within the ordinary image tolerance.
/// </summary>
public class GraphiteRenderTests
{
    private static readonly GfxImageInfo Info = new GfxImageInfo(400, 300, GfxColorType.Rgba8888, GfxAlphaType.Premul);

    private static DrawingSession CreateScene()
    {
        var fonts = new FontRegistry();
        fonts.RegisterFont(TestAssets.OpenSansPath);
        var session = new DrawingSession(new DrawingSessionOptions
        {
            CalibrationSize = new Size(800, 600),
            LayerOpacity = 255,
            BackgroundFillColor = Color.FromRgb(240, 236, 220),
            Fonts = fonts,
        });
        session.AddLayer("Shapes", Color.FromRgb(200, 40, 90));
        session.DrawRectangle(60, 60, 400, 300, 12, null, filled: true, cornerRadius: 24);
        session.DrawCircle(560, 380, 160, 10, Color.FromRgb(30, 90, 220));
        session.DrawArrow(80, 520, 700, 420, 14, Color.FromRgb(20, 140, 60));
        session.AddLayer("Text", Color.FromRgb(20, 16, 40));
        session.DrawText("Graphite on Dawn", 60, 470, 56);
        session.AddLayer("Shadow", Color.FromRgb(255, 176, 72)).Effects = DrawingEffects.DropShadow(new PointF(8, 8), 10, Color.FromRgba(0, 0, 0, 160));
        session.DrawCircle(640, 140, 60, 8);
        return session;
    }

    private static byte[] RasterRender(Action<GfxCanvas> draw)
    {
        using var bitmap = new GfxBitmap(Info);
        using (var canvas = new GfxCanvas(bitmap)) { draw(canvas); }
        return bitmap.Bytes;
    }

    private static byte[] ToPng(byte[] premultiplied)
    {
        //Premultiplied RGBA -> straight, then PNG (ImageComparison premultiplies again)
        var straight = (byte[])premultiplied.Clone();
        for (int i = 0; i < straight.Length; i += 4)
        {
            int a = straight[i + 3];
            if (a == 0 || a == 255) continue;
            for (int c = 0; c < 3; c++) straight[i + c] = (byte)Math.Min(255, ((straight[i + c] * 255) + (a / 2)) / a);
        }

        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(straight, Info.Width, Info.Height, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    [Fact]
    public void Render_draws_a_session_onto_a_graphite_surface_as_on_a_raster_canvas()
    {
        //Arrange
        using DrawingSession session = CreateScene();
        byte[] raster = RasterRender(canvas => session.Render(canvas, Info));

        //Act
        byte[] gpu = GraphiteTestDevice.Render(Info, canvas => session.Render(canvas, Info));

        //Assert
        TestAssets.CountInked(gpu).Should().BeGreaterThan(Info.Width * Info.Height / 2);
        ImageComparison.AssertSimilar(ToPng(raster), ToPng(gpu), "a session on a Graphite surface vs on a raster canvas");
    }

    [Fact]
    public void Render_keeps_its_caches_correct_across_frames_on_graphite_surfaces()
    {
        //Arrange - the live render's layer caches carry over from one GPU frame to the next
        using DrawingSession session = CreateScene();
        GraphiteTestDevice.Render(Info, canvas => session.Render(canvas, Info));
        session.ActiveLayer = session.GetLayer("Shapes");
        session.DrawEllipse(300, 300, 200, 80, 6, Color.FromRgb(120, 40, 200), filled: true);

        //Act
        byte[] second = GraphiteTestDevice.Render(Info, canvas => session.Render(canvas, Info));
        using DrawingSession fresh = CreateScene();
        fresh.ActiveLayer = fresh.GetLayer("Shapes");
        fresh.DrawEllipse(300, 300, 200, 80, 6, Color.FromRgb(120, 40, 200), filled: true);
        byte[] once = GraphiteTestDevice.Render(Info, canvas => fresh.Render(canvas, Info));

        //Assert
        second.Should().Equal(once);
    }

    [Fact]
    public void Svg_and_lottie_elements_draw_onto_a_graphite_surface_as_on_a_raster_canvas()
    {
        //Arrange
        using var svg = new DrawingSvg();
        svg.Load(SvgTestAssets.GetSvgPath(SvgTestAssets.GetSampleNames()[0])).Should().BeTrue();
        using var session = new DrawingSession(new DrawingSessionOptions
        {
            CalibrationSize = new Size(800, 600),
            LayerOpacity = 255,
            BackgroundFillColor = Color.White,
        });
        session.AddLayer("Svg", Color.White);
        session.DrawSvg(svg, new RectangleF(20, 20, 360, 560));
        session.AddLayer("Lottie", Color.White);
        session.DrawLottie(DrawingLottie.FromJson(TestAssets.LottieJson("features-shapes")), new RectangleF(420, 120, 360, 360));
        session.Time = 0.8;
        byte[] raster = RasterRender(canvas => session.Render(canvas, Info));

        //Act
        byte[] gpu = GraphiteTestDevice.Render(Info, canvas => session.Render(canvas, Info));

        //Assert
        ImageComparison.AssertSimilar(ToPng(raster), ToPng(gpu), "SVG and Lottie elements on a Graphite surface vs on a raster canvas");
    }
}
