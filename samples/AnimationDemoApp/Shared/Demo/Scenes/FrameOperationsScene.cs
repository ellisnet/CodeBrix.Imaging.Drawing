using System;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// Per-layer FRAME OPERATIONS (<see cref="DrawingLayer.FrameOperations" />): the same night street on three layers.
/// Left, as drawn. Middle, a bloom - the layer's light blurred and added back - whose gain swells and falls. Right,
/// bloom plus a tone curve, a gamma and a vignette centred on its panel. The operations apply to everything the layer
/// draws, after its elements and before it is composited; the lamps twinkle, so the layers are redrawn each frame.
/// </summary>
internal sealed class FrameOperationsScene : DemoScene
{
    private const float PanelWidth = 392;
    private readonly DrawingSession session;
    private readonly DrawingLayer bloom;
    private readonly DrawingLayer graded;

    /// <summary>Builds the three panels.</summary>
    public FrameOperationsScene()
    {
        session = CreateFrameSession();
        AddStreet("Plain", 32);
        bloom = AddStreet("Bloom", 32 + PanelWidth + 12);
        graded = AddStreet("Graded", 32 + (2 * (PanelWidth + 12)));

        DrawingLayer labels = session.AddLayer("Labels", Ink);
        Label(labels, session, "no frame operations", 32, 640, 15, Ink);
        Label(labels, session, "WithBloom(sigma 10, gain 0.6..1.8)", 32 + PanelWidth + 12, 640, 15, Ink);
        Label(labels, session, "bloom + WithToneCurve(0.5, 1.25) + WithGamma(0.9)", 32 + (2 * (PanelWidth + 12)), 640, 15, Ink);
        Label(labels, session, "+ WithVignette(centre of the panel, strength 0.9)", 32 + (2 * (PanelWidth + 12)), 662, 15, Ink);
    }

    /// <inheritdoc />
    public override string Name => "frame-ops";

    /// <inheritdoc />
    public override string Title => "Layer frame operations";

    /// <inheritdoc />
    public override string Description => "DrawingLayer.FrameOperations: DrawingFrameOperations bloom, tone curve, gamma and vignette over a whole layer";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        session.Time = seconds;
        float gain = 0.6f + (1.2f * (float)PingPong(seconds, 4));
        bloom.FrameOperations = DrawingFrameOperations.None.WithBloom(10f, gain);
        float centre = 32 + (2 * (PanelWidth + 12)) + (PanelWidth / 2);
        graded.FrameOperations = DrawingFrameOperations.None.WithBloom(10f, gain).WithToneCurve(0.5f, 1.25f).WithGamma(0.9f)
            .WithVignette(new FrameVignette(centre, 370, 260, 260, 0.9f, 0.05f));
        ExportFrame(session, rgba);
    }

    /// <inheritdoc />
    public override void Dispose() => session.Dispose();

    //A street at night in a panel: dark sky, houses, warm windows and street lamps that twinkle
    private DrawingLayer AddStreet(string name, float x)
    {
        DrawingLayer layer = session.AddLayer(name, Ink);
        layer.AddShape(new RectangleShape(x, 120, PanelWidth, 500, 1, Color.FromRgb(14, 18, 40), isFilled: true));
        layer.AddShape(new CircleShape(x + 320, 190, 30, 1, Color.FromRgb(240, 240, 220), isFilled: true));
        for (int i = 0; i < 4; i++)
        {
            float hx = x + 10 + (i * 96);
            float top = 330 + ((i % 2) * 40);
            layer.AddShape(new RectangleShape(hx, top, 86, 620 - top, 1, Color.FromRgb(40, 36, 52), isFilled: true));
            for (int w = 0; w < 4; w++)
            {
                var window = new RectangleShape(hx + 12 + ((w % 2) * 38), top + 24 + ((w / 2) * 60), 24, 30, 1, Color.FromRgb(255, 200, 90), isFilled: true);
                layer.AddShape(window);
                double phase = (i * 0.7) + (w * 1.3);
                session.Animations.Bind(window, AnimatedProperty.Opacity, new FloatTrack
                {
                    { phase % 3, 1f }, { (phase % 3) + 0.4, 0.25f }, { (phase % 3) + 0.9, 1f },
                });
            }
        }

        for (int k = 0; k < 3; k++)
        {
            float lx = x + 60 + (k * 140);
            layer.AddShape(new RectangleShape(lx - 3, 500, 6, 120, 1, Color.FromRgb(70, 70, 80), isFilled: true));
            layer.AddShape(new CircleShape(lx, 496, 12, 1, Color.FromRgb(255, 250, 220), isFilled: true));
        }

        Label(layer, session, name.ToUpperInvariant(), x + 16, 156, 22, Color.FromRgb(120, 200, 255));
        return layer;
    }
}
