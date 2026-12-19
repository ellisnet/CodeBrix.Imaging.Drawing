using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Lottie;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// LOTTIE animations as session elements, played as a function of the session's time beside ordinary elements.
/// Left: transforms and parenting, looping (the default). Middle: shapes (rounded rectangle, star, morphing path,
/// marching dashes), ping-ponging. Right: trim paths and a repeater with only frames 10 to 40 played, looped, at half
/// speed - and the whole element fading and turning like any other element, with a ring and a badge drawn by the
/// session itself over it.
/// </summary>
internal sealed class LottieScene : DemoScene
{
    private readonly DrawingSession session;
    private readonly List<DrawingLottie> documents = new List<DrawingLottie>();

    /// <summary>Loads the three documents and places them.</summary>
    public LottieScene()
    {
        session = CreateFrameSession();
        DrawingLayer art = session.AddLayer("Art", Ink);
        session.ActiveLayer = art;

        session.DrawLottie(Load("features-transforms.json"), new RectangleF(40, 130, 360, 360));
        Label(art, session, "Loop (default): parenting, skew, eased squash", 40, 520, 14, Dim);

        session.DrawLottie(Load("features-shapes.json"), new RectangleF(460, 130, 360, 360), DrawingLottieAspect.Meet,
            LottiePlayOptions.Playing(LottiePlayback.PingPong));
        Label(art, session, "PingPong: shapes, path morph, dashes", 460, 520, 14, Dim);

        DrawingLottieShape range = session.DrawLottie(Load("features-trim-repeater.json"), new RectangleF(880, 130, 360, 360),
            DrawingLottieAspect.Meet, new LottiePlayOptions { Range = LottieRange.Frames(10, 40), Speed = 0.5 });
        range.Transform = DrawingTransform.Identity.WithAnchor(new PointF(1060, 310));
        session.Animations.Bind(range, AnimatedProperty.Rotation, new FloatTrack { { 0, -12f }, { 8, 12f, EasingKind.SineInOut } });
        session.Animations.Bind(range, AnimatedProperty.Opacity, new FloatTrack { { 0, 1f }, { 4, 0.45f, EasingKind.SineInOut }, { 8, 1f, EasingKind.SineInOut } });
        //Ordinary session elements drawn over the third animation: a ring and a badge
        art.AddShape(new CircleShape(1060, 310, 176, 4, Accent));
        art.AddShape(new RectangleShape(980, 466, 160, 30, 1, Color.FromRgb(40, 46, 80), isFilled: true, cornerRadius: 8));
        art.AddShape(new TextShape("session elements", 1060, 487, 14, session.Fonts, Ink, TextAlign.Center));
        Label(art, session, "Frames(10, 40) at Speed 0.5; turned and faded", 880, 520, 14, Dim);

        Label(art, session, "DrawingLottie.Load + session.DrawLottie(lottie, destination, aspect, LottiePlayOptions): a pure function of the session's time",
            40, 600, 14, Ink);
    }

    /// <inheritdoc />
    public override string Name => "lottie";

    /// <inheritdoc />
    public override string Title => "Lottie animations as elements";

    /// <inheritdoc />
    public override string Description => "DrawingLottie / DrawingLottieShape with LottiePlayOptions (Loop, PingPong, a frame range at half speed)";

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
        foreach (DrawingLottie document in documents) document.Dispose();
    }

    private DrawingLottie Load(string name)
    {
        DrawingLottie lottie = DrawingLottie.Load(Path.Combine(AppContext.BaseDirectory, "assets", "Lottie", name));
        documents.Add(lottie);
        return lottie;
    }
}
