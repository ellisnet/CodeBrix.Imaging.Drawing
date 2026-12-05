using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.PixelFormats;
#if !NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#endif

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

// <summary>
// What a re-recording of the scene adds beyond the part overrides (all of it opt-in; null fields
// change nothing): mix-blend-mode and isolation per element id, non-scaling strokes per element
// id with the document-to-drawing matrix they are measured in, a render-time look, and the
// effects switch. Shared by both packages' SVG assemblies.
// </summary>
internal sealed class SvgRecordOptions
{
    public IReadOnlyDictionary<string, SKBlendMode> BlendModes;

    public IReadOnlySet<string> Isolated;

    public IReadOnlySet<string> NonScalingStrokes;

    // Document units -> drawing units (the shape's fit; identity for the document's own picture)
    public Matrix3x2 DrawingMatrix = Matrix3x2.Identity;

    // Repaints fills, strokes, text and images (null: as authored)
    public SvgLook Look;

    // Leaves filters out (the session's effects switch)
    public bool EffectsOff;

    public bool HasBlending => (BlendModes != null && BlendModes.Count > 0) || (Isolated != null && Isolated.Count > 0);

    public bool IsEmpty => !HasBlending && (NonScalingStrokes == null || NonScalingStrokes.Count == 0) && Look == null && !EffectsOff;

    // The blend mode a CSS mix-blend-mode keyword names; null for normal or an unknown keyword
    public static SKBlendMode? BlendModeOf(string keyword) => keyword?.Trim() switch
    {
        "multiply" => SKBlendMode.Multiply,
        "screen" => SKBlendMode.Screen,
        "overlay" => SKBlendMode.Overlay,
        "darken" => SKBlendMode.Darken,
        "lighten" => SKBlendMode.Lighten,
        "color-dodge" => SKBlendMode.ColorDodge,
        "color-burn" => SKBlendMode.ColorBurn,
        "hard-light" => SKBlendMode.HardLight,
        "soft-light" => SKBlendMode.SoftLight,
        "difference" => SKBlendMode.Difference,
        "exclusion" => SKBlendMode.Exclusion,
        "hue" => SKBlendMode.Hue,
        "saturation" => SKBlendMode.Saturation,
        "color" => SKBlendMode.Color,
        "luminosity" => SKBlendMode.Luminosity,
        "plus-lighter" => SKBlendMode.Plus,
        _ => null,
    };
}

// The render-time look a document is recorded under: line (with its line paint) or flat
internal sealed class SvgLook
{
    public SvgLook(SessionPaintKind kind, LinePaint line)
    {
        Kind = kind;
        Line = line;
    }

    public SessionPaintKind Kind { get; }

    public LinePaint Line { get; }

    public override bool Equals(object obj) => obj is SvgLook other && other.Kind == Kind && ReferenceEquals(other.Line, Line);

    public override int GetHashCode() => HashCode.Combine(Kind, Line);
}

// <summary>
// Rewrites one node's own display list for the record options: non-scaling strokes drawn in
// drawing units, and the look's repainting (line: the paper colour under fills and every outline
// in the line style, images left out; flat: fills in their representative colour - a gradient's
// average - and images as their pixels' average). What is inside a coverage layer (a mask
// composited with destination-in and the like) is left as it is. The pictures it makes are
// added to `transient` so the backend converts them afresh.
// </summary>
internal sealed class SvgDisplayListRewriter
{
    private static readonly ConditionalWeakTable<SKImage, StrongBox<Vector4>> ImageAverages = new();

    private readonly SvgRecordOptions _options;
    private readonly HashSet<SKPicture> _transient;
    private readonly ImagingSvgAssetLoader _assetLoader;

    public SvgDisplayListRewriter(SvgRecordOptions options, HashSet<SKPicture> transient, ImagingSvgAssetLoader assetLoader)
    {
        _options = options;
        _transient = transient;
        _assetLoader = assetLoader;
    }

    // Rewrites a picture drawn under the row-vector matrix `current` (picture -> document); the
    //   same picture when nothing changes
    public SKPicture Rewrite(SKPicture picture, Matrix3x2 current, bool nonScaling, bool coverage)
    {
        if (picture?.Commands == null) { return picture; }
        SvgLook look = coverage ? null : _options.Look;
        if (!nonScaling && look == null) { return picture; }
        var commands = new List<CanvasCommand>(picture.Commands.Count);
        var matrices = new Stack<(Matrix3x2 Matrix, int CoverageDepth)>();
        int coverageDepth = 0;
        bool changed = false;
        foreach (CanvasCommand command in picture.Commands)
        {
            switch (command)
            {
                case SaveCanvasCommand:
                    matrices.Push((current, coverageDepth));
                    commands.Add(command);
                    continue;
                case SaveLayerCanvasCommand saveLayer:
                    matrices.Push((current, coverageDepth));
                    if (saveLayer.Paint != null && IsCoverage(saveLayer.Paint.BlendMode)) { coverageDepth++; }
                    commands.Add(command);
                    continue;
                case RestoreCanvasCommand:
                    if (matrices.Count > 0) { (current, coverageDepth) = matrices.Pop(); }
                    commands.Add(command);
                    continue;
                case SetMatrixCanvasCommand setMatrix:
                    current = SvgPartRenderer.ToNumerics(setMatrix.DeltaMatrix) * current;
                    commands.Add(command);
                    continue;
            }
            SvgLook here = coverageDepth > 0 ? null : look;
            switch (command)
            {
                case DrawPictureCanvasCommand drawPicture when drawPicture.Picture != null:
                {
                    SKPicture inner = Rewrite(drawPicture.Picture, current, nonScaling, coverage || coverageDepth > 0);
                    if (!ReferenceEquals(inner, drawPicture.Picture))
                    {
                        commands.Add(new DrawPictureCanvasCommand(inner));
                        changed = true;
                    }
                    else
                    {
                        commands.Add(command);
                    }
                    break;
                }
                case DrawPathCanvasCommand draw when draw.Path != null && draw.Paint != null:
                    if (here == null)
                    {
                        if (nonScaling && draw.Paint.Style == SKPaintStyle.Stroke)
                        {
                            AddDrawingUnitStroke(commands, draw.Path, draw.Paint, current);
                            changed = true;
                        }
                        else
                        {
                            commands.Add(command);
                        }
                        break;
                    }
                    changed = true;
                    AddLooked(commands, draw.Path, draw.Paint, current, here, nonScaling);
                    break;
                case DrawTextCanvasCommand text when here != null && text.Paint != null:
                {
                    changed = true;
                    SKPath outline = _assetLoader?.GetTextPath(text.Text, text.Paint, text.X, text.Y);
                    if (here.Kind == SessionPaintKind.Flat)
                    {
                        commands.Add(new DrawTextCanvasCommand(text.Text, text.X, text.Y, FlatPaint(text.Paint)));
                    }
                    else if (outline != null)
                    {
                        AddLooked(commands, outline, text.Paint, current, here, false);
                    }
                    break;
                }
                case DrawTextBlobCanvasCommand blob when here != null && blob.Paint != null && blob.TextBlob != null:
                {
                    changed = true;
                    if (here.Kind == SessionPaintKind.Flat)
                    {
                        commands.Add(new DrawTextBlobCanvasCommand(blob.TextBlob, blob.X, blob.Y, FlatPaint(blob.Paint)));
                    }
                    else
                    {
                        SKPath outline = BlobOutline(blob);
                        if (outline != null) { AddLooked(commands, outline, blob.Paint, current, here, false); }
                    }
                    break;
                }
                case DrawImageCanvasCommand image when here != null && image.Image != null:
                {
                    changed = true;
                    if (here.Kind == SessionPaintKind.Flat)
                    {
                        Vector4 average = ImageAverage(image.Image);
                        float alpha = average.W * ((image.Paint?.Color?.Alpha ?? 255) / 255f);
                        if (alpha > 0f)
                        {
                            var rect = new SKPath();
                            rect.AddRect(image.Dest);
                            commands.Add(new DrawPathCanvasCommand(rect, SolidPaint(average, alpha)));
                        }
                    }
                    break;
                }
                default:
                    commands.Add(command);
                    break;
            }
        }
        if (!changed) { return picture; }
        var result = new SKPicture(picture.CullRect, commands);
        _transient?.Add(result);
        return result;
    }

    private static bool IsCoverage(SKBlendMode mode) => mode is SKBlendMode.DstIn or SKBlendMode.DstOut or SKBlendMode.DstATop
        or SKBlendMode.SrcIn or SKBlendMode.SrcOut or SKBlendMode.SrcATop or SKBlendMode.Xor or SKBlendMode.Clear;

    private void AddLooked(List<CanvasCommand> commands, SKPath path, SKPaint paint, Matrix3x2 current, SvgLook look, bool nonScaling)
    {
        bool fill = paint.Style != SKPaintStyle.Stroke;
        if (look.Kind == SessionPaintKind.Flat)
        {
            if (fill)
            {
                commands.Add(new DrawPathCanvasCommand(path, FlatPaint(paint)));
            }
            else if (nonScaling)
            {
                AddDrawingUnitStroke(commands, path, paint, current);
            }
            else
            {
                commands.Add(new DrawPathCanvasCommand(path, paint));
            }
            return;
        }
        LinePaint line = look.Line;
        float alpha = BrushAlpha(paint);
        if (fill && line.Fill.HasValue)
        {
            commands.Add(new DrawPathCanvasCommand(path, ColorPaint(line.Fill.Value, alpha, SKPaintStyle.Fill)));
        }
        SKPaint linePaint = LineStrokePaint(line, alpha);
        if (line.Stroke.IsFixedWidth || nonScaling)
        {
            AddDrawingUnitStroke(commands, path, linePaint, current);
        }
        else
        {
            commands.Add(new DrawPathCanvasCommand(path, linePaint));
        }
    }

    // A stroke whose width (and dashes) are measured in drawing units: the path is drawn
    //   pre-transformed into drawing units under the inverse of that transform
    private void AddDrawingUnitStroke(List<CanvasCommand> commands, SKPath path, SKPaint paint, Matrix3x2 current)
    {
        Matrix3x2 toDrawing = current * _options.DrawingMatrix;
        if (!Matrix3x2.Invert(toDrawing, out Matrix3x2 back))
        {
            commands.Add(new DrawPathCanvasCommand(path, paint));
            return;
        }
        SKPath moved = ShimPaths.Transformed(path, toDrawing);
        if (moved == null) { return; }
        commands.Add(new SaveCanvasCommand(0));
        commands.Add(new SetMatrixCanvasCommand(SvgPartRenderer.ToShim(back), SvgPartRenderer.ToShim(Matrix3x2.Identity)));
        commands.Add(new DrawPathCanvasCommand(moved, paint));
        commands.Add(new RestoreCanvasCommand(0));
    }

    private SKPath BlobOutline(DrawTextBlobCanvasCommand blob)
    {
        if (_assetLoader == null || blob.TextBlob.Text == null || blob.TextBlob.Points == null) { return null; }
        var outline = new SKPath();
        string text = blob.TextBlob.Text;
        int point = 0;
        for (int i = 0; i < text.Length && point < blob.TextBlob.Points.Length; i++, point++)
        {
            string unit = Char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? text.Substring(i++, 2) : text.Substring(i, 1);
            SKPoint p = blob.TextBlob.Points[point];
            SKPath glyph = _assetLoader.GetTextPath(unit, blob.Paint, blob.X + p.X, blob.Y + p.Y);
            if (glyph?.Commands == null) { continue; }
            foreach (PathCommand c in glyph.Commands) { outline.Commands.Add(c); }
        }
        return outline;
    }

    // A paint's alpha as a whole (a solid colour's; a gradient's mean alpha times the paint's)
    private static float BrushAlpha(SKPaint paint)
    {
        float paintAlpha = (paint.Color?.Alpha ?? 255) / 255f;
        Vector4? average = ShaderAverage(paint.Shader);
        return average.HasValue ? average.Value.W * paintAlpha : paintAlpha;
    }

    // A fill paint in its representative colour (a gradient's average)
    private static SKPaint FlatPaint(SKPaint paint)
    {
        Vector4? average = ShaderAverage(paint.Shader);
        if (!average.HasValue) { return paint; }
        SKPaint flat = paint.Clone();
        flat.Shader = null;
        flat.Color = ToShimColor(average.Value, average.Value.W * ((paint.Color?.Alpha ?? 255) / 255f));
        return flat;
    }

    private static Vector4? ShaderAverage(SKShader shader)
    {
        SKColorF[] colors;
        float[] positions;
        switch (shader)
        {
            case ColorShader solid:
                return new Vector4(solid.Color.Red / 255f, solid.Color.Green / 255f, solid.Color.Blue / 255f, solid.Color.Alpha / 255f);
            case LinearGradientShader linear:
                colors = linear.Colors;
                positions = linear.ColorPos;
                break;
            case RadialGradientShader radial:
                colors = radial.Colors;
                positions = radial.ColorPos;
                break;
            case TwoPointConicalGradientShader conical:
                colors = conical.Colors;
                positions = conical.ColorPos;
                break;
            default:
                return null;
        }
        if (colors == null || colors.Length == 0) { return null; }
        var stops = new List<ColorStop>(colors.Length);
        for (int i = 0; i < colors.Length; i++)
        {
            float position = positions != null && i < positions.Length ? positions[i]
                : (colors.Length == 1 ? 0f : i / (float)(colors.Length - 1));
            SKColorF c = colors[i];
            stops.Add(new ColorStop(Math.Clamp(position, 0f, 1f), Color.FromRgba(Byte(c.Red), Byte(c.Green), Byte(c.Blue), Byte(c.Alpha))));
        }
        return LookColors.GradientAverage(stops);
    }

    private static Vector4 ImageAverage(SKImage image)
    {
        StrongBox<Vector4> box = ImageAverages.GetValue(image, img =>
        {
            try
            {
                using Image<Rgba32> decoded = Image.Load<Rgba32>(img.Data);
                var bytes = new byte[decoded.Width * decoded.Height * 4];
                decoded.CopyPixelDataTo(bytes);
                return new StrongBox<Vector4>(LookColors.PixelAverage(bytes, decoded.Width * decoded.Height));
            }
            catch (Exception ex) when (ex is ImageFormatException || ex is ArgumentException || ex is NotSupportedException)
            {
                return new StrongBox<Vector4>(Vector4.Zero);
            }
        });
        return box.Value;
    }

    private static byte Byte(float v) => (byte)Math.Clamp(MathF.Round(v * 255f), 0f, 255f);

    private static SKColor ToShimColor(Vector4 c, float alpha) => new SKColor(Byte(c.X), Byte(c.Y), Byte(c.Z), Byte(Math.Clamp(alpha, 0f, 1f)));

    private static SKPaint SolidPaint(Vector4 c, float alpha) => new SKPaint
    {
        Style = SKPaintStyle.Fill,
        IsAntialias = true,
        Color = ToShimColor(c, alpha),
    };

    private static SKPaint ColorPaint(Color color, float alpha, SKPaintStyle style)
    {
        Rgba32 c = color.ToRgba32();
        return new SKPaint
        {
            Style = style,
            IsAntialias = true,
            Color = new SKColor(c.R, c.G, c.B, (byte)Math.Clamp(MathF.Round(c.A * Math.Clamp(alpha, 0f, 1f)), 0f, 255f)),
        };
    }

    private static SKPaint LineStrokePaint(LinePaint line, float alpha)
    {
        PathStrokeStyle style = line.Stroke;
        SKPaint paint = ColorPaint(line.Color, alpha, SKPaintStyle.Stroke);
        paint.StrokeWidth = style.Width;
        paint.StrokeCap = style.Cap switch
        {
            PathStrokeCap.Butt => SKStrokeCap.Butt,
            PathStrokeCap.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Round,
        };
        paint.StrokeJoin = style.Join switch
        {
            PathStrokeJoin.Miter => SKStrokeJoin.Miter,
            PathStrokeJoin.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Round,
        };
        paint.StrokeMiter = style.MiterLimit;
        float[] dashes = style.DashPatternValue;
        if (dashes != null && dashes.Length > 0)
        {
            float[] even = dashes.Length % 2 == 1 ? Concat(dashes, dashes) : dashes;
            paint.PathEffect = SKPathEffect.CreateDash(even, style.DashOffset);
        }
        return paint;
    }

    private static float[] Concat(float[] a, float[] b)
    {
        var r = new float[a.Length + b.Length];
        a.CopyTo(r, 0);
        b.CopyTo(r, a.Length);
        return r;
    }
}

// Shim path geometry through the shared path arithmetic (both packages compute the same points)
internal static class ShimPaths
{
    // The path under a row-vector matrix (arcs and ovals as the shared cubics); null when empty
    public static SKPath Transformed(SKPath path, Matrix3x2 matrix)
    {
        DrawingPath drawing = ShimPathConverter.ToPath(path, matrix);
        if (drawing == null) { return null; }
#if NOSKIA
        PathGeometry geometry = PathGeometry.FromDrawingPath(drawing);
#else
        PathGeometry geometry = PathGeometry.FromSkiaPath(drawing);
#endif
        return FromGeometry(geometry, path.FillType);
    }

    // A geometry as a shim path; null when it is empty
    public static SKPath FromGeometry(PathGeometry geometry, SKPathFillType fillType)
    {
        if (geometry == null || geometry.IsEmpty) { return null; }
        var result = new SKPath { FillType = fillType };
        foreach (PathContour contour in geometry.Contours)
        {
            result.MoveTo(contour.StartPoint.X, contour.StartPoint.Y);
            foreach (PathSegment segment in contour.GetSegments())
            {
                switch (segment.Kind)
                {
                    case PathSegmentKind.Quadratic:
                        result.QuadTo(segment.Control1.X, segment.Control1.Y, segment.End.X, segment.End.Y);
                        break;
                    case PathSegmentKind.Cubic:
                        result.CubicTo(segment.Control1.X, segment.Control1.Y, segment.Control2.X, segment.Control2.Y, segment.End.X, segment.End.Y);
                        break;
                    default:
                        result.LineTo(segment.End.X, segment.End.Y);
                        break;
                }
            }
            if (contour.IsClosed) { result.Close(); }
        }
        return result;
    }

    // The geometry of a shim path under a row-vector matrix (null when it has none)
    public static PathGeometry Geometry(SKPath path, Matrix3x2? matrix)
    {
        DrawingPath drawing = ShimPathConverter.ToPath(path, matrix);
        if (drawing == null) { return null; }
#if NOSKIA
        return PathGeometry.FromDrawingPath(drawing);
#else
        return PathGeometry.FromSkiaPath(drawing);
#endif
    }
}
