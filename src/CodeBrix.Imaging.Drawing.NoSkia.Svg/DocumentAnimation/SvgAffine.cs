using System;
using System.Globalization;
using System.Numerics;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.DocumentAnimation;
#else
namespace CodeBrix.Imaging.Drawing.Svg.DocumentAnimation;
#endif

// <summary>
// A 2D affine transform in double precision with the reference crate's conventions: the
// coefficients [a b c d e f] map (x, y) to (a x + c y + e, b x + d y + f), and A * B applies B
// FIRST, then A (the reverse of Matrix3x2's row-vector product). The document's own animations
// are evaluated in this type so their arithmetic follows the reference evaluator step for step;
// the results are handed to the public API and the DOM as Matrix3x2 or transform text.
// </summary>
internal readonly struct SvgAffine : IEquatable<SvgAffine>
{
    public static readonly SvgAffine Identity = new SvgAffine(1, 0, 0, 1, 0, 0);

    public SvgAffine(double a, double b, double c, double d, double e, double f)
    {
        A = a;
        B = b;
        C = c;
        D = d;
        E = e;
        F = f;
    }

    public double A { get; }

    public double B { get; }

    public double C { get; }

    public double D { get; }

    public double E { get; }

    public double F { get; }

    public static SvgAffine Translate(double x, double y) => new SvgAffine(1, 0, 0, 1, x, y);

    public static SvgAffine Scale(double sx, double sy) => new SvgAffine(sx, 0, 0, sy, 0, 0);

    // A rotation by an angle in RADIANS (clockwise on screen, y down)
    public static SvgAffine Rotate(double radians)
    {
        double s = Math.Sin(radians), c = Math.Cos(radians);
        return new SvgAffine(c, s, -s, c, 0, 0);
    }

    // kurbo's Affine::skew(skew_x, skew_y): [1, skew_y, skew_x, 1, 0, 0]
    public static SvgAffine Skew(double skewX, double skewY) => new SvgAffine(1, skewY, skewX, 1, 0, 0);

    public static SvgAffine operator *(SvgAffine x, SvgAffine y) => new SvgAffine(
        (x.A * y.A) + (x.C * y.B),
        (x.B * y.A) + (x.D * y.B),
        (x.A * y.C) + (x.C * y.D),
        (x.B * y.C) + (x.D * y.D),
        (x.A * y.E) + (x.C * y.F) + x.E,
        (x.B * y.E) + (x.D * y.F) + x.F);

    public double Determinant => (A * D) - (B * C);

    public SvgAffine Inverse()
    {
        double det = Determinant;
        double inv = 1.0 / det;
        return new SvgAffine(
            D * inv,
            -B * inv,
            -C * inv,
            A * inv,
            ((C * F) - (D * E)) * inv,
            ((B * E) - (A * F)) * inv);
    }

    public (double X, double Y) Apply(double x, double y) => ((A * x) + (C * y) + E, (B * x) + (D * y) + F);

    // The axis-aligned box of a rectangle (x0, y0, x1, y1) after this transform
    public (double X0, double Y0, double X1, double Y1) TransformRectBox(double x0, double y0, double x1, double y1)
    {
        (double ax, double ay) = Apply(x0, y0);
        (double bx, double by) = Apply(x1, y0);
        (double cx, double cy) = Apply(x0, y1);
        (double dx, double dy) = Apply(x1, y1);
        return (Math.Min(Math.Min(ax, bx), Math.Min(cx, dx)), Math.Min(Math.Min(ay, by), Math.Min(cy, dy)),
            Math.Max(Math.Max(ax, bx), Math.Max(cx, dx)), Math.Max(Math.Max(ay, by), Math.Max(cy, dy)));
    }

    public double[] ToCoefficients() => new[] { A, B, C, D, E, F };

    public Matrix3x2 ToMatrix() => new Matrix3x2((float)A, (float)B, (float)C, (float)D, (float)E, (float)F);

    public static SvgAffine FromMatrix(Matrix3x2 m) => new SvgAffine(m.M11, m.M12, m.M21, m.M22, m.M31, m.M32);

    // The transform as SVG transform-list text, round-trip precision
    public string ToSvgText()
    {
        CultureInfo inv = CultureInfo.InvariantCulture;
        return "matrix(" + A.ToString("R", inv) + " " + B.ToString("R", inv) + " " + C.ToString("R", inv) + " "
            + D.ToString("R", inv) + " " + E.ToString("R", inv) + " " + F.ToString("R", inv) + ")";
    }

    public bool Equals(SvgAffine other) => A == other.A && B == other.B && C == other.C && D == other.D && E == other.E && F == other.F;

    public override bool Equals(object obj) => obj is SvgAffine other && Equals(other);

    public override int GetHashCode() => HashCode.Combine(A, B, C, D, E, F);

    public static bool operator ==(SvgAffine x, SvgAffine y) => x.Equals(y);

    public static bool operator !=(SvgAffine x, SvgAffine y) => !x.Equals(y);

    // Parses an SVG transform list ("translate(5 0) rotate(30 10 10) matrix(...)"); identity for
    //   none, null for text that does not parse
    public static SvgAffine? ParseTransformList(string text)
    {
        if (String.IsNullOrWhiteSpace(text)) { return Identity; }
        SvgAffine m = Identity;
        string rest = text.Trim();
        while (rest.Length > 0)
        {
            int open = rest.IndexOf('(');
            int close = rest.IndexOf(')');
            if (open <= 0 || close < open) { return null; }
            string name = rest.Substring(0, open).Trim().TrimStart(',').Trim();
            string[] parts = rest.Substring(open + 1, close - open - 1)
                .Split(new[] { ',', ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
            var n = new double[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!Double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) { return null; }
            }
            SvgAffine step;
            switch (name)
            {
                case "matrix" when n.Length == 6:
                    step = new SvgAffine(n[0], n[1], n[2], n[3], n[4], n[5]);
                    break;
                case "translate" when n.Length == 1 || n.Length == 2:
                    step = Translate(n[0], n.Length == 2 ? n[1] : 0);
                    break;
                case "scale" when n.Length == 1 || n.Length == 2:
                    step = Scale(n[0], n.Length == 2 ? n[1] : n[0]);
                    break;
                case "rotate" when n.Length == 1:
                    step = Rotate(n[0] * Math.PI / 180.0);
                    break;
                case "rotate" when n.Length == 3:
                    step = Translate(n[1], n[2]) * Rotate(n[0] * Math.PI / 180.0) * Translate(-n[1], -n[2]);
                    break;
                case "skewX" when n.Length == 1:
                    step = Skew(Math.Tan(n[0] * Math.PI / 180.0), 0);
                    break;
                case "skewY" when n.Length == 1:
                    step = Skew(0, Math.Tan(n[0] * Math.PI / 180.0));
                    break;
                default:
                    return null;
            }
            m = m * step;
            rest = rest.Substring(close + 1).Trim().TrimStart(',').Trim();
        }
        return m;
    }
}
