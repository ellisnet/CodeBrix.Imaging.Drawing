using System.Numerics;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Shapes;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// Draws shapes and freehand strokes under the current render-time look (<see cref="SceneLook"/>):
/// without one - or as authored - exactly the shape's own drawing; under a LINE look each shape's
/// geometry (a filled shape's boundary, an outlined shape's centre line, text's glyph outlines)
/// stroked in the look's line style (with the paper colour under filled shapes); under a FLAT look
/// pictures, sprites, noise and ownership maps as their representative colour over their rectangle
/// (gradient fills are made flat where the fill paint is created, <c>DrawingShape.CreateFillPaint</c>);
/// stroke sets are left out of a line drawing and drawn without their tips when flat.
/// Custom shapes (any type not built into this library) are drawn as authored in every look; an SVG
/// element repaints its own document (it reads the look itself when it draws).
/// </summary>
internal static class LookPainter
{
    //A shape in the current look (the time picks a sprite's frame)
    internal static void DrawShape(SKCanvas canvas, DrawingShape shape, SKColor color, double time)
    {
        SceneLook look = SceneLook.Current;
        if (look == null || !look.ChangesPaint)
        {
            DrawAsAuthored(canvas, shape, color, time);
            return;
        }
        if (look.Paint.Kind == SessionPaintKind.Line)
        {
            DrawLine(canvas, shape, color, time, look.Paint.LinePaint);
        }
        else
        {
            DrawFlat(canvas, shape, color, time);
        }
    }

    private static void DrawAsAuthored(SKCanvas canvas, DrawingShape shape, SKColor color, double time)
    {
        if (shape is SpriteShape sprite) { sprite.DrawAt(canvas, time); }
        else if (shape is BrushStrokesShape strokes) { strokes.DrawAt(canvas, time, true); }
        else { shape.Draw(canvas, color); }
    }

    //A freehand stroke in calibrated units in the current look: the line look draws its polyline in
    //  the line style; otherwise as authored
    internal static void DrawStroke(SKCanvas canvas, Stroke stroke, SKColor color)
    {
        SceneLook look = SceneLook.Current;
        if (look == null || look.Paint.Kind != SessionPaintKind.Line)
        {
            ElementPainter.DrawStroke(canvas, stroke, color);
            return;
        }
        StrokePoint[] points = stroke.GetPoints();
        if (points.Length < 1) { return; }
        LinePaint line = look.Paint.LinePaint;
        PathGeometry geometry;
        if (points.Length == 1)
        {
            geometry = PathGeometry.Circle(new PointF(points[0].X, points[0].Y), stroke.Width / 2f);
        }
        else
        {
            var builder = new PathGeometryBuilder();
            builder.MoveTo(new PointF(points[0].X, points[0].Y));
            for (int i = 1; i < points.Length; i++) { builder.LineTo(new PointF(points[i].X, points[i].Y)); }
            geometry = builder.Build();
        }
        StrokeGeometry(canvas, geometry, line.Stroke, LineColor(line.Color, color.Alpha / 255f));
    }

    private static void DrawLine(SKCanvas canvas, DrawingShape shape, SKColor color, double time, LinePaint line)
    {
        PathGeometry geometry;
        bool filled;
        float alpha;
        var colorValue = GraphicsInterop.ToImaging(color);
        switch (shape)
        {
            case ImageShape:
            case SpriteShape:
            case BrushStrokesShape:
            case ParticlesShape:
            case NoiseShape:
            case OwnershipShape:
                return;
            case TextShape text:
                geometry = text.GetOutline();
                filled = true;
                alpha = LookColors.BrushAlpha(colorValue, text.Fill);
                break;
            case TextBlockShape block:
                geometry = block.GetOutline();
                filled = block.IsFilled;
                alpha = filled ? LookColors.BrushAlpha(block.FillColor ?? colorValue, block.Fill) : color.Alpha / 255f;
                break;
            case PathShape path:
                geometry = path.GetOutline();
                filled = path.IsFilled;
                alpha = filled ? LookColors.BrushAlpha(path.FillColor ?? colorValue, path.Fill) : color.Alpha / 255f;
                break;
            case CircleShape circle:
                geometry = circle.GetOutline();
                filled = circle.IsFilled;
                alpha = filled ? LookColors.BrushAlpha(colorValue, circle.Fill) : color.Alpha / 255f;
                break;
            case EllipseShape ellipse:
                geometry = ellipse.GetOutline();
                filled = ellipse.IsFilled;
                alpha = filled ? LookColors.BrushAlpha(colorValue, ellipse.Fill) : color.Alpha / 255f;
                break;
            case RectangleShape rectangle:
                geometry = rectangle.GetOutline();
                filled = rectangle.IsFilled;
                alpha = filled ? LookColors.BrushAlpha(colorValue, rectangle.Fill) : color.Alpha / 255f;
                break;
            case PolylineShape polyline:
                geometry = polyline.GetOutline();
                filled = polyline.IsFilled;
                alpha = filled ? LookColors.BrushAlpha(colorValue, polyline.Fill) : color.Alpha / 255f;
                break;
            case BrushStrokeShape brush:
                geometry = brush.GetOutline();
                filled = true;
                alpha = LookColors.BrushAlpha(colorValue, brush.Fill);
                break;
            case LineShape:
            case ArrowShape:
                geometry = shape.GetOutline();
                filled = false;
                alpha = color.Alpha / 255f;
                break;
            default:
                DrawAsAuthored(canvas, shape, color, time);
                return;
        }
        if (geometry == null || geometry.IsEmpty) { return; }
        if (filled && line.Fill.HasValue)
        {
            using SKPath path = geometry.ToBackendPath();
            using var paper = new SKPaint { Style = SKPaintStyle.Fill, Color = LineColor(line.Fill.Value, alpha), IsAntialias = true };
            canvas.DrawPath(path, paper);
        }
        StrokeGeometry(canvas, geometry, line.Stroke, LineColor(line.Color, alpha));
    }

    private static void DrawFlat(SKCanvas canvas, DrawingShape shape, SKColor color, double time)
    {
        switch (shape)
        {
            case ImageShape image:
            {
                Vector4 average = LookColors.PictureAverage(image.Source, image.SourceRectangle);
                FillRectangle(canvas, image.Destination, Tinted(average, image.Tint));
                return;
            }
            case SpriteShape sprite:
            {
                Vector4 average = LookColors.PictureAverage(sprite.Sheet.GetFrame(sprite.GetFrameAt(time)), null);
                FillRectangle(canvas, sprite.Destination, Tinted(average, sprite.Tint));
                return;
            }
            case NoiseShape noise:
                FillRectangle(canvas, noise.Area, noise.RampAverage);
                return;
            case BrushStrokesShape strokes:
                //Each stroke in its own (or picked) colour without its tip
                strokes.DrawAt(canvas, time, false);
                return;
            case OwnershipShape ownership:
            {
                Rgba32Values(ownership.RepresentativeColor, out Vector4 c);
                FillRectangle(canvas, ownership.Destination, c);
                return;
            }
            default:
                DrawAsAuthored(canvas, shape, color, time);
                return;
        }
    }

    private static void Rgba32Values(Color color, out Vector4 value)
    {
        PixelFormats.Rgba32 c = color.ToRgba32();
        value = new Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
    }

    //A picture's average times its tint (straight channels, alpha included)
    private static Vector4 Tinted(Vector4 average, Color? tint)
    {
        if (!tint.HasValue) { return average; }
        Rgba32Values(tint.Value, out Vector4 t);
        return new Vector4(Clamp01(average.X * t.X), Clamp01(average.Y * t.Y), Clamp01(average.Z * t.Z), Clamp01(average.W * t.W));
    }

    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

    private static void FillRectangle(SKCanvas canvas, RectangleF rectangle, Vector4 straight)
    {
        Color color = LookColors.ToColor(straight);
        if (color.ToRgba32().A == 0) { return; }
        using var paint = new SKPaint { Style = SKPaintStyle.Fill, Color = GraphicsInterop.ToGraphics(color), IsAntialias = true };
        canvas.DrawRect(new SKRect(rectangle.Left, rectangle.Top, rectangle.Right, rectangle.Bottom), paint);
    }

    //A look colour with its alpha multiplied by a shape's alpha (0..1)
    private static SKColor LineColor(Color color, float alpha)
    {
        SKColor c = GraphicsInterop.ToGraphics(color);
        return c.WithAlpha(DrawingRenderer.ScaleAlpha(c.Alpha, alpha < 0f ? 0f : alpha));
    }

    //Strokes a geometry in a stroke style: dashed and stroked as a path shape strokes, a fixed
    //  width measured in the drawing's reference space
    internal static void StrokeGeometry(SKCanvas canvas, PathGeometry geometry, PathStrokeStyle style, SKColor color)
    {
        if (geometry == null || geometry.IsEmpty || color.Alpha == 0) { return; }
        using SKPaint paint = CreateStrokePaint(style, color);
        if (style.IsFixedWidth)
        {
            FixedWidthStroke.TryDraw(canvas, geometry, style, paint);
            return;
        }
        PathGeometry drawn = style.IsDashed ? geometry.Dash(style.DashPatternValue, style.DashOffset) : geometry;
        if (drawn.IsEmpty) { return; }
        using SKPath path = drawn.ToBackendPath();
        canvas.DrawPath(path, paint);
    }

    private static SKPaint CreateStrokePaint(PathStrokeStyle style, SKColor color) => new SKPaint
    {
        Style = SKPaintStyle.Stroke,
        Color = color,
        StrokeWidth = style.Width,
        StrokeCap = style.Cap switch
        {
            PathStrokeCap.Butt => SKStrokeCap.Butt,
            PathStrokeCap.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Round,
        },
        StrokeJoin = style.Join switch
        {
            PathStrokeJoin.Miter => SKStrokeJoin.Miter,
            PathStrokeJoin.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Round,
        },
        StrokeMiter = style.MiterLimit,
        IsAntialias = true,
    };
}
