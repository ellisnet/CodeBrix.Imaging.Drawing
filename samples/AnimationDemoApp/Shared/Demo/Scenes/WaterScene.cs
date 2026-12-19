using System;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Water;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// WATER as a function of the time. Left: a tiled pool floor seen THROUGH a ripple field - three drops landing, seeded
/// rain, a gentle swell and walls that reflect the rings - with the slope's shading, glints and caustic light
/// (<see cref="WaterRefraction" /> on the layer). Right: a lake REFLECTING the bank above it
/// (<see cref="WaterReflection" />), broken up by rain and a breeze on a ripple field of its own. Nothing is simulated
/// step by step: any time can be drawn directly, in any order.
/// </summary>
internal sealed class WaterScene : DemoScene
{
    private static readonly RectangleF Pool = new RectangleF(32, 120, 600, 520);
    private static readonly RectangleF Lake = new RectangleF(648, 120, 600, 520);
    private const float Waterline = 360;

    private readonly DrawingSession session;

    /// <summary>Builds the pool and the lake.</summary>
    public WaterScene()
    {
        session = CreateFrameSession();

        DrawingLayer floor = session.AddLayer("Floor", Ink);
        for (float y = Pool.Top; y < Pool.Bottom; y += 40)
        {
            for (float x = Pool.Left; x < Pool.Right; x += 40)
            {
                bool dark = ((int)((x - Pool.Left) / 40) + (int)((y - Pool.Top) / 40)) % 2 == 0;
                floor.AddShape(new RectangleShape(x + 1, y + 1, 38, 38, 1, dark ? Color.FromRgb(70, 150, 190) : Color.FromRgb(110, 190, 220), isFilled: true));
            }
        }

        floor.AddShape(new EllipseShape(230, 330, 80, 36, 1, Color.FromRgb(230, 120, 40), isFilled: true));
        floor.AddShape(new CircleShape(480, 480, 50, 1, Color.FromRgb(200, 60, 80), isFilled: true));
        floor.AddShape(new RectangleShape(90, 560, 260, 18, 1, Color.FromRgb(250, 250, 250), isFilled: true));
        RippleField pool = new RippleField(Pool, new RippleOptions { Walls = true, Wavelength = 20f, Height = 1.5f })
            .WithDrops(new[]
            {
                new RippleDrop(new PointF(250, 280), 0.3) { Size = 1.3f },
                new RippleDrop(new PointF(470, 470), 1.6),
                new RippleDrop(new PointF(160, 520), 3.2) { Strength = 1.2f },
            })
            .WithRain(new RippleRain(2f, 4))
            .WithSwell(RippleSwell.Gentle(7, 220f, 0.5f));
        floor.Refraction = new WaterRefraction(WaterSource.Ripples(pool))
        {
            Glints = new WaterGlints(),
            Caustics = new CausticLight { Strength = 0.6f, Frequency = 0.012f },
        };

        //The lake's bed, under the bank's layer: the reflection is put under the bank's own content
        DrawingLayer lakeBed = session.AddLayer("LakeBed", Ink);
        lakeBed.AddShape(new RectangleShape(Lake.Left, Waterline, Lake.Width, Lake.Bottom - Waterline, 1, Color.FromRgb(20, 50, 70), isFilled: true));
        DrawingLayer bank = session.AddLayer("Bank", Ink);
        bank.AddShape(new RectangleShape(Lake.Left, Lake.Top, Lake.Width, Waterline - Lake.Top,
            new LinearGradientFill(new PointF(0, Lake.Top), new PointF(0, Waterline), Color.FromRgb(60, 100, 180), Color.FromRgb(250, 190, 130))));
        bank.AddShape(new CircleShape(1080, 200, 46, 1, Color.FromRgb(255, 225, 120), isFilled: true));
        bank.AddShape(new RectangleShape(Lake.Left, 310, Lake.Width, 50, 1, Color.FromRgb(60, 110, 50), isFilled: true));
        bank.AddShape(new RectangleShape(740, 230, 110, 90, 1, Color.FromRgb(200, 90, 60), isFilled: true));
        bank.AddShape(new EllipseShape(960, 270, 46, 70, 1, Color.FromRgb(40, 100, 40), isFilled: true));
        bank.AddShape(new RectangleShape(954, 310, 12, 50, 1, Color.FromRgb(90, 60, 30), isFilled: true));
        RippleField lake = new RippleField(new RectangleF(Lake.Left, Waterline, Lake.Width, Lake.Bottom - Waterline),
                new RippleOptions { Wavelength = 18f, Height = 1.4f })
            .WithRain(new RippleRain(4f, 5))
            .WithSwell(RippleSwell.Gentle(2, 90f, 1f));
        bank.Reflection = new WaterReflection(Waterline) { Water = WaterSource.Ripples(lake), Streak = 6f, Opacity = 0.75f, WaterStrength = 30f };

        DrawingLayer notes = session.AddLayer("Notes", Ink);
        Label(notes, session, "WaterRefraction: drops, rain, swell, walls; glints + caustic light", Pool.Left, 670, 14, Ink);
        Label(notes, session, "WaterReflection(waterline): the bank mirrored, rain + breeze", Lake.Left, 670, 14, Ink);
    }

    /// <inheritdoc />
    public override string Name => "water";

    /// <inheritdoc />
    public override string Title => "Water: refraction, caustic light and reflection";

    /// <inheritdoc />
    public override string Description => "RippleField (drops, RippleRain, RippleSwell, walls) through DrawingLayer.Refraction and DrawingLayer.Reflection";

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
