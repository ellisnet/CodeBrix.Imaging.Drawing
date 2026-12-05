using System;
using System.Globalization;
using System.IO;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Captions;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Layout;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.SafeAreas;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;
using CodeBrix.Imaging.Fonts;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// A VARIABLE FONT animated along its weight axis, and CAPTION PLACEMENT against the frame. The variable Roboto is
/// registered once per instance the animation steps through (weight 100 to 900 in steps of 20, each under a family
/// name of its own), and the word picks its instance per frame; the letters of the line below each take their own
/// weight on a travelling wave. Right: two phone-sized frames with the same captions - placed in the safe area (the
/// default) and with <see cref="CaptionPlacement.Frame" /> (one text size above the frame's edge, as wide as the
/// frame allows).
/// </summary>
internal sealed class VariableFontScene : DemoScene
{
    private const string Srt =
        "1\n00:00:00,300 --> 00:00:03,800\nCaptions placed against the frame\n\n"
        + "2\n00:00:04,000 --> 00:00:07,800\nThe same cue, the same style, a different Placement\n";

    private const int PhoneWidth = 270;
    private const int PhoneHeight = 480;

    private readonly DrawingSession session;
    private readonly DrawingSession safeArea;
    private readonly DrawingSession frame;
    private readonly byte[] scratch = new byte[PhoneWidth * PhoneHeight * 4];

    /// <summary>Registers the instances and builds the captions.</summary>
    public VariableFontScene()
    {
        var fonts = new FontRegistry();
        fonts.RegisterFont(Path.Combine(AppContext.BaseDirectory, "assets", "Fonts", "Roboto-Regular.ttf"));
        byte[] variable = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "assets", "Fonts", "Roboto.ttf"));
        for (int weight = 100; weight <= 900; weight += 20)
        {
            fonts.RegisterFont(variable, Family(weight), new[] { FontVariation.Weight(weight) });
        }

        session = new DrawingSession(new DrawingSessionOptions
        {
            CalibrationSize = new Size(DemoFrame.Width, DemoFrame.Height),
            LayerOpacity = 255,
            BackgroundFillColor = Backdrop,
            Fonts = fonts,
        });
        AddHeader(session, false);
        DrawingLayer text = session.AddLayer("Text", Ink);
        text.AddShape(new AnimatedShape(t =>
        {
            int weight = Snap(500 + (400 * Math.Sin(t * Math.PI / 2)));
            return new TextShape("Weight " + weight.ToString(CultureInfo.InvariantCulture), 40, 270, 110, fonts, Ink, TextAlign.Left, 0f,
                Family(weight), true);
        }));
        text.AddShape(new AnimatedShape(t =>
        {
            var line = new DrawingGroup();
            const string Wave = "A WAVE THROUGH THE AXIS";
            float x = 40;
            for (int i = 0; i < Wave.Length; i++)
            {
                int weight = Snap(500 + (400 * Math.Sin((t * 3) - (i * 0.45))));
                var letter = new TextShape(Wave[i].ToString(), x, 420, 46, fonts, Accent, TextAlign.Left, 0f, Family(weight), true);
                line.Add(letter);
                x += letter.Width;
            }

            return line;
        }));
        Label(text, session, "RegisterFont(bytes, \"Roboto 340\", new[] { FontVariation.Weight(340) })", 40, 500, 14, Dim);
        Label(text, session, "once per instance; the word picks its family per frame,", 40, 522, 14, Dim);
        Label(text, session, "each letter of the line its own instance on a wave", 40, 544, 14, Dim);

        safeArea = Phone(new CaptionStyle { Size = 22 });
        frame = Phone(new CaptionStyle { Size = 22, Placement = CaptionPlacement.Frame });
        Label(text, session, "SafeArea (default)", 680 + (PhoneWidth / 2), 120, 15, Ink, TextAlign.Center);
        Label(text, session, "Frame, Margin 1", 970 + (PhoneWidth / 2), 120, 15, Ink, TextAlign.Center);
    }

    /// <inheritdoc />
    public override string Name => "variable-font";

    /// <inheritdoc />
    public override string Title => "A variable font's weight, and captions placed against the frame";

    /// <inheritdoc />
    public override string Description => "FontRegistry.RegisterFont with FontVariation instances; CaptionStyle.Placement = Frame";

    /// <inheritdoc />
    public override void Render(double seconds, Span<byte> rgba)
    {
        session.Time = seconds;
        ExportFrame(session, rgba);
        foreach ((DrawingSession phone, int x) in new[] { (safeArea, 680), (frame, 970) })
        {
            phone.Time = seconds;
            phone.ExportPixels(scratch, new Size(PhoneWidth, PhoneHeight));
            FrameCompositor.Copy(scratch, PhoneWidth, PhoneHeight, rgba, x, 140);
        }
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        session.Dispose();
        safeArea.Dispose();
        frame.Dispose();
    }

    private static string Family(int weight) => "Roboto " + weight.ToString(CultureInfo.InvariantCulture);

    private static int Snap(double weight) => Math.Clamp(100 + (20 * (int)Math.Round((weight - 100) / 20)), 100, 900);

    //A portrait frame with a picture, its safe area outlined, and the captions in a style
    private static DrawingSession Phone(CaptionStyle style)
    {
        DrawingSession phone = CreateSession(PhoneWidth, PhoneHeight, Color.FromRgb(30, 34, 52));
        var layout = new DrawingLayout(new Size(PhoneWidth, PhoneHeight), SafeAreaGuides.TikTok);
        DrawingLayer picture = phone.AddLayer("Picture", Ink);
        picture.AddShape(new RectangleShape(0, 0, PhoneWidth, PhoneHeight,
            new LinearGradientFill(new PointF(0, 0), new PointF(0, PhoneHeight), Color.FromRgb(60, 80, 140), Color.FromRgb(190, 110, 90))));
        picture.AddShape(new RectangleShape(layout.SafeArea.X, layout.SafeArea.Y, layout.SafeArea.Width, layout.SafeArea.Height, 1.5f,
            Color.FromRgb(120, 230, 140)));
        DrawingLayer captions = phone.AddLayer("Captions", Ink);
        phone.ActiveLayer = captions;
        phone.DrawCaptions(CaptionTrack.ParseSrt(Srt), layout, style);
        return phone;
    }
}
