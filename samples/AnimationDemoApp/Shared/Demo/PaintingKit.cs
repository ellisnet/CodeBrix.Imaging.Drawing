using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing;
using CodeBrix.Imaging.Drawing.Fills;
using CodeBrix.Imaging.Drawing.Formations;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Painting;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;

namespace AnimationDemoApp.Demo;

/// <summary>
/// What the stroke-set scenes share: two pictures drawn in code (a harbour by day and a field of flowers at dusk -
/// sessions exported as float images, so no picture file is needed), a bristle brush tip made from planes, and the
/// planning that turns a picture into a painting: a direction field from the picture's edges (noise where its
/// structure is weak), a detail map, a two-band stroke layout and a painting timeline.
/// </summary>
internal static class PaintingKit
{
    /// <summary>The harbour: sky, sun, sea with a boat, a hill and a lighthouse.</summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <returns>The picture, straight colour.</returns>
    public static DrawingPlaneImage Harbour(int width, int height)
    {
        using DrawingSession s = Picture(width, height, out DrawingLayer art, out float u);
        art.AddShape(new RectangleShape(0, 0, width, height * 0.6f,
            new LinearGradientFill(new PointF(0, 0), new PointF(0, height * 0.6f), Color.FromRgb(70, 120, 200), Color.FromRgb(250, 200, 150))));
        art.AddShape(new CircleShape(width * 0.72f, height * 0.3f, 46 * u,
            new RadialGradientFill(new PointF(width * 0.72f, height * 0.3f), 46 * u, Color.FromRgb(255, 250, 210), Color.FromRgb(255, 170, 70))));
        art.AddShape(new RectangleShape(0, height * 0.6f, width, height * 0.4f,
            new LinearGradientFill(new PointF(0, height * 0.6f), new PointF(0, height), Color.FromRgb(40, 110, 160), Color.FromRgb(10, 40, 80))));
        art.AddShape(new PathShape(PathGeometry.Parse(F("M0 {0} C {1} {2} {3} {4} {5} {0} Z", height * 0.62f, width * 0.15f, height * 0.25f,
            width * 0.3f, height * 0.3f, width * 0.45f)), Color.FromRgb(60, 110, 60)));
        art.AddShape(new RectangleShape(width * 0.2f, height * 0.28f, 16 * u, 90 * u, 1, Color.FromRgb(240, 240, 235), isFilled: true));
        art.AddShape(new RectangleShape(width * 0.2f, height * 0.36f, 16 * u, 12 * u, 1, Color.FromRgb(200, 50, 50), isFilled: true));
        art.AddShape(new PathShape(PathGeometry.FromPoints(new[]
        {
            new PointF(width * 0.5f, height * 0.72f), new PointF(width * 0.66f, height * 0.72f), new PointF(width * 0.62f, height * 0.78f), new PointF(width * 0.53f, height * 0.78f),
        }, true), Color.FromRgb(150, 70, 40)));
        art.AddShape(new PathShape(PathGeometry.FromPoints(new[]
        {
            new PointF(width * 0.58f, height * 0.71f), new PointF(width * 0.58f, height * 0.5f), new PointF(width * 0.65f, height * 0.69f),
        }, true), Color.FromRgb(245, 240, 225)));
        return s.ExportPlaneImage(new Size(width, height));
    }

    /// <summary>Flowers at dusk: a violet sky, a moon and a field of round blooms.</summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <returns>The picture, straight colour.</returns>
    public static DrawingPlaneImage Flowers(int width, int height)
    {
        using DrawingSession s = Picture(width, height, out DrawingLayer art, out float u);
        art.AddShape(new RectangleShape(0, 0, width, height,
            new LinearGradientFill(new PointF(0, 0), new PointF(0, height), Color.FromRgb(40, 30, 90), Color.FromRgb(230, 120, 140))));
        art.AddShape(new CircleShape(width * 0.25f, height * 0.25f, 34 * u, 1, Color.FromRgb(245, 240, 220), isFilled: true));
        art.AddShape(new RectangleShape(0, height * 0.55f, width, height * 0.45f,
            new LinearGradientFill(new PointF(0, height * 0.55f), new PointF(0, height), Color.FromRgb(50, 100, 50), Color.FromRgb(20, 50, 30))));
        var random = new DrawingRandom(23);
        Color[] blooms = { Color.FromRgb(250, 200, 60), Color.FromRgb(240, 90, 110), Color.FromRgb(250, 250, 240), Color.FromRgb(160, 90, 220) };
        for (int i = 0; i < 46; i++)
        {
            float x = random.NextSingle() * width;
            float y = (height * 0.6f) + (random.NextSingle() * height * 0.38f);
            float r = (8 + (random.NextSingle() * 14)) * u * (y / height);
            art.AddShape(new CircleShape(x, y, r, 1, blooms[i % blooms.Length], isFilled: true));
        }

        return s.ExportPlaneImage(new Size(width, height));
    }

    /// <summary>A bristle tip: ridges across the stroke, a tapering start and a dry end; height = the ridges.</summary>
    /// <returns>The tips (one tip; records use Tip = 1).</returns>
    public static BrushTips BristleTips()
    {
        var coverage = new DrawingPlane(64, 16);
        var height = new DrawingPlane(64, 16);
        var random = new DrawingRandom(9);
        var ridges = new float[16];
        for (int y = 0; y < 16; y++) ridges[y] = 0.55f + (0.45f * random.NextSingle());
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                float u = (x + 0.5f) / 64f;
                float along = MathF.Min(1f, u * 4f) * (u > 0.8f ? MathF.Max(0f, 1f - ((u - 0.8f) * 3f * random.NextSingle())) : 1f);
                coverage[x, y] = Math.Clamp(ridges[y] * along, 0f, 1f);
                //A smooth dome across the stroke, so a lit surface finish shows paint, not scratches
                float across = ((y + 0.5f) / 16f * 2f) - 1f;
                height[x, y] = (1f - (across * across)) * (0.8f + (0.2f * ridges[y]));
            }
        }

        return new BrushTips(64, 16, new[] { new BrushTip(coverage, height) });
    }

    /// <summary>
    /// Lays strokes over a picture: a direction field from its edges, noise where they are weak, two bands; the strokes'
    /// centres keep a little inside the edges so the paint stays on the canvas.
    /// </summary>
    /// <param name="picture">The picture, at the painting's size.</param>
    /// <param name="seed">The layout's seed.</param>
    /// <returns>One list of records per band, coloured from the picture, with the bristle tip.</returns>
    public static IReadOnlyList<IReadOnlyList<BrushStrokeRecord>> Layout(DrawingPlaneImage picture, long seed)
    {
        int w = picture.Width, h = picture.Height;
        var frame = new RectangleF(0, 0, w, h);
        DirectionField field = DirectionField.FromPicture(picture, frame, new PictureFieldOptions { FieldSize = new Size(w / 4, h / 4), Smoothing = 3f });
        DirectionField noise = DirectionField.FromNoise(new Size(w / 8, h / 8), frame, DrawingNoiseKind.Gradient, seed, 0.006,
            new NoiseFieldOptions { Turns = 0.6f });
        var weight = new DrawingPlane(w / 4, h / 4);
        for (int y = 0; y < weight.Height; y++)
        {
            for (int x = 0; x < weight.Width; x++)
            {
                weight[x, y] = 1f - Math.Clamp(field.StrengthAt((x + 0.5f) * 4f, (y + 0.5f) * 4f) * 3f, 0f, 1f);
            }
        }

        field = field.Blend(noise, weight);
        DrawingPlane detail = DetailMap.FromPictureEdges(picture, new EdgeDetailOptions { Smoothing = 2f, FullDetailPercentile = 0.9f });
        Color ColorAt(float x, float y)
        {
            Vector4 c = picture.GetPixel(Math.Clamp((int)x, 0, w - 1), Math.Clamp((int)y, 0, h - 1));
            return Color.FromRgb((byte)((c.X * 255f) + 0.5f), (byte)((c.Y * 255f) + 0.5f), (byte)((c.Z * 255f) + 0.5f));
        }

        var options = new StrokeLayoutOptions
        {
            Sizes = new List<StrokeSize>
            {
                new StrokeSize(46, 15, 16) { Variation = 0.2f },
                new StrokeSize(22, 7, 8) { MinDetail = 0.3f, Variation = 0.25f },
            },
            Seed = seed,
        };
        IReadOnlyList<IReadOnlyList<BrushStrokeRecord>> bands = StrokeLayout.Fill(FormationArea.FromGeometry(PathGeometry.Rectangle(new RectangleF(16, 12, w - 32, h - 24))), field,
            detail, frame, ColorAt, options);
        var tipped = new List<IReadOnlyList<BrushStrokeRecord>>();
        foreach (IReadOnlyList<BrushStrokeRecord> band in bands)
        {
            var list = new List<BrushStrokeRecord>(band.Count);
            foreach (BrushStrokeRecord record in band) list.Add(record with { Tip = 1 });
            tipped.Add(list);
        }

        return tipped;
    }

    /// <summary>The painting's schedule: a block-in swept from top to bottom, then the detail band dark to light.</summary>
    /// <param name="bands">The layout's bands.</param>
    /// <param name="start">When the block-in starts, session seconds.</param>
    /// <returns>The set, sorted by start.</returns>
    public static BrushStrokeSet Schedule(IReadOnlyList<IReadOnlyList<BrushStrokeRecord>> bands, double start)
        => new PaintingTimeline()
            .AddStage(new PaintingStage("block-in", start, start + 3.5, 0.3, 0.6).WithOrder(StrokeOrder.Positional(new DirectionalArrivalOrder(90f, 0.15f))))
            .AddStage(new PaintingStage("detail", start + 2.8, start + 5.5, 0.2, 0.4).WithOrder(StrokeOrder.DarkToLight))
            .Schedule(bands, 11);

    private static DrawingSession Picture(int width, int height, out DrawingLayer art, out float unit)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(width, height), LayerOpacity = 255 });
        art = session.AddLayer("Picture", Color.Black);
        unit = width / 880f;
        return session;
    }

    private static string F(string format, params object[] values) => string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values);
}
