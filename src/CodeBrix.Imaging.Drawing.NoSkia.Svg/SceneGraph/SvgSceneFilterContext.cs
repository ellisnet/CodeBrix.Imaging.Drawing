// Copyright (c) Wiesław Šoltés. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for details.

using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.SvgParse;
using CodeBrix.SvgParse.FilterEffects;
using CodeBrix.SvgParse.Primitives;
using CodeBrix.SvgParse.Transforms;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg; //Was previously: namespace Svg.Skia;

internal sealed class SvgSceneFilterContext
{
    private static readonly char[] s_colorMatrixSplitChars = { ' ', '\t', '\n', '\r', ',' };

    private const string SourceGraphic = "SourceGraphic";

    private const string SourceAlpha = "SourceAlpha";

    private const string BackgroundImage = "BackgroundImage";

    private const string BackgroundAlpha = "BackgroundAlpha";

    private const string FillPaint = "FillPaint";

    private const string StrokePaint = "StrokePaint";

    private static SvgFuncA s_identitySvgFuncA = new()
    {
        Type = SvgComponentTransferType.Identity,
        TableValues = new SvgNumberCollection()
    };

    private static SvgFuncR s_identitySvgFuncR = new()
    {
        Type = SvgComponentTransferType.Identity,
        TableValues = new SvgNumberCollection()
    };

    private static SvgFuncG s_identitySvgFuncG = new()
    {
        Type = SvgComponentTransferType.Identity,
        TableValues = new SvgNumberCollection()
    };

    private static SvgFuncB s_identitySvgFuncB = new()
    {
        Type = SvgComponentTransferType.Identity,
        TableValues = new SvgNumberCollection()
    };

    private readonly SvgElement _svgVisualElement;
    private readonly SKRect _skBounds;
    private readonly SKRect _skViewport;
    private readonly SvgSceneDocument _sceneDocument;
    private readonly ISvgSceneFilterSource _filterSource;
    private readonly ISvgAssetLoader _assetLoader;
    private readonly HashSet<Uri> _references;
    private SKRect _skFilterRegion;
    private SvgCoordinateUnits _filterUnits;
    private SvgCoordinateUnits _primitiveUnits;
    private readonly List<SvgSceneFilterPrimitiveContext> _primitives;
    private readonly Dictionary<string, SvgSceneFilterResult> _results;
    private SvgSceneFilterResult _lastResult;
    private readonly Dictionary<SKImageFilter, SKRect> _regions;
    private bool _useTransparentBlackResult;

    public bool IsValid { get; private set; }

    public SKRect? FilterClip { get; private set; }

    public SKPaint FilterPaint { get; private set; }

    public SvgSceneFilterContext(SvgSceneDocument sceneDocument, SvgElement svgVisualElement, SKRect skBounds, SKRect skViewport, ISvgSceneFilterSource filterSource, ISvgAssetLoader assetLoader, HashSet<Uri> references)
    {
        _sceneDocument = sceneDocument;
        _svgVisualElement = svgVisualElement;
        _skBounds = skBounds;
        _skViewport = skViewport;
        _filterSource = filterSource;
        _assetLoader = assetLoader;
        _references = references;

        _primitives = new();
        _results = new();
        _regions = new();

        FilterPaint = Initialize() ? CreateFilterPaint() : default;
    }

    private bool Initialize()
    {
        var filter = SvgService.GetFilterUri(_svgVisualElement);
        if (filter is null || FilterEffectsService.IsNone(filter))
        {
            IsValid = true;
            FilterClip = default;
            return false;
        }

        var svgReferencedFilters = GetLinkedFilter(_svgVisualElement, new HashSet<Uri>());
        if (svgReferencedFilters is null || svgReferencedFilters.Count <= 0)
        {
            IsValid = false;
            FilterClip = default;
            return false;
        }

        var svgFirstFilter = svgReferencedFilters[0];

        SvgFilter firstChildren = default;
        SvgFilter firstX = default;
        SvgFilter firstY = default;
        SvgFilter firstWidth = default;
        SvgFilter firstHeight = default;
        SvgFilter firstFilterUnits = default;
        SvgFilter firstPrimitiveUnits = default;

        foreach (var p in svgReferencedFilters)
        {
            if (firstChildren is null && p.Children.Count > 0)
            {
                firstChildren = p;
            }

            if (firstX is null && SvgService.TryGetAttribute(p, "x", out _))
            {
                firstX = p;
            }

            if (firstY is null && SvgService.TryGetAttribute(p, "y", out _))
            {
                firstY = p;
            }

            if (firstWidth is null && SvgService.TryGetAttribute(p, "width", out _))
            {
                firstWidth = p;
            }

            if (firstHeight is null && SvgService.TryGetAttribute(p, "height", out _))
            {
                firstHeight = p;
            }

            if (firstFilterUnits is null && SvgService.TryGetAttribute(p, "filterUnits", out _))
            {
                firstFilterUnits = p;
            }

            if (firstPrimitiveUnits is null && SvgService.TryGetAttribute(p, "primitiveUnits", out _))
            {
                firstPrimitiveUnits = p;
            }
        }

        var xUnit = firstX?.X ?? new SvgUnit(SvgUnitType.Percentage, -10f);
        var yUnit = firstY?.Y ?? new SvgUnit(SvgUnitType.Percentage, -10f);
        var widthUnit = firstWidth?.Width ?? new SvgUnit(SvgUnitType.Percentage, 120f);
        var heightUnit = firstHeight?.Height ?? new SvgUnit(SvgUnitType.Percentage, 120f);
        var filterUnits = firstFilterUnits?.FilterUnits ?? SvgCoordinateUnits.ObjectBoundingBox;
        _filterUnits = filterUnits;
        _primitiveUnits = firstPrimitiveUnits?.PrimitiveUnits ?? SvgCoordinateUnits.UserSpaceOnUse;

        var skFilterRegion = TransformsService.CalculateRect(xUnit, yUnit, widthUnit, heightUnit, filterUnits, _skBounds, _skViewport, svgFirstFilter);
        if (skFilterRegion is null)
        {
            IsValid = false;
            FilterClip = default;
            return false;
        }

        _skFilterRegion = skFilterRegion.Value;

        if (firstChildren is null)
        {
            _useTransparentBlackResult = true;
            return true;
        }

        foreach (var child in firstChildren.Children)
        {
            if (child is not SvgFilterPrimitive svgFilterPrimitive)
            {
                continue;
            }

            var primitiveContext = new SvgSceneFilterPrimitiveContext(svgFilterPrimitive);

            if (SvgService.TryGetAttribute(svgFilterPrimitive, "x", out var xChildString) &&
                SvgService.TryParseUnit(xChildString, out var x))
            {
                //was previously: new SvgUnitConverter().ConvertFromString(xChildString), which threw for an invalid value
                primitiveContext.IsXValid = true;
                primitiveContext.X = x;
            }
            else
            {
                primitiveContext.X = new SvgUnit(SvgUnitType.Percentage, 0);
            }

            if (SvgService.TryGetAttribute(svgFilterPrimitive, "y", out var yChildString) &&
                SvgService.TryParseUnit(yChildString, out var y))
            {
                //was previously: new SvgUnitConverter().ConvertFromString(yChildString), which threw for an invalid value
                primitiveContext.IsYValid = true;
                primitiveContext.Y = y;
            }
            else
            {
                primitiveContext.Y = new SvgUnit(SvgUnitType.Percentage, 0);
            }

            if (SvgService.TryGetAttribute(svgFilterPrimitive, "width", out var widthChildString) &&
                SvgService.TryParseUnit(widthChildString, out var width))
            {
                //was previously: new SvgUnitConverter().ConvertFromString(widthChildString), which threw for an invalid value
                primitiveContext.IsWidthValid = true;
                primitiveContext.Width = width;
            }
            else
            {
                primitiveContext.Width = new SvgUnit(SvgUnitType.Percentage, 100);
            }

            if (SvgService.TryGetAttribute(svgFilterPrimitive, "height", out var heightChildString) &&
                SvgService.TryParseUnit(heightChildString, out var height))
            {
                //was previously: new SvgUnitConverter().ConvertFromString(heightChildString), which threw for an invalid value
                primitiveContext.IsHeightValid = true;
                primitiveContext.Height = height;
            }
            else
            {
                primitiveContext.Height = new SvgUnit(SvgUnitType.Percentage, 100);
            }

            var boundaries = TransformsService.CalculateRect(
                primitiveContext.X,
                primitiveContext.Y,
                primitiveContext.Width,
                primitiveContext.Height,
                _primitiveUnits,
                _skBounds,
                _skViewport,
                primitiveContext.FilterPrimitive);

            if (boundaries is null)
            {
                continue;
            }

            primitiveContext.Boundaries = boundaries.Value;

            _primitives.Add(primitiveContext);
        }

        return true;
    }

    private SKPaint CreateFilterPaint()
    {
        if (_useTransparentBlackResult)
        {
            var skPaint = new SKPaint
            {
                Style = SKPaintStyle.StrokeAndFill,
                ImageFilter = GetTransparentBlackImage()
            };
            IsValid = true;
            FilterClip = _skFilterRegion;
            return skPaint;
        }

        var i = 0;
        var isLastInError = false;

        foreach (var primitive in _primitives)
        {
            CreateFilterPrimitiveFilter(primitive, i == 0);

            // A primitive in error gives transparent black, which the next one reads like any other
            // result (Filter Effects 1, 9). Without it the next primitive got no input at all, and
            // Skia reads the unfiltered element for a missing input.
            //was previously: the result stayed null
            isLastInError = _lastResult is null;
            if (isLastInError)
            {
                var transparentBlack = GetTransparentBlackImage();
                _lastResult = GetFilterResult(primitive.FilterPrimitive, transparentBlack, SvgColorInterpolation.SRGB);
                _regions[transparentBlack] = _skFilterRegion;
            }

            i++;
        }

        // An error in the last primitive leaves nothing to draw, and nothing to point at.
        if (_lastResult is { } && !isLastInError)
        {
            var filter = _lastResult.Filter;
            if (_lastResult.ColorSpace != SvgColorInterpolation.SRGB)
            {
                filter = ApplyColourInterpolation(_lastResult, SvgColorInterpolation.SRGB);
            }

            var skPaint = new SKPaint
            {
                Style = SKPaintStyle.StrokeAndFill,
                ImageFilter = filter
            };
            IsValid = true;
            FilterClip = _skFilterRegion;
            return skPaint;
        }

        IsValid = false;
        FilterClip = default;
        return default;
    }

    private bool TryInitializeTransparentBlackFilterRegion(SvgFilter filter)
    {
        var xUnit = filter?.X ?? new SvgUnit(SvgUnitType.Percentage, -10f);
        var yUnit = filter?.Y ?? new SvgUnit(SvgUnitType.Percentage, -10f);
        var widthUnit = filter?.Width ?? new SvgUnit(SvgUnitType.Percentage, 120f);
        var heightUnit = filter?.Height ?? new SvgUnit(SvgUnitType.Percentage, 120f);
        var filterUnits = filter?.FilterUnits ?? SvgCoordinateUnits.ObjectBoundingBox;
        _filterUnits = filterUnits;
        _primitiveUnits = filter?.PrimitiveUnits ?? SvgCoordinateUnits.UserSpaceOnUse;

        SvgElement owner = (SvgElement)filter ?? _svgVisualElement;

        var skFilterRegion = TransformsService.CalculateRect(
            xUnit,
            yUnit,
            widthUnit,
            heightUnit,
            filterUnits,
            _skBounds,
            _skViewport,
            owner);

        if (skFilterRegion is null)
        {
            IsValid = false;
            FilterClip = default;
            return false;
        }

        _skFilterRegion = skFilterRegion.Value;
        _useTransparentBlackResult = true;
        return true;
    }

    private void CreateFilterPrimitiveFilter(SvgSceneFilterPrimitiveContext primitiveContext, bool isFirst)
    {
        ;
        var svgFilterPrimitive = primitiveContext.FilterPrimitive;
        var colorInterpolationFilters = GetColorInterpolationFilters(svgFilterPrimitive);

        switch (svgFilterPrimitive)
        {
            case SvgBlend svgBlend:
                {
                    var input1Key = svgBlend.Input;
                    var input1FilterResult = GetInputFilter(input1Key, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var input2Key = svgBlend.Input2;
                    var input2FilterResult = GetInputFilter(input2Key, colorInterpolationFilters, _skFilterRegion, false);
                    if (input2FilterResult is null)
                    {
                        break;
                    }

                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, input1FilterResult, input2FilterResult, input1Key, input2Key);
                    var skCropRect = skFilterPrimitiveRegion;
                    var background = ApplyColourInterpolation(input2FilterResult, colorInterpolationFilters)!;
                    var foreground = ApplyColourInterpolation(input1FilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateBlend(svgBlend, background, foreground, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgColorMatrix SvgColorMatrix:
                {
                    var inputKey = SvgColorMatrix.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateColorMatrix(SvgColorMatrix, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgComponentTransfer svgComponentTransfer:
                {
                    var inputKey = svgComponentTransfer.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateComponentTransfer(svgComponentTransfer, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgComposite svgComposite:
                {
                    var input1Key = svgComposite.Input;
                    var input1FilterResult = GetInputFilter(input1Key, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var input2Key = svgComposite.Input2;
                    var input2FilterResult = GetInputFilter(input2Key, colorInterpolationFilters, _skFilterRegion, false);
                    if (input2FilterResult is null)
                    {
                        break;
                    }

                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, input1FilterResult, input2FilterResult, input1Key, input2Key);
                    var skCropRect = skFilterPrimitiveRegion;
                    var background = ApplyColourInterpolation(input2FilterResult, colorInterpolationFilters)!;
                    var foreground = ApplyColourInterpolation(input1FilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateComposite(svgComposite, background, foreground, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgConvolveMatrix svgConvolveMatrix:
                {
                    var inputKey = svgConvolveMatrix.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateConvolveMatrix(svgConvolveMatrix, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgDiffuseLighting svgDiffuseLighting:
                {
                    var inputKey = svgDiffuseLighting.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateDiffuseLighting(svgDiffuseLighting, _svgVisualElement, colorInterpolationFilters, input, skCropRect); //was previously: CreateDiffuseLighting(svgDiffuseLighting, _svgVisualElement, input, skCropRect)
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgDisplacementMap svgDisplacementMap:
                {
                    var input1Key = svgDisplacementMap.Input;
                    var input1FilterResult = GetInputFilter(input1Key, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var input2Key = svgDisplacementMap.Input2;
                    var input2FilterResult = GetInputFilter(input2Key, colorInterpolationFilters, _skFilterRegion, false);
                    if (input2FilterResult is null)
                    {
                        break;
                    }

                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, input1FilterResult, input2FilterResult, input1Key, input2Key);
                    var skCropRect = skFilterPrimitiveRegion;
                    var displacement = ApplyColourInterpolation(input2FilterResult, colorInterpolationFilters)!;
                    var input = ApplyColourInterpolation(input1FilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateDisplacementMap(svgDisplacementMap, displacement, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgFlood svgFlood:
                {
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, null);
                    var skCropRect = skFilterPrimitiveRegion;
                    var skImageFilter = CreateFlood(svgFlood, _svgVisualElement, null, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, SvgColorInterpolation.SRGB);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgGaussianBlur svgGaussianBlur:
                {
                    var inputKey = svgGaussianBlur.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateBlur(svgGaussianBlur, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case CodeBrix.SvgParse.FilterEffects.SvgImage svgImage:
                {
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, null);
                    var skCropRect = skFilterPrimitiveRegion;
                    var skImageFilter = CreateImage(svgImage, _assetLoader, _references, skFilterPrimitiveRegion, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, SvgColorInterpolation.SRGB);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgMerge svgMerge:
                {
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, null);
                    var skCropRect = skFilterPrimitiveRegion;
                    var skImageFilter = CreateMerge(svgMerge, colorInterpolationFilters, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgMorphology svgMorphology:
                {
                    var inputKey = svgMorphology.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateMorphology(svgMorphology, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgOffset svgOffset:
                {
                    var inputKey = svgOffset.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = inputFilterResult?.Filter;
                    var skImageFilter = CreateOffset(svgOffset, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, inputFilterResult?.ColorSpace ?? colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgSpecularLighting svgSpecularLighting:
                {
                    var inputKey = svgSpecularLighting.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, inputFilterResult);
                    var skCropRect = skFilterPrimitiveRegion;
                    var input = ApplyColourInterpolation(inputFilterResult, colorInterpolationFilters);
                    var skImageFilter = CreateSpecularLighting(svgSpecularLighting, _svgVisualElement, colorInterpolationFilters, input, skCropRect); //was previously: CreateSpecularLighting(svgSpecularLighting, _svgVisualElement, input, skCropRect)
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgTile svgTile:
                {
                    var inputKey = svgTile.Input;
                    var inputFilterResult = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, isFirst);

                    if (inputFilterResult is null)
                    {
                        break;
                    }

                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, null);
                    // The filter region cuts every intermediate picture (SVG 1.1, 15.7.3): of an input
                    // that lies outside there is nothing to repeat.
                    //was previously: the whole region of the input was repeated
                    var tileBounds = _skFilterRegion;
                    if (_regions.TryGetValue(inputFilterResult.Filter, out var inputRegion) &&
                        !TryIntersect(inputRegion, _skFilterRegion, out tileBounds))
                    {
                        _lastResult = null;
                        break;
                    }

                    var cropBounds = skFilterPrimitiveRegion;
                    var skCropRect = cropBounds;
                    var input = inputFilterResult.Filter;
                    var skImageFilter = CreateTile(svgTile, tileBounds, skFilterPrimitiveRegion, input, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, inputFilterResult?.ColorSpace ?? colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
            case SvgTurbulence svgTurbulence:
                {
                    var skFilterPrimitiveRegion = GetFilterPrimitiveRegion(primitiveContext, null);
                    var skCropRect = skFilterPrimitiveRegion;
                    var skImageFilter = CreateTurbulence(svgTurbulence, skCropRect);
                    _lastResult = GetFilterResult(svgFilterPrimitive, skImageFilter, colorInterpolationFilters);
                    if (skImageFilter is { })
                    {
                        _regions[skImageFilter] = skFilterPrimitiveRegion;
                    }

                    break;
                }
        }
    }

    private SKRect GetFilterPrimitiveRegion(SvgSceneFilterPrimitiveContext primitiveContext, SvgSceneFilterResult inputFilterResult)
    {
        var defaultSubregion = SKRect.Empty;

        if (inputFilterResult is null || IsStandardInput(inputFilterResult))
        {
            defaultSubregion = _skFilterRegion;
        }
        else
        {
            defaultSubregion = _regions[inputFilterResult.Filter];
        }

        var skFilterPrimitiveRegion = SKRect.Create(
            primitiveContext.IsXValid ? primitiveContext.Boundaries.Left : defaultSubregion.Left,
            primitiveContext.IsYValid ? primitiveContext.Boundaries.Top : defaultSubregion.Top,
            primitiveContext.IsWidthValid ? primitiveContext.Boundaries.Width : defaultSubregion.Width,
            primitiveContext.IsHeightValid ? primitiveContext.Boundaries.Height : defaultSubregion.Height);

        return skFilterPrimitiveRegion;
    }

    private SKRect GetFilterPrimitiveRegion(SvgSceneFilterPrimitiveContext primitiveContext, SvgSceneFilterResult input1FilterResult, SvgSceneFilterResult input2FilterResult, string input1Key, string input2Key)
    {
        var defaultSubregion = SKRect.Empty;

        if (IsStandardInput(input1FilterResult) || IsStandardInput(input2FilterResult))
        {
            defaultSubregion = _skFilterRegion;
        }
        else
        {
            defaultSubregion = SKRect.Union(
                input1FilterResult is null ? SKRect.Empty : _regions[input1FilterResult.Filter],
                _regions[input2FilterResult.Filter]);
        }

        var skFilterPrimitiveRegion = SKRect.Create(
            primitiveContext.IsXValid ? primitiveContext.Boundaries.Left : defaultSubregion.Left,
            primitiveContext.IsYValid ? primitiveContext.Boundaries.Top : defaultSubregion.Top,
            primitiveContext.IsWidthValid ? primitiveContext.Boundaries.Width : defaultSubregion.Width,
            primitiveContext.IsHeightValid ? primitiveContext.Boundaries.Height : defaultSubregion.Height);

        return skFilterPrimitiveRegion;
    }

    private static SvgColorInterpolation GetColorInterpolationFilters(SvgFilterPrimitive svgFilterPrimitive)
    {
        return svgFilterPrimitive.ColorInterpolationFilters switch
        {
            // SVG filter primitives default color-interpolation-filters to linearRGB.
            SvgColorInterpolation.Auto => SvgColorInterpolation.LinearRGB,
            SvgColorInterpolation.SRGB => SvgColorInterpolation.SRGB,
            SvgColorInterpolation.LinearRGB => SvgColorInterpolation.LinearRGB,
            _ => SvgColorInterpolation.LinearRGB,
        };
    }

    private SKImageFilter GetGraphic(SKPicture skPicture, SKRect cullRect)
    {
        var skImageFilter = SKImageFilter.CreatePicture(skPicture, cullRect);
        return skImageFilter;
    }

    private SKImageFilter GetAlpha(SKPicture skPicture, SKRect cullRect)
    {
        var skImageFilterGraphic = GetGraphic(skPicture, cullRect);

        var matrix = new float[20]
        {
            0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 1f, 0f
        };

        var skColorFilter = SKColorFilter.CreateColorMatrix(matrix);
        var skImageFilter = SKImageFilter.CreateColorFilter(skColorFilter, skImageFilterGraphic);

        return skImageFilter;
    }

    private SKImageFilter GetPaint(SKPaint skPaint, SKRect cropRect)
    {
        var skImageFilter = SKImageFilter.CreatePaint(skPaint, cropRect);
        return skImageFilter;
    }

    private SKImageFilter GetTransparentBlackImage()
    {
        var recorder = new SKPictureRecorder();
        recorder.BeginRecording(_skFilterRegion);
        var picture = recorder.EndRecording();
        return SKImageFilter.CreatePicture(picture, _skFilterRegion);
    }

    private SKImageFilter GetTransparentBlackAlpha()
    {
        var recorder = new SKPictureRecorder();
        recorder.BeginRecording(_skFilterRegion);
        var picture = recorder.EndRecording();
        var skImageFilterGraphic = SKImageFilter.CreatePicture(picture, _skFilterRegion);

        var matrix = new float[20]
        {
            0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 0f, 0f,
            0f, 0f, 0f, 1f, 0f
        };

        var skColorFilter = SKColorFilter.CreateColorMatrix(matrix);
        var skImageFilter = SKImageFilter.CreateColorFilter(skColorFilter, skImageFilterGraphic);
        return skImageFilter;
    }

    private SvgSceneFilterResult GetInputFilter(string inputKey, SvgColorInterpolation dstColorSpace, SKRect cullRect, bool isFirst)
    {
        // Without a value, and with a name no earlier primitive has as its result, a primitive reads the
        // result before it, the first one the source graphic (SVG 1.1, 15.7.2).
        //was previously: only isFirst was looked at, so the second input of a first primitive was
        // missing, and an unknown name gave no input
        if (string.IsNullOrWhiteSpace(inputKey) || !IsKnownInput(inputKey))
        {
            if (!isFirst && _lastResult is { })
            {
                return _lastResult;
            }

            if (_results.ContainsKey(SourceGraphic))
            {
                return _results[SourceGraphic];
            }

            var skPicture = _filterSource.SourceGraphic(cullRect);
            if (skPicture is { })
            {
                var skImageFilter = GetGraphic(skPicture, cullRect);
                if (skImageFilter is { })
                {
                    var srcColorSpace = SvgColorInterpolation.SRGB;
                    _results[SourceGraphic] = new SvgSceneFilterResult(SourceGraphic, skImageFilter, srcColorSpace);
                    return _results[SourceGraphic];
                }
            }
            return default;
        }

        if (_results.ContainsKey(inputKey!))
        {
            return _results[inputKey!];
        }

        switch (inputKey)
        {
            case SourceGraphic:
                {
                    var skPicture = _filterSource.SourceGraphic(cullRect);
                    if (skPicture is { })
                    {
                        var skImageFilter = GetGraphic(skPicture, cullRect);
                        if (skImageFilter is { })
                        {
                            var srcColorSpace = SvgColorInterpolation.SRGB;
                            _results[SourceGraphic] = new SvgSceneFilterResult(SourceGraphic, skImageFilter, srcColorSpace);
                            return _results[SourceGraphic];
                        }
                    }

                    break;
                }
            case SourceAlpha:
                {
                    var skPicture = _filterSource.SourceGraphic(cullRect);
                    if (skPicture is { })
                    {
                        var skImageFilter = GetAlpha(skPicture, cullRect);
                        if (skImageFilter is { })
                        {
                            var srcColorSpace = SvgColorInterpolation.SRGB;
                            _results[SourceAlpha] = new SvgSceneFilterResult(SourceAlpha, skImageFilter, srcColorSpace);
                            return _results[SourceAlpha];
                        }
                    }

                    break;
                }
            case BackgroundImage:
                {
                    if (_filterUnits == SvgCoordinateUnits.ObjectBoundingBox)
                    {
                        var skImageFilter = GetTransparentBlackImage();
                        var srcColorSpace = SvgColorInterpolation.SRGB;
                        _results[BackgroundImage] = new SvgSceneFilterResult(BackgroundImage, skImageFilter, srcColorSpace);
                        return _results[BackgroundImage];
                    }

                    var skPicture = _filterSource.BackgroundImage(cullRect);
                    if (skPicture is { })
                    {
                        var skImageFilter = GetGraphic(skPicture, cullRect);
                        if (skImageFilter is { })
                        {
                            var srcColorSpace = SvgColorInterpolation.SRGB;
                            _results[BackgroundImage] = new SvgSceneFilterResult(BackgroundImage, skImageFilter, srcColorSpace);
                            return _results[BackgroundImage];
                        }
                    }
                    else
                    {
                        var skImageFilter = GetTransparentBlackImage();
                        var srcColorSpace = SvgColorInterpolation.SRGB;
                        _results[BackgroundImage] = new SvgSceneFilterResult(BackgroundImage, skImageFilter, srcColorSpace);
                        return _results[BackgroundImage];
                    }

                    break;
                }
            case BackgroundAlpha:
                {
                    if (_filterUnits == SvgCoordinateUnits.ObjectBoundingBox)
                    {
                        var skImageFilter = GetTransparentBlackAlpha();
                        var srcColorSpace = SvgColorInterpolation.SRGB;
                        _results[BackgroundAlpha] = new SvgSceneFilterResult(BackgroundAlpha, skImageFilter, srcColorSpace);
                        return _results[BackgroundAlpha];
                    }

                    var skPicture = _filterSource.BackgroundImage(cullRect);
                    if (skPicture is { })
                    {
                        var skImageFilter = GetAlpha(skPicture, cullRect);
                        if (skImageFilter is { })
                        {
                            var srcColorSpace = SvgColorInterpolation.SRGB;
                            _results[BackgroundAlpha] = new SvgSceneFilterResult(BackgroundAlpha, skImageFilter, srcColorSpace);
                            return _results[BackgroundAlpha];
                        }
                    }
                    else
                    {
                        var skImageFilter = GetTransparentBlackAlpha();
                        var srcColorSpace = SvgColorInterpolation.SRGB;
                        _results[BackgroundAlpha] = new SvgSceneFilterResult(BackgroundAlpha, skImageFilter, srcColorSpace);
                        return _results[BackgroundAlpha];
                    }

                    break;
                }
            case FillPaint:
                {
                    var skPicture = _filterSource.FillPaint(cullRect);
                    if (skPicture is { })
                    {
                        // The paint covers the whole region (SVG 1.1, 15.7.2: conceptually infinite extent).
                        //was previously: the shape in this paint, over the alpha of the source graphic
                        var skImageFilter = GetGraphic(skPicture, cullRect);
                        if (skImageFilter is { })
                        {
                            var srcColorSpace = SvgColorInterpolation.SRGB;
                            _results[FillPaint] = new SvgSceneFilterResult(FillPaint, skImageFilter, srcColorSpace);
                            return _results[FillPaint];
                        }
                    }

                    break;
                }
            case StrokePaint:
                {
                    var skPicture = _filterSource.StrokePaint(cullRect);
                    if (skPicture is { })
                    {
                        // The paint covers the whole region (SVG 1.1, 15.7.2: conceptually infinite extent).
                        //was previously: the shape in this paint, over the alpha of the source graphic
                        var skImageFilter = GetGraphic(skPicture, cullRect);
                        if (skImageFilter is { })
                        {
                            var srcColorSpace = SvgColorInterpolation.SRGB;
                            _results[StrokePaint] = new SvgSceneFilterResult(StrokePaint, skImageFilter, srcColorSpace);
                            return _results[StrokePaint];
                        }
                    }

                    break;
                }
        }

        return default;
    }

    private SvgSceneFilterResult GetFilterResult(SvgFilterPrimitive svgFilterPrimitive, SKImageFilter skImageFilter, SvgColorInterpolation colorSpace)
    {
        if (skImageFilter is { })
        {
            var key = svgFilterPrimitive.Result;
            var result = new SvgSceneFilterResult(key, skImageFilter, colorSpace);
            if (!string.IsNullOrWhiteSpace(key))
            {
                _results[key] = result;
            }
            return result;
        }
        return default;
    }

    private List<SvgFilter> GetLinkedFilter(SvgElement svgVisualElement, HashSet<Uri> uris)
    {
        var currentFilter = SvgService.GetReference<SvgFilter>(svgVisualElement, SvgService.GetFilterUri(svgVisualElement));
        if (currentFilter is null)
        {
            return default;
        }

        var svgFilters = new List<SvgFilter>();
        do
        {
            if (currentFilter is { })
            {
                svgFilters.Add(currentFilter);
                if (SvgService.HasRecursiveReference(currentFilter, (e) => e.Href, uris))
                {
                    return svgFilters;
                }
                currentFilter = SvgService.GetReference<SvgFilter>(currentFilter, currentFilter.Href);
            }
        } while (currentFilter is { });

        return svgFilters;
    }

    private SKImageFilter ApplyColourInterpolation(SvgSceneFilterResult input, SvgColorInterpolation dst)
    {
        if (input is null)
        {
            return null;
        }

        var src = input.ColorSpace;

        if (src == dst)
        {
            return input.Filter;
        }

        if (src == SvgColorInterpolation.SRGB && dst == SvgColorInterpolation.LinearRGB)
        {
            return SKImageFilter.CreateColorFilter(FilterEffectsService.SRGBToLinearGamma(), input.Filter);
        }

        if (src == SvgColorInterpolation.LinearRGB && dst == SvgColorInterpolation.SRGB)
        {
            return SKImageFilter.CreateColorFilter(FilterEffectsService.LinearToSRGBGamma(), input.Filter);
        }

        return null;
    }

    private static bool TryIntersect(SKRect a, SKRect b, out SKRect intersection)
    {
        var left = Math.Max(a.Left, b.Left);
        var top = Math.Max(a.Top, b.Top);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min(a.Bottom, b.Bottom);
        intersection = new SKRect(left, top, right, bottom);
        return right > left && bottom > top;
    }

    private bool IsKnownInput(string inputKey)
    {
        return _results.ContainsKey(inputKey) ||
               inputKey is SourceGraphic or SourceAlpha or BackgroundImage or BackgroundAlpha or FillPaint or StrokePaint;
    }

    private static bool IsStandardInput(SvgSceneFilterResult filterResult)
    {
        return filterResult?.Key switch
        {
            SourceGraphic => true,
            SourceAlpha => true,
            BackgroundImage => true,
            BackgroundAlpha => true,
            FillPaint => true,
            StrokePaint => true,
            _ => false
        };
    }

    private float CalculateHorizontal(SvgOffset svgElement, SvgUnit unit)
    {
        var useBoundingBox = _primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox;
        var type = useBoundingBox ? UnitRenderingType.Horizontal : UnitRenderingType.HorizontalOffset;
        var value = unit.ToDeviceValue(type, svgElement, useBoundingBox ? _skBounds : _skViewport);
        if (useBoundingBox)
        {
            if (unit.Type != SvgUnitType.Percentage)
            {
                value *= _skBounds.Width;
            }
        }

        return value;
    }

    private float CalculateVertical(SvgElement svgElement, SvgUnit unit)
    {
        var useBoundingBox = _primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox;
        var type = useBoundingBox ? UnitRenderingType.Vertical : UnitRenderingType.VerticalOffset;
        var value = unit.ToDeviceValue(type, svgElement, useBoundingBox ? _skBounds : _skViewport);
        if (useBoundingBox)
        {
            if (unit.Type != SvgUnitType.Percentage)
            {
                value *= _skBounds.Height;
            }
        }

        return value;
    }

    private SKBlendMode GetBlendMode(SvgBlendMode svgBlendMode)
    {
        return svgBlendMode switch
        {
            SvgBlendMode.Normal => SKBlendMode.SrcOver,
            SvgBlendMode.Multiply => SKBlendMode.Multiply,
            SvgBlendMode.Screen => SKBlendMode.Screen,
            SvgBlendMode.Overlay => SKBlendMode.Overlay,
            SvgBlendMode.Darken => SKBlendMode.Darken,
            SvgBlendMode.Lighten => SKBlendMode.Lighten,
            SvgBlendMode.ColorDodge => SKBlendMode.ColorDodge,
            SvgBlendMode.ColorBurn => SKBlendMode.ColorBurn,
            SvgBlendMode.HardLight => SKBlendMode.HardLight,
            SvgBlendMode.SoftLight => SKBlendMode.SoftLight,
            SvgBlendMode.Difference => SKBlendMode.Difference,
            SvgBlendMode.Exclusion => SKBlendMode.Exclusion,
            SvgBlendMode.Hue => SKBlendMode.Hue,
            SvgBlendMode.Saturation => SKBlendMode.Saturation,
            SvgBlendMode.Color => SKBlendMode.Color,
            SvgBlendMode.Luminosity => SKBlendMode.Luminosity,
            _ => SKBlendMode.SrcOver,
        };
    }

    private SKImageFilter CreateBlend(SvgBlend svgBlend, SKImageFilter background, SKImageFilter foreground = default, SKRect? cropRect = default)
    {
        var mode = GetBlendMode(svgBlend.Mode);
        return SKImageFilter.CreateBlendMode(mode, background, foreground, cropRect);
    }

    private float[] CreateIdentityColorMatrixArray()
    {
        return new float[]
        {
            1, 0, 0, 0, 0,
            0, 1, 0, 0, 0,
            0, 0, 1, 0, 0,
            0, 0, 0, 1, 0
        };
    }

    private SKImageFilter CreateColorMatrix(SvgColorMatrix SvgColorMatrix, SKImageFilter input = default, SKRect? cropRect = default)
    {
        SKColorFilter skColorFilter;

        switch (SvgColorMatrix.Type)
        {
            case SvgColorMatrixType.HueRotate:
                {
                    var value = GetColorMatrixValue(SvgColorMatrix, 0f); //was previously: float.Parse, which threw for an invalid value
                    var hue = (float)SvgService.DegreeToRadian(value);
                    var cosHue = Math.Cos(hue);
                    var sinHue = Math.Sin(hue);
                    float[] matrix = {
                        (float)(0.213 + cosHue * 0.787 - sinHue * 0.213),
                        (float)(0.715 - cosHue * 0.715 - sinHue * 0.715),
                        (float)(0.072 - cosHue * 0.072 + sinHue * 0.928), 0, 0,
                        (float)(0.213 - cosHue * 0.213 + sinHue * 0.143),
                        (float)(0.715 + cosHue * 0.285 + sinHue * 0.140),
                        (float)(0.072 - cosHue * 0.072 - sinHue * 0.283), 0, 0,
                        (float)(0.213 - cosHue * 0.213 - sinHue * 0.787),
                        (float)(0.715 - cosHue * 0.715 + sinHue * 0.715),
                        (float)(0.072 + cosHue * 0.928 + sinHue * 0.072), 0, 0,
                        0, 0, 0, 1, 0
                    };
                    skColorFilter = SKColorFilter.CreateColorMatrix(matrix);
                }
                break;

            case SvgColorMatrixType.LuminanceToAlpha:
                {
                    float[] matrix = {
                        0, 0, 0, 0, 0,
                        0, 0, 0, 0, 0,
                        0, 0, 0, 0, 0,
                        0.2125f, 0.7154f, 0.0721f, 0, 0
                    };
                    skColorFilter = SKColorFilter.CreateColorMatrix(matrix);
                }
                break;

            case SvgColorMatrixType.Saturate:
                {
                    var value = GetColorMatrixValue(SvgColorMatrix, 1f); //was previously: float.Parse, which threw for an invalid value
                    float[] matrix = {
                        (float)(0.213+0.787*value), (float)(0.715-0.715*value), (float)(0.072-0.072*value), 0, 0,
                        (float)(0.213-0.213*value), (float)(0.715+0.285*value), (float)(0.072-0.072*value), 0, 0,
                        (float)(0.213-0.213*value), (float)(0.715-0.715*value), (float)(0.072+0.928*value), 0, 0,
                        0, 0, 0, 1, 0
                    };
                    skColorFilter = SKColorFilter.CreateColorMatrix(matrix);
                }
                break;

            default:
            case SvgColorMatrixType.Matrix:
                {
                    float[] matrix;
                    if (string.IsNullOrEmpty(SvgColorMatrix.Values))
                    {
                        matrix = CreateIdentityColorMatrixArray();
                    }
                    else
                    {
                        var parts = SvgColorMatrix.Values.Split(s_colorMatrixSplitChars, StringSplitOptions.RemoveEmptyEntries);
                        matrix = new float[20];
                        var isValid = parts.Length == 20;
                        for (var i = 0; i < 20 && isValid; i++)
                        {
                            isValid = float.TryParse(parts[i], NumberStyles.Any, CultureInfo.InvariantCulture, out matrix[i]);
                        }

                        // Skia takes the fifth column from 0 to 1, as SVG does.
                        //was previously: matrix[4], [9], [14] and [19] were multiplied by 255, and
                        // float.Parse threw for an invalid value
                        if (!isValid)
                        {
                            matrix = CreateIdentityColorMatrixArray();
                        }
                    }
                    skColorFilter = SKColorFilter.CreateColorMatrix(matrix);
                }
                break;
        }

        return SKImageFilter.CreateColorFilter(skColorFilter, input, cropRect);
    }

    private static float GetColorMatrixValue(SvgColorMatrix svgColorMatrix, float defaultValue)
    {
        return float.TryParse(svgColorMatrix.Values, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : defaultValue;
    }

    private void Identity(byte[] values, SvgComponentTransferFunction transferFunction)
    {
    }

    private void Table(byte[] values, SvgComponentTransferFunction transferFunction)
    {
        var tableValues = transferFunction.TableValues;
        var n = tableValues.Count;
        if (n < 1)
        {
            return;
        }
        for (var i = 0; i < 256; i++)
        {
            var c = (double)i / 255.0;
            var k = (byte)(c * (n - 1));
            double v1 = tableValues[k];
            double v2 = tableValues[Math.Min(k + 1, n - 1)];
            var val = 255.0 * (v1 + (c * (n - 1) - k) * (v2 - v1));
            val = Math.Max(0.0, Math.Min(255.0, val));
            values[i] = (byte)val;
        }
    }

    private void Discrete(byte[] values, SvgComponentTransferFunction transferFunction)
    {
        var tableValues = transferFunction.TableValues;

        var n = tableValues.Count;
        if (n < 1)
        {
            return;
        }

        for (var i = 0; i < 256; i++)
        {
            var c = (double)i / 255.0;
            var k = (byte)(c * (double)n);
            k = (byte)Math.Min(k, n - 1);
            double val = 255 * tableValues[k];
            val = Math.Max(0.0, Math.Min(255.0, val));
            values[i] = (byte)val;
        }
    }

    private void Linear(byte[] values, SvgComponentTransferFunction transferFunction)
    {
        var slope = transferFunction.Slope;
        var intercept = transferFunction.Intercept;

        for (var i = 0; i < 256; i++)
        {
            double val = slope * i + 255 * intercept;
            val = Math.Max(0.0, Math.Min(255.0, val));
            values[i] = (byte)val;
        }
    }

    private void Gamma(byte[] values, SvgComponentTransferFunction transferFunction)
    {
        var amplitude = transferFunction.Amplitude;
        var offset = transferFunction.Offset;
        var exponent = transferFunction.Exponent;

        for (var i = 0; i < 256; i++)
        {
            var c = (double)i / 255.0;
            var val = 255.0 * (amplitude * Math.Pow(c, exponent) + offset);
            val = Math.Max(0.0, Math.Min(255.0, val));
            values[i] = (byte)val;
        }
    }

    private void Apply(byte[] values, SvgComponentTransferFunction transferFunction)
    {
        switch (transferFunction.Type)
        {
            case SvgComponentTransferType.Identity:
                Identity(values, transferFunction);
                break;

            case SvgComponentTransferType.Table:
                Table(values, transferFunction);
                break;

            case SvgComponentTransferType.Discrete:
                Discrete(values, transferFunction);
                break;

            case SvgComponentTransferType.Linear:
                Linear(values, transferFunction);
                break;

            case SvgComponentTransferType.Gamma:
                Gamma(values, transferFunction);
                break;
        }
    }

    private SKImageFilter CreateComponentTransfer(SvgComponentTransfer svgComponentTransfer, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var svgFuncA = s_identitySvgFuncA;
        var svgFuncR = s_identitySvgFuncR;
        var svgFuncG = s_identitySvgFuncG;
        var svgFuncB = s_identitySvgFuncB;

        foreach (var child in svgComponentTransfer.Children)
        {
            switch (child)
            {
                case SvgFuncA a:
                    svgFuncA = a;
                    break;

                case SvgFuncR r:
                    svgFuncR = r;
                    break;

                case SvgFuncG g:
                    svgFuncG = g;
                    break;

                case SvgFuncB b:
                    svgFuncB = b;
                    break;
            }
        }

        byte[] tableA = new byte[256];
        byte[] tableR = new byte[256];
        byte[] tableG = new byte[256];
        byte[] tableB = new byte[256];

        for (var i = 0; i < 256; i++)
        {
            tableA[i] = tableR[i] = tableG[i] = tableB[i] = (byte)i;
        }

        Apply(tableA, svgFuncA);
        Apply(tableR, svgFuncR);
        Apply(tableG, svgFuncG);
        Apply(tableB, svgFuncB);

        var cf = SKColorFilter.CreateTable(tableA, tableR, tableG, tableB);

        return SKImageFilter.CreateColorFilter(cf, input, cropRect);
    }

    private SKImageFilter CreateComposite(SvgComposite svgComposite, SKImageFilter background, SKImageFilter foreground = default, SKRect? cropRect = default)
    {
        var oper = svgComposite.Operator;
        if (oper == SvgCompositeOperator.Arithmetic)
        {
            var k1 = svgComposite.K1;
            var k2 = svgComposite.K2;
            var k3 = svgComposite.K3;
            var k4 = svgComposite.K4;
            return SKImageFilter.CreateArithmetic(k1, k2, k3, k4, false, background, foreground, cropRect);
        }
        else
        {
            var mode = oper switch
            {
                SvgCompositeOperator.Over => SKBlendMode.SrcOver,
                SvgCompositeOperator.In => SKBlendMode.SrcIn,
                SvgCompositeOperator.Out => SKBlendMode.SrcOut,
                SvgCompositeOperator.Atop => SKBlendMode.SrcATop,
                SvgCompositeOperator.Xor => SKBlendMode.Xor,
                _ => SKBlendMode.SrcOver,
            };
            return SKImageFilter.CreateBlendMode(mode, background, foreground, cropRect);
        }
    }

    private SKImageFilter CreateConvolveMatrix(SvgConvolveMatrix svgConvolveMatrix, SKImageFilter input = default, SKRect? cropRect = default)
    {
        TransformsService.GetOptionalNumbers(svgConvolveMatrix.Order, 3f, 3f, out var orderX, out var orderY);

        if (orderX <= 0f || orderY <= 0f)
        {
            return default;
        }

        var kernelSize = new SKSizeI((int)orderX, (int)orderY);
        var kernelMatrix = svgConvolveMatrix.KernelMatrix;

        if (kernelMatrix is null)
        {
            return default;
        }

        if (kernelSize.Width * kernelSize.Height != kernelMatrix.Count)
        {
            return default;
        }

        float[] kernel = new float[kernelMatrix.Count];

        var count = kernelMatrix.Count;
        for (var i = 0; i < count; i++)
        {
            kernel[i] = kernelMatrix[count - 1 - i];
        }

        var divisor = svgConvolveMatrix.Divisor;
        if (divisor == 0f)
        {
            // The sum counts as zero when only the rounding of its parts is left of it.
            //was previously: divisor += value and divisor == 0f; eight times 0.1 and -0.8 gave a
            // tiny divisor instead of 1
            var sum = 0.0;
            var size = 0.0;
            foreach (var value in kernel)
            {
                sum += value;
                size += Math.Abs(value);
            }

            divisor = Math.Abs(sum) <= size * 1e-6 ? 1f : (float)sum;
        }

        var gain = 1f / divisor;
        var bias = svgConvolveMatrix.Bias * 255f;
        var targetX = svgConvolveMatrix.TargetX;
        var targetY = svgConvolveMatrix.TargetY;
        if (!svgConvolveMatrix.ContainsAttribute("targetX"))
        {
            targetX = (int)Math.Floor(orderX / 2f);
        }
        if (!svgConvolveMatrix.ContainsAttribute("targetY"))
        {
            targetY = (int)Math.Floor(orderY / 2f);
        }
        // A target outside the kernel is an error (SVG 1.1, 15.13): the primitive gives nothing.
        //was previously: the target was moved into the kernel
        if (targetX < 0 || targetX >= kernelSize.Width || targetY < 0 || targetY >= kernelSize.Height)
        {
            return default;
        }

        var kernelOffset = new SKPointI(targetX, targetY);
        var tileMode = svgConvolveMatrix.EdgeMode switch
        {
            SvgEdgeMode.Duplicate => SKShaderTileMode.Clamp,
            SvgEdgeMode.Wrap => SKShaderTileMode.Repeat,
            SvgEdgeMode.None => SKShaderTileMode.Decal,
            _ => SKShaderTileMode.Clamp
        };
        var convolveAlpha = !svgConvolveMatrix.PreserveAlpha;
        var kernelUnitLength = GetKernelUnitLength(svgConvolveMatrix, svgConvolveMatrix.KernelUnitLength);

        return WithKernelUnitLength(SKImageFilter.CreateMatrixConvolution(kernelSize, kernel, gain, bias, kernelOffset, tileMode, convolveAlpha, input, cropRect), kernelUnitLength); //was previously: return SKImageFilter.CreateMatrixConvolution(kernelSize, kernel, gain, bias, kernelOffset, tileMode, convolveAlpha, input, cropRect);
    }

    // The lighting colour in the colour space the primitive works in. Like flood-color (whose
    // result is tagged sRGB and converted with the other inputs), lighting-color is an sRGB value;
    // a primitive working in linearRGB receives its inputs converted, so the light must be too.
    private static SKColor? GetLightingColor(SvgElement svgVisualElement, SvgPaintServer lightingColor, SvgColorInterpolation colorInterpolationFilters)
    {
        var color = PaintingService.GetColor(svgVisualElement, lightingColor);
        if (color is null || colorInterpolationFilters != SvgColorInterpolation.LinearRGB)
        {
            return color;
        }

        return FilterEffectsService.SRGBToLinear(color.Value);
    }

    // kernelUnitLength (feConvolveMatrix and the lighting primitives) in user units, or null when
    // the attribute is absent or invalid (a zero or negative value means "as if not specified":
    // one device pixel per kernel step). The parser's getter reports 1 1 for an absent attribute,
    // so presence is read from the attribute itself.
    private SKSize? GetKernelUnitLength(SvgFilterPrimitive svgFilterPrimitive, SvgNumberCollection kernelUnitLength)
    {
        if (!svgFilterPrimitive.ContainsAttribute("kernelUnitLength") ||
            kernelUnitLength is null ||
            kernelUnitLength.Count is < 1 or > 2)
        {
            return null;
        }

        TransformsService.GetOptionalNumbers(kernelUnitLength, 0f, 0f, out var dx, out var dy);
        if (!(dx > 0f) || !(dy > 0f) || float.IsInfinity(dx) || float.IsInfinity(dy))
        {
            return null;
        }

        if (_primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            dx *= _skBounds.Width;
            dy *= _skBounds.Height;
        }

        return new SKSize(dx, dy);
    }

    private static SKImageFilter WithKernelUnitLength(SKImageFilter skImageFilter, SKSize? kernelUnitLength)
    {
        if (kernelUnitLength is null)
        {
            return skImageFilter;
        }

        return skImageFilter switch
        {
            DistantLitDiffuseImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            DistantLitSpecularImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            PointLitDiffuseImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            PointLitSpecularImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            SpotLitDiffuseImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            SpotLitSpecularImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            MatrixConvolutionImageFilter filter => filter with { KernelUnitLength = kernelUnitLength },
            _ => skImageFilter
        };
    }

    // SVG limits the specularExponent of feSpecularLighting to 1..128, that of feSpotLight not. A
    // negative one would make the light brighter away from its axis; it counts as not specified.
    private static float GetSpotLightExponent(SvgSpotLight svgSpotLight)
    {
        var specularExponent = svgSpotLight.SpecularExponent;
        return specularExponent >= 0f && !float.IsInfinity(specularExponent) ? specularExponent : 1f;
    }

    private SKPoint3 GetDirection(SvgDistantLight svgDistantLight)
    {
        var azimuth = svgDistantLight.Azimuth;
        var elevation = svgDistantLight.Elevation;
        var azimuthRad = SvgService.DegreeToRadian(azimuth);
        var elevationRad = SvgService.DegreeToRadian(elevation);
        var x = (float)(Math.Cos(azimuthRad) * Math.Cos(elevationRad));
        var y = (float)(Math.Sin(azimuthRad) * Math.Cos(elevationRad));
        var z = (float)Math.Sin(elevationRad);
        return new SKPoint3(x, y, z);
    }

    private SKPoint3 GetPoint3(float x, float y, float z)
    {
        if (_primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            x = _skBounds.Left + x * _skBounds.Width;
            y = _skBounds.Top + y * _skBounds.Height;
            z *= TransformsService.CalculateOtherPercentageValue(_skBounds);
        }
        return new SKPoint3(x, y, z);
    }

    private SKImageFilter CreateDiffuseLighting(SvgDiffuseLighting svgDiffuseLighting, SvgElement svgVisualElement, SvgColorInterpolation colorInterpolationFilters, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var lightColor = GetLightingColor(svgVisualElement, svgDiffuseLighting.LightingColor, colorInterpolationFilters); //was previously: PaintingService.GetColor(svgVisualElement, svgDiffuseLighting.LightingColor)
        if (lightColor is null)
        {
            return default;
        }

        var surfaceScale = svgDiffuseLighting.SurfaceScale;
        var diffuseConstant = svgDiffuseLighting.DiffuseConstant;
        var kernelUnitLength = GetKernelUnitLength(svgDiffuseLighting, svgDiffuseLighting.KernelUnitLength); //was previously: // TODO: svgDiffuseLighting.KernelUnitLength

        if (diffuseConstant < 0f)
        {
            diffuseConstant = 0f;
        }

        switch (svgDiffuseLighting.LightSource)
        {
            case SvgDistantLight svgDistantLight:
                {
                    var direction = GetDirection(svgDistantLight);
                    return WithKernelUnitLength(SKImageFilter.CreateDistantLitDiffuse(direction, lightColor.Value, surfaceScale, diffuseConstant, input, cropRect), kernelUnitLength);
                }
            case SvgPointLight svgPointLight:
                {
                    var location = GetPoint3(svgPointLight.X, svgPointLight.Y, svgPointLight.Z);
                    return WithKernelUnitLength(SKImageFilter.CreatePointLitDiffuse(location, lightColor.Value, surfaceScale, diffuseConstant, input, cropRect), kernelUnitLength);
                }
            case SvgSpotLight svgSpotLight:
                {
                    var location = GetPoint3(svgSpotLight.X, svgSpotLight.Y, svgSpotLight.Z);
                    var target = GetPoint3(svgSpotLight.PointsAtX, svgSpotLight.PointsAtY, svgSpotLight.PointsAtZ);
                    var specularExponentSpotLight = GetSpotLightExponent(svgSpotLight); //was previously: limited to 1..128, the range of feSpecularLighting
                    var limitingConeAngle = svgSpotLight.LimitingConeAngle;
                    if (float.IsNaN(limitingConeAngle) || limitingConeAngle > 90f || limitingConeAngle < -90f)
                    {
                        limitingConeAngle = 90f;
                    }
                    return WithKernelUnitLength(SKImageFilter.CreateSpotLitDiffuse(location, target, specularExponentSpotLight, limitingConeAngle, lightColor.Value, surfaceScale, diffuseConstant, input, cropRect), kernelUnitLength);
                }
        }
        return default;
    }

    private SKColorChannel GetColorChannel(SvgChannelSelector svgChannelSelector)
    {
        return svgChannelSelector switch
        {
            SvgChannelSelector.R => SKColorChannel.R,
            SvgChannelSelector.G => SKColorChannel.G,
            SvgChannelSelector.B => SKColorChannel.B,
            SvgChannelSelector.A => SKColorChannel.A,
            _ => SKColorChannel.A
        };
    }

    private SKImageFilter CreateDisplacementMap(SvgDisplacementMap svgDisplacementMap, SKImageFilter displacement, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var xChannelSelector = GetColorChannel(svgDisplacementMap.XChannelSelector);
        var yChannelSelector = GetColorChannel(svgDisplacementMap.YChannelSelector);
        var scale = svgDisplacementMap.Scale;

        if (_primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            scale *= TransformsService.CalculateOtherPercentageValue(_skBounds);
        }

        return SKImageFilter.CreateDisplacementMapEffect(xChannelSelector, yChannelSelector, scale, displacement, input, cropRect);
    }

    private SKImageFilter CreateFlood(SvgFlood svgFlood, SvgElement svgVisualElement, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var floodColor = PaintingService.GetColor(svgVisualElement, svgFlood.FloodColor);
        if (floodColor is null)
        {
            return default;
        }

        var floodOpacity = svgFlood.FloodOpacity;
        var floodAlpha = PaintingService.CombineWithOpacity(floodColor.Value.Alpha, floodOpacity);
        floodColor = new SKColor(floodColor.Value.Red, floodColor.Value.Green, floodColor.Value.Blue, floodAlpha);

        if (cropRect is null)
        {
            cropRect = _skFilterRegion;
        }

        var cf = SKColorFilter.CreateBlendMode(floodColor.Value, SKBlendMode.Src);

        return SKImageFilter.CreateColorFilter(cf, input, cropRect);
    }

    private SKImageFilter CreateBlur(SvgGaussianBlur svgGaussianBlur, SKImageFilter input = default, SKRect? cropRect = default)
    {
        TransformsService.GetOptionalNumbers(svgGaussianBlur.StdDeviation, 0f, 0f, out var sigmaX, out var sigmaY);

        if (_primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            var value = TransformsService.CalculateOtherPercentageValue(_skBounds);
            sigmaX *= value;
            sigmaY *= value;
        }

        // A negative value switches the primitive off, the input passes unchanged (Filter Effects 1, 9.14).
        //was previously: two negative values gave no result, a single one went on to Skia, which
        // makes no filter from it
        if (sigmaX < 0f || sigmaY < 0f)
        {
            sigmaX = 0f;
            sigmaY = 0f;
        }

        return SKImageFilter.CreateBlur(sigmaX, sigmaY, input, cropRect);
    }

    private SKImageFilter CreateImage(CodeBrix.SvgParse.FilterEffects.SvgImage svgImage, ISvgAssetLoader assetLoader, HashSet<Uri> references, SKRect skFilterPrimitiveRegion, SKRect? cropRect = default)
    {
        // Without a link there is no picture; the result is transparent black.
        //was previously: a missing xlink:href threw
        if (!SvgService.TryGetImageUri(svgImage.Href, svgImage, out var imageUri))
        {
            return default;
        }

        if (TryCreateLocalFragmentImage(svgImage, imageUri, assetLoader, skFilterPrimitiveRegion, out var localFragmentImageFilter))
        {
            return localFragmentImageFilter;
        }

        var uri = SvgService.GetImageDocumentUri(imageUri);
        if (references is { } && references.Contains(uri))
        {
            return default;
        }

        var image = SvgService.GetImage(svgImage.Href, svgImage, assetLoader);
        var skImage = image as SKImage;
        var svgDocument = image as SvgDocument;
        if (skImage is null && svgDocument is null)
        {
            return default;
        }

        var destClip = skFilterPrimitiveRegion;

        var srcRect = default(SKRect);

        if (skImage is { })
        {
            srcRect = SKRect.Create(0f, 0f, skImage.Width, skImage.Height);
        }

        if (svgDocument is { })
        {
            var skSize = SvgService.GetDimensions(svgDocument, SKRect.Create(0f, 0f, destClip.Width, destClip.Height)); //was previously: GetDimensions(svgDocument, skFilterPrimitiveRegion), which added the region's place to its size
            srcRect = SKRect.Create(0f, 0f, skSize.Width, skSize.Height);
            if (srcRect.IsEmpty)
            {
                return default;
            }
        }

        var destRect = TransformsService.CalculateRect(svgImage.AspectRatio, srcRect, destClip);

        if (skImage is { })
        {
            return SKImageFilter.CreateImage(skImage, srcRect, destRect, SvgService.GetImageFilterQuality(svgImage));
        }

        if (svgDocument is { })
        {
            var rootViewport = SvgService.GetRootCompilationViewport(svgDocument, SKRect.Create(0f, 0f, destClip.Width, destClip.Height), srcRect);
            if (!SvgSceneCompiler.TryCompileInLoad(svgDocument, srcRect, rootViewport, assetLoader, _sceneDocument.IgnoreAttributes, out var sceneDocument) ||
                sceneDocument is null)
            {
                return default;
            }

            var skPicture = SvgSceneRenderer.Render(sceneDocument);
            if (skPicture is null)
            {
                return default;
            }

            // The picture of the document starts at (0, 0) and has the document's size: it is moved and
            // scaled to its place.
            //was previously: SKImageFilter.CreatePicture(skPicture, destRect), which only cut it there
            var recorder = new SKPictureRecorder();
            var canvas = recorder.BeginRecording(destRect);
            canvas.SetMatrix(SKMatrix.CreateTranslation(destRect.Left, destRect.Top)
                .PreConcat(SKMatrix.CreateScale(destRect.Width / srcRect.Width, destRect.Height / srcRect.Height)));
            canvas.DrawPicture(skPicture);
            return SKImageFilter.CreatePicture(recorder.EndRecording(), TryIntersect(destRect, destClip, out var visible) ? visible : destRect);
        }

        return default;
    }

    // Guards the local-element feImage path against a referenced element whose own filter (or a
    // descendant's) leads back to the same feImage: each level compiles a fresh fragment document,
    // so the scene compiler's per-document re-entry guard cannot see the cycle.
    [ThreadStatic]
    private static int s_localFragmentImageDepth;

    private const int MaxLocalFragmentImageDepth = 8;

    // feImage referencing an element of the same document: the element is rendered "according to the
    // behavior of the use element" (Filter Effects 1, feImage) in the filtered element's user space,
    // translated by the primitive subregion's origin as browsers and the resvg test suite do, and the
    // result is cropped to the subregion. preserveAspectRatio does not apply to an element reference.
    //was previously: the referenced element's bounds were measured, the fragment document's viewBox
    // was set to them and the result was fitted (preserveAspectRatio) into the subregion - but the
    // recorded picture stayed at the user-space origin while the crop rectangle was the subregion,
    // so a subregion that did not start at (0, 0) cropped the image partly or wholly away (an empty
    // feImage, e.g. as the map of an feDisplacementMap in a filterUnits="userSpaceOnUse" filter).
    private bool TryCreateLocalFragmentImage(CodeBrix.SvgParse.FilterEffects.SvgImage svgImage, Uri imageUri, ISvgAssetLoader assetLoader, SKRect skFilterPrimitiveRegion, out SKImageFilter imageFilter)
    {
        imageFilter = default;

        if (string.IsNullOrWhiteSpace(svgImage.Href) || !svgImage.Href.TrimStart().StartsWith("#", StringComparison.Ordinal))
        {
            return false;
        }

        if (skFilterPrimitiveRegion.IsEmpty || s_localFragmentImageDepth >= MaxLocalFragmentImageDepth)
        {
            return true;
        }

        var viewport = _skViewport.IsEmpty ? skFilterPrimitiveRegion : _skViewport;
        if (!TryCreateLocalFragmentDocument(svgImage, viewport, skFilterPrimitiveRegion, out var fragmentDocument) ||
            fragmentDocument is null)
        {
            return true;
        }

        // The root maps user space 1:1 (no viewBox, origin 0 0, overflow visible); its size only
        // resolves percentage lengths of the referenced content, like the original viewport would.
        var cullRect = SKRect.Union(SKRect.Create(0f, 0f, viewport.Width, viewport.Height), skFilterPrimitiveRegion);

        s_localFragmentImageDepth++;
        try
        {
            if (!SvgSceneCompiler.TryCompileInLoad(fragmentDocument, cullRect, assetLoader, _sceneDocument.IgnoreAttributes, out var sceneDocument) ||
                sceneDocument is null)
            {
                return true;
            }

            var skPicture = SvgSceneRenderer.Render(sceneDocument);
            if (skPicture is null)
            {
                return true;
            }

            imageFilter = SKImageFilter.CreatePicture(skPicture, skFilterPrimitiveRegion);
            return true;
        }
        finally
        {
            s_localFragmentImageDepth--;
        }
    }

    // A copy of the owner document in which nothing renders except a use of the referenced element:
    // every original top-level child moves into a definitions element (so paint servers, markers and
    // the referenced element itself stay resolvable by id but are not drawn where they stand), and a
    // use element placed at the subregion origin draws the reference.
    private static bool TryCreateLocalFragmentDocument(CodeBrix.SvgParse.FilterEffects.SvgImage svgImage, SKRect viewport, SKRect skFilterPrimitiveRegion, out SvgDocument fragmentDocument)
    {
        fragmentDocument = default;

        if (svgImage.OwnerDocument?.DeepCopy() is not SvgDocument documentClone)
        {
            return false;
        }

        SvgExternalResources.Share(svgImage.OwnerDocument, documentClone);

        var referenceId = svgImage.Href.Trim();

        if (documentClone.GetElementById(referenceId) is not SvgElement referencedElement ||
            referencedElement is SvgDocument ||
            string.IsNullOrEmpty(referencedElement.ID))
        {
            return false;
        }

        var hiddenContent = new SvgDefinitionList();
        var topLevelChildren = new List<SvgElement>(documentClone.Children);
        foreach (var child in topLevelChildren)
        {
            documentClone.Children.Remove(child);
            hiddenContent.Children.Add(child);
        }

        documentClone.Children.Add(hiddenContent);

        var svgUse = new SvgUse
        {
            ReferencedElement = new Uri("#" + referencedElement.ID, UriKind.Relative),
            X = skFilterPrimitiveRegion.Left,
            Y = skFilterPrimitiveRegion.Top
        };
        documentClone.Children.Add(svgUse);

        documentClone.X = 0f;
        documentClone.Y = 0f;
        documentClone.Width = viewport.Width;
        documentClone.Height = viewport.Height;
        documentClone.ViewBox = SvgViewBox.Empty;
        documentClone.Overflow = SvgOverflow.Visible;
        if (documentClone.Transforms is { Count: > 0 })
        {
            documentClone.Transforms = new SvgTransformCollection();
        }

        fragmentDocument = documentClone;
        return true;
    }

    private SKImageFilter CreateMerge(SvgMerge svgMerge, SvgColorInterpolation colorInterpolationFilters, SKRect? cropRect = default)
    {
        var children = new List<SvgMergeNode>();

        foreach (var child in svgMerge.Children)
        {
            if (child is SvgMergeNode svgMergeNode)
            {
                children.Add(svgMergeNode);
            }
        }

        var filters = new SKImageFilter[children.Count];

        for (var i = 0; i < children.Count; i++)
        {
            var child = children[i];
            var inputKey = child.Input;
            var inputFilter = GetInputFilter(inputKey, colorInterpolationFilters, _skFilterRegion, false);
            if (inputFilter is { })
            {
                filters[i] = ApplyColourInterpolation(inputFilter, colorInterpolationFilters)!;
            }
            else
            {
                return default;
            }
        }

        return SKImageFilter.CreateMerge(filters, cropRect);
    }

    private SKImageFilter CreateMorphology(SvgMorphology svgMorphology, SKImageFilter input = default, SKRect? cropRect = default)
    {
        TransformsService.GetOptionalNumbers(svgMorphology.Radius, 0f, 0f, out var radiusX, out var radiusY);

        if (_primitiveUnits == SvgCoordinateUnits.ObjectBoundingBox)
        {
            var value = TransformsService.CalculateOtherPercentageValue(_skBounds);
            radiusX *= value;
            radiusY *= value;
        }

        if (radiusX <= 0f && radiusY <= 0f)
        {
            return default;
        }

        return svgMorphology.Operator switch
        {
            SvgMorphologyOperator.Dilate => SKImageFilter.CreateDilate(radiusX, radiusY, input, cropRect), //was previously: CreateDilate((int)radiusX, (int)radiusY, input, cropRect)
            SvgMorphologyOperator.Erode => SKImageFilter.CreateErode(radiusX, radiusY, input, cropRect), //was previously: CreateErode((int)radiusX, (int)radiusY, input, cropRect)
            _ => null,
        };
    }

    private SKImageFilter CreateOffset(SvgOffset svgOffset, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var dxUnit = svgOffset.Dx;
        var dyUnit = svgOffset.Dy;
        var dx = CalculateHorizontal(svgOffset, dxUnit);
        var dy = CalculateVertical(svgOffset, dyUnit);
        return SKImageFilter.CreateOffset(dx, dy, input, cropRect);
    }

    private SKImageFilter CreateSpecularLighting(SvgSpecularLighting svgSpecularLighting, SvgElement svgVisualElement, SvgColorInterpolation colorInterpolationFilters, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var lightColor = GetLightingColor(svgVisualElement, svgSpecularLighting.LightingColor, colorInterpolationFilters); //was previously: PaintingService.GetColor(svgVisualElement, svgSpecularLighting.LightingColor)
        if (lightColor is null)
        {
            return default;
        }

        var surfaceScale = svgSpecularLighting.SurfaceScale;
        var specularConstant = svgSpecularLighting.SpecularConstant;
        if (specularConstant < 0f)
        {
            specularConstant = 0f;
        }
        var specularExponent = svgSpecularLighting.SpecularExponent;
        if (specularExponent < 1f)
        {
            specularExponent = 1f;
        }
        else if (specularExponent > 128f)
        {
            specularExponent = 128f;
        }
        var kernelUnitLength = GetKernelUnitLength(svgSpecularLighting, svgSpecularLighting.KernelUnitLength); //was previously: // TODO: svgSpecularLighting.KernelUnitLength

        switch (svgSpecularLighting.LightSource)
        {
            case SvgDistantLight svgDistantLight:
                {
                    var direction = GetDirection(svgDistantLight);
                    return WithKernelUnitLength(SKImageFilter.CreateDistantLitSpecular(direction, lightColor.Value, surfaceScale, specularConstant, specularExponent, input, cropRect), kernelUnitLength);
                }
            case SvgPointLight svgPointLight:
                {
                    var location = GetPoint3(svgPointLight.X, svgPointLight.Y, svgPointLight.Z);
                    return WithKernelUnitLength(SKImageFilter.CreatePointLitSpecular(location, lightColor.Value, surfaceScale, specularConstant, specularExponent, input, cropRect), kernelUnitLength);
                }
            case SvgSpotLight svgSpotLight:
                {
                    var location = GetPoint3(svgSpotLight.X, svgSpotLight.Y, svgSpotLight.Z);
                    var target = GetPoint3(svgSpotLight.PointsAtX, svgSpotLight.PointsAtY, svgSpotLight.PointsAtZ);
                    var specularExponentSpotLight = GetSpotLightExponent(svgSpotLight); //was previously: limited to 1..128, the range of feSpecularLighting
                    var limitingConeAngle = svgSpotLight.LimitingConeAngle;
                    if (float.IsNaN(limitingConeAngle) || limitingConeAngle > 90f || limitingConeAngle < -90f)
                    {
                        limitingConeAngle = 90f;
                    }
                    return WithKernelUnitLength(SKImageFilter.CreateSpotLitSpecular(location, target, specularExponentSpotLight, limitingConeAngle, lightColor.Value, surfaceScale, specularConstant, specularExponent, input, cropRect), kernelUnitLength);
                }
        }
        return default;
    }

    private SKImageFilter CreateTile(SvgTile svgTile, SKRect srcBounds, SKRect dstBounds, SKImageFilter input = default, SKRect? cropRect = default)
    {
        var src = srcBounds;
        var dst = dstBounds;
        return SKImageFilter.CreateTile(src, dst, input);
    }

    private SKImageFilter CreateTurbulence(SvgTurbulence svgTurbulence, SKRect? cropRect = default)
    {
        TransformsService.GetOptionalNumbers(svgTurbulence.BaseFrequency, 0f, 0f, out var baseFrequencyX, out var baseFrequencyY);

        if (baseFrequencyX < 0f || baseFrequencyY < 0f)
        {
            return default;
        }

        var numOctaves = svgTurbulence.NumOctaves;

        if (numOctaves < 0)
        {
            return default;
        }

        var seed = svgTurbulence.Seed;

        var skPaint = new SKPaint
        {
            Style = SKPaintStyle.StrokeAndFill
        };

        if (cropRect is null)
        {
            cropRect = _skFilterRegion;
        }

        SKPointI tileSize;
        switch (svgTurbulence.StitchTiles)
        {
            default:
            case SvgStitchType.NoStitch:
                tileSize = SKPointI.Empty;
                break;

            case SvgStitchType.Stitch:
                //was previously: tileSize = new SKPointI(); // TODO: SvgStitchType.Stitch
                // The stitching tile is the primitive subregion, in whole user units (as browsers
                // size it); a renderer's noise shader adjusts the frequencies so the noise repeats
                // seamlessly at that size.
                tileSize = new SKPointI((int)cropRect.Value.Width, (int)cropRect.Value.Height);
                break;
        }

        SKShader skShader;
        switch (svgTurbulence.Type)
        {
            default:
            case SvgTurbulenceType.FractalNoise:
                skShader = SKShader.CreatePerlinNoiseFractalNoise(baseFrequencyX, baseFrequencyY, numOctaves, seed, tileSize);
                break;

            case SvgTurbulenceType.Turbulence:
                skShader = SKShader.CreatePerlinNoiseTurbulence(baseFrequencyX, baseFrequencyY, numOctaves, seed, tileSize);
                break;
        }

        skPaint.Shader = skShader;

        return SKImageFilter.CreatePaint(skPaint, cropRect);
    }
}
