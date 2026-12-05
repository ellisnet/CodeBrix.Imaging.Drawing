// Copyright 2024 the Velato Authors
// SPDX-License-Identifier: Apache-2.0 OR MIT

using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Lottie.Internal;

namespace CodeBrix.Imaging.Drawing.Lottie.Velato; //was previously: velato::runtime::model (mod.rs, animated.rs, fixed.rs, spline.rs);

//A Lottie document as evaluated: the composition's size and timing, its precompositions and image
//  assets, and its layers
internal sealed class LottieComposition
{
    public double FrameStart;
    public double FrameEnd;
    public double FrameRate;
    public double Width;
    public double Height;
    public readonly Dictionary<string, LottieLayer[]> Assets = new Dictionary<string, LottieLayer[]>(StringComparer.Ordinal);
    public readonly Dictionary<string, LottieImageAssetModel> Images = new Dictionary<string, LottieImageAssetModel>(StringComparer.Ordinal);
    public LottieLayer[] Layers = Array.Empty<LottieLayer>();
}

//An image asset: its id and authored size
internal sealed class LottieImageAssetModel
{
    public string Id;
    public double? Width;
    public double? Height;
}

//What a layer holds
internal enum LottieContentKind
{
    None = 0,
    Instance = 1,
    Image = 2,
    Shapes = 3,
}

//How a layer is matted by the layer it names: its content kept where the matte covers (SourceIn),
//  where it does not (SourceOut), or composited normally
internal enum LottieMatteBlend
{
    Normal = 0,
    SourceIn = 1,
    SourceOut = 2,
}

//A layer
internal sealed class LottieLayer
{
    public string Name = string.Empty;
    public int? Parent;
    public LottieTransformModel Transform = LottieTransformModel.Default;
    public LottieValue Opacity = LottieValue.FromFixed(100d);
    public double Width;
    public double Height;
    public LottieBlendMode? BlendMode;
    public double FrameStart;
    public double FrameEnd;
    public double Stretch = 1d;
    public double StartFrame;
    public readonly List<LottieGeometry> Masks = new List<LottieGeometry>();
    public bool IsMask;
    public bool HasMatte;
    public LottieMatteBlend MatteBlend;
    public int MatteIndex;
    public LottieContentKind Content;
    public string ContentName;
    public List<LottieShape> Shapes;

    //Range contains: start <= frame < end
    public bool IsActiveAt(double frame) => frame >= FrameStart && frame < FrameEnd;
}

//A position: one two-component value or separate X and Y values
internal sealed class LottiePosition
{
    public LottieValue Value;
    public LottieValue X;
    public LottieValue Y;

    public static LottiePosition Of(LottieValue value) => new LottiePosition { Value = value };

    public static LottiePosition Split(LottieValue x, LottieValue y) => new LottiePosition { X = x, Y = y };

    public LottiePoint Evaluate(double frame) => Value != null
        ? Value.Point(frame)
        : new LottiePoint(X.Scalar(frame), Y.Scalar(frame));
}

//A layer's, a group's or a repeater's transform: anchor, position, rotation (degrees), scale
//  (percent), skew (degrees) and skew axis (degrees)
internal sealed class LottieTransformModel
{
    public LottieValue Anchor = LottieValue.FromFixed(0d, 0d);
    public LottiePosition Position = LottiePosition.Of(LottieValue.FromFixed(0d, 0d));
    public LottieValue Rotation = LottieValue.FromFixed(0d);
    public LottieValue Scale = LottieValue.FromFixed(100d, 100d);
    public LottieValue Skew = LottieValue.FromFixed(0d);
    public LottieValue SkewAngle = LottieValue.FromFixed(0d);

    public static LottieTransformModel Default => new LottieTransformModel();

    //translate(position) x rotate x skew x scale x translate(-anchor)
    public LottieAffine Evaluate(double frame)
    {
        LottiePoint anchor = Anchor.Point(frame);
        LottiePoint position = Position.Evaluate(frame);
        double rotation = Rotation.Scalar(frame);
        LottiePoint scale = Scale.Point(frame);
        double skew = Skew.Scalar(frame);
        double skewAngle = SkewAngle.Scalar(frame);
        LottieAffine skewMatrix = LottieAffine.Identity;
        if (skew != 0d)
        {
            double k = ToRadians(skew);
            double angle = ToRadians(skewAngle);
            skewMatrix = LottieAffine.Rotate(-angle) * LottieAffine.Skew(Math.Tan(k), 0d) * LottieAffine.Rotate(angle);
        }
        return LottieAffine.Translate(position.X, position.Y)
            * LottieAffine.Rotate(ToRadians(rotation))
            * skewMatrix
            * LottieAffine.Scale(scale.X / 100d, scale.Y / 100d)
            * LottieAffine.Translate(-anchor.X, -anchor.Y);
    }

    public static double ToRadians(double degrees) => degrees * (Math.PI / 180d);
}

//The kind of a geometry
internal enum LottieGeometryKind
{
    Fixed = 0,
    Rect = 1,
    Ellipse = 2,
    Spline = 3,
    Star = 4,
}

//One keyframe of an animated path: its points (vertex, in tangent, out tangent per vertex) and
//  optionally its own end points (old-format "e")
internal sealed class LottieSplineKeyframe
{
    public LottiePoint[] Start;
    public LottiePoint[] End;
}

//A shape's geometry: a fixed path, a rectangle, an ellipse, an animated path or a star / polygon
internal sealed class LottieGeometry
{
    public LottieGeometryKind Kind;
    public LottiePathElement[] FixedPath;
    public LottieValue Position;
    public LottieValue Size;
    public LottieValue CornerRadius;
    public bool IsClosed;
    public LottieTime[] SplineTimes;
    public LottieSplineKeyframe[] SplineValues;
    public bool IsPolygon;
    public LottieValue InnerRadius;
    public LottieValue InnerRoundness;
    public LottieValue OuterRadius;
    public LottieValue OuterRoundness;
    public LottieValue Rotation;
    public LottieValue Points;

    public void Evaluate(double frame, List<LottiePathElement> path)
    {
        switch (Kind)
        {
            case LottieGeometryKind.Fixed:
                path.AddRange(FixedPath);
                break;
            case LottieGeometryKind.Rect:
                EvaluateRect(frame, path);
                break;
            case LottieGeometryKind.Ellipse:
                EvaluateEllipse(frame, path);
                break;
            case LottieGeometryKind.Spline:
                EvaluateSpline(frame, path);
                break;
            case LottieGeometryKind.Star:
                EvaluateStar(frame, path);
                break;
        }
    }

    //The rounded rectangle about a centre: the reference's path - from (x0, y0 + r) clockwise in a
    //  y-down space, each corner a quarter arc (radius clamped to half the shorter side)
    private void EvaluateRect(double frame, List<LottiePathElement> path)
    {
        LottiePoint center = Position.Point(frame);
        LottiePoint size = Size.Point(frame);
        double x0 = center.X - (size.X * 0.5d);
        double y0 = center.Y - (size.Y * 0.5d);
        double x1 = x0 + size.X;
        double y1 = y0 + size.Y;
        double left = Math.Min(x0, x1), right = Math.Max(x0, x1), top = Math.Min(y0, y1), bottom = Math.Max(y0, y1);
        double r = Math.Min(Math.Abs(CornerRadius.Scalar(frame)), Math.Min(right - left, bottom - top) / 2d);
        if (!(r > 0d)) { r = 0d; }
        path.Add(LottiePathElement.MoveTo(new LottiePoint(left, top + r)));
        AppendArc(path, new LottiePoint(left + r, top + r), r, r, 0d, Math.PI, Math.PI / 2d, 0.1d);
        path.Add(LottiePathElement.LineTo(new LottiePoint(right - r, top)));
        AppendArc(path, new LottiePoint(right - r, top + r), r, r, 0d, 1.5d * Math.PI, Math.PI / 2d, 0.1d);
        path.Add(LottiePathElement.LineTo(new LottiePoint(right, bottom - r)));
        AppendArc(path, new LottiePoint(right - r, bottom - r), r, r, 0d, 0d, Math.PI / 2d, 0.1d);
        path.Add(LottiePathElement.LineTo(new LottiePoint(left + r, bottom)));
        AppendArc(path, new LottiePoint(left + r, bottom - r), r, r, 0d, Math.PI / 2d, Math.PI / 2d, 0.1d);
        path.Add(LottiePathElement.Close());
    }

    //The ellipse as the reference draws it: a whole turn from angle 0 of its larger axis (an open
    //  path that ends where it starts)
    private void EvaluateEllipse(double frame, List<LottiePathElement> path)
    {
        LottiePoint center = Position.Point(frame);
        LottiePoint size = Size.Point(frame);
        double rx = Math.Abs(size.X * 0.5d);
        double ry = Math.Abs(size.Y * 0.5d);
        double rotation = 0d;
        double major = rx;
        double minor = ry;
        if (ry > rx)
        {
            //The larger radius first, turned a quarter (what the reference's decomposition gives)
            rotation = Math.PI / 2d;
            major = ry;
            minor = rx;
        }
        LottiePoint start = Sample(center, major, minor, rotation, 0d);
        path.Add(LottiePathElement.MoveTo(start));
        AppendArc(path, center, major, minor, rotation, 0d, 2d * Math.PI, 0.1d);
    }

    //Cubic segments of an elliptical arc, as many as the reference's tolerance rule asks for
    //  (translated from kurbo 0.13.1's Arc::append_iter, arc.rs; Copyright 2019 the Kurbo Authors,
    //  Apache-2.0 OR MIT - see THIRD-PARTY-NOTICES.txt)
    internal static void AppendArc(List<LottiePathElement> path, LottiePoint center, double rx, double ry, double xRotation,
        double startAngle, double sweepAngle, double tolerance)
    {
        double sign = Math.Sign(sweepAngle);
        double scaledErr = Math.Max(rx, ry) / tolerance;
        double nErr = Math.Max(Math.Pow(1.1163d * scaledErr, 1d / 6d), 3.999_999d);
        double n = Math.Ceiling(nErr * Math.Abs(sweepAngle) * (1d / (2d * Math.PI)));
        if (!(n >= 1d)) { n = 1d; }
        double angleStep = sweepAngle / n;
        double armLength = (4d / 3d) * Math.Abs(Math.Tan(0.25d * angleStep)) * sign;
        double angle0 = startAngle;
        LottiePoint p0 = Offset(rx, ry, xRotation, angle0);
        int count = (int)n;
        for (int i = 0; i < count; i++)
        {
            double angle1 = angle0 + angleStep;
            LottiePoint d0 = Offset(rx, ry, xRotation, angle0 + (Math.PI / 2d));
            var p1 = new LottiePoint(p0.X + (armLength * d0.X), p0.Y + (armLength * d0.Y));
            LottiePoint p3 = Offset(rx, ry, xRotation, angle1);
            LottiePoint d1 = Offset(rx, ry, xRotation, angle1 + (Math.PI / 2d));
            var p2 = new LottiePoint(p3.X - (armLength * d1.X), p3.Y - (armLength * d1.Y));
            if (rx == 0d && ry == 0d)
            {
                //A corner without a radius: the reference's degenerate curve has no length or area
                angle0 = angle1;
                p0 = p3;
                continue;
            }
            path.Add(LottiePathElement.CurveTo(
                new LottiePoint(center.X + p1.X, center.Y + p1.Y),
                new LottiePoint(center.X + p2.X, center.Y + p2.Y),
                new LottiePoint(center.X + p3.X, center.Y + p3.Y)));
            angle0 = angle1;
            p0 = p3;
        }
    }

    private static LottiePoint Offset(double rx, double ry, double rotation, double angle)
    {
        double u = rx * Math.Cos(angle);
        double v = ry * Math.Sin(angle);
        if (rotation == 0d) { return new LottiePoint(u, v); }
        double s = Math.Sin(rotation);
        double c = Math.Cos(rotation);
        return new LottiePoint((u * c) - (v * s), (u * s) + (v * c));
    }

    private static LottiePoint Sample(LottiePoint center, double rx, double ry, double rotation, double angle)
    {
        LottiePoint o = Offset(rx, ry, rotation, angle);
        return new LottiePoint(center.X + o.X, center.Y + o.Y);
    }

    //An animated path: the points interpolated between two keyframes (linearly in the weight - the
    //  reference does not ease a path's morph)
    private void EvaluateSpline(double frame, List<LottiePathElement> path)
    {
        if (!LottieTime.FramesAndWeight(SplineTimes, frame, out int ix0, out int ix1, out double t, out _, out bool hold)) { return; }
        if (hold) { t = 0d; }
        if (ix0 >= SplineValues.Length || ix1 >= SplineValues.Length) { return; }
        LottieSplineKeyframe from = SplineValues[ix0];
        LottieSplineKeyframe to = SplineValues[ix1];
        LottiePoint[] toPoints = from.End ?? to.Start;
        LottiePoint[] fromPoints = from.Start;
        int count = Math.Min(fromPoints.Length, toPoints.Length);
        if (double.IsNaN(t)) { t = 1d; }
        var points = new LottiePoint[count];
        for (int i = 0; i < count; i++) { points[i] = fromPoints[i].Lerp(toPoints[i], t); }
        SplineToPath(points, IsClosed, path);
    }

    //A spline (vertex, in tangent, out tangent per vertex; tangents relative) as a path
    internal static void SplineToPath(LottiePoint[] points, bool isClosed, List<LottiePathElement> path)
    {
        if (points.Length == 0) { return; }
        path.Add(LottiePathElement.MoveTo(points[0]));
        int vertices = points.Length / 3;
        void AddElement(int fromVertex, int toVertex)
        {
            int fromIndex = 3 * fromVertex;
            int toIndex = 3 * toVertex;
            LottiePoint p0 = points[fromIndex];
            LottiePoint p1 = points[toIndex];
            var c0 = new LottiePoint(points[fromIndex + 2].X + p0.X, points[fromIndex + 2].Y + p0.Y);
            var c1 = new LottiePoint(points[toIndex + 1].X + p1.X, points[toIndex + 1].Y + p1.Y);
            if (c0.Equals(p0) && c1.Equals(p1))
            {
                path.Add(LottiePathElement.LineTo(p1));
            }
            else
            {
                path.Add(LottiePathElement.CurveTo(c0, c1, p1));
            }
        }
        for (int i = 1; i < vertices; i++) { AddElement(i - 1, i); }
        if (isClosed && vertices != 0)
        {
            AddElement(vertices - 1, 0);
            path.Add(LottiePathElement.Close());
        }
    }

    //A star or a regular polygon (roundness as tangent handles along the circle)
    private void EvaluateStar(double frame, List<LottiePathElement> path)
    {
        LottiePoint center = Position.Point(frame);
        double pointCount = Math.Round(Points.Scalar(frame), MidpointRounding.AwayFromZero);
        if (!(pointCount >= 1d)) { return; }
        int numPoints = (int)Math.Min(pointCount, 100000d);
        double rotationDegrees = Rotation.Scalar(frame);
        double outerRadius = OuterRadius.Scalar(frame);
        double outerRoundness = OuterRoundness.Scalar(frame) / 100d;
        bool isStar = !IsPolygon;
        double innerRadius = isStar ? InnerRadius.Scalar(frame) : outerRadius;
        double innerRoundness = isStar ? InnerRoundness.Scalar(frame) / 100d : 0d;
        double anglePerPoint = (2d * Math.PI) / numPoints;
        double halfAngle = anglePerPoint / 2d;
        double rotationRadians = LottieTransformModel.ToRadians(rotationDegrees) - (Math.PI / 2d);
        int totalVertices = isStar ? numPoints * 2 : numPoints;
        double vertexAngleStep = isStar ? halfAngle : anglePerPoint;
        var vertices = new (LottiePoint Point, LottiePoint In, LottiePoint Out)[totalVertices];
        double currentAngle = rotationRadians;
        for (int i = 0; i < totalVertices; i++)
        {
            bool outer = !isStar || i % 2 == 0;
            double radius = outer ? outerRadius : innerRadius;
            double roundness = outer ? outerRoundness : innerRoundness;
            double x = center.X + (radius * Math.Cos(currentAngle));
            double y = center.Y + (radius * Math.Sin(currentAngle));
            LottiePoint inPoint;
            LottiePoint outPoint;
            if (Math.Abs(roundness) > 1e-6)
            {
                double tangentLength = radius * Math.Tan(vertexAngleStep / 2d) * roundness * 4d / 3d;
                double perpX = -Math.Sin(currentAngle);
                double perpY = Math.Cos(currentAngle);
                inPoint = new LottiePoint(x - (tangentLength * perpX), y - (tangentLength * perpY));
                outPoint = new LottiePoint(x + (tangentLength * perpX), y + (tangentLength * perpY));
            }
            else
            {
                inPoint = new LottiePoint(x, y);
                outPoint = new LottiePoint(x, y);
            }
            vertices[i] = (new LottiePoint(x, y), inPoint, outPoint);
            currentAngle += vertexAngleStep;
        }
        path.Add(LottiePathElement.MoveTo(vertices[0].Point));
        for (int i = 1; i < vertices.Length; i++)
        {
            LottiePoint prevOut = vertices[i - 1].Out;
            LottiePoint currIn = vertices[i].In;
            LottiePoint curr = vertices[i].Point;
            LottiePoint prev = vertices[i - 1].Point;
            if (Near(prevOut, prev) && Near(currIn, curr))
            {
                path.Add(LottiePathElement.LineTo(curr));
            }
            else
            {
                path.Add(LottiePathElement.CurveTo(prevOut, currIn, curr));
            }
        }
        var last = vertices[vertices.Length - 1];
        var first = vertices[0];
        if (!(Near(last.Out, last.Point) && Near(first.In, first.Point)))
        {
            path.Add(LottiePathElement.CurveTo(last.Out, first.In, first.Point));
        }
        path.Add(LottiePathElement.Close());
    }

    private static bool Near(LottiePoint a, LottiePoint b) => Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;
}

//A stroke's evaluated values
internal sealed class LottieStrokeValues
{
    public double Width;
    public LottieLineCap Cap;
    public LottieLineJoin Join;
    public double MiterLimit;
    public float[] Dashes;
    public float DashOffset;
}

//A stroke's model: width (animated), caps, joins, miter limit, and (beyond the reference) dashes
internal sealed class LottieStrokeModel
{
    public LottieValue Width;
    public LottieLineCap Cap;
    public LottieLineJoin Join;
    public double MiterLimit = 4d;
    public LottieValue[] Dashes;
    public LottieValue DashOffset;

    public LottieStrokeValues Evaluate(double frame)
    {
        var values = new LottieStrokeValues { Width = Width.Scalar(frame), Cap = Cap, Join = Join, MiterLimit = MiterLimit };
        if (Dashes != null && Dashes.Length > 0)
        {
            var dashes = new float[Dashes.Length % 2 == 0 ? Dashes.Length : Dashes.Length * 2];
            double sum = 0d;
            bool valid = true;
            for (int i = 0; i < dashes.Length; i++)
            {
                double v = Dashes[i % Dashes.Length].Scalar(frame);
                if (!double.IsFinite(v) || v < 0d) { valid = false; break; }
                dashes[i] = (float)v;
                sum += v;
            }
            if (valid && sum > 0d)
            {
                values.Dashes = dashes;
                values.DashOffset = DashOffset == null ? 0f : (float)DashOffset.Scalar(frame);
            }
        }
        return values;
    }
}

//A gradient stop: offset and straight-alpha colour (0..1, single precision as the reference keeps them)
internal readonly struct LottieStopValue
{
    public readonly float Offset;
    public readonly float R;
    public readonly float G;
    public readonly float B;
    public readonly float A;

    public LottieStopValue(float offset, float r, float g, float b, float a)
    {
        Offset = offset;
        R = r;
        G = g;
        B = b;
        A = a;
    }

    public LottieStopValue WithAlpha(float a) => new LottieStopValue(Offset, R, G, B, a);
}

//A gradient's colour stops: fixed, or keyframed (5 numbers per stop: offset, r, g, b, alpha)
internal sealed class LottieColorStops
{
    public LottieStopValue[] Fixed;
    public LottieTime[] Frames;
    public double[][] Values;
    public int Count;

    public LottieStopValue[] Evaluate(double frame)
    {
        if (Fixed != null) { return Fixed; }
        if (!LottieTime.FramesAndWeight(Frames, frame, out int ix0, out int ix1, out double t, out LottieEasing easing, out bool hold))
        {
            return Array.Empty<LottieStopValue>();
        }
        if (ix0 >= Values.Length || ix1 >= Values.Length) { return Array.Empty<LottieStopValue>(); }
        double[] v0 = Values[ix0];
        double[] v1 = Values[ix1];
        var stops = new List<LottieStopValue>(Count);
        for (int i = 0; i < Count; i++)
        {
            int j = i * 5;
            if (j + 4 >= v0.Length || j + 4 >= v1.Length) { return Array.Empty<LottieStopValue>(); }
            //The reference interpolates the offset even across a hold keyframe
            double offset = LottieTween.Tween(v0[j], v1[j], t, easing);
            double tc = hold ? 0d : t;
            double r = LottieTween.Tween(v0[j + 1], v1[j + 1], tc, easing);
            double g = LottieTween.Tween(v0[j + 2], v1[j + 2], tc, easing);
            double b = LottieTween.Tween(v0[j + 3], v1[j + 3], tc, easing);
            double a = LottieTween.Tween(v0[j + 4], v1[j + 4], tc, easing);
            stops.Add(new LottieStopValue((float)offset, (float)r, (float)g, (float)b, (float)a));
        }
        return stops.ToArray();
    }
}

//An evaluated brush: a solid colour (0..1 straight, alpha included) or a gradient
internal sealed class LottieBrushValue
{
    public bool IsGradient;
    public float R;
    public float G;
    public float B;
    public float A;
    public bool IsRadial;
    public LottiePoint Start;
    public LottiePoint End;
    public double Radius;
    public LottieStopValue[] Stops;

    //The brush with its alpha multiplied (each stop's for a gradient)
    public LottieBrushValue MultiplyAlpha(float alpha)
    {
        var copy = (LottieBrushValue)MemberwiseClone();
        if (!IsGradient)
        {
            copy.A = A * alpha;
            return copy;
        }
        copy.Stops = new LottieStopValue[Stops.Length];
        for (int i = 0; i < Stops.Length; i++) { copy.Stops[i] = Stops[i].WithAlpha(Stops[i].A * alpha); }
        return copy;
    }
}

//A brush's model: a solid colour (keyframed) or a linear / radial gradient
internal sealed class LottieBrushModel
{
    public LottieValue Color;
    public bool IsGradient;
    public bool IsRadial;
    public LottieValue StartPoint;
    public LottieValue EndPoint;
    public LottieColorStops Stops;

    public LottieBrushValue Evaluate(double frame)
    {
        if (!IsGradient)
        {
            double[] c = Color.Evaluate(frame, new[] { 0d, 0d, 0d, 0d });
            return new LottieBrushValue
            {
                R = (float)Component(c, 0),
                G = (float)Component(c, 1),
                B = (float)Component(c, 2),
                A = Color.IsFixed || c.Length >= 4 ? (float)Component(c, 3) : 0f,
            };
        }
        LottiePoint start = StartPoint.Point(frame);
        LottiePoint end = EndPoint.Point(frame);
        double radius = Math.Sqrt(((end.X - start.X) * (end.X - start.X)) + ((end.Y - start.Y) * (end.Y - start.Y)));
        return new LottieBrushValue
        {
            IsGradient = true,
            IsRadial = IsRadial,
            Start = start,
            End = end,
            Radius = (float)radius,
            Stops = Stops.Evaluate(frame),
        };
    }

    private static double Component(double[] c, int i) => i < c.Length ? c[i] : 0d;
}

//A fill or a stroke: its brush, its opacity (percent) and - for a stroke - its stroke
internal sealed class LottieDraw
{
    public LottieStrokeModel Stroke;
    public LottieBrushModel Brush;
    public LottieValue Opacity;
    public bool EvenOdd;
}

//A repeater's evaluated values
internal sealed class LottieRepeaterValues
{
    public int Copies;
    public double Offset;
    public LottiePoint Anchor;
    public LottiePoint Position;
    public double Rotation;
    public LottiePoint Scale;
    public double StartOpacity;
    public double EndOpacity;
    public bool Above;

    //The transform of copy `index`
    public LottieAffine Transform(int index)
    {
        double t = Offset + index;
        double ScaleAt(double value)
        {
            double b = value / 100d;
            if (b < 0d && t - Math.Truncate(t) != 0d)
            {
                double lower = Math.Floor(t);
                double fraction = t - lower;
                return (Math.Pow(b, lower) * (1d - fraction)) + (Math.Pow(b, lower + 1d) * fraction);
            }
            return Math.Pow(b, t);
        }
        return LottieAffine.Translate((t * Position.X) + Anchor.X, (t * Position.Y) + Anchor.Y)
            * LottieAffine.Rotate(LottieTransformModel.ToRadians(t * Rotation))
            * LottieAffine.Scale(ScaleAt(Scale.X), ScaleAt(Scale.Y))
            * LottieAffine.Translate(-Anchor.X, -Anchor.Y);
    }
}

//A repeater's model
internal sealed class LottieRepeaterModel
{
    public LottieValue Copies;
    public LottieValue Offset;
    public LottieValue Anchor;
    public LottiePosition Position;
    public LottieValue Rotation;
    public LottieValue Scale;
    public LottieValue StartOpacity;
    public LottieValue EndOpacity;
    public bool Above;

    public LottieRepeaterValues Evaluate(double frame)
    {
        double copies = Math.Round(Copies.Scalar(frame), MidpointRounding.AwayFromZero);
        return new LottieRepeaterValues
        {
            Copies = copies > 0d && double.IsFinite(copies) ? (int)Math.Min(copies, int.MaxValue) : 0,
            Offset = Offset.Scalar(frame),
            Anchor = Anchor.Point(frame),
            Position = Position.Evaluate(frame),
            Rotation = Rotation.Scalar(frame),
            Scale = Scale.Point(frame),
            StartOpacity = StartOpacity.Scalar(frame),
            EndOpacity = EndOpacity.Scalar(frame),
            Above = Above,
        };
    }
}

//A trim's model: start and end (percent) and offset (degrees)
internal sealed class LottieTrimModel
{
    public LottieValue Start;
    public LottieValue End;
    public LottieValue Offset;

    //The visible part as fractions 0..1 of the length, a second part when the offset wraps it
    //  round; false when nothing is visible
    public bool Normalized(double frame, out double s0, out double e0, out bool wraps, out double s1, out double e1)
    {
        double start = Start.Scalar(frame);
        double end = End.Scalar(frame);
        double offset = Offset.Scalar(frame);
        s1 = e1 = 0d;
        wraps = false;
        double startPct = Math.Min(start, end);
        double endPct = Math.Max(start, end);
        double range = endPct - startPct;
        s0 = e0 = 0d;
        if (range < 1e-9) { return false; }
        if (range >= 100d - 1e-9)
        {
            s0 = 0d;
            e0 = 1d;
            return true;
        }
        double offsetPct = offset * (100d / 360d);
        double shifted = startPct + offsetPct;
        shifted %= 100d;
        if (shifted < 0d) { shifted += 100d; }
        double endShifted = shifted + range;
        if (endShifted <= 100d)
        {
            s0 = shifted / 100d;
            e0 = endShifted / 100d;
            return true;
        }
        s0 = shifted / 100d;
        e0 = 1d;
        wraps = true;
        s1 = 0d;
        e1 = (endShifted - 100d) / 100d;
        return true;
    }
}

//The kind of a shape item
internal enum LottieShapeKind
{
    Group = 0,
    Geometry = 1,
    Draw = 2,
    Repeater = 3,
    Trim = 4,
}

//A group's transform and opacity
internal sealed class LottieGroupTransform
{
    public LottieTransformModel Transform;
    public LottieValue Opacity;
}

//An item of a shape layer
internal sealed class LottieShape
{
    public LottieShapeKind Kind;
    public List<LottieShape> Children;
    public LottieGroupTransform GroupTransform;
    public LottieGeometry Geometry;
    public LottieDraw Draw;
    public LottieRepeaterModel Repeater;
    public LottieTrimModel Trim;
}
