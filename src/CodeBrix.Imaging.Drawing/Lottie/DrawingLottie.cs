using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Lottie.Velato;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// A Lottie animation document, read once from its JSON and evaluated for any frame into a
/// <see cref="LottieDrawList"/> - plain data that both packages compute identically. Put it in a
/// session with <see cref="DrawingLottieSessionExtensions.DrawLottie"/> (a
/// <see cref="DrawingLottieShape"/>), where it plays as a function of the session's time.
/// <para>
/// READING IS TOLERANT: what a document uses that is not drawn, or not drawn as written, is listed in
/// <see cref="Warnings"/> (one line each in <see cref="GetReport"/>) rather than refusing the file:
/// text layers and other unsupported layer types are kept as null layers (so their children still
/// move), unknown shape items are removed, expressions use their keyframes, and so on. A document
/// that is not a Lottie animation at all (not JSON, no frame rate, nothing to play, no layers) is
/// refused with a <see cref="FormatException"/> that says what is wrong. dotLottie archives
/// (<c>.lottie</c>, a zip) are not read: unpack them and pass the animation JSON inside.
/// </para>
/// <para>
/// IMAGES: <see cref="Images"/> lists the image assets; an image embedded as a <c>data:</c> URL is
/// decoded when the document is read (the document owns that picture; dispose the document to
/// release it), other images are supplied per asset id by the application
/// (<see cref="DrawingLottieShape.SetImage"/>). Thread-safe: evaluations share nothing.
/// </para>
/// </summary>
public sealed class DrawingLottie : IDisposable
{
    private readonly LottieComposition _composition;
    private readonly Dictionary<string, ImageSource> _embedded;
    private readonly LottieMarker[] _markers;
    private readonly LottieImageAsset[] _images;
    private readonly DrawingLottieWarning[] _warnings;

    private DrawingLottie(LottieReading reading)
    {
        _composition = reading.Composition;
        _embedded = reading.EmbeddedImages;
        _markers = reading.Markers.ToArray();
        _images = reading.Images.ToArray();
        _warnings = reading.Warnings.ToArray();
    }

    /// <summary>Reads a document from its JSON text.</summary>
    /// <param name="json">The animation's JSON, as exported.</param>
    /// <param name="options">How it is read; <c>null</c> for the defaults.</param>
    /// <returns>The document.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is null.</exception>
    /// <exception cref="FormatException">Thrown when the text is not a Lottie animation; the message says what is wrong.</exception>
    public static DrawingLottie FromJson(string json, DrawingLottieOptions options = null)
    {
        if (json == null) { throw new ArgumentNullException(nameof(json)); }
        return new DrawingLottie(LottieReader.Read(json, options ?? new DrawingLottieOptions()));
    }

    /// <summary>
    /// Reads a document from the bytes of its JSON (UTF-8, with or without a byte-order mark). A
    /// dotLottie archive (<c>.lottie</c>, a zip) is refused with a message that says what to do.
    /// </summary>
    /// <param name="bytes">The JSON's bytes.</param>
    /// <param name="options">How it is read; <c>null</c> for the defaults.</param>
    /// <returns>The document.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="bytes"/> is null.</exception>
    /// <exception cref="FormatException">Thrown when the bytes are not a Lottie animation's JSON.</exception>
    public static DrawingLottie Load(byte[] bytes, DrawingLottieOptions options = null)
    {
        if (bytes == null) { throw new ArgumentNullException(nameof(bytes)); }
        if (bytes.Length >= 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K' && bytes[2] == 3 && bytes[3] == 4)
        {
            throw new FormatException("These bytes are a zip archive - a dotLottie (.lottie) file - which is not read: unpack it and pass the animation JSON inside it (the file under animations/ named in its manifest.json); its images can be handed to the shape as pictures.");
        }
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException e)
        {
            throw new FormatException($"The Lottie document is not UTF-8 text ({e.Message}): pass the animation's JSON as it was exported.", e);
        }
        return FromJson(text, options);
    }

    /// <summary>Reads a document from a stream holding its JSON (read to its end; not disposed).</summary>
    /// <param name="stream">The stream.</param>
    /// <param name="options">How it is read; <c>null</c> for the defaults.</param>
    /// <returns>The document.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> is null.</exception>
    /// <exception cref="FormatException">Thrown when the data is not a Lottie animation's JSON.</exception>
    public static DrawingLottie Load(Stream stream, DrawingLottieOptions options = null)
    {
        if (stream == null) { throw new ArgumentNullException(nameof(stream)); }
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Load(buffer.ToArray(), options);
    }

    /// <summary>Reads a document from a JSON file.</summary>
    /// <param name="path">The file's path.</param>
    /// <param name="options">How it is read; <c>null</c> for the defaults.</param>
    /// <returns>The document.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is null or empty.</exception>
    /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
    /// <exception cref="FormatException">Thrown when the file is not a Lottie animation's JSON.</exception>
    public static DrawingLottie Load(string path, DrawingLottieOptions options = null)
    {
        if (string.IsNullOrEmpty(path)) { throw new ArgumentException("A file path is required.", nameof(path)); }
        return Load(File.ReadAllBytes(path), options);
    }

    /// <summary>The width in document units (Lottie "w").</summary>
    public double Width => _composition.Width;

    /// <summary>The height in document units (Lottie "h").</summary>
    public double Height => _composition.Height;

    /// <summary>Frames per second (Lottie "fr").</summary>
    public double FrameRate => _composition.FrameRate;

    /// <summary>The first frame (Lottie "ip").</summary>
    public double InPoint => _composition.FrameStart;

    /// <summary>The frame playback stops before (Lottie "op", exclusive).</summary>
    public double OutPoint => _composition.FrameEnd;

    /// <summary>The number of frames, <see cref="OutPoint"/> - <see cref="InPoint"/>.</summary>
    public double FrameCount => OutPoint - InPoint;

    /// <summary>The length in seconds, <see cref="FrameCount"/> / <see cref="FrameRate"/>.</summary>
    public double Duration => FrameCount / FrameRate;

    /// <summary>The markers, in document order.</summary>
    public IReadOnlyList<LottieMarker> Markers => _markers;

    /// <summary>The image assets (what image commands name).</summary>
    public IReadOnlyList<LottieImageAsset> Images => _images;

    /// <summary>What is not drawn, or not drawn as written, each once.</summary>
    public IReadOnlyList<DrawingLottieWarning> Warnings => _warnings;

    /// <summary>The marker of that name; <c>null</c> when there is none.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The marker.</returns>
    public LottieMarker GetMarker(string name) => _markers.FirstOrDefault(m => m.Name == name);

    /// <summary>
    /// The report of what this document uses that is not drawn or drawn in an approximated way:
    /// <see cref="Warnings"/> one line each, "Kind: message". Empty when everything is drawn as written.
    /// </summary>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> GetReport() => _warnings.Select(w => w.Kind + ": " + w.Message).ToArray();

    /// <summary>The picture decoded from an image asset embedded as a <c>data:</c> URL; <c>null</c> when the asset is not one (or did not decode).</summary>
    /// <param name="assetId">The asset's id.</param>
    /// <returns>The picture, owned by this document.</returns>
    public ImageSource GetEmbeddedImage(string assetId)
    {
        if (assetId == null) { return null; }
        lock (_embedded)
        {
            return _embedded.TryGetValue(assetId, out ImageSource image) ? image : null;
        }
    }

    /// <summary>
    /// The frames a range plays, as (start, end) with the end exclusive, clamped to the document's in
    /// and out points.
    /// </summary>
    /// <param name="range">The range; <c>null</c> for the whole document.</param>
    /// <returns>The first frame and the frame playback stops before.</returns>
    /// <exception cref="ArgumentException">Thrown for an unknown marker name, or a range that holds no frames (the message says which).</exception>
    public (double Start, double End) ResolveRange(LottieRange range)
    {
        range ??= LottieRange.Whole;
        double ip = InPoint, op = OutPoint;
        double start, end;
        switch (range.Kind)
        {
            case LottieRangeKind.Frames:
                start = range.Start;
                end = range.End;
                break;
            case LottieRangeKind.Marker:
            {
                LottieMarker marker = GetMarker(range.MarkerName);
                if (marker == null)
                {
                    string names = _markers.Length == 0 ? "none" : string.Join(", ", _markers.Select(m => m.Name));
                    throw new ArgumentException($"The Lottie document has no marker named '{range.MarkerName}' (its markers: {names}).", nameof(range));
                }
                start = marker.Frame;
                end = marker.Duration > 0d ? marker.EndFrame : op;
                break;
            }
            default:
                start = ip;
                end = op;
                break;
        }
        start = Math.Clamp(start, ip, op);
        end = Math.Clamp(end, ip, op);
        if (double.IsNaN(start) || double.IsNaN(end) || end <= start)
        {
            throw new ArgumentException($"The range {range} holds no frames of this document (frames {ip} to {op}): give an end after its start.", nameof(range));
        }
        return (start, end);
    }

    /// <summary>The Lottie frame shown at session time <paramref name="time"/> under these play options.</summary>
    /// <param name="options">The play options; <c>null</c> for the defaults.</param>
    /// <param name="time">The session time, seconds.</param>
    /// <returns>The frame.</returns>
    /// <exception cref="ArgumentException">Thrown when the options' range is unknown or empty.</exception>
    public double GetFrameAt(LottiePlayOptions options, double time)
    {
        options ??= new LottiePlayOptions();
        (double start, double end) = ResolveRange(options.Range);
        return options.FrameIn(start, end, FrameRate, time);
    }

    /// <summary>
    /// The document evaluated at a Lottie frame (any number: keyframes are interpolated between)
    /// under a transform (document units to output units) at an opacity; with
    /// <paramref name="foldGroups"/>, groups that hold one draw are folded into that draw.
    /// </summary>
    /// <param name="frame">The Lottie frame.</param>
    /// <param name="transform">Document units to the list's output units.</param>
    /// <param name="alpha">An opacity multiplied into everything, 0..1.</param>
    /// <param name="foldGroups"><c>true</c> (the default) to fold one-draw groups.</param>
    /// <returns>The draw list.</returns>
    public LottieDrawList GetDrawList(double frame, Matrix3x2 transform, float alpha = 1f, bool foldGroups = true)
        => GetDrawList(frame, new LottieAffine(transform.M11, transform.M12, transform.M21, transform.M22, transform.M31, transform.M32), alpha, foldGroups);

    internal LottieDrawList GetDrawList(double frame, LottieAffine transform, double alpha, bool foldGroups)
    {
        var sink = new LottieRecordingSink(_composition, transform);
        double a = double.IsNaN(alpha) ? 0d : Math.Clamp(alpha, 0d, 1d);
        new LottieRenderer().Append(_composition, frame, transform, a, sink);
        List<LottieDrawCommand> commands = sink.Commands;
        int folded = 0;
        if (foldGroups) { (commands, folded) = LottieGroupFolding.Fold(commands); }
        return new LottieDrawList(commands.ToArray(), frame, folded, sink.Unsupported);
    }

    /// <summary>Releases the pictures decoded from images embedded in the document.</summary>
    public void Dispose()
    {
        lock (_embedded)
        {
            foreach (ImageSource image in _embedded.Values) { image.Dispose(); }
            _embedded.Clear();
        }
    }
}
