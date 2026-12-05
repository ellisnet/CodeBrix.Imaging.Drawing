// Copyright 2024 the Velato Authors
// SPDX-License-Identifier: Apache-2.0 OR MIT

using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Lottie.Internal;

namespace CodeBrix.Imaging.Drawing.Lottie.Velato; //was previously: velato::runtime (render.rs);

//What the evaluation emits, in drawing order (the reference's RenderSink)
internal interface ILottieSink
{
    void PushLayer(LottieBlendMode blend, float alpha, LottieAffine transform, LottieArea area);

    void PushClipLayer(LottieAffine transform, LottieArea area);

    void PopLayer();

    void Draw(LottieStrokeValues stroke, LottieAffine transform, LottieBrushValue brush, bool evenOdd, List<LottiePathElement> path);

    void DrawImage(LottieImageAssetModel image, LottieAffine transform, double alpha);

    void BeginLayerGroup(string name, int index);

    void EndLayerGroup();
}

//Evaluates a composition at a frame and emits its drawing through a sink: layers bottom to top,
//  parenting, masks as clips, track mattes as a normal group holding the matte and a SourceIn /
//  SourceOut group holding the content, precompositions at their own time, image layers, and
//  each shape layer's batch of geometries and draws (repeaters, trims, group opacity)
internal sealed class LottieRenderer
{
    private readonly Batch _batch = new Batch();
    private readonly List<LottiePathElement> _maskElements = new List<LottiePathElement>();
    //The precompositions being drawn, outermost first: one that (directly or through others)
    //  holds itself is not entered again - with two or more such layers the depth limit alone
    //  would still visit 2^64 layers (not in the reference, which recurses without a guard)
    private readonly HashSet<string> _openPrecompositions = new HashSet<string>(StringComparer.Ordinal);

    public void Append(LottieComposition animation, double frame, LottieAffine transform, double alpha, ILottieSink sink)
    {
        _batch.Clear();
        _openPrecompositions.Clear();
        var clip = new LottieRect(0d, 0d, animation.Width, animation.Height);
        LottieRect clipBounds = transform.TransformRectBounds(clip);
        sink.PushClipLayer(transform, LottieArea.FromRect(clip));
        for (int layerIndex = animation.Layers.Length - 1; layerIndex >= 0; layerIndex--)
        {
            LottieLayer layer = animation.Layers[layerIndex];
            if (layer.IsMask) { continue; }
            RenderLayer(animation, animation.Layers, layer, layerIndex, transform, alpha, frame, clipBounds, sink, 0);
        }
        sink.PopLayer();
    }

    private void RenderLayer(LottieComposition animation, LottieLayer[] layerSet, LottieLayer layer, int layerIndex,
        LottieAffine transform, double alpha, double frame, LottieRect clipBounds, ILottieSink sink, int depth)
    {
        if (!layer.IsActiveAt(frame)) { return; }
        //Mattes that refer to each other stop here rather than recursing for ever (precompositions
        //  that hold themselves are not entered again, below)
        if (depth > 64) { return; }
        sink.BeginLayerGroup(layer.Name, layerIndex);
        LottieAffine parentTransform = transform;
        transform = ComputeTransform(layerSet, layer, parentTransform, frame);
        var fullRect = LottieArea.FromRect(new LottieRect(0d, 0d, animation.Width, animation.Height));
        if (layer.HasMatte)
        {
            //An extra layer isolates the matte's blending
            sink.PushLayer(LottieBlendMode.Normal, 1f, parentTransform, fullRect);
            if (layer.MatteIndex >= 0 && layer.MatteIndex < layerSet.Length)
            {
                RenderLayer(animation, layerSet, layerSet[layer.MatteIndex], 0, parentTransform, alpha, frame, clipBounds, sink, depth + 1);
            }
            LottieBlendMode mode = layer.MatteBlend switch
            {
                LottieMatteBlend.SourceIn => LottieBlendMode.SourceIn,
                LottieMatteBlend.SourceOut => LottieBlendMode.SourceOut,
                _ => LottieBlendMode.Normal,
            };
            sink.PushLayer(mode, 1f, parentTransform, fullRect);
        }
        alpha = alpha * layer.Opacity.Scalar(frame) / 100d;
        foreach (LottieGeometry mask in layer.Masks)
        {
            mask.Evaluate(frame, _maskElements);
            sink.PushClipLayer(transform, LottieArea.FromPath(_maskElements));
            _maskElements.Clear();
        }
        switch (layer.Content)
        {
            case LottieContentKind.Instance:
                if (layer.ContentName != null && animation.Assets.TryGetValue(layer.ContentName, out LottieLayer[] assetLayers)
                    && _openPrecompositions.Add(layer.ContentName))
                {
                    try
                    {
                        double assetFrame = frame / layer.Stretch;
                        double frameDelta = -layer.StartFrame / layer.Stretch;
                        for (int i = assetLayers.Length - 1; i >= 0; i--)
                        {
                            LottieLayer assetLayer = assetLayers[i];
                            if (assetLayer.IsMask) { continue; }
                            RenderLayer(animation, assetLayers, assetLayer, 0, transform, alpha, assetFrame + frameDelta, clipBounds, sink, depth + 1);
                        }
                    }
                    finally
                    {
                        _openPrecompositions.Remove(layer.ContentName);
                    }
                }
                break;
            case LottieContentKind.Image:
                if (layer.ContentName != null && animation.Images.TryGetValue(layer.ContentName, out LottieImageAssetModel image))
                {
                    //Lottie keeps what an image draws inside its authored box
                    bool bounded = image.Width is double w && image.Height is double h && w > 0d && h > 0d;
                    if (bounded)
                    {
                        sink.PushClipLayer(transform, LottieArea.FromRect(new LottieRect(0d, 0d, image.Width.Value, image.Height.Value)));
                    }
                    sink.DrawImage(image, transform, alpha);
                    if (bounded) { sink.PopLayer(); }
                }
                break;
            case LottieContentKind.Shapes:
                RenderShapes(layer.Shapes, transform, alpha, frame);
                _batch.Render(sink, clipBounds);
                _batch.Clear();
                break;
        }
        int pops = layer.Masks.Count + (layer.HasMatte ? 2 : 0);
        for (int i = 0; i < pops; i++) { sink.PopLayer(); }
        sink.EndLayerGroup();
    }

    private void RenderShapes(List<LottieShape> shapes, LottieAffine transform, double alpha, double frame)
    {
        //The local top of the geometry stack: later draws are bounded by it
        int geometryStart = _batch.Geometries.Count;
        //Geometry cannot merge across group coordinate spaces
        _batch.DrawnGeometry = geometryStart;
        //The top of the draw stack, for repeaters
        int drawStart = _batch.Draws.Count;
        foreach (LottieShape shape in shapes)
        {
            switch (shape.Kind)
            {
                case LottieShapeKind.Group:
                {
                    LottieAffine groupTransform = LottieAffine.Identity;
                    double groupAlpha = 1d;
                    if (shape.GroupTransform != null)
                    {
                        groupTransform = shape.GroupTransform.Transform.Evaluate(frame);
                        groupAlpha = shape.GroupTransform.Opacity.Scalar(frame) / 100d;
                    }
                    RenderShapes(shape.Children, groupTransform, alpha * groupAlpha, frame);
                    break;
                }
                case LottieShapeKind.Geometry:
                    _batch.PushGeometry(shape.Geometry, LottieAffine.Identity, frame);
                    break;
                case LottieShapeKind.Draw:
                    _batch.PushDraw(shape.Draw, alpha, geometryStart, frame);
                    break;
                case LottieShapeKind.Repeater:
                    _batch.Repeat(shape.Repeater.Evaluate(frame), geometryStart, drawStart);
                    break;
                case LottieShapeKind.Trim:
                    _batch.ApplyTrim(shape.Trim, frame, geometryStart);
                    break;
            }
        }
        for (int i = geometryStart; i < _batch.Geometries.Count; i++)
        {
            GeometryData g = _batch.Geometries[i];
            g.Transform = transform * g.Transform;
        }
        for (int i = drawStart; i < _batch.Draws.Count; i++)
        {
            DrawData d = _batch.Draws[i];
            d.Transform = transform * d.Transform;
        }
        _batch.DrawnGeometry = _batch.Geometries.Count;
    }

    //A layer's transform through its parent chain (a chain longer than the layer list - a cycle -
    //  stops)
    private static LottieAffine ComputeTransform(LottieLayer[] layerSet, LottieLayer layer, LottieAffine globalTransform, double frame)
    {
        LottieAffine transform = layer.Transform.Evaluate(frame);
        int? parentIndex = layer.Parent;
        int count = 0;
        while (parentIndex is int index)
        {
            if (count >= layerSet.Length) { break; }
            if (index < 0 || index >= layerSet.Length) { break; }
            LottieLayer parent = layerSet[index];
            parentIndex = parent.Parent;
            transform = parent.Transform.Evaluate(frame) * transform;
            count++;
        }
        return globalTransform * transform;
    }

    //A fill or stroke ready to draw: its stroke, brush and alpha, its transform and the range of
    //  geometries it paints
    private sealed class DrawData
    {
        public LottieStrokeValues Stroke;
        public LottieBrushValue Brush;
        public bool EvenOdd;
        public double Alpha;
        public LottieAffine Transform;
        public int GeometryStart;
        public int GeometryEnd;
        //Only repeaters that copied this style may share its opacity layers with other styles
        public int RepeaterDepth;

        public DrawData Clone() => (DrawData)MemberwiseClone();
    }

    //A repeater copy's opacity layer
    private readonly struct CopyLayer : IEquatable<CopyLayer>
    {
        public readonly int Id;
        public readonly double Alpha;

        public CopyLayer(int id, double alpha)
        {
            Id = id;
            Alpha = alpha;
        }

        public bool Equals(CopyLayer other) => Id == other.Id && Alpha.Equals(other.Alpha);

        public override bool Equals(object obj) => obj is CopyLayer other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Id, Alpha);
    }

    //A piece of geometry: a range of the batch's elements, its transform and the repeater copies it
    //  belongs to (outermost first)
    private sealed class GeometryData
    {
        public int ElementStart;
        public int ElementEnd;
        public LottieAffine Transform;
        public List<CopyLayer> Copies = new List<CopyLayer>();

        public GeometryData Clone()
        {
            var copy = (GeometryData)MemberwiseClone();
            copy.Copies = new List<CopyLayer>(Copies);
            return copy;
        }

        //The copies up to the last translucent one (opaque ancestors still tell separate instances
        //  of translucent descendants apart)
        public int OpacityCopyCount
        {
            get
            {
                for (int i = Copies.Count - 1; i >= 0; i--)
                {
                    if (Copies[i].Alpha != 1d) { return i + 1; }
                }
                return 0;
            }
        }
    }

    private sealed class Batch
    {
        public readonly List<LottiePathElement> Elements = new List<LottiePathElement>();
        public readonly List<GeometryData> Geometries = new List<GeometryData>();
        public readonly List<DrawData> Draws = new List<DrawData>();
        private readonly List<GeometryData> _repeatGeometries = new List<GeometryData>();
        private readonly List<DrawData> _repeatDraws = new List<DrawData>();
        private int _nextCopy;
        //Geometries at the most recent draw: those are not merged into any more
        public int DrawnGeometry;
        private List<LottiePathElement> _trimElements = new List<LottiePathElement>();

        public void PushGeometry(LottieGeometry geometry, LottieAffine transform, double frame)
        {
            //Merged into the previous geometry when no draw has used it yet and it has the same transform
            if (DrawnGeometry < Geometries.Count && Geometries[Geometries.Count - 1].Transform == transform)
            {
                geometry.Evaluate(frame, Elements);
                Geometries[Geometries.Count - 1].ElementEnd = Elements.Count;
            }
            else
            {
                int start = Elements.Count;
                geometry.Evaluate(frame, Elements);
                Geometries.Add(new GeometryData { ElementStart = start, ElementEnd = Elements.Count, Transform = transform });
            }
        }

        public void PushDraw(LottieDraw draw, double alpha, int geometryStart, double frame)
        {
            Draws.Add(new DrawData
            {
                Stroke = draw.Stroke?.Evaluate(frame),
                Brush = draw.Brush.Evaluate(frame),
                EvenOdd = draw.EvenOdd,
                Alpha = alpha * draw.Opacity.Scalar(frame) / 100d,
                Transform = LottieAffine.Identity,
                GeometryStart = geometryStart,
                GeometryEnd = Geometries.Count,
            });
            DrawnGeometry = Geometries.Count;
        }

        public void Repeat(LottieRepeaterValues repeater, int geometryStart, int drawStart)
        {
            if (repeater.Copies == 0)
            {
                Geometries.RemoveRange(geometryStart, Geometries.Count - geometryStart);
                Draws.RemoveRange(drawStart, Draws.Count - drawStart);
                DrawnGeometry = Geometries.Count;
                return;
            }
            if (geometryStart == Geometries.Count) { return; }

            //The geometries and draws the repeater copies, moved aside
            _repeatGeometries.AddRange(Geometries.GetRange(geometryStart, Geometries.Count - geometryStart));
            Geometries.RemoveRange(geometryStart, Geometries.Count - geometryStart);
            _repeatDraws.AddRange(Draws.GetRange(drawStart, Draws.Count - drawStart));
            Draws.RemoveRange(drawStart, Draws.Count - drawStart);
            int geometryCount = _repeatGeometries.Count;
            double startAlpha = repeater.StartOpacity / 100d;
            double endAlpha = repeater.EndOpacity / 100d;
            double deltaAlpha = repeater.Copies > 1 ? (endAlpha - startAlpha) / (repeater.Copies - 1) : 0d;
            //Later styles walk the geometry directly, so it must be in painting order too
            for (int copy = 0; copy < repeater.Copies; copy++)
            {
                int i = repeater.Above ? copy : repeater.Copies - 1 - copy;
                LottieAffine transform = repeater.Transform(i);
                var copyLayer = new CopyLayer(_nextCopy, startAlpha + (deltaAlpha * i));
                _nextCopy++;
                foreach (GeometryData geometry in _repeatGeometries)
                {
                    GeometryData g = geometry.Clone();
                    g.Transform = transform * g.Transform;
                    g.Copies.Insert(0, copyLayer);
                    Geometries.Add(g);
                }
            }

            //Draws are taken in reverse, unlike geometries
            for (int copy = repeater.Copies - 1; copy >= 0; copy--)
            {
                int copyStart = geometryStart + (copy * geometryCount);
                int i = repeater.Above ? copy : repeater.Copies - 1 - copy;
                LottieAffine transform = repeater.Transform(i);
                foreach (DrawData source in _repeatDraws)
                {
                    DrawData draw = source.Clone();
                    int start = draw.GeometryStart - geometryStart;
                    int end = draw.GeometryEnd - geometryStart;
                    draw.GeometryStart = copyStart + start;
                    draw.GeometryEnd = copyStart + end;
                    draw.Transform = transform * draw.Transform;
                    draw.RepeaterDepth++;
                    Draws.Add(draw);
                }
            }
            _repeatGeometries.Clear();
            _repeatDraws.Clear();
            //No merging until new geometries are pushed
            DrawnGeometry = Geometries.Count;
        }

        public void ApplyTrim(LottieTrimModel trim, double frame, int geometryStart)
        {
            if (!trim.Normalized(frame, out double s0, out double e0, out bool wraps, out double s1, out double e1))
            {
                for (int i = geometryStart; i < Geometries.Count; i++)
                {
                    Geometries[i].ElementStart = 0;
                    Geometries[i].ElementEnd = 0;
                }
                return;
            }
            if (s0 <= 1e-9 && e0 >= 1d - 1e-9 && !wraps) { return; }

            for (int i = 0; i < geometryStart; i++)
            {
                GeometryData g = Geometries[i];
                for (int k = g.ElementStart; k < g.ElementEnd; k++) { _trimElements.Add(Elements[k]); }
            }

            for (int gi = geometryStart; gi < Geometries.Count; gi++)
            {
                GeometryData geometry = Geometries[gi];
                List<LottieSegment> segments = LottiePathMath.Segments(Elements.GetRange(geometry.ElementStart, geometry.ElementEnd - geometry.ElementStart));
                double totalLength = 0d;
                var lengths = new double[segments.Count];
                for (int i = 0; i < segments.Count; i++)
                {
                    lengths[i] = LottiePathMath.ArcLength(segments[i]);
                    totalLength += lengths[i];
                }
                if (!(totalLength > 0d) || segments.Count == 0)
                {
                    int position = _trimElements.Count;
                    geometry.ElementStart = position;
                    geometry.ElementEnd = position;
                    continue;
                }

                var trimmed = new List<LottiePathElement>();
                for (int range = 0; range < (wraps ? 2 : 1); range++)
                {
                    double startLength = (range == 0 ? s0 : s1) * totalLength;
                    double endLength = (range == 0 ? e0 : e1) * totalLength;
                    double current = 0d;
                    bool needMove = true;
                    for (int i = 0; i < segments.Count; i++)
                    {
                        LottieSegment segment = segments[i];
                        double segmentLength = lengths[i];
                        double segmentEnd = current + segmentLength;
                        if (segmentEnd < startLength - 1e-9)
                        {
                            current = segmentEnd;
                            continue;
                        }
                        if (current > endLength + 1e-9) { break; }
                        double tStart = current < startLength
                            ? Math.Clamp(LottiePathMath.InverseArcLength(segment, startLength - current), 0d, 1d)
                            : 0d;
                        double tEnd = segmentEnd > endLength
                            ? Math.Clamp(LottiePathMath.InverseArcLength(segment, endLength - current), 0d, 1d)
                            : 1d;
                        if (tEnd > tStart + 1e-9)
                        {
                            LottieSegment sub = LottiePathMath.Subsegment(segment, tStart, tEnd);
                            if (needMove)
                            {
                                trimmed.Add(LottiePathElement.MoveTo(sub.Start));
                                needMove = false;
                            }
                            switch (sub.Degree)
                            {
                                case 1: trimmed.Add(LottiePathElement.LineTo(sub.P1)); break;
                                case 2: trimmed.Add(LottiePathElement.QuadTo(sub.P1, sub.P2)); break;
                                default: trimmed.Add(LottiePathElement.CurveTo(sub.P1, sub.P2, sub.P3)); break;
                            }
                        }
                        current = segmentEnd;
                    }
                }

                int newStart = _trimElements.Count;
                _trimElements.AddRange(trimmed);
                geometry.ElementStart = newStart;
                geometry.ElementEnd = _trimElements.Count;
            }

            int offset = 0;
            for (int i = 0; i < geometryStart; i++)
            {
                GeometryData g = Geometries[i];
                int length = g.ElementEnd - g.ElementStart;
                g.ElementStart = offset;
                g.ElementEnd = offset + length;
                offset += length;
            }

            Elements.Clear();
            Elements.AddRange(_trimElements);
            _trimElements.Clear();
        }

        public void Render(ILottieSink sink, LottieRect clipBounds)
        {
            List<CopyLayer> activeCopies = new List<CopyLayer>();
            int activeDraw = -1;
            int activeRepeaterDepth = 0;
            var path = new List<LottiePathElement>();
            LottieArea copyArea = null;

            for (int drawIndex = Draws.Count - 1; drawIndex >= 0; drawIndex--)
            {
                DrawData draw = Draws[drawIndex];
                if (draw.Alpha <= 0d || !draw.Transform.IsFinite) { continue; }
                LottieAffine styleInverse = draw.Transform.Inverse();
                //A singular style transform collapses both fill and stroke to nothing
                if (!styleInverse.IsFinite) { continue; }
                //Compound paths are assembled after group transforms and modifiers are resolved
                int chunkStart = draw.GeometryStart;
                while (chunkStart < draw.GeometryEnd)
                {
                    int chunkEnd = chunkStart + 1;
                    while (chunkEnd < draw.GeometryEnd && SameOpacityCopies(Geometries[chunkStart], Geometries[chunkEnd])) { chunkEnd++; }
                    GeometryData first = Geometries[chunkStart];
                    int copyCount = first.OpacityCopyCount;
                    bool skip = false;
                    for (int c = 0; c < copyCount; c++)
                    {
                        if (first.Copies[c].Alpha <= 0d) { skip = true; break; }
                    }
                    if (!skip)
                    {
                        int shared = 0;
                        int limit = Math.Min(activeCopies.Count, copyCount);
                        while (shared < limit)
                        {
                            CopyLayer active = activeCopies[shared];
                            CopyLayer next = first.Copies[shared];
                            bool sameDraw = activeDraw == drawIndex;
                            if (!(active.Id == next.Id && (sameDraw || (shared < activeRepeaterDepth && shared < draw.RepeaterDepth)))) { break; }
                            shared++;
                        }
                        for (int c = activeCopies.Count - 1; c >= shared; c--)
                        {
                            if (activeCopies[c].Alpha != 1d) { sink.PopLayer(); }
                        }
                        for (int c = shared; c < copyCount; c++)
                        {
                            CopyLayer copy = first.Copies[c];
                            if (copy.Alpha != 1d)
                            {
                                copyArea ??= LottieArea.FromRect(clipBounds);
                                sink.PushLayer(LottieBlendMode.Normal, (float)copy.Alpha, LottieAffine.Identity, copyArea);
                            }
                        }
                        activeCopies = first.Copies.GetRange(0, copyCount);
                        activeDraw = drawIndex;
                        activeRepeaterDepth = draw.RepeaterDepth;
                        RenderDraw(draw, styleInverse, chunkStart, chunkEnd, path, sink);
                    }
                    chunkStart = chunkEnd;
                }
            }
            for (int c = activeCopies.Count - 1; c >= 0; c--)
            {
                if (activeCopies[c].Alpha != 1d) { sink.PopLayer(); }
            }
        }

        private static bool SameOpacityCopies(GeometryData a, GeometryData b)
        {
            int na = a.OpacityCopyCount;
            int nb = b.OpacityCopyCount;
            if (na != nb) { return false; }
            for (int i = 0; i < na; i++)
            {
                if (!a.Copies[i].Equals(b.Copies[i])) { return false; }
            }
            return true;
        }

        private void RenderDraw(DrawData draw, LottieAffine styleInverse, int geometryStart, int geometryEnd,
            List<LottiePathElement> path, ILottieSink sink)
        {
            LottieBrushValue brush = draw.Alpha != 1d ? draw.Brush.MultiplyAlpha((float)draw.Alpha) : draw.Brush;
            path.Clear();
            for (int gi = geometryStart; gi < geometryEnd; gi++)
            {
                GeometryData geometry = Geometries[gi];
                if (geometry.Transform == draw.Transform)
                {
                    for (int k = geometry.ElementStart; k < geometry.ElementEnd; k++) { path.Add(Elements[k]); }
                }
                else
                {
                    LottieAffine transform = styleInverse * geometry.Transform;
                    if (transform.IsFinite)
                    {
                        for (int k = geometry.ElementStart; k < geometry.ElementEnd; k++) { path.Add(Elements[k].Transform(transform)); }
                    }
                }
            }
            if (path.Count > 0)
            {
                sink.Draw(draw.Stroke, draw.Transform, brush, draw.EvenOdd, path);
            }
        }

        public void Clear()
        {
            Elements.Clear();
            Geometries.Clear();
            Draws.Clear();
            _repeatGeometries.Clear();
            _repeatDraws.Clear();
            _nextCopy = 0;
            DrawnGeometry = 0;
            _trimElements.Clear();
        }
    }
}
