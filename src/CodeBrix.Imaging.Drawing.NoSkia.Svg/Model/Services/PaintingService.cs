// Copyright (c) Wiesław Šoltés. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for details.

using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;
using CodeBrix.SvgParse.Primitives;
using System;
using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services; //Was previously: namespace Svg.Model.Services;

internal static class PaintingService
{
    internal static float AdjustSvgOpacity(float opacity)
    {
        return Math.Min(Math.Max(opacity, 0), 1);
    }

    internal static byte CombineWithOpacity(byte alpha, float opacity)
    {
        return (byte)Math.Round(opacity * (alpha / 255.0) * 255);
    }

    internal static SKColor GetColor(SvgColorServer SvgColorServer, float opacity, DrawAttributes ignoreAttributes)
    {
        var colour = SvgColorServer.ColorValue;
        var alpha = ignoreAttributes.HasFlag(DrawAttributes.Opacity) ?
            SvgColorServer.ColorValue.A :
            CombineWithOpacity(SvgColorServer.ColorValue.A, opacity);

        return new SKColor(colour.R, colour.G, colour.B, alpha);
    }

    internal static SKColor? GetColor(SvgElement svgVisualElement, SvgPaintServer server)
    {
        if (server is SvgDeferredPaintServer svgDeferredPaintServer)
        {
            server = SvgDeferredPaintServer.TryGet<SvgPaintServer>(svgDeferredPaintServer, svgVisualElement);
        }

        if (server is SvgColorServer stopColorSvgColorServer)
        {
            return GetColor(stopColorSvgColorServer, 1f, DrawAttributes.None);
        }

        return new SKColor(0x00, 0x00, 0x00, 0xFF);
    }

    internal static bool IsAntialias(SvgElement svgElement)
    {
        return svgElement.ShapeRendering switch
        {
            SvgShapeRendering.Inherit => true,
            SvgShapeRendering.Auto => true,
            SvgShapeRendering.GeometricPrecision => true,
            SvgShapeRendering.OptimizeSpeed => false,
            SvgShapeRendering.CrispEdges => false,
            _ => true
        };
    }

    internal static bool IsValidFill(SvgElement svgElement)
    {
        var fill = svgElement.Fill;
        return fill is { }
            && fill != SvgPaintServer.None;
    }

    internal static bool IsValidStroke(SvgElement svgElement, SKRect skBounds)
    {
        var stroke = svgElement.Stroke;
        var strokeWidth = svgElement.StrokeWidth;
        return stroke is { }
            && stroke != SvgPaintServer.None
            && strokeWidth.ToDeviceValue(UnitRenderingType.Other, svgElement, skBounds) > 0f;
    }

    internal static SKPaint GetOpacityPaint(float opacity)
    {
        if (opacity < 1f)
        {
            return new SKPaint
            {
                IsAntialias = true,
                Color = new SKColor(255, 255, 255, (byte)Math.Round(opacity * 255)),
                Style = SKPaintStyle.StrokeAndFill
            };
        }
        return default;
    }

    internal static SKFontStyleWeight ToFontStyleWeight(SvgFontWeight svgFontWeight)
    {
        var fontWeight = SKFontStyleWeight.Normal;

        switch (svgFontWeight)
        {
            // Inherit, Bolder and Lighter are resolved by ResolveFontWeight before.
            case SvgFontWeight.W100:
                fontWeight = SKFontStyleWeight.Thin;
                break;

            case SvgFontWeight.W200:
                fontWeight = SKFontStyleWeight.ExtraLight;
                break;

            case SvgFontWeight.W300:
                fontWeight = SKFontStyleWeight.Light;
                break;

            case SvgFontWeight.Normal:
            case SvgFontWeight.W400:
                fontWeight = SKFontStyleWeight.Normal;
                break;

            case SvgFontWeight.W500:
                fontWeight = SKFontStyleWeight.Medium;
                break;

            case SvgFontWeight.W600:
                fontWeight = SKFontStyleWeight.SemiBold;
                break;

            case SvgFontWeight.Bold:
            case SvgFontWeight.W700:
                fontWeight = SKFontStyleWeight.Bold;
                break;

            case SvgFontWeight.W800:
                fontWeight = SKFontStyleWeight.ExtraBold;
                break;

            case SvgFontWeight.W900:
                fontWeight = SKFontStyleWeight.Black;
                break;
        }

        return fontWeight;
    }

    internal static SvgFontWeight ResolveFontWeight(SvgElement svgElement, SvgFontWeight requestedWeight)
    {
        svgElement = GetDeclaringElement(svgElement, "font-weight", requestedWeight);
        if (requestedWeight == SvgFontWeight.Inherit)
        {
            return GetComputedFontWeight(svgElement.Parent);
        }

        if (requestedWeight == SvgFontWeight.Bolder)
        {
            return NormalizeRelativeFontWeight(GetComputedFontWeight(svgElement.Parent)) switch
            {
                SvgFontWeight.W100 => SvgFontWeight.Normal,
                SvgFontWeight.W200 => SvgFontWeight.Normal,
                SvgFontWeight.W300 => SvgFontWeight.Normal,
                SvgFontWeight.W400 => SvgFontWeight.Bold,
                SvgFontWeight.W500 => SvgFontWeight.Bold,
                SvgFontWeight.W600 => SvgFontWeight.W900,
                SvgFontWeight.W700 => SvgFontWeight.W900,
                SvgFontWeight.W800 => SvgFontWeight.W900,
                SvgFontWeight.W900 => SvgFontWeight.W900,
                _ => SvgFontWeight.Bold
            };
        }

        if (requestedWeight == SvgFontWeight.Lighter)
        {
            return NormalizeRelativeFontWeight(GetComputedFontWeight(svgElement.Parent)) switch
            {
                SvgFontWeight.W100 => SvgFontWeight.W100,
                SvgFontWeight.W200 => SvgFontWeight.W100,
                SvgFontWeight.W300 => SvgFontWeight.W100,
                SvgFontWeight.W400 => SvgFontWeight.W100,
                SvgFontWeight.W500 => SvgFontWeight.W100,
                SvgFontWeight.W600 => SvgFontWeight.Normal,
                SvgFontWeight.W700 => SvgFontWeight.Normal,
                SvgFontWeight.W800 => SvgFontWeight.Bold,
                SvgFontWeight.W900 => SvgFontWeight.Bold,
                _ => SvgFontWeight.Normal
            };
        }

        return requestedWeight;
    }

    // A relative value is relative to the parent of the element that has it, and what is inherited is the result.
    //was previously: an element that inherits "bolder" was taken for one that has it, so each level of tspan was
    // bolder than the one around it
    private static SvgElement GetDeclaringElement<T>(SvgElement svgElement, string name, T value)
        where T : struct, Enum
    {
        for (var current = svgElement; current is not null; current = current.Parent)
        {
            // Vendoring change: SvgElement.Attributes is internal to CodeBrix.SvgParse, see SvgParseInternalsShim.cs.
            if (SvgParseInternals.GetAttributes(current).TryGetValue(name, out var declared) && declared is T declaredValue)
            {
                return declaredValue.Equals(value) ? current : svgElement;
            }
        }

        return svgElement;
    }

    private static SvgFontWeight GetComputedFontWeight(SvgElement svgElement)
    {
        if (svgElement is null)
        {
            return SvgFontWeight.Normal;
        }

        return NormalizeRelativeFontWeight(ResolveFontWeight(svgElement, svgElement.FontWeight));
    }

    private static SvgFontWeight NormalizeRelativeFontWeight(SvgFontWeight fontWeight)
    {
        return fontWeight switch
        {
            SvgFontWeight.Normal => SvgFontWeight.W400,
            SvgFontWeight.Bold => SvgFontWeight.W700,
            _ => fontWeight
        };
    }

    // SVG 1.1, 10.10 and CSS 2: "wider" and "narrower" are one step from the width of the parent.
    //was previously: "wider", "narrower" and "inherit" gave the normal width
    internal static SvgFontStretch ResolveFontStretch(SvgElement svgElement, SvgFontStretch requestedStretch)
    {
        if (requestedStretch is not (SvgFontStretch.Inherit or SvgFontStretch.Wider or SvgFontStretch.Narrower))
        {
            return requestedStretch;
        }

        var parent = GetDeclaringElement(svgElement, "font-stretch", requestedStretch).Parent;
        var parentStretch = parent is null ? SvgFontStretch.Normal : ResolveFontStretch(parent, parent.FontStretch);
        return (requestedStretch, parentStretch) switch
        {
            (SvgFontStretch.Wider, SvgFontStretch.UltraCondensed) => SvgFontStretch.ExtraCondensed,
            (SvgFontStretch.Wider, SvgFontStretch.ExtraCondensed) => SvgFontStretch.Condensed,
            (SvgFontStretch.Wider, SvgFontStretch.Condensed) => SvgFontStretch.SemiCondensed,
            (SvgFontStretch.Wider, SvgFontStretch.SemiCondensed) => SvgFontStretch.Normal,
            (SvgFontStretch.Wider, SvgFontStretch.Normal) => SvgFontStretch.SemiExpanded,
            (SvgFontStretch.Wider, SvgFontStretch.SemiExpanded) => SvgFontStretch.Expanded,
            (SvgFontStretch.Wider, SvgFontStretch.Expanded) => SvgFontStretch.ExtraExpanded,
            (SvgFontStretch.Wider, SvgFontStretch.ExtraExpanded) => SvgFontStretch.UltraExpanded,
            (SvgFontStretch.Narrower, SvgFontStretch.UltraExpanded) => SvgFontStretch.ExtraExpanded,
            (SvgFontStretch.Narrower, SvgFontStretch.ExtraExpanded) => SvgFontStretch.Expanded,
            (SvgFontStretch.Narrower, SvgFontStretch.Expanded) => SvgFontStretch.SemiExpanded,
            (SvgFontStretch.Narrower, SvgFontStretch.SemiExpanded) => SvgFontStretch.Normal,
            (SvgFontStretch.Narrower, SvgFontStretch.Normal) => SvgFontStretch.SemiCondensed,
            (SvgFontStretch.Narrower, SvgFontStretch.SemiCondensed) => SvgFontStretch.Condensed,
            (SvgFontStretch.Narrower, SvgFontStretch.Condensed) => SvgFontStretch.ExtraCondensed,
            (SvgFontStretch.Narrower, SvgFontStretch.ExtraCondensed) => SvgFontStretch.UltraCondensed,
            _ => parentStretch // "inherit", and the two ends of the scale
        };
    }

    internal static SKFontStyleWidth ToFontStyleWidth(SvgFontStretch svgFontStretch)
    {
        var fontWidth = SKFontStyleWidth.Normal;

        switch (svgFontStretch)
        {
            // Inherit, Wider and Narrower are resolved by ResolveFontStretch before.
            case SvgFontStretch.Normal:
                fontWidth = SKFontStyleWidth.Normal;
                break;

            case SvgFontStretch.UltraCondensed:
                fontWidth = SKFontStyleWidth.UltraCondensed;
                break;

            case SvgFontStretch.ExtraCondensed:
                fontWidth = SKFontStyleWidth.ExtraCondensed;
                break;

            case SvgFontStretch.Condensed:
                fontWidth = SKFontStyleWidth.Condensed;
                break;

            case SvgFontStretch.SemiCondensed:
                fontWidth = SKFontStyleWidth.SemiCondensed;
                break;

            case SvgFontStretch.SemiExpanded:
                fontWidth = SKFontStyleWidth.SemiExpanded;
                break;

            case SvgFontStretch.Expanded:
                fontWidth = SKFontStyleWidth.Expanded;
                break;

            case SvgFontStretch.ExtraExpanded:
                fontWidth = SKFontStyleWidth.ExtraExpanded;
                break;

            case SvgFontStretch.UltraExpanded:
                fontWidth = SKFontStyleWidth.UltraExpanded;
                break;
        }

        return fontWidth;
    }

    internal static bool IsRightToLeft(SvgTextBase svgText)
    {
        for (SvgElement current = svgText; current is not null; current = current.Parent)
        {
            if (current.TryGetAttribute("direction", out var direction) &&
                !string.IsNullOrWhiteSpace(direction))
            {
                return direction.Equals("rtl", StringComparison.OrdinalIgnoreCase);
            }

            //was previously: writing-mode "rl" and "rl-tb" gave the text the right-to-left direction too, as SVG 1.1, 10.7.2 has it.
            // CSS Writing Modes reads both as horizontal text, whose direction is the one of "direction"
        }

        return false;
    }

    internal static bool IsVerticalWritingMode(SvgTextBase svgText)
    {
        for (SvgElement current = svgText; current is not null; current = current.Parent)
        {
            if (current is SvgTextSpan &&
                current.TryGetAttribute("writing-mode", out _))
            {
                continue;
            }

            if (!current.TryGetAttribute("writing-mode", out var writingMode) ||
                string.IsNullOrWhiteSpace(writingMode))
            {
                continue;
            }

            return writingMode.Trim().ToLowerInvariant() is "tb" or "tb-rl" or "vertical-rl" or "vertical-lr";
        }

        return false;
    }

    internal static SKTextAlign ToTextAlign(SvgTextAnchor textAnchor, bool isRightToLeft)
    {
        return textAnchor switch
        {
            SvgTextAnchor.Middle => SKTextAlign.Center,
            SvgTextAnchor.End => isRightToLeft ? SKTextAlign.Left : SKTextAlign.Right,
            _ => isRightToLeft ? SKTextAlign.Right : SKTextAlign.Left,
        };
    }

    internal static SKFontStyleSlant ToFontStyleSlant(SvgFontStyle fontStyle)
    {
        return fontStyle switch
        {
            SvgFontStyle.Oblique => SKFontStyleSlant.Oblique,
            SvgFontStyle.Italic => SKFontStyleSlant.Italic,
            _ => SKFontStyleSlant.Upright,
        };
    }

    private static void SetTypeface(SvgTextBase svgText, SKPaint skPaint)
    {
        var fontFamily = svgText.FontFamily;
        var fontWeight = ToFontStyleWeight(ResolveFontWeight(svgText, svgText.FontWeight));
        var fontWidth = ToFontStyleWidth(ResolveFontStretch(svgText, svgText.FontStretch));
        var fontStyle = ToFontStyleSlant(svgText.FontStyle);
        skPaint.Typeface = SKTypeface.FromFamilyName(fontFamily, fontWeight, fontWidth, fontStyle);
    }

    internal static void SetPaintText(SvgTextBase svgText, SKRect skBounds, SKPaint skPaint)
    {
        skPaint.LcdRenderText = true;
        skPaint.SubpixelText = true;
        skPaint.TextEncoding = SKTextEncoding.Utf16;

        var isVertical = IsVerticalWritingMode(svgText);
        skPaint.TextAlign = ToTextAlign(svgText.TextAnchor, isVertical ? false : IsRightToLeft(svgText));

        skPaint.TextSize = TransformsService.GetFontSize(svgText); //was previously: svgText.FontSize.ToDeviceValue(UnitRenderingType.Vertical, svgText, skBounds)

        SetTypeface(svgText, skPaint);
    }
}
