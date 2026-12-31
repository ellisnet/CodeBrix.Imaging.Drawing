using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
using CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
namespace CodeBrix.Imaging.Drawing.Svg;
#endif

#if NOSKIA
/// <summary>
/// The facade of the fully managed SVG renderer - load an SVG (from a stream, file, or
/// markup string) and get back three things: a <see cref="Picture"/> to draw or walk, a
/// <see cref="Scene"/> that says what each part of it means, and the
/// <see cref="Warnings"/> raised by anything the document asked for that could not be done
/// exactly. Rasterize it with <see cref="RasterizeToBitmap"/> or
/// <see cref="RasterizeToPng"/>, or replay it onto any <see cref="DrawingCanvas"/> with
/// <see cref="Render"/>.
/// <para>
/// Fonts used by SVG text must be registered through <see cref="Fonts"/> BEFORE loading -
/// text is measured and outlined at load time. System fonts are never consulted, so the
/// same document plus the same font files produce the same output on every machine.
/// </para>
/// <para>
/// The document's coordinate space is CSS pixels at 96 DPI, the space
/// <see cref="Bounds"/> and every node's <see cref="DrawingSvgNode.DocumentBounds"/> are
/// expressed in. <see cref="DeclaredWidth"/> and <see cref="DeclaredHeight"/> report what
/// the document itself asked for, in whatever unit it used.
/// </para>
/// <para>
/// A text command in the picture names the font family it was RESOLVED to - the face its
/// outlines were measured from, and the name
/// <see cref="SvgFontRegistry.TryGetFontData"/> hands that face back for. The family the
/// document asked for is not carried: the compiler replaces it with the one it matched
/// before the command is recorded.
/// </para>
/// </summary>
#else
/// <summary>
/// The facade of the SVG renderer - load an SVG (from a stream, file, or markup string) and
/// get back three things: a <see cref="Picture"/> to draw, a <see cref="Scene"/> that says
/// what each part of it means, and the <see cref="Warnings"/> raised by anything the document
/// asked for that could not be done exactly. Rasterize it with
/// <see cref="RasterizeToBitmap"/> or <see cref="RasterizeToPng"/>, or replay it onto any
/// <see cref="DrawingCanvas"/> with <see cref="Render"/>.
/// <para>
/// Fonts used by SVG text must be registered through <see cref="Fonts"/> BEFORE loading -
/// text is measured and outlined at load time, from the registered font files through
/// CodeBrix.Imaging, never through a SkiaSharp typeface. System fonts are never consulted, so
/// the same document plus the same font files produce the same output on every machine - and
/// the same layout as in the NoSkia package, whose renderer compiles the same source.
/// </para>
/// <para>
/// The document's coordinate space is CSS pixels at 96 DPI, the space
/// <see cref="Bounds"/> and every node's <see cref="DrawingSvgNode.DocumentBounds"/> are
/// expressed in. <see cref="DeclaredWidth"/> and <see cref="DeclaredHeight"/> report what
/// the document itself asked for, in whatever unit it used.
/// </para>
/// </summary>
#endif
public sealed partial class DrawingSvg : IDisposable
{
    private readonly SvgFontRegistry _fonts = new SvgFontRegistry();
    private readonly ImagingSvgAssetLoader _assetLoader;
    private readonly List<DrawingSvgWarning> _warnings = new List<DrawingSvgWarning>();

    /// <summary>
    /// Creates an empty renderer; call a <c>Load</c> method (or <see cref="FromSvg"/>)
    /// to compile an SVG document.
    /// </summary>
    public DrawingSvg()
    {
        _assetLoader = new ImagingSvgAssetLoader(_fonts);
    }

    /// <summary>
    /// The font registry consulted for every SVG text element. Register the font files
    /// the document needs before loading it.
    /// </summary>
    public SvgFontRegistry Fonts => _fonts;

#if NOSKIA
    /// <summary>
    /// How text is recorded into <see cref="Picture"/>. Set this BEFORE loading: the
    /// picture is built once, when the document is loaded.
    /// </summary>
#else
    /// <summary>
    /// How text is drawn into <see cref="Picture"/> - each run as a whole, or code point by
    /// code point at positions measured through the registered fonts (the picture records
    /// glyph outlines either way, and the two look the same). Set this BEFORE loading: the
    /// picture is built once, when the document is loaded.
    /// </summary>
#endif
    public DrawingSvgTextEmission TextEmission { get; set; } = DrawingSvgTextEmission.Runs;

    /// <summary>
    /// Whether what a document links to outside itself is fetched, from web addresses and from
    /// files: pictures, other SVG documents and their elements, SVG fonts, and the style sheets
    /// of <c>@import</c> rules. The default is <c>true</c>. Set this to <c>false</c> BEFORE
    /// loading an SVG from someone the application does not know: nothing is fetched then, and
    /// what uses a link is left out, without a warning. <c>data:</c> links and links into the
    /// document itself work either way.
    /// </summary>
    public bool EnableExternalResources
    {
        get => _assetLoader.EnableExternalResources;
        set => _assetLoader.EnableExternalResources = value;
    }

    /// <summary>Whether a document has been loaded and compiled successfully.</summary>
    public bool IsLoaded => Picture != null;

#if NOSKIA
    /// <summary>
    /// The loaded document as a display list - every drawing operation it compiles down to,
    /// in order. Walk it, hand it an <c>IDrawingCommandVisitor</c>, or replay it onto a
    /// canvas; it is <c>null</c> before a successful load. The picture is built once, at
    /// load time, and does not depend on this renderer afterwards: it keeps working after
    /// <see cref="Dispose"/>, text commands included, because the outliner they carry holds
    /// the font registry itself.
    /// </summary>
#else
    /// <summary>
    /// The loaded document as a recorded SkiaSharp picture - every drawing operation it
    /// compiles down to, text as filled glyph outlines; <c>null</c> before a successful load.
    /// Draw it onto any canvas (a SkiaSharp picture cannot be walked command by command). The
    /// picture is recorded once, at load time, and does not depend on this renderer
    /// afterwards: it keeps working after <see cref="Dispose"/>. Filters that degrade report
    /// their warnings when the document is drawn through <see cref="Render"/>, a
    /// <c>Rasterize</c> method or a <see cref="DrawingSvgShape"/>, not when the picture is
    /// drawn directly.
    /// </summary>
#endif
    public DrawingPicture Picture { get; private set; }

    /// <summary>
    /// The loaded document's structure - which element ended up where, what it links to,
    /// what sits under a point; <c>null</c> before a successful load. Like
    /// <see cref="Picture"/>, it stays valid after <see cref="Dispose"/>.
    /// </summary>
    public DrawingSvgScene Scene { get; private set; }

    /// <summary>
    /// The loaded document's bounds, in CSS pixels at 96 DPI, rounded out to whole pixels -
    /// an empty rectangle before a successful load. The origin can be non-zero. This is the
    /// same rectangle as <c>Picture.CullRect</c>, and the space every scene node's
    /// <see cref="DrawingSvgNode.DocumentBounds"/> is expressed in.
    /// </summary>
    public DrawingRect Bounds => Picture?.CullRect ?? DrawingRect.Empty;

    /// <summary>
    /// The width the document declared, in the unit it used (for example 80 millimeters);
    /// <c>SvgUnit.None</c> before a successful load. <see cref="Bounds"/> reports the same
    /// width converted to CSS pixels.
    /// </summary>
    public SvgUnit DeclaredWidth { get; private set; } = SvgUnit.None;

    /// <summary>
    /// The height the document declared, in the unit it used; <c>SvgUnit.None</c> before a
    /// successful load. <see cref="Bounds"/> reports the same height converted to CSS pixels.
    /// </summary>
    public SvgUnit DeclaredHeight { get; private set; } = SvgUnit.None;

    /// <summary>
    /// Everything the loaded document asked for that the renderer could not do
    /// exactly - each one reported once, with the reason typed as a
    /// <see cref="DrawingSvgWarningKind"/>. Most are raised while the document is loaded;
    /// the ones a filter effect raises appear once the document has actually been rendered,
    /// because that is when its primitives are evaluated.
    /// </summary>
    public IReadOnlyList<DrawingSvgWarning> Warnings
    {
        get
        {
            lock (_warnings) { return _warnings.ToArray(); }
        }
    }

    /// <summary>
    /// Loads and compiles an SVG document from a stream.
    /// </summary>
    /// <param name="stream">The stream holding the SVG markup.</param>
    /// <returns><c>true</c> when the document compiled; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is null.</exception>
    public bool Load(Stream stream)
    {
        if (stream == null) { throw new ArgumentNullException(nameof(stream)); }
        //The bytes are kept so the document's own animations (and the static additions) can be
        //  read from its text as well; the parser reads exactly the same bytes as before
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        byte[] bytes = buffer.ToArray();
        return Compile(SvgService.Open(new MemoryStream(bytes, false)), () => DecodeText(bytes));
    }

    /// <summary>
    /// Loads and compiles an SVG document from a file path (plain or gzip-compressed SVG).
    /// </summary>
    /// <param name="path">The path of the SVG file.</param>
    /// <returns><c>true</c> when the document compiled; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is null or whitespace.</exception>
    public bool Load(string path)
    {
        if (String.IsNullOrWhiteSpace(path)) { throw new ArgumentException("A file path is required.", nameof(path)); }
        return Compile(SvgService.Open(path, null, EnableExternalResources), () => ReadMarkup(path));
    }

    /// <summary>
    /// Loads and compiles an SVG document from a markup string.
    /// </summary>
    /// <param name="svgMarkup">The SVG markup.</param>
    /// <returns><c>true</c> when the document compiled; otherwise, <c>false</c>.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="svgMarkup"/> is null or whitespace.</exception>
    public bool FromSvg(string svgMarkup)
    {
        if (String.IsNullOrWhiteSpace(svgMarkup))
        {
            throw new ArgumentException("SVG markup is required.", nameof(svgMarkup));
        }
        return Compile(SvgService.FromSvg(svgMarkup), () => svgMarkup);
    }

    /// <summary>
    /// Replays the loaded document onto a canvas, honoring whatever transform the canvas
    /// already carries. Filter effects (blur radii, offsets) are evaluated at the scale that
    /// transform implies when each filtered layer opens, so the same picture is correct at
    /// any output resolution.
    /// </summary>
    /// <param name="canvas">The canvas to draw onto.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="canvas"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no document has been loaded.</exception>
    public void Render(DrawingCanvas canvas)
    {
        if (canvas == null) { throw new ArgumentNullException(nameof(canvas)); }
        if (Picture == null) { throw new InvalidOperationException("Load an SVG document before rendering."); }

        DrawRecorded(canvas, Picture);
        OnRendered();
    }

    /// <summary>
    /// Rasterizes the loaded document to a new bitmap at the given scale (device pixels
    /// per SVG user unit).
    /// </summary>
    /// <param name="scale">The raster scale; must be positive.</param>
    /// <param name="backgroundColor">
    /// The color the bitmap is cleared to before rendering; transparent when omitted.
    /// </param>
    /// <returns>The rasterized bitmap, which the caller must dispose.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="scale"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">Thrown when no document has been loaded or it has no drawable area.</exception>
    public DrawingBitmap RasterizeToBitmap(float scale = 1f, DrawingColor? backgroundColor = null)
    {
        if (scale <= 0) { throw new ArgumentOutOfRangeException(nameof(scale)); }
        if (Picture == null) { throw new InvalidOperationException("Load an SVG document before rasterizing."); }

        DrawingRect bounds = Picture.CullRect;
        int width = Math.Max(1, (int)MathF.Ceiling(bounds.Width * scale));
        int height = Math.Max(1, (int)MathF.Ceiling(bounds.Height * scale));

        var bitmap = new DrawingBitmap(new DrawingImageInfo(
            width, height, DrawingColorType.Rgba8888, DrawingAlphaType.Premul));
        try
        {
            using var canvas = new DrawingCanvas(bitmap);
            if (backgroundColor.HasValue)
            {
                canvas.Clear(backgroundColor.Value);
            }
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            DrawRecorded(canvas, Picture);
            OnRendered();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Rasterizes the loaded document to PNG bytes at the given scale (device pixels per
    /// SVG user unit).
    /// </summary>
    /// <param name="scale">The raster scale; must be positive.</param>
    /// <param name="backgroundColor">
    /// The color rendered behind the document; transparent when omitted.
    /// </param>
    /// <returns>The PNG-encoded bytes.</returns>
    public byte[] RasterizeToPng(float scale = 1f, DrawingColor? backgroundColor = null)
    {
        using DrawingBitmap bitmap = RasterizeToBitmap(scale, backgroundColor);
        using DrawingImage image = DrawingImage.FromBitmap(bitmap);
        using DrawingData data = image.Encode(DrawingEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    /// <summary>
    /// Releases the renderer. This does nothing beyond letting a caller write the usual
    /// <c>using</c> - by design it releases nothing that <see cref="Picture"/> or
    /// <see cref="Scene"/> depend on: both keep working, and keep being returned by this
    /// instance, after it is disposed.
    /// </summary>
    public void Dispose()
    {
    }

    //The compiled scene, kept (with the backend objects that turned it into Picture - see the
    //  flavour's DrawingSvg.Backend.cs) so that a DrawingSvgShape can re-record the scene with
    //  per-part overrides. The lock serializes those re-recordings (the backend's caches are
    //  not thread-safe)
    internal SvgSceneDocument SceneDocument { get; private set; }

    internal object RenderLock { get; } = new object();

    //Increments on every load, so shapes can tell their cached pictures are stale
    internal int LoadVersion { get; private set; }

    //Called after this document was drawn through the facade or a DrawingSvgShape - the point
    //  at which a backend that evaluates filters lazily has raised its filter warnings. A
    //  backend that builds its filters while recording implements OnRendered to release the
    //  reports it held back until then; the managed backend has nothing to do
    internal void NotifyRendered() => OnRendered();

    partial void OnRendered();

    private bool Compile(SvgDocument document, Func<string> markup)
    {
        lock (RenderLock)
        {
            LoadVersion++;
            SceneDocument = null;
            ResetBackend();
            return CompileCore(document, markup);
        }
    }

    private bool CompileCore(SvgDocument document, Func<string> markup)
    {
        Picture = null;
        Scene = null;
        DeclaredWidth = SvgUnit.None;
        DeclaredHeight = SvgUnit.None;
        DeclaresSize = false;
        _animation = null;
        _staticOptions = null;
        _shimPicture = null;
        _drawnBoundsKnown = false;
        _drawnBounds = null;
        lock (_warnings) { _warnings.Clear(); }

        if (document == null) { return false; }

        //The document's own animations and the static additions' properties are read from its
        //  text - only when the text mentions something to find (a plain document costs a scan)
        bool staticAdditions = Features != DrawingSvgFeatures.None;
        SvgDocumentReading reading = null;
        string text = markup?.Invoke();
        if (text != null && SvgAnimationReader.MayNeedReading(text, staticAdditions))
        {
            reading = SvgAnimationReader.Read(text, staticAdditions);
        }
        if (staticAdditions && reading != null && reading.InsertedIds)
        {
            //The opted-in additions address elements by id: the document is compiled from the
            //  prepared text, which only adds ids
            SvgDocument prepared = ParsePrepared(reading.PreparedMarkup, document);
            if (prepared != null) { document = prepared; }
        }

        if (!SvgSceneRuntime.TryCompile(document, _assetLoader, DrawAttributes.None, out SvgSceneDocument sceneDocument)
            || sceneDocument == null)
        {
            return false;
        }

        SvgRecordOptions loadOptions = staticAdditions && reading != null ? StaticOptions(reading, Features) : null;
        SKPicture shimPicture = loadOptions == null || loadOptions.IsEmpty
            ? sceneDocument.CreateModel()
            : SvgPartRenderer.Record(sceneDocument, EmptyStates, null, loadOptions, _assetLoader);
        if (shimPicture == null) { return false; }

        //The backend turns the compiled display list into this flavour's picture, keeping
        //  whatever it needs to re-record the scene later
        DrawingPicture picture = ConvertCompiledPicture(shimPicture);
        if (picture == null)
        {
            ResetBackend();
            return false;
        }

        Picture = picture;
        Scene = new DrawingSvgScene(sceneDocument);
        SceneDocument = sceneDocument;
        DeclaredWidth = document.Width;
        DeclaredHeight = document.Height;
        DeclaresSize = RootDeclaresSize(document);
        _shimPicture = shimPicture;
        _staticOptions = loadOptions == null || loadOptions.IsEmpty ? null : loadOptions;

        foreach (string replaced in _fonts.Warnings) { AddWarning(DrawingSvgWarningKind.FontReplaced, replaced); }

        if (_fonts.Count == 0 && DrawsText(picture))
        {
            AddWarning(DrawingSvgWarningKind.NoFontsRegistered,
                "The document draws text but no fonts were registered before it was loaded, "
                + "so every run outlines to nothing.");
        }

        if (reading != null)
        {
            foreach ((DrawingSvgWarningKind kind, string message) in reading.Warnings) { AddWarning(kind, message); }
            if (reading.HasAnimations)
            {
                SvgDocument animated = ParsePrepared(reading.PreparedMarkup, document);
                _animation = SvgDocumentAnimation.Create(reading, animated, _assetLoader, AddWarning);
            }
            else if (!staticAdditions)
            {
                //Nothing of the reading is needed after the load
                reading = null;
            }
        }

        return true;
    }

    private static readonly IReadOnlyDictionary<string, SvgPartState> EmptyStates =
        new Dictionary<string, SvgPartState>(StringComparer.Ordinal);

    //The record options the opted-in static additions need (null when none applies)
    private static SvgRecordOptions StaticOptions(SvgDocumentReading reading, DrawingSvgFeatures features)
    {
        var options = new SvgRecordOptions();
        if ((features & DrawingSvgFeatures.MixBlendModes) != 0)
        {
            var modes = new Dictionary<string, SKBlendMode>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> kv in reading.BlendModes)
            {
                SKBlendMode? mode = SvgRecordOptions.BlendModeOf(kv.Value);
                if (mode.HasValue) { modes[kv.Key] = mode.Value; }
            }
            if (modes.Count > 0) { options.BlendModes = modes; }
            if (reading.Isolated.Count > 0) { options.Isolated = new HashSet<string>(reading.Isolated, StringComparer.Ordinal); }
        }
        if ((features & DrawingSvgFeatures.NonScalingStrokes) != 0 && reading.NonScalingStrokes.Count > 0)
        {
            options.NonScalingStrokes = new HashSet<string>(reading.NonScalingStrokes, StringComparer.Ordinal);
        }
        return options.IsEmpty ? null : options;
    }

    //The record options for a re-recording: the opted-in static additions (their strokes measured
    //  through `drawingMatrix`), a look and the effects switch; null when there is nothing to add
    internal SvgRecordOptions CreateRecordOptions(Matrix3x2 drawingMatrix, SvgLook look, bool effectsOff)
    {
        SvgRecordOptions s = _staticOptions;
        if (s == null && look == null && !effectsOff) { return null; }
        return new SvgRecordOptions
        {
            BlendModes = s?.BlendModes,
            Isolated = s?.Isolated,
            NonScalingStrokes = s?.NonScalingStrokes,
            DrawingMatrix = drawingMatrix,
            Look = look,
            EffectsOff = effectsOff,
        };
    }

    //Whether a re-recording depends on the drawing matrix (non-scaling strokes are measured in it)
    internal bool HasNonScalingStrokes => _staticOptions?.NonScalingStrokes != null;

    //Whether the loaded picture carries opted-in static additions
    internal bool HasStaticAdditions => _staticOptions != null;

    //A second parse of the (prepared) text, for the animated copy and the opted-in additions
    private static SvgDocument ParsePrepared(string markup, SvgDocument original)
    {
        try
        {
            SvgDocument document = SvgService.FromSvg(markup);
            if (document != null && original?.BaseUri != null) { document.BaseUri = original.BaseUri; }
            return document;
        }
        catch (Exception ex) when (ex is System.Xml.XmlException || ex is SvgException || ex is ArgumentException || ex is FormatException)
        {
            return null;
        }
    }

    //True when the root fixes the document's box itself: a viewBox with a positive size, or a
    //  width and a height that are both lengths other than percentages
    private static bool RootDeclaresSize(SvgDocument document)
    {
        SvgViewBox viewBox = document.ViewBox;
        if (viewBox.Width > 0 && viewBox.Height > 0) { return true; }
        return document.ContainsAttribute("width") && document.ContainsAttribute("height")
            && document.Width.Type != SvgUnitType.Percentage && document.Height.Type != SvgUnitType.Percentage
            && !document.Width.IsNone && !document.Height.IsNone;
    }

    private static string DecodeText(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes, false), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    //The document's text for the animation reader (null when it is not plain or gzip SVG text)
    private static string ReadMarkup(string path)
    {
        try
        {
            if (String.Equals(Path.GetExtension(path), ".svgz", StringComparison.OrdinalIgnoreCase))
            {
                using FileStream file = File.OpenRead(path);
                using var gzip = new GZipStream(file, CompressionMode.Decompress);
                using var buffer = new MemoryStream();
                gzip.CopyTo(buffer);
                return DecodeText(buffer.ToArray());
            }
            return DecodeText(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
        {
            return null;
        }
    }

    private void OnUnsupportedFilterPrimitive(string primitiveName)
    {
        AddWarning(DrawingSvgWarningKind.UnsupportedFilterPrimitive,
            $"The filter primitive '{primitiveName}' is not evaluated; its input passed through unchanged.");
    }

    private void OnUnsupportedShader(SKShader shader)
    {
        switch (shader)
        {
            case PerlinNoiseFractalNoiseShader _:
            case PerlinNoiseTurbulenceShader _:
                AddWarning(DrawingSvgWarningKind.TurbulenceDropped,
                    "An feTurbulence primitive was dropped: Perlin noise is not generated.");
                break;

            default:
                AddWarning(DrawingSvgWarningKind.UnsupportedFilterPrimitive,
                    $"The shader '{shader?.GetType().Name}' cannot be used as a filter source.");
                break;
        }
    }

    private void AddWarning(DrawingSvgWarningKind kind, string message)
    {
        var warning = new DrawingSvgWarning(kind, message);
        lock (_warnings)
        {
            if (!_warnings.Contains(warning)) { _warnings.Add(warning); }
        }
    }
}
