using System;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.PixelFormats;

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// The per-layer steps of the layer post-process that come from the reference renderer's
/// composite shader: a layer's SURFACE FINISH and WATER (<see cref="LayerSurfacePass"/>), its FRAME OPERATIONS (frame_colour: tone curve, gamma, vignette on the
/// straight encoded colour; a bloom added) and its weight in a LAYER TRANSITION (transition_colour:
/// dissolve, the wipes, a fade through a colour). <see cref="EffectProcessor"/> calls
/// <see cref="ApplyToContent"/> after the layer's blur and before its glow and shadow are composited
/// under the content, and <see cref="ApplyTransition"/> on the composited result. Everything is
/// planes arithmetic on the region the processor reads back, in device pixels of the layer bitmap,
/// in the working colour space of <see cref="WorkingColorSpaces.Default"/>.
/// </summary>
internal sealed class LayerFrame
{
    //operations: non-empty, or null; transition: the INCOMING layer's pass (a dissolve, a wipe of any
    //  shape or a fade through a colour), or null. frame: the drawing's rectangle in the bitmap's
    //  device pixels; scale: device pixels per calibrated unit
    //  surface: the layer's surface finish and water (null: none)
    internal LayerFrame(DrawingFrameOperations operations, DrawingTransition transition, float fraction,
        float frameLeft, float frameTop, float frameWidth, float frameHeight, float scale,
        WorkingColorSpace space = WorkingColorSpaces.Default, LayerSurfacePass surface = null)
    {
        Surface = surface;
        Operations = operations;
        Transition = transition;
        Fraction = fraction;
        FrameLeft = frameLeft;
        FrameTop = frameTop;
        FrameWidth = frameWidth;
        FrameHeight = frameHeight;
        Scale = scale;
        Space = space;
    }

    internal DrawingFrameOperations Operations { get; }

    //The layer's surface finish and water, lit and bent before the frame operations; or null
    internal LayerSurfacePass Surface { get; }

    internal DrawingTransition Transition { get; }

    internal float Fraction { get; }

    internal float FrameLeft { get; }

    internal float FrameTop { get; }

    internal float FrameWidth { get; }

    internal float FrameHeight { get; }

    internal float Scale { get; }

    internal WorkingColorSpace Space { get; }

    //True when the transition paints the whole frame (a fade through a colour shows the colour
    //  where the layer has nothing)
    internal bool FillsFrame => Transition != null && Transition.Kind == DrawingTransitionKind.FadeThroughColor;

    //The bloom's sigma in device pixels; 0 without a bloom, or on a layer with a glow (where the
    //  reference renderer draws no bloom)
    internal float BloomSigma(bool hasGlow)
        => Operations != null && Operations.Bloom.HasValue && !hasGlow ? Operations.Bloom.Value.Sigma * Scale : 0f;

    //Everything the step depends on, as one value (the layer cache's stamp)
    internal ulong GetStateHash()
    {
        ulong hash = 0xBE5466CF34E90C6CUL;
        if (Operations != null) { hash = DrawingElement.MixStamp(hash, Operations.GetStateHash()); }
        if (Surface != null) { hash = DrawingElement.MixStamp(hash, Surface.GetStateHash()); }
        if (Transition != null)
        {
            hash = DrawingElement.MixStamp(hash, (ulong)Transition.Kind + 1UL);
            hash = DrawingElement.MixStamp(hash, (ulong)Transition.Direction);
            hash = DrawingElement.MixStamp(hash, Bits(Transition.Softness));
            hash = DrawingElement.MixStamp(hash, Bits(Transition.AngleDegrees));
            hash = DrawingElement.MixStamp(hash, Bits(Transition.Center.X));
            hash = DrawingElement.MixStamp(hash, Bits(Transition.Center.Y));
            hash = DrawingElement.MixStamp(hash, (ulong)Transition.Profile);
            hash = DrawingElement.MixStamp(hash, Transition.Color.ToRgba32().PackedValue);
            hash = DrawingElement.MixStamp(hash, Bits(Fraction));
        }
        return hash;
    }

    private static ulong Bits(float value) => (ulong)(uint)BitConverter.SingleToInt32Bits(value);

    //The frame operations on the content (straight; region placed at rx, ry in the bitmap): the
    //  bloom's light taken from the content as it is, then the surface finish and the water (the
    //  reference's fs_composite reads them before frame_colour), then the tone curve, the gamma and
    //  the vignette on the straight colour, then the light added (premultiplied, working space)
    internal void ApplyToContent(DrawingPlaneImage content, int rx, int ry, bool hasGlow)
    {
        if (Operations == null)
        {
            Surface?.Apply(content, rx, ry);
            return;
        }
        int w = content.Width, h = content.Height;
        float sigma = BloomSigma(hasGlow);
        DrawingPlaneImage light = null;
        if (sigma > 0f)
        {
            //The light: the content premultiplied in the working space, blurred, times the gain
            float gain = Operations.Bloom.Value.Gain;
            light = new DrawingPlaneImage(w, h);
            float[] r = content.R.Data, g = content.G.Data, b = content.B.Data, a = content.A.Data;
            float[] lr = light.R.Data, lg = light.G.Data, lb = light.B.Data, la = light.A.Data;
            for (int i = 0; i < r.Length; i++)
            {
                float alpha = PlaneKernels.Clamp01(a[i]);
                lr[i] = WorkingColorSpaces.ToWorking(r[i], Space) * alpha;
                lg[i] = WorkingColorSpaces.ToWorking(g[i], Space) * alpha;
                lb[i] = WorkingColorSpaces.ToWorking(b[i], Space) * alpha;
                la[i] = alpha;
            }
            light.R.GaussianBlur(sigma);
            light.G.GaussianBlur(sigma);
            light.B.GaussianBlur(sigma);
            light.A.GaussianBlur(sigma);
            for (int i = 0; i < lr.Length; i++)
            {
                lr[i] *= gain;
                lg[i] *= gain;
                lb[i] *= gain;
                la[i] *= gain;
            }
        }

        Surface?.Apply(content, rx, ry);
        if (Operations.ToneCurve.HasValue) { content.ApplyToneCurve(Operations.ToneCurve.Value.K, Operations.ToneCurve.Value.Gain); }
        if (Operations.Gamma.HasValue) { content.ApplyGamma(Operations.Gamma.Value); }
        if (Operations.Vignette.HasValue)
        {
            FrameVignette v = Operations.Vignette.Value;
            //Measured at the pixel centre: the planes' vignette measures from the integer column,
            //  so the centre moves half a pixel back
            double cx = FrameLeft + ((double)v.CenterX * Scale) - rx - 0.5;
            double cy = FrameTop + ((double)v.CenterY * Scale) - ry - 0.5;
            content.ApplyVignette(cx, cy, (double)v.RadiusX * Scale, (double)v.RadiusY * Scale, v.Strength, v.Minimum);
        }

        if (light == null) { return; }
        {
            float[] r = content.R.Data, g = content.G.Data, b = content.B.Data, a = content.A.Data;
            float[] lr = light.R.Data, lg = light.G.Data, lb = light.B.Data, la = light.A.Data;
            for (int i = 0; i < r.Length; i++)
            {
                float alpha = PlaneKernels.Clamp01(a[i]);
                float pr = (WorkingColorSpaces.ToWorking(Math.Max(r[i], 0f), Space) * alpha) + lr[i];
                float pg = (WorkingColorSpaces.ToWorking(Math.Max(g[i], 0f), Space) * alpha) + lg[i];
                float pb = (WorkingColorSpaces.ToWorking(Math.Max(b[i], 0f), Space) * alpha) + lb[i];
                float ao = PlaneKernels.Clamp01(alpha + (la[i] * (1f - alpha)));
                if (!(ao > 0f))
                {
                    r[i] = 0f;
                    g[i] = 0f;
                    b[i] = 0f;
                    a[i] = 0f;
                    continue;
                }
                r[i] = WorkingColorSpaces.FromWorking(pr / ao, Space);
                g[i] = WorkingColorSpaces.FromWorking(pg / ao, Space);
                b[i] = WorkingColorSpaces.FromWorking(pb / ao, Space);
                a[i] = ao;
            }
        }
    }

    //The incoming layer's weight on the composited result (straight; region at rx, ry): a
    //  dissolve or a wipe multiplies the premultiplied colour by the weight (alpha times the
    //  weight); a fade through a colour shows the colour (times twice the fraction) below 0.5 and
    //  mixes the layer in over it above
    internal void ApplyTransition(DrawingPlaneImage result, int rx, int ry)
    {
        if (Transition == null) { return; }
        int w = result.Width, h = result.Height;
        float[] r = result.R.Data, g = result.G.Data, b = result.B.Data, a = result.A.Data;
        float f = Fraction < 0f ? 0f : (Fraction > 1f ? 1f : Fraction);
        if (Transition.Kind == DrawingTransitionKind.FadeThroughColor)
        {
            Rgba32 c = Transition.Color.ToRgba32();
            float ca = c.A / 255f;
            float cr = WorkingColorSpaces.ToWorking(c.R / 255f, Space) * ca;
            float cg = WorkingColorSpaces.ToWorking(c.G / 255f, Space) * ca;
            float cb = WorkingColorSpaces.ToWorking(c.B / 255f, Space) * ca;
            bool first = f < 0.5f;
            float weight = first ? 0f : (2f * f) - 1f;
            float colorWeight = first ? 2f * f : 1f - weight;
            for (int i = 0; i < r.Length; i++)
            {
                float alpha = PlaneKernels.Clamp01(a[i]);
                float pa = (alpha * weight) + (ca * colorWeight);
                if (!(pa > 0f))
                {
                    r[i] = 0f;
                    g[i] = 0f;
                    b[i] = 0f;
                    a[i] = 0f;
                    continue;
                }
                float pr = (WorkingColorSpaces.ToWorking(r[i], Space) * alpha * weight) + (cr * colorWeight);
                float pg = (WorkingColorSpaces.ToWorking(g[i], Space) * alpha * weight) + (cg * colorWeight);
                float pb = (WorkingColorSpaces.ToWorking(b[i], Space) * alpha * weight) + (cb * colorWeight);
                r[i] = WorkingColorSpaces.FromWorking(pr / pa, Space);
                g[i] = WorkingColorSpaces.FromWorking(pg / pa, Space);
                b[i] = WorkingColorSpaces.FromWorking(pb / pa, Space);
                a[i] = pa;
            }
            return;
        }
        Func<double, double, float> weigher = Transition.CreateLayerWeigher(FrameWidth, FrameHeight, f, Scale);
        for (int y = 0; y < h; y++)
        {
            double py = ry + y + 0.5 - FrameTop;
            int row = y * w;
            for (int x = 0; x < w; x++)
            {
                double px = rx + x + 0.5 - FrameLeft;
                float weight = weigher(px, py);
                a[row + x] *= weight;
            }
        }
    }
}
