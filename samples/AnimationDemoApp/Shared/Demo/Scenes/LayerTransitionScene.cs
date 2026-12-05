using System;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// TRANSITIONS BETWEEN LAYERS of one session (<see cref="DrawingSession.SetLayerTransition(string, string, DrawingTransition, Func{double, float})" />):
/// a "Day" and a "Night" layer of the same view, the incoming one shown over the outgoing one at a fraction of the
/// session's time. Three in turn: a soft iris opening from the moon, a fade through cream back to day, and a push to
/// night. They work in live renders and every export alike.
/// </summary>
internal sealed class LayerTransitionScene : DemoScene
{
    private readonly DrawingSession session;

    /// <summary>Builds the two layers.</summary>
    public LayerTransitionScene()
    {
        session = CreateSession(DemoFrame.Width, DemoFrame.Height, Backdrop);
        AddView("Day", Color.FromRgb(90, 160, 230), Color.FromRgb(200, 230, 250), Color.FromRgb(255, 220, 90), Color.FromRgb(80, 150, 70));
        AddView("Night", Color.FromRgb(10, 14, 40), Color.FromRgb(40, 50, 100), Color.FromRgb(235, 235, 220), Color.FromRgb(20, 50, 40));
        DrawingLayer captions = session.AddLayer("Captions", Ink);
        captions.AddShape(new RectangleShape(0, 674, DemoFrame.Width, 46, 1, Color.FromRgba(18, 20, 30, 200), isFilled: true));
        captions.AddShape(new AnimatedShape(t => new TextShape(Caption(t), 32, 704, 16, session.Fonts, Color.White)));
        //The header last, on its own band: a fade through a colour covers the whole frame of the layers below it
        AddHeader(session, true);
    }

    /// <inheritdoc />
    public override string Name => "layer-transitions";

    /// <inheritdoc />
    public override string Title => "Transitions between layers";

    /// <inheritdoc />
    public override string Description => "DrawingSession.SetLayerTransition: Iris (soft), FadeThroughColor, Push - the incoming layer over the outgoing one";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        if (seconds < 2.7)
        {
            session.SetLayerTransition("Day", "Night", DrawingTransition.Iris(new PointF(980, 230), 60f, DrawingWipeProfile.Smooth),
                t => Progress(t, 0.3, 2.4));
        }
        else if (seconds < 5.4)
        {
            session.SetLayerTransition("Night", "Day", DrawingTransition.FadeThroughColor(Color.FromRgb(250, 240, 215)),
                t => Progress(t, 3.0, 5.1));
        }
        else
        {
            session.SetLayerTransition("Day", "Night", DrawingTransition.Push(DrawingTransitionDirection.Right), t => Progress(t, 5.7, 7.7));
        }

        session.Time = seconds;
        ExportFrame(session, rgba);
    }

    /// <inheritdoc />
    public override void Dispose() => session.Dispose();

    private static float Progress(double seconds, double from, double to)
        => (float)Easing.CubicInOut(Math.Clamp((seconds - from) / (to - from), 0, 1));

    private static string Caption(double t)
        => t < 2.7 ? "Day -> Night: DrawingTransition.Iris(moon, softness 60, Smooth)"
            : t < 5.4 ? "Night -> Day: DrawingTransition.FadeThroughColor(cream)"
            : "Day -> Night: DrawingTransition.Push(Right)";

    private void AddView(string name, Color skyTop, Color skyBottom, Color light, Color ground)
    {
        DrawingLayer layer = session.AddLayer(name, Ink);
        layer.AddShape(new RectangleShape(0, ContentTop, DemoFrame.Width, DemoFrame.Height - ContentTop,
            new LinearGradientFill(new PointF(0, ContentTop), new PointF(0, 520), skyTop, skyBottom)));
        layer.AddShape(new CircleShape(980, 230, 64, 1, light, isFilled: true));
        layer.AddShape(new PathShape(PathGeometry.Parse("M0 540 C 200 430 460 520 700 470 C 900 430 1100 500 1280 450 L 1280 720 L 0 720 Z"), ground));
        layer.AddShape(new RectangleShape(200, 470, 130, 100, 1, Color.FromRgb(180, 80, 60), isFilled: true));
        layer.AddShape(new RectangleShape(250, 500, 30, 40, 1, name == "Night" ? Color.FromRgb(255, 210, 100) : Color.FromRgb(60, 40, 40), isFilled: true));
    }
}
