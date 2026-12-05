using System;
using System.Collections.Generic;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Formations;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// A STROKE MORPH: one finished painting turning into another stroke by stroke. Both paintings are planned from
/// pictures drawn in code (the harbour, then flowers at dusk); <see cref="BrushStrokeMorph.Pair" /> pairs their strokes
/// once, and <see cref="BrushStrokesShape.Morph" /> draws the pairs sliding, turning and changing colour (in Oklab) at
/// the bound MorphFraction - spread as a wave from top to bottom. Strokes without a partner paint themselves off or
/// on. The layer's <see cref="SurfaceFinish" /> lights the paint's thickness; its light swings round as the morph runs.
/// </summary>
internal sealed class StrokeMorphScene : DemoScene
{
    private const int PaintWidth = 880;
    private const int PaintHeight = 495;

    private readonly DrawingSession session;
    private readonly DrawingLayer paint;

    /// <summary>Plans both paintings and pairs them.</summary>
    public StrokeMorphScene()
    {
        BrushStrokeSet harbour = Whole(PaintingKit.Layout(PaintingKit.Harbour(PaintWidth, PaintHeight), 3));
        BrushStrokeSet flowers = Whole(PaintingKit.Layout(PaintingKit.Flowers(PaintWidth, PaintHeight), 5));
        BrushStrokeMorph morph = BrushStrokeMorph.Pair(harbour, flowers, new StrokePairingOptions { SearchRadius = 40f, ColorWeight = 0.5f, Seed = 3 });

        session = CreateFrameSession();
        DrawingLayer notes = session.AddLayer("Notes", Ink);
        Label(notes, session, string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "BrushStrokeMorph.Pair: {0:N0} -> {1:N0} strokes, {2:N0} paired; BrushStrokesShape.Morph(morph, spread order top to bottom, spread 0.4)",
            harbour.Count, flowers.Count, morph.PairedCount), 32, 650, 14, Ink);
        Label(notes, session, "MorphFraction bound to a track (scrubbable); SurfaceFinish with its light angle moved each frame", 32, 672, 14, Dim);

        paint = session.AddLayer("Paint", Ink);
        float x = (DemoFrame.Width - PaintWidth) / 2f;
        paint.AddShape(new RectangleShape(x, 120, PaintWidth, PaintHeight, 1, Color.FromRgb(236, 228, 210), isFilled: true));
        BrushStrokesShape shape = BrushStrokesShape.Morph(morph, new BrushStrokesOptions { HeadSoftness = 0.1f }, new DirectionalArrivalOrder(90f, 0.1f), 0.4f);
        shape.Tips = PaintingKit.BristleTips();
        shape.Transform = DrawingTransform.Translate(x, 120);
        paint.AddShape(shape);
        session.Animations.Bind(shape, AnimatedProperty.MorphFraction, new FloatTrack { { 0.8, 0f }, { 7.2, 1f, EasingKind.SineInOut } });
    }

    /// <inheritdoc />
    public override string Name => "stroke-morph";

    /// <inheritdoc />
    public override string Title => "One painting turning into another, stroke by stroke";

    /// <inheritdoc />
    public override string Description => "BrushStrokeMorph.Pair + BrushStrokesShape.Morph with a spread; AnimatedProperty.MorphFraction; SurfaceFinish impasto";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        session.Time = seconds;
        paint.SurfaceFinish = new SurfaceFinish
        {
            LightAngle = 200f + (float)(seconds * 12),
            Relief = 0.8f,
            Impasto = 1.2f,
            Gloss = 0.2f,
            Weave = new CanvasWeave { Spacing = 4f },
        };
        ExportFrame(session, rgba);
    }

    /// <inheritdoc />
    public override void Dispose() => session.Dispose();

    //A finished painting: every stroke whole from the start (records keep the layout's Always times)
    private static BrushStrokeSet Whole(IReadOnlyList<IReadOnlyList<BrushStrokeRecord>> bands)
    {
        var all = new List<BrushStrokeRecord>();
        foreach (IReadOnlyList<BrushStrokeRecord> band in bands) all.AddRange(band);
        return new BrushStrokeSet(all);
    }
}
