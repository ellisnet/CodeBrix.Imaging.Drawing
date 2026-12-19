using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
#if DEMO_NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia.Svg;
#else
using CodeBrix.Imaging.Drawing.Svg;
#endif

namespace AnimationDemoApp.Demo.Scenes;

/// <summary>
/// The SVG filter primitives both packages compute with the same managed code: feTile, feMorphology,
/// feConvolveMatrix, turbulence driving a displacement map (a wobbling grid), turbulence as the bump map of a
/// lighting primitive (embossed paper), and diffuse and specular lighting with distant, point and spot lights. Each
/// document is an ordinary SVG drawn as an element; they fade in one after another, and the element grows a little,
/// so the filters are evaluated afresh at each size (their parameters are user units, mapped to output pixels).
/// </summary>
internal sealed class SvgFilterScene : DemoScene
{
    private static readonly (string File, string Caption)[] Samples =
    {
        ("filter-tile.svg", "feTile: a motif built in the filter, tiled"),
        ("filter-morphology.svg", "feMorphology: eroded, dilated, along x only"),
        ("filter-convolve.svg", "feConvolveMatrix: emboss, edges, shift, blur"),
        ("filter-combo-wobble.svg", "feTurbulence -> feDisplacementMap"),
        ("filter-combo-paper.svg", "feTurbulence -> feDiffuseLighting (paper)"),
        ("filter-lighting.svg", "diffuse + specular; distant, point, spot lights"),
    };

    private readonly DrawingSession session;
    private readonly List<DrawingSvg> documents = new List<DrawingSvg>();

    /// <summary>Loads the six documents.</summary>
    public SvgFilterScene()
    {
        session = CreateFrameSession();
        DrawingLayer art = session.AddLayer("Art", Ink);
        session.ActiveLayer = art;
        for (int i = 0; i < Samples.Length; i++)
        {
            float x = 40 + ((i % 3) * 420);
            float y = 112 + ((i / 3) * 290);
            var svg = new DrawingSvg();
            if (!svg.Load(Path.Combine(AppContext.BaseDirectory, "assets", "Svg", Samples[i].File)))
            {
                throw new InvalidOperationException(Samples[i].File + " did not load.");
            }

            documents.Add(svg);
            DrawingSvgShape shape = session.DrawSvg(svg, new RectangleF(x, y, 360, 240));
            shape.Transform = DrawingTransform.Identity.WithAnchor(new PointF(x + 180, y + 120));
            double start = 0.2 + (i * 0.5);
            session.Animations.Bind(shape, AnimatedProperty.Opacity, new FloatTrack { { start, 0f }, { start + 0.6, 1f } });
            session.Animations.Bind(shape, AnimatedProperty.Scale, new FloatTrack { { start, 0.9f }, { start + 2, 1.05f, EasingKind.CubicOut } });
            Label(art, session, Samples[i].Caption, x, y + 262, 13, Dim);
        }
    }

    /// <inheritdoc />
    public override string Name => "svg-filters";

    /// <inheritdoc />
    public override string Title => "SVG filter primitives";

    /// <inheritdoc />
    public override string Description => "feTile, feMorphology, feConvolveMatrix, feDisplacementMap, feTurbulence, feDiffuse/SpecularLighting - shared managed code";

    /// <inheritdoc />
    public override double DurationSeconds => 6;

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
        foreach (DrawingSvg document in documents) document.Dispose();
    }
}
