using System;
using System.IO;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Text;

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// WHOLE-PARAGRAPH SHAPING (the default <see cref="TextShapingMode" />) in a reveal, and a RIGHT-TO-LEFT paragraph.
/// Left: a paragraph with ligatures, kerning and accents typed as separate combining marks, revealed character by
/// character with a soft edge - each letter keeps its marks on it, because every cluster keeps the glyphs the whole
/// paragraph was shaped with; under it the same line laid out PerCluster (earlier versions' layout) for comparison.
/// Right: a Hebrew paragraph in Open Sans (Roboto has no Hebrew), wrapped and right-aligned, revealed from its right
/// end - the clusters stay in text order while they are placed right to left.
/// </summary>
internal sealed class TextShapingScene : DemoScene
{
    //Accents typed as their own combining characters (decomposed, NFD): acute, grave, tilde and hook above - the
    //  combining marks Roboto carries (it has no combining diaeresis or ring; those would show its missing-glyph box)
    private const string Latin = "The office affluent AVATAR: cafe\u0301 cre\u0300me, Sen\u0303or Nun\u0303ez, Ho\u0309i an and Pe\u0301ri\u0300 - "
        + "each letter keeps its accents through a reveal, and the ligatures and kerning stay as the paragraph was shaped.";

    private const string Hebrew = "\u05E9\u05DC\u05D5\u05DD \u05E2\u05D5\u05DC\u05DD. \u05D6\u05D4\u05D5 \u05D8\u05E7\u05E1\u05D8 "
        + "\u05DE\u05D9\u05DE\u05D9\u05DF \u05DC\u05E9\u05DE\u05D0\u05DC \u05E9\u05E0\u05D7\u05E9\u05E3 \u05DE\u05D4\u05E6\u05D3 "
        + "\u05D4\u05D9\u05DE\u05E0\u05D9, \u05D0\u05D5\u05EA \u05D0\u05D7\u05E8 \u05D0\u05D5\u05EA.";

    private readonly DrawingSession session;

    /// <summary>Lays out both paragraphs.</summary>
    public TextShapingScene()
    {
        var fonts = new FontRegistry();
        fonts.RegisterFont(Path.Combine(AppContext.BaseDirectory, "assets", "Fonts", "Roboto-Regular.ttf"));
        fonts.RegisterFont(Path.Combine(AppContext.BaseDirectory, "assets", "Fonts", "OpenSans-Regular.ttf"));
        session = new DrawingSession(new DrawingSessionOptions
        {
            CalibrationSize = new Size(DemoFrame.Width, DemoFrame.Height),
            LayerOpacity = 255,
            BackgroundFillColor = Backdrop,
            Fonts = fonts,
        });
        AddHeader(session, false);
        DrawingLayer text = session.AddLayer("Text", Ink);

        TextLayoutResult latin = session.LayoutText(Latin, 30, "Roboto", new TextLayoutOptions { MaxWidth = 560 });
        var reveal = new TextBlockShape(latin, 32, 130, Ink) { RevealSoftness = 3f };
        text.AddShape(reveal);
        session.Animations.Bind(reveal, AnimatedProperty.RevealFraction, new FloatTrack { { 0.3, 0f }, { 5.5, 1f } });
        Label(text, session, "WholeParagraph (the default): a reveal with RevealSoftness 3", 32, 430, 14, Dim);

        TextLayoutResult old = session.LayoutText("x\u0301 q\u0303 k\u0301 y\u0303 m\u0300 - letters with no precomposed form", 30, "Roboto",
            new TextLayoutOptions { Shaping = TextShapingMode.PerCluster });
        text.AddShape(new TextBlockShape(old, 32, 470, Color.FromRgb(230, 140, 120)));
        TextLayoutResult whole = session.LayoutText("x\u0301 q\u0303 k\u0301 y\u0303 m\u0300 - letters with no precomposed form", 30, "Roboto");
        text.AddShape(new TextBlockShape(whole, 32, 540, Ink));
        Label(text, session, "letters with separately typed marks: PerCluster (earlier versions) above, WholeParagraph below", 32, 610, 14, Dim);

        TextLayoutResult hebrew = session.LayoutText(Hebrew, 34, "Open Sans", new TextLayoutOptions { MaxWidth = 520, Align = TextAlign.Right });
        var rtl = new TextBlockShape(hebrew, 712, 130, Accent) { RevealSoftness = 2f };
        text.AddShape(rtl);
        session.Animations.Bind(rtl, AnimatedProperty.RevealFraction, new FloatTrack { { 1.0, 0f }, { 6.5, 1f } });
        Label(text, session, "a right-to-left run (Open Sans), wrapped and right-aligned,", 712, 430, 14, Dim);
        Label(text, session, "revealed from its right end; clusters stay in text order", 712, 450, 14, Dim);
    }

    /// <inheritdoc />
    public override string Name => "text-shaping";

    /// <inheritdoc />
    public override string Title => "Whole-paragraph shaping and right-to-left text";

    /// <inheritdoc />
    public override string Description => "TextShapingMode.WholeParagraph (default) vs PerCluster; a Hebrew paragraph placed right to left, revealed";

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
