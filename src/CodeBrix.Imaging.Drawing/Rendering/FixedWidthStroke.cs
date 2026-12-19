using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Paths;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// Strokes whose width does not scale with their element (<see cref="StrokeWidthMode.Fixed"/> and
/// <see cref="StrokeWidthMode.OutputPixels"/>): the geometry is carried from the element's
/// coordinates into a REFERENCE space - the drawing's calibrated units under the camera, or the
/// output pixels - and stroked there with the canvas matrix set to that space, so the width (and
/// the dashes, cut in the reference space) is measured in its units. The renderer names the
/// drawing's reference for the layer it is drawing (<see cref="Enter"/>, one per thread); a shape
/// drawn on a canvas outside a renderer has none, and its fixed width is then in canvas pixels.
/// </summary>
internal static class FixedWidthStroke
{
    [ThreadStatic] private static bool t_hasReference;
    [ThreadStatic] private static Matrix3x2 t_reference;

    //Names the drawing's reference (calibrated units under the camera, to device pixels) for the
    //  draws made on this thread until the scope is disposed
    internal static Scope Enter(Matrix3x2 reference)
    {
        var scope = new Scope(t_hasReference, t_reference);
        t_hasReference = true;
        t_reference = reference;
        return scope;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly bool _hadReference;
        private readonly Matrix3x2 _reference;

        internal Scope(bool hadReference, Matrix3x2 reference)
        {
            _hadReference = hadReference;
            _reference = reference;
        }

        public void Dispose()
        {
            t_hasReference = _hadReference;
            t_reference = _reference;
        }
    }

    //Strokes the geometry (element coordinates, undashed) when the style's width does not scale
    //  with the element; false (nothing drawn) when it does, so the caller strokes as always
    internal static bool TryDraw(SKCanvas canvas, PathGeometry geometry, PathStrokeStyle style, SKPaint strokePaint)
    {
        if (!style.IsFixedWidth) { return false; }
        Matrix3x2 reference = style.WidthMode == StrokeWidthMode.Fixed && t_hasReference ? t_reference : Matrix3x2.Identity;
        Matrix3x2 total = EffectProcessor.GetTotalMatrix(canvas);
        if (!TryGetLocal(total, reference, out Matrix3x2 local)) { return true; }

        PathGeometry inReference = geometry.Transformed(local);
        if (style.IsDashed) { inReference = inReference.Dash(style.DashPatternValue, style.DashOffset); }
        if (inReference.IsEmpty) { return true; }

        using SKPath path = inReference.ToBackendPath();
        canvas.Save();
        SetTotalMatrix(canvas, reference);
        canvas.DrawPath(path, strokePaint);
        canvas.Restore();
        return true;
    }

    //The map from the element's coordinates into the reference space: the canvas's total matrix
    //  followed by the inverse of the reference (row vectors: p_ref = p_element * total * ref^-1),
    //  in double; false when either is singular (nothing can be drawn)
    internal static bool TryGetLocal(Matrix3x2 total, Matrix3x2 reference, out Matrix3x2 local)
    {
        local = Matrix3x2.Identity;
        double a = reference.M11, b = reference.M12, c = reference.M21, d = reference.M22;
        double e = reference.M31, f = reference.M32;
        double det = (a * d) - (b * c);
        if (!(Math.Abs(det) > 1e-12) || !Double.IsFinite(det)) { return false; }
        double ia = d / det, ib = -b / det, ic = -c / det, id = a / det;
        double ie = -((e * ia) + (f * ic)), jf = -((e * ib) + (f * id));

        double t11 = total.M11, t12 = total.M12, t21 = total.M21, t22 = total.M22, t31 = total.M31, t32 = total.M32;
        double m11 = (t11 * ia) + (t12 * ic);
        double m12 = (t11 * ib) + (t12 * id);
        double m21 = (t21 * ia) + (t22 * ic);
        double m22 = (t21 * ib) + (t22 * id);
        double m31 = (t31 * ia) + (t32 * ic) + ie;
        double m32 = (t31 * ib) + (t32 * id) + jf;
        double localDet = (m11 * m22) - (m12 * m21);
        if (!(Math.Abs(localDet) > 1e-12) || !Double.IsFinite(localDet)) { return false; }
        local = new Matrix3x2((float)m11, (float)m12, (float)m21, (float)m22, (float)m31, (float)m32);
        return true;
    }

    //Replaces the canvas's total matrix (both canvases restore it with the enclosing Restore)
    private static void SetTotalMatrix(SKCanvas canvas, Matrix3x2 m)
    {
        canvas.ResetMatrix();
#if NOSKIA
        canvas.Concat(m);
#else
        var matrix = new SKMatrix(m.M11, m.M21, m.M31, m.M12, m.M22, m.M32, 0f, 0f, 1f);
        canvas.Concat(matrix);
#endif
    }
}
