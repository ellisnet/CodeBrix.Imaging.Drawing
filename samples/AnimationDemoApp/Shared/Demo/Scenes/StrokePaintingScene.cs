using System;
using System.Globalization;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// A STROKE-SET PAINTING planned from a picture and painted on, as one element drawn by the library's stroke
/// rasteriser. The picture (drawn in code, shown small on the left) gives a direction field (its edges, with noise
/// where they are weak), a detail map and a two-band stroke layout; a painting timeline schedules a block-in swept
/// from top to bottom and then the fine detail dark to light. Each stroke's colour is PICKED from the picture as it is
/// drawn (<see cref="StrokePickup" />, five taps, a little of its own colour kept), and the painting layer has a
/// <see cref="SurfaceFinish" /> - canvas weave and paint thickness (impasto) lit from the upper left.
/// </summary>
internal sealed class StrokePaintingScene : DemoScene
{
    private const int PaintWidth = 880;
    private const int PaintHeight = 495;
    private const float PaintX = 368;
    private const float PaintY = 120;

    private readonly DrawingSession session;
    private readonly BrushStrokesShape painting;
    private readonly int strokes;
    private readonly ImageSource thumbnail;

    /// <summary>Plans the painting.</summary>
    public StrokePaintingScene()
    {
        DrawingPlaneImage picture = PaintingKit.Harbour(PaintWidth, PaintHeight);
        BrushStrokeSet set = PaintingKit.Schedule(PaintingKit.Layout(picture, 3), 0.3);
        strokes = set.Count;

        session = CreateFrameSession();
        DrawingLayer side = session.AddLayer("Side", Ink);
        thumbnail = ImageSource.FromPlaneImage(picture);
        side.AddShape(new ImageShape(thumbnail, new RectangleF(32, 120, 300, 169)));
        Label(side, session, "the picture (drawn in code)", 32, 310, 14, Dim);
        Label(side, session, "DirectionField.FromPicture + FromNoise,", 32, 360, 14, Ink);
        Label(side, session, "DetailMap.FromPictureEdges,", 32, 382, 14, Ink);
        Label(side, session, "StrokeLayout.Fill (two bands),", 32, 404, 14, Ink);
        Label(side, session, "PaintingTimeline: block-in, detail;", 32, 426, 14, Ink);
        Label(side, session, "StrokePickup from the picture;", 32, 448, 14, Ink);
        Label(side, session, "SurfaceFinish (weave + impasto)", 32, 470, 14, Ink);
        side.AddShape(new AnimatedShape(t => new TextShape(string.Format(CultureInfo.InvariantCulture, "{0:N0} of {1:N0} strokes started",
            set.StartedCountAt(t), strokes), 32, 520, 15, session.Fonts, Accent)));

        DrawingLayer paint = session.AddLayer("Paint", Ink);
        paint.AddShape(new RectangleShape(PaintX, PaintY, PaintWidth, PaintHeight, 1, Color.FromRgb(236, 228, 210), isFilled: true));
        painting = new BrushStrokesShape(set, new BrushStrokesOptions { HeadSoftness = 0.1f })
        {
            Tips = PaintingKit.BristleTips(),
            Pickup = new StrokePickup(StrokeColorSource.FromPlaneImage(picture), new RectangleF(0, 0, PaintWidth, PaintHeight)) { OwnWeight = 0.15f },
            Transform = DrawingTransform.Translate(PaintX, PaintY),
        };
        paint.AddShape(painting);
        paint.SurfaceFinish = new SurfaceFinish { Relief = 0.7f, Impasto = 1f, Weave = new CanvasWeave { Spacing = 4f } };
    }

    /// <inheritdoc />
    public override string Name => "stroke-painting";

    /// <inheritdoc />
    public override string Title => "A painting planned from a picture and painted on";

    /// <inheritdoc />
    public override string Description => "BrushStrokesShape of a planned BrushStrokeSet: direction field, layout, timeline, colour picked from the picture, surface finish";

    /// <inheritdoc />
    public override double DurationSeconds => 9;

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
        thumbnail.Dispose();
    }
}
