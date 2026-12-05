using System;
using System.Collections.Generic;
using System.Linq;
using CodeBrix.Imaging.Drawing.Lottie;
using CodeBrix.Imaging.Drawing.Lottie.Internal;
using CodeBrix.Imaging.Drawing.Tests.TestSupport;

namespace CodeBrix.Imaging.Drawing.Tests.Lottie;

/// <summary>Helpers shared by the Lottie tests: loading the test documents and reading draw lists.</summary>
internal static class LottieTestSupport
{
    /// <summary>Reads one of the test documents with the default options.</summary>
    public static DrawingLottie Load(string name) => DrawingLottie.FromJson(TestAssets.LottieJson(name));

    /// <summary>A document's draw list at a frame, document units, groups folded.</summary>
    public static LottieDrawList List(DrawingLottie lottie, double frame, bool fold = true)
        => lottie.GetDrawList(frame, LottieAffine.Identity, 1d, fold);

    /// <summary>True when two numbers agree to a tolerance.</summary>
    public static bool Near(double a, double b, double eps) => Math.Abs(a - b) <= eps;

    /// <summary>True when a point is where it should be (to 1e-6).</summary>
    public static bool At(LottiePoint p, double x, double y) => Near(p.X, x, 1e-6) && Near(p.Y, y, 1e-6);

    /// <summary>True when the document reported a warning of that kind.</summary>
    public static bool Has(DrawingLottie lottie, DrawingLottieWarningKind kind) => lottie.Warnings.Any(w => w.Kind == kind);

    /// <summary>The draws (fills, strokes, images) of a list, in drawing order.</summary>
    public static List<LottieDrawCommand> Draws(LottieDrawList list) => list.Commands.Where(c => c.IsDraw).ToList();

    /// <summary>A draw's transform in double precision.</summary>
    public static LottieAffine TransformOf(LottieDrawCommand c) => c switch
    {
        LottieFillCommand f => f.TransformData,
        LottieStrokeCommand s => s.TransformData,
        LottieImageCommand i => i.TransformData,
        _ => LottieAffine.Identity,
    };

    /// <summary>A fill's or stroke's path box (end and control points) in output coordinates.</summary>
    public static LottieRect DeviceBounds(LottieDrawCommand c) => c switch
    {
        LottieFillCommand f => f.TransformData.TransformRectBounds(LottiePathMath.ControlBounds(f.Elements)),
        LottieStrokeCommand s => s.TransformData.TransformRectBounds(LottiePathMath.ControlBounds(s.Elements)),
        _ => new LottieRect(0d, 0d, 0d, 0d),
    };

    /// <summary>A draw's own opacity.</summary>
    public static float OpacityOf(LottieDrawCommand c) => c switch
    {
        LottieFillCommand f => f.Opacity,
        LottieImageCommand i => i.Opacity,
        LottieStrokeCommand s => s.Stroke.Opacity,
        _ => 1f,
    };

    /// <summary>
    /// For each draw, its opacity times the alphas of the groups around it, with its transform -
    /// what reaches the screen when nothing overlaps inside a group.
    /// </summary>
    public static List<(float Alpha, LottieAffine Transform)> EffectiveDraws(LottieDrawList list)
    {
        var alphas = new List<float>();
        var result = new List<(float, LottieAffine)>();
        foreach (LottieDrawCommand c in list.Commands)
        {
            switch (c)
            {
                case LottieGroupCommand g:
                    alphas.Add(g.Alpha);
                    break;
                case LottieClipCommand:
                    alphas.Add(1f);
                    break;
                case LottiePopCommand:
                    alphas.RemoveAt(alphas.Count - 1);
                    break;
                default:
                    float product = 1f;
                    foreach (float a in alphas) { product *= a; }
                    result.Add((product * OpacityOf(c), TransformOf(c)));
                    break;
            }
        }
        return result;
    }

    /// <summary>The solid colour of a fill or stroke; null for gradients and images.</summary>
    public static Color? SolidOf(LottieDrawCommand c) => c switch
    {
        LottieFillCommand { Paint: LottieSolidPaint p } => p.Color,
        LottieStrokeCommand { Stroke.Paint: LottieSolidPaint p } => p.Color,
        _ => null,
    };
}
