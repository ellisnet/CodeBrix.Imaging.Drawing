using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;
#if DEMO_NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// SVG documents that animate THEMSELVES, and the opt-in static additions - in both packages, from the same code
/// (only the using differs). Top: a SMIL document (colour, rotation, motion along a path) and a CSS @keyframes
/// document, each simply drawn as an element - a session plays a document's own animation at the session's time by
/// default; then the SMIL document again at half speed (DocumentTimeScale) with per-part overrides ON TOP of its own
/// animation (the sun scaled, the planet faded). Bottom: mix-blend-mode off and on (<see cref="DrawingSvgFeatures" />,
/// set before loading), non-scaling strokes while the whole element grows and shrinks, and text on a path.
/// </summary>
internal sealed class SvgAnimatedScene : DemoScene
{
    private const float PanelWidth = 360;
    private const float PanelHeight = 240;
    private static readonly float[] Columns = { 40, 460, 880 };
    private static readonly float[] Rows = { 116, 398 };

    private readonly DrawingSession session;
    private readonly List<DrawingSvg> documents = new List<DrawingSvg>();

    /// <summary>Loads the documents and places them.</summary>
    public SvgAnimatedScene()
    {
        session = CreateFrameSession();
        DrawingLayer art = session.AddLayer("Art", Ink);
        session.ActiveLayer = art;

        session.DrawSvg(Load("anim-smil-orbit.svg"), Panel(0, 0));
        Caption(art, 0, 0, "SMIL: animate, animateTransform, animateMotion - played by default");

        session.DrawSvg(Load("anim-css-spinner.svg"), Panel(1, 0));
        Caption(art, 1, 0, "CSS @keyframes in the document's <style>");

        DrawingSvgShape tuned = session.DrawSvg(Load("anim-smil-orbit.svg"), Panel(2, 0));
        tuned.DocumentTimeScale = 0.5;
        tuned.GetPart("sun").Pivot = new PointF(120, 80);
        tuned.BindPart(session.Animations, "sun", AnimatedProperty.Scale, new FloatTrack { { 0, 1f }, { 2, 1.6f, EasingKind.SineInOut }, { 4, 1f, EasingKind.SineInOut }, { 6, 1.6f, EasingKind.SineInOut }, { 8, 1f, EasingKind.SineInOut } });
        tuned.BindPart(session.Animations, "planet", AnimatedProperty.Opacity, new FloatTrack { { 0, 1f }, { 4, 0.2f }, { 8, 1f } });
        Caption(art, 2, 0, "half speed; parts sun (Scale) and planet (Opacity) bound on top");

        RectangleF blend = Panel(0, 1);
        session.DrawSvg(Load("blend-modes.svg"), new RectangleF(blend.X, blend.Y, PanelWidth, PanelHeight / 2));
        session.DrawSvg(Load("blend-modes.svg", DrawingSvgFeatures.MixBlendModes), new RectangleF(blend.X, blend.Y + (PanelHeight / 2), PanelWidth, PanelHeight / 2));
        Caption(art, 0, 1, "mix-blend-mode: Features None (top), MixBlendModes (below)");

        RectangleF strokes = Panel(1, 1);
        DrawingSvgShape grows = session.DrawSvg(Load("non-scaling-stroke.svg", DrawingSvgFeatures.NonScalingStrokes),
            new RectangleF(strokes.X + 60, strokes.Y + 60, 240, 120));
        grows.Transform = DrawingTransform.Identity.WithAnchor(new PointF(strokes.X + 180, strokes.Y + 120));
        session.Animations.Bind(grows, AnimatedProperty.Scale, new FloatTrack { { 0, 1f }, { 4, 1.45f, EasingKind.SineInOut }, { 8, 1f, EasingKind.SineInOut } });
        Caption(art, 1, 1, "NonScalingStrokes: the right square and the red curve keep their width");

        DrawingSvg textPath = new DrawingSvg();
        textPath.Fonts.RegisterFont(Path.Combine(AppContext.BaseDirectory, "assets", "Fonts", "OpenSans-Regular.ttf"));
        if (!textPath.Load(Asset("text-path.svg"))) throw new InvalidOperationException("text-path.svg did not load.");
        documents.Add(textPath);
        session.DrawSvg(textPath, Panel(2, 1));
        Caption(art, 2, 1, "textPath: glyphs placed along paths (Open Sans)");
    }

    /// <inheritdoc />
    public override string Name => "svg-animated";

    /// <inheritdoc />
    public override string Title => "SVG: self-animating documents and the opt-in additions";

    /// <inheritdoc />
    public override string Description => "DrawingSvgShape plays SMIL and CSS by default; DocumentTimeScale, BindPart on top; DrawingSvg.Features; textPath";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        session.Time = seconds;
        ExportFrame(session, rgba);
    }

    /// <inheritdoc />
    public override DrawingSession GetFrameSession(double seconds)
    {
        session.Time = seconds;
        return session;
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        session.Dispose();
        foreach (DrawingSvg document in documents) document.Dispose();
    }

    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "assets", "Svg", name);

    private static RectangleF Panel(int column, int row) => new RectangleF(Columns[column], Rows[row], PanelWidth, PanelHeight);

    private void Caption(DrawingLayer layer, int column, int row, string text)
        => Label(layer, session, text, Columns[column], Rows[row] + PanelHeight + 18, 13, Dim);

    private DrawingSvg Load(string name, DrawingSvgFeatures features = DrawingSvgFeatures.None)
    {
        var svg = new DrawingSvg { Features = features };
        if (!svg.Load(Asset(name))) throw new InvalidOperationException(name + " did not load.");
        documents.Add(svg);
        return svg;
    }
}
