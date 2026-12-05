using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.Drawing.Shapes;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
namespace CodeBrix.Imaging.Drawing.Svg;
#endif

/// <summary>
/// A loaded SVG document (<see cref="DrawingSvg"/>) drawn as a session element: its bounds fitted
/// into a destination rectangle in calibrated units (<see cref="DrawingSvgAspect"/>). As a
/// <see cref="DrawingShape"/> it takes part in everything elements do - transforms, opacity, groups,
/// time windows, the camera, layout, bounds and safe-area checks, masks and effects.
/// <para>
/// PARTS: every element <c>id</c> in the document is a part (<see cref="GetPartIds"/>) whose
/// transform, opacity, visibility and stroke trim can be set or animated
/// (<see cref="GetPart(string)"/>, <see cref="BindPart(DrawingAnimations, string, AnimatedProperty, KeyframeTrack{float})"/>)
/// without changing the loaded document: when a part changes, the shape re-records the compiled
/// scene with the overrides applied at those nodes (a document without overrides draws its loaded
/// picture directly). Ids are matched on the compiled scene: an id inside a &lt;use&gt;d element is
/// on every instance (each turns about its own centre unless a pivot is set; give the &lt;use&gt;
/// element its own id to animate one instance); content inside &lt;defs&gt;, &lt;clipPath&gt;,
/// pattern tiles and filter inputs is not a drawn part, so ids there have no effect - except mask
/// content, which is drawn with its overrides.
/// </para>
/// <para>
/// Both packages have it, with the same API. Fonts for SVG text are registered on the
/// <see cref="DrawingSvg"/> before it is loaded, as always.
/// </para>
/// </summary>
public sealed class DrawingSvgShape : DrawingShape
{
    private readonly object _locker = new object();
    private readonly Dictionary<string, DrawingSvgPart> _parts = new Dictionary<string, DrawingSvgPart>(StringComparer.Ordinal);
    private readonly List<DrawingSvgPart> _partList = new List<DrawingSvgPart>();
    private int _version;
    private readonly Dictionary<(SvgLook Look, bool EffectsOff), CachedPicture> _pictures = new Dictionary<(SvgLook, bool), CachedPicture>();
    private bool _playDocumentAnimations = true;
    private bool _playSet;
    private bool _clockTaken;
    private double _sessionTime;
    private bool _sessionTimeKnown;
    private double _documentTimeOffset;
    private double _documentTimeScale = 1.0;
    private bool _loopDocumentAnimations;
    private double? _documentTimeHold;
    private double _time;
    private string _frameKey = String.Empty;
    private RectangleF? _source;
    private bool _clipToDocument;

    private sealed class CachedPicture
    {
        public int Version;
        public int Load;
        public string FrameKey;
        public DrawingPicture Picture;
    }

    /// <summary>
    /// Creates the element.
    /// </summary>
    /// <param name="svg">A loaded document (see <see cref="DrawingSvg.IsLoaded"/>). The shape refers to it; keep it alive.</param>
    /// <param name="destination">Where the document is fitted, calibrated units.</param>
    /// <param name="aspect">How it is fitted; <see cref="DrawingSvgAspect.Meet"/> by default.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="svg"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when no document has been loaded.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the destination is not finite or the aspect is not defined.</exception>
    public DrawingSvgShape(DrawingSvg svg, RectangleF destination, DrawingSvgAspect aspect = DrawingSvgAspect.Meet)
        : base(1f, (Color?)null)
    {
        Svg = svg ?? throw new ArgumentNullException(nameof(svg));
        if (!svg.IsLoaded) { throw new ArgumentException("Load an SVG document before creating a shape from it.", nameof(svg)); }
        if (!Single.IsFinite(destination.X) || !Single.IsFinite(destination.Y) || !Single.IsFinite(destination.Width)
            || !Single.IsFinite(destination.Height) || destination.Width < 0f || destination.Height < 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(destination));
        }
        if (!Enum.IsDefined(aspect)) { throw new ArgumentOutOfRangeException(nameof(aspect)); }
        Destination = destination;
        Aspect = aspect;
        //A document that animates itself follows the session's clock: the renderer's caches
        //  compare its frame at each render time (GetRenderStamp)
        if (svg.HasAnimations) { MarkChanged(); }
    }

    /// <summary>The document the shape draws.</summary>
    public DrawingSvg Svg { get; }

    /// <summary>The rectangle the document is fitted into, calibrated units.</summary>
    public RectangleF Destination { get; }

    /// <summary>How the document is fitted.</summary>
    public DrawingSvgAspect Aspect { get; }

    /// <summary>The document's bounds in its own coordinates (<see cref="DrawingSvg.Bounds"/>).</summary>
    public RectangleF DocumentBounds
    {
        get
        {
            DrawingRect b = Svg.Bounds;
            return new RectangleF(b.Left, b.Top, b.Width, b.Height);
        }
    }

    /// <summary>
    /// Where the document's bounds land, calibrated units (for <see cref="DrawingSvgAspect.Slice"/> it
    /// overhangs the destination); with a <see cref="Source"/>, where that rectangle lands.
    /// </summary>
    public RectangleF ContentBounds
    {
        get
        {
            RectangleF doc = FittedSource;
            Fit(out float sx, out float sy, out float dx, out float dy);
            return new RectangleF(dx, dy, doc.Width * sx, doc.Height * sy);
        }
    }

    /// <summary>
    /// The rectangle of the DOCUMENT (document coordinates) fitted into the destination; <c>null</c>
    /// (the default) fits the document's own box (<see cref="DocumentBounds"/>) - what is drawn does
    /// not change. Set it to show another part of the document, or a document that does not declare
    /// its size by the rectangle its drawing needs: <c>shape.Source = svg.NaturalSource;</c>
    /// (<see cref="DrawingSvg.NaturalSource"/>). A rectangle without a positive, finite width and
    /// height counts as <c>null</c>. Every fit mode, <see cref="ContentBounds"/>, <see cref="GetBounds"/>,
    /// <see cref="MapToCalibrated"/>, <see cref="GetPartBounds"/> and <see cref="ClipToDocument"/>
    /// follow it.
    /// </summary>
    public RectangleF? Source
    {
        get => _source;
        set
        {
            if (Nullable.Equals(_source, value)) { return; }
            _source = value;
            PartChanged();
        }
    }

    /// <summary>
    /// Clips the drawing to the fitted document box - <see cref="Source"/>'s, or the document's own -
    /// with <see cref="DrawingSvgAspect.Meet"/>, <see cref="DrawingSvgAspect.Stretch"/> and
    /// <see cref="DrawingSvgAspect.None"/>, as a browser clips an SVG to its viewport. Default
    /// <c>false</c>: drawing that runs past the document box is drawn past it, as always.
    /// <see cref="DrawingSvgAspect.Slice"/> always clips to the destination.
    /// </summary>
    public bool ClipToDocument
    {
        get => _clipToDocument;
        set
        {
            if (_clipToDocument == value) { return; }
            _clipToDocument = value;
            PartChanged();
        }
    }

    /// <summary>
    /// Plays the document's OWN animations (SMIL and the CSS subset; see
    /// <see cref="DrawingSvg.HasAnimations"/>). Default <c>true</c>: drawn by a session, the shape
    /// shows the document at the SESSION'S TIME (live, in exports, inside masks) - a deterministic
    /// function of that time - unless <see cref="Time"/> was set or bound
    /// (<see cref="BindDocumentAnimations"/>), which then is the clock. Drawn on a canvas outside a
    /// session there is no clock: the shape draws the document as loaded unless this was set
    /// to <c>true</c> or <see cref="Time"/> was given. <c>false</c> always draws the document as
    /// loaded - its static state, as earlier versions did by default. Part overrides apply on top
    /// of (outside) the document's own animation.
    /// </summary>
    public bool PlayDocumentAnimations
    {
        get => _playDocumentAnimations;
        set
        {
            _playSet = true;
            if (_playDocumentAnimations == value) { return; }
            _playDocumentAnimations = value;
            PartChanged();
        }
    }

    /// <summary>
    /// The clock time (seconds) the shape draws the document's own animations at once it is set
    /// (or kept by <see cref="BindDocumentAnimations"/>): setting it takes the clock from the
    /// session, and the same time always draws the same picture. Until it is set the shape follows
    /// the session's time when a session draws it. 0 by default.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not finite.</exception>
    public double Time
    {
        get => _time;
        set
        {
            if (!Double.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            bool taken = _clockTaken;
            _clockTaken = true;
            if (_time == value && taken) { return; }
            _time = value;
            if (!taken) { PartChanged(); }
            OnClockChanged();
        }
    }

    /// <summary>
    /// Seconds subtracted from <see cref="Time"/> before the document's own animations are
    /// evaluated: the document's time 0 is this clock time. Default 0.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not finite.</exception>
    public double DocumentTimeOffset
    {
        get => _documentTimeOffset;
        set
        {
            if (!Double.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_documentTimeOffset == value) { return; }
            _documentTimeOffset = value;
            OnClockChanged();
        }
    }

    /// <summary>
    /// The playback speed of the document's own animations: document time = (<see cref="Time"/> -
    /// <see cref="DocumentTimeOffset"/>) x this. Default 1; 2 plays twice as fast, 0 holds the
    /// document at its time 0, a negative speed plays backwards.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not finite.</exception>
    public double DocumentTimeScale
    {
        get => _documentTimeScale;
        set
        {
            if (!Double.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (_documentTimeScale == value) { return; }
            _documentTimeScale = value;
            OnClockChanged();
        }
    }

    /// <summary>
    /// Loops the document's own animations over their duration (<see cref="DrawingSvg.AnimationDuration"/>)
    /// when it is finite and positive: the document time wraps to 0 at its end. Default <c>false</c>.
    /// A document whose animations repeat by themselves needs no loop.
    /// </summary>
    public bool LoopDocumentAnimations
    {
        get => _loopDocumentAnimations;
        set
        {
            if (_loopDocumentAnimations == value) { return; }
            _loopDocumentAnimations = value;
            OnClockChanged();
        }
    }

    /// <summary>
    /// Holds the document's own animations at this DOCUMENT time whatever <see cref="Time"/> is
    /// (paused, or shown at a chosen moment); <c>null</c> (the default) follows the clock.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the value is not finite.</exception>
    public double? DocumentTimeHold
    {
        get => _documentTimeHold;
        set
        {
            if (value.HasValue && !Double.IsFinite(value.Value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
            if (Nullable.Equals(_documentTimeHold, value)) { return; }
            _documentTimeHold = value;
            OnClockChanged();
        }
    }

    /// <summary>
    /// The document time the document's own animations are drawn at for a clock time: the
    /// <see cref="DocumentTimeHold"/> when set, otherwise (clock time - <see cref="DocumentTimeOffset"/>)
    /// x <see cref="DocumentTimeScale"/>, wrapped over the duration when <see cref="LoopDocumentAnimations"/>
    /// is on.
    /// </summary>
    /// <param name="time">The clock time, seconds.</param>
    /// <returns>The document time, seconds.</returns>
    public double GetDocumentTime(double time)
    {
        if (_documentTimeHold.HasValue) { return _documentTimeHold.Value; }
        double t = (time - _documentTimeOffset) * _documentTimeScale;
        if (_loopDocumentAnimations && Svg.AnimationDuration is double d && d > 0.0 && Double.IsFinite(t))
        {
            t %= d;
            if (t < 0.0) { t += d; }
        }
        return t;
    }

    /// <summary>
    /// Plays the document's own animations with the session's clock: switches
    /// <see cref="PlayDocumentAnimations"/> on and binds <see cref="Time"/> to every time the
    /// bindings are applied (the session's time). A document without animations draws as loaded.
    /// </summary>
    /// <param name="animations">The bindings to add to (usually <c>session.Animations</c>).</param>
    /// <returns>The binding.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="animations"/> is null.</exception>
    public AnimationBinding BindDocumentAnimations(DrawingAnimations animations)
    {
        if (animations == null) { throw new ArgumentNullException(nameof(animations)); }
        PlayDocumentAnimations = true;
        return animations.Bind(seconds => Time = Double.IsFinite(seconds) ? seconds : 0.0);
    }

    //A change of the clock redraws the shape only when the animated values it draws change
    private void OnClockChanged()
    {
        if (!_playDocumentAnimations || !Svg.HasAnimations || !_clockTaken) { return; }
        string key = Svg.FrameKeyAt(GetDocumentTime(_time));
        if (String.Equals(key, Volatile.Read(ref _frameKey), StringComparison.Ordinal)) { return; }
        Volatile.Write(ref _frameKey, key);
        PartChanged();
    }

    //True when the shape follows the session's clock (playing, its own clock never taken)
    private bool FollowsSession => _playDocumentAnimations && !_clockTaken && Svg.HasAnimations;

    //The clock time the document's own animations are drawn at: the shape's own (Time, set or
    //  bound); else the renderer's while a session draws it (or the session's last time for a
    //  query); else - outside a session - Time when playing was asked for explicitly. False: the
    //  document as loaded
    private bool TryGetClock(bool query, out double clock)
    {
        clock = 0.0;
        if (!_playDocumentAnimations || !Svg.HasAnimations) { return false; }
        if (_clockTaken)
        {
            clock = _time;
            return true;
        }
        if (!query && RenderClock.TryGetTime(out clock)) { return true; }
        if (query && _sessionTimeKnown)
        {
            clock = _sessionTime;
            return true;
        }
        if (_playSet)
        {
            clock = _time;
            return true;
        }
        clock = 0.0;
        return false;
    }

    //The renderer's caches redraw the shape when its document frame at the render time changes
    internal override long GetRenderStamp(double time)
    {
        if (!FollowsSession) { return Stamp; }
        string key = Svg.FrameKeyAt(GetDocumentTime(time));
        return (long)MixStamp((ulong)Stamp, (ulong)StringComparer.Ordinal.GetHashCode(key) ^ ((ulong)key.Length << 32));
    }

    //The session's time, for queries (part bounds) made between renders
    internal override void OnSessionTime(double seconds)
    {
        _sessionTime = seconds;
        _sessionTimeKnown = true;
    }

    //The document rectangle that is fitted: the usable source, else the document's box
    private RectangleF FittedSource
    {
        get
        {
            RectangleF? s = _source;
            if (s.HasValue)
            {
                RectangleF r = s.Value;
                if (Single.IsFinite(r.X) && Single.IsFinite(r.Y) && Single.IsFinite(r.Width) && Single.IsFinite(r.Height)
                    && r.Width > 0f && r.Height > 0f)
                {
                    return r;
                }
            }
            return DocumentBounds;
        }
    }

    /// <summary>The parts whose overrides have been asked for (by <see cref="GetPart(string)"/> or a binding), in that order.</summary>
    public IReadOnlyList<DrawingSvgPart> Parts
    {
        get
        {
            lock (_locker) { return _partList.ToArray(); }
        }
    }

    /// <summary>Every element id in the compiled document, in document order (each once).</summary>
    /// <returns>The ids.</returns>
    public IReadOnlyList<string> GetPartIds()
    {
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        SvgSceneDocument scene = Svg.SceneDocument;
        if (scene == null) { return ids; }
        foreach (SvgSceneNode node in scene.Traverse())
        {
            if (!String.IsNullOrWhiteSpace(node.ElementId) && seen.Add(node.ElementId)) { ids.Add(node.ElementId); }
        }
        return ids;
    }

    /// <summary>Indicates whether the compiled document has an element with an id.</summary>
    /// <param name="id">The id.</param>
    /// <returns><c>true</c> when it is a part.</returns>
    public bool HasPart(string id) => id != null && Svg.SceneDocument != null && FindNodes(id).Count > 0;

    /// <summary>The overrides of the part with an id - created (with every value at its default) the first time it is asked for.</summary>
    /// <param name="id">The element id.</param>
    /// <returns>The part.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="id"/> is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the document has no element with that id.</exception>
    public DrawingSvgPart GetPart(string id)
    {
        if (id == null) { throw new ArgumentNullException(nameof(id)); }
        lock (_locker)
        {
            if (_parts.TryGetValue(id, out DrawingSvgPart part)) { return part; }
            List<SvgSceneNode> nodes = FindNodes(id);
            if (nodes.Count == 0) { throw new ArgumentException($"The document has no element with the id '{id}'.", nameof(id)); }
            SKRect union = nodes[0].TransformedBounds;
            for (int i = 1; i < nodes.Count; i++) { union = Union(union, nodes[i].TransformedBounds); }
            DrawingSvgNode wrapper = null;
            Svg.Scene?.TryGetNodeById(id, out wrapper);
            part = new DrawingSvgPart(this, id, new RectangleF(union.Left, union.Top, union.Width, union.Height), wrapper);
            _parts[id] = part;
            _partList.Add(part);
            return part;
        }
    }

    /// <summary>Puts every part's overrides back to their defaults.</summary>
    public void ResetParts()
    {
        foreach (DrawingSvgPart part in Parts) { part.Reset(); }
    }

    /// <summary>
    /// Where a part is drawn now - every node with the id, through its own and its ancestors'
    /// overrides and the fit - as a box in calibrated units (the axis-aligned box of the moved
    /// document box, so a turned part's box covers more than its ink).
    /// </summary>
    /// <param name="id">The element id.</param>
    /// <returns>The box; or <c>null</c> when the document has no such element.</returns>
    public RectangleF? GetPartBounds(string id)
    {
        if (id == null) { return null; }
        List<SvgSceneNode> nodes = FindNodes(id);
        if (nodes.Count == 0) { return null; }
        Dictionary<string, SvgPartState> states = Snapshot();
        Matrix3x2 fit = FitMatrix();
        RectangleF? result = null;
        lock (Svg.RenderLock)
        {
            //While the document's own animation plays, the part is where its animated frame puts it
            List<SvgSceneNode> animated = TryGetClock(true, out double clock) ? Svg.FindAnimatedNodes(GetDocumentTime(clock), id) : null;
            foreach (SvgSceneNode node in animated != null && animated.Count > 0 ? animated : nodes)
            {
                SKRect b = node.TransformedBounds;
                Matrix3x2 m = SvgPartRenderer.GetDocumentMatrix(node, states) * fit;
                RectangleF mapped = DrawingTransform.TransformBounds(new RectangleF(b.Left, b.Top, b.Width, b.Height), m);
                result = result.HasValue ? UnionF(result.Value, mapped) : mapped;
            }
        }
        return result;
    }

    /// <summary>Maps a point in the document's coordinates to calibrated units, through the fit.</summary>
    /// <param name="documentPoint">The point, document units.</param>
    /// <returns>The point, calibrated units.</returns>
    public PointF MapToCalibrated(PointF documentPoint)
    {
        Fit(out float sx, out float sy, out float dx, out float dy);
        RectangleF doc = FittedSource;
        return new PointF(dx + ((documentPoint.X - doc.X) * sx), dy + ((documentPoint.Y - doc.Y) * sy));
    }

    //Document units -> calibrated units (the fit, as a row-vector matrix)
    private Matrix3x2 FitMatrix()
    {
        Fit(out float sx, out float sy, out float dx, out float dy);
        RectangleF doc = FittedSource;
        return new Matrix3x2(sx, 0f, 0f, sy, dx - (doc.X * sx), dy - (doc.Y * sy));
    }

    /// <summary>
    /// Binds a float track to a part: <see cref="AnimatedProperty.Rotation"/>,
    /// <see cref="AnimatedProperty.Scale"/> (both axes), <see cref="AnimatedProperty.ScaleX"/>,
    /// <see cref="AnimatedProperty.ScaleY"/>, <see cref="AnimatedProperty.Opacity"/>,
    /// <see cref="AnimatedProperty.TrimStart"/> or <see cref="AnimatedProperty.TrimEnd"/> (fractions and
    /// opacity clamped to 0..1). Applied with the session's other bindings whenever its time is set.
    /// </summary>
    /// <param name="animations">The bindings to add to (usually <c>session.Animations</c>).</param>
    /// <param name="id">The part's element id.</param>
    /// <param name="property">The property.</param>
    /// <param name="track">The track.</param>
    /// <returns>The binding.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the id is unknown or the property does not take a float track.</exception>
    public AnimationBinding BindPart(DrawingAnimations animations, string id, AnimatedProperty property, KeyframeTrack<float> track)
    {
        if (animations == null) { throw new ArgumentNullException(nameof(animations)); }
        if (track == null) { throw new ArgumentNullException(nameof(track)); }
        DrawingSvgPart part = GetPart(id);
        Action<float> apply = property switch
        {
            AnimatedProperty.Rotation => v => part.Rotation = Finite(v),
            AnimatedProperty.Scale => v =>
            {
                part.ScaleX = Finite(v, 1f);
                part.ScaleY = Finite(v, 1f);
            },
            AnimatedProperty.ScaleX => v => part.ScaleX = Finite(v, 1f),
            AnimatedProperty.ScaleY => v => part.ScaleY = Finite(v, 1f),
            AnimatedProperty.Opacity => v => part.Opacity = Unit(v),
            AnimatedProperty.TrimStart => v => part.TrimStart = Unit(v),
            AnimatedProperty.TrimEnd => v => part.TrimEnd = Unit(v),
            _ => throw new ArgumentException($"{property} cannot be driven by a float track on an SVG part.", nameof(property)),
        };
        return animations.Bind(track, apply);
    }

    /// <summary>
    /// Binds a point track to a part: <see cref="AnimatedProperty.Position"/> (its translation, document
    /// units), <see cref="AnimatedProperty.Anchor"/> (its pivot) or <see cref="AnimatedProperty.Scale"/>
    /// (X and Y).
    /// </summary>
    /// <param name="animations">The bindings to add to (usually <c>session.Animations</c>).</param>
    /// <param name="id">The part's element id.</param>
    /// <param name="property">The property.</param>
    /// <param name="track">The track.</param>
    /// <returns>The binding.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when the id is unknown or the property does not take a point track.</exception>
    public AnimationBinding BindPart(DrawingAnimations animations, string id, AnimatedProperty property, KeyframeTrack<PointF> track)
    {
        if (animations == null) { throw new ArgumentNullException(nameof(animations)); }
        if (track == null) { throw new ArgumentNullException(nameof(track)); }
        DrawingSvgPart part = GetPart(id);
        Action<PointF> apply = property switch
        {
            AnimatedProperty.Position => v => part.Translation = new PointF(Finite(v.X), Finite(v.Y)),
            AnimatedProperty.Anchor => v => part.Pivot = new PointF(Finite(v.X), Finite(v.Y)),
            AnimatedProperty.Scale => v =>
            {
                part.ScaleX = Finite(v.X, 1f);
                part.ScaleY = Finite(v.Y, 1f);
            },
            _ => throw new ArgumentException($"{property} cannot be driven by a point track on an SVG part.", nameof(property)),
        };
        return animations.Bind(track, apply);
    }

    /// <summary>The box the document is drawn in, calibrated units: the fitted document box (for <see cref="DrawingSvgAspect.Slice"/>, the destination it is clipped to).</summary>
    /// <returns>The bounds.</returns>
    public override RectangleF? GetBounds()
    {
        if (Aspect == DrawingSvgAspect.Slice) { return Destination; }
        return ContentBounds;
    }

    /// <summary>The drawn box (<see cref="GetBounds"/>) as a rectangle path.</summary>
    /// <returns>The outline.</returns>
    public override PathGeometry GetOutline()
    {
        RectangleF bounds = GetBounds().Value;
        return PathGeometry.Rectangle(bounds);
    }

    /// <summary>The area the picture covers: its whole drawn box (the document's own transparency is not looked at).</summary>
    /// <param name="tolerance">Not used.</param>
    /// <returns>One geometry.</returns>
    public override IReadOnlyList<PathGeometry> GetCoverageAreas(float tolerance) => new[] { GetOutline() };

    /// <inheritdoc />
    public override void Draw(DrawingCanvas canvas, DrawingColor color)
    {
        //Under a render-time look (line, flat) the document is repainted; with the effects switch
        //  off its filters are left out
        SceneLook look = SceneLook.Current;
        SvgLook svgLook = look != null && look.ChangesPaint ? new SvgLook(look.Paint.Kind, look.Paint.LinePaint) : null;
        bool effectsOff = SceneLook.EffectsOff;
        DrawingPicture picture = GetPicture(svgLook, effectsOff);
        RectangleF doc = FittedSource;
        if (picture == null || doc.Width <= 0f || doc.Height <= 0f) { return; }
        Fit(out float sx, out float sy, out float dx, out float dy);
        canvas.Save();
        if (Aspect == DrawingSvgAspect.Slice)
        {
            canvas.ClipRect(new DrawingRect(Destination.Left, Destination.Top, Destination.Right, Destination.Bottom));
        }
        else if (_clipToDocument)
        {
            canvas.ClipRect(new DrawingRect(dx, dy, dx + (doc.Width * sx), dy + (doc.Height * sy)));
        }
        canvas.Translate(dx, dy);
        canvas.Scale(sx, sy);
        canvas.Translate(-doc.X, -doc.Y);
        DrawingSvg.DrawRecorded(canvas, picture);
        canvas.Restore();
        Svg.NotifyRendered();
    }

    internal void PartChanged()
    {
        Interlocked.Increment(ref _version);
        MarkChanged();
    }

    //The warnings of the document, one line each ("SVG document: Kind: message"), for the session's reports
    internal override IReadOnlyList<string> GetDocumentReports()
    {
        var lines = new List<string>();
        foreach (DrawingSvgWarning warning in Svg.Warnings) { lines.Add("SVG document: " + warning.Kind + ": " + warning.Message); }
        return lines;
    }

    //The loaded picture when nothing changes it; otherwise the scene re-recorded - with the part
    //  overrides, the document's own animation frame, the opted-in static additions and the look
    private DrawingPicture GetPicture(SvgLook look, bool effectsOff)
    {
        lock (_locker)
        {
            int version = Volatile.Read(ref _version);
            int load = Svg.LoadVersion;
            bool playing = TryGetClock(false, out double clock);
            double documentTime = playing ? GetDocumentTime(clock) : 0.0;
            string frameKey = playing ? Svg.FrameKeyAt(documentTime) : String.Empty;
            (SvgLook, bool) cacheKey = (look, effectsOff);
            if (_pictures.TryGetValue(cacheKey, out CachedPicture cached) && cached.Picture != null && cached.Version == version
                && cached.Load == load && String.Equals(cached.FrameKey, frameKey, StringComparison.Ordinal))
            {
                return cached.Picture;
            }
            Dictionary<string, SvgPartState> states = SnapshotLocked();
            DrawingPicture picture = null;
            bool recorded = false;
            lock (Svg.RenderLock)
            {
                SvgRecordOptions options = Svg.CreateRecordOptions(FitMatrix(), look, effectsOff);
                if (frameKey.Length > 0)
                {
                    recorded = Svg.TryRecordFrame(documentTime, states, options, out picture, out _);
                }
                if (!recorded)
                {
                    bool plain = states.Count == 0 && look == null && !effectsOff && !Svg.HasNonScalingStrokes;
                    if (plain)
                    {
                        picture = Svg.Picture;
                    }
                    else if (!Svg.TryRecordWithOverrides(states, options, out picture))
                    {
                        return Svg.Picture;
                    }
                }
            }
            _pictures[cacheKey] = new CachedPicture { Version = version, Load = load, FrameKey = frameKey, Picture = picture };
            return picture;
        }
    }

    private Dictionary<string, SvgPartState> Snapshot()
    {
        lock (_locker) { return SnapshotLocked(); }
    }

    private Dictionary<string, SvgPartState> SnapshotLocked()
    {
        var states = new Dictionary<string, SvgPartState>(StringComparer.Ordinal);
        foreach (DrawingSvgPart part in _partList)
        {
            if (part.HasOverrides) { states[part.Id] = part.Snapshot(); }
        }
        return states;
    }

    private List<SvgSceneNode> FindNodes(string id)
    {
        var nodes = new List<SvgSceneNode>();
        SvgSceneDocument scene = Svg.SceneDocument;
        if (scene == null) { return nodes; }
        foreach (SvgSceneNode node in scene.Traverse())
        {
            if (String.Equals(node.ElementId, id, StringComparison.Ordinal)) { nodes.Add(node); }
        }
        return nodes;
    }

    //Document units -> calibrated units: scale (sx, sy), then the document's top-left lands at (dx, dy)
    private void Fit(out float sx, out float sy, out float dx, out float dy)
    {
        RectangleF doc = FittedSource;
        RectangleF dest = Destination;
        if (doc.Width <= 0f || doc.Height <= 0f)
        {
            sx = sy = 1f;
            dx = dest.X;
            dy = dest.Y;
            return;
        }
        switch (Aspect)
        {
            case DrawingSvgAspect.Stretch:
                sx = dest.Width / doc.Width;
                sy = dest.Height / doc.Height;
                break;
            case DrawingSvgAspect.None:
                sx = sy = 1f;
                dx = dest.X;
                dy = dest.Y;
                return;
            case DrawingSvgAspect.Slice:
                sx = sy = Math.Max(dest.Width / doc.Width, dest.Height / doc.Height);
                break;
            default:
                sx = sy = Math.Min(dest.Width / doc.Width, dest.Height / doc.Height);
                break;
        }
        dx = dest.X + ((dest.Width - (doc.Width * sx)) / 2f);
        dy = dest.Y + ((dest.Height - (doc.Height * sy)) / 2f);
    }

    private static float Finite(float value, float fallback = 0f) => Single.IsFinite(value) ? value : fallback;

    private static float Unit(float value) => Single.IsNaN(value) ? 0f : Math.Clamp(value, 0f, 1f);

    private static SKRect Union(SKRect a, SKRect b)
        => new SKRect(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    private static RectangleF UnionF(RectangleF a, RectangleF b)
    {
        float left = Math.Min(a.Left, b.Left), top = Math.Min(a.Top, b.Top);
        return new RectangleF(left, top, Math.Max(a.Right, b.Right) - left, Math.Max(a.Bottom, b.Bottom) - top);
    }
}
