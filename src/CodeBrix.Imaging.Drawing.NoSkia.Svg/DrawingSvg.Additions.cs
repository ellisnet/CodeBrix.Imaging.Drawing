using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
#if NOSKIA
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

//The document's own animation (SMIL and the CSS subset), the document's box and what it draws,
//  and the opted-in static additions - shared source, compiled into both packages
public sealed partial class DrawingSvg
{
    //Above this many cached pictures the converter of animation frames is replaced
    private const int FrameCacheLimit = 4096;

    private SvgDocumentAnimation _animation;
    private SvgRecordOptions _staticOptions;
    private SKPicture _shimPicture;
    private bool _drawnBoundsKnown;
    private RectangleF? _drawnBounds;

    /// <summary>
    /// The prefix of the ids the loader gives to elements without one that it must address (the
    /// targets of the document's own animations, and with <see cref="Features"/> the elements the
    /// static additions apply to). Never write ids with this prefix in a document.
    /// </summary>
    public const string SyntheticIdPrefix = SvgAnimationReader.SyntheticIdPrefix;

    /// <summary>
    /// The static features that change how an existing document draws, switched on by the
    /// consumer: <see cref="DrawingSvgFeatures.MixBlendModes"/> and
    /// <see cref="DrawingSvgFeatures.NonScalingStrokes"/>. Default
    /// <see cref="DrawingSvgFeatures.None"/> (such properties are ignored, as always). Set this
    /// BEFORE loading: the document is compiled once, when it is loaded. With any feature on, the
    /// elements it applies to that have no id are given one (<see cref="SyntheticIdPrefix"/>), so
    /// they are parts too.
    /// </summary>
    public DrawingSvgFeatures Features { get; set; }

    /// <summary>
    /// Indicates whether the loaded document animates itself - SMIL (<c>animate</c>, <c>set</c>,
    /// <c>animateTransform</c>, <c>animateMotion</c>) or CSS <c>@keyframes</c> animations that are
    /// played. A <see cref="DrawingSvgShape"/> plays them only when asked
    /// (<see cref="DrawingSvgShape.PlayDocumentAnimations"/>); <see cref="Picture"/> is always the
    /// document as loaded (its static state).
    /// </summary>
    public bool HasAnimations => _animation != null;

    /// <summary>
    /// The document time (seconds) by which every one of its own animations has reached its
    /// final state - frozen or removed; <c>null</c> when one never does (an indefinite repeat, an
    /// infinite CSS iteration count, a syncbase chain that keeps going) and 0 for a document
    /// without animations.
    /// </summary>
    public double? AnimationDuration => _animation == null ? 0.0 : _animation.Duration;

    /// <summary>The number of SMIL animation elements that are played.</summary>
    public int SmilAnimationCount => _animation?.Animations.Smil.Count ?? 0;

    /// <summary>The number of CSS animations that are played (one per element and animation name).</summary>
    public int CssAnimationCount => _animation?.Animations.Css.Count ?? 0;

    /// <summary>
    /// Evaluates the document's own animations at a document time - what each animated element
    /// shows then, as overrides of its attributes. Nothing reads a clock: the caller passes the
    /// time (from a session, a timeline, a slider), and the same time always gives the same frame.
    /// </summary>
    /// <param name="time">The document time, seconds (0 = the document's begin).</param>
    /// <returns>The frame; with no parts when the document does not animate itself.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="time"/> is not finite.</exception>
    public DrawingSvgAnimationFrame EvaluateAnimations(double time)
    {
        if (!Double.IsFinite(time)) { throw new ArgumentOutOfRangeException(nameof(time)); }
        var parts = new Dictionary<string, DrawingSvgPartOverride>(StringComparer.Ordinal);
        SvgDocumentAnimation animation = _animation;
        if (animation != null)
        {
            foreach (KeyValuePair<string, SvgPartAnimationState> kv in animation.Animations.Evaluate(time, animation.Info))
            {
                SvgPartAnimationState o = kv.Value;
                parts[kv.Key] = new DrawingSvgPartOverride
                {
                    Transform = o.Transform?.ToMatrix(),
                    Motion = o.Motion?.ToMatrix(),
                    Opacity = o.Opacity,
                    HasFill = o.HasFill,
                    Fill = o.Fill,
                    FillOpacity = o.FillOpacity,
                    HasStroke = o.HasStroke,
                    Stroke = o.Stroke,
                    StrokeOpacity = o.StrokeOpacity,
                    StrokeWidth = o.StrokeWidth,
                    StrokeDashOffset = o.StrokeDashOffset,
                    HasStrokeDashArray = o.HasDashArray,
                    StrokeDashArray = o.StrokeDashArray,
                    Visible = o.Visible,
                    Visibility = o.Visibility,
                };
            }
        }
        return new DrawingSvgAnimationFrame(time, parts);
    }

    /// <summary>
    /// Indicates whether the document's root fixes its box itself: a viewBox with a positive
    /// width and height, or a width and a height that are both lengths other than percentages.
    /// When it does not, its box was taken from what it draws, so a drawing at negative
    /// coordinates can lie outside <see cref="Bounds"/>; <see cref="NaturalSource"/> is then the
    /// rectangle to show it by.
    /// </summary>
    public bool DeclaresSize { get; private set; }

    /// <summary>
    /// The box of what the document DRAWS as loaded (without its own animations or part
    /// overrides), in document coordinates: fills by their geometry (a fill with no area draws
    /// nothing), strokes by their outline (width, caps, joins, dashes), images by their box, text
    /// by its glyph outlines; kept inside the clips around them (by their boxes, so the result can
    /// be a little larger than the ink, never smaller), grown by a blur's reach (three standard
    /// deviations), mask content left out. <c>null</c> before a load or when nothing is drawn. It can
    /// lie outside <see cref="Bounds"/> (art that bleeds past the document's edge). Worked out once.
    /// </summary>
    public RectangleF? DrawnBounds
    {
        get
        {
            lock (RenderLock)
            {
                if (!_drawnBoundsKnown && _shimPicture != null)
                {
                    _drawnBounds = SvgDrawnBounds.Measure(_shimPicture, _assetLoader);
                    _drawnBoundsKnown = true;
                }
                return _drawnBounds;
            }
        }
    }

    /// <summary>
    /// The rectangle of the document to show it by when it does NOT declare its size
    /// (<see cref="DeclaresSize"/>): its <see cref="DrawnBounds"/> joined with the origin (0, 0) - a
    /// drawing at negative coordinates is pulled whole into view, one around the origin is kept
    /// whole, one offset to the positive side stays where the document puts it. <c>null</c> when the
    /// document declares its size (its own box is the one to show) or draws nothing. Hand it to a
    /// shape: <c>shape.Source = svg.NaturalSource;</c>.
    /// </summary>
    public RectangleF? NaturalSource
    {
        get
        {
            if (DeclaresSize) { return null; }
            RectangleF? drawn = DrawnBounds;
            if (!drawn.HasValue) { return null; }
            RectangleF b = drawn.Value;
            float x0 = Math.Min(b.Left, 0f), y0 = Math.Min(b.Top, 0f);
            float x1 = Math.Max(b.Right, 0f), y1 = Math.Max(b.Bottom, 0f);
            return new RectangleF(x0, y0, x1 - x0, y1 - y0);
        }
    }

    /// <summary>
    /// The rectangle a picture of the whole document shows: <see cref="NaturalSource"/> when there
    /// is one, otherwise <see cref="Bounds"/>. Its width and height give the aspect of a picture the
    /// document is drawn into.
    /// </summary>
    public RectangleF NaturalBounds
    {
        get
        {
            RectangleF? natural = NaturalSource;
            if (natural.HasValue) { return natural.Value; }
            DrawingRect b = Bounds;
            return new RectangleF(b.Left, b.Top, b.Width, b.Height);
        }
    }

    //The scene a frame of the document's own animation draws, re-recorded with part overrides and
    //  record options; false when the document does not animate itself or nothing is animated at
    //  that time (the caller then draws the static state). `key` identifies what was drawn (the
    //  animated attribute values), so a caller can tell an unchanged frame. Call under RenderLock.
    internal bool TryRecordFrame(double documentTime, IReadOnlyDictionary<string, SvgPartState> states, SvgRecordOptions options,
        out DrawingPicture picture, out string key)
    {
        picture = null;
        key = null;
        SvgDocumentAnimation animation = _animation;
        if (animation == null || !Double.IsFinite(documentTime)) { return false; }
        Dictionary<string, Dictionary<string, string>> attributes = animation.ToAttributes(animation.Animations.Evaluate(documentTime, animation.Info));
        if (attributes.Count == 0) { return false; }
        key = FrameKey(attributes);
        animation.Apply(attributes);
        var transient = new HashSet<SKPicture>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        SKPicture recorded = SvgPartRenderer.Record(animation.Scene, states ?? EmptyStates, transient, options, _assetLoader);
        picture = ConvertFrame(recorded, transient);
        return picture != null;
    }

    //The animated values of a frame at a time as one string ("" when nothing is animated then)
    internal string FrameKeyAt(double documentTime)
    {
        SvgDocumentAnimation animation = _animation;
        if (animation == null || !Double.IsFinite(documentTime)) { return String.Empty; }
        return FrameKey(animation.ToAttributes(animation.Animations.Evaluate(documentTime, animation.Info)));
    }

    //Where the nodes with an id are in the animated scene at a time (null: not animated then)
    internal List<SvgSceneNode> FindAnimatedNodes(double documentTime, string id)
    {
        SvgDocumentAnimation animation = _animation;
        if (animation == null) { return null; }
        Dictionary<string, Dictionary<string, string>> attributes = animation.ToAttributes(animation.Animations.Evaluate(documentTime, animation.Info));
        if (attributes.Count == 0) { return null; }
        animation.Apply(attributes);
        var nodes = new List<SvgSceneNode>();
        foreach (SvgSceneNode node in animation.Scene.Traverse())
        {
            if (String.Equals(node.ElementId, id, StringComparison.Ordinal)) { nodes.Add(node); }
        }
        return nodes;
    }

    //Test hooks: compile every frame from scratch (to compare with the incremental path), and how
    //  many full recompiles the incremental path fell back to
    internal bool AnimationIncremental
    {
        get => _animation?.Incremental ?? true;
        set
        {
            if (_animation != null) { _animation.Incremental = value; }
        }
    }

    internal int AnimationFullRecompileCount => _animation?.FullRecompileCount ?? 0;

    private static string FrameKey(Dictionary<string, Dictionary<string, string>> attributes)
    {
        var text = new StringBuilder();
        foreach (KeyValuePair<string, Dictionary<string, string>> element in attributes.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            text.Append(element.Key).Append('{');
            foreach (KeyValuePair<string, string> a in element.Value.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                text.Append(a.Key).Append('=').Append(a.Value).Append(';');
            }
            text.Append('}');
        }
        return text.ToString();
    }
}
