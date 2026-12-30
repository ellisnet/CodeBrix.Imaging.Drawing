using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg; //Was previously: namespace Svg.Skia;

internal static class SvgSceneClipCompiler
{
    // viewport is what percentages in the user space of the clipped element refer to.
    public static ClipPath CompileClipPath(SvgClipPath svgClipPath, SKRect targetBounds, SKRect viewport, ISvgAssetLoader assetLoader)
    {
        var clipPath = new ClipPath
        {
            Clip = new ClipPath()
        };

        PopulateClipPath(svgClipPath, targetBounds, viewport, assetLoader, new HashSet<SvgClipPath>(System.Collections.Generic.ReferenceEqualityComparer.Instance), clipPath, svgClipPathClipRule: null);
        return clipPath.Clips is { Count: > 0 } || clipPath.Clip is { Clips.Count: > 0 }
            ? clipPath
            : null;
    }

    // A clip path that is used inside itself, directly or through others, is an invalid reference there
    // and does not clip; the clip paths up to it apply.
    //was previously: SvgService.HasRecursiveReference before each reference, which dropped the first
    // reference of the cycle too
    private static void PopulateClipPath(
        SvgClipPath svgClipPath,
        SKRect targetBounds,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath,
        SvgClipRule? svgClipPathClipRule)
    {
        if (!activeClipPaths.Add(svgClipPath))
        {
            return;
        }

        PopulateClipPathReference(svgClipPath, targetBounds, viewport, assetLoader, activeClipPaths, clipPath);

        var clipRule = GetSvgClipRule(svgClipPath) ?? svgClipPathClipRule;

        // In units of the bounding box the whole box is 1, so a percentage is one of 1.
        //was previously: percentages were taken of the bounding box in both units
        var contentViewport = svgClipPath.ClipPathUnits == SvgCoordinateUnits.ObjectBoundingBox
            ? SKRect.Create(0f, 0f, 1f, 1f)
            : viewport;
        PopulateClipChildren(svgClipPath.Children, contentViewport, assetLoader, activeClipPaths, clipPath, clipRule);
        activeClipPaths.Remove(svgClipPath);

        var transform = SKMatrix.CreateIdentity();
        if (svgClipPath.ClipPathUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            transform = transform.PostConcat(SKMatrix.CreateScale(targetBounds.Width, targetBounds.Height));
            transform = transform.PostConcat(SKMatrix.CreateTranslation(targetBounds.Left, targetBounds.Top));
        }

        transform = transform.PostConcat(TransformsService.ToMatrix(svgClipPath.Transforms));
        clipPath.Transform = transform;

        if (clipPath.Clips is { Count: 0 })
        {
            clipPath.Clips.Add(new PathClip
            {
                Path = new SKPath(),
                Transform = SKMatrix.CreateIdentity()
            });
        }
    }

    private static void PopulateClipPathReference(
        SvgClipPath svgClipPath,
        SKRect targetBounds,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath)
    {
        if (clipPath.Clip is null)
        {
            clipPath.Clip = new ClipPath();
        }

        var referencedClipPath = SvgService.GetReference<SvgClipPath>(svgClipPath, svgClipPath.GetUri("clip-path"));
        if (referencedClipPath?.Children is null || activeClipPaths.Contains(referencedClipPath))
        {
            return;
        }

        PopulateClipPath(referencedClipPath, targetBounds, viewport, assetLoader, activeClipPaths, clipPath.Clip, svgClipPathClipRule: null);

        var transform = SKMatrix.CreateIdentity();
        if (referencedClipPath.ClipPathUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            transform = transform.PostConcat(SKMatrix.CreateScale(targetBounds.Width, targetBounds.Height));
            transform = transform.PostConcat(SKMatrix.CreateTranslation(targetBounds.Left, targetBounds.Top));
        }

        transform = transform.PostConcat(TransformsService.ToMatrix(referencedClipPath.Transforms));
        clipPath.Clip.Transform = transform;
    }

    private static void PopulateClipChildren(
        SvgElementCollection children,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath,
        SvgClipRule? svgClipPathClipRule)
    {
        foreach (var child in children)
        {
            if (child is not SvgVisualElement visualChild ||
                !(visualChild is SvgText
                    ? MaskingService.IsDisplayRendered(visualChild, DrawAttributes.None) // its parts may be visible
                    : MaskingService.CanDraw(visualChild, DrawAttributes.None)))
            {
                continue;
            }

            PopulateVisualClip(visualChild, viewport, assetLoader, activeClipPaths, clipPath, svgClipPathClipRule);
        }
    }

    private static void PopulateVisualClip(
        SvgVisualElement visualElement,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath,
        SvgClipRule? svgClipPathClipRule)
    {
        switch (visualElement)
        {
            case SvgPath svgPath:
                AddVisualPathClip(svgPath, svgPath.PathData?.ToPath(ToFillRule(svgPath, svgClipPathClipRule)), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgRectangle svgRectangle:
                AddVisualPathClip(svgRectangle, svgRectangle.ToPath(ToFillRule(svgRectangle, svgClipPathClipRule), viewport), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgCircle svgCircle:
                AddVisualPathClip(svgCircle, svgCircle.ToPath(ToFillRule(svgCircle, svgClipPathClipRule), viewport), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgEllipse svgEllipse:
                AddVisualPathClip(svgEllipse, svgEllipse.ToPath(ToFillRule(svgEllipse, svgClipPathClipRule), viewport), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgLine svgLine:
                AddVisualPathClip(svgLine, svgLine.ToPath(ToFillRule(svgLine, svgClipPathClipRule), viewport), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgPolyline svgPolyline:
                AddVisualPathClip(svgPolyline, svgPolyline.Points?.ToPath(ToFillRule(svgPolyline, svgClipPathClipRule), false, viewport), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgPolygon svgPolygon:
                AddVisualPathClip(svgPolygon, svgPolygon.Points?.ToPath(ToFillRule(svgPolygon, svgClipPathClipRule), true, viewport), viewport, assetLoader, activeClipPaths, clipPath);
                break;
            case SvgUse svgUse:
                PopulateUseClip(svgUse, viewport, assetLoader, activeClipPaths, clipPath, svgClipPathClipRule);
                break;
            case SvgText svgText:
                AddTextClip(svgText, viewport, assetLoader, activeClipPaths, clipPath);
                break;
        }
    }

    private static void AddVisualPathClip(
        SvgVisualElement visualElement,
        SKPath path,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath)
    {
        if (path is null)
        {
            return;
        }

        var pathClip = new PathClip
        {
            Path = path,
            Transform = TransformsService.ToMatrix(visualElement.Transforms),
            Clip = new ClipPath
            {
                Clip = new ClipPath()
            }
        };

        clipPath.Clips?.Add(pathClip);
        PopulateNestedClipPath(visualElement, path.Bounds, viewport, assetLoader, activeClipPaths, pathClip.Clip!);
    }

    private static void PopulateUseClip(
        SvgUse svgUse,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath,
        SvgClipRule? svgClipPathClipRule)
    {
        if (SvgService.HasRecursiveReference(svgUse, static e => e.ReferencedElement, new HashSet<Uri>()))
        {
            return;
        }

        var referencedVisualElement = SvgService.GetReference<SvgVisualElement>(svgUse, svgUse.ReferencedElement);
        if (referencedVisualElement is null ||
            referencedVisualElement is SvgSymbol ||
            !MaskingService.CanDraw(referencedVisualElement, DrawAttributes.None))
        {
            return;
        }

        var previousClipCount = clipPath.Clips?.Count ?? 0;
        PopulateVisualClip(referencedVisualElement, viewport, assetLoader, activeClipPaths, clipPath, svgClipPathClipRule);
        if (clipPath.Clips is { Count: > 0 } clips && clips.Count > previousClipCount)
        {
            // The use element moves what it refers to, by its transform and its x and y.
            //was previously: a use element in a clip path clipped as if it had neither
            var useTransform = TransformsService.ToMatrix(svgUse.Transforms).PreConcat(SKMatrix.CreateTranslation(
                svgUse.X.ToDeviceValue(UnitRenderingType.Horizontal, svgUse, viewport),
                svgUse.Y.ToDeviceValue(UnitRenderingType.Vertical, svgUse, viewport)));
            var lastPathClip = clips[clips.Count - 1];
            var bounds = lastPathClip.Path?.Bounds ?? SKRect.Empty;
            for (var i = previousClipCount; i < clips.Count; i++)
            {
                clips[i].Transform = useTransform.PreConcat(clips[i].Transform ?? SKMatrix.CreateIdentity());
            }

            if (lastPathClip.Clip is { } lastClip)
            {
                PopulateNestedClipPath(svgUse, bounds, viewport, assetLoader, activeClipPaths, lastClip); //was previously: with the bounds of the clipped element
            }
        }
    }

    private static void AddTextClip(
        SvgText svgText,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath)
    {
        var path = SvgSceneTextCompiler.CreateClipPath(svgText, viewport, assetLoader);
        if (path is null || path.IsEmpty)
        {
            return;
        }

        var pathClip = new PathClip
        {
            Path = path,
            Transform = TransformsService.ToMatrix(svgText.Transforms),
            Clip = new ClipPath
            {
                Clip = new ClipPath()
            }
        };

        clipPath.Clips?.Add(pathClip);
        PopulateNestedClipPath(svgText, path.Bounds, viewport, assetLoader, activeClipPaths, pathClip.Clip!);
    }

    private static void PopulateNestedClipPath(
        SvgVisualElement visualElement,
        SKRect targetBounds,
        SKRect viewport,
        ISvgAssetLoader assetLoader,
        HashSet<SvgClipPath> activeClipPaths,
        ClipPath clipPath)
    {
        if (visualElement.ClipPath is null)
        {
            return;
        }

        var referencedClipPath = SvgService.GetReference<SvgClipPath>(visualElement, visualElement.ClipPath);
        if (referencedClipPath?.Children is null || activeClipPaths.Contains(referencedClipPath))
        {
            return;
        }

        PopulateClipPath(referencedClipPath, targetBounds, viewport, assetLoader, activeClipPaths, clipPath, svgClipPathClipRule: null);
    }

    private static SvgFillRule ToFillRule(SvgVisualElement visualElement, SvgClipRule? svgClipPathClipRule)
    {
        var svgClipRule = svgClipPathClipRule ?? visualElement.ClipRule;
        return svgClipRule == SvgClipRule.EvenOdd
            ? SvgFillRule.EvenOdd
            : SvgFillRule.NonZero;
    }

    private static SvgClipRule? GetSvgClipRule(SvgClipPath svgClipPath)
    {
        if (!SvgService.TryGetAttribute(svgClipPath, "clip-rule", out var clipRuleString))
        {
            return null;
        }

        return clipRuleString switch
        {
            "nonzero" => SvgClipRule.NonZero,
            "evenodd" => SvgClipRule.EvenOdd,
            "inherit" => SvgClipRule.Inherit,
            _ => null
        };
    }
}
