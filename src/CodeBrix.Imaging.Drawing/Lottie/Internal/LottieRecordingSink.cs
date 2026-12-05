using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Lottie.Velato;
using CodeBrix.Imaging.Drawing.Paths;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//The sink that turns the evaluation's calls into plain-data draw commands. It also applies
//  TOP-LEVEL layers' blend modes: each layer is announced (BeginLayerGroup / EndLayerGroup), and at
//  nesting depth 0 the index is the layer's in the composition, so a layer with a blend mode is
//  wrapped in a group of that mode over the composition's frame
internal sealed class LottieRecordingSink : ILottieSink
{
    private readonly LottieComposition _composition;
    private readonly LottieArea _frameArea;
    private readonly LottieAffine _root;
    private readonly List<bool> _blendGroups = new List<bool>();
    private int _depth;

    public LottieRecordingSink(LottieComposition composition, LottieAffine root)
    {
        _composition = composition;
        _frameArea = LottieArea.FromRect(new LottieRect(0d, 0d, composition.Width, composition.Height));
        _root = root;
    }

    public List<LottieDrawCommand> Commands { get; } = new List<LottieDrawCommand>();

    public int Unsupported { get; private set; }

    //A colour component 0..1 as a byte (single precision, rounded half away from zero)
    internal static byte Channel(float v)
    {
        if (float.IsNaN(v)) { return 0; }
        return (byte)MathF.Round(Math.Clamp(v, 0f, 1f) * 255f, MidpointRounding.AwayFromZero);
    }

    private static float Unit(double v) => double.IsFinite(v) ? (float)Math.Clamp(v, 0d, 1d) : 0f;

    //An evaluated brush as a paint and an opacity (a solid colour opaque with its alpha as the
    //  opacity; a gradient with its alphas in the stops and opacity 1)
    internal static (LottiePaint Paint, float Opacity) ToPaint(LottieBrushValue brush)
    {
        if (!brush.IsGradient)
        {
            float a = float.IsNaN(brush.A) ? 0f : Math.Clamp(brush.A, 0f, 1f);
            return (new LottieSolidPaint(Color.FromRgb(Channel(brush.R), Channel(brush.G), Channel(brush.B))), a);
        }
        var stops = new LottieGradientStop[brush.Stops.Length];
        for (int i = 0; i < stops.Length; i++)
        {
            LottieStopValue s = brush.Stops[i];
            stops[i] = new LottieGradientStop(s.Offset, Color.FromRgba(Channel(s.R), Channel(s.G), Channel(s.B), Channel(s.A)));
        }
        if (brush.IsRadial)
        {
            return (new LottieRadialGradient(new PointF((float)brush.Start.X, (float)brush.Start.Y), (float)brush.Radius, stops), 1f);
        }
        return (new LottieLinearGradient(new PointF((float)brush.Start.X, (float)brush.Start.Y), new PointF((float)brush.End.X, (float)brush.End.Y), stops), 1f);
    }

    public void PushLayer(LottieBlendMode blend, float alpha, LottieAffine transform, LottieArea area)
    {
        Commands.Add(new LottieGroupCommand(float.IsNaN(alpha) ? 0f : Math.Clamp(alpha, 0f, 1f), blend, area, transform));
    }

    public void PushClipLayer(LottieAffine transform, LottieArea area)
    {
        if (!LottiePathMath.IsFinite(area.Elements))
        {
            //A clip that cannot be represented still has to be balanced by its pop: nothing shows
            Unsupported++;
            area = LottieArea.FromPath(new List<LottiePathElement>());
        }
        Commands.Add(new LottieClipCommand(area, transform));
    }

    public void PopLayer() => Commands.Add(LottiePopCommand.Instance);

    public void Draw(LottieStrokeValues stroke, LottieAffine transform, LottieBrushValue brush, bool evenOdd, List<LottiePathElement> path)
    {
        if (!LottiePathMath.IsFinite(path) || (brush.IsGradient && brush.Stops == null))
        {
            Unsupported++;
            return;
        }
        (LottiePaint paint, float opacity) = ToPaint(brush);
        LottiePathElement[] elements = path.ToArray();
        if (stroke == null)
        {
            Commands.Add(new LottieFillCommand(elements, transform, paint, opacity, evenOdd ? PathFillRule.EvenOdd : PathFillRule.NonZero));
            return;
        }
        var lottieStroke = new LottieStroke(paint, opacity, (float)stroke.Width, stroke.Cap, stroke.Join, (float)stroke.MiterLimit,
            stroke.Dashes, stroke.DashOffset);
        Commands.Add(new LottieStrokeCommand(elements, transform, lottieStroke));
    }

    public void DrawImage(LottieImageAssetModel image, LottieAffine transform, double alpha)
    {
        SizeF? size = image.Width is double w && image.Height is double h ? new SizeF((float)w, (float)h) : null;
        Commands.Add(new LottieImageCommand(image.Id, size, transform, Unit(alpha)));
    }

    public void BeginLayerGroup(string name, int index)
    {
        LottieBlendMode? blend = null;
        if (_depth == 0 && index >= 0 && index < _composition.Layers.Length) { blend = _composition.Layers[index].BlendMode; }
        if (blend.HasValue && blend.Value != LottieBlendMode.Normal)
        {
            Commands.Add(new LottieGroupCommand(1f, blend.Value, _frameArea, _root));
            _blendGroups.Add(true);
        }
        else
        {
            _blendGroups.Add(false);
        }
        _depth++;
    }

    public void EndLayerGroup()
    {
        _depth = Math.Max(0, _depth - 1);
        if (_blendGroups.Count > 0)
        {
            bool wrapped = _blendGroups[_blendGroups.Count - 1];
            _blendGroups.RemoveAt(_blendGroups.Count - 1);
            if (wrapped) { Commands.Add(LottiePopCommand.Instance); }
        }
    }
}
