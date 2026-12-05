using System;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// Blend modes at three levels. Top row: each of the seven <see cref="SessionBlendMode" />s on a LAYER of its own -
/// two moving discs blended over a rainbow band below them. Middle row: the same seven on ELEMENTS (each disc's own
/// BlendMode at opacity 0.85) on one layer, over the band drawn earlier on that layer. Bottom: a second session (a
/// title card) laid over the finished frame in a live render with <see cref="SessionRenderOptions" /> - Screen at a
/// pulsing opacity, which fades the card's background too.
/// </summary>
internal sealed class BlendModeScene : DemoScene
{
    private static readonly SessionBlendMode[] Modes =
    {
        SessionBlendMode.Normal, SessionBlendMode.Multiply, SessionBlendMode.Screen, SessionBlendMode.Overlay,
        SessionBlendMode.Darken, SessionBlendMode.Lighten, SessionBlendMode.Add,
    };

    private const float PanelWidth = 168;
    private const float PanelGap = 10;
    private const float Left = 32;

    private readonly DrawingSession session;
    private readonly DrawingSession card;

    /// <summary>Builds both rows and the title card.</summary>
    public BlendModeScene()
    {
        session = CreateFrameSession();
        DrawingLayer bands = session.AddLayer("Bands", Ink);
        DrawingLayer elements = session.AddLayer("Elements", Ink);
        for (int i = 0; i < Modes.Length; i++)
        {
            float x = Left + (i * (PanelWidth + PanelGap));
            Label(bands, session, Modes[i].ToString(), x + (PanelWidth / 2), 126, 14, Ink, TextAlign.Center);
            bands.AddShape(Band(x, 136));
            elements.AddShape(Band(x, 330));

            //Top row: one layer per mode, holding two discs that drift across the panel
            DrawingLayer layer = session.AddLayer("Mode " + i, Ink);
            layer.BlendMode = Modes[i];
            AddDiscs(layer, x, 136, SessionBlendMode.Normal, 1f);

            //Middle row: the same mode on the elements themselves
            AddDiscs(elements, x, 330, Modes[i], 0.85f);
        }

        DrawingLayer notes = session.AddLayer("Notes", Dim);
        Label(notes, session, "DrawingLayer.BlendMode - each layer is finished, then put down in its mode over the layers below", Left, 322, 13, Dim);
        Label(notes, session, "DrawingElement.BlendMode at Opacity 0.85 - blends with what was drawn before it on its own layer", Left, 516, 13, Dim);
        Label(notes, session, "SessionRenderOptions { BlendMode = Screen, Opacity } - a whole second session laid over this frame in a live render",
            Left, 548, 13, Dim);

        //The title card: its own session, its own background, drawn over the frame each frame
        card = CreateSession(DemoFrame.Width, DemoFrame.Height, Color.FromRgb(30, 20, 60));
        DrawingLayer art = card.AddLayer("Card", Ink);
        art.AddShape(new RectangleShape(0, 560, DemoFrame.Width, 160,
            new LinearGradientFill(new PointF(0, 560), new PointF(DemoFrame.Width, 720), Color.FromRgb(255, 120, 60), Color.FromRgb(70, 120, 255))));
        art.AddShape(new TextShape("SCREEN, AT A PULSING OPACITY", DemoFrame.Width / 2f, 655, 44, card.Fonts, Color.White, TextAlign.Center));
    }

    /// <inheritdoc />
    public override string Name => "blend-modes";

    /// <inheritdoc />
    public override string Title => "Blend modes: layers, elements, whole renders";

    /// <inheritdoc />
    public override string Description => "SessionBlendMode on DrawingLayer and DrawingElement, and SessionRenderOptions for a live render over another picture";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        session.Time = seconds;
        ExportFrame(session, rgba);
        float opacity = 0.25f + (0.75f * (float)PingPong(seconds, 4));
        LiveFrame.Render(card, new SessionRenderOptions { BlendMode = SessionBlendMode.Screen, Opacity = opacity }, rgba, over: true);
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        session.Dispose();
        card.Dispose();
    }

    //A rainbow band with a dark and a light stripe, so every mode has something to darken and to lighten
    private static DrawingShape Band(float x, float y)
    {
        var group = new DrawingGroup();
        group.Add(new RectangleShape(x, y, PanelWidth, 170, new LinearGradientFill(new PointF(x, y), new PointF(x + PanelWidth, y), new[]
        {
            new ColorStop(0f, Color.FromRgb(230, 60, 60)), new ColorStop(0.35f, Color.FromRgb(240, 210, 60)),
            new ColorStop(0.7f, Color.FromRgb(60, 190, 110)), new ColorStop(1f, Color.FromRgb(60, 120, 230)),
        })));
        group.Add(new RectangleShape(x, y + 110, PanelWidth, 24, 1, Color.FromRgb(24, 24, 32), isFilled: true));
        group.Add(new RectangleShape(x, y + 140, PanelWidth, 24, 1, Color.FromRgb(240, 240, 240), isFilled: true));
        return group;
    }

    private void AddDiscs(DrawingLayer layer, float x, float y, SessionBlendMode mode, float opacity)
    {
        var magenta = new CircleShape(0, 0, 44, 1, Color.FromRgb(220, 60, 200), isFilled: true) { BlendMode = mode, Opacity = opacity };
        var cyan = new CircleShape(0, 0, 36, 1, Color.FromRgb(60, 210, 230), isFilled: true) { BlendMode = mode, Opacity = opacity };
        layer.AddShape(magenta);
        layer.AddShape(cyan);
        session.Animations.Bind(magenta, AnimatedProperty.Position, new PointTrack
        {
            { 0, new PointF(x + 50, y + 60) }, { 4, new PointF(x + 110, y + 120), EasingKind.SineInOut }, { 8, new PointF(x + 50, y + 60), EasingKind.SineInOut },
        });
        session.Animations.Bind(cyan, AnimatedProperty.Position, new PointTrack
        {
            { 0, new PointF(x + 120, y + 110) }, { 4, new PointF(x + 60, y + 50), EasingKind.SineInOut }, { 8, new PointF(x + 120, y + 110), EasingKind.SineInOut },
        });
    }
}
