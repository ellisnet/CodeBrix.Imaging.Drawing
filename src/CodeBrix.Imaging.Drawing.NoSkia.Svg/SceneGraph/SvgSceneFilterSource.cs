using System;
using System.Collections.Generic;
using System.Globalization;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;

using CodeBrix.SvgParse;
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg; //Was previously: namespace Svg.Skia;

internal sealed class SvgSceneFilterSource : ISvgSceneFilterSource
{
    private readonly SvgSceneDocument _sceneDocument;
    private readonly SvgSceneNode _node;

    public SvgSceneFilterSource(SvgSceneDocument sceneDocument, SvgSceneNode node)
    {
        _sceneDocument = sceneDocument ?? throw new ArgumentNullException(nameof(sceneDocument));
        _node = node ?? throw new ArgumentNullException(nameof(node));
    }

    public SKPicture SourceGraphic(SKRect? clip)
    {
        return SvgSceneRenderer.RenderNodePicture(
            _sceneDocument,
            _node,
            clip,
            DrawAttributes.None, //was previously: DrawAttributes.Filter
            until: null,
            enableRootTransform: false,
            isSourceGraphic: true); //was previously: ignoreRootOpacity: true
    }

    public SKPicture BackgroundImage(SKRect? clip)
    {
        if (FindContainerParentBackground(_node, out var clipRect) is not { } containerNode)
        {
            return null;
        }

        var cullRect = clip ?? CreateLocalCullRect(_node.GeometryBounds);
        if (cullRect.IsEmpty)
        {
            return null;
        }

        var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(cullRect);
        if (!clipRect.IsEmpty)
        {
            canvas.ClipRect(clipRect, SKClipOperation.Intersect);
        }

        SvgSceneRenderer.RenderBackgroundToCanvas(_sceneDocument, containerNode, canvas, _node, enableTransform: false);
        return recorder.EndRecording();
    }

    public SKPicture FillPaint(SKRect? clip)
    {
        return RenderPaintPicture(_node.Fill, clip);
    }

    public SKPicture StrokePaint(SKRect? clip)
    {
        return RenderPaintPicture(_node.Stroke, clip);
    }

    private static SvgSceneNode FindContainerParentBackground(SvgSceneNode node, out SKRect clipRect)
    {
        clipRect = SKRect.Empty;

        for (var current = node.Parent; current is not null; current = current.Parent)
        {
            if (!current.CreatesBackgroundLayer)
            {
                continue;
            }

            if (current.BackgroundClip is { } backgroundClip)
            {
                clipRect = backgroundClip;
            }

            return current;
        }

        return null;
    }

    private static SKRect CreateLocalCullRect(SKRect bounds)
    {
        if (bounds.IsEmpty)
        {
            return SKRect.Empty;
        }

        return SKRect.Create(
            0f,
            0f,
            Math.Abs(bounds.Left) + bounds.Width,
            Math.Abs(bounds.Top) + bounds.Height);
    }

    private SKPicture RenderPaintPicture(SKPaint paint, SKRect? clip)
    {
        if (paint is null)
        {
            return null;
        }

        var cullRect = clip ?? CreateLocalCullRect(_node.GeometryBounds);
        if (cullRect.IsEmpty)
        {
            return null;
        }

        var recorder = new SKPictureRecorder();
        var canvas = recorder.BeginRecording(cullRect);

        // The FillPaint and StrokePaint images are the paint alone, without the shape (SVG 1.1, 15.7.2:
        // "conceptually infinite extent").
        //was previously: canvas.DrawPath(_node.HitTestPath, paint.DeepClone())
        var regionPaint = paint.DeepClone();
        regionPaint.Style = SKPaintStyle.Fill;
        regionPaint.PathEffect = null;
        var region = new SKPath();
        region.AddRect(cullRect);
        canvas.DrawPath(region, regionPaint);
        return recorder.EndRecording();
    }
}
