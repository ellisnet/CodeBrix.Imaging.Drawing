using System;
using System.Collections.Generic;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Painting;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// Noise and ownership maps as ELEMENTS. Top: three <see cref="NoiseShape" />s computed per output pixel - value
/// noise, four octaves of gradient noise through a sky ramp, and CAUSTICS (the light net of a pool floor) through a
/// water ramp - their third coordinate Z moved by a callback binding, so they flow. Bottom: an
/// <see cref="OwnershipShape" /> - which of forty brushstrokes owns each pixel, coloured per owner - plain, and with
/// soft dark seams between owners; its colours drift with the time (WithColors on the same map).
/// </summary>
internal sealed class NoiseShapeScene : DemoScene
{
    private const int MapWidth = 300;
    private const int MapHeight = 140;

    private readonly DrawingSession session;
    private readonly DrawingOwnershipMap map;

    /// <summary>Builds the noise panels and the ownership map.</summary>
    public NoiseShapeScene()
    {
        session = CreateFrameSession();
        DrawingLayer noise = session.AddLayer("Noise", Ink);
        var value = new NoiseShape(new RectangleF(32, 120, 392, 260), DrawingNoiseKind.Value, 3, 0.03f);
        var clouds = new NoiseShape(new RectangleF(444, 120, 392, 260), DrawingNoiseKind.Gradient, 5, 0.008f, new NoiseShapeOptions
        {
            Octaves = 4,
            Ramp = new ColorRamp(Color.FromRgb(40, 80, 170), Color.FromRgb(120, 170, 230), Color.FromRgb(250, 250, 255)),
        });
        var caustics = new NoiseShape(new RectangleF(856, 120, 392, 260), DrawingNoiseKind.Caustics, 7, 0.02f, new NoiseShapeOptions
        {
            Ramp = new ColorRamp(Color.FromRgb(10, 70, 110), Color.FromRgb(40, 150, 190), Color.FromRgb(230, 250, 255)),
        });
        noise.AddShape(value);
        noise.AddShape(clouds);
        noise.AddShape(caustics);
        session.Animations.Bind(t =>
        {
            value.Z = t * 0.5;
            clouds.Z = t * 0.15;
            caustics.Z = t * 0.6;
        });
        Label(noise, session, "NoiseShape Value, Z = t x 0.5", 32, 402, 14, Ink);
        Label(noise, session, "Gradient, 4 octaves, a ColorRamp", 444, 402, 14, Ink);
        Label(noise, session, "Caustics (pool light), Z = t x 0.6", 856, 402, 14, Ink);

        //The ownership map: forty brushstrokes painted in a helper session, read back as owners
        using (DrawingSession strokes = CreateSession(MapWidth, MapHeight, Color.Black))
        {
            DrawingLayer paint = strokes.AddLayer("Paint", Color.White);
            var random = new DrawingRandom(17);
            for (int i = 0; i < 40; i++)
            {
                paint.AddShape(new BrushStrokeShape(random.NextSingle() * MapWidth, random.NextSingle() * MapHeight,
                    40 + (random.NextSingle() * 50), 18 + (random.NextSingle() * 12), random.NextSingle() * 180f, 0.1f));
            }

            map = strokes.ExportOwnershipMap(paint, new Size(MapWidth, MapHeight)).FillUnowned();
        }

        DrawingLayer owners = session.AddLayer("Owners", Ink);
        var plain = new OwnershipShape(map, ColorsAt(0), new RectangleF(32, 440, 600, 220));
        var seams = new OwnershipShape(map, ColorsAt(0), new RectangleF(648, 440, 600, 220),
            new OwnershipShapeOptions { SeamColor = Color.FromRgb(30, 20, 15), SeamStrength = 1.6f });
        owners.AddShape(new AnimatedShape(t => plain.WithColors(ColorsAt(t))));
        owners.AddShape(new AnimatedShape(t => seams.WithColors(ColorsAt(t))));
        Label(owners, session, "OwnershipShape: one colour per owner (exact, hard-edged, gaps filled)", 32, 684, 14, Ink);
        Label(owners, session, "with SeamColor / SeamStrength 1.6", 648, 684, 14, Ink);
    }

    /// <inheritdoc />
    public override string Name => "noise-ownership";

    /// <inheritdoc />
    public override string Title => "Noise and ownership maps as elements";

    /// <inheritdoc />
    public override string Description => "NoiseShape (value, gradient, caustics; computed per output pixel; Z animated) and OwnershipShape with seams";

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

    //One colour per owner, warm to cool along a ramp that slides with the time
    private IReadOnlyList<Color> ColorsAt(double t)
    {
        var ramp = new ColorRamp(new[]
        {
            new ColorStop(0f, Color.FromRgb(230, 90, 60)), new ColorStop(0.33f, Color.FromRgb(240, 200, 80)),
            new ColorStop(0.66f, Color.FromRgb(70, 160, 120)), new ColorStop(1f, Color.FromRgb(70, 100, 210)),
        }, ColorInterpolation.Oklab);
        var colors = new Color[map.ElementCount];
        for (int i = 0; i < colors.Length; i++)
        {
            double position = ((i * 0.618) + (t * 0.08)) % 1.0;
            colors[i] = ramp.At(position);
        }

        return colors;
    }
}
