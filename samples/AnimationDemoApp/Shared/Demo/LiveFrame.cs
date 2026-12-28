using System;
using System.Runtime.InteropServices;
using CodeBrix.Imaging.Drawing;
#if DEMO_NOSKIA
using LiveBitmap = CodeBrix.Imaging.Drawing.NoSkia.DrawingBitmap;
using LiveCanvas = CodeBrix.Imaging.Drawing.NoSkia.DrawingCanvas;
using LiveImageInfo = CodeBrix.Imaging.Drawing.NoSkia.DrawingImageInfo;
using LiveColorType = CodeBrix.Imaging.Drawing.NoSkia.DrawingColorType;
using LiveAlphaType = CodeBrix.Imaging.Drawing.NoSkia.DrawingAlphaType;
#elif DEMO_GRAPHICSCORE
using LiveBitmap = CodeBrix.GraphicsCore.Skia.GfxBitmap;
using LiveCanvas = CodeBrix.GraphicsCore.Skia.GfxCanvas;
using LiveImageInfo = CodeBrix.GraphicsCore.Skia.GfxImageInfo;
using LiveColorType = CodeBrix.GraphicsCore.Skia.GfxColorType;
using LiveAlphaType = CodeBrix.GraphicsCore.Skia.GfxAlphaType;
#else
using LiveBitmap = SkiaSharp.SKBitmap;
using LiveCanvas = SkiaSharp.SKCanvas;
using LiveImageInfo = SkiaSharp.SKImageInfo;
using LiveColorType = SkiaSharp.SKColorType;
using LiveAlphaType = SkiaSharp.SKAlphaType;
#endif

namespace AnimationDemoApp.Demo;

/// <summary>
/// LIVE renders for the scenes that need them: a session drawn with <see cref="SessionRenderOptions" /> (blend mode
/// and opacity for the whole picture, a look, a refraction) or two renders wiped together with a
/// <see cref="SessionWipe" />. Those take a canvas, and the canvas type is the one thing that differs between the
/// packages (SkiaSharp's SKCanvas, the NoSkia engine's DrawingCanvas, or CodeBrix.GraphicsCore's GfxCanvas) - so this
/// file is the only place in the shared scene code that names an engine type, behind the aliases above. Everything else stays on the session API.
/// The frame buffer is straight-alpha RGBA, <see cref="DemoFrame.Width" /> x <see cref="DemoFrame.Height" /> by
/// default.
/// </summary>
internal static class LiveFrame
{
    /// <summary>Renders a session live with render options into a frame buffer.</summary>
    /// <param name="session">The session.</param>
    /// <param name="options">The render options (null: a plain live render).</param>
    /// <param name="rgba">The frame buffer, straight-alpha RGBA.</param>
    /// <param name="over"><c>true</c> to draw over what the buffer already holds (the canvas is not cleared).</param>
    /// <param name="width">The buffer's width, pixels.</param>
    /// <param name="height">The buffer's height, pixels.</param>
    public static void Render(DrawingSession session, SessionRenderOptions options, Span<byte> rgba, bool over = false,
        int width = DemoFrame.Width, int height = DemoFrame.Height)
    {
        var info = new LiveImageInfo(width, height, LiveColorType.Rgba8888, LiveAlphaType.Premul);
        using var bitmap = new LiveBitmap(info);
        if (over) Write(bitmap, rgba);
        using (var canvas = new LiveCanvas(bitmap))
        {
            if (options == null) session.Render(canvas, info, clearCanvas: !over);
            else session.Render(canvas, info, options, clearCanvas: !over);
        }

        Read(bitmap, rgba);
    }

    /// <summary>Renders a wipe between two live renders into a frame buffer.</summary>
    /// <param name="wipe">The wipe at its progress.</param>
    /// <param name="first">The session shown before the edge.</param>
    /// <param name="firstOptions">Its render options (null: as authored).</param>
    /// <param name="second">The session shown where the edge has passed.</param>
    /// <param name="secondOptions">Its render options (null: as authored).</param>
    /// <param name="rgba">The frame buffer, straight-alpha RGBA.</param>
    /// <param name="width">The buffer's width, pixels.</param>
    /// <param name="height">The buffer's height, pixels.</param>
    public static void Wipe(SessionWipe wipe, DrawingSession first, SessionRenderOptions firstOptions, DrawingSession second,
        SessionRenderOptions secondOptions, Span<byte> rgba, int width = DemoFrame.Width, int height = DemoFrame.Height)
    {
        var info = new LiveImageInfo(width, height, LiveColorType.Rgba8888, LiveAlphaType.Premul);
        using var bitmap = new LiveBitmap(info);
        using (var canvas = new LiveCanvas(bitmap))
        {
            wipe.Render(canvas, info, first, firstOptions, second, secondOptions);
        }

        Read(bitmap, rgba);
    }

    //The NoSkia engine keeps straight colour; Skia (SkiaSharp's and CodeBrix.GraphicsCore's) keeps a premultiplied
    //bitmap premultiplied
    private static void Write(LiveBitmap bitmap, Span<byte> rgba)
    {
        int count = bitmap.Width * bitmap.Height * 4;
        byte[] pixels = rgba.Slice(0, count).ToArray();
#if !DEMO_NOSKIA
        for (int i = 0; i < count; i += 4)
        {
            int a = pixels[i + 3];
            if (a == 255) continue;
            pixels[i] = (byte)(((pixels[i] * a) + 127) / 255);
            pixels[i + 1] = (byte)(((pixels[i + 1] * a) + 127) / 255);
            pixels[i + 2] = (byte)(((pixels[i + 2] * a) + 127) / 255);
        }
#endif
        Marshal.Copy(pixels, 0, bitmap.GetPixels(), count);
    }

    private static void Read(LiveBitmap bitmap, Span<byte> rgba)
    {
        int count = bitmap.Width * bitmap.Height * 4;
        byte[] pixels = new byte[count];
        Marshal.Copy(bitmap.GetPixels(), pixels, 0, count);
#if !DEMO_NOSKIA
        for (int i = 0; i < count; i += 4)
        {
            int a = pixels[i + 3];
            if (a == 255 || a == 0) continue;
            pixels[i] = (byte)Math.Min(255, ((pixels[i] * 255) + (a / 2)) / a);
            pixels[i + 1] = (byte)Math.Min(255, ((pixels[i + 1] * 255) + (a / 2)) / a);
            pixels[i + 2] = (byte)Math.Min(255, ((pixels[i + 2] * 255) + (a / 2)) / a);
        }
#endif
        pixels.CopyTo(rgba);
    }
}
