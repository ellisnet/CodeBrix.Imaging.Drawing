// Copyright 2024 the Velato Authors
// SPDX-License-Identifier: Apache-2.0 OR MIT

using System;
using CodeBrix.Imaging.Drawing.Lottie.Internal;

namespace CodeBrix.Imaging.Drawing.Lottie.Velato; //was previously: velato::runtime::model (value.rs);

//The easing between two keyframes: the out handle of the first and the in handle of the second,
//  both stored on the first keyframe (Lottie "o" / "i")
internal readonly struct LottieEasing
{
    public readonly double OutX;
    public readonly double OutY;
    public readonly double InX;
    public readonly double InY;

    public LottieEasing(double outX, double outY, double inX, double inY)
    {
        OutX = outX;
        OutY = outY;
        InX = inX;
        InY = inY;
    }

    public static readonly LottieEasing Lerp = new LottieEasing(0d, 0d, 1d, 1d);
}

//The time of a keyframe: its frame, its easing handles and whether it holds its value
internal readonly struct LottieTime
{
    public readonly double Frame;
    public readonly bool HasIn;
    public readonly double InX;
    public readonly double InY;
    public readonly bool HasOut;
    public readonly double OutX;
    public readonly double OutY;
    public readonly bool Hold;

    public LottieTime(double frame, bool hasIn, double inX, double inY, bool hasOut, double outX, double outY, bool hold)
    {
        Frame = frame;
        HasIn = hasIn;
        InX = inX;
        InY = inY;
        HasOut = hasOut;
        OutX = outX;
        OutY = outY;
        Hold = hold;
    }

    //The two keyframes around a frame, the interpolation weight between them (0..1), the easing and
    //  whether the first holds; false when there are no keyframes
    public static bool FramesAndWeight(LottieTime[] times, double frame, out int ix0, out int ix1, out double t, out LottieEasing easing, out bool hold)
    {
        ix0 = ix1 = 0;
        t = 0d;
        easing = LottieEasing.Lerp;
        hold = false;
        if (times == null || times.Length == 0) { return false; }
        //The keyframe at the frame, or the last one before it (the first when the frame is earlier)
        int low = 0;
        int high = times.Length;
        while (low < high)
        {
            int mid = (low + high) >> 1;
            if (times[mid].Frame < frame) { low = mid + 1; } else { high = mid; }
        }
        int ix = low < times.Length && times[low].Frame == frame ? low : Math.Max(low - 1, 0);
        ix0 = Math.Min(ix, times.Length - 1);
        ix1 = Math.Min(ix0 + 1, times.Length - 1);
        LottieTime t0 = times[ix0];
        LottieTime t1 = times[ix1];
        easing = new LottieEasing(
            t0.HasOut ? t0.OutX : 0d, t0.HasOut ? t0.OutY : 0d,
            t0.HasIn ? t0.InX : 1d, t0.HasIn ? t0.InY : 1d);
        hold = t0.Hold;
        double w = (frame - t0.Frame) / (t1.Frame - t0.Frame);
        t = double.IsNaN(w) ? w : Math.Clamp(w, 0d, 1d);
        return true;
    }
}

//Interpolation with a cubic-bezier easing curve (Lottie's), component by component
internal static class LottieTween
{
    //The eased fraction of a weight: the y of the easing curve (0,0) - o - i - (1,1) where its x is
    //  the weight. NaN (a single keyframe) and weights at or past the ends give the ends
    public static double Ease(double t, in LottieEasing easing)
    {
        if (t <= 0d) { return 0d; }
        if (t >= 1d) { return 1d; }
        double x1 = easing.OutX, y1 = easing.OutY, x2 = easing.InX, y2 = easing.InY;
        double c1 = 3d * x1;
        double c2 = 3d * (x2 - (2d * x1));
        double c3 = 1d - (3d * x2) + (3d * x1);
        double u = SolveCurveX(t, c1, c2, c3);
        double mu = 1d - u;
        return (3d * mu * mu * u * y1) + (3d * mu * u * u * y2) + (u * u * u);
    }

    //The first u in 0..1 with x(u) = c1 u + c2 u^2 + c3 u^3 = t (the reference takes the first
    //  root of the cubic in range; without one, the end nearer to it)
    private static double SolveCurveX(double t, double c1, double c2, double c3)
    {
        double F(double u) => (((c3 * u) + c2) * u + c1) * u - t;
        const int Steps = 16;
        double previousU = 0d;
        double previous = F(0d);
        if (previous == 0d) { return 0d; }
        for (int i = 1; i <= Steps; i++)
        {
            double u = (double)i / Steps;
            double value = F(u);
            if (value == 0d) { return u; }
            if ((value < 0d) != (previous < 0d))
            {
                double low = previousU, high = u, fLow = previous;
                for (int k = 0; k < 80; k++)
                {
                    double mid = (low + high) * 0.5d;
                    double fMid = F(mid);
                    if (fMid == 0d || high - low <= 1e-16) { return mid; }
                    if ((fMid < 0d) == (fLow < 0d)) { low = mid; fLow = fMid; } else { high = mid; }
                }
                return (low + high) * 0.5d;
            }
            previousU = u;
            previous = value;
        }
        return Math.Abs(F(0d)) <= Math.Abs(F(1d)) ? 0d : 1d;
    }

    //a + (b - a) x the eased weight, per component (the reference's f64 tween)
    public static double Tween(double a, double b, double t, in LottieEasing easing)
    {
        if (t <= 0d) { return a; }
        if (t >= 1d) { return b; }
        if (double.IsNaN(t)) { return b; }
        return a + ((b - a) * Ease(t, easing));
    }
}

//A fixed or keyframed value of one or more components (a number, a point, a size, a colour)
internal sealed class LottieValue
{
    public readonly double[] Fixed;
    public readonly LottieTime[] Times;
    public readonly double[][] Values;

    private LottieValue(double[] fixedValue, LottieTime[] times, double[][] values)
    {
        Fixed = fixedValue;
        Times = times;
        Values = values;
    }

    public static LottieValue FromFixed(params double[] value) => new LottieValue(value, null, null);

    public static LottieValue FromKeyframes(LottieTime[] times, double[][] values) => new LottieValue(null, times, values);

    public bool IsFixed => Fixed != null;

    //The value at a frame; the fallback when it is keyframed without keyframes. Components are
    //  interpolated with the keyframe's one easing curve
    public double[] Evaluate(double frame, double[] fallback)
    {
        if (Fixed != null) { return Fixed; }
        if (!LottieTime.FramesAndWeight(Times, frame, out int ix0, out int ix1, out double t, out LottieEasing easing, out bool hold))
        {
            return fallback;
        }
        if (hold) { t = 0d; }
        if (ix0 >= Values.Length || ix1 >= Values.Length) { return fallback; }
        double[] a = Values[ix0];
        double[] b = Values[ix1];
        int n = Math.Min(a.Length, b.Length);
        var result = new double[n];
        for (int i = 0; i < n; i++) { result[i] = LottieTween.Tween(a[i], b[i], t, easing); }
        return result;
    }

    //A one-component value at a frame
    public double Scalar(double frame, double fallback = 0d)
    {
        double[] v = Evaluate(frame, null);
        return v == null || v.Length == 0 ? fallback : v[0];
    }

    //A two-component value at a frame (missing components are 0, as the reference reads them)
    public LottiePoint Point(double frame)
    {
        double[] v = Evaluate(frame, null);
        return v == null || v.Length < 2 ? new LottiePoint(0d, 0d) : new LottiePoint(v[0], v[1]);
    }
}
