using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.Paths;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

// <summary>
// The box of what a compiled display list actually DRAWS, in its own (document) coordinates -
// the reference crate's svg_drawn_bounds.rs over the shim display list both packages compile:
// fills by their geometry (a fill with no area draws nothing), strokes by their outline (width,
// caps, joins, dashes), images by their box, text by its glyph outlines; kept inside the clips
// around them (by their boxes, so the result can be a little larger than the ink, never
// smaller), grown by a blur's reach (three standard deviations), and without the content of
// masks (a layer composited as coverage is not drawn).
// </summary>
internal static class SvgDrawnBounds
{
    private const float BlurReachSigmas = 3f;

    //How far a layer whose filter holds a primitive of the shared managed code may reach (the filter
    //  region's clip, which the compiler sets before the layer, is what actually limits it)
    private const float ManagedReach = 1e7f;

    private sealed class Frame
    {
        public RectangleF? Drawn;
        public RectangleF? Limit;
        public bool ShowsNothing;
        public float Grow;
        public bool IsMask;
        public bool IsLayer;
        public Matrix3x2 Matrix;
    }

    public static RectangleF? Measure(SKPicture picture, ImagingSvgAssetLoader assetLoader)
    {
        var root = new Frame { Matrix = Matrix3x2.Identity, IsLayer = true };
        var stack = new List<Frame> { root };
        Walk(picture, stack, assetLoader);
        while (stack.Count > 1) { Close(stack); }
        return root.Drawn;
    }

    private static void Walk(SKPicture picture, List<Frame> stack, ImagingSvgAssetLoader assetLoader)
    {
        if (picture?.Commands == null) { return; }
        int depth = stack.Count;
        foreach (CanvasCommand command in picture.Commands)
        {
            Frame top = stack[stack.Count - 1];
            switch (command)
            {
                case SaveCanvasCommand:
                    stack.Add(new Frame { Matrix = top.Matrix });
                    break;
                case SaveLayerCanvasCommand layer:
                {
                    SKPaint paint = layer.Paint;
                    bool mask = paint != null && paint.BlendMode is SKBlendMode.DstIn or SKBlendMode.DstOut or SKBlendMode.DstATop;
                    float grow = paint?.ImageFilter == null ? 0f : BlurReachSigmas * MaxSigma(paint.ImageFilter) * LengthScale(top.Matrix);
                    //Tiling, turbulence, lighting, displacement and morphology can paint anywhere in the
                    //  filter region: the layer reaches as far as the filter region's clip lets it
                    if (SvgFilterPrimitiveRunner.ContainsManaged(paint?.ImageFilter)) { grow = ManagedReach; }
                    stack.Add(new Frame { Matrix = top.Matrix, IsMask = mask, Grow = grow, IsLayer = true });
                    break;
                }
                case RestoreCanvasCommand:
                    if (stack.Count > depth) { Close(stack); }
                    break;
                case SetMatrixCanvasCommand setMatrix:
                    top.Matrix = SvgPartRenderer.ToNumerics(setMatrix.DeltaMatrix) * top.Matrix;
                    break;
                case ClipRectCanvasCommand clip when clip.Operation == SKClipOperation.Intersect:
                    Limit(top, Transform(new RectangleF(clip.Rect.Left, clip.Rect.Top, clip.Rect.Width, clip.Rect.Height), top.Matrix));
                    break;
                case ClipPathCanvasCommand clipPath when clipPath.ClipPath != null && clipPath.Operation == SKClipOperation.Intersect:
                {
                    DrawingPath path = ShimPathConverter.ToPath(clipPath.ClipPath);
                    RectangleF? box = null;
                    if (path != null)
                    {
#if NOSKIA
                        PathGeometry g = PathGeometry.FromDrawingPath(path);
#else
                        PathGeometry g = PathGeometry.FromSkiaPath(path);
#endif
                        if (!g.IsEmpty) { box = g.Transformed(top.Matrix).GetBounds(); }
                    }
                    if (box.HasValue && box.Value.Width > 0f && box.Value.Height > 0f) { Limit(top, box.Value); }
                    else { top.ShowsNothing = true; }
                    break;
                }
                case DrawPictureCanvasCommand draw when draw.Picture != null:
                {
                    int before = stack.Count;
                    stack.Add(new Frame { Matrix = top.Matrix });
                    Walk(draw.Picture, stack, assetLoader);
                    while (stack.Count > before) { Close(stack); }
                    break;
                }
                case DrawPathCanvasCommand draw when draw.Path != null && draw.Paint != null:
                    Add(top, PathBox(draw.Path, draw.Paint, top.Matrix));
                    break;
                case DrawImageCanvasCommand image when image.Image != null:
                    Add(top, Transform(new RectangleF(image.Dest.Left, image.Dest.Top, image.Dest.Width, image.Dest.Height), top.Matrix));
                    break;
                case DrawTextCanvasCommand text when text.Paint != null && assetLoader != null:
                {
                    SKPath outline = assetLoader.GetTextPath(text.Text, text.Paint, text.X, text.Y);
                    if (outline != null) { Add(top, PathBox(outline, FillOf(text.Paint), top.Matrix)); }
                    break;
                }
                case DrawTextBlobCanvasCommand blob when blob.Paint != null && blob.TextBlob?.Text != null && blob.TextBlob.Points != null && assetLoader != null:
                {
                    string t = blob.TextBlob.Text;
                    for (int i = 0, p = 0; i < t.Length && p < blob.TextBlob.Points.Length; i++, p++)
                    {
                        string unit = Char.IsHighSurrogate(t[i]) && i + 1 < t.Length ? t.Substring(i++, 2) : t.Substring(i, 1);
                        SKPoint at = blob.TextBlob.Points[p];
                        SKPath glyph = assetLoader.GetTextPath(unit, blob.Paint, blob.X + at.X, blob.Y + at.Y);
                        if (glyph != null) { Add(top, PathBox(glyph, FillOf(blob.Paint), top.Matrix)); }
                    }
                    break;
                }
            }
        }
    }

    private static SKPaint FillOf(SKPaint paint)
    {
        SKPaint fill = paint.Clone();
        fill.Style = SKPaintStyle.Fill;
        return fill;
    }

    // Closes the innermost frame: its drawing, grown by its reach and kept inside its limit,
    //   joined into the frame around it
    private static void Close(List<Frame> stack)
    {
        Frame frame = stack[stack.Count - 1];
        stack.RemoveAt(stack.Count - 1);
        Frame parent = stack[stack.Count - 1];
        if (frame.IsMask)
        {
            //A mask shows the content it masks at most where its own content is (inside its
            //  region): the layer it closes is kept inside that box
            RectangleF? coverage = frame.ShowsNothing ? null : frame.Drawn;
            if (coverage.HasValue && frame.Limit.HasValue) { coverage = Intersect(coverage.Value, frame.Limit.Value); }
            if (coverage.HasValue) { Limit(parent, coverage.Value); }
            else { parent.ShowsNothing = true; }
            return;
        }
        if (frame.ShowsNothing || !frame.Drawn.HasValue) { return; }
        RectangleF drawn = frame.Drawn.Value;
        if (frame.Grow > 0f) { drawn = RectangleF.FromLTRB(drawn.Left - frame.Grow, drawn.Top - frame.Grow, drawn.Right + frame.Grow, drawn.Bottom + frame.Grow); }
        if (frame.Limit.HasValue)
        {
            RectangleF l = frame.Limit.Value;
            float left = Math.Max(drawn.Left, l.Left), top = Math.Max(drawn.Top, l.Top);
            float right = Math.Min(drawn.Right, l.Right), bottom = Math.Min(drawn.Bottom, l.Bottom);
            if (!(right > left && bottom > top)) { return; }
            drawn = RectangleF.FromLTRB(left, top, right, bottom);
        }
        Add(parent, drawn);
    }

    private static RectangleF? Intersect(RectangleF a, RectangleF b)
    {
        float left = Math.Max(a.Left, b.Left), top = Math.Max(a.Top, b.Top);
        float right = Math.Min(a.Right, b.Right), bottom = Math.Min(a.Bottom, b.Bottom);
        return right > left && bottom > top ? RectangleF.FromLTRB(left, top, right, bottom) : null;
    }

    private static void Limit(Frame frame, RectangleF box)
    {
        if (!frame.Limit.HasValue)
        {
            frame.Limit = box;
            return;
        }
        RectangleF l = frame.Limit.Value;
        float left = Math.Max(box.Left, l.Left), top = Math.Max(box.Top, l.Top);
        float right = Math.Min(box.Right, l.Right), bottom = Math.Min(box.Bottom, l.Bottom);
        if (right > left && bottom > top) { frame.Limit = RectangleF.FromLTRB(left, top, right, bottom); }
        else { frame.ShowsNothing = true; }
    }

    private static void Add(Frame frame, RectangleF? box)
    {
        if (!box.HasValue) { return; }
        RectangleF b = box.Value;
        if (!frame.Drawn.HasValue)
        {
            frame.Drawn = b;
            return;
        }
        RectangleF d = frame.Drawn.Value;
        frame.Drawn = RectangleF.FromLTRB(Math.Min(d.Left, b.Left), Math.Min(d.Top, b.Top), Math.Max(d.Right, b.Right), Math.Max(d.Bottom, b.Bottom));
    }

    private static RectangleF? PathBox(SKPath path, SKPaint paint, Matrix3x2 matrix)
    {
        PathGeometry geometry = ShimPaths.Geometry(path, null);
        if (geometry == null || geometry.IsEmpty) { return null; }
        if (paint.Style == SKPaintStyle.Stroke)
        {
            if (!(paint.StrokeWidth > 0f)) { return null; }
            float[] dashes = (paint.PathEffect as DashPathEffect)?.Intervals;
            var style = new PathStrokeStyle(paint.StrokeWidth,
                paint.StrokeCap switch { SKStrokeCap.Round => PathStrokeCap.Round, SKStrokeCap.Square => PathStrokeCap.Square, _ => PathStrokeCap.Butt },
                paint.StrokeJoin switch { SKStrokeJoin.Round => PathStrokeJoin.Round, SKStrokeJoin.Bevel => PathStrokeJoin.Bevel, _ => PathStrokeJoin.Miter },
                Math.Max(1f, paint.StrokeMiter),
                dashes != null && dashes.Length > 0 && Array.TrueForAll(dashes, v => v >= 0f) && Array.Exists(dashes, v => v > 0f) ? dashes : null,
                (paint.PathEffect as DashPathEffect)?.Phase ?? 0f);
            PathGeometry outline = geometry.ToStrokeOutline(style);
            if (outline == null || outline.IsEmpty) { return null; }
            RectangleF r = outline.Transformed(matrix).GetBounds();
            return r.Width > 0f || r.Height > 0f ? r : null;
        }
        RectangleF box = geometry.Transformed(matrix).GetBounds();
        RectangleF local = geometry.GetBounds();
        return local.Width > 0f && local.Height > 0f ? box : null;
    }

    private static RectangleF Transform(RectangleF r, Matrix3x2 m)
    {
        Vector2 a = Vector2.Transform(new Vector2(r.Left, r.Top), m);
        Vector2 b = Vector2.Transform(new Vector2(r.Right, r.Top), m);
        Vector2 c = Vector2.Transform(new Vector2(r.Left, r.Bottom), m);
        Vector2 d = Vector2.Transform(new Vector2(r.Right, r.Bottom), m);
        return RectangleF.FromLTRB(Math.Min(Math.Min(a.X, b.X), Math.Min(c.X, d.X)), Math.Min(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y)),
            Math.Max(Math.Max(a.X, b.X), Math.Max(c.X, d.X)), Math.Max(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y)));
    }

    // The uniform scale a transform applies to lengths (the square root of its determinant)
    private static float LengthScale(Matrix3x2 m) => MathF.Sqrt(MathF.Abs(m.GetDeterminant()));

    // The largest blur standard deviation in a filter graph
    private static float MaxSigma(SKImageFilter filter)
    {
        switch (filter)
        {
            case BlurImageFilter blur:
                return Math.Max(Math.Max(blur.SigmaX, blur.SigmaY), blur.Input == null ? 0f : MaxSigma(blur.Input));
            case MergeImageFilter merge:
            {
                float m = 0f;
                if (merge.Filters != null) { foreach (SKImageFilter f in merge.Filters) { if (f != null) { m = Math.Max(m, MaxSigma(f)); } } }
                return m;
            }
            case OffsetImageFilter offset:
                return offset.Input == null ? 0f : MaxSigma(offset.Input);
            case ColorFilterImageFilter color:
                return color.Input == null ? 0f : MaxSigma(color.Input);
            case BlendModeImageFilter blend:
                return Math.Max(blend.Background == null ? 0f : MaxSigma(blend.Background), blend.Foreground == null ? 0f : MaxSigma(blend.Foreground));
            default:
                return 0f;
        }
    }
}
