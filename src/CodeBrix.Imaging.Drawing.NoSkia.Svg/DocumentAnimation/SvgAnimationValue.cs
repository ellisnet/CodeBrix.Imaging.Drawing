using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CodeBrix.SvgParse;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// The attributes (and CSS properties) a document's own animation can override
internal enum SvgAnimAttr
{
    Opacity = 0,
    FillOpacity = 1,
    StrokeOpacity = 2,
    Fill = 3,
    Stroke = 4,
    StrokeWidth = 5,
    StrokeDashoffset = 6,
    StrokeDasharray = 7,
    Visibility = 8,
    Display = 9,
    Transform = 10,
    Motion = 11,
}

// The kind of an animateTransform (or one CSS transform function)
internal enum SvgTransformType
{
    Translate = 0,
    Scale = 1,
    Rotate = 2,
    SkewX = 3,
    SkewY = 4,
}

internal enum SvgAnimValueKind
{
    Number = 0,
    Paint = 1,
    List = 2,
    Transform = 3,
    Point = 4,
    Shown = 5,
}

// <summary>
// One animated value (a port of the reference crate's svg_value.rs AnimValue): a number, a paint
// (r, g, b, a in 0..255 each, or none), a number list, an animateTransform value (its type and
// parameters: translate tx ty, scale sx sy, rotate a cx cy, skew a), a point, or shown / hidden.
// </summary>
internal sealed class SvgAnimValue : IEquatable<SvgAnimValue>
{
    private SvgAnimValue(SvgAnimValueKind kind)
    {
        Kind = kind;
    }

    public SvgAnimValueKind Kind { get; }

    public double NumberValue { get; private init; }

    // r, g, b, a; null = none
    public double[] PaintValue { get; private init; }

    public double[] ListValue { get; private init; }

    public SvgTransformType TransformKind { get; private init; }

    public double[] TransformParameters { get; private init; }

    public double X { get; private init; }

    public double Y { get; private init; }

    public bool ShownValue { get; private init; }

    public static SvgAnimValue Number(double value) => new SvgAnimValue(SvgAnimValueKind.Number) { NumberValue = value };

    public static SvgAnimValue Paint(double[] rgba) => new SvgAnimValue(SvgAnimValueKind.Paint) { PaintValue = rgba };

    public static SvgAnimValue List(double[] values) => new SvgAnimValue(SvgAnimValueKind.List) { ListValue = values };

    public static SvgAnimValue Transform(SvgTransformType type, double[] parameters)
        => new SvgAnimValue(SvgAnimValueKind.Transform) { TransformKind = type, TransformParameters = parameters };

    public static SvgAnimValue Point(double x, double y) => new SvgAnimValue(SvgAnimValueKind.Point) { X = x, Y = y };

    public static SvgAnimValue Shown(bool shown) => new SvgAnimValue(SvgAnimValueKind.Shown) { ShownValue = shown };

    public bool Equals(SvgAnimValue other)
    {
        if (other == null || other.Kind != Kind) { return false; }
        return Kind switch
        {
            SvgAnimValueKind.Number => NumberValue.Equals(other.NumberValue),
            SvgAnimValueKind.Paint => SameArray(PaintValue, other.PaintValue),
            SvgAnimValueKind.List => SameArray(ListValue, other.ListValue),
            SvgAnimValueKind.Transform => TransformKind == other.TransformKind && SameArray(TransformParameters, other.TransformParameters),
            SvgAnimValueKind.Point => X.Equals(other.X) && Y.Equals(other.Y),
            _ => ShownValue == other.ShownValue,
        };
    }

    public override bool Equals(object obj) => Equals(obj as SvgAnimValue);

    public override int GetHashCode() => (int)Kind;

    private static bool SameArray(double[] a, double[] b)
    {
        if (a == null || b == null) { return a == null && b == null; }
        return a.SequenceEqual(b);
    }
}

// <summary>
// Parsing, interpolation, addition and distance of animated values, by the SVG animation rules
// (a port of the reference crate's svg_value.rs).
// </summary>
internal static class SvgAnimValues
{
    public static SvgAnimAttr? AttrFromName(string name) => name switch
    {
        "opacity" => SvgAnimAttr.Opacity,
        "fill-opacity" => SvgAnimAttr.FillOpacity,
        "stroke-opacity" => SvgAnimAttr.StrokeOpacity,
        "fill" => SvgAnimAttr.Fill,
        "stroke" => SvgAnimAttr.Stroke,
        "stroke-width" => SvgAnimAttr.StrokeWidth,
        "stroke-dashoffset" => SvgAnimAttr.StrokeDashoffset,
        "stroke-dasharray" => SvgAnimAttr.StrokeDasharray,
        "visibility" => SvgAnimAttr.Visibility,
        "display" => SvgAnimAttr.Display,
        "transform" => SvgAnimAttr.Transform,
        _ => null,
    };

    // The SMIL / CSS name of an attribute, as the reports and the DOM spell it
    public static string NameOf(SvgAnimAttr attr) => attr switch
    {
        SvgAnimAttr.Opacity => "opacity",
        SvgAnimAttr.FillOpacity => "fill-opacity",
        SvgAnimAttr.StrokeOpacity => "stroke-opacity",
        SvgAnimAttr.Fill => "fill",
        SvgAnimAttr.Stroke => "stroke",
        SvgAnimAttr.StrokeWidth => "stroke-width",
        SvgAnimAttr.StrokeDashoffset => "stroke-dashoffset",
        SvgAnimAttr.StrokeDasharray => "stroke-dasharray",
        SvgAnimAttr.Visibility => "visibility",
        SvgAnimAttr.Display => "display",
        SvgAnimAttr.Transform => "transform",
        _ => "motion",
    };

    private static readonly char[] ListSeparators = { ',', ' ', '\t', '\n', '\r', '\f', '\v' };

    private static double[] Numbers(string text)
    {
        var output = new List<double>();
        foreach (string part in text.Split(ListSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            double? n = Number(part);
            if (!n.HasValue) { return null; }
            output.Add(n.Value);
        }
        return output.ToArray();
    }

    // A number with an optional px (or % = / 100 for opacities)
    public static double? Number(string text)
    {
        string t = text.Trim();
        if (t.EndsWith('%'))
        {
            if (!SmilClock.TryNumber(t.Substring(0, t.Length - 1).Trim(), out double p)) { return null; }
            double v = p / 100.0;
            return Double.IsFinite(v) ? v : null;
        }
        if (t.EndsWith("px", StringComparison.Ordinal)) { t = t.Substring(0, t.Length - 2); }
        if (!SmilClock.TryNumber(t.Trim(), out double value)) { return null; }
        return Double.IsFinite(value) ? value : null;
    }

    public static SvgAnimValue ParseColor(string text)
    {
        string t = text.Trim();
        if (t == "none") { return SvgAnimValue.Paint(null); }
        if (t == "transparent") { return SvgAnimValue.Paint(new[] { 0.0, 0.0, 0.0, 0.0 }); }
        if (!SvgColorText.TryParse(t, out byte r, out byte g, out byte b, out byte a)) { return null; }
        return SvgAnimValue.Paint(new double[] { r, g, b, a });
    }

    // Parses one value of `attr`; `type` is the animateTransform type
    public static SvgAnimValue Parse(SvgAnimAttr attr, SvgTransformType? type, string text)
    {
        string t = text.Trim();
        switch (attr)
        {
            case SvgAnimAttr.Opacity:
            case SvgAnimAttr.FillOpacity:
            case SvgAnimAttr.StrokeOpacity:
            {
                double? v = Number(t);
                return v.HasValue ? SvgAnimValue.Number(Math.Clamp(v.Value, 0.0, 1.0)) : null;
            }
            case SvgAnimAttr.StrokeWidth:
            case SvgAnimAttr.StrokeDashoffset:
            {
                if (t.EndsWith('%')) { return null; }
                double? v = Number(t);
                return v.HasValue ? SvgAnimValue.Number(v.Value) : null;
            }
            case SvgAnimAttr.Fill:
            case SvgAnimAttr.Stroke:
                return ParseColor(t);
            case SvgAnimAttr.StrokeDasharray:
            {
                if (t == "none") { return SvgAnimValue.List(Array.Empty<double>()); }
                double[] n = Numbers(t);
                return n == null ? null : SvgAnimValue.List(n);
            }
            case SvgAnimAttr.Visibility:
                return t switch
                {
                    "visible" => SvgAnimValue.Shown(true),
                    "hidden" or "collapse" => SvgAnimValue.Shown(false),
                    _ => null,
                };
            case SvgAnimAttr.Display:
                return SvgAnimValue.Shown(t != "none");
            case SvgAnimAttr.Transform:
            {
                double[] n = Numbers(t);
                if (n == null || !type.HasValue) { return null; }
                double[] p;
                switch (type.Value)
                {
                    case SvgTransformType.Translate when n.Length == 1: p = new[] { n[0], 0.0, 0.0 }; break;
                    case SvgTransformType.Translate when n.Length == 2: p = new[] { n[0], n[1], 0.0 }; break;
                    case SvgTransformType.Scale when n.Length == 1: p = new[] { n[0], n[0], 0.0 }; break;
                    case SvgTransformType.Scale when n.Length == 2: p = new[] { n[0], n[1], 0.0 }; break;
                    case SvgTransformType.Rotate when n.Length == 1: p = new[] { n[0], 0.0, 0.0 }; break;
                    case SvgTransformType.Rotate when n.Length == 3: p = new[] { n[0], n[1], n[2] }; break;
                    case SvgTransformType.SkewX when n.Length == 1:
                    case SvgTransformType.SkewY when n.Length == 1:
                        p = new[] { n[0], 0.0, 0.0 };
                        break;
                    default:
                        return null;
                }
                return SvgAnimValue.Transform(type.Value, p);
            }
            default:
            {
                double[] n = Numbers(t);
                return n != null && n.Length == 2 ? SvgAnimValue.Point(n[0], n[1]) : null;
            }
        }
    }

    // a + (b - a) t; values of different shapes (or none) switch at the half
    public static SvgAnimValue Lerp(SvgAnimValue a, SvgAnimValue b, double t)
    {
        double L(double x, double y) => x + ((y - x) * t);
        if (a.Kind == SvgAnimValueKind.Number && b.Kind == SvgAnimValueKind.Number)
        {
            return SvgAnimValue.Number(L(a.NumberValue, b.NumberValue));
        }
        if (a.Kind == SvgAnimValueKind.Paint && b.Kind == SvgAnimValueKind.Paint && a.PaintValue != null && b.PaintValue != null)
        {
            double[] x = a.PaintValue, y = b.PaintValue;
            return SvgAnimValue.Paint(new[] { L(x[0], y[0]), L(x[1], y[1]), L(x[2], y[2]), L(x[3], y[3]) });
        }
        if (a.Kind == SvgAnimValueKind.List && b.Kind == SvgAnimValueKind.List && a.ListValue.Length == b.ListValue.Length && a.ListValue.Length > 0)
        {
            var r = new double[a.ListValue.Length];
            for (int i = 0; i < r.Length; i++) { r[i] = L(a.ListValue[i], b.ListValue[i]); }
            return SvgAnimValue.List(r);
        }
        if (a.Kind == SvgAnimValueKind.Transform && b.Kind == SvgAnimValueKind.Transform && a.TransformKind == b.TransformKind)
        {
            double[] x = a.TransformParameters, y = b.TransformParameters;
            return SvgAnimValue.Transform(a.TransformKind, new[] { L(x[0], y[0]), L(x[1], y[1]), L(x[2], y[2]) });
        }
        if (a.Kind == SvgAnimValueKind.Point && b.Kind == SvgAnimValueKind.Point)
        {
            return SvgAnimValue.Point(L(a.X, b.X), L(a.Y, b.Y));
        }
        return t < 0.5 ? a : b;
    }

    // a + b (additive and accumulate); none and booleans do not add (b wins)
    public static SvgAnimValue Add(SvgAnimValue a, SvgAnimValue b)
    {
        if (a.Kind == SvgAnimValueKind.Number && b.Kind == SvgAnimValueKind.Number)
        {
            return SvgAnimValue.Number(a.NumberValue + b.NumberValue);
        }
        if (a.Kind == SvgAnimValueKind.Paint && b.Kind == SvgAnimValueKind.Paint && a.PaintValue != null && b.PaintValue != null)
        {
            double[] x = a.PaintValue, y = b.PaintValue;
            return SvgAnimValue.Paint(new[] { x[0] + y[0], x[1] + y[1], x[2] + y[2], Math.Max(x[3], y[3]) });
        }
        if (a.Kind == SvgAnimValueKind.List && b.Kind == SvgAnimValueKind.List && a.ListValue.Length == b.ListValue.Length)
        {
            var r = new double[a.ListValue.Length];
            for (int i = 0; i < r.Length; i++) { r[i] = a.ListValue[i] + b.ListValue[i]; }
            return SvgAnimValue.List(r);
        }
        if (a.Kind == SvgAnimValueKind.Transform && b.Kind == SvgAnimValueKind.Transform && a.TransformKind == b.TransformKind)
        {
            double[] x = a.TransformParameters, y = b.TransformParameters;
            return SvgAnimValue.Transform(a.TransformKind, new[] { x[0] + y[0], x[1] + y[1], x[2] + y[2] });
        }
        if (a.Kind == SvgAnimValueKind.Point && b.Kind == SvgAnimValueKind.Point)
        {
            return SvgAnimValue.Point(a.X + b.X, a.Y + b.Y);
        }
        return b;
    }

    // value x n (accumulate = sum: the last value times the repeat iteration)
    public static SvgAnimValue Scale(SvgAnimValue a, double n)
    {
        switch (a.Kind)
        {
            case SvgAnimValueKind.Number:
                return SvgAnimValue.Number(a.NumberValue * n);
            case SvgAnimValueKind.Paint when a.PaintValue != null:
            {
                double[] x = a.PaintValue;
                return SvgAnimValue.Paint(new[] { x[0] * n, x[1] * n, x[2] * n, x[3] });
            }
            case SvgAnimValueKind.List:
                return SvgAnimValue.List(a.ListValue.Select(v => v * n).ToArray());
            case SvgAnimValueKind.Transform:
            {
                double[] x = a.TransformParameters;
                return SvgAnimValue.Transform(a.TransformKind, new[] { x[0] * n, x[1] * n, x[2] * n });
            }
            case SvgAnimValueKind.Point:
                return SvgAnimValue.Point(a.X * n, a.Y * n);
            default:
                return a;
        }
    }

    // The distance used by calcMode="paced"
    public static double? Distance(SvgAnimValue a, SvgAnimValue b)
    {
        if (a.Kind == SvgAnimValueKind.Number && b.Kind == SvgAnimValueKind.Number)
        {
            return Math.Abs(a.NumberValue - b.NumberValue);
        }
        if (a.Kind == SvgAnimValueKind.Paint && b.Kind == SvgAnimValueKind.Paint && a.PaintValue != null && b.PaintValue != null)
        {
            double[] x = a.PaintValue, y = b.PaintValue;
            return Math.Sqrt(Math.Pow(x[0] - y[0], 2) + Math.Pow(x[1] - y[1], 2) + Math.Pow(x[2] - y[2], 2));
        }
        if (a.Kind == SvgAnimValueKind.List && b.Kind == SvgAnimValueKind.List && a.ListValue.Length == b.ListValue.Length)
        {
            double sum = 0;
            for (int i = 0; i < a.ListValue.Length; i++) { sum += Math.Pow(a.ListValue[i] - b.ListValue[i], 2); }
            return Math.Sqrt(sum);
        }
        if (a.Kind == SvgAnimValueKind.Transform && b.Kind == SvgAnimValueKind.Transform)
        {
            double[] x = a.TransformParameters, y = b.TransformParameters;
            if (a.TransformKind is SvgTransformType.Rotate or SvgTransformType.SkewX or SvgTransformType.SkewY)
            {
                return Math.Abs(x[0] - y[0]);
            }
            return Math.Sqrt(Math.Pow(x[0] - y[0], 2) + Math.Pow(x[1] - y[1], 2));
        }
        if (a.Kind == SvgAnimValueKind.Point && b.Kind == SvgAnimValueKind.Point)
        {
            return Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
        }
        return null;
    }

    // The matrix of an animateTransform value
    public static SvgAffine TransformMatrix(SvgTransformType type, double[] p) => type switch
    {
        SvgTransformType.Translate => SvgAffine.Translate(p[0], p[1]),
        SvgTransformType.Scale => SvgAffine.Scale(p[0], p[1]),
        SvgTransformType.Rotate => SvgAffine.Translate(p[1], p[2]) * SvgAffine.Rotate(ToRadians(p[0])) * SvgAffine.Translate(-p[1], -p[2]),
        SvgTransformType.SkewX => SvgAffine.Skew(Math.Tan(ToRadians(p[0])), 0.0),
        _ => SvgAffine.Skew(0.0, Math.Tan(ToRadians(p[0]))),
    };

    public static double ToRadians(double degrees) => degrees * (Math.PI / 180.0);

    public static double ToDegrees(double radians) => radians * (180.0 / Math.PI);

    // A paint value as a colour (clamped, rounded)
    public static Color ToColor(double[] v)
    {
        static byte C(double x) => (byte)Math.Clamp(Math.Round(x, MidpointRounding.AwayFromZero), 0.0, 255.0);
        return Color.FromRgba(C(v[0]), C(v[1]), C(v[2]), C(v[3]));
    }

    // A colour (or none) as a paint value
    public static SvgAnimValue FromColor(Color? c)
    {
        if (!c.HasValue) { return SvgAnimValue.Paint(null); }
        PixelFormats.Rgba32 p = c.Value.ToRgba32();
        return SvgAnimValue.Paint(new double[] { p.R, p.G, p.B, p.A });
    }
}

// <summary>
// CSS / SVG colour text: named colours and hex forms (CodeBrix.SvgParse's tables), rgb(),
// rgba(), hsl() and hsla() with numbers or percentages - the forms the reference crate's colour
// parser reads.
// </summary>
internal static class SvgColorText
{
    public static bool TryParse(string text, out byte r, out byte g, out byte b, out byte a)
    {
        r = g = b = 0;
        a = 255;
        string t = text.Trim();
        if (t.Length == 0) { return false; }
        if (SvgColor.TryParse(t, out SvgColor named) && (t[0] == '#' || SvgColor.TryFromName(t, out _)))
        {
            r = named.R;
            g = named.G;
            b = named.B;
            a = named.A;
            return true;
        }
        int open = t.IndexOf('(');
        if (open <= 0 || !t.EndsWith(')')) { return false; }
        string name = t.Substring(0, open).Trim().ToLowerInvariant();
        string[] args = t.Substring(open + 1, t.Length - open - 2)
            .Split(new[] { ',', ' ', '/', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
        if (args.Length < 3 || args.Length > 4) { return false; }
        double alpha = 1.0;
        if (args.Length == 4)
        {
            if (!TryComponent(args[3], 1.0, out alpha)) { return false; }
        }
        if (name == "rgb" || name == "rgba")
        {
            if (!TryComponent(args[0], 255.0, out double rr) || !TryComponent(args[1], 255.0, out double gg) || !TryComponent(args[2], 255.0, out double bb))
            {
                return false;
            }
            r = Byte(rr);
            g = Byte(gg);
            b = Byte(bb);
        }
        else if (name == "hsl" || name == "hsla")
        {
            string hue = args[0].EndsWith("deg", StringComparison.Ordinal) ? args[0].Substring(0, args[0].Length - 3) : args[0];
            if (!SmilClock.TryNumber(hue, out double h)) { return false; }
            if (!TryPercent(args[1], out double s) || !TryPercent(args[2], out double l)) { return false; }
            HslToRgb(h, s, l, out double rr, out double gg, out double bb);
            r = Byte(rr * 255.0);
            g = Byte(gg * 255.0);
            b = Byte(bb * 255.0);
        }
        else
        {
            return false;
        }
        a = Byte(Math.Clamp(alpha, 0.0, 1.0) * 255.0);
        return true;
    }

    private static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v, MidpointRounding.AwayFromZero), 0.0, 255.0);

    private static bool TryComponent(string text, double scale, out double value)
    {
        if (text.EndsWith('%'))
        {
            if (!SmilClock.TryNumber(text.Substring(0, text.Length - 1), out double p)) { value = 0; return false; }
            value = p / 100.0 * scale;
            return true;
        }
        return SmilClock.TryNumber(text, out value);
    }

    private static bool TryPercent(string text, out double value)
    {
        value = 0;
        string t = text.EndsWith('%') ? text.Substring(0, text.Length - 1) : text;
        if (!SmilClock.TryNumber(t, out double p)) { return false; }
        value = Math.Clamp(p / 100.0, 0.0, 1.0);
        return true;
    }

    private static void HslToRgb(double h, double s, double l, out double r, out double g, out double b)
    {
        h = ((h % 360.0) + 360.0) % 360.0 / 360.0;
        double q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        double p = (2 * l) - q;
        r = Hue(p, q, h + (1.0 / 3.0));
        g = Hue(p, q, h);
        b = Hue(p, q, h - (1.0 / 3.0));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) { t += 1; }
        if (t > 1) { t -= 1; }
        if (t < 1.0 / 6.0) { return p + ((q - p) * 6 * t); }
        if (t < 0.5) { return q; }
        if (t < 2.0 / 3.0) { return p + ((q - p) * ((2.0 / 3.0) - t) * 6); }
        return p;
    }
}
