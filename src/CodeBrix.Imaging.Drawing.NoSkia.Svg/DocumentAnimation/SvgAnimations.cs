using System;
using System.Collections.Generic;
using System.Linq;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// The animated values of one element at one time (the reference crate's SvgPartOverride); null
// everywhere = as loaded. HasFill / HasStroke / HasDashArray tell "set to none" (value null)
// from "not animated".
// </summary>
internal sealed class SvgPartAnimationState
{
    // Replaces the element's own transform attribute (in its parent's coordinates)
    public SvgAffine? Transform;

    // animateMotion's supplemental transform, applied outside the element's transform
    public SvgAffine? Motion;

    public float? Opacity;

    public bool HasFill;

    // null with HasFill = none
    public Color? Fill;

    public float? FillOpacity;

    public bool HasStroke;

    public Color? Stroke;

    public float? StrokeOpacity;

    public float? StrokeWidth;

    public float? StrokeDashOffset;

    public bool HasDashArray;

    // null with HasDashArray = none
    public float[] StrokeDashArray;

    // display: false hides the element and everything in it
    public bool? Visible;

    // visibility (inherited): false hides, true shows
    public bool? Visibility;

    public bool IsEmpty => !Transform.HasValue && !Motion.HasValue && !Opacity.HasValue && !HasFill && !FillOpacity.HasValue
        && !HasStroke && !StrokeOpacity.HasValue && !StrokeWidth.HasValue && !StrokeDashOffset.HasValue && !HasDashArray
        && !Visible.HasValue && !Visibility.HasValue;
}

// The static values an animation starts from ("to" animations, additive sums)
internal sealed class SvgAnimationPartBase
{
    public static readonly SvgAnimationPartBase Default = new SvgAnimationPartBase();

    // The element's own opacity
    public float Opacity = 1f;

    // The first path's solid fill colour, if any (alpha 255)
    public Color? Fill;

    public float FillOpacity = 1f;

    public Color? Stroke;

    public float StrokeOpacity = 1f;

    public float StrokeWidth = 1f;

    public float StrokeDashOffset;

    public float[] StrokeDashArray;
}

// <summary>
// What the evaluator needs to know about the document's parts: each animated element's transform
// attribute as written, its static values, its box (for transform-box: fill-box) and the
// document's viewBox (for transform-origin). Filled once when the document is loaded.
// </summary>
internal sealed class SvgAnimationSceneInfo
{
    public Dictionary<string, SvgAffine> TransformAttributes { get; } = new Dictionary<string, SvgAffine>(StringComparer.Ordinal);

    public Dictionary<string, SvgAnimationPartBase> Bases { get; } = new Dictionary<string, SvgAnimationPartBase>(StringComparer.Ordinal);

    public Dictionary<string, (double X0, double Y0, double X1, double Y1)> FillBoxes { get; } = new(StringComparer.Ordinal);

    public double ViewBoxX { get; set; }

    public double ViewBoxY { get; set; }

    public double ViewBoxWidth { get; set; }

    public double ViewBoxHeight { get; set; }

    public SvgAffine TransformAttribute(string id) => TransformAttributes.TryGetValue(id, out SvgAffine m) ? m : SvgAffine.Identity;

    public SvgAnimationPartBase Base(string id) => Bases.TryGetValue(id, out SvgAnimationPartBase b) ? b : SvgAnimationPartBase.Default;

    public (double X0, double Y0, double X1, double Y1)? FillBox(string id) => FillBoxes.TryGetValue(id, out var b) ? b : null;
}

// <summary>
// A document's own animations (SMIL, then the CSS subset), evaluated for a time passed in into a
// frame of per-part animation states - a port of the reference crate's svg_animations.rs. No clock
// is read.
// </summary>
internal sealed class SvgAnimations
{
    public List<(string TargetId, SmilAnimation Animation)> Smil { get; } = new List<(string, SmilAnimation)>();

    public List<CssAnimation> Css { get; } = new List<CssAnimation>();

    public bool IsEmpty => Smil.Count == 0 && Css.Count == 0;

    public static SvgAnimValue BaseValue(SvgAnimAttr attr, SvgAnimationPartBase b) => attr switch
    {
        SvgAnimAttr.Opacity => SvgAnimValue.Number(b.Opacity),
        SvgAnimAttr.FillOpacity => SvgAnimValue.Number(b.FillOpacity),
        SvgAnimAttr.StrokeOpacity => SvgAnimValue.Number(b.StrokeOpacity),
        SvgAnimAttr.Fill => SvgAnimValues.FromColor(b.Fill),
        SvgAnimAttr.Stroke => SvgAnimValues.FromColor(b.Stroke),
        SvgAnimAttr.StrokeWidth => SvgAnimValue.Number(b.StrokeWidth),
        SvgAnimAttr.StrokeDashoffset => SvgAnimValue.Number(b.StrokeDashOffset),
        SvgAnimAttr.StrokeDasharray => SvgAnimValue.List((b.StrokeDashArray ?? Array.Empty<float>()).Select(v => (double)v).ToArray()),
        SvgAnimAttr.Visibility or SvgAnimAttr.Display => SvgAnimValue.Shown(true),
        _ => SvgAnimValue.Number(0.0),
    };

    // Writes one attribute's final value into a state
    public static void Store(SvgPartAnimationState o, SvgAnimAttr attr, SvgAnimValue v)
    {
        float? Num() => v.Kind == SvgAnimValueKind.Number ? (float)v.NumberValue : null;
        switch (attr)
        {
            case SvgAnimAttr.Opacity:
                o.Opacity = Num() is float op ? Math.Clamp(op, 0f, 1f) : null;
                break;
            case SvgAnimAttr.FillOpacity:
                o.FillOpacity = Num() is float fo ? Math.Clamp(fo, 0f, 1f) : null;
                break;
            case SvgAnimAttr.StrokeOpacity:
                o.StrokeOpacity = Num() is float so ? Math.Clamp(so, 0f, 1f) : null;
                break;
            case SvgAnimAttr.StrokeWidth:
                o.StrokeWidth = Num() is float sw ? Math.Max(sw, 0f) : null;
                break;
            case SvgAnimAttr.StrokeDashoffset:
                o.StrokeDashOffset = Num();
                break;
            case SvgAnimAttr.Fill:
            case SvgAnimAttr.Stroke:
                if (v.Kind == SvgAnimValueKind.Paint)
                {
                    Color? c = v.PaintValue == null ? null : SvgAnimValues.ToColor(v.PaintValue);
                    if (attr == SvgAnimAttr.Fill)
                    {
                        o.HasFill = true;
                        o.Fill = c;
                    }
                    else
                    {
                        o.HasStroke = true;
                        o.Stroke = c;
                    }
                }
                break;
            case SvgAnimAttr.StrokeDasharray:
                if (v.Kind == SvgAnimValueKind.List)
                {
                    o.HasDashArray = true;
                    o.StrokeDashArray = v.ListValue.Length == 0 ? null : v.ListValue.Select(x => (float)x).ToArray();
                }
                break;
            case SvgAnimAttr.Display:
                if (v.Kind == SvgAnimValueKind.Shown)
                {
                    o.Visible = o.Visible == false ? false : v.ShownValue;
                }
                break;
            case SvgAnimAttr.Visibility:
                if (v.Kind == SvgAnimValueKind.Shown) { o.Visibility = v.ShownValue; }
                break;
        }
    }

    // The intervals of every SMIL animation up to `horizon`, syncbases resolved by repeated passes
    //   (a chain that loops grows one interval a pass; capped)
    public List<List<SmilInterval>> Intervals(double horizon) => Intervals(horizon, 2000, out _);

    // The same with a cap on the passes, and whether the passes settled (false: a syncbase chain
    //   still grows - a chain that loops never ends)
    public List<List<SmilInterval>> Intervals(double horizon, int maxPasses, out bool settled)
    {
        settled = false;
        var byId = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (int i = 0; i < Smil.Count; i++)
        {
            SmilAnimation a = Smil[i].Animation;
            if (a.OwnId.Length > 0)
            {
                if (!byId.TryGetValue(a.OwnId, out List<int> list)) { byId[a.OwnId] = list = new List<int>(); }
                list.Add(i);
            }
        }
        var intervals = new List<List<SmilInterval>>(Smil.Count);
        for (int i = 0; i < Smil.Count; i++) { intervals.Add(new List<SmilInterval>()); }
        for (int pass = 0; pass < maxPasses; pass++)
        {
            bool changed = false;
            for (int i = 0; i < Smil.Count; i++)
            {
                SmilAnimation a = Smil[i].Animation;
                List<double> Times(List<SmilTimeSpec> specs)
                {
                    var output = new List<double>();
                    foreach (SmilTimeSpec s in specs)
                    {
                        if (s.Kind == SmilTimeSpecKind.Offset)
                        {
                            output.Add(s.OffsetValue);
                        }
                        else if (s.Kind == SmilTimeSpecKind.Sync && byId.TryGetValue(s.Id, out List<int> js))
                        {
                            foreach (int j in js)
                            {
                                foreach (SmilInterval iv in intervals[j])
                                {
                                    double t = s.End ? iv.End : iv.Begin;
                                    if (Double.IsFinite(t)) { output.Add(t + s.OffsetValue); }
                                }
                            }
                        }
                    }
                    output.Sort();
                    var deduped = new List<double>(output.Count);
                    foreach (double t in output)
                    {
                        if (deduped.Count == 0 || deduped[deduped.Count - 1] != t) { deduped.Add(t); }
                    }
                    return deduped;
                }
                List<double> begins = Times(a.Timing.Begin);
                List<double> ends = Times(a.Timing.EndList);
                List<SmilInterval> next = a.Timing.Intervals(begins, ends, horizon);
                if (!next.SequenceEqual(intervals[i]))
                {
                    intervals[i] = next;
                    changed = true;
                }
            }
            if (!changed)
            {
                settled = true;
                break;
            }
        }
        return intervals;
    }

    // Every part's state at `time` (seconds of document time). SMIL first (the sandwich: lower
    //   begin time first, then document order; replace / sum; to-animations from the value below),
    //   then CSS animations, which win over SMIL as the CSS cascade has them
    public Dictionary<string, SvgPartAnimationState> Evaluate(double time, SvgAnimationSceneInfo scene)
    {
        var frame = new Dictionary<string, SvgPartAnimationState>(StringComparer.Ordinal);
        if (Smil.Count > 0)
        {
            List<List<SmilInterval>> intervals = Intervals(time);
            var groups = new Dictionary<(string, SvgAnimAttr), List<(double Begin, int Index, double Simple, double Iteration)>>();
            var groupOrder = new List<(string, SvgAnimAttr)>();
            for (int i = 0; i < Smil.Count; i++)
            {
                (string target, SmilAnimation a) = Smil[i];
                SmilPhase? ph = a.Timing.Phase(intervals[i], time);
                if (!ph.HasValue) { continue; }
                var key = (target, a.Attr);
                if (!groups.TryGetValue(key, out var list))
                {
                    groups[key] = list = new List<(double, int, double, double)>();
                    groupOrder.Add(key);
                }
                list.Add((ph.Value.Begin, i, ph.Value.Simple, ph.Value.Iteration));
            }
            foreach ((string target, SvgAnimAttr attr) in groupOrder)
            {
                List<(double Begin, int Index, double Simple, double Iteration)> list = groups[(target, attr)]
                    .OrderBy(x => x.Begin).ThenBy(x => Smil[x.Index].Animation.Order).ToList();
                if (!frame.TryGetValue(target, out SvgPartAnimationState o))
                {
                    o = new SvgPartAnimationState();
                    frame[target] = o;
                }
                if (attr == SvgAnimAttr.Transform || attr == SvgAnimAttr.Motion)
                {
                    SvgAffine m = attr == SvgAnimAttr.Transform ? scene.TransformAttribute(target) : SvgAffine.Identity;
                    foreach ((double _, int i, double simple, double iteration) in list)
                    {
                        SmilAnimation a = Smil[i].Animation;
                        SvgAffine step;
                        if (attr == SvgAnimAttr.Motion)
                        {
                            step = a.MotionMatrix(simple, iteration);
                        }
                        else
                        {
                            //A to-animation starts from the identity of its type (scale 1, else 0)
                            SvgTransformType type = a.Type ?? SvgTransformType.Translate;
                            double[] identity = type == SvgTransformType.Scale ? new[] { 1.0, 1.0, 0.0 } : new[] { 0.0, 0.0, 0.0 };
                            SvgAnimValue v = a.Value(simple, iteration, SvgAnimValue.Transform(type, identity));
                            step = v.Kind == SvgAnimValueKind.Transform ? SvgAnimValues.TransformMatrix(v.TransformKind, v.TransformParameters) : SvgAffine.Identity;
                        }
                        m = a.Additive && a.Mode != SmilValueMode.To ? m * step : step;
                    }
                    if (attr == SvgAnimAttr.Transform) { o.Transform = m; }
                    else { o.Motion = m; }
                }
                else
                {
                    SvgAnimValue v = BaseValue(attr, scene.Base(target));
                    foreach ((double _, int i, double simple, double iteration) in list)
                    {
                        SmilAnimation a = Smil[i].Animation;
                        SvgAnimValue x = a.Value(simple, iteration, v);
                        v = a.Additive ? SvgAnimValues.Add(v, x) : x;
                    }
                    Store(o, attr, v);
                }
            }
        }
        foreach (CssAnimation c in Css) { c.Apply(time, scene, frame); }
        foreach (string key in frame.Where(kv => kv.Value.IsEmpty).Select(kv => kv.Key).ToList()) { frame.Remove(key); }
        return frame;
    }

    // The document time at which every animation has reached its final state: null when one never
    //   does (an indefinite repeat, an unbounded chain), 0 for a document without animations
    public double? Duration()
    {
        double end = 0.0;
        if (Smil.Count > 0)
        {
            const double Horizon = 1e7;
            //A syncbase graph without a loop settles in fewer passes than it has animations; one
            //  that loops grows an interval a pass and never settles
            List<List<SmilInterval>> intervals = Intervals(Horizon, Smil.Count + 2, out bool settled);
            if (!settled) { return null; }
            for (int i = 0; i < intervals.Count; i++)
            {
                List<SmilInterval> list = intervals[i];
                if (list.Count == 0) { continue; }
                SmilInterval last = list[list.Count - 1];
                if (Double.IsInfinity(last.End) || list.Count >= 10_000 || last.End >= Horizon) { return null; }
                end = Math.Max(end, last.End);
            }
        }
        foreach (CssAnimation c in Css)
        {
            double? e = c.EndTime;
            if (!e.HasValue) { return null; }
            end = Math.Max(end, e.Value);
        }
        return end;
    }
}
