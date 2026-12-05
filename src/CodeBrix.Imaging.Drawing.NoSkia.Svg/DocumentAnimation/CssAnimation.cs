using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using CodeBrix.Imaging.Drawing.Animation;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// A CSS timing function (linear, a cubic Bézier, or steps) - a port of the reference crate's
// css_animation.rs, like every type in this file.
// </summary>
internal sealed class CssTimingFunction
{
    private readonly CubicBezierEasing _cubic;
    private readonly int _steps;
    private readonly StepPosition _position;
    private readonly bool _isSteps;

    private CssTimingFunction(CubicBezierEasing cubic, int steps, StepPosition position, bool isSteps)
    {
        _cubic = cubic;
        _steps = steps;
        _position = position;
        _isSteps = isSteps;
    }

    public static readonly CssTimingFunction Linear = new CssTimingFunction(null, 0, StepPosition.End, false);

    public static readonly CssTimingFunction Ease = Cubic(CubicBezierEasing.Ease);

    private static CssTimingFunction Cubic(CubicBezierEasing c) => new CssTimingFunction(c, 0, StepPosition.End, false);

    private static CssTimingFunction Steps(int count, StepPosition position) => new CssTimingFunction(null, count, position, true);

    public static CssTimingFunction Parse(string text)
    {
        string t = text.Trim();
        switch (t)
        {
            case "linear": return Linear;
            case "ease": return Cubic(CubicBezierEasing.Ease);
            case "ease-in": return Cubic(CubicBezierEasing.EaseIn);
            case "ease-out": return Cubic(CubicBezierEasing.EaseOut);
            case "ease-in-out": return Cubic(CubicBezierEasing.EaseInOut);
            case "step-start": return Steps(1, StepPosition.Start);
            case "step-end": return Steps(1, StepPosition.End);
        }
        if (!CssText.Function(t, out string name, out List<string> args)) { return null; }
        if (name == "cubic-bezier")
        {
            var n = new List<double>();
            foreach (string a in args)
            {
                if (SmilClock.TryNumber(a, out double v)) { n.Add(v); }
            }
            if (n.Count != 4) { return null; }
            try
            {
                return Cubic(new CubicBezierEasing(n[0], n[1], n[2], n[3]));
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }
        if (name == "steps")
        {
            if (args.Count == 0 || !Int32.TryParse(args[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int count)) { return null; }
            StepPosition position;
            switch (args.Count > 1 ? args[1] : null)
            {
                case null:
                case "end":
                case "jump-end":
                    position = StepPosition.End;
                    break;
                case "start":
                case "jump-start":
                    position = StepPosition.Start;
                    break;
                case "jump-none":
                    position = StepPosition.None;
                    break;
                case "jump-both":
                    position = StepPosition.Both;
                    break;
                default:
                    return null;
            }
            try
            {
                Easing.Steps(0.0, count, position);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
            return Steps(count, position);
        }
        return null;
    }

    public double Evaluate(double t)
    {
        if (_isSteps) { return Easing.Steps(t, _steps, _position); }
        return _cubic == null ? t : _cubic.Evaluate(t);
    }
}

// Small text helpers of the CSS reader
internal static class CssText
{
    // name(a, b, ...) -> name and args
    public static bool Function(string t, out string name, out List<string> args)
    {
        name = null;
        args = null;
        int open = t.IndexOf('(');
        if (open < 0 || !t.EndsWith(')')) { return false; }
        name = t.Substring(0, open).Trim();
        string inner = t.Substring(open + 1, t.Length - open - 2);
        args = inner.Split(new[] { ',', ' ', '\t', '\n', '\r', '\f' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        return true;
    }

    // Splits on `sep` outside parentheses
    public static List<string> SplitTop(string t, char sep)
    {
        var output = new List<string>();
        int depth = 0;
        var current = new StringBuilder();
        foreach (char c in t)
        {
            if (c == '(') { depth++; }
            else if (c == ')') { depth--; }
            if (c == sep && depth == 0)
            {
                output.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        output.Add(current.ToString());
        return output.Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
    }

    public static List<string> SplitWhiteSpace(string t)
    {
        var output = new List<string>();
        int depth = 0;
        var current = new StringBuilder();
        foreach (char c in t)
        {
            if (c == '(') { depth++; }
            else if (c == ')') { depth--; }
            if (Char.IsWhiteSpace(c) && depth == 0)
            {
                if (current.Length > 0)
                {
                    output.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }
        if (current.Length > 0) { output.Add(current.ToString()); }
        return output;
    }

    public static double? Time(string t)
    {
        t = t.Trim();
        if (t.EndsWith("ms", StringComparison.Ordinal))
        {
            return SmilClock.TryNumber(t.Substring(0, t.Length - 2), out double v) ? v / 1000.0 : null;
        }
        if (!t.EndsWith('s')) { return null; }
        return SmilClock.TryNumber(t.Substring(0, t.Length - 1), out double s) ? s : null;
    }

    public static List<KeyValuePair<string, string>> Declarations(string block)
    {
        var output = new List<KeyValuePair<string, string>>();
        foreach (string d in SplitTop(block, ';'))
        {
            int colon = d.IndexOf(':');
            if (colon < 0) { continue; }
            string value = d.Substring(colon + 1).Trim();
            while (value.EndsWith("!important", StringComparison.Ordinal)) { value = value.Substring(0, value.Length - "!important".Length); }
            output.Add(new KeyValuePair<string, string>(d.Substring(0, colon).Trim().ToLowerInvariant(), value.Trim()));
        }
        return output;
    }

    public static string StripComments(string t)
    {
        var output = new StringBuilder();
        string rest = t;
        while (true)
        {
            int i = rest.IndexOf("/*", StringComparison.Ordinal);
            if (i < 0) { break; }
            output.Append(rest, 0, i);
            int j = rest.IndexOf("*/", i + 2, StringComparison.Ordinal);
            if (j < 0) { return output.ToString(); }
            rest = rest.Substring(j + 2);
        }
        output.Append(rest);
        return output.ToString();
    }

    // The blocks at the top level: (prelude, body)
    public static List<(string Prelude, string Body)> Blocks(string t)
    {
        var output = new List<(string, string)>();
        int i = 0, start = 0;
        while (i < t.Length)
        {
            if (t[i] == '{')
            {
                int depth = 1;
                int j = i + 1;
                while (j < t.Length && depth > 0)
                {
                    if (t[j] == '{') { depth++; }
                    else if (t[j] == '}') { depth--; }
                    j++;
                }
                int bodyEnd = Math.Max(j - 1, i + 1);
                output.Add((t.Substring(start, i - start).Trim(), t.Substring(i + 1, Math.Max(0, bodyEnd - (i + 1)))));
                i = j;
                start = j;
            }
            else if (t[i] == ';' && t.Substring(start, i - start).TrimStart().StartsWith('@'))
            {
                output.Add((t.Substring(start, i - start).Trim(), String.Empty));
                i++;
                start = i;
            }
            else
            {
                i++;
            }
        }
        return output;
    }
}

// One keyframe: offset 0..1, declarations, its own timing function
internal sealed class CssKeyframe
{
    public double Offset { get; set; }

    public Dictionary<string, string> Values { get; set; }

    public CssTimingFunction Timing { get; set; }
}

// A selector of the subset: compounds (tag, #ids, .classes) joined by descendant or '>' combinators
internal sealed class CssSelector
{
    private sealed class Compound
    {
        public string Tag;
        public List<string> Ids = new List<string>();
        public List<string> Classes = new List<string>();
    }

    // Right-most last; the bool says "child of the one before" (else descendant)
    private readonly List<(Compound Part, bool Child)> _parts;

    private CssSelector(List<(Compound, bool)> parts, (int, int, int) specificity)
    {
        _parts = parts;
        Specificity = specificity;
    }

    public (int Ids, int Classes, int Tags) Specificity { get; }

    private static bool IsNameChar(char ch) => Char.IsLetterOrDigit(ch) || ch == '-' || ch == '_';

    public static CssSelector Parse(string s)
    {
        var parts = new List<(Compound, bool)>();
        bool child = false;
        foreach (string token in s.Replace(">", " > ").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token == ">")
            {
                child = true;
                continue;
            }
            var c = new Compound();
            string rest = token;
            int firstSpecial = rest.IndexOfAny(new[] { '#', '.' });
            if (firstSpecial < 0) { firstSpecial = rest.Length; }
            string tag = rest.Substring(0, firstSpecial);
            if (tag.Any(ch => !(IsNameChar(ch) || ch == '*'))) { return null; }
            if (tag.Length > 0 && tag != "*") { c.Tag = tag; }
            rest = rest.Substring(firstSpecial);
            while (rest.Length > 0)
            {
                char kind = rest[0];
                string body = rest.Substring(1);
                int end = body.IndexOfAny(new[] { '#', '.' });
                if (end < 0) { end = body.Length; }
                string name = body.Substring(0, end);
                if (name.Length == 0 || name.Any(ch => !IsNameChar(ch))) { return null; }
                if (kind == '#') { c.Ids.Add(name); }
                else { c.Classes.Add(name); }
                rest = body.Substring(end);
            }
            parts.Add((c, child));
            child = false;
        }
        if (parts.Count == 0) { return null; }
        int ids = 0, classes = 0, tags = 0;
        foreach ((Compound c, bool _) in parts)
        {
            ids += c.Ids.Count;
            classes += c.Classes.Count;
            tags += c.Tag != null ? 1 : 0;
        }
        return new CssSelector(parts, (ids, classes, tags));
    }

    private static bool CompoundMatches(Compound c, XElement e)
    {
        if (c.Tag != null && e.Name.LocalName != c.Tag) { return false; }
        string id = (string)e.Attribute("id");
        if (!c.Ids.All(i => id == i)) { return false; }
        string[] classes = ((string)e.Attribute("class") ?? String.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        return c.Classes.All(k => classes.Contains(k));
    }

    public bool Matches(XElement e) => MatchesAt(_parts.Count, e);

    private bool MatchesAt(int count, XElement e)
    {
        if (count == 0) { return true; }
        (Compound c, bool child) = _parts[count - 1];
        if (!CompoundMatches(c, e)) { return false; }
        if (count == 1) { return true; }
        for (XElement p = e.Parent; p != null; p = p.Parent)
        {
            if (MatchesAt(count - 1, p)) { return true; }
            if (child) { return false; }
        }
        return false;
    }
}

// <summary>
// A parsed &lt;style&gt;: animation rules, static rules that set an inherited property (or
// vector-effect, mix-blend-mode, isolation), and keyframes.
// </summary>
internal sealed class CssStyleSheet
{
    // The inherited properties among those animated
    public static readonly string[] InheritedProperties =
        { "fill", "fill-opacity", "stroke", "stroke-opacity", "stroke-width", "stroke-dashoffset", "stroke-dasharray", "visibility" };

    // The CSS properties the subset animates
    public static readonly string[] AnimatedProperties =
        { "transform", "opacity", "fill", "stroke", "fill-opacity", "stroke-opacity", "stroke-width", "stroke-dashoffset", "stroke-dasharray", "visibility" };

    // Non-inherited properties the static additions read through the cascade
    private static readonly string[] CascadedStaticProperties = { "vector-effect", "mix-blend-mode", "isolation" };

    private readonly List<(CssSelector Selector, List<KeyValuePair<string, string>> Declarations, int Order)> _rules = new();
    private readonly List<(CssSelector Selector, List<KeyValuePair<string, string>> Declarations, int Order)> _styleRules = new();
    private readonly Dictionary<string, List<CssKeyframe>> _keyframes = new(StringComparer.Ordinal);

    private static bool IsAnimationDeclaration(string name)
        => name.StartsWith("animation", StringComparison.Ordinal) || name == "transform-origin" || name == "transform-box";

    public static CssStyleSheet Parse(string text, Action<DrawingSvgWarningKind, string> warn)
    {
        var sheet = new CssStyleSheet();
        string clean = CssText.StripComments(text);
        List<(string Prelude, string Body)> blocks = CssText.Blocks(clean);
        for (int order = 0; order < blocks.Count; order++)
        {
            (string prelude, string body) = blocks[order];
            string keyframesName = null;
            if (prelude.StartsWith("@keyframes", StringComparison.Ordinal)) { keyframesName = prelude.Substring("@keyframes".Length); }
            else if (prelude.StartsWith("@-webkit-keyframes", StringComparison.Ordinal)) { keyframesName = prelude.Substring("@-webkit-keyframes".Length); }
            if (keyframesName != null)
            {
                var frames = new List<CssKeyframe>();
                foreach ((string sel, string declarationText) in CssText.Blocks(body))
                {
                    List<KeyValuePair<string, string>> decls = CssText.Declarations(declarationText);
                    CssTimingFunction timing = null;
                    foreach (KeyValuePair<string, string> d in decls)
                    {
                        if (d.Key == "animation-timing-function") { timing = CssTimingFunction.Parse(d.Value); break; }
                    }
                    var values = new Dictionary<string, string>(StringComparer.Ordinal);
                    foreach (KeyValuePair<string, string> d in decls)
                    {
                        if (d.Key != "animation-timing-function") { values[d.Key] = d.Value; }
                    }
                    foreach (string raw in sel.Split(','))
                    {
                        string s = raw.Trim();
                        double? offset = s switch
                        {
                            "from" => 0.0,
                            "to" => 1.0,
                            _ => s.EndsWith('%') && SmilClock.TryNumber(s.Substring(0, s.Length - 1).Trim(), out double p) ? p / 100.0 : null,
                        };
                        if (offset.HasValue && offset.Value >= 0.0 && offset.Value <= 1.0)
                        {
                            frames.Add(new CssKeyframe { Offset = offset.Value, Values = new Dictionary<string, string>(values, StringComparer.Ordinal), Timing = timing });
                        }
                        else
                        {
                            warn(DrawingSvgWarningKind.CssIgnored,
                                $"The keyframe selector '{s}' in @keyframes {keyframesName.Trim()} is not from, to or a percentage: ignored.");
                        }
                    }
                }
                List<CssKeyframe> sorted = frames.OrderBy(f => f.Offset).ToList();
                sheet._keyframes[keyframesName.Trim()] = sorted;
            }
            else if (prelude.StartsWith('@'))
            {
                string first = prelude.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "@";
                warn(DrawingSvgWarningKind.CssIgnored, $"The CSS at-rule '{first}' is not used by the animation reader.");
            }
            else
            {
                List<KeyValuePair<string, string>> decls = CssText.Declarations(body);
                if (!decls.Any(d => IsAnimationDeclaration(d.Key)))
                {
                    //A static rule that sets an inherited property the animations change (kept to know
                    //  which elements set it themselves), or one of the static additions' properties
                    if (decls.Any(d => InheritedProperties.Contains(d.Key) || CascadedStaticProperties.Contains(d.Key)))
                    {
                        foreach (string s in prelude.Split(','))
                        {
                            CssSelector selector = CssSelector.Parse(s.Trim());
                            if (selector != null) { sheet._styleRules.Add((selector, decls, order)); }
                        }
                    }
                    continue;
                }
                foreach (string s in prelude.Split(','))
                {
                    CssSelector selector = CssSelector.Parse(s.Trim());
                    if (selector != null)
                    {
                        sheet._rules.Add((selector, decls, order));
                    }
                    else
                    {
                        warn(DrawingSvgWarningKind.CssIgnored,
                            $"The selector '{s.Trim()}' is not matched (only type, #id and .class selectors with descendant and '>' combinators are): its animations are not played.");
                    }
                }
            }
        }
        return sheet;
    }

    // The cascaded animation-related declarations of an element (rules by specificity and order,
    //   then its style attribute)
    public Dictionary<string, string> Computed(XElement e)
    {
        var matched = _rules.Where(r => r.Selector.Matches(e)).OrderBy(r => r.Selector.Specificity).ThenBy(r => r.Order).ToList();
        var output = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rule in matched)
        {
            foreach (KeyValuePair<string, string> d in rule.Declarations) { output[d.Key] = d.Value; }
        }
        if ((string)e.Attribute("style") is string style)
        {
            foreach (KeyValuePair<string, string> d in CssText.Declarations(style))
            {
                if (IsAnimationDeclaration(d.Key)) { output[d.Key] = d.Value; }
            }
        }
        return output;
    }

    // The cascaded value of a non-inherited static property (vector-effect, mix-blend-mode,
    //   isolation): its presentation attribute (lowest), the style sheet's rules by specificity
    //   and order, and its style attribute (highest); null when none sets it
    public string Cascaded(XElement e, string property)
    {
        string value = e.Attributes().FirstOrDefault(a => a.Name.Namespace == XNamespace.None && a.Name.LocalName == property)?.Value.Trim();
        var matched = _rules.Concat(_styleRules).Where(r => r.Selector.Matches(e)).OrderBy(r => r.Selector.Specificity).ThenBy(r => r.Order).ToList();
        foreach (var rule in matched)
        {
            foreach (KeyValuePair<string, string> d in rule.Declarations)
            {
                if (d.Key == property) { value = d.Value; }
            }
        }
        if ((string)e.Attribute("style") is string style)
        {
            foreach (KeyValuePair<string, string> d in CssText.Declarations(style))
            {
                if (d.Key == property) { value = d.Value; }
            }
        }
        return value;
    }

    // True when the element's vector-effect is non-scaling-stroke (not inherited)
    public bool NonScalingStroke(XElement e)
    {
        string value = Cascaded(e, "vector-effect");
        return value != null && value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Contains("non-scaling-stroke");
    }

    public List<CssKeyframe> Keyframes(string name) => _keyframes.TryGetValue(name, out List<CssKeyframe> k) ? k : null;

    public bool HasAnimations => _rules.Count > 0 || _keyframes.Count > 0;
}

// animation-direction
internal enum CssDirection
{
    Normal = 0,
    Reverse = 1,
    Alternate = 2,
    AlternateReverse = 3,
}

// A 2D matrix decomposed as CSS Transforms Level 1 does it
internal struct CssDecomposed
{
    public double TranslateX;
    public double TranslateY;
    public double ScaleX;
    public double ScaleY;
    public double Angle;
    public double[] Residual;
}

// <summary>
// One CSS animation on one element.
// </summary>
internal sealed class CssAnimation
{
    public string TargetId { get; set; }

    public string Name { get; set; }

    public List<CssKeyframe> Keyframes { get; set; }

    public double Duration { get; set; }

    public double Delay { get; set; }

    public double Iterations { get; set; }

    public CssDirection Direction { get; set; }

    public bool FillForwards { get; set; }

    public bool FillBackwards { get; set; }

    public CssTimingFunction Timing { get; set; }

    public bool Paused { get; set; }

    public string Origin { get; set; }

    public bool FillBox { get; set; }

    private static readonly string[] Longhands =
        { "animation-duration", "animation-delay", "animation-iteration-count", "animation-direction", "animation-fill-mode", "animation-timing-function", "animation-play-state" };

    // The animations of one element from its computed declarations
    public static List<CssAnimation> ElementAnimations(string target, Dictionary<string, string> decls, CssStyleSheet sheet,
        Action<DrawingSvgWarningKind, string> warn)
    {
        var list = new List<Dictionary<string, string>>();
        if (decls.TryGetValue("animation", out string shorthand))
        {
            foreach (string one in CssText.SplitTop(shorthand, ','))
            {
                var m = new Dictionary<string, string>(StringComparer.Ordinal);
                int times = 0;
                foreach (string token in CssText.SplitWhiteSpace(one))
                {
                    if (CssText.Time(token).HasValue)
                    {
                        m[times == 0 ? "animation-duration" : "animation-delay"] = token;
                        times++;
                    }
                    else if (CssTimingFunction.Parse(token) != null)
                    {
                        m["animation-timing-function"] = token;
                    }
                    else if (token == "infinite" || SmilClock.TryNumber(token, out _))
                    {
                        m["animation-iteration-count"] = token;
                    }
                    else if (token is "normal" or "reverse" or "alternate" or "alternate-reverse")
                    {
                        m["animation-direction"] = token;
                    }
                    else if (token is "none" or "forwards" or "backwards" or "both" && m.ContainsKey("animation-name"))
                    {
                        m["animation-fill-mode"] = token;
                    }
                    else if (token is "forwards" or "backwards" or "both")
                    {
                        m["animation-fill-mode"] = token;
                    }
                    else if (token is "running" or "paused")
                    {
                        m["animation-play-state"] = token;
                    }
                    else
                    {
                        m["animation-name"] = token;
                    }
                }
                list.Add(m);
            }
        }
        if (decls.TryGetValue("animation-name", out string namesText))
        {
            List<string> names = CssText.SplitTop(namesText, ',');
            while (list.Count < names.Count) { list.Add(new Dictionary<string, string>(StringComparer.Ordinal)); }
            for (int i = 0; i < names.Count; i++) { list[i]["animation-name"] = names[i]; }
        }
        foreach (string key in Longhands)
        {
            if (!decls.TryGetValue(key, out string v)) { continue; }
            List<string> values = CssText.SplitTop(v, ',');
            if (values.Count == 0) { continue; }
            for (int i = 0; i < list.Count; i++) { list[i][key] = values[i % values.Count]; }
        }
        string origin = decls.TryGetValue("transform-origin", out string o) ? o : "0 0";
        bool fillBox = decls.TryGetValue("transform-box", out string box) && box == "fill-box";
        var output = new List<CssAnimation>();
        foreach (Dictionary<string, string> m in list)
        {
            if (!m.TryGetValue("animation-name", out string name)) { continue; }
            if (name == "none") { continue; }
            List<CssKeyframe> keyframes = sheet.Keyframes(name);
            if (keyframes == null)
            {
                warn(DrawingSvgWarningKind.AnimationIgnored, $"The CSS animation '{name}' on '{target}' names no @keyframes in the document: not played.");
                continue;
            }
            double duration = (m.TryGetValue("animation-duration", out string d) ? CssText.Time(d) : null) ?? 0.0;
            if (duration <= 0.0)
            {
                warn(DrawingSvgWarningKind.AnimationIgnored, $"The CSS animation '{name}' on '{target}' has no positive duration: not played.");
                continue;
            }
            double iterations = 1.0;
            if (m.TryGetValue("animation-iteration-count", out string count))
            {
                iterations = count == "infinite" ? Double.PositiveInfinity : Math.Max(SmilClock.TryNumber(count, out double n) ? n : 1.0, 0.0);
            }
            string fill = m.TryGetValue("animation-fill-mode", out string f) ? f : "none";
            output.Add(new CssAnimation
            {
                TargetId = target,
                Name = name,
                Keyframes = keyframes,
                Duration = duration,
                Delay = (m.TryGetValue("animation-delay", out string delay) ? CssText.Time(delay) : null) ?? 0.0,
                Iterations = iterations,
                Direction = (m.TryGetValue("animation-direction", out string dir) ? dir : null) switch
                {
                    "reverse" => CssDirection.Reverse,
                    "alternate" => CssDirection.Alternate,
                    "alternate-reverse" => CssDirection.AlternateReverse,
                    _ => CssDirection.Normal,
                },
                FillForwards = fill == "forwards" || fill == "both",
                FillBackwards = fill == "backwards" || fill == "both",
                Timing = (m.TryGetValue("animation-timing-function", out string tf) ? CssTimingFunction.Parse(tf) : null) ?? CssTimingFunction.Ease,
                Paused = m.TryGetValue("animation-play-state", out string ps) && ps == "paused",
                Origin = origin,
                FillBox = fillBox,
            });
        }
        return output;
    }

    // The end of the animation's effect in document time, null when it never ends (an infinite
    //   iteration count); 0 for an animation held at its start (paused)
    public double? EndTime
    {
        get
        {
            if (Paused) { return 0.0; }
            if (Double.IsInfinity(Iterations)) { return null; }
            return Math.Max(0.0, Delay + (Iterations * Duration));
        }
    }

    // The iteration progress (0..1, direction applied) at `time`, or null when not in effect
    public double? Progress(double time)
    {
        double local = (Paused ? 0.0 : time) - Delay;
        double total = Iterations * Duration;
        double iteration, p;
        if (local < 0.0)
        {
            if (!FillBackwards) { return null; }
            iteration = 0.0;
            p = 0.0;
        }
        else if (local >= total)
        {
            if (!FillForwards) { return null; }
            if (Double.IsInfinity(Iterations)) { return null; }
            double whole = Math.Floor(Iterations);
            double frac = Iterations - whole;
            if (frac > 0.0)
            {
                iteration = whole;
                p = frac;
            }
            else
            {
                iteration = Math.Max(whole - 1.0, 0.0);
                p = 1.0;
            }
        }
        else
        {
            double i = Math.Floor(local / Duration);
            iteration = i;
            p = (local / Duration) - i;
        }
        bool odd = ((long)iteration) % 2 == 1;
        return Direction switch
        {
            CssDirection.Normal => p,
            CssDirection.Reverse => 1.0 - p,
            CssDirection.Alternate => odd ? 1.0 - p : p,
            _ => odd ? p : 1.0 - p,
        };
    }

    private static double? Angle(string t)
    {
        t = t.Trim();
        if (t.EndsWith("deg", StringComparison.Ordinal)) { return SmilClock.TryNumber(t.Substring(0, t.Length - 3), out double v) ? v : null; }
        if (t.EndsWith("grad", StringComparison.Ordinal)) { return SmilClock.TryNumber(t.Substring(0, t.Length - 4), out double g) ? g * 0.9 : null; }
        if (t.EndsWith("rad", StringComparison.Ordinal)) { return SmilClock.TryNumber(t.Substring(0, t.Length - 3), out double r) ? SvgAnimValues.ToDegrees(r) : null; }
        if (t.EndsWith("turn", StringComparison.Ordinal)) { return SmilClock.TryNumber(t.Substring(0, t.Length - 4), out double u) ? u * 360.0 : null; }
        return SmilClock.TryNumber(t, out double z) && z == 0.0 ? z : null;
    }

    // A CSS length in px against a reference size for percentages
    private static double? Length(string t, double reference)
    {
        t = t.Trim();
        if (t.EndsWith('%')) { return SmilClock.TryNumber(t.Substring(0, t.Length - 1), out double p) ? p / 100.0 * reference : null; }
        if (t.EndsWith("px", StringComparison.Ordinal)) { t = t.Substring(0, t.Length - 2); }
        return SmilClock.TryNumber(t, out double v) ? v : null;
    }

    private static double? Factor(string t) => SmilClock.TryNumber(t, out double v) ? v : null;

    // A CSS transform list as (function name, numbers in px / degrees / factors); null when it
    //   does not parse
    public static List<(string Name, double[] Values)> ParseTransform(string t, double boxWidth, double boxHeight)
    {
        if (t.Trim() == "none") { return new List<(string, double[])>(); }
        var output = new List<(string, double[])>();
        string rest = t.Trim();
        while (rest.Length > 0)
        {
            int close = rest.IndexOf(')');
            if (close < 0) { return null; }
            if (!CssText.Function(rest.Substring(0, close + 1), out string name, out List<string> args)) { return null; }
            string A(int i) => i < args.Count ? args[i] : null;
            double[] v;
            switch (name)
            {
                case "translate":
                {
                    double? x = A(0) == null ? null : Length(A(0), boxWidth);
                    double? y = A(1) == null ? 0.0 : Length(A(1), boxHeight);
                    if (!x.HasValue || !y.HasValue) { return null; }
                    v = new[] { x.Value, y.Value };
                    break;
                }
                case "translateX":
                {
                    double? x = A(0) == null ? null : Length(A(0), boxWidth);
                    if (!x.HasValue) { return null; }
                    v = new[] { x.Value, 0.0 };
                    break;
                }
                case "translateY":
                {
                    double? y = A(0) == null ? null : Length(A(0), boxHeight);
                    if (!y.HasValue) { return null; }
                    v = new[] { 0.0, y.Value };
                    break;
                }
                case "scale":
                {
                    double? x = A(0) == null ? null : Factor(A(0));
                    if (!x.HasValue) { return null; }
                    double? y = A(1) == null ? x : Factor(A(1));
                    if (!y.HasValue) { return null; }
                    v = new[] { x.Value, y.Value };
                    break;
                }
                case "scaleX":
                {
                    double? x = A(0) == null ? null : Factor(A(0));
                    if (!x.HasValue) { return null; }
                    v = new[] { x.Value, 1.0 };
                    break;
                }
                case "scaleY":
                {
                    double? y = A(0) == null ? null : Factor(A(0));
                    if (!y.HasValue) { return null; }
                    v = new[] { 1.0, y.Value };
                    break;
                }
                case "rotate":
                {
                    double? a = A(0) == null ? null : Angle(A(0));
                    if (!a.HasValue) { return null; }
                    v = new[] { a.Value };
                    break;
                }
                case "skewX":
                {
                    double? a = A(0) == null ? null : Angle(A(0));
                    if (!a.HasValue) { return null; }
                    v = new[] { a.Value, 0.0 };
                    break;
                }
                case "skewY":
                {
                    double? a = A(0) == null ? null : Angle(A(0));
                    if (!a.HasValue) { return null; }
                    v = new[] { 0.0, a.Value };
                    break;
                }
                case "skew":
                {
                    double? a = A(0) == null ? null : Angle(A(0));
                    double? b = A(1) == null ? 0.0 : Angle(A(1));
                    if (!a.HasValue || !b.HasValue) { return null; }
                    v = new[] { a.Value, b.Value };
                    break;
                }
                case "matrix":
                {
                    if (args.Count != 6) { return null; }
                    v = new double[6];
                    for (int i = 0; i < 6; i++)
                    {
                        if (!SmilClock.TryNumber(args[i], out v[i])) { return null; }
                    }
                    break;
                }
                default:
                    return null;
            }
            string canonical = name switch
            {
                "translateX" or "translateY" => "translate",
                "scaleX" or "scaleY" => "scale",
                "skewX" or "skewY" => "skew",
                _ => name,
            };
            output.Add((canonical, v));
            rest = rest.Substring(close + 1).TrimStart(',', ' ').Trim();
        }
        return output;
    }

    private static double[] IdentityOf(string name) => name switch
    {
        "scale" => new[] { 1.0, 1.0 },
        "rotate" => new[] { 0.0 },
        "matrix" => new[] { 1.0, 0.0, 0.0, 1.0, 0.0, 0.0 },
        _ => new[] { 0.0, 0.0 },
    };

    private static SvgAffine TransformToMatrix(List<(string Name, double[] Values)> list)
    {
        SvgAffine m = SvgAffine.Identity;
        foreach ((string n, double[] v) in list)
        {
            SvgAffine step = n switch
            {
                "translate" => SvgAffine.Translate(v[0], v[1]),
                "scale" => SvgAffine.Scale(v[0], v[1]),
                "rotate" => SvgAffine.Rotate(SvgAnimValues.ToRadians(v[0])),
                "skew" => SvgAffine.Skew(Math.Tan(SvgAnimValues.ToRadians(v[0])), Math.Tan(SvgAnimValues.ToRadians(v[1]))),
                "matrix" => new SvgAffine(v[0], v[1], v[2], v[3], v[4], v[5]),
                _ => SvgAffine.Identity,
            };
            m = m * step;
        }
        return m;
    }

    public static CssDecomposed Decompose(SvgAffine m)
    {
        double a = m.A, b = m.B, c = m.C, d = m.D;
        double sx = Math.Sqrt((a * a) + (b * b));
        double sy = Math.Sqrt((c * c) + (d * d));
        if ((a * d) - (b * c) < 0.0)
        {
            if (a < d) { sx = -sx; }
            else { sy = -sy; }
        }
        double na = sx != 0.0 ? a / sx : a, nb = sx != 0.0 ? b / sx : b;
        double nc = sy != 0.0 ? c / sy : c, nd = sy != 0.0 ? d / sy : d;
        double angle = Math.Atan2(nb, na);
        double s = Math.Sin(angle), co = Math.Cos(angle);
        return new CssDecomposed
        {
            TranslateX = m.E,
            TranslateY = m.F,
            ScaleX = sx,
            ScaleY = sy,
            Angle = SvgAnimValues.ToDegrees(angle),
            Residual = new[] { (co * na) + (s * nb), (-s * na) + (co * nb), (co * nc) + (s * nd), (-s * nc) + (co * nd) },
        };
    }

    public static SvgAffine Recompose(CssDecomposed d)
    {
        double[] r = d.Residual;
        return SvgAffine.Translate(d.TranslateX, d.TranslateY) * SvgAffine.Rotate(SvgAnimValues.ToRadians(d.Angle))
            * new SvgAffine(r[0], r[1], r[2], r[3], 0.0, 0.0) * SvgAffine.Scale(d.ScaleX, d.ScaleY);
    }

    // CSS's interpolation of two decomposed matrices (flipped axes unflipped, never the long way round)
    public static SvgAffine LerpDecomposed(CssDecomposed a, CssDecomposed b, double t)
    {
        if ((a.ScaleX < 0.0 && b.ScaleY < 0.0) || (a.ScaleY < 0.0 && b.ScaleX < 0.0))
        {
            a.ScaleX = -a.ScaleX;
            a.ScaleY = -a.ScaleY;
            a.Angle += a.Angle < 0.0 ? 180.0 : -180.0;
        }
        if (a.Angle == 0.0) { a.Angle = 360.0; }
        if (b.Angle == 0.0) { b.Angle = 360.0; }
        if (Math.Abs(a.Angle - b.Angle) > 180.0)
        {
            if (a.Angle > b.Angle) { a.Angle -= 360.0; }
            else { b.Angle -= 360.0; }
        }
        double L(double x, double y) => x + ((y - x) * t);
        var mixed = new CssDecomposed
        {
            TranslateX = L(a.TranslateX, b.TranslateX),
            TranslateY = L(a.TranslateY, b.TranslateY),
            ScaleX = L(a.ScaleX, b.ScaleX),
            ScaleY = L(a.ScaleY, b.ScaleY),
            Angle = L(a.Angle, b.Angle),
            Residual = new[] { L(a.Residual[0], b.Residual[0]), L(a.Residual[1], b.Residual[1]), L(a.Residual[2], b.Residual[2]), L(a.Residual[3], b.Residual[3]) },
        };
        return Recompose(mixed);
    }

    // Interpolates two transform lists as CSS does: matching function lists per argument (a missing
    //   side as identity functions); different lists through the decomposed matrices
    public static SvgAffine LerpTransform(List<(string Name, double[] Values)> a, List<(string Name, double[] Values)> b, double t)
    {
        List<(string Name, double[] Values)> aFull = a.Count == 0 ? b.Select(x => (x.Name, IdentityOf(x.Name))).ToList() : a;
        List<(string Name, double[] Values)> bFull = b.Count == 0 ? a.Select(x => (x.Name, IdentityOf(x.Name))).ToList() : b;
        bool same = aFull.Count == bFull.Count;
        for (int i = 0; same && i < aFull.Count; i++)
        {
            same = aFull[i].Name == bFull[i].Name && aFull[i].Values.Length == bFull[i].Values.Length;
        }
        if (same)
        {
            var mixed = new List<(string, double[])>();
            for (int i = 0; i < aFull.Count; i++)
            {
                var v = new double[aFull[i].Values.Length];
                for (int k = 0; k < v.Length; k++) { v[k] = aFull[i].Values[k] + ((bFull[i].Values[k] - aFull[i].Values[k]) * t); }
                mixed.Add((aFull[i].Name, v));
            }
            return TransformToMatrix(mixed);
        }
        return LerpDecomposed(Decompose(TransformToMatrix(aFull)), Decompose(TransformToMatrix(bFull)), t);
    }

    private (SvgAffine Origin, double Width, double Height) OriginMatrix(SvgAnimationSceneInfo scene)
    {
        double x0, y0, width, height;
        if (FillBox)
        {
            (double X0, double Y0, double X1, double Y1)? box = scene.FillBox(TargetId);
            if (box.HasValue)
            {
                x0 = box.Value.X0;
                y0 = box.Value.Y0;
                width = box.Value.X1 - box.Value.X0;
                height = box.Value.Y1 - box.Value.Y0;
            }
            else
            {
                x0 = y0 = width = height = 0;
            }
        }
        else
        {
            x0 = scene.ViewBoxX;
            y0 = scene.ViewBoxY;
            width = scene.ViewBoxWidth;
            height = scene.ViewBoxHeight;
        }
        List<string> words = CssText.SplitWhiteSpace(Origin);
        double Coord(string w, bool horizontal)
        {
            double start = horizontal ? x0 : y0;
            double size = horizontal ? width : height;
            switch (w)
            {
                case "left":
                case "top":
                    return start;
                case "center":
                    return start + (size / 2.0);
                case "right":
                case "bottom":
                    return start + size;
                default:
                {
                    double v = Length(w, size) ?? 0.0;
                    return w.EndsWith('%') ? start + v : v;
                }
            }
        }
        string xWord = words.Count > 0 ? words[0] : "0";
        string yWord = words.Count > 1 ? words[1] : "center";
        if (words.Count == 1 && (xWord == "top" || xWord == "bottom"))
        {
            yWord = xWord;
            xWord = "center";
        }
        if (xWord == "top" || xWord == "bottom" || yWord == "left" || yWord == "right")
        {
            (xWord, yWord) = (yWord, xWord);
        }
        double ox = Coord(xWord, true);
        double oy = words.Count == 1 && xWord != "center" && xWord != "left" && xWord != "right" ? Coord("center", false) : Coord(yWord, false);
        return (SvgAffine.Translate(ox, oy), width, height);
    }

    // Writes this animation's values at `time` into the frame
    public void Apply(double time, SvgAnimationSceneInfo scene, Dictionary<string, SvgPartAnimationState> frame)
    {
        double? progress = Progress(time);
        if (!progress.HasValue) { return; }
        double p = progress.Value;
        SvgAnimationPartBase partBase = scene.Base(TargetId);
        foreach (string prop in CssStyleSheet.AnimatedProperties)
        {
            List<CssKeyframe> frames = Keyframes.Where(k => k.Values.ContainsKey(prop)).ToList();
            if (frames.Count == 0) { continue; }
            //Implicit 0% / 100% keyframes take the element's static value (null)
            var stops = new List<(double Offset, string Value, CssTimingFunction Timing)>();
            if (frames[0].Offset > 0.0) { stops.Add((0.0, null, null)); }
            foreach (CssKeyframe k in frames) { stops.Add((k.Offset, k.Values.TryGetValue(prop, out string v) ? v : null, k.Timing)); }
            if (frames[frames.Count - 1].Offset < 1.0) { stops.Add((1.0, null, null)); }
            int index = Math.Max(stops.Count - 2, 0);
            for (int i = 0; i < stops.Count - 1; i++)
            {
                if (p <= stops[i + 1].Offset) { index = i; break; }
            }
            var a = stops[index];
            var b = stops[Math.Min(index + 1, stops.Count - 1)];
            double span = b.Offset - a.Offset;
            double local = span > 0.0 ? Math.Clamp((p - a.Offset) / span, 0.0, 1.0) : 1.0;
            double eased = (a.Timing ?? Timing).Evaluate(local);
            if (!frame.TryGetValue(TargetId, out SvgPartAnimationState o))
            {
                o = new SvgPartAnimationState();
                frame[TargetId] = o;
            }
            if (prop == "transform")
            {
                (SvgAffine origin, double boxWidth, double boxHeight) = OriginMatrix(scene);
                //A missing (or unparsable) keyframe takes the element's static transform attribute,
                //  expressed so that the origin conjugation below gives it back exactly. Without a
                //  transform attribute it is `none` (an empty list, interpolated as the identity
                //  functions of the other side), as in a browser: the reference evaluator writes it
                //  as an identity matrix, which turns `to { transform: rotate(360deg) }` into no
                //  rotation at all (a 360-degree matrix is the identity); every other case gives the
                //  same values either way
                SvgAffine attr = scene.TransformAttribute(TargetId);
                List<(string, double[])> StaticList() => attr == SvgAffine.Identity
                    ? new List<(string, double[])>()
                    : new List<(string, double[])> { ("matrix", (origin.Inverse() * attr * origin).ToCoefficients()) };
                List<(string, double[])> pa = (a.Value == null ? null : ParseTransform(a.Value, boxWidth, boxHeight)) ?? StaticList();
                List<(string, double[])> pb = (b.Value == null ? null : ParseTransform(b.Value, boxWidth, boxHeight)) ?? StaticList();
                SvgAffine m = LerpTransform(pa, pb, eased);
                o.Transform = origin * m * origin.Inverse();
                continue;
            }
            SvgAnimAttr? attribute = SvgAnimValues.AttrFromName(prop);
            if (!attribute.HasValue) { continue; }
            SvgAnimValue baseValue = SvgAnimations.BaseValue(attribute.Value, partBase);
            SvgAnimValue va = (a.Value == null ? null : SvgAnimValues.Parse(attribute.Value, null, a.Value)) ?? baseValue;
            SvgAnimValue vb = (b.Value == null ? null : SvgAnimValues.Parse(attribute.Value, null, b.Value)) ?? baseValue;
            SvgAnimations.Store(o, attribute.Value, SvgAnimValues.Lerp(va, vb, eased));
        }
    }
}
