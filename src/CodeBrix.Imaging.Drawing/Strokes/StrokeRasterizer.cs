using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.PixelFormats;

namespace CodeBrix.Imaging.Drawing.Strokes;

//THE STROKE RASTERISER: a stroke set drawn into a premultiplied float buffer in device pixels, in
//  shared managed code, transcribed from the reference renderer's stroke shader (strokes.wgsl
//  vs_stroke / stroke_cover / fs_stroke / fs_stroke_height).
//
//  PREPARE (once per draw, per stroke, row-parallel over strokes - each stroke's values computed by
//  one thread): the record at the time - its progress, the boil's jitter, the flow's turn, its two
//  anchors blended, the element's map to the device, the thin-stroke rule (narrower than a device
//  pixel: one pixel wide at less alpha), its colour (own, or picked) premultiplied in the working
//  colour space - and the affine map from a device point to the stroke's own (s, across), with its
//  oriented box (the painted part grown by one device pixel each way) and that box's device bounds.
//
//  RASTERISE (TILE-PARALLEL): the buffer is split into 64 x 64 tiles (even-aligned, so every 2 x 2
//  quad lies in one tile); the strokes are binned to the tiles they touch ONCE, in record order;
//  every tile then runs its strokes IN RECORD ORDER over its own pixels only. Each output value is
//  therefore written by exactly one thread in a fixed order: the result is bit-identical at any
//  thread count and in both packages. Per pixel centre: the outline distance f = |a - c(s)| - h(s)
//  smoothed over a device pixel by the quad's finite differences (the GPU's fine dpdx/dpdy),
//  the brush's head (a straight cut smoothed over a pixel, or a fade over the head softness), the
//  tip (trilinear, level from the analytic derivatives of its coordinates), then source-over in
//  record order. Float arithmetic plus MathF.Pow, MathF.Sqrt, MathF.Cos, MathF.Sin, MathF.Log2 and
//  the noise/colour helpers' documented calls.
internal static class StrokeRasterizer
{
    internal const int TileSize = 64;

    //One draw's inputs
    internal sealed class Frame
    {
        internal BrushStrokeSet Set;
        internal BrushTips Tips;
        internal bool UseTips = true;
        internal Matrix3x2[] Anchors = Array.Empty<Matrix3x2>();
        //Element (set coordinates after the anchors) -> device pixels
        internal Matrix3x2 ToDevice = Matrix3x2.Identity;
        //The set's time: session seconds minus the shape's offset
        internal double Time;
        internal float HeadSoftness;
        internal bool Mirror = true;
        internal StrokeBoil Boil;
        internal StrokeFlow Flow;
        internal StrokePickup Pickup;
        internal WorkingColorSpace Space = WorkingColorSpaces.Default;
    }

    //One stroke made ready for its pixels
    internal struct Prepared
    {
        internal bool Live;
        internal float Cx, Cy;
        internal float Sx, Sy, Ax, Ay;
        internal float Half, Bow, Profile, Cut, HeadSoftness;
        internal bool CutOn;
        internal float R, G, B, A;
        internal float HeightScale;
        internal int TipLayer;
        internal bool Mirrored, Reversed;
        internal float SLo, SHi, ALo, AHi;
        internal int Left, Top, Right, Bottom;
    }

    //The device box of the live strokes (whole pixels, clipped to 0..limit); false when none
    internal static bool TryGetBox(Prepared[] prepared, out int left, out int top, out int right, out int bottom)
    {
        left = top = Int32.MaxValue;
        right = bottom = Int32.MinValue;
        bool any = false;
        foreach (Prepared p in prepared)
        {
            if (!p.Live) { continue; }
            any = true;
            left = Math.Min(left, p.Left);
            top = Math.Min(top, p.Top);
            right = Math.Max(right, p.Right);
            bottom = Math.Max(bottom, p.Bottom);
        }
        return any && right > left && bottom > top;
    }

    //Every stroke that may show at the frame's time, made ready; strokes outside the device
    //  (0..limitWidth, 0..limitHeight) are not live
    internal static Prepared[] Prepare(Frame frame, int limitWidth, int limitHeight)
    {
        BrushStrokeSet set = frame.Set;
        float time = (float)frame.Time;
        int count = set.DrawnCount(time);
        var prepared = new Prepared[count];
        if (count == 0) { return prepared; }
        StrokeColorMath color = frame.Pickup == null ? null : new StrokeColorMath(frame.Pickup);
        bool boil = frame.Boil != null && frame.Boil.Rate > 0f;
        int epoch = boil ? unchecked((int)StrokeBoil.GetEpoch(frame.Time, frame.Boil.Rate)) : 0;
        BrushStrokeRecord[] records = set.RecordArray;
        PlaneKernels.ForRows(count, count * 64, i =>
        {
            prepared[i] = PrepareOne(frame, records[i], set.OwnWeightBits(i), time, boil, epoch, color, 1f, false, limitWidth, limitHeight);
        });
        return prepared;
    }

    //A stroke-level transition at its fraction (strokes.wgsl vs_stroke's STROKE_MORPH part): every
    //  slot in the order of the nearer painting (the first's below 0.5), each at its own fraction
    //  under the spread - exactly its first stroke at 0, its second at 1, painting off or on without
    //  a partner, and between them morph_record with the own colour mixed in the shader's Oklab
    internal static Prepared[] PrepareMorph(Frame frame, BrushStrokeMorph morph, float[] delays, float spread, float fraction,
        int limitWidth, int limitHeight)
    {
        int[] order = morph.VariantOrder(fraction >= 0.5f ? 1 : 0);
        var prepared = new Prepared[order.Length];
        if (order.Length == 0) { return prepared; }
        float time = (float)frame.Time;
        StrokeColorMath color = frame.Pickup == null ? null : new StrokeColorMath(frame.Pickup);
        bool boil = frame.Boil != null && frame.Boil.Rate > 0f;
        int epoch = boil ? unchecked((int)StrokeBoil.GetEpoch(frame.Time, frame.Boil.Rate)) : 0;
        PlaneKernels.ForRows(order.Length, order.Length * 64, i =>
        {
            int slot = order[i];
            StrokePair pair = morph.PairAt(slot);
            morph.GetEnds(pair, out BrushStrokeRecord a, out BrushStrokeRecord b);
            morph.GetOwnWeights(pair, out float wa, out float wb);
            float f = BrushStrokeMorph.PairFraction(fraction, spread, delays[slot]);
            StrokePairKind kind = pair.Kind;
            if (kind == StrokePairKind.Leaves)
            {
                prepared[i] = PrepareStroke(frame, a, wa, time, boil, epoch, color, 1f - f, false, limitWidth, limitHeight);
            }
            else if (kind == StrokePairKind.Arrives)
            {
                prepared[i] = PrepareStroke(frame, b, wb, time, boil, epoch, color, f, false, limitWidth, limitHeight);
            }
            else if (f >= 1f)
            {
                prepared[i] = PrepareStroke(frame, b, wb, time, boil, epoch, color, 1f, false, limitWidth, limitHeight);
            }
            else if (f > 0f)
            {
                prepared[i] = PrepareMorphed(frame, a, b, wa, wb, f, time, boil, epoch, color, limitWidth, limitHeight);
            }
            else
            {
                prepared[i] = PrepareStroke(frame, a, wa, time, boil, epoch, color, 1f, false, limitWidth, limitHeight);
            }
        });
        return prepared;
    }

    //strokes.wgsl morph_record and the own colour of a pair between its strokes (0 < f < 1): sizes,
    //  times and the anchor blend mixed, the angle the shorter way in radians (bend flipped when that
    //  uses the stroke's symmetry), the own colour mixed in the shader's Oklab from linear light (not
    //  rounded), alpha linearly; tip, seed and anchors switch at halfway; the own weight linearly
    private static Prepared PrepareMorphed(Frame frame, BrushStrokeRecord a, BrushStrokeRecord b, float wa, float wb, float f, float time,
        bool boil, int epoch, StrokeColorMath color, int limitWidth, int limitHeight)
    {
        float ra = (float)(a.Angle * (Math.PI / 180.0)), rb = (float)(b.Angle * (Math.PI / 180.0));
        float turn = BrushStrokeMorph.ShorterTurnRadians(ra, rb, out bool flipped);
        bool late = f >= 0.5f;
        BrushStrokeRecord side = late ? b : a;
        var m = new BrushStrokeRecord(new PointF(Mix(a.Center.X, b.Center.X, f), Mix(a.Center.Y, b.Center.Y, f)),
            Mix(a.Length, b.Length, f), Mix(a.Width, b.Width, f), a.Angle, a.Color)
        {
            Bend = Mix(a.Bend, flipped ? -b.Bend : b.Bend, f),
            Profile = Mix(a.Profile, b.Profile, f),
            Load = Mix(a.Load, b.Load, f),
            StartTime = Mix(a.StartTime, b.StartTime, f),
            EndTime = Mix(a.EndTime, b.EndTime, f),
            AnchorBlend = Mix(a.AnchorBlend, b.AnchorBlend, f),
            Tip = side.Tip,
            FirstAnchor = side.FirstAnchor,
            SecondAnchor = side.SecondAnchor,
            Seed = side.Seed,
        };
        Rgba32 pa = a.Color.ToRgba32(), pb = b.Color.ToRgba32();
        var la = new Vector3(ColorMix.SrgbToLinear(pa.R / 255f), ColorMix.SrgbToLinear(pa.G / 255f), ColorMix.SrgbToLinear(pa.B / 255f));
        var lb = new Vector3(ColorMix.SrgbToLinear(pb.R / 255f), ColorMix.SrgbToLinear(pb.G / 255f), ColorMix.SrgbToLinear(pb.B / 255f));
        Vector3 oa = StrokeColorMath.LinearToOklab(la), ob = StrokeColorMath.LinearToOklab(lb);
        Vector3 mixed = StrokeColorMath.OklabToLinear(new Vector3(Mix(oa.X, ob.X, f), Mix(oa.Y, ob.Y, f), Mix(oa.Z, ob.Z, f)));
        var own = new Vector4(Clamp01(mixed.X), Clamp01(mixed.Y), Clamp01(mixed.Z), Mix(pa.A / 255f, pb.A / 255f, f));
        return PrepareStroke(frame, m, Mix(wa, wb, f), time, boil, epoch, color, 1f, late && flipped, limitWidth, limitHeight,
            ra + (turn * f), own);
    }

    //strokes.wgsl vs_stroke for one record (painted: a transition's paint-off/on factor; reversed: a
    //  pair drawn turned the other way round - both for stroke-level transitions)
    //  angleRadians: the angle as the shader holds it (a morphed pair's), instead of the record's;
    //  ownLinear: the own colour as straight linear light and alpha (a morphed pair's), instead of
    //  the record's bytes
    internal static Prepared PrepareOne(Frame frame, BrushStrokeRecord r, byte ownWeightBits, float t, bool boil, int epoch,
        StrokeColorMath color, float painted, bool reversed, int limitWidth, int limitHeight)
        => PrepareStroke(frame, r, BrushStrokeSet.OwnWeightOf(ownWeightBits), t, boil, epoch, color, painted, reversed, limitWidth, limitHeight);

    //PrepareOne with the own weight as a value (a morphed pair's mixes linearly)
    internal static Prepared PrepareStroke(Frame frame, BrushStrokeRecord r, float ownWeight, float t, bool boil, int epoch,
        StrokeColorMath color, float painted, bool reversed, int limitWidth, int limitHeight, float? angleRadians = null,
        Vector4? ownLinear = null)
    {
        var result = new Prepared();
        float p = ProgressF32(r.StartTime, r.EndTime, t) * painted;
        if (!(p > 0f)) { return result; }
        float cx = r.Center.X, cy = r.Center.Y;
        float angle = angleRadians ?? (float)(r.Angle * (Math.PI / 180.0));
        float len = r.Length, width = r.Width;
        if (boil)
        {
            StrokeBoil b = frame.Boil;
            int seed = unchecked((int)r.Seed);
            cx += b.Offset * HashUnit(ShaderNoise.Hash(b.Seed, seed, epoch, 0));
            cy += b.Offset * HashUnit(ShaderNoise.Hash(b.Seed, seed, epoch, 1));
            angle += (float)(b.Turn * (Math.PI / 180.0)) * HashUnit(ShaderNoise.Hash(b.Seed, seed, epoch, 2));
            float k = 1f + (b.Size * HashUnit(ShaderNoise.Hash(b.Seed, seed, epoch, 3)));
            len *= k;
            width *= k;
        }
        if (frame.Flow != null)
        {
            StrokeFlow f = frame.Flow;
            angle += (float)(f.Turn * (Math.PI / 180.0))
                * ShaderNoise.Once(f.Seed, r.Center.X * f.Frequency, r.Center.Y * f.Frequency, t * f.Speed, true, true);
        }
        //The two anchors blended, then the element's map to the device
        float blend = Math.Clamp(r.AnchorBlend, 0f, 1f);
        Matrix3x2 a0 = AnchorAt(frame.Anchors, r.FirstAnchor), a1 = AnchorAt(frame.Anchors, r.SecondAnchor);
        var m0 = new Vector4(Mix(a0.M11, a1.M11, blend), Mix(a0.M12, a1.M12, blend), Mix(a0.M21, a1.M21, blend), Mix(a0.M22, a1.M22, blend));
        var m1 = new Vector2(Mix(a0.M31, a1.M31, blend), Mix(a0.M32, a1.M32, blend));
        Matrix3x2 d = frame.ToDevice;
        float dirX = MathF.Cos(angle), dirY = MathF.Sin(angle);
        float nrmX = -dirY, nrmY = dirX;
        float ceX = (m0.X * cx) + (m0.Z * cy) + m1.X, ceY = (m0.Y * cx) + (m0.W * cy) + m1.Y;
        float cdX = (d.M11 * ceX) + (d.M21 * ceY) + d.M31, cdY = (d.M12 * ceX) + (d.M22 * ceY) + d.M32;
        float vx = dirX * len, vy = dirY * len;
        float wx = (m0.X * vx) + (m0.Z * vy), wy = (m0.Y * vx) + (m0.W * vy);
        float udX = (d.M11 * wx) + (d.M21 * wy), udY = (d.M12 * wx) + (d.M22 * wy);
        float nx = (m0.X * nrmX) + (m0.Z * nrmY), ny = (m0.Y * nrmX) + (m0.W * nrmY);
        float ndX = (d.M11 * nx) + (d.M21 * ny), ndY = (d.M12 * nx) + (d.M22 * ny);
        float ul = MathF.Max(MathF.Sqrt((udX * udX) + (udY * udY)), 1e-6f);
        float nl = MathF.Max(MathF.Sqrt((ndX * ndX) + (ndY * ndY)), 1e-6f);
        //The thin-stroke rule: narrower than a device pixel = one pixel wide at less alpha
        float half = width * 0.5f;
        float alpha = r.Load;
        float deviceWidth = width * nl;
        if (deviceWidth < 1f)
        {
            alpha *= deviceWidth;
            half = 0.5f / nl;
        }
        float bow = r.Bend * len;
        float profile = r.Profile;
        //The device point -> (s, across) map
        float det = (udX * ndY) - (ndX * udY);
        if (!(MathF.Abs(det) > 0f) || !Single.IsFinite(det) || !Single.IsFinite(cdX) || !Single.IsFinite(cdY)) { return result; }
        result.Cx = cdX;
        result.Cy = cdY;
        result.Sx = ndY / det;
        result.Sy = -ndX / det;
        result.Ax = -udY / det;
        result.Ay = udX / det;
        //The colour, straight encoded, and its alpha
        float er, eg, eb, ca;
        if (ownLinear.HasValue)
        {
            Vector4 o = ownLinear.Value;
            er = ColorMix.LinearToSrgb(o.X);
            eg = ColorMix.LinearToSrgb(o.Y);
            eb = ColorMix.LinearToSrgb(o.Z);
            ca = o.W * alpha;
        }
        else
        {
            Rgba32 own = r.Color.ToRgba32();
            er = own.R / 255f;
            eg = own.G / 255f;
            eb = own.B / 255f;
            ca = (own.A / 255f) * alpha;
        }
        if (color != null)
        {
            Vector3 linearOwn = ownLinear.HasValue
                ? new Vector3(ownLinear.Value.X, ownLinear.Value.Y, ownLinear.Value.Z)
                : new Vector3(ColorMix.SrgbToLinear(er), ColorMix.SrgbToLinear(eg), ColorMix.SrgbToLinear(eb));
            Vector3 picked = color.Picked(linearOwn, new Vector2(cx, cy), new Vector2(dirX, dirY), new Vector2(nrmX, nrmY), len, bow, m0, m1,
                r.Seed, ownWeight, out float pickedAlpha);
            er = ColorMix.LinearToSrgb(picked.X);
            eg = ColorMix.LinearToSrgb(picked.Y);
            eb = ColorMix.LinearToSrgb(picked.Z);
            ca *= pickedAlpha;
        }
        WorkingColorSpace space = frame.Space;
        result.R = WorkingColorSpaces.ToWorking(er, space) * ca;
        result.G = WorkingColorSpaces.ToWorking(eg, space) * ca;
        result.B = WorkingColorSpaces.ToWorking(eb, space) * ca;
        result.A = ca;
        result.HeightScale = alpha;
        result.Half = half;
        result.Bow = bow;
        result.Profile = profile;
        result.Cut = -0.5f + p;
        result.CutOn = p < 1f;
        result.HeadSoftness = frame.HeadSoftness;
        BrushTips tips = frame.Tips;
        result.TipLayer = frame.UseTips && tips != null && r.Tip > 0 && r.Tip <= tips.Count ? r.Tip - 1 : -1;
        result.Reversed = reversed;
        result.Mirrored = (frame.Mirror && (r.Seed & 1u) == 1u) != reversed;
        //The oriented box: the painted part, one device pixel more each way
        Extent(bow, half, profile, -0.5f, -0.5f + p, out float lo, out float hi);
        result.SLo = -0.5f - (1f / ul);
        result.SHi = (-0.5f + p) + (1f / ul);
        result.ALo = lo - (1f / nl);
        result.AHi = hi + (1f / nl);
        float minX = Single.PositiveInfinity, minY = Single.PositiveInfinity, maxX = Single.NegativeInfinity, maxY = Single.NegativeInfinity;
        for (int corner = 0; corner < 4; corner++)
        {
            float s = (corner & 1) == 0 ? result.SLo : result.SHi;
            float a = (corner & 2) == 0 ? result.ALo : result.AHi;
            float x = cdX + (udX * s) + (ndX * a), y = cdY + (udY * s) + (ndY * a);
            minX = MathF.Min(minX, x);
            minY = MathF.Min(minY, y);
            maxX = MathF.Max(maxX, x);
            maxY = MathF.Max(maxY, y);
        }
        if (!Single.IsFinite(minX) || !Single.IsFinite(minY) || !Single.IsFinite(maxX) || !Single.IsFinite(maxY)) { return result; }
        double left = Math.Max(0.0, Math.Floor(minX) - 1.0), top = Math.Max(0.0, Math.Floor(minY) - 1.0);
        double right = Math.Min(limitWidth, Math.Ceiling(maxX) + 1.0), bottom = Math.Min(limitHeight, Math.Ceiling(maxY) + 1.0);
        if (!(right > left) || !(bottom > top) || !(ca > 0f)) { return result; }
        result.Left = (int)left;
        result.Top = (int)top;
        result.Right = (int)right;
        result.Bottom = (int)bottom;
        result.Live = true;
        return result;
    }

    //Rasterises the prepared strokes into a premultiplied working-space buffer covering the device
    //  box (left, top) .. (left + width, top + height); left, top, width and height must be EVEN.
    //  heights (optional, width x height values) receives the height pass: additively, coverage x
    //  the tip's height x the stroke's height scale
    internal static void Rasterize(Prepared[] prepared, BrushTips tips, int left, int top, int width, int height, float[] premultiplied,
        float[] heights)
    {
        int tilesX = (width + TileSize - 1) / TileSize, tilesY = (height + TileSize - 1) / TileSize;
        int tileCount = tilesX * tilesY;
        if (tileCount == 0) { return; }
        //Bin the strokes to the tiles they touch, once, in record order
        var counts = new int[tileCount + 1];
        for (int i = 0; i < prepared.Length; i++)
        {
            if (!TileRange(prepared[i], left, top, width, height, tilesX, tilesY, out int tx0, out int ty0, out int tx1, out int ty1)) { continue; }
            for (int ty = ty0; ty <= ty1; ty++)
            {
                for (int tx = tx0; tx <= tx1; tx++) { counts[(ty * tilesX) + tx + 1]++; }
            }
        }
        for (int k = 1; k <= tileCount; k++) { counts[k] += counts[k - 1]; }
        var bins = new int[counts[tileCount]];
        var fill = new int[tileCount];
        for (int i = 0; i < prepared.Length; i++)
        {
            if (!TileRange(prepared[i], left, top, width, height, tilesX, tilesY, out int tx0, out int ty0, out int tx1, out int ty1)) { continue; }
            for (int ty = ty0; ty <= ty1; ty++)
            {
                for (int tx = tx0; tx <= tx1; tx++)
                {
                    int tile = (ty * tilesX) + tx;
                    bins[counts[tile] + fill[tile]++] = i;
                }
            }
        }
        var context = new TileContext(prepared, tips, left, top, width, height, tilesX, premultiplied, heights, bins, counts);
        PlaneKernels.ForRows(tileCount, width * height, context.Run);
    }

    private static bool TileRange(in Prepared p, int left, int top, int width, int height, int tilesX, int tilesY,
        out int tx0, out int ty0, out int tx1, out int ty1)
    {
        tx0 = ty0 = tx1 = ty1 = 0;
        if (!p.Live) { return false; }
        int l = Math.Max(p.Left, left) - left, t = Math.Max(p.Top, top) - top;
        int r = Math.Min(p.Right, left + width) - left, b = Math.Min(p.Bottom, top + height) - top;
        if (r <= l || b <= t) { return false; }
        tx0 = l / TileSize;
        ty0 = t / TileSize;
        tx1 = Math.Min((r - 1) / TileSize, tilesX - 1);
        ty1 = Math.Min((b - 1) / TileSize, tilesY - 1);
        return true;
    }

    //The per-tile work: every stroke of the tile's bin, in record order, over the tile's pixels
    private sealed class TileContext
    {
        private readonly Prepared[] _prepared;
        private readonly BrushTips _tips;
        private readonly int _left, _top, _width, _height, _tilesX;
        private readonly float[] _buffer;
        private readonly float[] _heights;
        private readonly int[] _bins;
        private readonly int[] _starts;

        internal TileContext(Prepared[] prepared, BrushTips tips, int left, int top, int width, int height, int tilesX, float[] buffer,
            float[] heights, int[] bins, int[] starts)
        {
            _prepared = prepared;
            _tips = tips;
            _left = left;
            _top = top;
            _width = width;
            _height = height;
            _tilesX = tilesX;
            _buffer = buffer;
            _heights = heights;
            _bins = bins;
            _starts = starts;
        }

        internal void Run(int tile)
        {
            int tl = _left + ((tile % _tilesX) * TileSize), tt = _top + ((tile / _tilesX) * TileSize);
            int tr = Math.Min(tl + TileSize, _left + _width), tb = Math.Min(tt + TileSize, _top + _height);
            for (int k = _starts[tile]; k < _starts[tile + 1]; k++)
            {
                DrawStroke(in _prepared[_bins[k]], tl, tt, tr, tb);
            }
        }

        private void DrawStroke(in Prepared p, int tl, int tt, int tr, int tb)
        {
            int y0 = Math.Max(tt, p.Top & ~1), yEnd = Math.Min(tb, p.Bottom);
            Span<float> f = stackalloc float[4];
            Span<float> s = stackalloc float[4];
            Span<float> a = stackalloc float[4];
            for (int y = y0; y < yEnd; y += 2)
            {
                bool rowA = RowSpan(p, y, out double loA, out double hiA);
                bool rowB = RowSpan(p, y + 1, out double loB, out double hiB);
                if (!rowA && !rowB) { continue; }
                double lo = rowA ? (rowB ? Math.Min(loA, loB) : loA) : loB;
                double hi = rowA ? (rowB ? Math.Max(hiA, hiB) : hiA) : hiB;
                //Pixel columns whose centre may lie in the box, one more each way
                double xFirst = Math.Ceiling(lo - 0.5) - 1.0, xLast = Math.Floor(hi - 0.5) + 1.0;
                int xs = (int)Math.Max(tl, Math.Max(xFirst, p.Left)) & ~1;
                int xe = (int)Math.Min(tr - 1, Math.Min(xLast, p.Right - 1)) | 1;
                if (xs < tl) { xs = tl; }
                if (xe >= tr) { xe = tr - 1; }
                for (int x = xs; x < xe; x += 2)
                {
                    for (int q = 0; q < 4; q++)
                    {
                        float dx = (x + (q & 1)) + 0.5f - p.Cx, dy = (y + (q >> 1)) + 0.5f - p.Cy;
                        float sv = (dx * p.Sx) + (dy * p.Sy), av = (dx * p.Ax) + (dy * p.Ay);
                        s[q] = sv;
                        a[q] = av;
                        f[q] = MathF.Abs(av - Centre(p.Bow, sv)) - HalfWidth(p.Half, p.Profile, sv);
                    }
                    //The quad's fine derivatives (row pairs along x, column pairs along y)
                    float dx0 = f[1] - f[0], dx1 = f[3] - f[2];
                    float dy0 = f[2] - f[0], dy1 = f[3] - f[1];
                    for (int q = 0; q < 4; q++)
                    {
                        float ddx = (q >> 1) == 0 ? dx0 : dx1;
                        float ddy = (q & 1) == 0 ? dy0 : dy1;
                        Shade(p, x + (q & 1), y + (q >> 1), s[q], a[q], f[q], ddx, ddy);
                    }
                }
            }
        }

        //The pixels of row y whose centre lies in the stroke's oriented box, as device x (false when none)
        private static bool RowSpan(in Prepared p, int y, out double lo, out double hi)
        {
            lo = Double.NegativeInfinity;
            hi = Double.PositiveInfinity;
            double dy = (y + 0.5) - p.Cy;
            return Clip(p.Sx, (dy * p.Sy), p.SLo, p.SHi, ref lo, ref hi) && Clip(p.Ax, (dy * p.Ay), p.ALo, p.AHi, ref lo, ref hi)
                && (lo += p.Cx) <= (hi += p.Cx);
        }

        //Narrows (lo, hi) of dx to where lower <= dx * gradient + offset <= upper
        private static bool Clip(double gradient, double offset, double lower, double upper, ref double lo, ref double hi)
        {
            if (gradient == 0) { return offset >= lower && offset <= upper; }
            double a = (lower - offset) / gradient, b = (upper - offset) / gradient;
            if (a > b) { (a, b) = (b, a); }
            lo = Math.Max(lo, a);
            hi = Math.Min(hi, b);
            return lo <= hi;
        }

        //strokes.wgsl stroke_cover and fs_stroke / fs_stroke_height at one pixel
        private void Shade(in Prepared p, int px, int py, float s, float a, float f, float dfdx, float dfdy)
        {
            float fw = MathF.Max(MathF.Sqrt((dfdx * dfdx) + (dfdy * dfdy)), 1e-4f);
            float cov = Clamp01(0.5f - (f / fw));
            if (p.CutOn && cov > 0f)
            {
                float g = s - p.Cut;
                if (p.HeadSoftness > 0f)
                {
                    cov *= Clamp01(-g / MathF.Max(p.HeadSoftness, 1e-6f));
                }
                else
                {
                    float gw = MathF.Max(MathF.Sqrt((p.Sx * p.Sx) + (p.Sy * p.Sy)), 1e-6f);
                    cov *= Clamp01(0.5f - (g / gw));
                }
            }
            if (!(cov > 0f)) { return; }
            float tipHeight = 1f;
            if (p.TipLayer >= 0)
            {
                float halfSafe = MathF.Max(p.Half, 1e-6f);
                float c = Centre(p.Bow, s);
                float v = (((a - c) / halfSafe) * 0.5f) + 0.5f;
                if (p.Mirrored) { v = 1f - v; }
                float u = p.Reversed ? 0.5f - s : s + 0.5f;
                float slope = p.Bow * 8f * s;
                float dudx = p.Sx, dudy = p.Sy;
                float dvdx = (p.Ax - (slope * p.Sx)) / halfSafe * 0.5f, dvdy = (p.Ay - (slope * p.Sy)) / halfSafe * 0.5f;
                SampleTip(p.TipLayer, u, v, dudx, dudy, dvdx, dvdy, out float tipCover, out tipHeight);
                cov *= tipCover;
                if (!(cov > 0f)) { return; }
            }
            int i = ((py - _top) * _width) + (px - _left);
            int o = i * 4;
            float sa = p.A * cov;
            float inverse = 1f - sa;
            _buffer[o] = (p.R * cov) + (_buffer[o] * inverse);
            _buffer[o + 1] = (p.G * cov) + (_buffer[o + 1] * inverse);
            _buffer[o + 2] = (p.B * cov) + (_buffer[o + 2] * inverse);
            _buffer[o + 3] = sa + (_buffer[o + 3] * inverse);
            if (_heights != null) { _heights[i] += cov * tipHeight * p.HeightScale; }
        }

        //A tip sampled trilinearly: the level from the larger of the two screen-axis footprints
        //  (log2 of it, clamped to the chain), bilinear within a level clamped to the edge
        private void SampleTip(int layer, float u, float v, float dudx, float dudy, float dvdx, float dvdy, out float cover, out float height)
        {
            int levels = _tips.MipLevels;
            float w0 = _tips.Size.Width, h0 = _tips.Size.Height;
            float rx = MathF.Sqrt(((dudx * w0) * (dudx * w0)) + ((dvdx * h0) * (dvdx * h0)));
            float ry = MathF.Sqrt(((dudy * w0) * (dudy * w0)) + ((dvdy * h0) * (dvdy * h0)));
            float rho = MathF.Max(rx, ry);
            float lambda = rho > 1f ? MathF.Log2(rho) : 0f;
            if (!(lambda > 0f)) { lambda = 0f; }
            if (lambda > levels - 1) { lambda = levels - 1; }
            int l0 = (int)MathF.Floor(lambda);
            float frac = lambda - l0;
            Bilinear(layer, l0, u, v, out cover, out height);
            if (frac > 0f && l0 + 1 < levels)
            {
                Bilinear(layer, l0 + 1, u, v, out float c1, out float h1);
                cover = (cover * (1f - frac)) + (c1 * frac);
                height = (height * (1f - frac)) + (h1 * frac);
            }
        }

        private void Bilinear(int layer, int level, float u, float v, out float cover, out float height)
        {
            int w = _tips.LevelWidth(level), h = _tips.LevelHeight(level);
            byte[] bytes = _tips.LevelBytes(level);
            int baseIndex = layer * w * h;
            float tx = (u * w) - 0.5f, ty = (v * h) - 0.5f;
            float fx0 = MathF.Floor(tx), fy0 = MathF.Floor(ty);
            float fx = tx - fx0, fy = ty - fy0;
            int x0 = (int)Math.Clamp(fx0, -1f, w), y0 = (int)Math.Clamp(fy0, -1f, h);
            int xa = Math.Clamp(x0, 0, w - 1), xb = Math.Clamp(x0 + 1, 0, w - 1);
            int ya = Math.Clamp(y0, 0, h - 1), yb = Math.Clamp(y0 + 1, 0, h - 1);
            int i00 = (baseIndex + (ya * w) + xa) * 2, i10 = (baseIndex + (ya * w) + xb) * 2;
            int i01 = (baseIndex + (yb * w) + xa) * 2, i11 = (baseIndex + (yb * w) + xb) * 2;
            float sx = 1f - fx, sy = 1f - fy;
            cover = ((((bytes[i00] / 255f) * sx) + ((bytes[i10] / 255f) * fx)) * sy) + ((((bytes[i01] / 255f) * sx) + ((bytes[i11] / 255f) * fx)) * fy);
            height = ((((bytes[i00 + 1] / 255f) * sx) + ((bytes[i10 + 1] / 255f) * fx)) * sy)
                + ((((bytes[i01 + 1] / 255f) * sx) + ((bytes[i11 + 1] / 255f) * fx)) * fy);
        }
    }

    //The shader's progress at a time in float: exactly 1 from the end on (a comparison, not a
    //  division), 0 before the start (and for NaN)
    internal static float ProgressF32(float start, float end, float t)
    {
        if (t >= end) { return 1f; }
        if (!(t >= start)) { return 0f; }
        return Math.Clamp((t - start) / (end - start), 0f, 1f);
    }

    //The centre line's offset across the axis at s: bow x (4 s^2 - 1)
    internal static float Centre(float bow, float s) => bow * ((4f * s * s) - 1f);

    //The half width at s: half x sqrt(max(0, 1 - |2 s|^profile)) (the default profile 4 as two squarings)
    internal static float HalfWidth(float half, float profile, float s)
    {
        float t = MathF.Abs(2f * s);
        float power;
        if (profile == 4f)
        {
            float t2 = t * t;
            power = t2 * t2;
        }
        else
        {
            power = MathF.Pow(t, profile);
        }
        return half * MathF.Sqrt(MathF.Max(0f, 1f - power));
    }

    //The lowest and highest across-axis edges of the stroke over a..b (conservative: the centre
    //  line's extremes plus the widest half width there)
    internal static void Extent(float bow, float half, float profile, float a, float b, out float lo, out float hi)
    {
        float ca = Centre(bow, a), cb = Centre(bow, b);
        lo = MathF.Min(ca, cb);
        hi = MathF.Max(ca, cb);
        if (a <= 0f && b >= 0f)
        {
            lo = MathF.Min(lo, -bow);
            hi = MathF.Max(hi, -bow);
        }
        float h = HalfWidth(half, profile, MathF.Min(MathF.Max(0f, a), b));
        lo -= h;
        hi += h;
    }

    //A point in set coordinates as (s, across) of an untransformed record (the inverse of
    //  BrushStrokeShape's placement; double inside)
    internal static void ToLocal(BrushStrokeRecord r, float x, float y, out float s, out float across)
    {
        double radians = r.Angle * (Math.PI / 180.0);
        double cos = Math.Cos(radians), sin = Math.Sin(radians);
        double dx = x - r.Center.X, dy = y - r.Center.Y;
        double along = (dx * cos) + (dy * sin);
        s = (float)(along / r.Length);
        across = (float)((-dx * sin) + (dy * cos));
    }

    //A hard-edged coverage of the painted part of the analytic outline at (s, across): 1 inside, 0 outside
    internal static float HardCoverage(BrushStrokeRecord r, float progress, float s, float across)
    {
        if (!(progress > 0f) || s < -0.5f || s > -0.5f + progress) { return 0f; }
        float c = Centre(r.Bend * r.Length, s);
        float h = HalfWidth(r.Width / 2f, r.Profile, s);
        return MathF.Abs(across - c) < h ? 1f : 0f;
    }

    private static Matrix3x2 AnchorAt(Matrix3x2[] anchors, ushort index) => index < anchors.Length ? anchors[index] : Matrix3x2.Identity;

    private static float Mix(float a, float b, float t) => (a * (1f - t)) + (b * t);

    private static float HashUnit(uint h) => ((h / 4294967295f) * 2f) - 1f;

    private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : (Single.IsNaN(v) ? 0f : v));
}
