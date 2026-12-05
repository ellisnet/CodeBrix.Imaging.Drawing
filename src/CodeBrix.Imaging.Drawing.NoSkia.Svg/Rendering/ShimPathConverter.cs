using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

// <summary>
// Turns the compiler's shim paths and clip paths into backend paths - the ONE copy of that
// arithmetic, compiled into both packages' SVG assemblies, so both backends draw (and trim)
// exactly the same points. Endpoint arcs become cubic Béziers (SVG 1.1 appendix F.6) and
// ovals, circles and round rectangles become cubic approximations, because the managed path
// carries only move/line/quad/cubic/close verbs; the Skia flavour builds its path from the
// same points instead of using Skia's own arc and oval verbs. The Drawing* names resolve to
// the managed workalike types in the NoSkia assembly and, through the global aliases of the
// Skia flavour's SVG assembly, to the SkiaSharp types of the same shape.
// </summary>
internal static class ShimPathConverter
{
    private const float Kappa = 0.5522847498f; //Cubic-Bezier circle-quadrant constant

    // <summary>
    // Converts a shim <see cref="SKMatrix"/> (Skia field convention: ScaleX/SkewX/TransX,
    // SkewY/ScaleY/TransY) to a row-vector <see cref="Matrix3x2"/>, so that a shim
    // translate(10, 0) moves points +10 in x. The shim's perspective values have no
    // affine counterpart and are dropped (SVG transforms never carry perspective).
    // </summary>
    // <param name="matrix">The shim matrix.</param>
    // <returns>The corresponding affine matrix.</returns>
    public static Matrix3x2 ToMatrix(SKMatrix matrix)
    {
        //Shim maps points as x' = x*ScaleX + y*SkewX + TransX; Matrix3x2 (row vector)
        //maps as x' = x*M11 + y*M21 + M31 - so SkewX lands in M21 and SkewY in M12.
        return new Matrix3x2(
            matrix.ScaleX, matrix.SkewY,
            matrix.SkewX, matrix.ScaleY,
            matrix.TransX, matrix.TransY);
    }

    // <summary>Converts a shim <see cref="SKClipOperation"/> to a backend clip operation.</summary>
    // <param name="clipOperation">The shim clip operation.</param>
    // <returns>The corresponding backend clip operation.</returns>
    public static DrawingClipOperation ToClipOperation(SKClipOperation clipOperation)
    {
        return clipOperation switch
        {
            SKClipOperation.Difference => DrawingClipOperation.Difference,
            SKClipOperation.Intersect => DrawingClipOperation.Intersect,
            _ => DrawingClipOperation.Difference
        };
    }

    // <summary>Converts a shim <see cref="SKPathFillType"/> to a backend path fill type.</summary>
    // <param name="pathFillType">The shim path fill type.</param>
    // <returns>The corresponding backend path fill type.</returns>
    public static DrawingPathFillType ToPathFillType(SKPathFillType pathFillType)
    {
        return pathFillType switch
        {
            SKPathFillType.Winding => DrawingPathFillType.Winding,
            SKPathFillType.EvenOdd => DrawingPathFillType.EvenOdd,
            _ => DrawingPathFillType.Winding
        };
    }

    // <summary>
    // Converts a shim <see cref="SKPath"/> to a backend path, optionally transforming
    // every point.
    // </summary>
    // <param name="path">The shim path.</param>
    // <param name="transform">An optional transform applied to every emitted point.</param>
    // <returns>The corresponding backend path.</returns>
    public static DrawingPath ToPath(SKPath path, Matrix3x2? transform)
    {
        var builder = new DrawingPathBuilder();
        SetFillType(builder, ToPathFillType(path.FillType));
        AppendPath(path, transform, builder);
        return builder.Detach();
    }

    // <summary>
    // Converts a shim <see cref="ClipPath"/> to a single backend path holding the union
    // of its member clips (each transformed by its own transform composed with the clip
    // path's transform). The union is approximated by appending every member's contours
    // under a nonzero-winding fill - exact for the single-member clips SVG produces
    // almost exclusively. Nested intersect-clips are not merged here; the replayer
    // applies them as additional canvas clips.
    // </summary>
    // <param name="clipPath">The shim clip path.</param>
    // <returns>The corresponding backend path, or <c>null</c>.</returns>
    public static DrawingPath ToPath(ClipPath clipPath)
    {
        if (clipPath?.Clips == null)
        {
            return null;
        }

        Matrix3x2 outer = clipPath.Transform is { } outerMatrix ? ToMatrix(outerMatrix) : Matrix3x2.Identity;
        return BuildClipUnionPath(clipPath, outer, null);
    }

    // <summary>
    // Flattens a shim <see cref="ClipPath"/> into the sequence of canvas clips that
    // reproduce it - the union of its own members first, then one clip per nested
    // intersect-clip. The managed path type has no boolean operations, so intersect-clips
    // nested under a clip path become additional canvas clips instead of being merged.
    // This is exact for single-member clip paths (what SVG produces almost exclusively);
    // for multi-member unions it over-restricts slightly, because the nested clip
    // constrains every member rather than only its own. Nested clips are meaningful only
    // for intersect semantics, so they are skipped for a difference clip.
    // </summary>
    // <param name="clipPath">The shim clip path to flatten.</param>
    // <param name="outerTransform">The transform the clip path's own transform composes onto.</param>
    // <param name="operation">The operation the first (union) clip combines with.</param>
    // <param name="results">The list the flattened clips are appended to, in application order.</param>
    public static void CollectClipPaths(ClipPath clipPath, Matrix3x2 outerTransform, DrawingClipOperation operation,
        List<(DrawingPath Path, DrawingClipOperation Operation)> results)
    {
        if (clipPath?.Clips == null || clipPath.Clips.Count == 0)
        {
            return;
        }

        Matrix3x2 clipPathTransform =
            (clipPath.Transform is { } transform ? ToMatrix(transform) : Matrix3x2.Identity) * outerTransform;

        var nestedClips = new List<(ClipPath Clip, Matrix3x2 Transform)>();
        DrawingPath unionPath = BuildClipUnionPath(clipPath, clipPathTransform, nestedClips);
        if (unionPath == null)
        {
            return;
        }

        results.Add((unionPath, operation));

        if (operation == DrawingClipOperation.Intersect)
        {
            if (clipPath.Clip?.Clips != null && clipPath.Clip.Clips.Count > 0)
            {
                CollectClipPaths(clipPath.Clip, clipPathTransform, DrawingClipOperation.Intersect, results);
            }

            foreach ((ClipPath nested, Matrix3x2 nestedTransform) in nestedClips)
            {
                CollectClipPaths(nested, nestedTransform, DrawingClipOperation.Intersect, results);
            }
        }
    }

    //The one place the two builders differ: the managed builder sets its fill type with a
    //  method, SkiaSharp's builder with a property
    private static void SetFillType(DrawingPathBuilder builder, DrawingPathFillType fillType)
    {
#if NOSKIA
        builder.SetFillType(fillType);
#else
        builder.FillType = fillType;
#endif
    }

    private static DrawingPath BuildClipUnionPath(ClipPath clipPath, Matrix3x2 clipPathTransform,
        List<(ClipPath Clip, Matrix3x2 Transform)> nestedClips)
    {
        var builder = new DrawingPathBuilder();
        var fillType = DrawingPathFillType.Winding;
        var anyContours = false;

        foreach (PathClip clip in clipPath.Clips)
        {
            if (clip.Path == null)
            {
                return null;
            }

            Matrix3x2 memberTransform =
                (clip.Transform is { } transform ? ToMatrix(transform) : Matrix3x2.Identity) * clipPathTransform;
            AppendPath(clip.Path, memberTransform.IsIdentity ? (Matrix3x2?)null : memberTransform, builder);
            anyContours = true;

            if (clipPath.Clips.Count == 1)
            {
                fillType = ToPathFillType(clip.Path.FillType);
            }

            if (nestedClips != null && clip.Clip?.Clips != null && clip.Clip.Clips.Count > 0)
            {
                nestedClips.Add((clip.Clip, memberTransform));
            }
        }

        if (!anyContours)
        {
            return null;
        }

        SetFillType(builder, fillType);
        return builder.Detach();
    }

    private static void AppendPath(SKPath path, Matrix3x2? transform, DrawingPathBuilder builder)
    {
        if (path?.Commands == null)
        {
            return;
        }

        //The current point and contour start are tracked in the path's own (untransformed)
        //coordinates - the arc-to-cubic conversion needs them there
        var current = new SKPoint();
        var contourStart = new SKPoint();
        var haveCurrent = false;

        foreach (PathCommand pathCommand in path.Commands)
        {
            switch (pathCommand)
            {
                case MoveToPathCommand moveToPathCommand:
                    {
                        builder.MoveTo(TransformPoint(moveToPathCommand.X, moveToPathCommand.Y, transform));
                        current = new SKPoint(moveToPathCommand.X, moveToPathCommand.Y);
                        contourStart = current;
                        haveCurrent = true;
                        break;
                    }
                case LineToPathCommand lineToPathCommand:
                    {
                        builder.LineTo(TransformPoint(lineToPathCommand.X, lineToPathCommand.Y, transform));
                        current = new SKPoint(lineToPathCommand.X, lineToPathCommand.Y);
                        haveCurrent = true;
                        break;
                    }
                case ArcToPathCommand arcToPathCommand:
                    {
                        if (!haveCurrent)
                        {
                            //Skia treats an arc with no current point as starting at the origin
                            builder.MoveTo(TransformPoint(0, 0, transform));
                            current = new SKPoint();
                            contourStart = current;
                            haveCurrent = true;
                        }
                        AppendArcAsCubics(builder, transform, current, arcToPathCommand);
                        current = new SKPoint(arcToPathCommand.X, arcToPathCommand.Y);
                        break;
                    }
                case QuadToPathCommand quadToPathCommand:
                    {
                        builder.QuadTo(
                            TransformPoint(quadToPathCommand.X0, quadToPathCommand.Y0, transform),
                            TransformPoint(quadToPathCommand.X1, quadToPathCommand.Y1, transform));
                        current = new SKPoint(quadToPathCommand.X1, quadToPathCommand.Y1);
                        haveCurrent = true;
                        break;
                    }
                case CubicToPathCommand cubicToPathCommand:
                    {
                        builder.CubicTo(
                            TransformPoint(cubicToPathCommand.X0, cubicToPathCommand.Y0, transform),
                            TransformPoint(cubicToPathCommand.X1, cubicToPathCommand.Y1, transform),
                            TransformPoint(cubicToPathCommand.X2, cubicToPathCommand.Y2, transform));
                        current = new SKPoint(cubicToPathCommand.X2, cubicToPathCommand.Y2);
                        haveCurrent = true;
                        break;
                    }
                case ClosePathCommand _:
                    {
                        builder.Close();
                        current = contourStart;
                        break;
                    }
                case AddRectPathCommand addRectPathCommand:
                    {
                        SKRect rect = addRectPathCommand.Rect;
                        builder.MoveTo(TransformPoint(rect.Left, rect.Top, transform));
                        builder.LineTo(TransformPoint(rect.Right, rect.Top, transform));
                        builder.LineTo(TransformPoint(rect.Right, rect.Bottom, transform));
                        builder.LineTo(TransformPoint(rect.Left, rect.Bottom, transform));
                        builder.Close();
                        current = new SKPoint(rect.Right, rect.Bottom);
                        contourStart = current;
                        haveCurrent = true;
                        break;
                    }
                case AddRoundRectPathCommand addRoundRectPathCommand:
                    {
                        AppendRoundRect(builder, transform, addRoundRectPathCommand.Rect,
                            addRoundRectPathCommand.Rx, addRoundRectPathCommand.Ry);
                        current = addRoundRectPathCommand.Rect.BottomRight;
                        contourStart = current;
                        haveCurrent = true;
                        break;
                    }
                case AddOvalPathCommand addOvalPathCommand:
                    {
                        SKRect rect = addOvalPathCommand.Rect;
                        AppendOval(builder, transform,
                            rect.Left + (rect.Width / 2f), rect.Top + (rect.Height / 2f),
                            rect.Width / 2f, rect.Height / 2f);
                        current = rect.BottomRight;
                        contourStart = current;
                        haveCurrent = true;
                        break;
                    }
                case AddCirclePathCommand addCirclePathCommand:
                    {
                        AppendOval(builder, transform,
                            addCirclePathCommand.X, addCirclePathCommand.Y,
                            addCirclePathCommand.Radius, addCirclePathCommand.Radius);
                        current = new SKPoint(
                            addCirclePathCommand.X + addCirclePathCommand.Radius,
                            addCirclePathCommand.Y + addCirclePathCommand.Radius);
                        contourStart = current;
                        haveCurrent = true;
                        break;
                    }
                case AddPolyPathCommand addPolyPathCommand:
                    {
                        IList<SKPoint> points = addPolyPathCommand.Points;
                        if (points != null && points.Count > 0)
                        {
                            builder.MoveTo(TransformPoint(points[0].X, points[0].Y, transform));
                            for (int i = 1; i < points.Count; i++)
                            {
                                builder.LineTo(TransformPoint(points[i].X, points[i].Y, transform));
                            }
                            if (addPolyPathCommand.Close)
                            {
                                builder.Close();
                            }
                            current = points[points.Count - 1];
                            contourStart = points[0];
                            haveCurrent = true;
                        }
                        break;
                    }
            }
        }
    }

    private static void AppendRoundRect(DrawingPathBuilder builder, Matrix3x2? transform, SKRect rect,
        float radiusX, float radiusY)
    {
        radiusX = Math.Clamp(radiusX, 0, rect.Width / 2f);
        radiusY = Math.Clamp(radiusY, 0, rect.Height / 2f);
        if (radiusX <= 0 || radiusY <= 0)
        {
            builder.MoveTo(TransformPoint(rect.Left, rect.Top, transform));
            builder.LineTo(TransformPoint(rect.Right, rect.Top, transform));
            builder.LineTo(TransformPoint(rect.Right, rect.Bottom, transform));
            builder.LineTo(TransformPoint(rect.Left, rect.Bottom, transform));
            builder.Close();
            return;
        }

        float left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom;
        float controlX = radiusX * (1 - Kappa);
        float controlY = radiusY * (1 - Kappa);

        builder.MoveTo(TransformPoint(left + radiusX, top, transform));
        builder.LineTo(TransformPoint(right - radiusX, top, transform));
        builder.CubicTo(
            TransformPoint(right - controlX, top, transform),
            TransformPoint(right, top + controlY, transform),
            TransformPoint(right, top + radiusY, transform));
        builder.LineTo(TransformPoint(right, bottom - radiusY, transform));
        builder.CubicTo(
            TransformPoint(right, bottom - controlY, transform),
            TransformPoint(right - controlX, bottom, transform),
            TransformPoint(right - radiusX, bottom, transform));
        builder.LineTo(TransformPoint(left + radiusX, bottom, transform));
        builder.CubicTo(
            TransformPoint(left + controlX, bottom, transform),
            TransformPoint(left, bottom - controlY, transform),
            TransformPoint(left, bottom - radiusY, transform));
        builder.LineTo(TransformPoint(left, top + radiusY, transform));
        builder.CubicTo(
            TransformPoint(left, top + controlY, transform),
            TransformPoint(left + controlX, top, transform),
            TransformPoint(left + radiusX, top, transform));
        builder.Close();
    }

    private static void AppendOval(DrawingPathBuilder builder, Matrix3x2? transform,
        float centerX, float centerY, float radiusX, float radiusY)
    {
        float controlX = radiusX * Kappa;
        float controlY = radiusY * Kappa;

        builder.MoveTo(TransformPoint(centerX + radiusX, centerY, transform));
        builder.CubicTo(
            TransformPoint(centerX + radiusX, centerY + controlY, transform),
            TransformPoint(centerX + controlX, centerY + radiusY, transform),
            TransformPoint(centerX, centerY + radiusY, transform));
        builder.CubicTo(
            TransformPoint(centerX - controlX, centerY + radiusY, transform),
            TransformPoint(centerX - radiusX, centerY + controlY, transform),
            TransformPoint(centerX - radiusX, centerY, transform));
        builder.CubicTo(
            TransformPoint(centerX - radiusX, centerY - controlY, transform),
            TransformPoint(centerX - controlX, centerY - radiusY, transform),
            TransformPoint(centerX, centerY - radiusY, transform));
        builder.CubicTo(
            TransformPoint(centerX + controlX, centerY - radiusY, transform),
            TransformPoint(centerX + radiusX, centerY - controlY, transform),
            TransformPoint(centerX + radiusX, centerY, transform));
        builder.Close();
    }

    //Converts an SVG endpoint arc to cubic Bézier segments (the standard a2c algorithm
    //from SVG 1.1 appendix F.6.5) - the managed path holds only Bézier verbs, so the
    //conversion happens up front.
    private static void AppendArcAsCubics(DrawingPathBuilder builder, Matrix3x2? transform,
        SKPoint start, ArcToPathCommand arc)
    {
        double x1 = start.X, y1 = start.Y;
        double x2 = arc.X, y2 = arc.Y;
        double rx = Math.Abs(arc.Rx);
        double ry = Math.Abs(arc.Ry);

        if (x1 == x2 && y1 == y2)
        {
            return; //Zero-length arc: nothing to draw (per the SVG spec)
        }

        if (rx <= 0 || ry <= 0)
        {
            builder.LineTo(TransformPoint(arc.X, arc.Y, transform));
            return;
        }

        bool largeArc = arc.LargeArc == SKPathArcSize.Large;
        bool sweep = arc.Sweep == SKPathDirection.Clockwise; //SVG sweep-flag = 1

        double phi = arc.XAxisRotate * Math.PI / 180.0;
        double cosPhi = Math.Cos(phi);
        double sinPhi = Math.Sin(phi);

        //F.6.5.1: transform the midpoint into the arc's axis-aligned frame
        double dx2 = (x1 - x2) / 2.0;
        double dy2 = (y1 - y2) / 2.0;
        double x1p = (cosPhi * dx2) + (sinPhi * dy2);
        double y1p = (-sinPhi * dx2) + (cosPhi * dy2);

        //F.6.6.2: scale radii up when they cannot span the endpoints
        double lambda = ((x1p * x1p) / (rx * rx)) + ((y1p * y1p) / (ry * ry));
        if (lambda > 1)
        {
            double scale = Math.Sqrt(lambda);
            rx *= scale;
            ry *= scale;
        }

        //F.6.5.2: center in the primed frame
        double rxSq = rx * rx;
        double rySq = ry * ry;
        double numerator = (rxSq * rySq) - (rxSq * y1p * y1p) - (rySq * x1p * x1p);
        double denominator = (rxSq * y1p * y1p) + (rySq * x1p * x1p);
        double coefficient = denominator <= 0 ? 0 : Math.Sqrt(Math.Max(0, numerator / denominator));
        if (largeArc == sweep)
        {
            coefficient = -coefficient;
        }
        double cxp = coefficient * (rx * y1p / ry);
        double cyp = -coefficient * (ry * x1p / rx);

        //F.6.5.3: center in the original frame
        double cx = (cosPhi * cxp) - (sinPhi * cyp) + ((x1 + x2) / 2.0);
        double cy = (sinPhi * cxp) + (cosPhi * cyp) + ((y1 + y2) / 2.0);

        //F.6.5.5/6: start angle and sweep extent
        double ux = (x1p - cxp) / rx;
        double uy = (y1p - cyp) / ry;
        double vx = (-x1p - cxp) / rx;
        double vy = (-y1p - cyp) / ry;
        double theta1 = VectorAngle(1, 0, ux, uy);
        double deltaTheta = VectorAngle(ux, uy, vx, vy);
        if (!sweep && deltaTheta > 0)
        {
            deltaTheta -= 2 * Math.PI;
        }
        else if (sweep && deltaTheta < 0)
        {
            deltaTheta += 2 * Math.PI;
        }

        //Split into segments no wider than a quadrant; approximate each with one cubic
        int segmentCount = Math.Max(1, (int)Math.Ceiling(Math.Abs(deltaTheta) / (Math.PI / 2.0)));
        double segmentSweep = deltaTheta / segmentCount;
        double alpha = 4.0 / 3.0 * Math.Tan(segmentSweep / 4.0);

        double theta = theta1;
        for (int i = 0; i < segmentCount; i++)
        {
            double thetaEnd = theta + segmentSweep;

            EllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, theta, out double startPointX, out double startPointY,
                out double startTangentX, out double startTangentY);
            EllipsePoint(cx, cy, rx, ry, cosPhi, sinPhi, thetaEnd, out double endPointX, out double endPointY,
                out double endTangentX, out double endTangentY);

            builder.CubicTo(
                TransformPoint((float)(startPointX + (alpha * startTangentX)), (float)(startPointY + (alpha * startTangentY)), transform),
                TransformPoint((float)(endPointX - (alpha * endTangentX)), (float)(endPointY - (alpha * endTangentY)), transform),
                TransformPoint((float)endPointX, (float)endPointY, transform));

            theta = thetaEnd;
        }
    }

    private static void EllipsePoint(double cx, double cy, double rx, double ry,
        double cosPhi, double sinPhi, double theta,
        out double pointX, out double pointY, out double tangentX, out double tangentY)
    {
        double cosTheta = Math.Cos(theta);
        double sinTheta = Math.Sin(theta);
        pointX = cx + (rx * cosTheta * cosPhi) - (ry * sinTheta * sinPhi);
        pointY = cy + (rx * cosTheta * sinPhi) + (ry * sinTheta * cosPhi);
        tangentX = (-rx * sinTheta * cosPhi) - (ry * cosTheta * sinPhi);
        tangentY = (-rx * sinTheta * sinPhi) + (ry * cosTheta * cosPhi);
    }

    private static double VectorAngle(double ux, double uy, double vx, double vy)
    {
        double dot = (ux * vx) + (uy * vy);
        double length = Math.Sqrt(((ux * ux) + (uy * uy)) * ((vx * vx) + (vy * vy)));
        if (length <= 0)
        {
            return 0;
        }

        double angle = Math.Acos(Math.Clamp(dot / length, -1.0, 1.0));
        if (((ux * vy) - (uy * vx)) < 0)
        {
            angle = -angle;
        }
        return angle;
    }

    private static DrawingPoint TransformPoint(float x, float y, Matrix3x2? transform)
    {
        if (transform == null)
        {
            return new DrawingPoint(x, y);
        }

        Vector2 transformed = Vector2.Transform(new Vector2(x, y), transform.Value);
        return new DrawingPoint(transformed.X, transformed.Y);
    }
}
