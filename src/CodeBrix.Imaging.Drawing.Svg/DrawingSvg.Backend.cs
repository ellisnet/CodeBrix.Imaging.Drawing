using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#if GRAPHICSCORE
using SkiaSharp = CodeBrix.GraphicsCore.Skia;
#endif

namespace CodeBrix.Imaging.Drawing.Svg;

//The SkiaSharp backend of the facade: how this package turns a compiled display list into an
//  SKPicture, and how it re-records the scene with per-part overrides. The rest of DrawingSvg
//  (DrawingSvg.cs) is shared source, linked from src/CodeBrix.Imaging.Drawing.NoSkia.Svg; that
//  assembly has its own file of this name with the managed backend.
public sealed partial class DrawingSvg
{
    //The model that recorded Picture, kept for re-recording the scene with per-part overrides
    //  (its picture and image caches are shared with the re-recordings)
    internal SkiaSvgModel Model { get; private set; }

    //The model of the document's own animation frames (its caches are shared by the frames,
    //  whose unchanged nodes keep their pictures; replaced when it grows too large)
    private SkiaSvgModel _frameModel;

    private void ResetBackend()
    {
        Model = null;
        _frameModel = null;
    }

    private SkiaSvgModel CreateModel() => new SkiaSvgModel(_assetLoader)
    {
        TextEmission = TextEmission,
        Warning = AddWarning,
        UnsupportedPrimitive = OnUnsupportedFilterPrimitive,
        UnsupportedShader = OnUnsupportedShader,
    };

    //Draws a picture this document's backend recorded: a picture that stands for a live drawable
    //  (it holds a layer whose filter the shared managed code evaluates) is drawn as that drawable,
    //  which evaluates the filter at the canvas's resolution; any other picture is simply drawn
    internal static void DrawRecorded(DrawingCanvas canvas, DrawingPicture picture)
    {
        if (SkiaSvgModel.TryGetLive(picture, out SkiaSharp.SKDrawable live))
        {
            canvas.DrawDrawable(live, 0f, 0f);
            return;
        }
        canvas.DrawPicture(picture);
    }

    private DrawingPicture ConvertCompiledPicture(SKPicture shimPicture)
    {
        SkiaSvgModel model = CreateModel();

        DrawingPicture picture = model.Convert(shimPicture);
        if (picture == null) { return null; }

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
        if (SceneDocument == null || Model == null) { return false; }
        var transient = new HashSet<SKPicture>(System.Collections.Generic.ReferenceEqualityComparer.Instance);
        SKPicture recorded = SvgPartRenderer.Record(SceneDocument, states, transient, options, _assetLoader);
        picture = recorded == null ? null : Model.ConvertTransient(recorded, transient);
        return true;
    }

    //Converts a recording of the animated scene (call under RenderLock)
    private DrawingPicture ConvertFrame(SKPicture recorded, HashSet<SKPicture> transient)
    {
        if (recorded == null) { return null; }
        if (_frameModel == null || _frameModel.CachedCount > FrameCacheLimit)
        {
            _frameModel = CreateModel();
        }
        return _frameModel.ConvertTransient(recorded, transient);
    }

    //A render through the facade or a DrawingSvgShape: the filter reports the model held back
    //  while recording are released now, when the managed backend would raise them too
    partial void OnRendered()
    {
        Model?.FlushDeferredReports();
        _frameModel?.FlushDeferredReports();
    }

    //Whether the loaded document draws any text at all - recorded by the model while it
    //  converted the display list (the SkiaSharp picture cannot be walked afterwards)
    private bool DrawsText(DrawingPicture picture) => picture != null && Model != null && Model.DrawsText;
}
