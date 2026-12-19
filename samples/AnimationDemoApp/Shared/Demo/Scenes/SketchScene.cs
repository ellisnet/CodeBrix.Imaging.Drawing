using System;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// Hand-drawn lines and paint going on. Left: a house drawn as clean paths, then the same paths through
/// <see cref="PathGeometry.Sketch" /> - one pass, and three passes of a rougher hand - BOILING: the sketch options
/// are <see cref="SketchOptions.Boiled" /> by the time, so the line redraws itself ten (and six) times a second like a
/// drawn film, and a paused clock freezes it. Right: single <see cref="BrushStrokeShape" />s painting themselves on
/// through their Progress (0..1), one after another.
/// </summary>
internal sealed class SketchScene : DemoScene
{
    private readonly DrawingSession session;

    /// <summary>Builds the houses and the brushstrokes.</summary>
    public SketchScene()
    {
        session = CreateFrameSession();
        DrawingLayer art = session.AddLayer("Art", Ink);
        PathGeometry house = House(new PointF(40, 160));
        art.AddShape(new PathShape(house, new PathStrokeStyle(2.5f), Ink));
        Label(art, session, "the path", 40, 470, 14, Dim);

        var light = new SketchOptions { Roughness = 2.5f, WobbleLength = 26, Seed = 7 };
        PathGeometry second = House(new PointF(300, 160));
        art.AddShape(new AnimatedShape(t => new PathShape(second.Sketch(light.Boiled(t, 10f)), new PathStrokeStyle(2.5f), Ink)));
        Label(art, session, "Sketch(), boiled 10/s", 300, 470, 14, Dim);

        var rough = new SketchOptions { Roughness = 4f, WobbleLength = 22, Passes = 3, Seed = 3 };
        PathGeometry third = House(new PointF(560, 160));
        art.AddShape(new AnimatedShape(t => new PathShape(third.Sketch(rough.Boiled(t, 6f)), new PathStrokeStyle(1.6f), Accent)));
        Label(art, session, "Passes 3, Roughness 4, boiled 6/s", 560, 470, 14, Dim);

        //Brushstrokes painting on, staggered: Progress 0 -> 1
        Color[] paints = { Color.FromRgb(214, 80, 60), Color.FromRgb(240, 180, 60), Color.FromRgb(70, 160, 110), Color.FromRgb(70, 120, 210), Color.FromRgb(160, 90, 200) };
        for (int i = 0; i < paints.Length; i++)
        {
            var stroke = new BrushStrokeShape(1010, 180 + (i * 84), 330, 50, (i % 2 == 0) ? -3f : 3f, 0.05f * ((i % 2 == 0) ? 1 : -1), color: paints[i]);
            art.AddShape(stroke);
            double start = 0.4 + (i * 0.9);
            session.Animations.Bind(stroke, AnimatedProperty.Progress, new FloatTrack { { start, 0f }, { start + 1.4, 1f, EasingKind.CubicOut } });
        }

        Label(art, session, "BrushStrokeShape.Progress, staggered", 830, 620, 14, Dim);
        Label(art, session, "The same options and time always give the same line: seek anywhere, pause to freeze the boil.", 40, 690, 14, Dim);
    }

    /// <inheritdoc />
    public override string Name => "sketch";

    /// <inheritdoc />
    public override string Title => "Sketched, boiling lines and paint going on";

    /// <inheritdoc />
    public override string Description => "PathGeometry.Sketch with SketchOptions.Boiled(time, rate); BrushStrokeShape.Progress bound to tracks";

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
    public override void Dispose() => session.Dispose();

    //A house of straight lines and one round window, 220 x 280 from the corner
    private static PathGeometry House(PointF at)
    {
        float x = at.X, y = at.Y;
        PathGeometry walls = new PathGeometryBuilder()
            .MoveTo(new PointF(x + 10, y + 120)).LineTo(new PointF(x + 110, y + 20)).LineTo(new PointF(x + 210, y + 120))
            .MoveTo(new PointF(x + 30, y + 100)).LineTo(new PointF(x + 30, y + 280)).LineTo(new PointF(x + 190, y + 280)).LineTo(new PointF(x + 190, y + 100))
            .MoveTo(new PointF(x + 90, y + 280)).LineTo(new PointF(x + 90, y + 200)).LineTo(new PointF(x + 130, y + 200)).LineTo(new PointF(x + 130, y + 280))
            .Build();
        return PathGeometry.Combine(walls, PathGeometry.Circle(new PointF(x + 110, y + 140), 22));
    }
}
