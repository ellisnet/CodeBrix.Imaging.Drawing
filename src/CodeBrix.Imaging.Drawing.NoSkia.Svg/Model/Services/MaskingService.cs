// Copyright (c) Wiesław Šoltés. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for details.
using System;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;

using CodeBrix.SvgParse;
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services; //Was previously: namespace Svg.Model.Services;

internal static class MaskingService
{
    internal static bool CanDraw(SvgVisualElement svgVisualElement, DrawAttributes ignoreAttributes)
    {
        return IsVisible(svgVisualElement, ignoreAttributes) &&
               IsDisplayRendered(svgVisualElement, ignoreAttributes);
    }

    internal static bool IsVisible(SvgVisualElement svgVisualElement, DrawAttributes ignoreAttributes)
    {
        return ignoreAttributes.HasFlag(DrawAttributes.Visibility) || svgVisualElement.Visible;
    }

    internal static bool IsDisplayRendered(SvgVisualElement svgVisualElement, DrawAttributes ignoreAttributes)
    {
        return ignoreAttributes.HasFlag(DrawAttributes.Display) ||
               !string.Equals(svgVisualElement.Display, "none", StringComparison.OrdinalIgnoreCase);
    }

    internal static SKRect? GetClipRect(string clip, SKRect skRectBounds)
    {
        clip = clip?.Trim();
        if (!string.IsNullOrEmpty(clip) &&
            clip.StartsWith("rect(", StringComparison.OrdinalIgnoreCase) &&
            clip.EndsWith(")", StringComparison.Ordinal))
        {
            // Four lengths or "auto", with commas or spaces between them (CSS 2, 11.1.2). Any other value is
            // invalid, so the property is left out.
            //was previously: float.Parse, which threw for anything but four numbers with commas
            var parts = clip.Substring(5, clip.Length - 6).Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var offsets = new float[4];
            if (parts.Length != offsets.Length)
            {
                return default;
            }

            for (var i = 0; i < offsets.Length; i++)
            {
                if (parts[i].Equals("auto", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!SvgService.TryParseUnit(parts[i], out var unit))
                {
                    return default;
                }

                offsets[i] = unit.ToDeviceValue(i % 2 == 0 ? UnitRenderingType.Vertical : UnitRenderingType.Horizontal, null, skRectBounds);
            }

            var skClipRect = SKRect.Create(
                skRectBounds.Left + offsets[3],
                skRectBounds.Top + offsets[0],
                skRectBounds.Width - (offsets[3] + offsets[1]),
                skRectBounds.Height - (offsets[2] + offsets[0]));
            return skClipRect;
        }
        return default;
    }
}
