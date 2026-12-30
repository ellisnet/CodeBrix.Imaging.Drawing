using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;

// <summary>
// Maps the shim (ShimSkiaSharp) intermediate-representation types produced by the SVG
// scene compiler onto the managed CodeBrix.Imaging.Drawing.NoSkia drawing types, and
// replays compiled display lists (<see cref="SKPicture"/>) onto a
// <see cref="DrawingCanvas"/> - the SkiaSharp-free counterpart of CodeBrix.SkiaSvg's
// <c>SkiaModel</c>. Features the managed canvas cannot express (Perlin-noise shaders,
// color spaces, filter quality on paints) degrade gracefully and are noted at their
// conversion sites.
// </summary>
internal class NoSkiaModel
{
    private readonly INoSkiaTextRenderer _textRenderer;
    private readonly INoSkiaImageFilterFactory _imageFilterFactory;
    private readonly Dictionary<SKImage, DrawingBitmap> _imageCache = new Dictionary<SKImage, DrawingBitmap>();

    // <summary>
    // Initializes a new <see cref="NoSkiaModel"/>.
    // </summary>
    // <param name="textRenderer">
    // The renderer for text commands; or <c>null</c> to skip text commands.
    // </param>
    // <param name="imageFilterFactory">
    // The factory that builds <see cref="DrawingImageFilter"/> evaluators from shim
    // image-filter graphs; or <c>null</c> to render save-layers without image filters.
    // </param>
    public NoSkiaModel(INoSkiaTextRenderer textRenderer = null, INoSkiaImageFilterFactory imageFilterFactory = null)
    {
        _textRenderer = textRenderer;
        _imageFilterFactory = imageFilterFactory;
    }

    // <summary>
    // An optional callback invoked with each shim shader this model cannot express, at the
    // moment the paint carrying it is converted (or, for a shader used as a filter source,
    // at the moment the filter is evaluated). The shader instance is passed rather than a
    // message so that the caller can tell WHY the paint degraded - a
    // Perlin-noise shader is a dropped <c>feTurbulence</c> - and report it in its own
    // vocabulary.
    // </summary>
    public Action<SKShader> UnsupportedShader { get; set; }

    // <summary>
    // Converts a shim picture into a drawing picture - the hook a pattern fill needs,
    // because its tile is itself a compiled display list. Set by whoever owns the
    // conversion, so that the tile a pattern paints comes from the same converter (and the
    // same identity cache) as the picture carrying it. While it is unset a pattern fill
    // cannot be tiled and degrades to the paint's plain color.
    // </summary>
    public Func<SKPicture, DrawingPicture> ConvertPicture { get; set; }

    // <summary>
    // Reports a shader that could not be expressed through <see cref="UnsupportedShader"/>.
    // </summary>
    // <param name="shader">The shader that degraded; ignored when <c>null</c>.</param>
    public void ReportUnsupportedShader(SKShader shader)
    {
        if (shader == null) { return; }
        UnsupportedShader?.Invoke(shader);
    }

    // <summary>Converts a shim <see cref="SKPoint"/> to a drawing point.</summary>
    // <param name="point">The shim point.</param>
    // <returns>The corresponding drawing point.</returns>
    public DrawingPoint ToDrawingPoint(SKPoint point)
    {
        return new DrawingPoint(point.X, point.Y);
    }

    // <summary>Converts a shim <see cref="SKRect"/> to a drawing rectangle.</summary>
    // <param name="rect">The shim rectangle.</param>
    // <returns>The corresponding drawing rectangle.</returns>
    public DrawingRect ToDrawingRect(SKRect rect)
    {
        return new DrawingRect(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    // <summary>
    // Converts a shim <see cref="SKMatrix"/> (Skia field convention: ScaleX/SkewX/TransX,
    // SkewY/ScaleY/TransY) to a row-vector <see cref="Matrix3x2"/>, so that a shim
    // translate(10, 0) moves points +10 in x. The shim's perspective values have no
    // affine counterpart and are dropped (SVG transforms never carry perspective).
    // </summary>
    // <param name="matrix">The shim matrix.</param>
    // <returns>The corresponding affine matrix.</returns>
    public Matrix3x2 ToMatrix(SKMatrix matrix) => ShimPathConverter.ToMatrix(matrix);

    // <summary>Converts a shim <see cref="SKColor"/> to a drawing color.</summary>
    // <param name="color">The shim color.</param>
    // <returns>The corresponding drawing color.</returns>
    public DrawingColor ToDrawingColor(SKColor color)
    {
        return new DrawingColor(color.Red, color.Green, color.Blue, color.Alpha);
    }

    // <summary>Converts a shim <see cref="SKColorF"/> to a drawing color.</summary>
    // <param name="color">The shim floating-point color.</param>
    // <returns>The corresponding drawing color.</returns>
    public DrawingColor ToDrawingColor(SKColorF color)
    {
        return new DrawingColor(
            (byte)Math.Clamp((int)((color.Red * 255f) + 0.5f), 0, 255),
            (byte)Math.Clamp((int)((color.Green * 255f) + 0.5f), 0, 255),
            (byte)Math.Clamp((int)((color.Blue * 255f) + 0.5f), 0, 255),
            (byte)Math.Clamp((int)((color.Alpha * 255f) + 0.5f), 0, 255));
    }

    // <summary>Converts an array of shim colors to an array of drawing colors.</summary>
    // <param name="colors">The shim colors.</param>
    // <returns>An array of corresponding drawing colors.</returns>
    public DrawingColor[] ToDrawingColors(SKColor[] colors)
    {
        var drawingColors = new DrawingColor[colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            drawingColors[i] = ToDrawingColor(colors[i]);
        }
        return drawingColors;
    }

    // <summary>Converts an array of shim floating-point colors to an array of drawing colors.</summary>
    // <param name="colors">The shim floating-point colors.</param>
    // <returns>An array of corresponding drawing colors.</returns>
    public DrawingColor[] ToDrawingColors(SKColorF[] colors)
    {
        var drawingColors = new DrawingColor[colors.Length];
        for (int i = 0; i < colors.Length; i++)
        {
            drawingColors[i] = ToDrawingColor(colors[i]);
        }
        return drawingColors;
    }

    // <summary>Converts a shim <see cref="SKPaintStyle"/> to a drawing paint style.</summary>
    // <param name="paintStyle">The shim paint style.</param>
    // <returns>The corresponding drawing paint style.</returns>
    public DrawingPaintStyle ToDrawingPaintStyle(SKPaintStyle paintStyle)
    {
        return paintStyle switch
        {
            SKPaintStyle.Fill => DrawingPaintStyle.Fill,
            SKPaintStyle.Stroke => DrawingPaintStyle.Stroke,
            SKPaintStyle.StrokeAndFill => DrawingPaintStyle.StrokeAndFill,
            _ => DrawingPaintStyle.Fill
        };
    }

    // <summary>Converts a shim <see cref="SKStrokeCap"/> to a drawing stroke cap.</summary>
    // <param name="strokeCap">The shim stroke cap.</param>
    // <returns>The corresponding drawing stroke cap.</returns>
    public DrawingStrokeCap ToDrawingStrokeCap(SKStrokeCap strokeCap)
    {
        return strokeCap switch
        {
            SKStrokeCap.Butt => DrawingStrokeCap.Butt,
            SKStrokeCap.Round => DrawingStrokeCap.Round,
            SKStrokeCap.Square => DrawingStrokeCap.Square,
            _ => DrawingStrokeCap.Butt
        };
    }

    // <summary>Converts a shim <see cref="SKStrokeJoin"/> to a drawing stroke join.</summary>
    // <param name="strokeJoin">The shim stroke join.</param>
    // <returns>The corresponding drawing stroke join.</returns>
    public DrawingStrokeJoin ToDrawingStrokeJoin(SKStrokeJoin strokeJoin)
    {
        return strokeJoin switch
        {
            SKStrokeJoin.Miter => DrawingStrokeJoin.Miter,
            SKStrokeJoin.Round => DrawingStrokeJoin.Round,
            SKStrokeJoin.Bevel => DrawingStrokeJoin.Bevel,
            _ => DrawingStrokeJoin.Miter
        };
    }

    // <summary>Converts a shim <see cref="SKShaderTileMode"/> to a drawing shader tile mode.</summary>
    // <param name="shaderTileMode">The shim shader tile mode.</param>
    // <returns>The corresponding drawing shader tile mode.</returns>
    public DrawingShaderTileMode ToDrawingShaderTileMode(SKShaderTileMode shaderTileMode)
    {
        return shaderTileMode switch
        {
            SKShaderTileMode.Clamp => DrawingShaderTileMode.Clamp,
            SKShaderTileMode.Repeat => DrawingShaderTileMode.Repeat,
            SKShaderTileMode.Mirror => DrawingShaderTileMode.Mirror,
            SKShaderTileMode.Decal => DrawingShaderTileMode.Decal,
            _ => DrawingShaderTileMode.Clamp
        };
    }

    // <summary>Converts a shim <see cref="SKBlendMode"/> to a drawing blend mode.</summary>
    // <param name="blendMode">The shim blend mode.</param>
    // <returns>The corresponding drawing blend mode.</returns>
    public DrawingBlendMode ToDrawingBlendMode(SKBlendMode blendMode)
    {
        return blendMode switch
        {
            SKBlendMode.Clear => DrawingBlendMode.Clear,
            SKBlendMode.Src => DrawingBlendMode.Src,
            SKBlendMode.Dst => DrawingBlendMode.Dst,
            SKBlendMode.SrcOver => DrawingBlendMode.SrcOver,
            SKBlendMode.DstOver => DrawingBlendMode.DstOver,
            SKBlendMode.SrcIn => DrawingBlendMode.SrcIn,
            SKBlendMode.DstIn => DrawingBlendMode.DstIn,
            SKBlendMode.SrcOut => DrawingBlendMode.SrcOut,
            SKBlendMode.DstOut => DrawingBlendMode.DstOut,
            SKBlendMode.SrcATop => DrawingBlendMode.SrcATop,
            SKBlendMode.DstATop => DrawingBlendMode.DstATop,
            SKBlendMode.Xor => DrawingBlendMode.Xor,
            SKBlendMode.Plus => DrawingBlendMode.Plus,
            SKBlendMode.Modulate => DrawingBlendMode.Modulate,
            SKBlendMode.Screen => DrawingBlendMode.Screen,
            SKBlendMode.Overlay => DrawingBlendMode.Overlay,
            SKBlendMode.Darken => DrawingBlendMode.Darken,
            SKBlendMode.Lighten => DrawingBlendMode.Lighten,
            SKBlendMode.ColorDodge => DrawingBlendMode.ColorDodge,
            SKBlendMode.ColorBurn => DrawingBlendMode.ColorBurn,
            SKBlendMode.HardLight => DrawingBlendMode.HardLight,
            SKBlendMode.SoftLight => DrawingBlendMode.SoftLight,
            SKBlendMode.Difference => DrawingBlendMode.Difference,
            SKBlendMode.Exclusion => DrawingBlendMode.Exclusion,
            SKBlendMode.Multiply => DrawingBlendMode.Multiply,
            SKBlendMode.Hue => DrawingBlendMode.Hue,
            SKBlendMode.Saturation => DrawingBlendMode.Saturation,
            SKBlendMode.Color => DrawingBlendMode.Color,
            SKBlendMode.Luminosity => DrawingBlendMode.Luminosity,
            _ => DrawingBlendMode.Clear
        };
    }

    // <summary>Converts a shim <see cref="SKClipOperation"/> to a drawing clip operation.</summary>
    // <param name="clipOperation">The shim clip operation.</param>
    // <returns>The corresponding drawing clip operation.</returns>
    public DrawingClipOperation ToDrawingClipOperation(SKClipOperation clipOperation)
        => ShimPathConverter.ToClipOperation(clipOperation);

    // <summary>Converts a shim <see cref="SKPathFillType"/> to a drawing path fill type.</summary>
    // <param name="pathFillType">The shim path fill type.</param>
    // <returns>The corresponding drawing path fill type.</returns>
    public DrawingPathFillType ToDrawingPathFillType(SKPathFillType pathFillType)
        => ShimPathConverter.ToPathFillType(pathFillType);

    // <summary>Converts a shim <see cref="SKFilterQuality"/> to drawing sampling options.</summary>
    // <param name="filterQuality">The shim filter quality.</param>
    // <returns>The corresponding drawing sampling options.</returns>
    public DrawingSamplingOptions ToDrawingSamplingOptions(SKFilterQuality filterQuality)
    {
        return filterQuality switch
        {
            SKFilterQuality.None => new DrawingSamplingOptions(DrawingFilterMode.Nearest),
            SKFilterQuality.Low => new DrawingSamplingOptions(DrawingFilterMode.Linear),
            SKFilterQuality.Medium => new DrawingSamplingOptions(DrawingFilterMode.Linear, DrawingMipmapMode.Linear),
            SKFilterQuality.High => new DrawingSamplingOptions(DrawingCubicResampler.Mitchell),
            _ => new DrawingSamplingOptions(DrawingFilterMode.Nearest)
        };
    }

    // <summary>
    // Decodes a shim <see cref="SKImage"/>'s encoded bytes into a drawing bitmap. Decoded
    // bitmaps are cached per shim image instance, so a picture drawn repeatedly decodes
    // each embedded image only once.
    // </summary>
    // <param name="image">The shim image.</param>
    // <returns>The decoded bitmap; or <c>null</c> when the image carries no decodable bytes.</returns>
    public DrawingBitmap ToDrawingBitmap(SKImage image)
    {
        if (image?.Data == null)
        {
            return null;
        }

        if (_imageCache.TryGetValue(image, out DrawingBitmap cached) && !cached.IsDisposed)
        {
            return cached;
        }

        DrawingBitmap decoded = DrawingBitmap.Decode(image.Data);
        if (decoded != null)
        {
            _imageCache[image] = decoded;
        }
        return decoded;
    }

    // <summary>Converts a shim <see cref="SKShader"/> to a drawing shader.</summary>
    // <param name="shader">The shim shader.</param>
    // <returns>
    // The corresponding drawing shader; or <c>null</c> for shader kinds the managed
    // canvas cannot express (Perlin-noise shaders, and pattern fills while
    // <see cref="ConvertPicture"/> is unset), in which case the paint falls back to its
    // plain color. Shim color spaces are dropped - the managed canvas always works in
    // sRGB.
    // </returns>
    public DrawingShader ToDrawingShader(SKShader shader)
    {
        switch (shader)
        {
            case ColorShader colorShader:
                {
                    //ColorSpace dropped: the managed canvas has no color-space support
                    return DrawingShader.CreateColor(ToDrawingColor(colorShader.Color));
                }
            case LinearGradientShader linearGradientShader:
                {
                    if (linearGradientShader.Colors == null || linearGradientShader.Colors.Length == 0
                        || linearGradientShader.ColorPos == null)
                    {
                        return null;
                    }

                    return DrawingShader.CreateLinearGradient(
                        ToDrawingPoint(linearGradientShader.Start),
                        ToDrawingPoint(linearGradientShader.End),
                        ToDrawingColors(linearGradientShader.Colors),
                        linearGradientShader.ColorPos,
                        ToDrawingShaderTileMode(linearGradientShader.Mode),
                        linearGradientShader.LocalMatrix is { } linearLocal ? ToMatrix(linearLocal) : (Matrix3x2?)null);
                }
            case RadialGradientShader radialGradientShader:
                {
                    if (radialGradientShader.Colors == null || radialGradientShader.Colors.Length == 0
                        || radialGradientShader.ColorPos == null)
                    {
                        return null;
                    }

                    return DrawingShader.CreateRadialGradient(
                        ToDrawingPoint(radialGradientShader.Center),
                        radialGradientShader.Radius,
                        ToDrawingColors(radialGradientShader.Colors),
                        radialGradientShader.ColorPos,
                        ToDrawingShaderTileMode(radialGradientShader.Mode),
                        radialGradientShader.LocalMatrix is { } radialLocal ? ToMatrix(radialLocal) : (Matrix3x2?)null);
                }
            case TwoPointConicalGradientShader twoPointConicalGradientShader:
                {
                    if (twoPointConicalGradientShader.Colors == null || twoPointConicalGradientShader.Colors.Length == 0
                        || twoPointConicalGradientShader.ColorPos == null)
                    {
                        return null;
                    }

                    return DrawingShader.CreateTwoPointConicalGradient(
                        ToDrawingPoint(twoPointConicalGradientShader.Start),
                        twoPointConicalGradientShader.StartRadius,
                        ToDrawingPoint(twoPointConicalGradientShader.End),
                        twoPointConicalGradientShader.EndRadius,
                        ToDrawingColors(twoPointConicalGradientShader.Colors),
                        twoPointConicalGradientShader.ColorPos,
                        ToDrawingShaderTileMode(twoPointConicalGradientShader.Mode),
                        twoPointConicalGradientShader.LocalMatrix is { } conicalLocal ? ToMatrix(conicalLocal) : (Matrix3x2?)null);
                }
            case PictureShader pictureShader:
                {
                    DrawingPicture tile = pictureShader.Src != null
                        ? ConvertPicture?.Invoke(pictureShader.Src)
                        : null;
                    if (tile == null)
                    {
                        //Nothing to tile - the pattern compiled to no content, or no
                        //converter is wired. The paint draws nothing then (ToDrawingPaint); this
                        //is not reported, because a pattern that reaches the display list
                        //from a document always carries content and a converter.
                        return null;
                    }

                    DrawingRect tileRect = ToDrawingRect(pictureShader.Tile);
                    if (tileRect.Width <= 0 || tileRect.Height <= 0 || !float.IsFinite(tileRect.Width) || !float.IsFinite(tileRect.Height))
                    {
                        //A tile with no area covers nothing, so there is no tiling to do
                        return null;
                    }

                    Matrix3x2 localMatrix = ToMatrix(pictureShader.LocalMatrix);
                    return DrawingShader.CreatePicture(tile, tileRect,
                        ToDrawingShaderTileMode(pictureShader.TmX),
                        ToDrawingShaderTileMode(pictureShader.TmY),
                        localMatrix.IsIdentity ? (Matrix3x2?)null : localMatrix);
                }
            case PerlinNoiseFractalNoiseShader _:
            case PerlinNoiseTurbulenceShader _:
                {
                    //Perlin-noise shaders (SVG feTurbulence) are not supported - dropped
                    ReportUnsupportedShader(shader);
                    return null;
                }
            default:
                return null;
        }
    }

    // <summary>Converts a shim <see cref="SKColorFilter"/> to a drawing color filter.</summary>
    // <param name="colorFilter">The shim color filter.</param>
    // <returns>The corresponding drawing color filter, or <c>null</c>.</returns>
    public DrawingColorFilter ToDrawingColorFilter(SKColorFilter colorFilter)
    {
        switch (colorFilter)
        {
            case BlendModeColorFilter blendModeColorFilter:
                {
                    return DrawingColorFilter.CreateBlendMode(
                        ToDrawingColor(blendModeColorFilter.Color),
                        ToDrawingBlendMode(blendModeColorFilter.Mode));
                }
            case ColorMatrixColorFilter colorMatrixColorFilter:
                {
                    if (colorMatrixColorFilter.Matrix == null || colorMatrixColorFilter.Matrix.Length != 20)
                    {
                        return null;
                    }
                    return DrawingColorFilter.CreateColorMatrix(colorMatrixColorFilter.Matrix);
                }
            case LumaColorColorFilter _:
                {
                    return DrawingColorFilter.CreateLumaColor();
                }
            case TableColorFilter tableColorFilter:
                {
                    if (tableColorFilter.TableA == null
                        || tableColorFilter.TableR == null
                        || tableColorFilter.TableG == null
                        || tableColorFilter.TableB == null)
                    {
                        return null;
                    }
                    return DrawingColorFilter.CreateTable(
                        tableColorFilter.TableA,
                        tableColorFilter.TableR,
                        tableColorFilter.TableG,
                        tableColorFilter.TableB);
                }
            default:
                {
                    return null;
                }
        }
    }

    // <summary>
    // Converts a shim <see cref="SKImageFilter"/> graph through the optional
    // <see cref="INoSkiaImageFilterFactory"/>.
    // </summary>
    // <param name="imageFilter">The shim image filter.</param>
    // <returns>
    // The built evaluator; or <c>null</c> when no factory was provided or the factory
    // cannot evaluate the graph (the save-layer then composites without the filter).
    // </returns>
    public DrawingImageFilter ToDrawingImageFilter(SKImageFilter imageFilter)
    {
        if (imageFilter == null || _imageFilterFactory == null)
        {
            return null;
        }
        return _imageFilterFactory.Create(imageFilter);
    }

    // <summary>Converts a shim <see cref="SKPathEffect"/> to a drawing path effect (dashing only).</summary>
    // <param name="pathEffect">The shim path effect.</param>
    // <returns>The corresponding drawing path effect, or <c>null</c>.</returns>
    public DrawingPathEffect ToDrawingPathEffect(SKPathEffect pathEffect)
    {
        switch (pathEffect)
        {
            case DashPathEffect dashPathEffect:
                {
                    //DrawingPathEffect.CreateDash validates strictly; unusable interval
                    //sets (which Skia would silently ignore) drop the effect instead
                    float[] intervals = dashPathEffect.Intervals;
                    if (intervals == null || intervals.Length < 2 || intervals.Length % 2 != 0)
                    {
                        return null;
                    }
                    float sum = 0;
                    foreach (float interval in intervals)
                    {
                        if (interval < 0) { return null; }
                        sum += interval;
                    }
                    if (sum <= 0) { return null; }

                    return DrawingPathEffect.CreateDash(intervals, dashPathEffect.Phase);
                }
            default:
                {
                    return null;
                }
        }
    }

    // <summary>Converts a shim <see cref="SKPaint"/> to a drawing paint.</summary>
    // <param name="paint">The shim paint.</param>
    // <returns>The corresponding drawing paint, or <c>null</c>.</returns>
    public DrawingPaint ToDrawingPaint(SKPaint paint)
    {
        if (paint == null)
        {
            return null;
        }

        //Typeface/text properties, dithering, LCD rendering, and filter quality have no
        //counterpart on the managed paint and are dropped (filter quality is honored
        //separately when images are drawn)
        DrawingShader shader = ToDrawingShader(paint.Shader);
        //A pattern that gives no shader paints nothing (its plain color would be black)
        bool isEmptyPattern = shader == null && paint.Shader is PictureShader;
        return new DrawingPaint
        {
            Style = ToDrawingPaintStyle(paint.Style),
            IsAntialias = paint.IsAntialias,
            StrokeWidth = paint.StrokeWidth,
            StrokeCap = ToDrawingStrokeCap(paint.StrokeCap),
            StrokeJoin = ToDrawingStrokeJoin(paint.StrokeJoin),
            StrokeMiter = paint.StrokeMiter,
            Color = paint.Color is { } color && !isEmptyPattern ? ToDrawingColor(color) : DrawingColor.Empty,
            Shader = shader,
            ColorFilter = ToDrawingColorFilter(paint.ColorFilter),
            ImageFilter = ToDrawingImageFilter(paint.ImageFilter),
            PathEffect = ToDrawingPathEffect(paint.PathEffect),
            BlendMode = ToDrawingBlendMode(paint.BlendMode),
        };
    }

    // <summary>Converts a shim <see cref="SKPath"/> to a drawing path.</summary>
    // <param name="path">The shim path.</param>
    // <returns>The corresponding drawing path.</returns>
    public DrawingPath ToDrawingPath(SKPath path)
    {
        return ToDrawingPath(path, null);
    }

    // <summary>
    // Converts a shim <see cref="SKPath"/> to a drawing path, optionally transforming
    // every point. Endpoint arcs are converted to cubic Béziers, and
    // oval/circle/round-rect contours become cubic approximations, since the managed path
    // carries only move/line/quad/cubic/close verbs.
    // </summary>
    // <param name="path">The shim path.</param>
    // <param name="transform">An optional transform applied to every emitted point.</param>
    // <returns>The corresponding drawing path.</returns>
    public DrawingPath ToDrawingPath(SKPath path, Matrix3x2? transform) => ShimPathConverter.ToPath(path, transform);

    // <summary>
    // Converts a shim <see cref="ClipPath"/> to a single drawing path holding the union
    // of its member clips (each transformed by its own transform composed with the clip
    // path's transform). The union is approximated by appending every member's contours
    // under a nonzero-winding fill - exact for the single-member clips SVG produces
    // almost exclusively. Nested intersect-clips are not merged here; the replayer
    // applies them as additional canvas clips.
    // </summary>
    // <param name="clipPath">The shim clip path.</param>
    // <returns>The corresponding drawing path, or <c>null</c>.</returns>
    public DrawingPath ToDrawingPath(ClipPath clipPath) => ShimPathConverter.ToPath(clipPath);

    // <summary>Replays a single canvas command onto a drawing canvas.</summary>
    // <param name="command">The canvas command to replay.</param>
    // <param name="canvas">The target drawing canvas.</param>
    public void Draw(CanvasCommand command, DrawingCanvas canvas)
    {
        switch (command)
        {
            case ClipPathCanvasCommand clipPathCanvasCommand:
                {
                    if (clipPathCanvasCommand.ClipPath != null)
                    {
                        ApplyClipPath(
                            clipPathCanvasCommand.ClipPath,
                            Matrix3x2.Identity,
                            canvas,
                            ToDrawingClipOperation(clipPathCanvasCommand.Operation),
                            clipPathCanvasCommand.Antialias);
                    }
                    break;
                }
            case ClipRectCanvasCommand clipRectCanvasCommand:
                {
                    canvas.ClipRect(
                        ToDrawingRect(clipRectCanvasCommand.Rect),
                        ToDrawingClipOperation(clipRectCanvasCommand.Operation),
                        clipRectCanvasCommand.Antialias);
                    break;
                }
            case SaveCanvasCommand _:
                {
                    canvas.Save();
                    break;
                }
            case RestoreCanvasCommand _:
                {
                    canvas.Restore();
                    break;
                }
            case SetMatrixCanvasCommand setMatrixCanvasCommand:
                {
                    //Mirroring SkiaModel: concatenate the recorded DELTA matrix onto the
                    //current transform (never SetMatrix with the recorded total), so any
                    //base transform applied to the canvas before replay - e.g. output
                    //scaling - survives
                    canvas.Concat(ToMatrix(setMatrixCanvasCommand.DeltaMatrix));
                    break;
                }
            case SaveLayerCanvasCommand saveLayerCanvasCommand:
                {
                    if (saveLayerCanvasCommand.Paint != null)
                    {
                        using DrawingPaint layerPaint = ToDrawingPaint(saveLayerCanvasCommand.Paint);
                        canvas.SaveLayer(layerPaint);
                    }
                    else
                    {
                        canvas.SaveLayer();
                    }
                    break;
                }
            case DrawImageCanvasCommand drawImageCanvasCommand:
                {
                    if (drawImageCanvasCommand.Image != null)
                    {
                        DrawingBitmap bitmap = ToDrawingBitmap(drawImageCanvasCommand.Image);
                        if (bitmap != null)
                        {
                            using DrawingPaint imagePaint = ToDrawingPaint(drawImageCanvasCommand.Paint);
                            canvas.DrawBitmap(
                                bitmap,
                                ToDrawingRect(drawImageCanvasCommand.Source),
                                ToDrawingRect(drawImageCanvasCommand.Dest),
                                ToDrawingSamplingOptions(drawImageCanvasCommand.Paint?.FilterQuality ?? SKFilterQuality.None),
                                imagePaint);
                        }
                    }
                    break;
                }
            case DrawPictureCanvasCommand drawPictureCanvasCommand:
                {
                    if (drawPictureCanvasCommand.Picture != null)
                    {
                        Draw(drawPictureCanvasCommand.Picture, canvas);
                    }
                    break;
                }
            case DrawPathCanvasCommand drawPathCanvasCommand:
                {
                    if (drawPathCanvasCommand.Path != null && drawPathCanvasCommand.Paint != null)
                    {
                        using DrawingPath path = ToDrawingPath(drawPathCanvasCommand.Path);
                        using DrawingPaint paint = ToDrawingPaint(drawPathCanvasCommand.Paint);
                        canvas.DrawPath(path, paint);
                    }
                    break;
                }
            case DrawTextBlobCanvasCommand drawTextBlobCanvasCommand:
                {
                    if (drawTextBlobCanvasCommand.TextBlob?.Points != null && drawTextBlobCanvasCommand.Paint != null)
                    {
                        _textRenderer?.DrawTextBlob(
                            drawTextBlobCanvasCommand.TextBlob,
                            drawTextBlobCanvasCommand.X,
                            drawTextBlobCanvasCommand.Y,
                            drawTextBlobCanvasCommand.Paint,
                            canvas);
                    }
                    break;
                }
            case DrawTextCanvasCommand drawTextCanvasCommand:
                {
                    if (drawTextCanvasCommand.Paint != null)
                    {
                        _textRenderer?.DrawText(
                            drawTextCanvasCommand.Text,
                            drawTextCanvasCommand.X,
                            drawTextCanvasCommand.Y,
                            drawTextCanvasCommand.Paint,
                            canvas);
                    }
                    break;
                }
            case DrawTextOnPathCanvasCommand drawTextOnPathCanvasCommand:
                {
                    if (drawTextOnPathCanvasCommand.Path != null && drawTextOnPathCanvasCommand.Paint != null)
                    {
                        _textRenderer?.DrawTextOnPath(
                            drawTextOnPathCanvasCommand.Text,
                            drawTextOnPathCanvasCommand.Path,
                            drawTextOnPathCanvasCommand.HOffset,
                            drawTextOnPathCanvasCommand.VOffset,
                            drawTextOnPathCanvasCommand.Paint,
                            canvas);
                    }
                    break;
                }
        }
    }

    // <summary>Replays a shim picture's display list onto a drawing canvas.</summary>
    // <param name="picture">The shim picture to replay.</param>
    // <param name="canvas">The target drawing canvas.</param>
    public void Draw(SKPicture picture, DrawingCanvas canvas)
    {
        if (picture?.Commands == null)
        {
            return;
        }

        foreach (CanvasCommand canvasCommand in picture.Commands)
        {
            Draw(canvasCommand, canvas);
        }
    }

    // <summary>
    // Flattens a shim <see cref="ClipPath"/> into the sequence of canvas clips that
    // reproduce it - the union of its own members first, then one clip per nested
    // intersect-clip. The managed path type has no boolean operations, so intersect-clips
    // nested under a clip path become additional canvas clips instead of being merged.
    // This is exact for single-member clip paths (what SVG produces almost exclusively);
    // for multi-member unions it over-restricts slightly, because the nested clip
    // constrains every member rather than only its own. Nested clips are meaningful only
    // for intersect semantics, so they are skipped for
    // <see cref="DrawingClipOperation.Difference"/>.
    // </summary>
    // <param name="clipPath">The shim clip path to flatten.</param>
    // <param name="outerTransform">The transform the clip path's own transform composes onto.</param>
    // <param name="operation">The operation the first (union) clip combines with.</param>
    // <param name="results">The list the flattened clips are appended to, in application order.</param>
    internal void CollectClipPaths(ClipPath clipPath, Matrix3x2 outerTransform, DrawingClipOperation operation,
        List<(DrawingPath Path, DrawingClipOperation Operation)> results)
        => ShimPathConverter.CollectClipPaths(clipPath, outerTransform, operation, results);

    private void ApplyClipPath(ClipPath clipPath, Matrix3x2 outerTransform, DrawingCanvas canvas,
        DrawingClipOperation operation, bool antialias)
    {
        var clips = new List<(DrawingPath Path, DrawingClipOperation Operation)>();
        CollectClipPaths(clipPath, outerTransform, operation, clips);

        foreach ((DrawingPath path, DrawingClipOperation clipOperation) in clips)
        {
            using (path)
            {
                canvas.ClipPath(path, clipOperation, antialias);
            }
        }
    }
}
