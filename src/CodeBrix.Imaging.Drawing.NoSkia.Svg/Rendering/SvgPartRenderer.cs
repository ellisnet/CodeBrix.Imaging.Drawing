using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.Paths;
#if !NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#endif

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

// <summary>
// One part's override, frozen for one re-recording: as if the element were wrapped in a group
// with this extra transform (in DOCUMENT coordinates, about the pivot) and opacity, optionally
// hidden, and with its stroked paths trimmed.
// </summary>
internal sealed class SvgPartState
{
    public bool IsVisible = true;
    public float Opacity = 1f;
    public bool HasTransform;
    public PointF Translation;
    public float Rotation;
    public float ScaleX = 1f;
    public float ScaleY = 1f;
    public PointF? Pivot;
    public bool HasTrim;
    public float TrimStart;
    public float TrimEnd = 1f;

    // The doc-space transform for one node carrying this override: the pivot is the node's own
    //   centre unless one was given
    public Matrix3x2 GetMatrix(SKRect nodeBounds)
    {
        PointF pivot = Pivot ?? new PointF((nodeBounds.Left + nodeBounds.Right) / 2f, (nodeBounds.Top + nodeBounds.Bottom) / 2f);
        return new DrawingTransform(Translation, Rotation, ScaleX, ScaleY, pivot).ToMatrix();
    }
}

// <summary>
// Re-records a compiled scene the way SvgSceneRenderer.RenderNodeToCanvas does, with per-part
// overrides applied at the nodes whose element id has one. Kept in Rendering/ (the repository's
// own code) so the vendored scene graph stays byte-faithful: the walk below mirrors the vendored
// one step for step, and adds three things - an override's transform and opacity layer opened
// first, as an extra wrapping group would be; hidden parts skipped with their subtree; and stroked
// paths of trimmed parts replaced by their trimmed geometry. Re-vendoring the compiler means
// re-checking this walk against SvgSceneRenderer.RenderNodeToCanvas.
// </summary>
internal static class SvgPartRenderer
{
    // Records the scene with the overrides; the pictures made afresh for trimmed parts are
    //   returned in <paramref name="transient"/> so the caller converts them without caching
    public static SKPicture Record(SvgSceneDocument scene, IReadOnlyDictionary<string, SvgPartState> parts,
        HashSet<SKPicture> transient)
        => Record(scene, parts, transient, null, null);

    // The same with the record options (blend modes, isolation, non-scaling strokes, a look, the
    //   effects switch); null options record exactly what the overload above records
    public static SKPicture Record(SvgSceneDocument scene, IReadOnlyDictionary<string, SvgPartState> parts,
        HashSet<SKPicture> transient, SvgRecordOptions options, ImagingSvgAssetLoader assetLoader)
    {
        SKRect cull = scene.CullRect;
        if (cull.IsEmpty) { cull = scene.Root.TransformedBounds; }
        if (cull.IsEmpty) { return null; }
        var recorder = new SKPictureRecorder();
        SKCanvas canvas = recorder.BeginRecording(cull);
        if (options != null && options.IsEmpty) { options = null; }
        var walk = new Walk(scene, parts, transient, options, assetLoader);
        //A document whose elements blend is isolated as a whole (the SVG root is a stacking
        //  context): its blending stays among its own content
        bool isolateRoot = options != null && options.BlendModes != null && options.BlendModes.Count > 0;
        if (isolateRoot) { canvas.SaveLayer(null); }
        walk.Render(scene.Root, canvas, Matrix3x2.Identity, null, true);
        if (isolateRoot) { canvas.Restore(); }
        return recorder.EndRecording();
    }

    // The doc-space matrix each override along a node's ancestry applies, outermost last - what
    //   a part's bounds are mapped by to report where it is drawn
    public static Matrix3x2 GetDocumentMatrix(SvgSceneNode node, IReadOnlyDictionary<string, SvgPartState> parts)
    {
        Matrix3x2 total = Matrix3x2.Identity;
        for (SvgSceneNode current = node; current != null; current = current.Parent)
        {
            if (current.ElementId != null && parts.TryGetValue(current.ElementId, out SvgPartState state) && state.HasTransform)
            {
                total *= state.GetMatrix(current.TransformedBounds);
            }
        }
        return total;
    }

    // Shim matrices map points as column vectors; Matrix3x2 as row vectors
    internal static SKMatrix ToShim(Matrix3x2 m) => new SKMatrix
    {
        ScaleX = m.M11,
        SkewX = m.M21,
        TransX = m.M31,
        SkewY = m.M12,
        ScaleY = m.M22,
        TransY = m.M32,
        Persp2 = 1f,
    };

    internal static Matrix3x2 ToNumerics(SKMatrix m) => new Matrix3x2(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);

    private sealed class Walk
    {
        private readonly SvgSceneDocument _scene;
        private readonly IReadOnlyDictionary<string, SvgPartState> _parts;
        private readonly HashSet<SKPicture> _transient;
        private readonly SvgRecordOptions _options;
        private readonly SvgDisplayListRewriter _rewriter;

        // The row-vector matrix the canvas maps the current node's PARENT content through (picture
        //   space), overrides included - kept only when the options need it
        private Matrix3x2 _actual = Matrix3x2.Identity;

        // Above zero while mask content is walked (its colours are coverage: no look)
        private int _coverage;

        public Walk(SvgSceneDocument scene, IReadOnlyDictionary<string, SvgPartState> parts, HashSet<SKPicture> transient,
            SvgRecordOptions options, ImagingSvgAssetLoader assetLoader)
        {
            _scene = scene;
            _parts = parts;
            _transient = transient;
            _options = options;
            _rewriter = options == null ? null : new SvgDisplayListRewriter(options, transient, assetLoader);
        }

        // `original` is the doc-space matrix the node's parent has in the scene as authored (no
        //   overrides): the override's matrix X = P^-1 E P is inserted so that the content lands at
        //   E (P L), inside any ancestor override already on the canvas
        public void Render(SvgSceneNode node, SKCanvas canvas, Matrix3x2 original, SvgPartState trim, bool enableTransform)
        {
            if (node.IsDisplayNone || node.SuppressSubtreeRendering) { return; }

            SvgPartState state = null;
            if (node.ElementId != null) { _parts.TryGetValue(node.ElementId, out state); }
            if (state != null && (!state.IsVisible || state.Opacity <= 0f)) { return; }
            if (state != null && state.HasTrim) { trim = state; }

            int wrappers = 0;
            Matrix3x2 actualBefore = _actual;
            if (_options != null && node.ElementId != null)
            {
                //mix-blend-mode composites the element as rendered (its overrides included) onto
                //  what is below it; isolation keeps the blending inside the element
                if (_options.BlendModes != null && _options.BlendModes.TryGetValue(node.ElementId, out SKBlendMode blend))
                {
                    canvas.SaveLayer(new SKPaint { BlendMode = blend });
                    wrappers++;
                }
                else if (_options.Isolated != null && _options.Isolated.Contains(node.ElementId))
                {
                    canvas.SaveLayer(null);
                    wrappers++;
                }
            }
            if (state != null && state.HasTransform)
            {
                Matrix3x2 e = state.GetMatrix(node.TransformedBounds);
                if (Matrix3x2.Invert(original, out Matrix3x2 inverse))
                {
                    //Row vectors: content -> original -> E -> back through the inverse
                    Matrix3x2 x = original * e * inverse;
                    canvas.Save();
                    canvas.SetMatrix(ToShim(x));
                    _actual = x * _actual;
                    wrappers++;
                }
            }
            if (state != null && state.Opacity < 1f)
            {
                SKPaint layer = SvgScenePaintingService.GetOpacityPaint(state.Opacity);
                if (layer != null)
                {
                    canvas.SaveLayer(layer);
                    wrappers++;
                }
            }

            RenderNode(node, canvas, original, trim, enableTransform);

            for (int i = 0; i < wrappers; i++) { canvas.Restore(); }
            _actual = actualBefore;
        }

        private void RenderNode(SvgSceneNode node, SKCanvas canvas, Matrix3x2 original, SvgPartState trim, bool enableTransform)
        {
            canvas.Save();

            if (node.Overflow is { } overflow)
            {
                canvas.ClipRect(overflow, SKClipOperation.Intersect);
            }

            Matrix3x2 local = original;
            Matrix3x2 actualBefore = _actual;
            if (enableTransform && !node.Transform.IsIdentity)
            {
                canvas.SetMatrix(node.Transform);
                local = ToNumerics(node.Transform) * original;
                _actual = ToNumerics(node.Transform) * _actual;
            }

            if (node.Clip is { } clip)
            {
                canvas.ClipRect(clip, SKClipOperation.Intersect);
            }

            if (node.ClipPath is { } clipPath)
            {
                canvas.ClipPath(clipPath, SKClipOperation.Intersect, node.IsAntialias);
            }

            if (node.InnerClip is { } innerClip)
            {
                canvas.ClipRect(innerClip, SKClipOperation.Intersect);
            }

            bool mask = node.MaskPaint is not null && node.MaskNode is not null;
            if (mask)
            {
                canvas.SaveLayer(node.MaskPaint);
            }

            if (node.Opacity is { } opacity)
            {
                canvas.SaveLayer(opacity);
            }

            //The effects switch leaves filters out (the content is drawn unfiltered)
            bool filtered = node.Filter is not null && !(_options != null && _options.EffectsOff && _coverage == 0);
            if (filtered)
            {
                if (node.FilterClip is { } filterClip)
                {
                    canvas.ClipRect(filterClip, SKClipOperation.Intersect);
                }

                canvas.SaveLayer(node.Filter);
            }

            if (node.IsRenderable && node.LocalModel is { } localModel)
            {
                SKPicture drawn = trim != null ? Trimmed(localModel, trim) : localModel;
                if (_rewriter != null)
                {
                    bool nonScaling = node.ElementId != null && _options.NonScalingStrokes != null && _options.NonScalingStrokes.Contains(node.ElementId);
                    drawn = _rewriter.Rewrite(drawn, _actual, nonScaling, _coverage > 0);
                }
                canvas.DrawPicture(drawn);
            }

            for (int i = 0; i < node.Children.Count; i++)
            {
                Render(node.Children[i], canvas, local, trim, true);
            }

            //The mask applies to what filter and opacity made of the element: their layers end first
            if (filtered)
            {
                canvas.Restore();
            }

            if (node.Opacity is not null)
            {
                canvas.Restore();
            }

            if (node.MaskNode is { } maskNode && node.MaskDstIn is { } maskDstIn && mask)
            {
                canvas.SaveLayer(maskDstIn);
                _coverage++;
                Render(maskNode, canvas, local, null, true);
                _coverage--;
                canvas.Restore();
            }

            if (mask)
            {
                canvas.Restore();
            }

            canvas.Restore();
            _actual = actualBefore;
        }

        // A copy of a node's own drawing whose stroked paths are cut to the trim range (fills,
        //   images and text are left whole)
        private SKPicture Trimmed(SKPicture picture, SvgPartState trim)
        {
            if (trim.TrimStart == 0f && trim.TrimEnd == 1f) { return picture; }
            if (picture.Commands == null) { return picture; }
            var commands = new List<CanvasCommand>(picture.Commands.Count);
            foreach (CanvasCommand command in picture.Commands)
            {
                if (command is DrawPathCanvasCommand draw && draw.Path != null && draw.Paint != null && draw.Paint.Style == SKPaintStyle.Stroke)
                {
                    SKPath path = TrimPath(draw.Path, trim.TrimStart, trim.TrimEnd);
                    if (path != null) { commands.Add(new DrawPathCanvasCommand(path, draw.Paint)); }
                    continue;
                }
                commands.Add(command);
            }
            var trimmed = new SKPicture(picture.CullRect, commands);
            _transient.Add(trimmed);
            return trimmed;
        }

        private SKPath TrimPath(SKPath path, float start, float end)
        {
            //The shared shim-path arithmetic, so both packages trim exactly the same points
            PathGeometry geometry = ShimPaths.Geometry(path, null);
            if (geometry == null) { return null; }
            return ShimPaths.FromGeometry(geometry.Trim(start, end), path.FillType);
        }
    }
}
