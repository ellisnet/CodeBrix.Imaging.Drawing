using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// A loaded document's own animations and the machinery that draws them. The animations are
// evaluated (SvgAnimations, the reference evaluator's port) into per-element values, which are
// written as attributes onto a SECOND parse of the document (the prepared markup, so elements
// without an id can be addressed) and compiled by the vendored scene compiler - incrementally:
// only the elements whose values changed since the previous frame are recompiled
// (SvgSceneDocument.ApplyMutation), with a full recompile as the fallback. Inherited properties
// therefore behave exactly as the compiler resolves them in a static document (an animated fill
// on a group reaches the children that do not set their own). The loaded document, its scene
// and its picture are never touched. Call everything that touches the scene under the owning
// DrawingSvg's RenderLock.
// </summary>
internal sealed class SvgDocumentAnimation
{
    private readonly SvgDocument _document;
    private readonly ImagingSvgAssetLoader _assetLoader;
    private readonly Dictionary<string, Dictionary<string, string>> _applied = new(StringComparer.Ordinal);
    //The document's own value of each overridden attribute, captured before the first override and
    //  put back exactly (the typed value, its absence, and any backing-field geometry) when the
    //  animation stops writing it
    private readonly Dictionary<(string Id, string Attribute), SvgAttributeSnapshot> _originals = new();
    private double? _duration;
    private bool _durationKnown;

    private SvgDocumentAnimation(SvgDocument document, SvgSceneDocument scene, ImagingSvgAssetLoader assetLoader)
    {
        _document = document;
        Scene = scene;
        _assetLoader = assetLoader;
    }

    public SvgAnimations Animations { get; } = new SvgAnimations();

    public SvgAnimationSceneInfo Info { get; } = new SvgAnimationSceneInfo();

    // The animated scene, as of the last applied frame
    public SvgSceneDocument Scene { get; private set; }

    // The number of full recompiles so far (the incremental path's fallback; for tests)
    public int FullRecompileCount { get; private set; }

    // When false every frame is compiled from scratch (tests compare the two paths)
    public bool Incremental { get; set; } = true;

    // The attribute values the last applied frame set (element id -> attribute -> text)
    public IReadOnlyDictionary<string, Dictionary<string, string>> Applied => _applied;

    // The time at which every animation has reached its final state; null when one never does
    public double? Duration
    {
        get
        {
            if (!_durationKnown)
            {
                _duration = Animations.Duration();
                _durationKnown = true;
            }
            return _duration;
        }
    }

    // Builds the animations of a document read by SvgAnimationReader; null when none is played.
    //   `document` is a fresh parse of reading.PreparedMarkup (never the loaded document)
    public static SvgDocumentAnimation Create(SvgDocumentReading reading, SvgDocument document, ImagingSvgAssetLoader assetLoader,
        Action<DrawingSvgWarningKind, string> warn)
    {
        if (reading == null || !reading.HasAnimations || document == null) { return null; }
        if (!SvgSceneRuntime.TryCompile(document, assetLoader, DrawAttributes.None, out SvgSceneDocument scene) || scene == null)
        {
            warn(DrawingSvgWarningKind.AnimationIgnored, "The document's animations are not played: the animated copy of the document could not be compiled.");
            return null;
        }
        var animation = new SvgDocumentAnimation(document, scene, assetLoader);
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (SvgSceneNode node in scene.Traverse())
        {
            if (!String.IsNullOrEmpty(node.ElementId)) { drawn.Add(node.ElementId); }
        }

        foreach (SmilAnimation a in reading.Smil)
        {
            if (!reading.Ids.TryGetValue(a.Target, out string id) || !drawn.Contains(id))
            {
                string shown = id == null || id.StartsWith(SvgAnimationReader.SyntheticIdPrefix, StringComparison.Ordinal) ? "an element without an id" : id;
                warn(DrawingSvgWarningKind.AnimationIgnored,
                    $"An <{a.Element}> targets '{shown}', which is not drawn (inside <defs> and never used, display:none, or the root <svg>): ignored.");
                continue;
            }
            if (a.IgnoredTimes.Count > 0)
            {
                warn(DrawingSvgWarningKind.AnimationIgnored,
                    $"An <{a.Element}> on '{id}' has begin / end entries that are not time-based ({String.Join("; ", a.IgnoredTimes)}): they are ignored, the time-based ones are played.");
            }
            if (a.Calc == SmilCalcMode.Linear && a.MotionPath != null && a.KeyTimes == null)
            {
                warn(DrawingSvgWarningKind.AnimationApproximated,
                    "animateMotion along a path with calcMode=\"linear\" and no keyPoints is played paced (an even speed along the path).");
            }
            animation.Animations.Smil.Add((id, a));
            animation.Describe(id, a.Target);
        }
        foreach ((XElement node, Dictionary<string, string> decls) in reading.CssTargets)
        {
            if (!reading.Ids.TryGetValue(node, out string id) || !drawn.Contains(id))
            {
                warn(DrawingSvgWarningKind.AnimationIgnored, $"A CSS animation targets '{id ?? "an element without an id"}', which is not drawn: ignored.");
                continue;
            }
            List<CssAnimation> list = CssAnimation.ElementAnimations(id, decls, reading.Sheet, warn);
            if (list.Count == 0) { continue; }
            animation.Animations.Css.AddRange(list);
            animation.Describe(id, node);
        }
        if (animation.Animations.IsEmpty) { return null; }

        //The viewBox (its width and height when it has none), for transform-origin
        SvgViewBox viewBox = document.ViewBox;
        if (viewBox.Width > 0 && viewBox.Height > 0)
        {
            animation.Info.ViewBoxX = viewBox.MinX;
            animation.Info.ViewBoxY = viewBox.MinY;
            animation.Info.ViewBoxWidth = viewBox.Width;
            animation.Info.ViewBoxHeight = viewBox.Height;
        }
        else
        {
            SKRect cull = scene.CullRect;
            animation.Info.ViewBoxWidth = cull.Right;
            animation.Info.ViewBoxHeight = cull.Bottom;
        }
        return animation;
    }

    // Records what the evaluator needs about one animated element: its transform attribute as
    //   written, its static values and its box
    private void Describe(string id, XElement node)
    {
        if (Info.Bases.ContainsKey(id)) { return; }
        Info.TransformAttributes[id] = SvgAffine.ParseTransformList((string)node.Attribute("transform")) ?? SvgAffine.Identity;
        SvgElement element = _document.GetElementById(id);
        Info.Bases[id] = BaseOf(element);
        foreach (SvgSceneNode n in Scene.Traverse())
        {
            if (!String.Equals(n.ElementId, id, StringComparison.Ordinal)) { continue; }
            //The reference's fill box: the loaded box mapped back through the node's absolute
            //  transform and forward through its own transform attribute
            SvgAffine abs = SvgAffine.FromMatrix(ShimPathConverter.ToMatrix(n.TotalTransform));
            SKRect b = n.TransformedBounds;
            if (Math.Abs(abs.Determinant) >= 1e-12 && !b.IsEmpty)
            {
                SvgAffine m = abs.Inverse() * Info.TransformAttribute(id);
                Info.FillBoxes[id] = m.TransformRectBox(b.Left, b.Top, b.Right, b.Bottom);
            }
            break;
        }
    }

    // The static values an animation of the element starts from: its own opacity, and the
    //   computed paint of its first shape or text (itself, or the first inside it)
    private static SvgAnimationPartBase BaseOf(SvgElement element)
    {
        var b = new SvgAnimationPartBase();
        if (element is SvgVisualElement visual) { b.Opacity = Math.Clamp(visual.Opacity, 0f, 1f); }
        SvgVisualElement shape = FirstShape(element);
        if (shape == null) { return b; }
        b.Fill = SolidColor(shape.Fill, true);
        b.FillOpacity = Math.Clamp(shape.FillOpacity, 0f, 1f);
        b.Stroke = SolidColor(shape.Stroke, false);
        if (b.Stroke.HasValue)
        {
            b.StrokeOpacity = Math.Clamp(shape.StrokeOpacity, 0f, 1f);
            SvgUnit width = shape.StrokeWidth;
            b.StrokeWidth = width.IsEmpty || width.IsNone ? 1f : width.Value;
            SvgUnit offset = shape.StrokeDashOffset;
            b.StrokeDashOffset = offset.IsEmpty || offset.IsNone ? 0f : offset.Value;
            SvgUnitCollection dashes = shape.StrokeDashArray;
            if (dashes != null && dashes.Count > 0 && !dashes.Any(d => d.IsNone))
            {
                b.StrokeDashArray = dashes.Select(d => d.Value).ToArray();
            }
        }
        return b;
    }

    private static SvgVisualElement FirstShape(SvgElement element)
    {
        if (element == null) { return null; }
        if (element is SvgPathBasedElement || element is SvgTextBase) { return (SvgVisualElement)element; }
        foreach (SvgElement child in element.Children)
        {
            SvgVisualElement found = FirstShape(child);
            if (found != null) { return found; }
        }
        return null;
    }

    private static Color? SolidColor(SvgPaintServer paint, bool isFill)
    {
        if (paint is SvgColorServer server && !ReferenceEquals(paint, SvgPaintServer.None) && !ReferenceEquals(paint, SvgPaintServer.Inherit))
        {
            if (ReferenceEquals(paint, SvgPaintServer.NotSet))
            {
                return isFill ? Color.FromRgba(0, 0, 0, 255) : null;
            }
            SvgColor c = server.ColorValue;
            return Color.FromRgba(c.R, c.G, c.B, 255);
        }
        if (paint == null) { return isFill ? Color.FromRgba(0, 0, 0, 255) : null; }
        return null;
    }

    // The attribute text a frame sets on each element (element id -> attribute -> text)
    public Dictionary<string, Dictionary<string, string>> ToAttributes(Dictionary<string, SvgPartAnimationState> frame)
    {
        var output = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, SvgPartAnimationState> kv in frame)
        {
            SvgPartAnimationState o = kv.Value;
            var a = new Dictionary<string, string>(StringComparer.Ordinal);
            if (o.Transform.HasValue || o.Motion.HasValue)
            {
                SvgAffine own = o.Transform ?? Info.TransformAttribute(kv.Key);
                SvgAffine local = (o.Motion ?? SvgAffine.Identity) * own;
                a["transform"] = local.ToSvgText();
            }
            if (o.Opacity.HasValue) { a["opacity"] = Number(o.Opacity.Value); }
            if (o.HasFill) { a["fill"] = Paint(o.Fill); }
            if (o.FillOpacity.HasValue) { a["fill-opacity"] = Number(o.FillOpacity.Value); }
            if (o.HasStroke) { a["stroke"] = Paint(o.Stroke); }
            if (o.StrokeOpacity.HasValue) { a["stroke-opacity"] = Number(o.StrokeOpacity.Value); }
            if (o.StrokeWidth.HasValue) { a["stroke-width"] = Number(o.StrokeWidth.Value); }
            if (o.StrokeDashOffset.HasValue) { a["stroke-dashoffset"] = Number(o.StrokeDashOffset.Value); }
            if (o.HasDashArray)
            {
                float[] d = o.StrokeDashArray;
                bool valid = d != null && d.Length > 0 && d.All(v => v >= 0f) && d.Any(v => v > 0f);
                a["stroke-dasharray"] = valid ? String.Join(" ", d.Select(Number)) : "none";
            }
            if (o.Visibility.HasValue) { a["visibility"] = o.Visibility.Value ? "visible" : "hidden"; }
            if (o.Visible == false) { a["display"] = "none"; }
            if (a.Count > 0) { output[kv.Key] = a; }
        }
        return output;
    }

    private static string Number(float v) => v.ToString("R", CultureInfo.InvariantCulture);

    private static string Paint(Color? c)
    {
        if (!c.HasValue) { return "none"; }
        PixelFormats.Rgba32 p = c.Value.ToRgba32();
        return p.A == 255 ? $"#{p.R:x2}{p.G:x2}{p.B:x2}" : $"#{p.R:x2}{p.G:x2}{p.B:x2}{p.A:x2}";
    }

    // Brings the animated document and scene to a frame's attribute values; true when anything
    //   changed. Call under the owner's RenderLock.
    public bool Apply(Dictionary<string, Dictionary<string, string>> attributes)
    {
        var changedByElement = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string id in _applied.Keys.Union(attributes.Keys, StringComparer.Ordinal).ToList())
        {
            _applied.TryGetValue(id, out Dictionary<string, string> before);
            attributes.TryGetValue(id, out Dictionary<string, string> after);
            IEnumerable<string> names = (before?.Keys ?? Enumerable.Empty<string>()).Union(after?.Keys ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            SvgElement element = null;
            foreach (string name in names.ToList())
            {
                string was = null, now = null;
                before?.TryGetValue(name, out was);
                after?.TryGetValue(name, out now);
                if (String.Equals(was, now, StringComparison.Ordinal)) { continue; }
                element ??= _document.GetElementById(id);
                if (element == null) { break; }
                if (!_originals.ContainsKey((id, name)))
                {
                    _originals[(id, name)] = element.CaptureAttribute(name);
                }
                if (now != null)
                {
                    element.TrySetAnimationValue(name, now);
                }
                else
                {
                    element.RestoreAttribute(_originals[(id, name)]);
                }
                if (!changedByElement.TryGetValue(id, out List<string> list)) { changedByElement[id] = list = new List<string>(); }
                list.Add(name);
            }
        }
        _applied.Clear();
        foreach (KeyValuePair<string, Dictionary<string, string>> kv in attributes) { _applied[kv.Key] = new Dictionary<string, string>(kv.Value, StringComparer.Ordinal); }
        if (changedByElement.Count == 0) { return false; }

        bool rebuild = !Incremental;
        if (!rebuild)
        {
            foreach (KeyValuePair<string, List<string>> kv in changedByElement)
            {
                SvgElement element = _document.GetElementById(kv.Key);
                if (element == null) { continue; }
                SvgSceneMutationResult result = SvgSceneCompiler.ApplyMutation(Scene, element, kv.Value);
                if (!result.Succeeded)
                {
                    rebuild = true;
                    break;
                }
            }
        }
        if (rebuild)
        {
            FullRecompileCount++;
            if (SvgSceneRuntime.TryCompileInLoad(_document, _assetLoader, DrawAttributes.None, SKRect.Empty, out SvgSceneDocument scene) && scene != null)
            {
                Scene = scene;
            }
        }
        return true;
    }
}
