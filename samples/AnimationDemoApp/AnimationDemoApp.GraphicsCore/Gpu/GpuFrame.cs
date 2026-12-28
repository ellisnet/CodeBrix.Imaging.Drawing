using System;
using AnimationDemoApp.Demo;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.Imaging.Drawing;

namespace AnimationDemoApp.Gpu;

/// <summary>
/// One frame of the demo drawn onto a GPU canvas (a Graphite surface's), letterboxed into the canvas. A scene that is
/// ONE whole-frame drawing session (<see cref="DemoScene.GetFrameSession" />) is rendered straight onto the canvas with
/// <see cref="DrawingSession.Render(GfxCanvas, GfxImageInfo, bool)" /> - the session fits its calibrated 1280x720 drawing
/// to the canvas itself, at the canvas's resolution. A scene that composes its frame from several pieces is drawn by
/// the painter into a frame buffer, which goes onto the canvas as a picture.
/// </summary>
internal sealed class GpuFrame
{
    private static readonly GfxImageInfo FrameInfo = new GfxImageInfo(DemoFrame.Width, DemoFrame.Height, GfxColorType.Rgba8888, GfxAlphaType.Unpremul);
    private readonly DemoFramePainter painter;
    private readonly byte[] frame = new byte[DemoFrame.Bytes];

    /// <summary>Creates the frame drawer over a painter's scenes.</summary>
    /// <param name="painter">The GraphicsCore painter (its catalog and its placeholder frames).</param>
    public GpuFrame(DemoFramePainter painter)
    {
        this.painter = painter;
    }

    /// <summary>Draws the frame at a time.</summary>
    /// <param name="canvas">The GPU canvas (cleared by this call).</param>
    /// <param name="info">The canvas's size.</param>
    /// <param name="seconds">The demo time.</param>
    /// <returns><c>true</c> when a session was rendered straight onto the canvas; <c>false</c> when the frame was drawn as a picture.</returns>
    public bool Draw(GfxCanvas canvas, GfxImageInfo info, double seconds)
    {
        canvas.Clear(GfxColors.Black);
        (int index, double local) = painter.Catalog.At(seconds);
        DemoScene scene = painter.Catalog.Scenes[index];
        DrawingSession session = scene.Availability == SceneAvailability.NoSkiaOnly ? null : scene.GetFrameSession(local);
        if (session != null)
        {
            session.Render(canvas, info, clearCanvas: false);
            return true;
        }

        painter.RenderFrame(seconds, frame);
        using GfxImage picture = GfxImage.FromPixelCopy(FrameInfo, frame);
        canvas.DrawImage(picture, Letterbox(info), new GfxSamplingOptions(GfxFilterMode.Linear));
        return false;
    }

    /// <summary>Where the 16:9 frame goes in a canvas of the given size (centred, aspect kept).</summary>
    /// <param name="info">The canvas's size.</param>
    /// <returns>The rectangle.</returns>
    public static GfxRect Letterbox(GfxImageInfo info)
    {
        float scale = Math.Min(info.Width / (float)DemoFrame.Width, info.Height / (float)DemoFrame.Height);
        float width = DemoFrame.Width * scale;
        float height = DemoFrame.Height * scale;
        float left = (info.Width - width) / 2;
        float top = (info.Height - height) / 2;
        return new GfxRect(left, top, left + width, top + height);
    }
}
