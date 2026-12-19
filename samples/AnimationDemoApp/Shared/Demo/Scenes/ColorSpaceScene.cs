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
/// The same two colours mixed in the four <see cref="ColorInterpolation" /> spaces: sRGB (the default: blue to
/// yellow passes through grey), linear light, Oklab (even, colourful steps) and Oklch (the shorter way round the hue
/// circle). Each row is a gradient fill made with WithInterpolation, with the swatches of a <see cref="ColorRamp" />
/// in the same space under it; the end colours turn slowly so the difference shows for many pairs. A disc on the
/// right takes its colour from <see cref="ColorMix.Mix" />, going to and fro between the ends.
/// </summary>
internal sealed class ColorSpaceScene : DemoScene
{
    private static readonly ColorInterpolation[] Spaces = { ColorInterpolation.Srgb, ColorInterpolation.LinearRgb, ColorInterpolation.Oklab, ColorInterpolation.Oklch };

    private readonly DrawingSession session;

    /// <summary>Builds the rows.</summary>
    public ColorSpaceScene()
    {
        session = CreateFrameSession();
        DrawingLayer rows = session.AddLayer("Rows", Ink);
        for (int i = 0; i < Spaces.Length; i++)
        {
            ColorInterpolation space = Spaces[i];
            float y = 130 + (i * 140);
            Label(rows, session, space.ToString(), 32, y + 40, 18, Ink);
            rows.AddShape(new AnimatedShape(t =>
            {
                (Color a, Color b) = Ends(t);
                return new RectangleShape(180, y, 820, 60, new LinearGradientFill(new PointF(180, y), new PointF(1000, y), a, b).WithInterpolation(space));
            }));
            rows.AddShape(new AnimatedShape(t =>
            {
                (Color a, Color b) = Ends(t);
                var ramp = new ColorRamp(new[] { new ColorStop(0f, a), new ColorStop(1f, b) }, space);
                var swatches = new DrawingGroup();
                for (int k = 0; k < 9; k++)
                {
                    swatches.Add(new RectangleShape(180 + (k * 92), y + 68, 84, 36, 1, ramp.At(k / 8.0), isFilled: true));
                }
                return swatches;
            }));
        }

        DrawingLayer disc = session.AddLayer("Disc", Ink);
        disc.AddShape(new AnimatedShape(t =>
        {
            (Color a, Color b) = Ends(t);
            return new CircleShape(1130, 360, 90, 1, ColorMix.Mix(a, b, (float)PingPong(t, 4), ColorInterpolation.Oklch), isFilled: true);
        }));
        Label(disc, session, "ColorMix.Mix(a, b, t, Oklch)", 1130, 480, 14, Dim, TextAlign.Center);
    }

    /// <inheritdoc />
    public override string Name => "colour-spaces";

    /// <inheritdoc />
    public override string Title => "Gradients and ramps in sRGB, linear, Oklab and Oklch";

    /// <inheritdoc />
    public override string Description => "ColorInterpolation on LinearGradientFill / RadialGradientFill / ColorRamp, and ColorMix.Mix";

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

    //Blue and yellow to begin with, both ends turning slowly round the colour wheel
    private static (Color A, Color B) Ends(double t)
    {
        float turn = (float)(t / 8.0);
        Color a = ColorMix.Mix(Color.FromRgb(30, 60, 230), Color.FromRgb(230, 40, 120), turn, ColorInterpolation.Oklch);
        Color b = ColorMix.Mix(Color.FromRgb(250, 220, 40), Color.FromRgb(40, 220, 200), turn, ColorInterpolation.Oklch);
        return (a, b);
    }
}
