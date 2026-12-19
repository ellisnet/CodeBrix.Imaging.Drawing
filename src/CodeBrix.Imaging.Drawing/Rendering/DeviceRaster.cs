using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Planes;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// Elements whose pixels are COMPUTED per output pixel in shared managed code (noise, particle
/// dots with the reference renderer's edge) rather than drawn by a canvas: the element's box is
/// mapped through the canvas's current transform to device pixels, a callback computes each pixel
/// of that device box from the pixel centre (with the map from device to the element's own
/// coordinates), and the result is composited 1:1 in device space - cut by an anti-aliased clip
/// to the element's shape when one is given. The renderer names the device's size for the drawing
/// thread (<see cref="Enter"/>), so only visible pixels are computed; a canvas drawn outside a
/// renderer computes the box's non-negative part up to <see cref="MaxSide"/> pixels a side.
/// </summary>
internal static class DeviceRaster
{
    //The largest device box side computed for a canvas whose size is not known
    internal const int MaxSide = 16384;

    [ThreadStatic] private static bool t_hasDevice;
    [ThreadStatic] private static int t_width;
    [ThreadStatic] private static int t_height;

    //Computes the pixels of a device box: `premultiplied` holds width x height RGBA values in
    //  the working colour space, premultiplied, all zero on entry; `toLocal` maps a device point
    //  (pixel centre: x + 0.5, y + 0.5) to the element's coordinates
    internal delegate void PixelFill(int left, int top, int width, int height, Matrix3x2 toLocal, float[] premultiplied);

    //Names the device size (pixels) for the draws made on this thread until the scope is disposed
    internal static Scope Enter(int width, int height)
    {
        var scope = new Scope(t_hasDevice, t_width, t_height);
        t_hasDevice = true;
        t_width = width;
        t_height = height;
        return scope;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly bool _hadDevice;
        private readonly int _width;
        private readonly int _height;

        internal Scope(bool hadDevice, int width, int height)
        {
            _hadDevice = hadDevice;
            _width = width;
            _height = height;
        }

        public void Dispose()
        {
            t_hasDevice = _hadDevice;
            t_width = _width;
            t_height = _height;
        }
    }

    //The device box (whole pixels) a local rectangle covers under the canvas's transform, within
    //  the device; false when it is empty or the transform is singular
    internal static bool TryGetDeviceBox(Matrix3x2 total, RectangleF local, out int left, out int top, out int width, out int height,
        out Matrix3x2 toLocal)
    {
        left = top = width = height = 0;
        if (!Matrix3x2.Invert(total, out toLocal)) { return false; }
        Vector2 a = Vector2.Transform(new Vector2(local.Left, local.Top), total);
        Vector2 b = Vector2.Transform(new Vector2(local.Right, local.Top), total);
        Vector2 c = Vector2.Transform(new Vector2(local.Right, local.Bottom), total);
        Vector2 d = Vector2.Transform(new Vector2(local.Left, local.Bottom), total);
        float minX = MathF.Min(MathF.Min(a.X, b.X), MathF.Min(c.X, d.X));
        float minY = MathF.Min(MathF.Min(a.Y, b.Y), MathF.Min(c.Y, d.Y));
        float maxX = MathF.Max(MathF.Max(a.X, b.X), MathF.Max(c.X, d.X));
        float maxY = MathF.Max(MathF.Max(a.Y, b.Y), MathF.Max(c.Y, d.Y));
        if (!float.IsFinite(minX) || !float.IsFinite(minY) || !float.IsFinite(maxX) || !float.IsFinite(maxY)) { return false; }
        int limitX = t_hasDevice ? t_width : MaxSide, limitY = t_hasDevice ? t_height : MaxSide;
        double x0 = Math.Max(0.0, Math.Floor(minX)), y0 = Math.Max(0.0, Math.Floor(minY));
        double x1 = Math.Min(limitX, Math.Ceiling(maxX)), y1 = Math.Min(limitY, Math.Ceiling(maxY));
        if (!(x1 > x0) || !(y1 > y0)) { return false; }
        left = (int)x0;
        top = (int)y0;
        width = (int)(x1 - x0);
        height = (int)(y1 - y0);
        return true;
    }

    //Computes and composites the pixels over the device box of `localBounds`; `clip` (the
    //  element's own coordinates; may be null) cuts the edge with an anti-aliased clip
    internal static void Draw(SKCanvas canvas, RectangleF localBounds, PixelFill fill, PathGeometry clip,
        WorkingColorSpace space = WorkingColorSpaces.Default)
    {
        Matrix3x2 total = EffectProcessor.GetTotalMatrix(canvas);
        if (!TryGetDeviceBox(total, localBounds, out int left, out int top, out int width, out int height, out Matrix3x2 toLocal)) { return; }
        var premultiplied = new float[width * height * 4];
        fill(left, top, width, height, toLocal, premultiplied);
        Composite(canvas, left, top, width, height, premultiplied, clip, space);
    }

    //The device size named for this thread (MaxSide a side when none is named)
    internal static void GetLimit(out int width, out int height)
    {
        width = t_hasDevice ? t_width : MaxSide;
        height = t_hasDevice ? t_height : MaxSide;
    }

    //Composites premultiplied working-space values over a device box 1:1 (cut by an anti-aliased
    //  clip in the canvas's current coordinates when one is given)
    internal static void Composite(SKCanvas canvas, int left, int top, int width, int height, float[] premultiplied, PathGeometry clip,
        WorkingColorSpace space)
    {
        byte[] rgba = ToStraightBytes(premultiplied, space);
        using SKBitmap bitmap = DrawingMask.CreateStraightBitmap(rgba, width, height);
        canvas.Save();
        if (clip != null && !clip.IsEmpty)
        {
            using SKPath path = clip.ToBackendPath();
            canvas.ClipPath(path, antialias: true);
        }
        canvas.ResetMatrix();
        canvas.DrawBitmap(bitmap, SKRect.Create(left, top, width, height),
            new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), null);
        canvas.Restore();
    }

    //Premultiplied working-space values -> straight encoded RGBA bytes (the planes' byte rule)
    internal static byte[] ToStraightBytes(float[] premultiplied, WorkingColorSpace space)
    {
        var rgba = new byte[premultiplied.Length];
        for (int o = 0; o < premultiplied.Length; o += 4)
        {
            float a = premultiplied[o + 3];
            if (!(a > 0f)) { continue; }
            rgba[o] = PlaneKernels.UnitToByte(WorkingColorSpaces.FromWorking(premultiplied[o] / a, space));
            rgba[o + 1] = PlaneKernels.UnitToByte(WorkingColorSpaces.FromWorking(premultiplied[o + 1] / a, space));
            rgba[o + 2] = PlaneKernels.UnitToByte(WorkingColorSpaces.FromWorking(premultiplied[o + 2] / a, space));
            rgba[o + 3] = PlaneKernels.UnitToByte(a);
        }
        return rgba;
    }
}
