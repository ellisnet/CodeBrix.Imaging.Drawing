using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg;

//The managed backend of the facade: how this package turns a compiled display list into its
//  Drawing-named picture, and how it re-records the scene with per-part overrides. The rest of
//  DrawingSvg (DrawingSvg.cs) is shared source, compiled into both packages' SVG assemblies;
//  the Skia flavour's assembly has its own file of this name.
public sealed partial class DrawingSvg
{
    //The converter that turned the compiled scene into Picture and the model it converts
    //  through, kept for re-recording the scene with per-part overrides
    internal DrawingPictureConverter Converter { get; private set; }

    internal NoSkiaModel Model { get; private set; }

    //The converter of the document's own animation frames (its identity cache is shared by the
    //  frames, whose unchanged nodes keep their pictures; replaced when it grows too large)
    private DrawingPictureConverter _frameConverter;

    private void ResetBackend()
    {
        Converter = null;
        Model = null;
        _frameConverter = null;
    }

    private DrawingPictureConverter CreateConverter(out NoSkiaModel model)
    {
        var filterFactory = new NoSkiaImageFilterFactory
        {
            UnsupportedPrimitive = OnUnsupportedFilterPrimitive,
            Warning = AddWarning,
        };
        model = new NoSkiaModel(null, filterFactory)
        {
            UnsupportedShader = OnUnsupportedShader,
        };
        filterFactory.Model = model;

        var converter = new DrawingPictureConverter(model, new ImagingTextOutliner(_assetLoader, model))
        {
            TextEmission = TextEmission,
            Warning = AddWarning,
        };

        //A pattern fill's tile is itself a compiled picture, so the model converts it
        //  through the same converter - one identity cache for the whole document
        model.ConvertPicture = converter.Convert;
        return converter;
    }

    private DrawingPicture ConvertCompiledPicture(SKPicture shimPicture)
    {
        //One model for the loaded document's lifetime: the outliner the text commands carry
        //  and the image cache the picture's bitmaps come from both live on it, so the
        //  picture keeps working for as long as anyone holds it
        DrawingPictureConverter converter = CreateConverter(out NoSkiaModel model);

        DrawingPicture picture = converter.Convert(shimPicture);
        if (picture == null) { return null; }

        Converter = converter;
        Model = model;
        return picture;
    }

    //Re-records the compiled scene with the part overrides; false when there is no scene to
    //  re-record (the caller then draws the loaded picture). Call under RenderLock.
    internal bool TryRecordWithOverrides(IReadOnlyDictionary<string, SvgPartState> states, out DrawingPicture picture)
        => TryRecordWithOverrides(states, null, out picture);

    //The same with the record options (the static additions, a look); call under RenderLock
    internal bool TryRecordWithOverrides(IReadOnlyDictionary<string, SvgPartState> states, SvgRecordOptions options, out DrawingPicture picture)
    {
        picture = null;
        if (SceneDocument == null || Converter == null) { return false; }
        var transient = new HashSet<SKPicture>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        SKPicture recorded = SvgPartRenderer.Record(SceneDocument, states, transient, options, _assetLoader);
        picture = recorded == null ? null : Converter.ConvertTransient(recorded, transient);
        return true;
    }

    //Converts a recording of the animated scene (call under RenderLock)
    private DrawingPicture ConvertFrame(SKPicture recorded, HashSet<SKPicture> transient)
    {
        if (recorded == null) { return null; }
        if (_frameConverter == null || _frameConverter.CachedCount > FrameCacheLimit)
        {
            _frameConverter = CreateConverter(out _);
        }
        return _frameConverter.ConvertTransient(recorded, transient);
    }

    //Draws a picture this document's backend recorded - the managed picture evaluates its filters
    //  itself when it is replayed, at the canvas's scale, so it is simply drawn
    internal static void DrawRecorded(DrawingCanvas canvas, DrawingPicture picture) => canvas.DrawPicture(picture);

    private static bool DrawsText(DrawingPicture picture)
    {
        var detector = new TextDetector();
        picture.Accept(detector);
        return detector.Found;
    }

    /// <summary>
    /// Answers whether a picture draws any text at all, nested pictures included - what
    /// decides whether an empty font registry is worth warning about.
    /// </summary>
    private sealed class TextDetector : IDrawingCommandVisitor
    {
        public bool Found { get; private set; }

        public void Visit(DrawTextCommand command) => Found = true;

        public void Visit(DrawPositionedTextCommand command) => Found = true;

        public void Visit(DrawTextOnPathCommand command) => Found = true;

        public void Visit(DrawPictureCommand command)
        {
            if (!Found) { command.Picture?.Accept(this); }
        }
    }
}
