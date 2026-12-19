using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
#if GRAPHICSCORE
using SkiaSharp = CodeBrix.GraphicsCore.Skia;
#endif

namespace CodeBrix.Imaging.Drawing.Svg.Rendering;

// <summary>
// A filtered layer whose filter graph holds a primitive the two packages evaluate with SHARED
// managed code (feTile, feMorphology, feDisplacementMap, feConvolveMatrix, feTurbulence, the
// lighting primitives - see <see cref="SvgFilterPrimitiveRunner"/>). SkiaSharp cannot run managed
// code inside an image filter, so such a layer is recorded as this drawable instead of a save-layer:
// when it is drawn it learns the canvas's whole transform, rasterises what each managed primitive
// reads at device resolution (the layer's content, and SkiaSharp's own filters for the rest of the
// graph), runs the shared code, and hands the results to the rest of the graph as image leaves, then
// draws the layer as a normal filtered save-layer. The managed backend does the same work when it
// composites the layer, so both packages compute those primitives from the same kind of input with
// the same code.
// <para>
// The drawable stays live only inside recordings ended as drawables (see SkiaSvgModel); a picture
// snapshot of it - <c>DrawingSvg.Picture</c> - holds the layer evaluated at the scale the snapshot
// was recorded at (the document's own units).
// </para>
// </summary>
internal sealed class SkiaManagedFilterLayer : SkiaSharp.SKDrawable
{
    //The largest layer evaluated (pixels on a side); a larger device area is evaluated clipped to it
    private const int MaxSide = 16384;

    private readonly SkiaSvgModel _model;
    private readonly SKImageFilter _graph;
    private readonly SkiaSharp.SKDrawable _content;
    private readonly SkiaSharp.SKRect _bounds;
    private readonly byte _alpha;
    private readonly SkiaSharp.SKBlendMode _blendMode;

    // <summary>Creates the layer.</summary>
    // <param name="model">The model that converts the rest of the filter graph (and its picture inputs).</param>
    // <param name="graph">The layer's shim filter graph.</param>
    // <param name="content">The layer's content, recorded as a live drawable.</param>
    // <param name="bounds">Where the layer can draw, in the recording's units: the filter region the
    // compiler clips to before the layer opens (or the recording's bounds when there is no such clip).</param>
    // <param name="alpha">The layer paint's alpha.</param>
    // <param name="blendMode">The layer paint's blend mode.</param>
    public SkiaManagedFilterLayer(SkiaSvgModel model, SKImageFilter graph, SkiaSharp.SKDrawable content, SkiaSharp.SKRect bounds,
        byte alpha, SkiaSharp.SKBlendMode blendMode)
    {
        _bounds = bounds;
        _model = model;
        _graph = graph;
        _content = content;
        _alpha = alpha;
        _blendMode = blendMode;
    }

    protected override SkiaSharp.SKRect OnGetBounds() => _bounds;

    protected override void OnDraw(SkiaSharp.SKCanvas canvas)
    {
        SkiaSharp.SKMatrix matrix = canvas.TotalMatrix;
        if (!matrix.TryInvert(out SkiaSharp.SKMatrix inverse)) { return; }
        SkiaSharp.SKRectI region = Region(canvas, matrix);
        if (region.Width <= 0 || region.Height <= 0) { return; }

        //The managed primitives, inputs before the nodes that read them, each evaluated once
        var leaves = new Dictionary<SKImageFilter, SkiaSharp.SKImageFilter>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        var images = new List<IDisposable>();
        try
        {
            Evaluate(_graph, matrix, inverse, region, leaves, images, new HashSet<SKImageFilter>(System.Collections.Generic.ReferenceEqualityComparer.Instance));

            SkiaSharp.SKImageFilter filter;
            lock (_model.SyncRoot) { filter = _model.ToDeviceImageFilter(_graph, leaves); }
            using (filter)
            using (var paint = new SkiaSharp.SKPaint { ImageFilter = filter, Color = new SkiaSharp.SKColor(0, 0, 0, _alpha), BlendMode = _blendMode })
            {
                canvas.SaveLayer(paint);
                canvas.DrawDrawable(_content, 0f, 0f);
                canvas.Restore();
            }
        }
        finally
        {
            foreach (IDisposable image in images) { image.Dispose(); }
            foreach (SkiaSharp.SKImageFilter leaf in leaves.Values) { leaf.Dispose(); }
        }
    }

    //The device pixels the layer is evaluated on: the canvas's clip within the mapped filter region
    //  (the managed backend evaluates over its whole layer; the filter region limits what shows)
    private SkiaSharp.SKRectI Region(SkiaSharp.SKCanvas canvas, SkiaSharp.SKMatrix matrix)
    {
        SkiaSharp.SKRectI clip = canvas.DeviceClipBounds;
        SkiaSharp.SKRect mapped = matrix.MapRect(_bounds);
        var bounds = new SkiaSharp.SKRectI(
            (int)Math.Max(Int32.MinValue / 2, Math.Floor(mapped.Left)), (int)Math.Max(Int32.MinValue / 2, Math.Floor(mapped.Top)),
            (int)Math.Min(Int32.MaxValue / 2, Math.Ceiling(mapped.Right)), (int)Math.Min(Int32.MaxValue / 2, Math.Ceiling(mapped.Bottom)));
        SkiaSharp.SKRectI region = SkiaSharp.SKRectI.Intersect(clip, bounds);
        if (region.Width > MaxSide) { region.Right = region.Left + MaxSide; }
        if (region.Height > MaxSide) { region.Bottom = region.Top + MaxSide; }
        return region;
    }

    private void Evaluate(SKImageFilter node, SkiaSharp.SKMatrix matrix, SkiaSharp.SKMatrix inverse, SkiaSharp.SKRectI region,
        Dictionary<SKImageFilter, SkiaSharp.SKImageFilter> leaves, List<IDisposable> images, HashSet<SKImageFilter> visited)
    {
        if (node == null || !visited.Add(node)) { return; }
        foreach (SKImageFilter child in SvgFilterPrimitiveRunner.Children(node))
        {
            Evaluate(child, matrix, inverse, region, leaves, images, visited);
        }
        if (!SvgFilterPrimitiveRunner.IsManaged(node)) { return; }

        int width = region.Width, height = region.Height;
        byte[] input = SvgFilterPrimitiveRunner.HasInput(node)
            ? Rasterize(SvgFilterPrimitiveRunner.InputOf(node), matrix, region, leaves)
            : null;
        byte[] map = node is DisplacementMapEffectImageFilter displacement
            ? Rasterize(displacement.Displacement, matrix, region, leaves)
            : null;
        Matrix3x2 userToPixel = ToMatrix(matrix) * Matrix3x2.CreateTranslation(-region.Left, -region.Top);
        byte[] result = SvgFilterPrimitiveRunner.Apply(node, input, map, width, height, userToPixel, _model.ReportFilterWarning);

        SkiaSharp.SKImage image = ToImage(result, width, height);
        images.Add(image);
        leaves[node] = Leaf(image, inverse, region);
    }

    //What a node of the graph produces, at device resolution over the region, as straight RGBA: the
    //  layer's content under SkiaSharp's own filters, with the managed nodes already evaluated as leaves
    private byte[] Rasterize(SKImageFilter node, SkiaSharp.SKMatrix matrix, SkiaSharp.SKRectI region,
        Dictionary<SKImageFilter, SkiaSharp.SKImageFilter> leaves)
    {
        int width = region.Width, height = region.Height;
        var info = new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Premul);
        using SkiaSharp.SKSurface surface = SkiaSharp.SKSurface.Create(info);
        SkiaSharp.SKCanvas canvas = surface.Canvas;
        canvas.Clear(SkiaSharp.SKColors.Transparent);
        canvas.Translate(-region.Left, -region.Top);
        canvas.Concat(in matrix);
        if (node == null)
        {
            canvas.DrawDrawable(_content, 0f, 0f);
        }
        else
        {
            SkiaSharp.SKImageFilter filter;
            lock (_model.SyncRoot) { filter = _model.ToDeviceImageFilter(node, leaves); }
            using (filter)
            using (var paint = new SkiaSharp.SKPaint { ImageFilter = filter })
            {
                canvas.SaveLayer(paint);
                canvas.DrawDrawable(_content, 0f, 0f);
                canvas.Restore();
            }
        }
        canvas.Flush();

        var bytes = new byte[width * height * 4];
        GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var straight = new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
            surface.ReadPixels(straight, handle.AddrOfPinnedObject(), width * 4, 0, 0);
        }
        finally
        {
            handle.Free();
        }
        return bytes;
    }

    private static SkiaSharp.SKImage ToImage(byte[] rgba, int width, int height)
    {
        var info = new SkiaSharp.SKImageInfo(width, height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
        GCHandle handle = GCHandle.Alloc(rgba, GCHandleType.Pinned);
        try
        {
            return SkiaSharp.SKImage.FromPixelCopy(info, handle.AddrOfPinnedObject(), width * 4);
        }
        finally
        {
            handle.Free();
        }
    }

    //An image of device pixels as a leaf of a filter graph that runs in the layer's own space: a
    //  picture drawing it under the inverse of the layer's transform, so it lands back on the pixels
    //  it was computed for whatever the transform is
    private static SkiaSharp.SKImageFilter Leaf(SkiaSharp.SKImage image, SkiaSharp.SKMatrix inverse, SkiaSharp.SKRectI region)
    {
        SkiaSharp.SKRect user = inverse.MapRect(new SkiaSharp.SKRect(region.Left, region.Top, region.Right, region.Bottom));
        using var recorder = new SkiaSharp.SKPictureRecorder();
        SkiaSharp.SKCanvas canvas = recorder.BeginRecording(user);
        canvas.Concat(in inverse);
        canvas.DrawImage(image, region.Left, region.Top, new SkiaSharp.SKSamplingOptions(SkiaSharp.SKFilterMode.Nearest), null);
        using SkiaSharp.SKPicture picture = recorder.EndRecording();
        return SkiaSharp.SKImageFilter.CreatePicture(picture, user);
    }

    private static Matrix3x2 ToMatrix(SkiaSharp.SKMatrix m) => new Matrix3x2(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);
}
