using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Paths;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// calcMode
internal enum SmilCalcMode
{
    Discrete = 0,
    Linear = 1,
    Paced = 2,
    Spline = 3,
}

// How the value list was given
internal enum SmilValueMode
{
    // values, from-to (two values), or set's to
    Values = 0,

    // by-only and from-by: always additive (by-only from zero)
    By = 1,

    // to-only: from the underlying value to `to`
    To = 2,
}

internal enum SmilMotionRotateKind
{
    Angle = 0,
    Auto = 1,
    AutoReverse = 2,
}

// <summary>
// One SMIL animation element (animate, set, animateTransform, animateMotion) read from the
// document's XML, and its value at a phase - a port of the reference crate's smil_animation.rs.
// </summary>
internal sealed class SmilAnimation
{
    public static readonly string[] Elements = { "animate", "set", "animateTransform", "animateMotion" };

    private const string XLinkNamespace = "http://www.w3.org/1999/xlink";

    public string Element { get; private set; }

    // The id of the animation element itself (for syncbases), "" for none
    public string OwnId { get; private set; }

    // The target element in the XML
    public XElement Target { get; private set; }

    public SvgAnimAttr Attr { get; private set; }

    public SvgTransformType? Type { get; private set; }

    public SmilTiming Timing { get; private set; }

    public List<SvgAnimValue> Values { get; private set; }

    public SmilValueMode Mode { get; private set; }

    public SmilCalcMode Calc { get; private set; }

    public double[] KeyTimes { get; private set; }

    public CubicBezierEasing[] KeySplines { get; private set; }

    public bool Additive { get; private set; }

    public bool Accumulate { get; private set; }

    // animateMotion's path (the motion follows it; values are fractions of its length)
    public PathGeometry MotionPath { get; private set; }

    public SmilMotionRotateKind RotateKind { get; private set; }

    public double RotateAngle { get; private set; }

    public int Order { get; private set; }

    // Begin / end entries that are not time-based (events ...), played without (for the report)
    public List<string> IgnoredTimes { get; private set; }

    public static string Href(XElement e)
        => (string)e.Attribute("href") ?? (string)e.Attribute(XName.Get("href", XLinkNamespace));

    private static string AttrText(XElement e, string name) => (string)e.Attribute(name);

    private static XElement FindById(XDocument doc, string id)
        => doc.Descendants().FirstOrDefault(n => (string)n.Attribute("id") == id);

    // Reads one animation element; null with `why` set = why it is ignored (for the report)
    public static SmilAnimation Read(XElement e, XDocument doc, int order, out string why)
    {
        why = null;
        try
        {
            return ReadCore(e, doc, order);
        }
        catch (SmilReadException ex)
        {
            why = ex.Message;
            return null;
        }
    }

    private static SmilAnimation ReadCore(XElement e, XDocument doc, int order)
    {
        string name = e.Name.LocalName;
        string element = Elements.FirstOrDefault(n => n == name) ?? throw new SmilReadException("not an animation element");
        XElement target;
        string href = Href(e);
        if (href != null)
        {
            string trimmed = href.Trim();
            if (!trimmed.StartsWith('#')) { throw new SmilReadException($"its href '{href}' is not a '#id' reference"); }
            string id = trimmed.Substring(1);
            target = FindById(doc, id) ?? throw new SmilReadException($"its target '#{id}' does not exist");
        }
        else
        {
            target = e.Parent ?? throw new SmilReadException("it has no parent element");
        }
        SvgAnimAttr attr;
        SvgTransformType? type = null;
        if (element == "animateMotion")
        {
            attr = SvgAnimAttr.Motion;
        }
        else
        {
            string a = AttrText(e, "attributeName") ?? throw new SmilReadException("it has no attributeName");
            if (element == "animateTransform")
            {
                if (a != "transform" && a != "gradientTransform" && a != "patternTransform")
                {
                    throw new SmilReadException($"animateTransform of '{a}' is not supported (only 'transform')");
                }
                if (a != "transform") { throw new SmilReadException($"'{a}' (a paint server's transform) cannot be overridden"); }
                string t = AttrText(e, "type") ?? "translate";
                type = t switch
                {
                    "translate" => SvgTransformType.Translate,
                    "scale" => SvgTransformType.Scale,
                    "rotate" => SvgTransformType.Rotate,
                    "skewX" => SvgTransformType.SkewX,
                    "skewY" => SvgTransformType.SkewY,
                    _ => throw new SmilReadException($"the transform type '{t}' is not one of translate, scale, rotate, skewX, skewY"),
                };
                attr = SvgAnimAttr.Transform;
            }
            else
            {
                attr = SvgAnimValues.AttrFromName(a) ?? throw new SmilReadException(
                    $"the attribute '{a}' cannot be overridden (supported: opacity, fill-opacity, stroke-opacity, fill, stroke, stroke-width, stroke-dashoffset, stroke-dasharray, visibility, display)");
                if (attr == SvgAnimAttr.Transform)
                {
                    throw new SmilReadException("animate on 'transform' is not valid SMIL (use animateTransform)");
                }
            }
        }
        SmilTiming timing = ReadTiming(e);
        string attributeName = AttrText(e, "attributeName") ?? "motion";
        SvgAnimValue Parse(string t) => SvgAnimValues.Parse(attr, type, t)
            ?? throw new SmilReadException($"the value '{t}' does not parse for '{attributeName}'");
        SmilValueMode mode = SmilValueMode.Values;
        var values = new List<SvgAnimValue>();
        PathGeometry motionPath = null;
        if (element == "animateMotion")
        {
            XElement mpath = e.Elements().FirstOrDefault(c => c.Name.LocalName == "mpath");
            string pathText;
            if (mpath != null)
            {
                string h = Href(mpath);
                if (h == null || !h.StartsWith('#')) { throw new SmilReadException("its mpath has no '#id' href"); }
                string id = h.Substring(1);
                XElement p = FindById(doc, id) ?? throw new SmilReadException($"its mpath target '#{id}' does not exist");
                pathText = AttrText(p, "d") ?? throw new SmilReadException("its mpath target is not a <path> with 'd'");
            }
            else
            {
                pathText = AttrText(e, "path");
            }
            if (pathText != null)
            {
                try
                {
                    motionPath = PathGeometry.Parse(pathText);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is FormatException)
                {
                    throw new SmilReadException("its motion path does not parse");
                }
            }
        }
        if (motionPath != null)
        {
            string kp = AttrText(e, "keyPoints");
            if (kp != null)
            {
                foreach (string s in SplitSemicolons(kp))
                {
                    double? v = SvgAnimValues.Number(s);
                    if (!v.HasValue) { throw new SmilReadException($"keyPoints value '{s}' does not parse"); }
                    values.Add(SvgAnimValue.Number(Math.Clamp(v.Value, 0.0, 1.0)));
                }
            }
            else
            {
                values.Add(SvgAnimValue.Number(0.0));
                values.Add(SvgAnimValue.Number(1.0));
            }
        }
        else if (element == "set")
        {
            values.Add(Parse(AttrText(e, "to") ?? throw new SmilReadException("set has no 'to'")));
        }
        else if (AttrText(e, "values") is string list)
        {
            values.AddRange(SplitSemicolons(list).Select(Parse));
        }
        else
        {
            string fromText = AttrText(e, "from"), toText = AttrText(e, "to"), byText = AttrText(e, "by");
            SvgAnimValue from = fromText == null ? null : Parse(fromText);
            SvgAnimValue to = toText == null ? null : Parse(toText);
            SvgAnimValue by = byText == null ? null : Parse(byText);
            if (from != null && to != null)
            {
                values.Add(from);
                values.Add(to);
            }
            else if (from != null && by != null)
            {
                values.Add(from);
                values.Add(SvgAnimValues.Add(from, by));
            }
            else if (from == null && to != null)
            {
                mode = SmilValueMode.To;
                values.Add(to);
            }
            else if (from == null && by != null)
            {
                mode = SmilValueMode.By;
                values.Add(SvgAnimValues.Scale(by, 0.0));
                values.Add(by);
            }
            else
            {
                throw new SmilReadException("it has none of values, from/to, from/by, to or by");
            }
        }
        if (values.Count == 0) { throw new SmilReadException("its value list is empty"); }
        SmilCalcMode defaultCalc = element == "animateMotion" ? SmilCalcMode.Paced : SmilCalcMode.Linear;
        string calcText = AttrText(e, "calcMode");
        SmilCalcMode calc = calcText switch
        {
            null => defaultCalc,
            "discrete" => SmilCalcMode.Discrete,
            "linear" => SmilCalcMode.Linear,
            "paced" => SmilCalcMode.Paced,
            "spline" => SmilCalcMode.Spline,
            _ => throw new SmilReadException($"calcMode '{calcText}' is not one of discrete, linear, paced, spline"),
        };
        if (element == "set" || attr == SvgAnimAttr.Visibility || attr == SvgAnimAttr.Display)
        {
            calc = SmilCalcMode.Discrete;
        }
        double[] keyTimes = null;
        if (AttrText(e, "keyTimes") is string kt)
        {
            var k = new List<double>();
            foreach (string s in SplitSemicolons(kt))
            {
                if (!SmilClock.TryNumber(s, out double v)) { throw new SmilReadException($"keyTimes value '{s}' does not parse"); }
                k.Add(v);
            }
            keyTimes = k.ToArray();
            bool ok = keyTimes.Length == values.Count && keyTimes.Length > 0 && keyTimes[0] == 0.0
                && Enumerable.Range(0, Math.Max(0, keyTimes.Length - 1)).All(i => keyTimes[i] <= keyTimes[i + 1])
                && (calc == SmilCalcMode.Discrete || keyTimes[keyTimes.Length - 1] == 1.0);
            if (!ok && calc != SmilCalcMode.Paced)
            {
                throw new SmilReadException("its keyTimes do not match its values (same count, starting at 0, never decreasing, ending at 1 unless discrete)");
            }
        }
        CubicBezierEasing[] keySplines = null;
        if (calc == SmilCalcMode.Spline)
        {
            string k = AttrText(e, "keySplines") ?? throw new SmilReadException("calcMode spline without keySplines");
            var output = new List<CubicBezierEasing>();
            foreach (string g in SplitSemicolons(k))
            {
                var n = new List<double>();
                foreach (string s in g.Split(new[] { ',', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (SmilClock.TryNumber(s, out double v)) { n.Add(v); }
                }
                if (n.Count != 4) { throw new SmilReadException($"keySplines entry '{g}' is not four numbers"); }
                try
                {
                    output.Add(new CubicBezierEasing(n[0], n[1], n[2], n[3]));
                }
                catch (ArgumentOutOfRangeException)
                {
                    throw new SmilReadException($"keySplines entry '{g}' is outside 0..1");
                }
            }
            if (output.Count + 1 != values.Count) { throw new SmilReadException("keySplines must have one entry fewer than values"); }
            keySplines = output.ToArray();
        }
        string rotateText = AttrText(e, "rotate");
        SmilMotionRotateKind rotateKind = SmilMotionRotateKind.Angle;
        double rotateAngle = 0.0;
        if (rotateText == "auto") { rotateKind = SmilMotionRotateKind.Auto; }
        else if (rotateText == "auto-reverse") { rotateKind = SmilMotionRotateKind.AutoReverse; }
        else if (rotateText != null && !SmilClock.TryNumber(rotateText.Trim(), out rotateAngle))
        {
            throw new SmilReadException($"rotate '{rotateText}' is not auto, auto-reverse or a number");
        }
        bool additive = mode switch
        {
            SmilValueMode.By => true,
            SmilValueMode.To => false,
            _ => AttrText(e, "additive") == "sum" && element != "set",
        };
        bool accumulate = AttrText(e, "accumulate") == "sum" && mode != SmilValueMode.To && element != "set";
        List<string> ignored = timing.Begin.Concat(timing.EndList).Where(s => s.Kind == SmilTimeSpecKind.Ignored).Select(s => s.Text).ToList();
        return new SmilAnimation
        {
            Element = element,
            OwnId = AttrText(e, "id") ?? String.Empty,
            Target = target,
            Attr = attr,
            Type = type,
            Timing = timing,
            Values = values,
            Mode = mode,
            Calc = calc,
            KeyTimes = keyTimes,
            KeySplines = keySplines,
            Additive = additive,
            Accumulate = accumulate,
            MotionPath = motionPath,
            RotateKind = rotateKind,
            RotateAngle = rotateAngle,
            Order = order,
            IgnoredTimes = ignored,
        };
    }

    private static IEnumerable<string> SplitSemicolons(string text)
        => text.Split(';').Select(s => s.Trim()).Where(s => s.Length > 0);

    private static SmilTiming ReadTiming(XElement e)
    {
        List<SmilTimeSpec> begin = SmilClock.TimeList(AttrText(e, "begin") ?? "0s");
        List<SmilTimeSpec> end = AttrText(e, "end") is string endText ? SmilClock.TimeList(endText) : new List<SmilTimeSpec>();
        string durText = AttrText(e, "dur");
        double? dur = null;
        if (durText != null && durText != "indefinite" && durText != "media")
        {
            double? d = SmilClock.Clock(durText);
            if (!d.HasValue || d.Value <= 0.0) { throw new SmilReadException($"dur '{durText}' is not a positive clock value"); }
            dur = d;
        }
        string rcText = AttrText(e, "repeatCount");
        double? repeatCount = null;
        if (rcText == "indefinite")
        {
            repeatCount = Double.PositiveInfinity;
        }
        else if (rcText != null)
        {
            if (!SmilClock.TryNumber(rcText.Trim(), out double n) || !(n > 0.0))
            {
                throw new SmilReadException($"repeatCount '{rcText}' is not a positive number");
            }
            repeatCount = n;
        }
        string rdText = AttrText(e, "repeatDur");
        double? repeatDur = null;
        if (rdText == "indefinite")
        {
            repeatDur = Double.PositiveInfinity;
        }
        else if (rdText != null)
        {
            repeatDur = SmilClock.Clock(rdText) ?? throw new SmilReadException($"repeatDur '{rdText}' is not a clock value");
        }
        double min = (AttrText(e, "min") is string minText ? SmilClock.Clock(minText) : null) ?? 0.0;
        string maxText = AttrText(e, "max");
        double max = maxText == null || maxText == "indefinite" ? Double.PositiveInfinity : (SmilClock.Clock(maxText) ?? Double.PositiveInfinity);
        SmilRestart restart = AttrText(e, "restart") switch
        {
            "never" => SmilRestart.Never,
            "whenNotActive" => SmilRestart.WhenNotActive,
            _ => SmilRestart.Always,
        };
        if (!begin.Any(b => b.IsTimeBased))
        {
            List<string> ignored = begin.Where(b => b.Kind == SmilTimeSpecKind.Ignored).Select(b => b.Text).ToList();
            throw new SmilReadException("it has no time-based begin (begin=\"" + (ignored.Count == 0 ? "indefinite" : String.Join(";", ignored))
                + "\": events and other non-time begins are not played)");
        }
        return new SmilTiming
        {
            Begin = begin,
            EndList = end,
            Dur = dur,
            RepeatCount = repeatCount,
            RepeatDur = repeatDur,
            Min = min,
            Max = Math.Max(max, min),
            Restart = restart,
            Freeze = AttrText(e, "fill") == "freeze",
        };
    }

    // The value list's position at progress p (0..1)
    public static SvgAnimValue Interpolate(IReadOnlyList<SvgAnimValue> values, SmilCalcMode calc, double[] keyTimes, CubicBezierEasing[] keySplines, double p)
    {
        int n = values.Count;
        if (n == 1) { return values[0]; }
        p = Math.Clamp(p, 0.0, 1.0);
        switch (calc)
        {
            case SmilCalcMode.Discrete:
            {
                int i;
                if (keyTimes != null)
                {
                    i = 0;
                    for (int k = keyTimes.Length - 1; k >= 0; k--)
                    {
                        if (keyTimes[k] <= p) { i = k; break; }
                    }
                }
                else
                {
                    i = Math.Min((int)Math.Floor(p * n), n - 1);
                }
                return values[i];
            }
            case SmilCalcMode.Paced:
            {
                var d = new double[n - 1];
                double total = 0;
                for (int i = 0; i < n - 1; i++)
                {
                    d[i] = SvgAnimValues.Distance(values[i], values[i + 1]) ?? 0.0;
                    total += d[i];
                }
                if (total <= 0.0) { return values[0]; }
                double target = p * total;
                double at = 0.0;
                for (int i = 0; i < d.Length; i++)
                {
                    double seg = d[i];
                    if (target <= at + seg || i == d.Length - 1)
                    {
                        double local = seg > 0.0 ? (target - at) / seg : 0.0;
                        return SvgAnimValues.Lerp(values[i], values[i + 1], Math.Clamp(local, 0.0, 1.0));
                    }
                    at += seg;
                }
                return values[n - 1];
            }
            default:
            {
                double[] k = keyTimes;
                if (k == null)
                {
                    k = new double[n];
                    for (int i = 0; i < n; i++) { k[i] = i / (double)(n - 1); }
                }
                int index = n - 2;
                for (int i = 0; i < n - 1; i++)
                {
                    if (p <= k[i + 1]) { index = i; break; }
                }
                double span = k[index + 1] - k[index];
                double local = span > 0.0 ? (p - k[index]) / span : 1.0;
                if (keySplines != null) { local = keySplines[index].Evaluate(local); }
                return SvgAnimValues.Lerp(values[index], values[index + 1], local);
            }
        }
    }

    // The value at a phase, before additive composition (`underlying` = the value below it in the
    //   sandwich, for to-animations)
    public SvgAnimValue Value(double simple, double iteration, SvgAnimValue underlying)
    {
        double p = Timing.Dur.HasValue && Timing.Dur.Value > 0.0 ? simple / Timing.Dur.Value : 0.0;
        if (Mode == SmilValueMode.To)
        {
            SvgAnimValue to = Values[0];
            if (Calc == SmilCalcMode.Discrete) { return p < 0.5 ? underlying : to; }
            return SvgAnimValues.Lerp(underlying, to, p);
        }
        SvgAnimValue v = Interpolate(Values, Calc, KeyTimes, KeySplines, p);
        if (Accumulate && iteration > 0.0)
        {
            v = SvgAnimValues.Add(v, SvgAnimValues.Scale(Values[Values.Count - 1], iteration));
        }
        return v;
    }

    // animateMotion's matrix at a phase
    public SvgAffine MotionMatrix(double simple, double iteration)
    {
        double p = Timing.Dur.HasValue && Timing.Dur.Value > 0.0 ? simple / Timing.Dur.Value : 0.0;
        double x, y, dir;
        if (MotionPath != null)
        {
            SmilCalcMode calc = Calc == SmilCalcMode.Paced && Values.Count == 2 ? SmilCalcMode.Linear : Calc;
            SvgAnimValue at = Interpolate(Values, calc, KeyTimes, KeySplines, p);
            double f = at.Kind == SvgAnimValueKind.Number ? at.NumberValue : 0.0;
            PathPoint pt = MotionPath.GetPointAt((float)f);
            x = pt.Position.X;
            y = pt.Position.Y;
            if (Accumulate && iteration > 0.0)
            {
                PathPoint end = MotionPath.GetPointAt(1f);
                x += end.Position.X * iteration;
                y += end.Position.Y * iteration;
            }
            dir = Math.Atan2(pt.Tangent.Y, pt.Tangent.X);
        }
        else
        {
            SvgAnimValue origin = SvgAnimValue.Point(0.0, 0.0);
            SvgAnimValue v = Value(simple, iteration, origin);
            x = v.Kind == SvgAnimValueKind.Point ? v.X : 0.0;
            y = v.Kind == SvgAnimValueKind.Point ? v.Y : 0.0;
            double span = Timing.Dur ?? 1.0;
            SvgAnimValue ahead = Value(Math.Min(simple + (1e-4 * span), span), iteration, origin);
            SvgAnimValue behind = Value(Math.Max(simple - (1e-4 * span), 0.0), iteration, origin);
            if (ahead.Kind == SvgAnimValueKind.Point && behind.Kind == SvgAnimValueKind.Point
                && Math.Abs(ahead.X - behind.X) + Math.Abs(ahead.Y - behind.Y) > 1e-12)
            {
                dir = Math.Atan2(ahead.Y - behind.Y, ahead.X - behind.X);
            }
            else
            {
                dir = 0.0;
            }
        }
        double angle = RotateKind switch
        {
            SmilMotionRotateKind.Auto => dir,
            SmilMotionRotateKind.AutoReverse => dir + Math.PI,
            _ => SvgAnimValues.ToRadians(RotateAngle),
        };
        return SvgAffine.Translate(x, y) * SvgAffine.Rotate(angle);
    }

    private sealed class SmilReadException : Exception
    {
        public SmilReadException(string message)
            : base(message)
        {
        }
    }
}

internal static class SmilFormat
{
    public static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}
