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
/// The three <see cref="StrokeWidthMode" />s side by side: the same dashed star in each, stretched unevenly by its
/// own animated scale while the camera zooms in and out. ScalesWithElement (the default) thickens and distorts with
/// every transform; Fixed keeps one even width in the drawing's units, so only the camera (the view) scales it;
/// OutputPixels keeps the width in pixels of the rendered frame whatever the transforms and the camera do.
/// </summary>
internal sealed class StrokeWidthScene : DemoScene
{
    private static readonly StrokeWidthMode[] Modes = { StrokeWidthMode.ScalesWithElement, StrokeWidthMode.Fixed, StrokeWidthMode.OutputPixels };

    private readonly DrawingSession session;

    /// <summary>Builds the three stars, their scale tracks and the camera's zoom.</summary>
    public StrokeWidthScene()
    {
        session = CreateFrameSession();
        session.GetLayer("Header").Parallax = 0f;
        DrawingLayer labels = session.AddLayer("Labels", Ink);
        labels.Parallax = 0f;
        DrawingLayer stars = session.AddLayer("Stars", Accent);
        for (int i = 0; i < Modes.Length; i++)
        {
            var center = new PointF(300 + (i * 340), 400);
            Label(labels, session, Modes[i].ToString(), center.X, 140, 20, Ink, TextAlign.Center);
            var style = new PathStrokeStyle(6f, PathStrokeCap.Round, PathStrokeJoin.Round, 4f, new[] { 18f, 10f }, 0f, Modes[i]);
            var star = new PathShape(PathGeometry.Star(center, 110, 46, 5), style, Accent)
            {
                Transform = DrawingTransform.Identity.WithAnchor(center),
            };
            stars.AddShape(star);
            //An uneven stretch of the element itself: wide and flat, then tall and narrow
            session.Animations.Bind(star, AnimatedProperty.ScaleX, new FloatTrack { { 0, 1f }, { 2, 1.35f, EasingKind.SineInOut }, { 4, 0.6f, EasingKind.SineInOut }, { 6, 1f, EasingKind.SineInOut } });
            session.Animations.Bind(star, AnimatedProperty.ScaleY, new FloatTrack { { 0, 1f }, { 2, 0.6f, EasingKind.SineInOut }, { 4, 1.4f, EasingKind.SineInOut }, { 6, 1f, EasingKind.SineInOut } });
        }

        Label(labels, session, "element scale x/y animated; camera zoom 1 -> 1.3 -> 0.85 -> 1 (labels and header at parallax 0)", 32, 690, 14, Dim);
        session.Camera = new DrawingCamera();
        session.Animations.Bind(session.Camera, AnimatedProperty.Scale, new FloatTrack
        {
            { 0, 1f }, { 3, 1.3f, EasingKind.CubicInOut }, { 6, 0.85f, EasingKind.CubicInOut }, { 8, 1f, EasingKind.CubicInOut },
        });
    }

    /// <inheritdoc />
    public override string Name => "stroke-widths";

    /// <inheritdoc />
    public override string Title => "Stroke width modes";

    /// <inheritdoc />
    public override string Description => "PathStrokeStyle widthMode: ScalesWithElement, Fixed (drawing units, the camera still scales) and OutputPixels";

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
}
