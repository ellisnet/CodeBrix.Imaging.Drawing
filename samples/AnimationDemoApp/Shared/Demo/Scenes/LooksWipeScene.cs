using System;
using System.Collections.Generic;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// Render-time LOOKS and WIPES between them. One session - a little landscape - is drawn three ways without being
/// changed: as authored, as a LINE drawing (<see cref="SessionPaint.Line" />, fixed-width pencil on paper) and FLAT
/// (<see cref="SessionPaint.Flat" />: every fill one colour, a gradient its average). A <see cref="SessionWipe" />
/// carries the frame from one look to the next: a soft wipe at 30 degrees, an iris opening from the sun, and a hard
/// vertical edge. The header and the captions are listed in AuthoredLayers, so no look repaints them.
/// </summary>
internal sealed class LooksWipeScene : DemoScene
{
    private readonly DrawingSession session;
    private readonly SessionRenderOptions authored;
    private readonly SessionRenderOptions line;
    private readonly SessionRenderOptions flat;

    /// <summary>Builds the landscape and the three looks.</summary>
    public LooksWipeScene()
    {
        session = CreateFrameSession();
        DrawingLayer land = session.AddLayer("Land", Ink);
        land.AddShape(new RectangleShape(0, ContentTop, DemoFrame.Width, 420,
            new LinearGradientFill(new PointF(0, ContentTop), new PointF(0, 516), Color.FromRgb(50, 90, 190), Color.FromRgb(250, 180, 120))));
        DrawingShape sun = new CircleShape(0, 0, 70, new RadialGradientFill(new PointF(0, 0), 70, Color.FromRgb(255, 245, 190), Color.FromRgb(255, 170, 60)));
        land.AddShape(sun);
        session.Animations.Bind(sun, AnimatedProperty.Position, new PointTrack { { 0, new PointF(940, 330) }, { 8, new PointF(980, 230), EasingKind.SineOut } });
        land.AddShape(new PathShape(PathGeometry.Parse("M0 520 C 220 380 420 470 640 430 C 860 390 1040 470 1280 400 L 1280 720 L 0 720 Z"),
            new LinearGradientFill(new PointF(0, 400), new PointF(0, 720), Color.FromRgb(90, 160, 80), Color.FromRgb(30, 70, 40))));
        land.AddShape(new PathShape(PathGeometry.Parse("M0 610 C 300 520 600 640 900 560 C 1060 520 1180 560 1280 540 L 1280 720 L 0 720 Z"),
            Color.FromRgb(50, 110, 60)));
        land.AddShape(new RectangleShape(260, 430, 150, 110, 1, Color.FromRgb(210, 90, 60), isFilled: true));
        land.AddShape(new PathShape(PathGeometry.FromPoints(new[] { new PointF(245, 432), new PointF(335, 360), new PointF(425, 432) }, true), Color.FromRgb(120, 50, 40)));
        land.AddShape(new RectangleShape(316, 480, 40, 60, 1, Color.FromRgb(70, 40, 30), isFilled: true));
        land.AddShape(new TextShape("LOOKS", 640, 300, 96, session.Fonts,
            new LinearGradientFill(new PointF(480, 220), new PointF(800, 300), Color.FromRgb(255, 255, 255), Color.FromRgb(255, 210, 120)), TextAlign.Center, 0f, null, true));

        DrawingLayer captions = session.AddLayer("Captions", Ink);
        captions.AddShape(new RectangleShape(0, 674, DemoFrame.Width, 46, 1, Color.FromRgba(18, 20, 30, 200), isFilled: true));
        captions.AddShape(new AnimatedShape(t => new TextShape(Caption(t), 32, 704, 16, session.Fonts, Color.White)));

        var authoredLayers = new List<string> { "Header", "Captions" };
        authored = new SessionRenderOptions();
        line = new SessionRenderOptions
        {
            Paint = SessionPaint.Line(new LinePaint(new PathStrokeStyle(1.6f).WithWidthMode(StrokeWidthMode.Fixed), Color.FromRgb(40, 40, 50),
                Color.FromRgb(246, 242, 232))),
        };
        flat = new SessionRenderOptions { Paint = SessionPaint.Flat };
        foreach (string name in authoredLayers)
        {
            line.AuthoredLayers.Add(name);
            flat.AuthoredLayers.Add(name);
        }
    }

    /// <inheritdoc />
    public override string Name => "looks-wipes";

    /// <inheritdoc />
    public override string Title => "Looks and wipes between them";

    /// <inheritdoc />
    public override string Description => "SessionRenderOptions.Paint (Line, Flat; AuthoredLayers) and SessionWipe with WipeEdge.Line / Circle and a soft edge";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        session.Time = seconds;
        if (seconds < 2.7)
        {
            //Flat into the authored drawing, a soft edge at 30 degrees
            var wipe = new SessionWipe(Progress(seconds, 0.3, 2.4), WipeEdge.Line(30f), 90f);
            LiveFrame.Wipe(wipe, session, flat, session, authored, rgba);
        }
        else if (seconds < 5.4)
        {
            //An iris opening from the sun: the line drawing into flat colour
            var wipe = new SessionWipe(Progress(seconds, 3.0, 5.1), WipeEdge.Circle(new PointF(960, 280)), 40f);
            LiveFrame.Wipe(wipe, session, line, session, flat, rgba);
        }
        else
        {
            //A hard edge, left to right: authored into the line drawing
            var wipe = new SessionWipe(Progress(seconds, 5.7, 7.7), WipeEdge.Line(0f), 0f);
            LiveFrame.Wipe(wipe, session, authored, session, line, rgba);
        }
    }

    /// <inheritdoc />
    public override void Dispose() => session.Dispose();

    private static float Progress(double seconds, double from, double to)
        => (float)Easing.SineInOut(Math.Clamp((seconds - from) / (to - from), 0, 1));

    private static string Caption(double t)
        => t < 2.7 ? "SessionWipe(progress, WipeEdge.Line(30), softness 90): Flat -> as authored"
            : t < 5.4 ? "SessionWipe(progress, WipeEdge.Circle(sun), softness 40): Line (pencil on paper) -> Flat"
            : "SessionWipe(progress, WipeEdge.Line(0), softness 0): as authored -> Line";
}
