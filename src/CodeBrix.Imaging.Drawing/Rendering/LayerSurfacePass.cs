using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Water;
using CodeBrix.Imaging.PixelFormats;

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// The first per-pixel step of a layer's post-process, translated from the reference renderer's
/// composite shader (effects.wgsl fs_composite, its water and surface-finish part): per device pixel
/// p, the water under it (a ripple field or a height picture, in the water's coordinates); a
/// REFRACTION reads the content where the water's slope bends the view; the SURFACE FINISH lights the
/// content from the layer's height record and the canvas weave (finish_colour); the refraction's
/// light (water_light: shading, the caustic light, glints); a REFLECTION puts the content mirrored
/// about a waterline under it (with_reflection). Then the frame operations follow (LayerFrame).
/// Planes arithmetic on the region the effect processor reads back, in device pixels of the layer
/// bitmap, row-parallel (each row by one thread: the same bits at any thread count), in the working
/// colour space.
/// </summary>
internal sealed class LayerSurfacePass
{
    //The largest offset, device pixels, a refraction or a reflection's water moves a pixel by
    internal const float MaxWaterOffset = 128f;

    //---- The finish (null parts: none) ----
    private bool _finish;
    private float _lx, _ly, _lz, _relief, _gloss;
    private bool _weave;
    private float _weaveDepth, _weaveSpacing, _weaveIrregularity, _weaveAngle;
    private uint _weaveSeed;
    //Device pixels -> layer units, and device pixels per layer unit
    private Matrix3x2 _toLayer;
    private float _pixelsPerUnit;

    //---- The water ----
    private bool _refraction, _reflection;
    private Matrix3x2 _toWater;
    //Water units -> device pixels, linear part: a b c d (x' = a x + c y)
    private float _ja, _jb, _jc, _jd;
    private float _strength, _shading, _wlx, _wly, _wlz;
    private bool _glints, _caustics;
    private float _glintR, _glintG, _glintB, _glintAmount, _glintSharpness;
    private float _causticStrength, _causticFrequency, _causticZ, _causticFocus, _causticR, _causticG, _causticB;
    private uint _causticSeed;
    private float _refractionReach;
    private float _px, _py, _nx, _ny, _gap, _opacity, _fade, _streak, _waterStrength, _tintR, _tintG, _tintB, _tintAmount, _reflectionReach;
    private bool _reflectionHasWater, _same;
    private WaterTap _tapA, _tapB;

    private ulong _stateHash = 0x2545F4914F6CDD1DUL;

    private LayerSurfacePass(WorkingColorSpace space)
    {
        Space = space;
    }

    internal WorkingColorSpace Space { get; }

    //The layer's height record (a float per device pixel of the layer bitmap), filled while the
    //  layer is drawn; null: no paint (the weave alone)
    internal HeightSink Heights { get; set; }

    //True when the pass lights a finish (its stroke sets need a height pass)
    internal bool HasFinish => _finish;

    internal bool HasWater => _refraction || _reflection;

    //The finish's impasto (the height pass's scale)
    internal float Impasto { get; private set; }

    //Live ripple drops the caps left out this frame
    internal int SkippedDrops => (_tapA?.Skipped ?? 0) + (_tapB?.Skipped ?? 0);

    //Ripple drops evaluated per pixel this frame (each field's live drops)
    internal int EvaluatedDrops => (_tapA?.Ripples?.Drops ?? 0) + (_tapB?.Ripples?.Drops ?? 0);

    //The refraction's largest offset in whole device pixels (how far the region grows)
    internal int RefractionReach => _refraction ? (int)MathF.Ceiling(_refractionReach) : 0;

    //Everything the pass's pixels depend on besides the content (the layer cache's stamp)
    internal ulong GetStateHash() => _stateHash;

    //A layer's pass: `finish` (null: none, or not drawn under the look), its water; `layerDevice` maps
    //  the layer's own units to device pixels of the layer bitmap, `drawing` the layer's drawing space
    //  (calibrated units under the camera at its parallax); `seconds` the session time. Null when
    //  there is nothing to do (or the maps cannot be inverted)
    internal static LayerSurfacePass Create(SurfaceFinish finish, WaterRefraction refraction, WaterReflection reflection,
        Matrix3x2 layerDevice, Matrix3x2 drawing, double seconds, WorkingColorSpace space = WorkingColorSpaces.Default)
    {
        if (finish == null && refraction == null && reflection == null) { return null; }
        var pass = new LayerSurfacePass(space);
        bool any = false;
        if (finish != null) { any |= pass.SetFinish(finish, layerDevice); }
        if (refraction != null || reflection != null) { any |= pass.SetWater(refraction, reflection, drawing, layerDevice, seconds); }
        return any ? pass : null;
    }

    private bool SetFinish(SurfaceFinish finish, Matrix3x2 layerDevice)
    {
        double det = ((double)layerDevice.M11 * layerDevice.M22) - ((double)layerDevice.M12 * layerDevice.M21);
        if (!(Math.Abs(det) > 1e-12) || !Double.IsFinite(det) || !Matrix3x2.Invert(layerDevice, out Matrix3x2 inverse)) { return false; }
        _finish = true;
        finish.LightVector(out _lx, out _ly, out _lz);
        _relief = finish.Relief;
        _gloss = finish.Gloss;
        Impasto = finish.Impasto;
        _toLayer = inverse;
        _pixelsPerUnit = (float)Math.Sqrt(Math.Abs(det));
        CanvasWeave w = finish.Weave;
        _weave = w != null;
        if (w != null)
        {
            _weaveDepth = w.Depth;
            _weaveSpacing = w.Spacing;
            _weaveIrregularity = w.Irregularity;
            _weaveAngle = (float)(w.Angle * (Math.PI / 180.0));
            _weaveSeed = w.Seed;
        }
        Mix(1UL, Bits(_lx), Bits(_ly), Bits(_lz), Bits(_relief), Bits(_gloss), Bits(Impasto), _weave ? 1UL : 0UL, Bits(_weaveDepth),
            Bits(_weaveSpacing), Bits(_weaveIrregularity), Bits(_weaveAngle), _weaveSeed);
        MixMatrix(_toLayer);
        return true;
    }

    private bool SetWater(WaterRefraction refraction, WaterReflection reflection, Matrix3x2 drawing, Matrix3x2 layerDevice, double seconds)
    {
        Matrix3x2 Follows(bool follows) => follows ? layerDevice : drawing;
        Matrix3x2 lineMap = reflection == null ? drawing : Follows(reflection.FollowsLayer);
        Matrix3x2 water = refraction != null ? Follows(refraction.FollowsLayer) : Follows(reflection.FollowsLayer);
        double det = ((double)water.M11 * water.M22) - ((double)water.M12 * water.M21);
        if (!(Math.Abs(det) > 1e-12) || !Double.IsFinite(det) || !Matrix3x2.Invert(water, out Matrix3x2 toWater)) { return false; }
        float scale = MathF.Max(MathF.Sqrt((water.M11 * water.M11) + (water.M12 * water.M12)), MathF.Sqrt((water.M21 * water.M21) + (water.M22 * water.M22)));
        _toWater = toWater;
        _ja = water.M11;
        _jb = water.M12;
        _jc = water.M21;
        _jd = water.M22;
        MixMatrix(_toWater);
        MixMatrix(water);
        _tapA = refraction?.Source.CreateTap(seconds);
        _same = refraction != null && reflection?.Water != null && refraction.Source.SameWaterAs(reflection.Water);
        _tapB = _same || reflection?.Water == null ? null : reflection.Water.CreateTap(seconds);
        //Moving water changes with the time; a still mirror does not
        if (_tapA != null || _tapB != null) { Mix((ulong)BitConverter.DoubleToInt64Bits(seconds)); }
        Mix(refraction == null ? 0UL : (ulong)refraction.Source.Id, reflection?.Water == null ? 0UL : (ulong)reflection.Water.Id);
        if (refraction != null)
        {
            _refraction = true;
            _strength = refraction.Strength;
            _shading = refraction.Shading;
            WaterRefraction.LightVector(refraction.LightAngle, refraction.LightElevation, out _wlx, out _wly, out _wlz);
            _refractionReach = MathF.Min(MathF.Abs(_strength) * _tapA.SlopeBound() * scale, MaxWaterOffset);
            Mix(2UL, Bits(_strength), Bits(_shading), Bits(_wlx), Bits(_wly), Bits(_wlz), Bits(_refractionReach));
            WaterGlints g = refraction.Glints;
            if (g != null)
            {
                _glints = true;
                ToWorkingColor(g.Color, out _glintR, out _glintG, out _glintB);
                _glintAmount = g.Amount;
                _glintSharpness = g.Sharpness;
                Mix(3UL, Bits(_glintR), Bits(_glintG), Bits(_glintB), Bits(_glintAmount), Bits(_glintSharpness));
            }
            CausticLight k = refraction.Caustics;
            if (k != null)
            {
                _caustics = true;
                _causticStrength = k.Strength;
                _causticFrequency = k.Frequency;
                _causticZ = (float)(seconds * k.Speed);
                _causticFocus = k.Focus;
                _causticSeed = unchecked((uint)k.Seed);
                ToWorkingColor(k.Color, out _causticR, out _causticG, out _causticB);
                Mix(4UL, Bits(_causticStrength), Bits(_causticFrequency), Bits(_causticZ), Bits(_causticFocus), _causticSeed, Bits(_causticR),
                    Bits(_causticG), Bits(_causticB));
            }
        }
        if (reflection != null)
        {
            //The waterline on the device: two of its points, and one unit into the water
            Vector2 a = Vector2.Transform(new Vector2(0f, reflection.Line), lineMap);
            Vector2 b = Vector2.Transform(new Vector2(1f, reflection.Line), lineMap);
            Vector2 below = Vector2.Transform(new Vector2(0f, reflection.Line + 1f), lineMap);
            double tx = (double)b.X - a.X, ty = (double)b.Y - a.Y;
            double tl = Math.Sqrt((tx * tx) + (ty * ty));
            if (tl > 0.0)
            {
                tx /= tl;
                ty /= tl;
                double vx = (double)below.X - a.X, vy = (double)below.Y - a.Y;
                double along = (vx * tx) + (vy * ty);
                double nx = vx - (tx * along), ny = vy - (ty * along);
                double perUnit = Math.Sqrt((nx * nx) + (ny * ny));
                if (perUnit > 1e-9)
                {
                    _reflection = true;
                    _px = a.X;
                    _py = a.Y;
                    _nx = (float)(nx / perUnit);
                    _ny = (float)(ny / perUnit);
                    _gap = (float)(reflection.Gap * perUnit);
                    _opacity = reflection.Opacity;
                    _fade = (float)(reflection.FadeDistance * perUnit);
                    _streak = (float)(reflection.Streak * perUnit);
                    _waterStrength = reflection.WaterStrength;
                    ToWorkingColor(reflection.Tint, out _tintR, out _tintG, out _tintB);
                    _tintAmount = reflection.Tint.ToRgba32().A / 255f;
                    _reflectionHasWater = reflection.Water != null;
                    WaterTap tap = _same ? _tapA : _tapB;
                    _reflectionReach = tap == null ? 0f : MathF.Min(MathF.Abs(_waterStrength) * tap.SlopeBound() * scale, MaxWaterOffset);
                    Mix(5UL, Bits(_px), Bits(_py), Bits(_nx), Bits(_ny), Bits(_gap), Bits(_opacity), Bits(_fade), Bits(_streak), Bits(_waterStrength),
                        Bits(_tintR), Bits(_tintG), Bits(_tintB), Bits(_tintAmount), _reflectionHasWater ? 1UL : 0UL, Bits(_reflectionReach));
                }
            }
        }
        return _refraction || _reflection;
    }

    //---- The region ----

    //The device box (x0, y0, x1, y1; floats) the reflection of a content box covers: the part of the
    //  content box ABOVE the waterline, mirrored, grown by the streak and the water's reach (false
    //  when the content lies wholly below the line, or there is no reflection)
    internal bool TryGetReflectionRegion(float x0, float y0, float x1, float y1, out float rx0, out float ry0, out float rx1, out float ry1)
    {
        rx0 = ry0 = rx1 = ry1 = 0f;
        if (!_reflection || !(x1 > x0 && y1 > y0)) { return false; }
        var corners = new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };
        double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity, maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity;
        int kept = 0;
        void Keep(double x, double y)
        {
            Mirror(x, y, out double mx, out double my);
            minX = Math.Min(minX, mx);
            minY = Math.Min(minY, my);
            maxX = Math.Max(maxX, mx);
            maxY = Math.Max(maxY, my);
            kept++;
        }
        //The content box clipped to the half-plane above the line (one Sutherland-Hodgman step)
        for (int i = 0; i < 4; i++)
        {
            (float ax, float ay) = corners[i];
            (float bx, float by) = corners[(i + 1) % 4];
            double da = Depth(ax, ay), db = Depth(bx, by);
            if (da <= 0.0) { Keep(ax, ay); }
            if ((da < 0.0) != (db < 0.0) && da != db)
            {
                double t = da / (da - db);
                Keep(ax + ((bx - ax) * t), ay + ((by - ay) * t));
            }
        }
        if (kept < 3) { return false; }
        double grow = (_streak * 0.5) + _reflectionReach + 1.0;
        rx0 = (float)(minX - grow);
        ry0 = (float)(minY - grow);
        rx1 = (float)(maxX + grow);
        ry1 = (float)(maxY + grow);
        return true;
    }

    //How far below the waterline a device point is (negative above it), device pixels
    internal double Depth(double x, double y) => ((x - _px) * _nx) + ((y - _py) * _ny);

    //A device point mirrored about the mirror line (the waterline moved `gap` into the water)
    internal void Mirror(double x, double y, out double mx, out double my)
    {
        double ox = _px + ((double)_nx * _gap), oy = _py + ((double)_ny * _gap);
        double d = ((x - ox) * _nx) + ((y - oy) * _ny);
        mx = x - (2.0 * d * _nx);
        my = y - (2.0 * d * _ny);
    }

    //---- The pixels ----

    //The pass over the content (straight, encoded; region placed at rx, ry in the bitmap); every value
    //  is computed by one thread (rows in parallel)
    internal void Apply(DrawingPlaneImage content, int rx, int ry)
    {
        int w = content.Width, h = content.Height;
        float[] r = content.R.Data, g = content.G.Data, b = content.B.Data, a = content.A.Data;
        //The content as it was, premultiplied in the working space (what the water reads)
        float[] sr = null, sg = null, sb = null, sa = null;
        if (HasWater)
        {
            sr = new float[r.Length];
            sg = new float[r.Length];
            sb = new float[r.Length];
            sa = new float[r.Length];
            for (int i = 0; i < r.Length; i++)
            {
                float alpha = PlaneKernels.Clamp01(a[i]);
                sr[i] = WorkingColorSpaces.ToWorking(r[i], Space) * alpha;
                sg[i] = WorkingColorSpaces.ToWorking(g[i], Space) * alpha;
                sb[i] = WorkingColorSpaces.ToWorking(b[i], Space) * alpha;
                sa[i] = alpha;
            }
        }
        var or = new float[r.Length];
        var og = new float[r.Length];
        var ob = new float[r.Length];
        var oa = new float[r.Length];
        var source = new Source(sr, sg, sb, sa, w, h, rx, ry);
        PlaneKernels.ForRows(h, w * h, y =>
        {
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                int i = row + x;
                Pixel(content, source, i, rx + x + 0.5f, ry + y + 0.5f, rx + x, ry + y, out or[i], out og[i], out ob[i], out oa[i]);
            }
        });
        Array.Copy(or, r, r.Length);
        Array.Copy(og, g, g.Length);
        Array.Copy(ob, b, b.Length);
        Array.Copy(oa, a, a.Length);
    }

    //One pixel of fs_composite's water and finish part; (px, py) its centre, (ix, iy) its bitmap
    //  pixel; out: straight encoded colour and alpha
    private void Pixel(DrawingPlaneImage content, Source source, int i, float px, float py, int ix, int iy,
        out float outR, out float outG, out float outB, out float outA)
    {
        //The water under the pixel (slot A: the refraction's; slot B: the reflection's own)
        RippleSample wa = default, wb;
        float qx = 0f, qy = 0f;
        if (HasWater)
        {
            qx = (_toWater.M11 * px) + (_toWater.M21 * py) + _toWater.M31;
            qy = (_toWater.M12 * px) + (_toWater.M22 * py) + _toWater.M32;
            if (_tapA != null) { wa = _tapA.Evaluate(qx, qy); }
        }
        wb = wa;
        if (_tapB != null) { wb = _tapB.Evaluate(qx, qy); }
        //A refraction reads the content where the water bends the view
        float cr, cg, cb, ca;
        float atX = px, atY = py;
        if (_refraction)
        {
            WaterOffset(wa.SlopeX, wa.SlopeY, _strength, _refractionReach, out float ox, out float oy);
            atX = Math.Clamp(px + ox, source.Left + 0.5f, source.Right - 0.5f);
            atY = Math.Clamp(py + oy, source.Top + 0.5f, source.Bottom - 0.5f);
        }
        bool direct = atX == px && atY == py;
        if (direct)
        {
            ca = PlaneKernels.Clamp01(content.A.Data[i]);
            cr = WorkingColorSpaces.ToWorking(content.R.Data[i], Space);
            cg = WorkingColorSpaces.ToWorking(content.G.Data[i], Space);
            cb = WorkingColorSpaces.ToWorking(content.B.Data[i], Space);
        }
        else
        {
            source.Sample(atX, atY, out float pr, out float pg, out float pb, out ca);
            if (ca > 0f)
            {
                cr = pr / ca;
                cg = pg / ca;
                cb = pb / ca;
            }
            else
            {
                cr = cg = cb = 0f;
            }
        }
        if (_finish && ca > 0f) { FinishColour(ref cr, ref cg, ref cb, px, py, ix, iy); }
        if (_refraction) { WaterLight(ref cr, ref cg, ref cb, ca, wa, qx, qy); }
        if (_reflection) { WithReflection(ref cr, ref cg, ref cb, ref ca, px, py, wb, source); }
        if (ca > 0f)
        {
            outR = WorkingColorSpaces.FromWorking(cr, Space);
            outG = WorkingColorSpaces.FromWorking(cg, Space);
            outB = WorkingColorSpaces.FromWorking(cb, Space);
            outA = ca;
        }
        else if (direct)
        {
            //Nothing drawn here and nothing put under it: the pixel as it was
            outR = content.R.Data[i];
            outG = content.G.Data[i];
            outB = content.B.Data[i];
            outA = content.A.Data[i];
        }
        else
        {
            outR = outG = outB = outA = 0f;
        }
    }

    //effects.wgsl water_offset: the device offset of a water slope moved by `strength`, at most `reach` long
    private void WaterOffset(float slopeX, float slopeY, float strength, float reach, out float ox, out float oy)
    {
        float dx = strength * slopeX, dy = strength * slopeY;
        float vx = (_ja * dx) + (_jc * dy), vy = (_jb * dx) + (_jd * dy);
        float len = MathF.Sqrt((vx * vx) + (vy * vy));
        if (len > reach)
        {
            ox = vx * (reach / len);
            oy = vy * (reach / len);
            return;
        }
        ox = vx;
        oy = vy;
    }

    //effects.wgsl water_light on a straight colour (premultiplied there; the same arithmetic divided
    //  by alpha): shading by the slope, the caustic light, glints; clamped only when something lit it
    private void WaterLight(ref float r, ref float g, ref float b, float alpha, RippleSample w, float qx, float qy)
    {
        if (alpha <= 0f) { return; }
        Normalize(-w.SlopeX, -w.SlopeY, 1f, out float nx, out float ny, out float nz);
        bool lit = false;
        if (_shading != 0f)
        {
            float shade = MathF.Max(1f + (_shading * ((nx * _wlx) + (ny * _wly) + (nz * _wlz) - _wlz)), 0f);
            r *= shade;
            g *= shade;
            b *= shade;
            lit = true;
        }
        if (_caustics)
        {
            float v = ShaderNoise.Caustics(_causticSeed, qx * _causticFrequency, qy * _causticFrequency, _causticZ);
            float gather = MathF.Max(1f - (_causticFocus * _strength * w.Focus), 0f);
            float k = _causticStrength * 0.5f * (v + 1f) * gather;
            r += r * _causticR * k;
            g += g * _causticG * k;
            b += b * _causticB * k;
            lit = true;
        }
        if (_glints)
        {
            float d = (_wlx * nx) + (_wly * ny) + (_wlz * nz);
            float reflectedZ = -_wlz + (2f * d * nz);
            float glint = _glintAmount * MathF.Pow(MathF.Max(reflectedZ, 1e-6f), _glintSharpness);
            r += _glintR * glint;
            g += _glintG * glint;
            b += _glintB * glint;
            lit = true;
        }
        if (lit)
        {
            r = Math.Clamp(r, 0f, 1f);
            g = Math.Clamp(g, 0f, 1f);
            b = Math.Clamp(b, 0f, 1f);
        }
    }

    //effects.wgsl with_reflection: below the waterline, the content mirrored about the mirror line,
    //  moved by the water, smeared along the mirrored vertical (6 taps), faded and tinted, UNDER the colour
    private void WithReflection(ref float r, ref float g, ref float b, ref float alpha, float px, float py, RippleSample w, Source source)
    {
        float depth = ((px - _px) * _nx) + ((py - _py) * _ny);
        if (depth <= 0f || alpha >= 1f) { return; }
        float t = Math.Clamp(depth / _fade, 0f, 1f);
        float weight = _opacity * (1f - (t * t * (3f - (2f * t))));
        if (weight <= 0f) { return; }
        float mx = _px + (_nx * _gap), my = _py + (_ny * _gap);
        float d = ((px - mx) * _nx) + ((py - my) * _ny);
        float mpx = px - (2f * d * _nx), mpy = py - (2f * d * _ny);
        if (_reflectionHasWater)
        {
            WaterOffset(w.SlopeX, w.SlopeY, _waterStrength, _reflectionReach, out float ox, out float oy);
            mpx += ox;
            mpy += oy;
        }
        float sr = 0f, sg = 0f, sb = 0f, sa = 0f;
        for (int k = 0; k < 6; k++)
        {
            float s = _streak * ((k / 5f) - 0.5f);
            float ax = Math.Clamp(mpx + (_nx * s), source.Left + 0.5f, source.Right - 0.5f);
            float ay = Math.Clamp(mpy + (_ny * s), source.Top + 0.5f, source.Bottom - 0.5f);
            source.Sample(ax, ay, out float tr, out float tg, out float tb, out float ta);
            sr += tr;
            sg += tg;
            sb += tb;
            sa += ta;
        }
        float rr = sr / 6f * weight, rg = sg / 6f * weight, rb = sb / 6f * weight, ra = sa / 6f * weight;
        rr *= (1f - _tintAmount) + (_tintR * _tintAmount);
        rg *= (1f - _tintAmount) + (_tintG * _tintAmount);
        rb *= (1f - _tintAmount) + (_tintB * _tintAmount);
        float keep = 1f - alpha;
        float pr = (r * alpha) + (rr * keep), pg = (g * alpha) + (rg * keep), pb = (b * alpha) + (rb * keep);
        float pa = alpha + (ra * keep);
        if (pa > 0f)
        {
            r = pr / pa;
            g = pg / pa;
            b = pb / pa;
        }
        alpha = pa;
    }

    //effects.wgsl finish_colour on a straight colour: the height record at the pixel and one pixel
    //  either side, the surface's gradient, the shade and the highlight
    private void FinishColour(ref float r, ref float g, ref float b, float px, float py, int ix, int iy)
    {
        float h0 = 0f, hl = 0f, hr = 0f, hu = 0f, hd = 0f;
        HeightSink sink = Heights;
        if (sink != null)
        {
            int mw = sink.Width - 1, mh = sink.Height - 1;
            int tx = Math.Clamp(ix, 0, mw), ty = Math.Clamp(iy, 0, mh);
            float[] hs = sink.Heights;
            int stride = sink.Width;
            h0 = hs[(ty * stride) + tx];
            hl = hs[(ty * stride) + Math.Clamp(tx - 1, 0, mw)];
            hr = hs[(ty * stride) + Math.Clamp(tx + 1, 0, mw)];
            hu = hs[(Math.Clamp(ty - 1, 0, mh) * stride) + tx];
            hd = hs[(Math.Clamp(ty + 1, 0, mh) * stride) + tx];
        }
        float gx = (SurfaceHeight(px + 1f, py, hr) - SurfaceHeight(px - 1f, py, hl)) * 0.5f;
        float gy = (SurfaceHeight(px, py + 1f, hd) - SurfaceHeight(px, py - 1f, hu)) * 0.5f;
        FinishShade(_lx, _ly, _lz, _relief, _gloss, gx * _pixelsPerUnit, gy * _pixelsPerUnit, h0, out float shade, out float highlight);
        r = Math.Clamp((r * shade) + highlight, 0f, 1f);
        g = Math.Clamp((g * shade) + highlight, 0f, 1f);
        b = Math.Clamp((b * shade) + highlight, 0f, 1f);
    }

    //effects.wgsl surface_height: the paint plus the weave where the paint does not hide it (the weave
    //  faded out where its threads are under about two device pixels)
    private float SurfaceHeight(float dx, float dy, float paint)
    {
        float weave = 0f;
        if (_weave)
        {
            float qx = (_toLayer.M11 * dx) + (_toLayer.M21 * dy) + _toLayer.M31;
            float qy = (_toLayer.M12 * dx) + (_toLayer.M22 * dy) + _toLayer.M32;
            float fade = SmoothStep(2f, 4f, _weaveSpacing * _pixelsPerUnit);
            weave = WeaveHeight(_weaveDepth, _weaveSpacing, _weaveIrregularity, _weaveAngle, _weaveSeed, qx, qy) * fade;
        }
        return paint + (weave * WeaveShowing(paint));
    }

    //---- The finish's functions (the reference crate's CPU mirrors of effects.wgsl) ----

    //effects.wgsl weave_noise: value noise in -1..1 over the integer lattice (the renderer's 32-bit
    //  hash at the corners, smoothstep between them)
    internal static float WeaveNoise(uint seed, float x, float y)
    {
        float ix = MathF.Floor(x), iy = MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        int cx = (int)ix, cy = (int)iy;
        float c00 = Unit(ShaderNoise.Hash(seed, cx, cy, 0)), c10 = Unit(ShaderNoise.Hash(seed, cx + 1, cy, 0));
        float c01 = Unit(ShaderNoise.Hash(seed, cx, cy + 1, 0)), c11 = Unit(ShaderNoise.Hash(seed, cx + 1, cy + 1, 0));
        float sx = fx * fx * (3f - (2f * fx)), sy = fy * fy * (3f - (2f * fy));
        float top = c00 + ((c10 - c00) * sx);
        float bottom = c01 + ((c11 - c01) * sx);
        return top + ((bottom - top) * sy);
    }

    //effects.wgsl weave_height: the weave's height (0..depth, its thickness varied) at a point in
    //  LAYER units: turned by -angle into thread units, wobbled by the irregularity, then a plain weave
    //  (warp = |a|/2 + ab/2, weft = |b|/2 - ab/2, a = sin(pi x), b = sin(pi y)), the higher of the two
    internal static float WeaveHeight(float depth, float spacing, float irregularity, float angleRadians, uint seed, float u, float v)
    {
        float c = MathF.Cos(angleRadians), s = MathF.Sin(angleRadians);
        float x0 = ((c * u) + (s * v)) / spacing;
        float y0 = ((-s * u) + (c * v)) / spacing;
        float x = x0 + (irregularity * 0.3f * WeaveNoise(seed, x0 * 0.25f, y0 * 0.25f));
        float y = y0 + (irregularity * 0.3f * WeaveNoise(unchecked(seed + 1u), x0 * 0.25f, y0 * 0.25f));
        float a = MathF.Sin(3.1415927f * x);
        float b = MathF.Sin(3.1415927f * y);
        float warp = (0.5f * MathF.Abs(a)) + (0.5f * a * b);
        float weft = (0.5f * MathF.Abs(b)) - (0.5f * a * b);
        float thickness = 1f + (irregularity * 0.25f * WeaveNoise(unchecked(seed + 2u), x * 0.5f, y * 0.5f));
        return depth * MathF.Max(warp, weft) * thickness;
    }

    //effects.wgsl finish_shade: the factor a colour is multiplied by and the highlight added to it for
    //  a surface rising by the gradient (height units per layer unit along screen x and y) with this
    //  much paint: 1 + relief (dot(n, l) - l.z) and the Blinn highlight above a flat surface's, on paint only
    internal static void FinishShade(float lx, float ly, float lz, float relief, float gloss, float gx, float gy, float paint,
        out float shade, out float highlight)
    {
        Normalize(-gx, -gy, 1f, out float nx, out float ny, out float nz);
        float dot = (nx * lx) + (ny * ly) + (nz * lz);
        shade = MathF.Max(1f + (relief * (dot - lz)), 0f);
        Normalize(lx, ly, lz + 1f, out float hx, out float hy, out float hz);
        float nh = MathF.Max((nx * hx) + (ny * hy) + (nz * hz), 0f);
        float onPaint = SmoothStep(0f, 0.3f, paint);
        highlight = MathF.Max(gloss * (MathF.Pow(nh, 32f) - MathF.Pow(hz, 32f)), 0f) * onPaint;
    }

    //WGSL's smoothstep
    internal static float SmoothStep(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - (2f * t));
    }

    //How much of the weave shows through this much paint (thick paint hides it)
    internal static float WeaveShowing(float paint) => 1f - SmoothStep(0f, 0.6f, paint);

    private static void Normalize(float x, float y, float z, out float nx, out float ny, out float nz)
    {
        float l = MathF.Sqrt((x * x) + (y * y) + (z * z));
        nx = x / l;
        ny = y / l;
        nz = z / l;
    }

    private static float Unit(uint h) => ((h / 4294967295f) * 2f) - 1f;

    //---- Helpers ----

    private void ToWorkingColor(Color color, out float r, out float g, out float b)
    {
        Rgba32 c = color.ToRgba32();
        r = WorkingColorSpaces.ToWorking(c.R / 255f, Space);
        g = WorkingColorSpaces.ToWorking(c.G / 255f, Space);
        b = WorkingColorSpaces.ToWorking(c.B / 255f, Space);
    }

    private static ulong Bits(float value) => (uint)BitConverter.SingleToInt32Bits(value);

    private void Mix(params ulong[] values)
    {
        foreach (ulong v in values) { _stateHash = DrawingElement.MixStamp(_stateHash, v); }
    }

    private void MixMatrix(Matrix3x2 m) => Mix(Bits(m.M11), Bits(m.M12), Bits(m.M21), Bits(m.M22), Bits(m.M31), Bits(m.M32));

    //The content as it was (premultiplied, working space) over the region, sampled bilinearly at a
    //  device position (the texture's texel centres, clamped to its edge)
    private readonly struct Source
    {
        private readonly float[] _r, _g, _b, _a;
        private readonly int _w, _h;

        internal Source(float[] r, float[] g, float[] b, float[] a, int w, int h, int left, int top)
        {
            _r = r;
            _g = g;
            _b = b;
            _a = a;
            _w = w;
            _h = h;
            Left = left;
            Top = top;
        }

        internal float Left { get; }

        internal float Top { get; }

        internal float Right => Left + _w;

        internal float Bottom => Top + _h;

        internal void Sample(float dx, float dy, out float r, out float g, out float b, out float a)
        {
            float x = dx - Left - 0.5f, y = dy - Top - 0.5f;
            float fx0 = MathF.Floor(x), fy0 = MathF.Floor(y);
            float fx = x - fx0, fy = y - fy0;
            int x0 = Math.Clamp((int)Math.Clamp(fx0, -1f, _w), 0, _w - 1), x1 = Math.Clamp((int)Math.Clamp(fx0, -1f, _w) + 1, 0, _w - 1);
            int y0 = Math.Clamp((int)Math.Clamp(fy0, -1f, _h), 0, _h - 1), y1 = Math.Clamp((int)Math.Clamp(fy0, -1f, _h) + 1, 0, _h - 1);
            int i00 = (y0 * _w) + x0, i10 = (y0 * _w) + x1, i01 = (y1 * _w) + x0, i11 = (y1 * _w) + x1;
            float sx = 1f - fx, sy = 1f - fy;
            r = (((_r[i00] * sx) + (_r[i10] * fx)) * sy) + (((_r[i01] * sx) + (_r[i11] * fx)) * fy);
            g = (((_g[i00] * sx) + (_g[i10] * fx)) * sy) + (((_g[i01] * sx) + (_g[i11] * fx)) * fy);
            b = (((_b[i00] * sx) + (_b[i10] * fx)) * sy) + (((_b[i01] * sx) + (_b[i11] * fx)) * fy);
            a = (((_a[i00] * sx) + (_a[i10] * fx)) * sy) + (((_a[i01] * sx) + (_a[i11] * fx)) * fy);
        }
    }
}
