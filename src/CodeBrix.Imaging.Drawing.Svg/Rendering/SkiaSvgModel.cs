// Copyright (c) Wiesław Šoltés. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for details.

using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.PixelFormats;

namespace CodeBrix.Imaging.Drawing.Svg.Rendering; //was previously: namespace Svg.Skia;

// <summary>
// Records the compiled SVG display list - the shim <see cref="SKPicture"/> the scene compiler
// produces - as a real SkiaSharp picture. Adapted from CodeBrix.SkiaSvg's SkiaModel (the
// Svg.Skia lineage), with one rule above all: draw what the managed backend of the NoSkia
// package draws, so the two packages agree. Concretely:
// - Paths are built from the shared shim-path arithmetic (<see cref="ShimPathConverter"/>):
//   arcs, ovals and round rectangles become the same cubic curves in both packages, and clip
//   paths flatten into the same sequence of canvas clips.
// - Text is outlined through the shared asset loader (CodeBrix.Imaging fonts registered on the
//   document; no HarfBuzz, no SkiaSharp typeface, no system font) and drawn as filled paths,
//   run by run - or code point by code point at prefix-measured positions, for
//   <see cref="DrawingSvgTextEmission.PositionedGlyphs"/> - exactly as the managed picture's
//   text commands are outlined.
// - Embedded images are decoded by CodeBrix.Imaging, as in the managed backend, so both hold
//   the same pixels.
// - Colour spaces are dropped (everything is sRGB, as in the managed backend), gradient stops
//   are rounded to 8-bit colours the same way, and perspective is dropped from matrices.
// - Filters use SkiaSharp's own primitives for blur, offset, colour filters, merge, blend,
//   arithmetic, flood and feImage, with the managed rules where Skia's differ (one blur radius:
//   the mean of the two sigmas; a flood that keeps only the paint's colour). feTile, feMorphology,
//   feDisplacementMap, feConvolveMatrix, feTurbulence and the lighting primitives are NOT Skia's:
//   both packages compute them with the same managed code (SvgFilterPrimitiveRunner), so a layer
//   whose filter holds one is recorded as a <see cref="SkiaManagedFilterLayer"/> drawable, which
//   evaluates them at device resolution when drawn. A recording holding such a layer is ended as a
//   live drawable (see <see cref="TryGetLive"/>); its picture is a snapshot.
// - Text along a path and glyph-identifier runs are reported and skipped, as in the managed
//   backend.
// Nested pictures are recorded once per instance and cached by identity, so the sub-pictures an
// SVG use element shares stay shared.
// </summary>
internal sealed class SkiaSvgModel
{
    private readonly ImagingSvgAssetLoader _assetLoader;

    //Keyed by reference: SKPicture is a record, so the default comparer would fold two
    //  structurally identical but independently recorded pictures into one
    private readonly Dictionary<SKPicture, SkiaPicture> _converted =
        new Dictionary<SKPicture, SkiaPicture>(System.Collections.Generic.ReferenceEqualityComparer.Instance);

    private readonly HashSet<SKPicture> _converting =
        new HashSet<SKPicture>(System.Collections.Generic.ReferenceEqualityComparer.Instance);

    private readonly Dictionary<SKImage, SkiaImage> _images =
        new Dictionary<SKImage, SkiaImage>(System.Collections.Generic.ReferenceEqualityComparer.Instance);

    //Reports raised while a filter graph is converted, held back until the picture is rendered
    private readonly List<Action> _deferred = new List<Action>();
    private int _filterDepth;

    //Pictures (by identity) that hold a managed filter layer somewhere, and the live drawables of
    //  the cached ones
    private readonly Dictionary<SKPicture, bool> _holdsManaged =
        new Dictionary<SKPicture, bool>(System.Collections.Generic.ReferenceEqualityComparer.Instance);

    private readonly Dictionary<SKPicture, SkiaDrawable> _live =
        new Dictionary<SKPicture, SkiaDrawable>(System.Collections.Generic.ReferenceEqualityComparer.Instance);

    //While a managed filter layer converts the rest of its graph: its evaluated managed nodes
    private IReadOnlyDictionary<SKImageFilter, SkiaImageFilter> _deviceLeaves;

    //A recorded picture -> the live drawable it stands for (the snapshot of a loaded document, or the
    //  placeholder of a re-recording), and a live drawable -> the managed objects it calls into
    private static readonly ConditionalWeakTable<SkiaPicture, SkiaDrawable> LivePictures =
        new ConditionalWeakTable<SkiaPicture, SkiaDrawable>();

    private static readonly ConditionalWeakTable<SkiaDrawable, List<object>> Retained =
        new ConditionalWeakTable<SkiaDrawable, List<object>>();

    // <summary>Creates a model over the document's asset loader (its font registry outlines every run).</summary>
    // <param name="assetLoader">The loader the document was compiled with.</param>
    public SkiaSvgModel(ImagingSvgAssetLoader assetLoader)
    {
        _assetLoader = assetLoader ?? throw new ArgumentNullException(nameof(assetLoader));
    }

    // <summary>How text runs are drawn: as whole runs, or code point by code point.</summary>
    public DrawingSvgTextEmission TextEmission { get; set; } = DrawingSvgTextEmission.Runs;

    // <summary>An optional callback invoked with each degradation the recording runs into.</summary>
    public Action<DrawingSvgWarningKind, string> Warning { get; set; }

    // <summary>An optional callback invoked with the name of each filter primitive passed through unevaluated.</summary>
    public Action<string> UnsupportedPrimitive { get; set; }

    // <summary>An optional callback invoked with each shim shader that cannot be expressed.</summary>
    public Action<SKShader> UnsupportedShader { get; set; }

    // <summary>Whether any text command was met while recording.</summary>
    public bool DrawsText { get; private set; }

    // <summary>
    // Serialises the model's caches between recording and the managed filter layers, which convert
    // the rest of their graph while they are drawn (possibly on a render thread).
    // </summary>
    public object SyncRoot { get; } = new object();

    // <summary>
    // The live drawable a picture recorded by a model stands for, when the picture holds a layer
    // whose filter is evaluated by shared managed code: drawing the drawable evaluates that filter
    // at the canvas's resolution, drawing the picture replays the snapshot.
    // </summary>
    // <param name="picture">A picture returned by <see cref="Convert"/> or <see cref="ConvertTransient"/>.</param>
    // <param name="drawable">The live drawable.</param>
    // <returns>True when the picture has one.</returns>
    public static bool TryGetLive(SkiaPicture picture, out SkiaDrawable drawable)
    {
        drawable = null;
        return picture != null && LivePictures.TryGetValue(picture, out drawable);
    }

    // <summary>
    // Raises the reports held back while filter graphs were converted. The managed backend
    // evaluates a filter when the picture is drawn, so that is when it learns - and reports -
    // that a primitive degrades; SkiaSharp builds the whole filter at recording time, so this
    // model holds those reports back and the facade releases them after a render, keeping the
    // warnings of both packages appearing at the same moment.
    // </summary>
    public void FlushDeferredReports()
    {
        Action[] pending;
        lock (_deferred)
        {
            if (_deferred.Count == 0) { return; }
            pending = _deferred.ToArray();
            _deferred.Clear();
        }
        foreach (Action report in pending) { report(); }
    }

    // <summary>
    // Reports a filter attribute a managed filter layer could not honour. The layer runs when it is
    // drawn - possibly while the loaded picture is snapshotted - so the report is held back and
    // released after a render through the facade, when the managed backend raises it too.
    // </summary>
    // <param name="kind">The warning kind.</param>
    // <param name="message">The message.</param>
    public void ReportFilterWarning(DrawingSvgWarningKind kind, string message)
    {
        Action<DrawingSvgWarningKind, string> callback = Warning;
        if (callback == null) { return; }
        lock (_deferred) { _deferred.Add(() => callback(kind, message)); }
    }

    private void Report(Action report)
    {
        if (report == null) { return; }
        if (_filterDepth > 0)
        {
            lock (_deferred) { _deferred.Add(report); }
            return;
        }
        report();
    }

    // <summary>
    // Records a shim picture, and everything nested inside it, as a SkiaSharp picture (cached
    // by identity).
    // </summary>
    // <param name="picture">The shim picture.</param>
    // <returns>The recorded picture; or <c>null</c> when <paramref name="picture"/> is null.</returns>
    public SkiaPicture Convert(SKPicture picture)
    {
        if (picture == null) { return null; }
        lock (SyncRoot)
        {
            if (_converted.TryGetValue(picture, out SkiaPicture cached)) { return cached; }
            if (HoldsManaged(picture))
            {
                //The snapshot evaluates the managed filters once, at the document's own scale
                SkiaDrawable live = Live(picture, null);
                if (live == null) { return null; }
                SkiaPicture snapshot = live.Snapshot();
                LivePictures.AddOrUpdate(snapshot, live);
                _converted[picture] = snapshot;
                return snapshot;
            }
            if (!_converting.Add(picture)) { return null; }

            try
            {
                SkiaPicture recorded = Record(picture, null);
                _converted[picture] = recorded;
                return recorded;
            }
            finally
            {
                _converting.Remove(picture);
            }
        }
    }

    // The number of pictures the identity cache holds (a converter of animation frames is
    //   replaced when it grows: each frame's recompiled nodes are new pictures)
    public int CachedCount => _converted.Count;

    // <summary>
    // Records a picture WITHOUT remembering it - for pictures recorded afresh on every change (a
    // scene re-recorded with per-part overrides). Nested pictures go through the cache, except
    // those in <paramref name="transient"/>, which are themselves recorded unremembered.
    // </summary>
    // <param name="picture">The picture to record.</param>
    // <param name="transient">Nested pictures that must not be cached either; or <c>null</c>.</param>
    // <returns>The recorded picture; or <c>null</c> when <paramref name="picture"/> is null.</returns>
    public SkiaPicture ConvertTransient(SKPicture picture, ISet<SKPicture> transient)
    {
        if (picture == null) { return null; }
        lock (SyncRoot)
        {
            if (HoldsManaged(picture))
            {
                //A re-recording is only ever drawn through the facade, which draws the live
                //  drawable; the picture is an empty stand-in with the right bounds
                SkiaDrawable live = RecordLive(picture, transient);
                if (live == null) { return null; }
                SkiaPicture placeholder = Placeholder(ToSKRect(picture.CullRect));
                LivePictures.AddOrUpdate(placeholder, live);
                return placeholder;
            }
            if (!_converting.Add(picture)) { return null; }
            try
            {
                return Record(picture, transient);
            }
            finally
            {
                _converting.Remove(picture);
            }
        }
    }

    private static SkiaPicture Placeholder(SkiaRect cull)
    {
        using var recorder = new SkiaPictureRecorder();
        PreserveCullRect(recorder.BeginRecording(cull), cull);
        return recorder.EndRecording();
    }

    //Whether a picture holds, here or in a nested picture, a layer whose filter has a managed primitive
    private bool HoldsManaged(SKPicture picture)
    {
        if (picture == null) { return false; }
        if (_holdsManaged.TryGetValue(picture, out bool known)) { return known; }
        _holdsManaged[picture] = false; //a picture nesting itself does not recurse forever
        bool holds = false;
        if (picture.Commands != null)
        {
            foreach (CanvasCommand command in picture.Commands)
            {
                if ((command is SaveLayerCanvasCommand layer && SvgFilterPrimitiveRunner.ContainsManaged(layer.Paint?.ImageFilter))
                    || (command is DrawPictureCanvasCommand nested && HoldsManaged(nested.Picture)))
                {
                    holds = true;
                    break;
                }
            }
        }
        _holdsManaged[picture] = holds;
        return holds;
    }

    //The live drawable of a picture that is not re-recorded (cached by identity)
    private SkiaDrawable Live(SKPicture picture, ISet<SKPicture> transient)
    {
        if (transient != null && transient.Contains(picture)) { return RecordLive(picture, transient); }
        if (_live.TryGetValue(picture, out SkiaDrawable cached)) { return cached; }
        SkiaDrawable live = RecordLive(picture, transient);
        if (live != null) { _live[picture] = live; }
        return live;
    }

    //Records a picture holding managed filter layers as a LIVE drawable: those layers, and the
    //  nested pictures that hold one, stay drawables that run when the recording is drawn
    private SkiaDrawable RecordLive(SKPicture picture, ISet<SKPicture> transient)
    {
        if (!_converting.Add(picture)) { return null; }
        try
        {
            SkiaRect cull = ToSKRect(picture.CullRect);
            var retained = new List<object>();
            using var recorder = new SkiaPictureRecorder();
            SkiaCanvas canvas = recorder.BeginRecording(cull);
            if (picture.Commands is { Count: > 0 })
            {
                DrawLive(picture.Commands, 0, picture.Commands.Count, canvas, transient, cull, retained);
            }
            else
            {
                PreserveCullRect(canvas, cull);
            }
            SkiaDrawable live = recorder.EndRecordingAsDrawable();
            Retained.AddOrUpdate(live, retained);
            return live;
        }
        finally
        {
            _converting.Remove(picture);
        }
    }

    private void DrawLive(IList<CanvasCommand> commands, int start, int end, SkiaCanvas canvas, ISet<SKPicture> transient,
        SkiaRect cull, List<object> retained)
    {
        for (int i = start; i < end; i++)
        {
            CanvasCommand command = commands[i];
            if (command is SaveLayerCanvasCommand layer && layer.Paint?.ImageFilter is { } graph
                && SvgFilterPrimitiveRunner.ContainsManaged(graph))
            {
                //The layer's content up to its own restore, recorded live too, under the drawable
                //  that evaluates the filter when it is drawn
                int close = MatchingRestore(commands, i, end);
                //The compiler clips to the filter region right before it opens a filter layer
                SkiaRect bounds = i > start && commands[i - 1] is ClipRectCanvasCommand regionClip
                    ? ToSKRect(regionClip.Rect)
                    : cull;
                using var recorder = new SkiaPictureRecorder();
                SkiaCanvas inner = recorder.BeginRecording(cull);
                DrawLive(commands, i + 1, close, inner, transient, cull, retained);
                SkiaDrawable content = recorder.EndRecordingAsDrawable();
                byte alpha = layer.Paint.Color is { } color ? color.Alpha : (byte)255;
                var drawable = new SkiaManagedFilterLayer(this, graph, content, bounds, alpha, ToSKBlendMode(layer.Paint.BlendMode));
                retained.Add(content);
                retained.Add(drawable);
                canvas.DrawDrawable(drawable, 0f, 0f);
                i = close;
                continue;
            }
            if (command is DrawPictureCanvasCommand nested && HoldsManaged(nested.Picture))
            {
                SkiaDrawable live = Live(nested.Picture, transient);
                if (live != null)
                {
                    retained.Add(live);
                    canvas.DrawDrawable(live, 0f, 0f);
                }
                continue;
            }
            Draw(command, canvas, transient);
        }
    }

    //The index of the restore that closes the save at `open` (or `end` when it is never closed)
    private static int MatchingRestore(IList<CanvasCommand> commands, int open, int end)
    {
        int depth = 0;
        for (int i = open; i < end; i++)
        {
            switch (commands[i])
            {
                case SaveCanvasCommand _:
                case SaveLayerCanvasCommand _:
                    depth++;
                    break;
                case RestoreCanvasCommand _:
                    depth--;
                    if (depth == 0) { return i; }
                    break;
            }
        }
        return end;
    }

    // <summary>
    // Converts a filter graph for a managed filter layer being drawn: the managed primitives are
    // replaced by the leaves the layer evaluated; everything else converts as usual. Call under
    // <see cref="SyncRoot"/>.
    // </summary>
    // <param name="graph">The shim graph (or a part of it).</param>
    // <param name="leaves">The evaluated managed nodes, by identity.</param>
    // <returns>The SkiaSharp filter; null for the layer's own content.</returns>
    public SkiaImageFilter ToDeviceImageFilter(SKImageFilter graph, IReadOnlyDictionary<SKImageFilter, SkiaImageFilter> leaves)
    {
        IReadOnlyDictionary<SKImageFilter, SkiaImageFilter> previous = _deviceLeaves;
        _deviceLeaves = leaves;
        try
        {
            return ToSKFilterGraph(graph);
        }
        finally
        {
            _deviceLeaves = previous;
        }
    }

    private SkiaPicture Record(SKPicture picture, ISet<SKPicture> transient)
    {
        SkiaRect cull = ToSKRect(picture.CullRect);
        using var recorder = new SkiaPictureRecorder();
        SkiaCanvas canvas = recorder.BeginRecording(cull);
        if (picture.Commands is { Count: > 0 })
        {
            foreach (CanvasCommand command in picture.Commands)
            {
                Draw(command, canvas, transient);
            }
        }
        else
        {
            //An empty recording would lose its cull rectangle - and with it the document's bounds
            PreserveCullRect(canvas, cull);
        }
        return recorder.EndRecording();
    }

    private static void PreserveCullRect(SkiaCanvas canvas, SkiaRect rect)
    {
        using var paint = new SkiaPaint
        {
            Color = new SkiaColor(0, 0, 0, 0),
            IsAntialias = false,
            Style = SkiaPaintStyle.Fill,
        };
        canvas.DrawRect(rect, paint);
    }

    private void Draw(CanvasCommand command, SkiaCanvas canvas, ISet<SKPicture> transient)
    {
        switch (command)
        {
            case ClipPathCanvasCommand clipPathCanvasCommand:
            {
                if (clipPathCanvasCommand.ClipPath == null) { break; }
                var clips = new List<(SkiaPath Path, SkiaClipOperation Operation)>();
                ShimPathConverter.CollectClipPaths(
                    clipPathCanvasCommand.ClipPath,
                    Matrix3x2.Identity,
                    ShimPathConverter.ToClipOperation(clipPathCanvasCommand.Operation),
                    clips);
                foreach ((SkiaPath path, SkiaClipOperation operation) in clips)
                {
                    using (path)
                    {
                        canvas.ClipPath(path, operation, clipPathCanvasCommand.Antialias);
                    }
                }
                break;
            }
            case ClipRectCanvasCommand clipRectCanvasCommand:
                canvas.ClipRect(
                    ToSKRect(clipRectCanvasCommand.Rect),
                    ShimPathConverter.ToClipOperation(clipRectCanvasCommand.Operation),
                    clipRectCanvasCommand.Antialias);
                break;
            case SaveCanvasCommand _:
                canvas.Save();
                break;
            case RestoreCanvasCommand _:
                canvas.Restore();
                break;
            case SetMatrixCanvasCommand setMatrixCanvasCommand:
            {
                //The recorded DELTA, never the recorded total, so a transform already on the
                //  canvas - output scaling, placement - survives the replay
                SkiaMatrix delta = ToSKMatrix(setMatrixCanvasCommand.DeltaMatrix);
                canvas.Concat(in delta);
                break;
            }
            case SaveLayerCanvasCommand saveLayerCanvasCommand:
            {
                if (saveLayerCanvasCommand.Paint != null)
                {
                    using SkiaPaint layerPaint = ToSKPaint(saveLayerCanvasCommand.Paint);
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
                SkiaImage image = ToSKImage(drawImageCanvasCommand.Image);
                if (image == null) { break; }
                using SkiaPaint imagePaint = ToSKPaint(drawImageCanvasCommand.Paint);
                canvas.DrawImage(
                    image,
                    ToSKRect(drawImageCanvasCommand.Source),
                    ToSKRect(drawImageCanvasCommand.Dest),
                    ToSKSamplingOptions(drawImageCanvasCommand.Paint?.FilterQuality ?? SKFilterQuality.None),
                    imagePaint);
                break;
            }
            case DrawPictureCanvasCommand drawPictureCanvasCommand:
            {
                SKPicture nestedShim = drawPictureCanvasCommand.Picture;
                SkiaPicture nested = transient != null && nestedShim != null && transient.Contains(nestedShim)
                    ? ConvertTransient(nestedShim, transient)
                    : Convert(nestedShim);
                if (nested != null) { canvas.DrawPicture(nested); }
                break;
            }
            case DrawPathCanvasCommand drawPathCanvasCommand:
            {
                if (drawPathCanvasCommand.Path == null || drawPathCanvasCommand.Paint == null) { break; }
                using SkiaPath path = ShimPathConverter.ToPath(drawPathCanvasCommand.Path, null);
                using SkiaPaint paint = ToSKPaint(drawPathCanvasCommand.Paint);
                canvas.DrawPath(path, paint);
                break;
            }
            case DrawTextCanvasCommand drawTextCanvasCommand:
                DrawsText = true;
                DrawText(drawTextCanvasCommand, canvas);
                break;
            case DrawTextBlobCanvasCommand drawTextBlobCanvasCommand:
                DrawTextBlob(drawTextBlobCanvasCommand, canvas);
                break;
            case DrawTextOnPathCanvasCommand _:
                DrawsText = true;
                Warning?.Invoke(DrawingSvgWarningKind.TextOnPathUnsupported,
                    "A textPath run was recorded but not drawn: text along a path is not implemented.");
                break;
        }
    }

    //A run, as the managed backend's text command outlines it: the whole run at its origin
    //  with the paint's own alignment, or - for positioned emission - each code point
    //  left-aligned at the advance of everything before it in the run
    private void DrawText(DrawTextCanvasCommand command, SkiaCanvas canvas)
    {
        if (command.Paint == null) { return; }
        string text = command.Text;
        if (String.IsNullOrEmpty(text)) { return; }

        SKPaint layout = ToLayoutPaint(command.Paint, null);
        using SkiaPaint paint = ToSKPaint(command.Paint);

        if (TextEmission != DrawingSvgTextEmission.PositionedGlyphs)
        {
            FillOutline(_assetLoader.GetTextPath(text, layout, command.X, command.Y), paint, canvas);
            return;
        }

        SKRect bounds = SKRect.Empty;
        float advance = _assetLoader.MeasureText(text, layout, ref bounds);
        float originX = layout.TextAlign switch
        {
            SKTextAlign.Center => command.X - (advance / 2f),
            SKTextAlign.Right => command.X - advance,
            _ => command.X,
        };

        SKPaint left = ToLayoutPaint(command.Paint, SKTextAlign.Left);
        for (int i = 0; i < text.Length;)
        {
            SKRect prefixBounds = SKRect.Empty;
            float x = _assetLoader.MeasureText(text.Substring(0, i), left, ref prefixBounds);
            int length = Char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? 2 : 1;
            FillOutline(_assetLoader.GetTextPath(text.Substring(i, length), left, x + originX, command.Y), paint, canvas);
            i += length;
        }
    }

    //Positioned code points: the compiler has already resolved the run's anchoring into the
    //  positions, so every code point draws left-aligned at its own position
    private void DrawTextBlob(DrawTextBlobCanvasCommand command, SkiaCanvas canvas)
    {
        SKTextBlob blob = command.TextBlob;
        if (blob?.Text == null || blob.Points == null)
        {
            Warning?.Invoke(DrawingSvgWarningKind.GlyphIdTextRunUnsupported,
                "A text run arrived as glyph identifiers with no characters, so it was skipped.");
            return;
        }

        DrawsText = true;
        if (command.Paint == null) { return; }

        SKPaint left = ToLayoutPaint(command.Paint, SKTextAlign.Left);
        using SkiaPaint paint = ToSKPaint(command.Paint);
        string text = blob.Text;
        var pointIndex = 0;
        for (int i = 0; i < text.Length && pointIndex < blob.Points.Length; pointIndex++)
        {
            int length = Char.IsHighSurrogate(text[i]) && i + 1 < text.Length ? 2 : 1;
            string element = text.Substring(i, length);
            i += length;

            SKPoint position = blob.Points[pointIndex];
            FillOutline(_assetLoader.GetTextPath(element, left, position.X + command.X, position.Y + command.Y),
                paint, canvas);
        }
    }

    private static void FillOutline(SKPath shimOutline, SkiaPaint paint, SkiaCanvas canvas)
    {
        if (shimOutline == null || paint == null) { return; }
        using SkiaPath outline = ShimPathConverter.ToPath(shimOutline, null);
        if (outline == null || outline.IsEmpty) { return; }
        canvas.DrawPath(outline, paint);
    }

    // <summary>
    // The paint the asset loader lays a run out with - rebuilt from the run's typeface selection,
    // size and alignment exactly as the managed backend rebuilds it from a text command's style:
    // a resolved family keeps its weight, width and slant; a typeface with no family name is one
    // the compiler could not resolve, and is rebuilt with no typeface at all, so the loader falls
    // back to the first registered font the same way.
    // </summary>
    // <param name="paint">The shim paint the run was recorded with.</param>
    // <param name="alignOverride">The alignment to lay out with instead of the paint's own; or <c>null</c>.</param>
    // <returns>The layout paint.</returns>
    private static SKPaint ToLayoutPaint(SKPaint paint, SKTextAlign? alignOverride)
    {
        SKTypeface typeface = paint?.Typeface;
        var layout = new SKPaint
        {
            TextSize = paint?.TextSize ?? 0f,
            TextAlign = alignOverride ?? (paint?.TextAlign ?? SKTextAlign.Left) switch
            {
                SKTextAlign.Center => SKTextAlign.Center,
                SKTextAlign.Right => SKTextAlign.Right,
                _ => SKTextAlign.Left,
            },
        };
        if (typeface?.FamilyName != null)
        {
            layout.Typeface = SKTypeface.FromFamilyName(
                typeface.FamilyName,
                typeface.FontWeight,
                typeface.FontWidth,
                typeface.FontSlant);
        }
        return layout;
    }

    private SkiaImage ToSKImage(SKImage image)
    {
        if (image?.Data == null) { return null; }
        if (_images.TryGetValue(image, out SkiaImage cached)) { return cached; }
        SkiaImage decoded = Decode(image.Data);
        if (decoded != null) { _images[image] = decoded; }
        return decoded;
    }

    //Embedded images are decoded by CodeBrix.Imaging, as the managed backend decodes them, and
    //  handed to SkiaSharp as unpremultiplied RGBA - the same pixels in both packages
    private static SkiaImage Decode(byte[] encoded)
    {
        if (encoded == null || encoded.Length == 0) { return null; }
        try
        {
            using Image<Rgba32> image = Image.Load<Rgba32>(encoded);
            var rgba = new byte[image.Width * image.Height * 4];
            image.CopyPixelDataTo(rgba);
            var info = new SkiaImageInfo(image.Width, image.Height,
                SkiaColorType.Rgba8888, SkiaAlphaType.Unpremul);
            using var bitmap = new SkiaBitmap(info);
            Marshal.Copy(rgba, 0, bitmap.GetPixels(), rgba.Length);
            return SkiaImage.FromPixelCopy(bitmap.PeekPixels());
        }
        catch (Exception)
        {
            //Undecodable bytes draw nothing, as in the managed backend
            return null;
        }
    }

    private static SkiaRect ToSKRect(SKRect rect) => new SkiaRect(rect.Left, rect.Top, rect.Right, rect.Bottom);

    private static SkiaPoint ToSKPoint(SKPoint point) => new SkiaPoint(point.X, point.Y);

    private static SkiaColor ToSKColor(SKColor color) => new SkiaColor(color.Red, color.Green, color.Blue, color.Alpha);

    //Rounded to 8-bit exactly as the managed backend rounds a floating-point stop colour
    private static SkiaColor ToSKColor(SKColorF color)
    {
        return new SkiaColor(
            (byte)Math.Clamp((int)((color.Red * 255f) + 0.5f), 0, 255),
            (byte)Math.Clamp((int)((color.Green * 255f) + 0.5f), 0, 255),
            (byte)Math.Clamp((int)((color.Blue * 255f) + 0.5f), 0, 255),
            (byte)Math.Clamp((int)((color.Alpha * 255f) + 0.5f), 0, 255));
    }

    private static SkiaColor[] ToSKColors(SKColorF[] colors)
    {
        var result = new SkiaColor[colors.Length];
        for (int i = 0; i < colors.Length; i++) { result[i] = ToSKColor(colors[i]); }
        return result;
    }

    //Affine only - the shim's perspective values are dropped, as in the managed backend
    private static SkiaMatrix ToSKMatrix(SKMatrix matrix)
    {
        Matrix3x2 m = ShimPathConverter.ToMatrix(matrix);
        return new SkiaMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0f, 0f, 1f);
    }

    private static SkiaPaintStyle ToSKPaintStyle(SKPaintStyle paintStyle)
    {
        return paintStyle switch
        {
            SKPaintStyle.Fill => SkiaPaintStyle.Fill,
            SKPaintStyle.Stroke => SkiaPaintStyle.Stroke,
            SKPaintStyle.StrokeAndFill => SkiaPaintStyle.StrokeAndFill,
            _ => SkiaPaintStyle.Fill
        };
    }

    private static SkiaStrokeCap ToSKStrokeCap(SKStrokeCap strokeCap)
    {
        return strokeCap switch
        {
            SKStrokeCap.Butt => SkiaStrokeCap.Butt,
            SKStrokeCap.Round => SkiaStrokeCap.Round,
            SKStrokeCap.Square => SkiaStrokeCap.Square,
            _ => SkiaStrokeCap.Butt
        };
    }

    private static SkiaStrokeJoin ToSKStrokeJoin(SKStrokeJoin strokeJoin)
    {
        return strokeJoin switch
        {
            SKStrokeJoin.Miter => SkiaStrokeJoin.Miter,
            SKStrokeJoin.Round => SkiaStrokeJoin.Round,
            SKStrokeJoin.Bevel => SkiaStrokeJoin.Bevel,
            _ => SkiaStrokeJoin.Miter
        };
    }

    private static SkiaShaderTileMode ToSKShaderTileMode(SKShaderTileMode shaderTileMode)
    {
        return shaderTileMode switch
        {
            SKShaderTileMode.Clamp => SkiaShaderTileMode.Clamp,
            SKShaderTileMode.Repeat => SkiaShaderTileMode.Repeat,
            SKShaderTileMode.Mirror => SkiaShaderTileMode.Mirror,
            SKShaderTileMode.Decal => SkiaShaderTileMode.Decal,
            _ => SkiaShaderTileMode.Clamp
        };
    }

    private static SkiaBlendMode ToSKBlendMode(SKBlendMode blendMode)
    {
        return blendMode switch
        {
            SKBlendMode.Clear => SkiaBlendMode.Clear,
            SKBlendMode.Src => SkiaBlendMode.Src,
            SKBlendMode.Dst => SkiaBlendMode.Dst,
            SKBlendMode.SrcOver => SkiaBlendMode.SrcOver,
            SKBlendMode.DstOver => SkiaBlendMode.DstOver,
            SKBlendMode.SrcIn => SkiaBlendMode.SrcIn,
            SKBlendMode.DstIn => SkiaBlendMode.DstIn,
            SKBlendMode.SrcOut => SkiaBlendMode.SrcOut,
            SKBlendMode.DstOut => SkiaBlendMode.DstOut,
            SKBlendMode.SrcATop => SkiaBlendMode.SrcATop,
            SKBlendMode.DstATop => SkiaBlendMode.DstATop,
            SKBlendMode.Xor => SkiaBlendMode.Xor,
            SKBlendMode.Plus => SkiaBlendMode.Plus,
            SKBlendMode.Modulate => SkiaBlendMode.Modulate,
            SKBlendMode.Screen => SkiaBlendMode.Screen,
            SKBlendMode.Overlay => SkiaBlendMode.Overlay,
            SKBlendMode.Darken => SkiaBlendMode.Darken,
            SKBlendMode.Lighten => SkiaBlendMode.Lighten,
            SKBlendMode.ColorDodge => SkiaBlendMode.ColorDodge,
            SKBlendMode.ColorBurn => SkiaBlendMode.ColorBurn,
            SKBlendMode.HardLight => SkiaBlendMode.HardLight,
            SKBlendMode.SoftLight => SkiaBlendMode.SoftLight,
            SKBlendMode.Difference => SkiaBlendMode.Difference,
            SKBlendMode.Exclusion => SkiaBlendMode.Exclusion,
            SKBlendMode.Multiply => SkiaBlendMode.Multiply,
            SKBlendMode.Hue => SkiaBlendMode.Hue,
            SKBlendMode.Saturation => SkiaBlendMode.Saturation,
            SKBlendMode.Color => SkiaBlendMode.Color,
            SKBlendMode.Luminosity => SkiaBlendMode.Luminosity,
            _ => SkiaBlendMode.Clear
        };
    }

    private static SkiaSamplingOptions ToSKSamplingOptions(SKFilterQuality filterQuality)
    {
        return filterQuality switch
        {
            SKFilterQuality.None => new SkiaSamplingOptions(SkiaFilterMode.Nearest),
            SKFilterQuality.Low => new SkiaSamplingOptions(SkiaFilterMode.Linear),
            SKFilterQuality.Medium => new SkiaSamplingOptions(SkiaFilterMode.Linear, SkiaMipmapMode.Linear),
            SKFilterQuality.High => new SkiaSamplingOptions(SkiaCubicResampler.Mitchell),
            _ => new SkiaSamplingOptions(SkiaFilterMode.Nearest)
        };
    }

    private SkiaPaint ToSKPaint(SKPaint paint)
    {
        if (paint == null) { return null; }

        //Typeface/text properties, dithering, LCD rendering and filter quality are not paint
        //  properties here, as in the managed backend (filter quality is honoured when images
        //  are drawn)
        SkiaShader shader = ToSKShader(paint.Shader);
        //A pattern that gives no shader paints nothing (its plain colour would be black)
        bool isEmptyPattern = shader == null && paint.Shader is PictureShader;
        return new SkiaPaint
        {
            Style = ToSKPaintStyle(paint.Style),
            IsAntialias = paint.IsAntialias,
            StrokeWidth = paint.StrokeWidth,
            StrokeCap = ToSKStrokeCap(paint.StrokeCap),
            StrokeJoin = ToSKStrokeJoin(paint.StrokeJoin),
            StrokeMiter = paint.StrokeMiter,
            Color = paint.Color is { } color && !isEmptyPattern ? ToSKColor(color) : SkiaColor.Empty,
            Shader = shader,
            ColorFilter = ToSKColorFilter(paint.ColorFilter),
            ImageFilter = ToSKFilterGraph(paint.ImageFilter),
            PathEffect = ToSKPathEffect(paint.PathEffect),
            BlendMode = ToSKBlendMode(paint.BlendMode),
        };
    }

    private void ReportUnsupportedShader(SKShader shader)
    {
        if (shader == null) { return; }
        Action<SKShader> callback = UnsupportedShader;
        if (callback != null) { Report(() => callback(shader)); }
    }

    private SkiaShader ToSKShader(SKShader shader)
    {
        switch (shader)
        {
            case ColorShader colorShader:
                //Colour space dropped: everything is sRGB, as in the managed backend
                return SkiaShader.CreateColor(ToSKColor(colorShader.Color));
            case LinearGradientShader linear:
            {
                if (linear.Colors == null || linear.Colors.Length == 0 || linear.ColorPos == null) { return null; }
                return linear.LocalMatrix is { } local
                    ? SkiaShader.CreateLinearGradient(ToSKPoint(linear.Start), ToSKPoint(linear.End),
                        ToSKColors(linear.Colors), linear.ColorPos, ToSKShaderTileMode(linear.Mode), ToSKMatrix(local))
                    : SkiaShader.CreateLinearGradient(ToSKPoint(linear.Start), ToSKPoint(linear.End),
                        ToSKColors(linear.Colors), linear.ColorPos, ToSKShaderTileMode(linear.Mode));
            }
            case RadialGradientShader radial:
            {
                if (radial.Colors == null || radial.Colors.Length == 0 || radial.ColorPos == null) { return null; }
                return radial.LocalMatrix is { } local
                    ? SkiaShader.CreateRadialGradient(ToSKPoint(radial.Center), radial.Radius,
                        ToSKColors(radial.Colors), radial.ColorPos, ToSKShaderTileMode(radial.Mode), ToSKMatrix(local))
                    : SkiaShader.CreateRadialGradient(ToSKPoint(radial.Center), radial.Radius,
                        ToSKColors(radial.Colors), radial.ColorPos, ToSKShaderTileMode(radial.Mode));
            }
            case TwoPointConicalGradientShader conical:
            {
                if (conical.Colors == null || conical.Colors.Length == 0 || conical.ColorPos == null) { return null; }
                return conical.LocalMatrix is { } local
                    ? SkiaShader.CreateTwoPointConicalGradient(ToSKPoint(conical.Start), conical.StartRadius,
                        ToSKPoint(conical.End), conical.EndRadius, ToSKColors(conical.Colors), conical.ColorPos,
                        ToSKShaderTileMode(conical.Mode), ToSKMatrix(local))
                    : SkiaShader.CreateTwoPointConicalGradient(ToSKPoint(conical.Start), conical.StartRadius,
                        ToSKPoint(conical.End), conical.EndRadius, ToSKColors(conical.Colors), conical.ColorPos,
                        ToSKShaderTileMode(conical.Mode));
            }
            case PictureShader pictureShader:
            {
                //A pattern: its tile is itself a compiled picture, recorded through the same cache
                SkiaPicture tile = pictureShader.Src != null ? Convert(pictureShader.Src) : null;
                if (tile == null) { return null; }
                SkiaRect tileRect = ToSKRect(pictureShader.Tile);
                if (tileRect.Width <= 0 || tileRect.Height <= 0) { return null; }
                //Null when no shader can be made of it, for example of a tile of infinite size
                return tile.ToShader(
                    ToSKShaderTileMode(pictureShader.TmX), ToSKShaderTileMode(pictureShader.TmY),
                    ToSKMatrix(pictureShader.LocalMatrix), tileRect);
            }
            case PerlinNoiseFractalNoiseShader _:
            case PerlinNoiseTurbulenceShader _:
                //Perlin noise (feTurbulence) is not generated in either package - dropped
                ReportUnsupportedShader(shader);
                return null;
            default:
                return null;
        }
    }

    private static SkiaColorFilter ToSKColorFilter(SKColorFilter colorFilter)
    {
        switch (colorFilter)
        {
            case BlendModeColorFilter blendModeColorFilter:
                return SkiaColorFilter.CreateBlendMode(
                    ToSKColor(blendModeColorFilter.Color), ToSKBlendMode(blendModeColorFilter.Mode));
            case ColorMatrixColorFilter colorMatrixColorFilter:
                if (colorMatrixColorFilter.Matrix == null || colorMatrixColorFilter.Matrix.Length != 20) { return null; }
                return SkiaColorFilter.CreateColorMatrix(colorMatrixColorFilter.Matrix);
            case LumaColorColorFilter _:
                return SkiaColorFilter.CreateLumaColor();
            case TableColorFilter tableColorFilter:
                if (tableColorFilter.TableA == null || tableColorFilter.TableR == null
                    || tableColorFilter.TableG == null || tableColorFilter.TableB == null)
                {
                    return null;
                }
                return SkiaColorFilter.CreateTable(
                    tableColorFilter.TableA, tableColorFilter.TableR, tableColorFilter.TableG, tableColorFilter.TableB);
            default:
                return null;
        }
    }

    private static SkiaPathEffect ToSKPathEffect(SKPathEffect pathEffect)
    {
        if (pathEffect is not DashPathEffect dashPathEffect) { return null; }

        //Unusable interval sets drop the effect, as in the managed backend
        float[] intervals = dashPathEffect.Intervals;
        if (intervals == null || intervals.Length < 2 || intervals.Length % 2 != 0) { return null; }
        float sum = 0;
        foreach (float interval in intervals)
        {
            if (interval < 0) { return null; }
            sum += interval;
        }
        if (sum <= 0) { return null; }
        return SkiaPathEffect.CreateDash(intervals, dashPathEffect.Phase);
    }

    //A whole filter graph, with its reports held back until a render (see FlushDeferredReports)
    private SkiaImageFilter ToSKFilterGraph(SKImageFilter filter)
    {
        if (filter == null) { return null; }
        _filterDepth++;
        try
        {
            return ToSKImageFilter(filter);
        }
        finally
        {
            _filterDepth--;
        }
    }

    // <summary>
    // Converts a filter graph. A <c>null</c> input - here and in the shim - is the layer's own
    // content (SourceGraphic); a <c>null</c> result applies no filter at all.
    // </summary>
    private SkiaImageFilter ToSKImageFilter(SKImageFilter filter)
    {
        //A managed primitive a managed filter layer has evaluated: its leaf (owned by the layer;
        //  disposing a SkiaSharp object twice is harmless)
        if (filter != null && _deviceLeaves != null && _deviceLeaves.TryGetValue(filter, out SkiaImageFilter leaf))
        {
            return leaf;
        }

        switch (filter)
        {
            case null:
                return null;

            case BlurImageFilter blur:
            {
                //One radius for both axes - the mean of the two sigmas - as the managed evaluator blurs
                float sigma = (MathF.Abs(blur.SigmaX) + MathF.Abs(blur.SigmaY)) / 2f;
                SkiaImageFilter input = ToSKImageFilter(blur.Input);
                return blur.Clip is { } clip
                    ? SkiaImageFilter.CreateBlur(sigma, sigma, input, ToSKRect(clip))
                    : SkiaImageFilter.CreateBlur(sigma, sigma, input);
            }

            case OffsetImageFilter offset:
            {
                SkiaImageFilter input = ToSKImageFilter(offset.Input);
                return offset.Clip is { } clip
                    ? SkiaImageFilter.CreateOffset(offset.Dx, offset.Dy, input, ToSKRect(clip))
                    : SkiaImageFilter.CreateOffset(offset.Dx, offset.Dy, input);
            }

            case ColorFilterImageFilter colorFilter:
            {
                SkiaImageFilter input = ToSKImageFilter(colorFilter.Input);
                SkiaColorFilter converted = ToSKColorFilter(colorFilter.ColorFilter);
                if (converted == null) { return Cropped(input, colorFilter.Clip); }
                return colorFilter.Clip is { } clip
                    ? SkiaImageFilter.CreateColorFilter(converted, input, ToSKRect(clip))
                    : SkiaImageFilter.CreateColorFilter(converted, input);
            }

            case MergeImageFilter merge:
            {
                if (merge.Filters == null || merge.Filters.Length == 0)
                {
                    return Cropped(Flood(SkiaColor.Empty), merge.Clip);
                }
                var members = new SkiaImageFilter[merge.Filters.Length];
                for (int i = 0; i < members.Length; i++) { members[i] = ToSKImageFilter(merge.Filters[i]); }
                return merge.Clip is { } clip
                    ? SkiaImageFilter.CreateMerge(members, ToSKRect(clip))
                    : SkiaImageFilter.CreateMerge(members);
            }

            case BlendModeImageFilter blend:
            {
                SkiaImageFilter background = ToSKImageFilter(blend.Background);
                SkiaImageFilter foreground = ToSKImageFilter(blend.Foreground);
                return blend.Clip is { } clip
                    ? SkiaImageFilter.CreateBlendMode(ToSKBlendMode(blend.Mode), background, foreground, ToSKRect(clip))
                    : SkiaImageFilter.CreateBlendMode(ToSKBlendMode(blend.Mode), background, foreground);
            }

            case ArithmeticImageFilter arithmetic:
            {
                //feComposite operator="arithmetic" on premultiplied values, foreground i and background j
                SkiaImageFilter background = ToSKImageFilter(arithmetic.Background);
                SkiaImageFilter foreground = ToSKImageFilter(arithmetic.Foreground);
                return arithmetic.Clip is { } clip
                    ? SkiaImageFilter.CreateArithmetic(arithmetic.K1, arithmetic.K2, arithmetic.K3, arithmetic.K4,
                        true, background, foreground, ToSKRect(clip))
                    : SkiaImageFilter.CreateArithmetic(arithmetic.K1, arithmetic.K2, arithmetic.K3, arithmetic.K4,
                        true, background, foreground);
            }

            //Managed primitives met outside a managed filter layer (never in a recording this model
            //  makes - such layers are drawables): reported, and they contribute their input / nothing
            case PaintImageFilter noise when SvgFilterPrimitiveRunner.IsManaged(noise):
                ReportPrimitive("feTurbulence");
                return Cropped(Flood(SkiaColor.Empty), noise.Clip);

            case PaintImageFilter paintFilter:
            {
                //A solid colour across the filter region. A paint carrying a shader - which is how
                //  feTurbulence compiles - keeps only its colour; converting the shader is what
                //  reports the degradation
                if (paintFilter.Paint?.Shader is { } paintShader)
                {
                    using SkiaShader unused = ToSKShader(paintShader);
                }
                SkiaColor color = paintFilter.Paint?.Color is { } shimColor
                    ? ToSKColor(shimColor)
                    : SkiaColor.Empty;
                return Cropped(Flood(color), paintFilter.Clip);
            }

            case ShaderImageFilter shaderFilter:
            {
                //Only solid-colour shaders (feFlood) evaluate; anything else yields transparency
                if (shaderFilter.Shader is ColorShader colorShader)
                {
                    return Cropped(Flood(ToSKColor(colorShader.Color)), shaderFilter.Clip);
                }
                ReportUnsupportedShader(shaderFilter.Shader);
                return Flood(SkiaColor.Empty);
            }

            case PictureImageFilter picture:
            {
                //feImage referencing vector content
                SkiaPicture content = picture.Picture != null ? Convert(picture.Picture) : null;
                if (content == null) { return Cropped(Flood(SkiaColor.Empty), picture.Clip); }
                return picture.Clip is { } clip
                    ? SkiaImageFilter.CreatePicture(content, ToSKRect(clip))
                    : SkiaImageFilter.CreatePicture(content);
            }

            case ImageImageFilter image:
            {
                //feImage referencing raster content, drawn into its destination rectangle
                SkiaImage decoded = ToSKImage(image.Image);
                if (decoded == null) { return Flood(SkiaColor.Empty); }
                return SkiaImageFilter.CreateImage(decoded, ToSKRect(image.Src), ToSKRect(image.Dst),
                    ToSKSamplingOptions(image.FilterQuality));
            }

            case TileImageFilter tile:
                return PassThrough("feTile", tile.Input);
            case DilateImageFilter dilate:
                return PassThrough("feMorphology (dilate)", dilate.Input);
            case ErodeImageFilter erode:
                return PassThrough("feMorphology (erode)", erode.Input);
            case DisplacementMapEffectImageFilter displacement:
                return PassThrough("feDisplacementMap", displacement.Input);
            case MatrixConvolutionImageFilter convolution:
                return PassThrough("feConvolveMatrix", convolution.Input);
            case DistantLitDiffuseImageFilter lit1:
                return PassThrough("feDiffuseLighting (distant)", lit1.Input);
            case DistantLitSpecularImageFilter lit2:
                return PassThrough("feSpecularLighting (distant)", lit2.Input);
            case PointLitDiffuseImageFilter lit3:
                return PassThrough("feDiffuseLighting (point)", lit3.Input);
            case PointLitSpecularImageFilter lit4:
                return PassThrough("feSpecularLighting (point)", lit4.Input);
            case SpotLitDiffuseImageFilter lit5:
                return PassThrough("feDiffuseLighting (spot)", lit5.Input);
            case SpotLitSpecularImageFilter lit6:
                return PassThrough("feSpecularLighting (spot)", lit6.Input);

            default:
                ReportPrimitive(filter.GetType().Name);
                return null;
        }
    }

    private SkiaImageFilter PassThrough(string primitiveName, SKImageFilter input)
    {
        ReportPrimitive(primitiveName);
        return ToSKImageFilter(input);
    }

    private void ReportPrimitive(string primitiveName)
    {
        Action<string> callback = UnsupportedPrimitive;
        if (callback != null) { Report(() => callback(primitiveName)); }
    }

    private static SkiaImageFilter Flood(SkiaColor color)
    {
        using SkiaShader shader = SkiaShader.CreateColor(color);
        return SkiaImageFilter.CreateShader(shader);
    }

    //A filter (or the layer's own content, for null) limited to a crop rectangle when one is given
    private static SkiaImageFilter Cropped(SkiaImageFilter filter, SKRect? clip)
    {
        if (!clip.HasValue) { return filter; }
        return SkiaImageFilter.CreateOffset(0f, 0f, filter, ToSKRect(clip.Value));
    }
}
