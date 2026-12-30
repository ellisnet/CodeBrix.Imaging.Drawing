using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;
using CodeBrix.SvgParse.Primitives;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg; //Was previously: namespace Svg.Skia;

internal static class SvgScenePaintingService
{
    internal static float AdjustSvgOpacity(float opacity)
    {
        return Math.Min(Math.Max(opacity, 0f), 1f);
    }

    internal static SKPaint GetOpacityPaint(float opacity)
    {
        var adjustedOpacity = AdjustSvgOpacity(opacity);
        if (adjustedOpacity >= 1f)
        {
            return null;
        }

        return new SKPaint
        {
            IsAntialias = true,
            Color = new SKColor(255, 255, 255, (byte)Math.Round(adjustedOpacity * 255f)),
            Style = SKPaintStyle.StrokeAndFill
        };
    }

    internal static bool IsValidFill(SvgElement svgElement)
    {
        var fill = svgElement.Fill;
        return fill is not null && fill != SvgPaintServer.None;
    }

    internal static bool IsValidStroke(SvgElement svgElement, SKRect skBounds)
    {
        var stroke = svgElement.Stroke;
        var strokeWidth = svgElement.StrokeWidth;
        return stroke is not null
            && stroke != SvgPaintServer.None
            && strokeWidth.ToDeviceValue(UnitRenderingType.Other, svgElement, skBounds) > 0f;
    }

    internal static SKPaint GetFillPaint(
        SvgVisualElement svgVisualElement,
        SKRect skBounds,
        ISvgAssetLoader assetLoader,
        DrawAttributes ignoreAttributes)
    {
        var skPaint = new SKPaint
        {
            IsAntialias = PaintingService.IsAntialias(svgVisualElement),
            Style = SKPaintStyle.Fill
        };

        var opacity = AdjustSvgOpacity(svgVisualElement.FillOpacity);
        return TryApplyPaintServer(svgVisualElement, svgVisualElement.Fill, opacity, skBounds, skPaint, forStroke: false, assetLoader, ignoreAttributes)
            ? skPaint
            : null;
    }

    internal static SKPaint GetStrokePaint(
        SvgVisualElement svgVisualElement,
        SKRect skBounds,
        ISvgAssetLoader assetLoader,
        DrawAttributes ignoreAttributes)
    {
        var skPaint = new SKPaint
        {
            IsAntialias = PaintingService.IsAntialias(svgVisualElement),
            Style = SKPaintStyle.Stroke
        };

        var opacity = AdjustSvgOpacity(svgVisualElement.StrokeOpacity);
        if (!TryApplyPaintServer(svgVisualElement, svgVisualElement.Stroke, opacity, skBounds, skPaint, forStroke: true, assetLoader, ignoreAttributes))
        {
            return null;
        }

        skPaint.StrokeCap = svgVisualElement.StrokeLineCap switch
        {
            SvgStrokeLineCap.Round => SKStrokeCap.Round,
            SvgStrokeLineCap.Square => SKStrokeCap.Square,
            _ => SKStrokeCap.Butt
        };

        skPaint.StrokeJoin = svgVisualElement.StrokeLineJoin switch
        {
            SvgStrokeLineJoin.Round => SKStrokeJoin.Round,
            SvgStrokeLineJoin.Bevel => SKStrokeJoin.Bevel,
            _ => SKStrokeJoin.Miter
        };

        skPaint.StrokeMiter = svgVisualElement.StrokeMiterLimit;
        skPaint.StrokeWidth = svgVisualElement.StrokeWidth.ToDeviceValue(UnitRenderingType.Other, svgVisualElement, skBounds);

        if (svgVisualElement.StrokeDashArray is { })
        {
            SetDash(svgVisualElement, skPaint, skBounds);
        }

        return skPaint;
    }

    private static bool TryApplyPaintServer(
        SvgVisualElement svgVisualElement,
        SvgPaintServer server,
        float opacity,
        SKRect skBounds,
        SKPaint skPaint,
        bool forStroke,
        ISvgAssetLoader assetLoader,
        DrawAttributes ignoreAttributes)
    {
        if (server is null)
        {
            return false;
        }

        var fallbackServer = SvgPaintServer.None;
        if (server is SvgDeferredPaintServer deferredServer)
        {
            server = SvgDeferredPaintServer.TryGet<SvgPaintServer>(deferredServer, svgVisualElement);
            fallbackServer = deferredServer.FallbackServer;
            if (server is null)
            {
                server = fallbackServer ?? SvgPaintServer.NotSet;
                fallbackServer = null;
            }
        }

        if (server == SvgPaintServer.None)
        {
            return false;
        }

        switch (server)
        {
            case SvgColorServer SvgColorServer:
                return TryApplyColor(svgVisualElement, SvgColorServer, opacity, skPaint, ignoreAttributes);

            case SvgPatternServer svgPatternServer:
                {
                    var colorInterpolation = GetColorInterpolation(svgVisualElement);
                    var isLinearRgb = colorInterpolation == SvgColorInterpolation.LinearRGB;
                    var skColorSpace = isLinearRgb ? SKColorSpace.SrgbLinear : SKColorSpace.Srgb;
                    var skPatternShader = CreatePatternShader(svgPatternServer, skBounds, svgVisualElement, opacity, assetLoader, ignoreAttributes);
                    if (skPatternShader is not null)
                    {
                        skPaint.Shader = skPatternShader;
                        return true;
                    }

                    return TryApplyFallbackColor(fallbackServer, opacity, skPaint, ignoreAttributes, skColorSpace);
                }

            case SvgLinearGradientServer svgLinearGradientServer:
                {
                    svgLinearGradientServer = GetAcyclicGradient(svgLinearGradientServer, svgVisualElement);
                    var colorInterpolation = GetColorInterpolation(svgLinearGradientServer);
                    var isLinearRgb = colorInterpolation == SvgColorInterpolation.LinearRGB;
                    var skColorSpace = isLinearRgb ? SKColorSpace.SrgbLinear : SKColorSpace.Srgb;

                    if (svgLinearGradientServer.GradientUnits == SvgCoordinateUnits.ObjectBoundingBox &&
                        (skBounds.Width == 0f || skBounds.Height == 0f))
                    {
                        return TryApplyFallbackColor(fallbackServer, opacity, skPaint, ignoreAttributes, skColorSpace);
                    }

                    var shader = CreateLinearGradient(svgLinearGradientServer, skBounds, svgVisualElement, opacity, ignoreAttributes, skColorSpace);
                    if (shader is null)
                    {
                        return TryApplyFallbackColor(fallbackServer, opacity, skPaint, ignoreAttributes, skColorSpace);
                    }

                    skPaint.Shader = shader;
                    return true;
                }

            case SvgRadialGradientServer svgRadialGradientServer:
                {
                    svgRadialGradientServer = GetAcyclicGradient(svgRadialGradientServer, svgVisualElement);
                    var colorInterpolation = GetColorInterpolation(svgRadialGradientServer);
                    var isLinearRgb = colorInterpolation == SvgColorInterpolation.LinearRGB;
                    var skColorSpace = isLinearRgb ? SKColorSpace.SrgbLinear : SKColorSpace.Srgb;

                    if (svgRadialGradientServer.GradientUnits == SvgCoordinateUnits.ObjectBoundingBox &&
                        (skBounds.Width == 0f || skBounds.Height == 0f))
                    {
                        return TryApplyFallbackColor(fallbackServer, opacity, skPaint, ignoreAttributes, skColorSpace);
                    }

                    var shader = CreateTwoPointConicalGradient(svgRadialGradientServer, skBounds, svgVisualElement, opacity, ignoreAttributes, skColorSpace);
                    if (shader is null)
                    {
                        return TryApplyFallbackColor(fallbackServer, opacity, skPaint, ignoreAttributes, skColorSpace);
                    }

                    skPaint.Shader = shader;
                    return true;
                }

            case SvgDeferredPaintServer svgDeferredPaintServer:
                return TryApplyPaintServer(svgVisualElement, svgDeferredPaintServer, opacity, skBounds, skPaint, forStroke, assetLoader, ignoreAttributes);

            default:
                return false;
        }
    }

    private static bool TryApplyColor(
        SvgVisualElement svgVisualElement,
        SvgColorServer SvgColorServer,
        float opacity,
        SKPaint skPaint,
        DrawAttributes ignoreAttributes)
    {
        var skColor = GetColor(SvgColorServer, opacity, ignoreAttributes);
        var colorInterpolation = GetColorInterpolation(svgVisualElement);
        var isLinearRgb = colorInterpolation == SvgColorInterpolation.LinearRGB;

        if (colorInterpolation == SvgColorInterpolation.SRGB)
        {
            skPaint.Color = skColor;
            skPaint.Shader = null;
            return true;
        }

        var skColorSpace = isLinearRgb ? SKColorSpace.SrgbLinear : SKColorSpace.Srgb;
        if (isLinearRgb)
        {
            skColor = ToLinear(skColor);
        }

        var shader = SKShader.CreateColor(skColor, skColorSpace);
        if (shader is null)
        {
            return false;
        }

        skPaint.Shader = shader;
        return true;
    }

    private static bool TryApplyFallbackColor(
        SvgPaintServer fallbackServer,
        float opacity,
        SKPaint skPaint,
        DrawAttributes ignoreAttributes,
        SKColorSpace skColorSpace)
    {
        if (fallbackServer is not SvgColorServer SvgColorServerFallback)
        {
            return false;
        }

        var skColor = GetColor(SvgColorServerFallback, opacity, ignoreAttributes);
        if (skColorSpace == SKColorSpace.Srgb)
        {
            skPaint.Color = skColor;
            skPaint.Shader = null;
            return true;
        }

        if (skColorSpace == SKColorSpace.SrgbLinear)
        {
            skColor = ToLinear(skColor);
        }

        var shader = SKShader.CreateColor(skColor, skColorSpace);
        if (shader is null)
        {
            return false;
        }

        skPaint.Shader = shader;
        return true;
    }

    private static SKColor GetColor(SvgColorServer SvgColorServer, float opacity, DrawAttributes ignoreAttributes)
    {
        var colour = SvgColorServer.ColorValue;
        var alpha = ignoreAttributes.HasFlag(DrawAttributes.Opacity)
            ? SvgColorServer.ColorValue.A
            : CombineWithOpacity(SvgColorServer.ColorValue.A, opacity);

        return new SKColor(colour.R, colour.G, colour.B, alpha);
    }

    private static byte CombineWithOpacity(byte alpha, float opacity)
    {
        return (byte)Math.Round(opacity * (alpha / 255.0) * 255.0);
    }

    private static SKColor ToLinear(SKColor color)
    {
        var r = (byte)Math.Round(FilterEffectsService.SRGBToLinear(color.Red / 255f) * 255f);
        var g = (byte)Math.Round(FilterEffectsService.SRGBToLinear(color.Green / 255f) * 255f);
        var b = (byte)Math.Round(FilterEffectsService.SRGBToLinear(color.Blue / 255f) * 255f);
        return new SKColor(r, g, b, color.Alpha);
    }

    private static SvgColorInterpolation GetColorInterpolation(SvgElement svgElement)
    {
        return svgElement.ColorInterpolation switch
        {
            SvgColorInterpolation.Auto => SvgColorInterpolation.SRGB,
            SvgColorInterpolation.LinearRGB => SvgColorInterpolation.LinearRGB,
            _ => SvgColorInterpolation.SRGB,
        };
    }

    private static SKPathEffect CreateDash(SvgElement svgElement, SKRect skBounds)
    {
        var strokeDashArray = svgElement.StrokeDashArray;
        var strokeDashOffset = svgElement.StrokeDashOffset;
        var count = strokeDashArray.Count;

        if (strokeDashArray is null || count <= 0)
        {
            return null;
        }

        var isOdd = count % 2 != 0;
        var sum = 0f;
        var intervals = new float[isOdd ? count * 2 : count];
        for (var i = 0; i < count; i++)
        {
            var dash = strokeDashArray[i].ToDeviceValue(UnitRenderingType.Other, svgElement, skBounds);
            if (dash < 0f)
            {
                return null;
            }

            intervals[i] = dash;
            if (isOdd)
            {
                intervals[i + count] = dash;
            }

            sum += dash;
        }

        if (sum <= 0f)
        {
            return null;
        }

        var phase = strokeDashOffset.ToDeviceValue(UnitRenderingType.Other, svgElement, skBounds);

        // Distances along a path with a pathLength are in the units of that length (SVG 1.1, 8.2).
        //was previously: pathLength was ignored
        if (svgElement is SvgPath { PathLength: > 0f } svgPath &&
            svgPath.PathData?.ToPath(svgPath.FillRule) is { } path &&
            SvgSceneTextCompiler.EstimatePathLength(path) is var length and > 0f)
        {
            var scale = length / svgPath.PathLength;
            phase *= scale;
            for (var i = 0; i < intervals.Length; i++)
            {
                intervals[i] *= scale;
            }
        }

        return SKPathEffect.CreateDash(intervals, phase);
    }

    private static void SetDash(SvgVisualElement svgVisualElement, SKPaint skPaint, SKRect skBounds)
    {
        if (CreateDash(svgVisualElement, skBounds) is { } dash)
        {
            skPaint.PathEffect = dash;
        }
    }

    // The gradient and the gradients it inherits from through xlink:href, in order, ending before
    // the first repeat (a reference cycle ends the chain there, as browsers and resvg treat it).
    //was previously: do { add; next } while (next is not null && next != svgGradientServer), which
    // only stopped when the chain came back to its first gradient - A -> B -> C -> B never ended.
    private static List<SvgGradientServer> GetLinkedGradientServers(SvgGradientServer svgGradientServer, SvgVisualElement svgVisualElement)
    {
        GetGradientChain(svgGradientServer, svgVisualElement, out var gradientServers);
        return gradientServers;
    }

    // Walks the xlink:href chain with a visited set; true when it closes a cycle. Only the flat
    // href attribute and the deferred-server lookup are used, never the gradient property getters.
    internal static bool GetGradientChain(SvgGradientServer svgGradientServer, SvgVisualElement svgVisualElement, out List<SvgGradientServer> chain)
    {
        chain = new List<SvgGradientServer>();
        var visited = new HashSet<SvgGradientServer>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        for (var current = svgGradientServer;
             current is not null;
             current = SvgDeferredPaintServer.TryGet<SvgGradientServer>(current.InheritGradient, svgVisualElement))
        {
            if (!visited.Add(current))
            {
                return true;
            }

            chain.Add(current);
        }

        return false;
    }

    // A gradient whose xlink:href chain closes a cycle cannot be read through the CodeBrix.SvgParse
    // gradient properties: each property's fallback reads the same property of the referenced
    // gradient, so on a cycle the getters recurse until the stack overflows. Such a gradient is
    // replaced by a detached copy that carries what the chain provides up to the repeat - the first
    // value of each attribute along the chain and the first stops found - and no href, which is what
    // browsers and the resvg test suite render (the cyclic link is ignored). Gradients without a cycle
    // are returned unchanged.
    internal static T GetAcyclicGradient<T>(T svgGradientServer, SvgVisualElement svgVisualElement)
        where T : SvgGradientServer
    {
        if (!GetGradientChain(svgGradientServer, svgVisualElement, out var chain) ||
            svgGradientServer.DeepCopy() is not T flattened)
        {
            return svgGradientServer;
        }

        // Vendoring change: SvgElement.Attributes is internal to CodeBrix.SvgParse
        // (InternalsVisibleTo covers only the original CodeBrix.SkiaSvg assembly), so the
        // attribute collections are reached through the reflection shim in SvgParseInternalsShim.cs instead.
        SvgParseInternals.GetAttributes(flattened).Remove("href");
        for (var i = 1; i < chain.Count; i++)
        {
            foreach (var attribute in SvgParseInternals.GetAttributes(chain[i]))
            {
                if (attribute.Key is "href" or "id" || SvgParseInternals.GetAttributes(flattened).ContainsKey(attribute.Key))
                {
                    continue;
                }

                SvgParseInternals.GetAttributes(flattened)[attribute.Key] = attribute.Value;
            }
        }

        if (!HasGradientStops(flattened))
        {
            foreach (var gradient in chain)
            {
                if (!HasGradientStops(gradient))
                {
                    continue;
                }

                foreach (var child in gradient.Children)
                {
                    if (child is SvgGradientStop)
                    {
                        flattened.Children.Add(child.DeepCopy());
                    }
                }

                break;
            }
        }

        // Inherited properties (color-interpolation, currentColor) still resolve through the
        // original gradient's ancestors; the copy is not added to the document.
        // Vendoring change: SvgElement._parent is internal to CodeBrix.SvgParse
        // (InternalsVisibleTo covers only the original CodeBrix.SkiaSvg assembly), so the
        // parent is set through the public SvgElement.SetDetachedParent instead.
        flattened.SetDetachedParent(svgGradientServer.Parent);
        return flattened;
    }

    private static bool HasGradientStops(SvgGradientServer svgGradientServer)
    {
        foreach (var child in svgGradientServer.Children)
        {
            if (child is SvgGradientStop)
            {
                return true;
            }
        }

        return false;
    }

    private static void GetStops(
        List<SvgGradientServer> svgReferencedGradientServers,
        SKRect skBounds,
        List<SKColor> colors,
        List<float> colorPos,
        SvgVisualElement svgVisualElement,
        float opacity,
        DrawAttributes ignoreAttributes)
    {
        foreach (var svgReferencedGradientServer in svgReferencedGradientServers)
        {
            if (colors.Count != 0)
            {
                continue;
            }

            foreach (var child in svgReferencedGradientServer.Children)
            {
                if (child is not SvgGradientStop svgGradientStop)
                {
                    continue;
                }

                var server = svgGradientStop.StopColor;
                if (server is SvgDeferredPaintServer svgDeferredPaintServer)
                {
                    // Match the model-path behavior: stop-level currentColor/inherit must resolve
                    // against the gradient definition tree rather than the referencing element.
                    server = SvgDeferredPaintServer.TryGet<SvgPaintServer>(svgDeferredPaintServer, svgGradientStop);
                }

                if (server is not SvgColorServer stopColorSvgColorServer)
                {
                    continue;
                }

                var stopOpacity = AdjustSvgOpacity(svgGradientStop.StopOpacity);
                var stopColor = GetColor(stopColorSvgColorServer, opacity * stopOpacity, ignoreAttributes);
                var offset = svgGradientStop.Offset.ToDeviceValue(UnitRenderingType.Horizontal, svgReferencedGradientServer, skBounds);
                offset /= skBounds.Width;
                colors.Add(stopColor);
                colorPos.Add(offset);
            }
        }
    }

    // color-interpolation="linearRGB" (SVG 1.1, 11.7.1). Skia mixes the colors of a gradient in the color space of the
    // picture, whatever color space the stops are given in, so the way between two stops is given in steps.
    //was previously: the stops in a linear color space, which looked like sRGB
    private static void AddLinearSteps(List<SKColor> colors, List<float> colorPos)
    {
        const int Steps = 32;
        for (var i = colors.Count - 1; i > 0; i--)
        {
            var (from, to) = (colors[i - 1], colors[i]);
            var (fromPos, toPos) = (colorPos[i - 1], colorPos[i]);
            if (from.Equals(to) || toPos <= fromPos)
            {
                continue;
            }

            for (var step = Steps - 1; step > 0; step--)
            {
                // Closer together near the stops, where a dark color changes fast.
                var t = (1f - MathF.Cos(MathF.PI * step / Steps)) * 0.5f;
                colors.Insert(i, new SKColor(
                    MixLinear(from.Red, to.Red, t),
                    MixLinear(from.Green, to.Green, t),
                    MixLinear(from.Blue, to.Blue, t),
                    (byte)Math.Round(from.Alpha + ((to.Alpha - from.Alpha) * t))));
                colorPos.Insert(i, fromPos + ((toPos - fromPos) * t));
            }
        }
    }

    private static byte MixLinear(byte from, byte to, float t)
    {
        var linearFrom = FilterEffectsService.SRGBToLinear(from / 255f);
        var linearTo = FilterEffectsService.SRGBToLinear(to / 255f);
        return (byte)Math.Round(FilterEffectsService.LinearToSRGB(linearFrom + ((linearTo - linearFrom) * t)) * 255f);
    }

    private static void AdjustStopColorPos(List<float> colorPos)
    {
        var maxPos = float.MinValue;
        for (var i = 0; i < colorPos.Count; i++)
        {
            var pos = colorPos[i];
            if (pos > maxPos)
            {
                maxPos = pos;
            }
            else if (pos < maxPos)
            {
                colorPos[i] = maxPos;
            }
        }
    }

    private static SKColorF[] ToSkColorF(IReadOnlyList<SKColor> skColors)
    {
        var skColorsF = new SKColorF[skColors.Count];
        for (var i = 0; i < skColors.Count; i++)
        {
            skColorsF[i] = skColors[i];
        }

        return skColorsF;
    }

    private static SKShader CreateLinearGradient(
        SvgLinearGradientServer svgLinearGradientServer,
        SKRect skBounds,
        SvgVisualElement svgVisualElement,
        float opacity,
        DrawAttributes ignoreAttributes,
        SKColorSpace skColorSpace)
    {
        var svgReferencedGradientServers = GetLinkedGradientServers(svgLinearGradientServer, svgVisualElement);

        SvgGradientServer firstSpreadMethod = null;
        SvgGradientServer firstGradientTransform = null;
        SvgGradientServer firstGradientUnits = null;
        SvgLinearGradientServer firstX1 = null;
        SvgLinearGradientServer firstY1 = null;
        SvgLinearGradientServer firstX2 = null;
        SvgLinearGradientServer firstY2 = null;

        foreach (var p in svgReferencedGradientServers)
        {
            if (firstSpreadMethod is null && p.SpreadMethod != SvgGradientSpreadMethod.Pad)
            {
                firstSpreadMethod = p;
            }

            if (firstGradientTransform is null && p.GradientTransform is { Count: > 0 })
            {
                firstGradientTransform = p;
            }

            if (firstGradientUnits is null && p.GradientUnits != SvgCoordinateUnits.ObjectBoundingBox)
            {
                firstGradientUnits = p;
            }

            if (p is not SvgLinearGradientServer gradientServerHref)
            {
                continue;
            }

            if (firstX1 is null && gradientServerHref.X1 != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "x1", out _))
            {
                firstX1 = gradientServerHref;
            }

            if (firstY1 is null && gradientServerHref.Y1 != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "y1", out _))
            {
                firstY1 = gradientServerHref;
            }

            var x2UnitCandidate = gradientServerHref.X2;
            if (firstX2 is null && x2UnitCandidate != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "x2", out _))
            {
                firstX2 = gradientServerHref;
            }

            if (firstY2 is null && gradientServerHref.Y2 != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "y2", out _))
            {
                firstY2 = gradientServerHref;
            }
        }

        var svgSpreadMethod = firstSpreadMethod?.SpreadMethod ?? SvgGradientSpreadMethod.Pad;
        var svgGradientTransform = firstGradientTransform?.GradientTransform;
        if (svgGradientTransform is { Count: > 0 } && !TransformsService.ToMatrix(svgGradientTransform).TryInvert(out _))
        {
            return null; //was previously: painted in black, the colour of a paint without a shader
        }

        var svgGradientUnits = firstGradientUnits?.GradientUnits ?? SvgCoordinateUnits.ObjectBoundingBox;
        var x1Unit = firstX1?.X1 ?? new SvgUnit(SvgUnitType.Percentage, 0f);
        var y1Unit = firstY1?.Y1 ?? new SvgUnit(SvgUnitType.Percentage, 0f);
        var x2Unit = firstX2?.X2 ?? new SvgUnit(SvgUnitType.Percentage, 100f);
        var y2Unit = firstY2?.Y2 ?? new SvgUnit(SvgUnitType.Percentage, 0f);

        var normalizedX1 = x1Unit.Normalize(svgGradientUnits);
        var normalizedY1 = y1Unit.Normalize(svgGradientUnits);
        var normalizedX2 = x2Unit.Normalize(svgGradientUnits);
        var normalizedY2 = y2Unit.Normalize(svgGradientUnits);

        // Percentages in userSpaceOnUse refer to the viewport of the painted element (SVG 1.1, 13.2.2).
        //was previously: ToDeviceValue with skBounds, the bounding box of the element
        var viewport = GetPaintServerViewport(svgGradientUnits, svgVisualElement, skBounds);
        var x1 = normalizedX1.ToPaintServerValue(UnitRenderingType.Horizontal, svgLinearGradientServer, viewport);
        var y1 = normalizedY1.ToPaintServerValue(UnitRenderingType.Vertical, svgLinearGradientServer, viewport);
        var x2 = normalizedX2.ToPaintServerValue(UnitRenderingType.Horizontal, svgLinearGradientServer, viewport);
        var y2 = normalizedY2.ToPaintServerValue(UnitRenderingType.Vertical, svgLinearGradientServer, viewport);

        var colors = new List<SKColor>();
        var colorPos = new List<float>();
        GetStops(svgReferencedGradientServers, skBounds, colors, colorPos, svgVisualElement, opacity, ignoreAttributes);
        AdjustStopColorPos(colorPos);
        if (skColorSpace == SKColorSpace.SrgbLinear)
        {
            AddLinearSteps(colors, colorPos);
            skColorSpace = SKColorSpace.Srgb;
        }

        var shaderTileMode = svgSpreadMethod switch
        {
            SvgGradientSpreadMethod.Reflect => SKShaderTileMode.Mirror,
            SvgGradientSpreadMethod.Repeat => SKShaderTileMode.Repeat,
            _ => SKShaderTileMode.Clamp
        };

        if (colors.Count == 0)
        {
            return SKShader.CreateColor(new SKColor(0xFF, 0xFF, 0xFF, 0x00), skColorSpace);
        }

        if (colors.Count == 1)
        {
            return SKShader.CreateColor(colors[0], skColorSpace);
        }

        var skColorsF = ToSkColorF(colors);
        var skColorPos = colorPos.ToArray();
        var skStart = new SKPoint(x1, y1);
        var skEnd = new SKPoint(x2, y2);

        if (svgGradientUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            var skBoundingBoxTransform = new SKMatrix
            {
                ScaleX = skBounds.Width,
                ScaleY = skBounds.Height,
                TransX = skBounds.Left,
                TransY = skBounds.Top,
                Persp2 = 1
            };

            if (svgGradientTransform is { Count: > 0 })
            {
                skBoundingBoxTransform = skBoundingBoxTransform.PreConcat(TransformsService.ToMatrix(svgGradientTransform));
            }

            return SKShader.CreateLinearGradient(skStart, skEnd, skColorsF, skColorSpace, skColorPos, shaderTileMode, skBoundingBoxTransform);
        }

        if (svgGradientTransform is { Count: > 0 })
        {
            return SKShader.CreateLinearGradient(skStart, skEnd, skColorsF, skColorSpace, skColorPos, shaderTileMode, TransformsService.ToMatrix(svgGradientTransform));
        }

        return SKShader.CreateLinearGradient(skStart, skEnd, skColorsF, skColorSpace, skColorPos, shaderTileMode);
    }

    private static SKRect GetPaintServerViewport(SvgCoordinateUnits units, SvgVisualElement svgVisualElement, SKRect skBounds)
    {
        return units == SvgCoordinateUnits.UserSpaceOnUse
            ? TransformsService.GetNearestViewport(svgVisualElement, skBounds)
            : skBounds;
    }

    // A focal point outside the circle is moved to where the line to the centre meets the circle
    // (SVG 1.1, 13.2.3).
    //was previously: it was used as it is, and Skia draws a cone to one side then
    private static void MoveFocalPointIntoCircle(float centerX, float centerY, float radius, ref float focalX, ref float focalY)
    {
        double dx = focalX - centerX;
        double dy = focalY - centerY;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        if (radius <= 0f || distance <= radius)
        {
            return;
        }

        // A little inside: Skia counts a focal point within 1/4096 of the circle as on it, and paints only
        // half of the plane then.
        var factor = radius * 0.999 / distance;
        focalX = (float)(centerX + dx * factor);
        focalY = (float)(centerY + dy * factor);
    }

    private static SKShader CreateTwoPointConicalGradient(
        SvgRadialGradientServer svgRadialGradientServer,
        SKRect skBounds,
        SvgVisualElement svgVisualElement,
        float opacity,
        DrawAttributes ignoreAttributes,
        SKColorSpace skColorSpace)
    {
        var svgReferencedGradientServers = GetLinkedGradientServers(svgRadialGradientServer, svgVisualElement);

        SvgGradientServer firstSpreadMethod = null;
        SvgGradientServer firstGradientTransform = null;
        SvgGradientServer firstGradientUnits = null;
        SvgRadialGradientServer firstCenterX = null;
        SvgRadialGradientServer firstCenterY = null;
        SvgRadialGradientServer firstRadius = null;
        SvgRadialGradientServer firstFocalX = null;
        SvgRadialGradientServer firstFocalY = null;

        foreach (var p in svgReferencedGradientServers)
        {
            if (firstSpreadMethod is null && p.SpreadMethod != SvgGradientSpreadMethod.Pad)
            {
                firstSpreadMethod = p;
            }

            if (firstGradientTransform is null && p.GradientTransform is { Count: > 0 })
            {
                firstGradientTransform = p;
            }

            if (firstGradientUnits is null && p.GradientUnits != SvgCoordinateUnits.ObjectBoundingBox)
            {
                firstGradientUnits = p;
            }

            if (p is not SvgRadialGradientServer gradientServerHref)
            {
                continue;
            }

            if (firstCenterX is null && gradientServerHref.CenterX != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "cx", out _))
            {
                firstCenterX = gradientServerHref;
            }

            if (firstCenterY is null && gradientServerHref.CenterY != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "cy", out _))
            {
                firstCenterY = gradientServerHref;
            }

            if (firstRadius is null && gradientServerHref.Radius != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "r", out _))
            {
                firstRadius = gradientServerHref;
            }

            if (firstFocalX is null && gradientServerHref.FocalX != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "fx", out _))
            {
                firstFocalX = gradientServerHref;
            }

            if (firstFocalY is null && gradientServerHref.FocalY != SvgUnit.None && SvgService.TryGetAttribute(gradientServerHref, "fy", out _))
            {
                firstFocalY = gradientServerHref;
            }
        }

        var svgSpreadMethod = firstSpreadMethod?.SpreadMethod ?? SvgGradientSpreadMethod.Pad;
        var svgGradientTransform = firstGradientTransform?.GradientTransform;
        if (svgGradientTransform is { Count: > 0 } && !TransformsService.ToMatrix(svgGradientTransform).TryInvert(out _))
        {
            return null; //was previously: painted in black, the colour of a paint without a shader
        }

        var svgGradientUnits = firstGradientUnits?.GradientUnits ?? SvgCoordinateUnits.ObjectBoundingBox;
        var centerXUnit = firstCenterX?.CenterX ?? new SvgUnit(SvgUnitType.Percentage, 50f);
        var centerYUnit = firstCenterY?.CenterY ?? new SvgUnit(SvgUnitType.Percentage, 50f);
        var radiusUnit = firstRadius?.Radius ?? new SvgUnit(SvgUnitType.Percentage, 50f);
        var focalXUnit = firstFocalX?.FocalX ?? centerXUnit;
        var focalYUnit = firstFocalY?.FocalY ?? centerYUnit;

        //was previously: ToDeviceValue with skBounds, the bounding box of the element
        var viewport = GetPaintServerViewport(svgGradientUnits, svgVisualElement, skBounds);
        var centerX = centerXUnit.Normalize(svgGradientUnits).ToPaintServerValue(UnitRenderingType.Horizontal, svgRadialGradientServer, viewport);
        var centerY = centerYUnit.Normalize(svgGradientUnits).ToPaintServerValue(UnitRenderingType.Vertical, svgRadialGradientServer, viewport);
        var radius = radiusUnit.Normalize(svgGradientUnits).ToPaintServerValue(UnitRenderingType.Other, svgRadialGradientServer, viewport);
        var focalX = focalXUnit.Normalize(svgGradientUnits).ToPaintServerValue(UnitRenderingType.Horizontal, svgRadialGradientServer, viewport);
        var focalY = focalYUnit.Normalize(svgGradientUnits).ToPaintServerValue(UnitRenderingType.Vertical, svgRadialGradientServer, viewport);
        MoveFocalPointIntoCircle(centerX, centerY, radius, ref focalX, ref focalY);

        var colors = new List<SKColor>();
        var colorPos = new List<float>();
        GetStops(svgReferencedGradientServers, skBounds, colors, colorPos, svgVisualElement, opacity, ignoreAttributes);
        AdjustStopColorPos(colorPos);
        if (skColorSpace == SKColorSpace.SrgbLinear)
        {
            AddLinearSteps(colors, colorPos);
            skColorSpace = SKColorSpace.Srgb;
        }

        var shaderTileMode = svgSpreadMethod switch
        {
            SvgGradientSpreadMethod.Reflect => SKShaderTileMode.Mirror,
            SvgGradientSpreadMethod.Repeat => SKShaderTileMode.Repeat,
            _ => SKShaderTileMode.Clamp
        };

        if (colors.Count == 0)
        {
            return SKShader.CreateColor(new SKColor(0xFF, 0xFF, 0xFF, 0x00), skColorSpace);
        }

        if (colors.Count == 1)
        {
            return SKShader.CreateColor(colors[0], skColorSpace);
        }

        if (radius <= 0f) //was previously: radius == 0f; Skia makes no gradient with a negative radius
        {
            return SKShader.CreateColor(colors[colors.Count - 1], skColorSpace);
        }

        var skColorsF = ToSkColorF(colors);
        var skColorPos = colorPos.ToArray();
        var skCenter = new SKPoint(centerX, centerY);
        var skFocal = new SKPoint(focalX, focalY);
        var isRadialGradient = skCenter.X == skFocal.X && skCenter.Y == skFocal.Y;

        if (svgGradientUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            var skBoundingBoxTransform = new SKMatrix
            {
                ScaleX = skBounds.Width,
                ScaleY = skBounds.Height,
                TransX = skBounds.Left,
                TransY = skBounds.Top,
                Persp2 = 1
            };

            if (svgGradientTransform is { Count: > 0 })
            {
                skBoundingBoxTransform = skBoundingBoxTransform.PreConcat(TransformsService.ToMatrix(svgGradientTransform));
            }

            return isRadialGradient
                ? SKShader.CreateRadialGradient(skCenter, radius, skColorsF, skColorSpace, skColorPos, shaderTileMode, skBoundingBoxTransform)
                : SKShader.CreateTwoPointConicalGradient(skFocal, 0f, skCenter, radius, skColorsF, skColorSpace, skColorPos, shaderTileMode, skBoundingBoxTransform);
        }

        if (svgGradientTransform is { Count: > 0 })
        {
            var gradientTransform = TransformsService.ToMatrix(svgGradientTransform);
            return isRadialGradient
                ? SKShader.CreateRadialGradient(skCenter, radius, skColorsF, skColorSpace, skColorPos, shaderTileMode, gradientTransform)
                : SKShader.CreateTwoPointConicalGradient(skFocal, 0f, skCenter, radius, skColorsF, skColorSpace, skColorPos, shaderTileMode, gradientTransform);
        }

        return isRadialGradient
            ? SKShader.CreateRadialGradient(skCenter, radius, skColorsF, skColorSpace, skColorPos, shaderTileMode)
            : SKShader.CreateTwoPointConicalGradient(skFocal, 0f, skCenter, radius, skColorsF, skColorSpace, skColorPos, shaderTileMode);
    }

    // A pattern whose content is painted (directly or through other resources) with the same
    // pattern is a reference cycle: the inner reference is invalid, so it yields no shader and the
    // paint falls back to its fallback colour, or to none (what the resvg test suite shows).
    //was previously: CreatePatternShader compiled the content unguarded, so such a pattern
    // recursed until the stack overflowed and the process ended.
    private static SKShader CreatePatternShader(
        SvgPatternServer svgPatternServer,
        SKRect skBounds,
        SvgVisualElement svgVisualElement,
        float opacity,
        ISvgAssetLoader assetLoader,
        DrawAttributes ignoreAttributes)
    {
        if (!SvgSceneReferenceGuard.TryEnter(svgPatternServer))
        {
            return null;
        }

        try
        {
            return CreatePatternShaderCore(svgPatternServer, skBounds, svgVisualElement, opacity, assetLoader, ignoreAttributes);
        }
        finally
        {
            SvgSceneReferenceGuard.Exit(svgPatternServer);
        }
    }

    private static SKShader CreatePatternShaderCore(
        SvgPatternServer svgPatternServer,
        SKRect skBounds,
        SvgVisualElement svgVisualElement,
        float opacity,
        ISvgAssetLoader assetLoader,
        DrawAttributes ignoreAttributes)
    {
        if (!SvgPatternPaintStateResolver.TryCreate(svgPatternServer, svgVisualElement, skBounds, out var patternState) ||
            patternState is null ||
            !patternState.ShaderMatrix.TryInvert(out _))
        {
            // Nothing can be drawn through a matrix without an inverse (CSS Transforms 1, 13); the paint is its
            // fallback colour or none.
            //was previously: a patternTransform that cannot be inverted threw
            return null;
        }

        var patternScene = SvgSceneCompiler.CompileTemporaryChildrenScene(
            svgPatternServer, //was previously: patternState.ContentSource; opacity, clip-path, mask and filter are not inherited through xlink:href
            patternState.Children,
            patternState.PictureViewport,
            patternState.PictureViewport,
            patternState.PictureTransform,
            ignoreAttributes.HasFlag(DrawAttributes.Opacity) ? opacity : opacity * AdjustSvgOpacity(svgPatternServer.Opacity),
            assetLoader,
            ignoreAttributes);
        if (patternScene is null)
        {
            return null;
        }

        var picture = SvgSceneRenderer.Render(patternScene);
        return picture is null
            ? null
            : SKShader.CreatePicture(picture, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat, patternState.ShaderMatrix, picture.CullRect);
    }
}
