using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Rendering;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//Replays a Lottie draw list onto a canvas, command by command: groups as save-layers composited
//  with their blend mode and alpha (SourceIn / SourceOut for track mattes) inside their area;
//  clips as a canvas clip when they are an upright rectangle, otherwise as a layer cut by the clip
//  path (destination-in, so the clip's edge is applied once to everything inside it); fills
//  (non-zero or even-odd) and strokes with solid or gradient paint; image layers' pictures. Under a
//  render-time look the paint is repainted as the reference renderer repaints it: a line drawing
//  outlines fills (with the paper colour) and strokes in the line style and leaves pictures out; a
//  flat look fills with each gradient's average colour and puts pictures down as their average;
//  inside a track matte's content group (a coverage group) nothing is repainted
internal static class LottieCanvasPainter
{
    private enum Open
    {
        Group,
        CanvasClip,
        LayerClip,
        Offscreen,
    }

    private sealed class Entry
    {
        public Open Kind;
        public int SaveCount;
        public LottieClipCommand Clip;
        public bool Coverage;
        public SceneLook.Scope CoverageScope;
        public SKCanvas Parent;
        public SKBitmap Bitmap;
        public int Left;
        public int Top;
        public LottieGroupCommand Group;
    }

    public static void Paint(SKCanvas canvas, LottieDrawList list, Func<string, ImageSource> images)
    {
        var stack = new List<Entry>();
        LottieRect?[] contentBounds = ContentBounds(list);
        double pixel = DevicePixel(canvas);
        SKCanvas root = canvas;
        int baseCount = canvas.Save();
        try
        {
            for (int index = 0; index < list.Commands.Count; index++)
            {
                LottieDrawCommand command = list.Commands[index];
                switch (command)
                {
                    case LottieGroupCommand group:
                        canvas = PushGroup(canvas, group, stack, contentBounds[index], pixel);
                        break;
                    case LottieClipCommand clip:
                        PushClip(canvas, clip, stack);
                        break;
                    case LottieFillCommand fill:
                        Fill(canvas, fill);
                        break;
                    case LottieStrokeCommand stroke:
                        Stroke(canvas, stroke);
                        break;
                    case LottieImageCommand image:
                        Image(canvas, image, images);
                        break;
                    case LottiePopCommand:
                        canvas = Pop(canvas, stack);
                        break;
                }
            }
        }
        finally
        {
            while (stack.Count > 0) { canvas = Pop(canvas, stack); }
            root.RestoreToCount(baseCount);
        }
    }

    //One device pixel in the canvas's current units (at its smallest scale), for growing a box by
    //  what anti-aliasing can reach
    private static double DevicePixel(SKCanvas canvas)
    {
        Matrix3x2 m = EffectProcessor.GetTotalMatrix(canvas);
        double a = m.M11, b = m.M12, c = m.M21, d = m.M22;
        double sx = Math.Sqrt((a * a) + (b * b));
        double sy = Math.Sqrt((c * c) + (d * d));
        double scale = Math.Min(sx, sy);
        return scale > 1e-9 && double.IsFinite(scale) ? 1d / scale : double.NaN;
    }

    //For each group, the box (list units) every draw inside it reaches; null when unknown (an image
    //  whose size is not authored, a non-finite transform)
    private static LottieRect?[] ContentBounds(LottieDrawList list)
    {
        int n = list.Commands.Count;
        var result = new LottieRect?[n];
        var open = new List<(int Index, bool Known, double X0, double Y0, double X1, double Y1, bool Any)>();
        for (int i = 0; i < n; i++)
        {
            LottieDrawCommand c = list.Commands[i];
            if (c is LottieGroupCommand || c is LottieClipCommand)
            {
                open.Add((i, true, double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity, false));
                continue;
            }
            if (c is LottiePopCommand)
            {
                if (open.Count == 0) { continue; }
                var top = open[open.Count - 1];
                open.RemoveAt(open.Count - 1);
                result[top.Index] = top.Known ? (top.Any ? new LottieRect(top.X0, top.Y0, top.X1, top.Y1) : new LottieRect(0d, 0d, 0d, 0d)) : null;
                if (open.Count > 0)
                {
                    var parent = open[open.Count - 1];
                    open[open.Count - 1] = top.Known && top.Any
                        ? (parent.Index, parent.Known, Math.Min(parent.X0, top.X0), Math.Min(parent.Y0, top.Y0), Math.Max(parent.X1, top.X1), Math.Max(parent.Y1, top.Y1), true)
                        : (parent.Index, parent.Known && top.Known, parent.X0, parent.Y0, parent.X1, parent.Y1, parent.Any);
                }
                continue;
            }
            LottieRect? box = c switch
            {
                LottieFillCommand f when f.TransformData.IsFinite => f.TransformData.TransformRectBounds(LottiePathMath.ControlBounds(f.Elements)),
                LottieStrokeCommand s when s.TransformData.IsFinite => s.TransformData.TransformRectBounds(LottiePathMath.ControlBounds(s.Elements).Inflate(s.Stroke.Reach, s.Stroke.Reach)),
                _ => null,
            };
            for (int k = 0; k < open.Count; k++)
            {
                var o = open[k];
                open[k] = box is LottieRect r
                    ? (o.Index, o.Known, Math.Min(o.X0, r.X0), Math.Min(o.Y0, r.Y0), Math.Max(o.X1, r.X1), Math.Max(o.Y1, r.Y1), true)
                    : (o.Index, false, o.X0, o.Y0, o.X1, o.Y1, o.Any);
            }
        }
        return result;
    }

    internal static void Concat(SKCanvas canvas, LottieAffine t)
    {
#if NOSKIA
        canvas.Concat(new Matrix3x2((float)t.A, (float)t.B, (float)t.C, (float)t.D, (float)t.E, (float)t.F));
#else
        var m = new SKMatrix((float)t.A, (float)t.C, (float)t.E, (float)t.B, (float)t.D, (float)t.F, 0f, 0f, 1f);
        canvas.Concat(in m);
#endif
    }

    private static SKBlendMode ToBackend(LottieBlendMode mode) => mode switch
    {
        LottieBlendMode.Multiply => SKBlendMode.Multiply,
        LottieBlendMode.Screen => SKBlendMode.Screen,
        LottieBlendMode.Overlay => SKBlendMode.Overlay,
        LottieBlendMode.Darken => SKBlendMode.Darken,
        LottieBlendMode.Lighten => SKBlendMode.Lighten,
        LottieBlendMode.ColorDodge => SKBlendMode.ColorDodge,
        LottieBlendMode.ColorBurn => SKBlendMode.ColorBurn,
        LottieBlendMode.HardLight => SKBlendMode.HardLight,
        LottieBlendMode.SoftLight => SKBlendMode.SoftLight,
        LottieBlendMode.Difference => SKBlendMode.Difference,
        LottieBlendMode.Exclusion => SKBlendMode.Exclusion,
        LottieBlendMode.Hue => SKBlendMode.Hue,
        LottieBlendMode.Saturation => SKBlendMode.Saturation,
        LottieBlendMode.Color => SKBlendMode.Color,
        LottieBlendMode.Luminosity => SKBlendMode.Luminosity,
        LottieBlendMode.Add => SKBlendMode.Plus,
        LottieBlendMode.SourceIn => SKBlendMode.SrcIn,
        LottieBlendMode.SourceOut => SKBlendMode.SrcOut,
        _ => SKBlendMode.SrcOver,
    };

    //Clips the canvas to an area under a transform, in the canvas's current space (the area's
    //  points are mapped through the transform, so the canvas matrix is not touched): an upright
    //  rectangle as a rectangle clip, anything else as a path clip
    private static void ClipArea(SKCanvas canvas, LottieArea area, LottieAffine transform)
    {
        if (area.HasRect && transform.B == 0d && transform.C == 0d)
        {
            LottieRect r = transform.TransformRectBounds(area.Rect);
            canvas.ClipRect(new SKRect((float)r.X0, (float)r.Y0, (float)r.X1, (float)r.Y1), antialias: true);
            return;
        }
        var mapped = new LottiePathElement[area.Elements.Length];
        for (int i = 0; i < mapped.Length; i++) { mapped[i] = area.Elements[i].Transform(transform); }
        using SKPath path = LottiePathMath.ToGeometry(mapped).ToBackendPath();
        canvas.ClipPath(path, antialias: true);
    }

    //Starts a group. A group (not a matte's content group) whose draws' box is known is drawn
    //  into an offscreen bitmap of just that box in device pixels, then put down 1:1 with its
    //  alpha and blend mode; otherwise it is a save-layer. Returns the canvas to draw on
    private static SKCanvas PushGroup(SKCanvas canvas, LottieGroupCommand group, List<Entry> stack, LottieRect? content, double pixel)
    {
        bool coverage = group.BlendMode == LottieBlendMode.SourceIn || group.BlendMode == LottieBlendMode.SourceOut;
        bool areaUsable = group.TransformData.IsFinite && LottiePathMath.IsFinite(group.AreaData.Elements);
        if (!coverage && content is LottieRect box && double.IsFinite(pixel))
        {
            //A group composites nothing outside what is drawn in it, grown by what anti-aliasing reaches
            double grow = 2d * pixel;
            var local = new RectangleF((float)(box.X0 - grow), (float)(box.Y0 - grow), (float)(box.Width + (2d * grow)), (float)(box.Height + (2d * grow)));
            Matrix3x2 total = EffectProcessor.GetTotalMatrix(canvas);
            //The group's area clips its content in the offscreen bitmap (the parent is not clipped again)
            int count = canvas.Save();
            var entry = new Entry { Kind = Open.Offscreen, SaveCount = count, Parent = canvas, Group = group };
            if (DeviceRaster.TryGetDeviceBox(total, local, out int left, out int top, out int width, out int height, out _))
            {
                entry.Bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
                entry.Left = left;
                entry.Top = top;
            }
            else
            {
                //Nothing of it reaches the device: drawn into a pixel that is never put down
                entry.Bitmap = new SKBitmap(new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Premul));
                entry.Left = int.MinValue;
            }
            var offscreen = new SKCanvas(entry.Bitmap);
            offscreen.Clear(SKColors.Transparent);
            offscreen.Translate(-entry.Left, -entry.Top);
            offscreen.Concat(canvas.TotalMatrix);
            if (areaUsable) { ClipArea(offscreen, group.AreaData, group.TransformData); }
            stack.Add(entry);
            return offscreen;
        }
        int saveCount = canvas.Save();
        if (areaUsable) { ClipArea(canvas, group.AreaData, group.TransformData); }
        using (var paint = new SKPaint { Color = SKColors.White.WithAlpha(DrawingRenderer.ScaleAlpha(255, group.Alpha)), BlendMode = ToBackend(group.BlendMode) })
        {
            canvas.SaveLayer(paint);
        }
        stack.Add(new Entry { Kind = Open.Group, SaveCount = saveCount, Coverage = coverage, CoverageScope = coverage ? SceneLook.EnterCoverage() : default });
        return canvas;
    }

    private static void PushClip(SKCanvas canvas, LottieClipCommand clip, List<Entry> stack)
    {
        int count = canvas.Save();
        if (!clip.TransformData.IsFinite)
        {
            //Nothing shows inside a clip that cannot be placed
            canvas.ClipRect(new SKRect(0f, 0f, 0f, 0f));
            stack.Add(new Entry { Kind = Open.CanvasClip, SaveCount = count });
            return;
        }
        if (clip.AreaData.HasRect && clip.TransformData.B == 0d && clip.TransformData.C == 0d)
        {
            ClipArea(canvas, clip.AreaData, clip.TransformData);
            stack.Add(new Entry { Kind = Open.CanvasClip, SaveCount = count });
            return;
        }
        canvas.SaveLayer(null);
        stack.Add(new Entry { Kind = Open.LayerClip, SaveCount = count, Clip = clip });
    }

    //Ends the innermost group or clip; returns the canvas to draw on
    private static SKCanvas Pop(SKCanvas canvas, List<Entry> stack)
    {
        if (stack.Count == 0) { return canvas; }
        Entry entry = stack[stack.Count - 1];
        stack.RemoveAt(stack.Count - 1);
        if (entry.Kind == Open.Offscreen)
        {
            canvas.Dispose();
            SKCanvas parent = entry.Parent;
            using (SKBitmap bitmap = entry.Bitmap)
            {
                if (entry.Left != int.MinValue)
                {
                    using var paint = new SKPaint { Color = SKColors.White.WithAlpha(DrawingRenderer.ScaleAlpha(255, entry.Group.Alpha)), BlendMode = ToBackend(entry.Group.BlendMode) };
                    parent.ResetMatrix();
                    parent.DrawBitmap(bitmap, SKRect.Create(entry.Left, entry.Top, bitmap.Width, bitmap.Height),
                        new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), paint);
                }
            }
            parent.RestoreToCount(entry.SaveCount);
            return parent;
        }
        if (entry.Kind == Open.LayerClip)
        {
            //Cut the layer by the clip path: keep it only where the path covers
            using (var keep = new SKPaint { BlendMode = SKBlendMode.DstIn })
            {
                canvas.SaveLayer(keep);
            }
            canvas.Save();
            if (entry.Clip.TransformData.IsFinite) { Concat(canvas, entry.Clip.TransformData); }
            using (SKPath path = entry.Clip.Path.ToBackendPath())
            using (var cover = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true })
            {
                if (entry.Clip.TransformData.IsFinite) { canvas.DrawPath(path, cover); }
            }
            canvas.Restore();
        }
        if (entry.Coverage) { entry.CoverageScope.Dispose(); }
        canvas.RestoreToCount(entry.SaveCount);
        return canvas;
    }

    private static SKColor ToBackend(Color color, float opacity)
    {
        SKColor c = GraphicsInterop.ToGraphics(color);
        return c.WithAlpha(DrawingRenderer.ScaleAlpha(c.Alpha, Math.Clamp(opacity, 0f, 1f)));
    }

    //A gradient's stops with their alphas multiplied by an opacity
    private static (SKColor[] Colors, float[] Positions) Stops(IReadOnlyList<LottieGradientStop> stops, float opacity)
    {
        var colors = new SKColor[stops.Count];
        var positions = new float[stops.Count];
        for (int i = 0; i < stops.Count; i++)
        {
            colors[i] = ToBackend(stops[i].Color, opacity);
            positions[i] = Math.Clamp(stops[i].Offset, 0f, 1f);
            if (i > 0 && positions[i] < positions[i - 1]) { positions[i] = positions[i - 1]; }
        }
        return (colors, positions);
    }

    //Sets a paint's colour or shader for a Lottie paint at an opacity; false when it paints nothing
    private static bool SetPaint(SKPaint paint, LottiePaint lottiePaint, float opacity)
    {
        switch (lottiePaint)
        {
            case LottieSolidPaint solid:
                paint.Color = ToBackend(solid.Color, opacity);
                return paint.Color.Alpha > 0;
            case LottieLinearGradient linear:
            {
                if (linear.Stops.Count == 0) { return false; }
                (SKColor[] colors, float[] positions) = Stops(linear.Stops, opacity);
                if (colors.Length == 1 || (linear.Start.X == linear.End.X && linear.Start.Y == linear.End.Y))
                {
                    paint.Color = colors[colors.Length - 1];
                    return true;
                }
                paint.Shader = SKShader.CreateLinearGradient(new SKPoint(linear.Start.X, linear.Start.Y), new SKPoint(linear.End.X, linear.End.Y),
                    colors, positions, SKShaderTileMode.Clamp);
                paint.Color = SKColors.Black;
                return true;
            }
            case LottieRadialGradient radial:
            {
                if (radial.Stops.Count == 0) { return false; }
                (SKColor[] colors, float[] positions) = Stops(radial.Stops, opacity);
                if (colors.Length == 1 || !(radial.Radius > 0f))
                {
                    paint.Color = colors[colors.Length - 1];
                    return true;
                }
                paint.Shader = SKShader.CreateRadialGradient(new SKPoint(radial.Center.X, radial.Center.Y), radial.Radius,
                    colors, positions, SKShaderTileMode.Clamp);
                paint.Color = SKColors.Black;
                return true;
            }
        }
        return false;
    }

    //The colour a paint shows as a whole: a solid colour's; a gradient's average (alpha included)
    private static Vector4 Representative(LottiePaint paint, float opacity)
    {
        switch (paint)
        {
            case LottieSolidPaint solid:
            {
                PixelFormats.Rgba32 c = solid.Color.ToRgba32();
                return new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, (c.A / 255f) * Math.Clamp(opacity, 0f, 1f));
            }
            case LottieLinearGradient linear:
                return Average(linear.Stops, opacity);
            case LottieRadialGradient radial:
                return Average(radial.Stops, opacity);
        }
        return Vector4.Zero;
    }

    private static Vector4 Average(IReadOnlyList<LottieGradientStop> stops, float opacity)
    {
        var colorStops = new List<ColorStop>(stops.Count);
        foreach (LottieGradientStop s in stops) { colorStops.Add(new ColorStop(Math.Clamp(s.Offset, 0f, 1f), s.Color)); }
        Vector4 average = LookColors.GradientAverage(colorStops);
        return new Vector4(average.X, average.Y, average.Z, average.W * Math.Clamp(opacity, 0f, 1f));
    }

    private static SKColor FromVector(Vector4 c) => new SKColor(
        LottieRecordingSink.Channel(c.X), LottieRecordingSink.Channel(c.Y), LottieRecordingSink.Channel(c.Z), LottieRecordingSink.Channel(c.W));

    //The line drawing of a path: the paper colour under it (fills only) and the outline in the line style
    private static void LineDrawing(SKCanvas canvas, PathGeometry geometry, LinePaint line, float alpha, bool paper)
    {
        if (geometry.IsEmpty) { return; }
        if (paper && line.Fill.HasValue)
        {
            using SKPath path = geometry.ToBackendPath();
            using var paperPaint = new SKPaint { Style = SKPaintStyle.Fill, Color = ToBackend(line.Fill.Value, alpha), IsAntialias = true };
            canvas.DrawPath(path, paperPaint);
        }
        LookPainter.StrokeGeometry(canvas, geometry, line.Stroke, ToBackend(line.Color, alpha));
    }

    private static void Fill(SKCanvas canvas, LottieFillCommand fill)
    {
        if (!fill.TransformData.IsFinite || fill.Path.IsEmpty) { return; }
        SceneLook look = SceneLook.Current;
        canvas.Save();
        try
        {
            Concat(canvas, fill.TransformData);
            if (look != null && look.ChangesPaint)
            {
                Vector4 representative = Representative(fill.Paint, fill.Opacity);
                if (look.Paint.Kind == SessionPaintKind.Line)
                {
                    LineDrawing(canvas, fill.Path, look.Paint.LinePaint, representative.W, true);
                    return;
                }
                using SKPath flatPath = fill.Path.ToBackendPath();
                using var flat = new SKPaint { Style = SKPaintStyle.Fill, Color = FromVector(representative), IsAntialias = true };
                if (flat.Color.Alpha > 0) { canvas.DrawPath(flatPath, flat); }
                return;
            }
            using var paint = new SKPaint { Style = SKPaintStyle.Fill, IsAntialias = true };
            try
            {
                if (!SetPaint(paint, fill.Paint, fill.Opacity)) { return; }
                using SKPath path = fill.Path.ToBackendPath();
                canvas.DrawPath(path, paint);
            }
            finally
            {
                (paint.Shader as IDisposable)?.Dispose();
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private static void Stroke(SKCanvas canvas, LottieStrokeCommand command)
    {
        LottieStroke stroke = command.Stroke;
        if (!command.TransformData.IsFinite || command.Path.IsEmpty || !(stroke.Width > 0f)) { return; }
        SceneLook look = SceneLook.Current;
        canvas.Save();
        try
        {
            Concat(canvas, command.TransformData);
            if (look != null && look.ChangesPaint && look.Paint.Kind == SessionPaintKind.Line)
            {
                LineDrawing(canvas, command.Path, look.Paint.LinePaint, Representative(stroke.Paint, stroke.Opacity).W, false);
                return;
            }
            PathGeometry geometry = command.Path;
            if (stroke.DashPattern != null && stroke.DashPattern.Count >= 2)
            {
                geometry = geometry.Dash(stroke.DashPattern, stroke.DashOffset);
                if (geometry.IsEmpty) { return; }
            }
            using var paint = new SKPaint
            {
                Style = SKPaintStyle.Stroke,
                IsAntialias = true,
                StrokeWidth = stroke.Width,
                StrokeMiter = stroke.MiterLimit,
                StrokeCap = stroke.Cap switch
                {
                    LottieLineCap.Round => SKStrokeCap.Round,
                    LottieLineCap.Square => SKStrokeCap.Square,
                    _ => SKStrokeCap.Butt,
                },
                StrokeJoin = stroke.Join switch
                {
                    LottieLineJoin.Round => SKStrokeJoin.Round,
                    LottieLineJoin.Bevel => SKStrokeJoin.Bevel,
                    _ => SKStrokeJoin.Miter,
                },
            };
            try
            {
                if (!SetPaint(paint, stroke.Paint, stroke.Opacity)) { return; }
                using SKPath path = geometry.ToBackendPath();
                canvas.DrawPath(path, paint);
            }
            finally
            {
                (paint.Shader as IDisposable)?.Dispose();
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private static void Image(SKCanvas canvas, LottieImageCommand image, Func<string, ImageSource> images)
    {
        ImageSource source = images?.Invoke(image.AssetId);
        SKBitmap bitmap = source?.Bitmap;
        if (bitmap == null || bitmap.Width == 0 || bitmap.Height == 0 || !(image.Opacity > 0f)) { return; }
        SceneLook look = SceneLook.Current;
        if (look != null && look.ChangesPaint && look.Paint.Kind == SessionPaintKind.Line) { return; }
        LottieAffine place = image.ImageTransformData(bitmap.Width, bitmap.Height);
        if (!place.IsFinite) { return; }
        canvas.Save();
        try
        {
            Concat(canvas, place);
            var rect = new SKRect(0f, 0f, bitmap.Width, bitmap.Height);
            if (look != null && look.ChangesPaint)
            {
                Vector4 average = LookColors.PictureAverage(source, null);
                average.W *= image.Opacity;
                using var flat = new SKPaint { Style = SKPaintStyle.Fill, Color = FromVector(average), IsAntialias = true };
                if (flat.Color.Alpha > 0) { canvas.DrawRect(rect, flat); }
                return;
            }
            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha(DrawingRenderer.ScaleAlpha(255, image.Opacity)) };
            canvas.DrawBitmap(bitmap, rect, rect, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None), paint);
        }
        finally
        {
            canvas.Restore();
        }
    }
}
