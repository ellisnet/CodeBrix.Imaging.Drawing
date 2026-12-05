using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Formations;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Painting;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Painting;

/// <summary>StrokeLayout: band-by-band fills, determinism, the checks, and an element's own area (the reference crate's painting/tests_fields.rs).</summary>
public class StrokeLayoutTests
{
    private static readonly RectangleF AreaRect = new RectangleF(0f, 0f, 200f, 100f);

    private static StrokeLayoutOptions Options(long seed, float angleJitter) => new StrokeLayoutOptions
    {
        Sizes = new List<StrokeSize> { new StrokeSize(20f, 6f, 12f), new StrokeSize(8f, 3f, 6f) { MinDetail = 0.5f, Variation = 0.25f } },
        AngleJitter = angleJitter,
        Seed = seed,
    };

    private static Color ColorAt(float x, float y) => Color.FromRgb((byte)x, (byte)y, 7);

    private static void SameRecords(IReadOnlyList<IReadOnlyList<BrushStrokeRecord>> a, IReadOnlyList<IReadOnlyList<BrushStrokeRecord>> b, bool equal)
    {
        bool same = a.Count == b.Count;
        for (int i = 0; same && i < a.Count; i++)
        {
            same = a[i].Count == b[i].Count;
            for (int k = 0; same && k < a[i].Count; k++) { same = a[i][k] == b[i][k]; }
        }
        same.Should().Be(equal);
    }

    [Fact]
    public void Fill_lays_strokes_band_by_band()
    {
        //Arrange
        FormationArea area = FormationArea.FromGeometry(PathGeometry.Rectangle(AreaRect));
        DirectionField field = DirectionField.FromGuides(new Size(4, 4), AreaRect, new[] { DirectionGuide.Fixed(30f, new PointF(0f, 0f), float.PositiveInfinity) });
        var detail = new DrawingPlane(2, 1, new[] { 0f, 1f });

        //Act
        var bands = StrokeLayout.Fill(area, field, detail, AreaRect, ColorAt, Options(3, 0f));
        var plain = StrokeLayout.Fill(area, field, null, default, ColorAt, Options(3, 0f));
        var jittered = StrokeLayout.Fill(area, field, detail, AreaRect, ColorAt, Options(3, 6f));

        //Assert
        bands.Count.Should().Be(2);
        float expected = (200f * 100f) / (12f * 12f * 0.866f);
        ((float)bands[0].Count).Should().BeInRange(expected * 0.8f, expected * 1.2f);
        bands[1].Count.Should().BeGreaterThan(0);
        bool left = false, right = false, seedsDiffer = false, angleMoved = false;
        foreach (BrushStrokeRecord r in bands[0])
        {
            if (r.Center.X < 50f) { left = true; }
            if (r.Center.X > 150f) { right = true; }
            r.Length.Should().Be(20f);
            r.Width.Should().Be(6f);
        }
        foreach (BrushStrokeRecord r in bands[1])
        {
            DetailMap.Sample(detail, AreaRect, r.Center.X, r.Center.Y).Should().BeGreaterThanOrEqualTo(0.5f);
            r.Length.Should().BeInRange(6f - 1e-4f, 10f + 1e-4f);
            (r.Width / r.Length).Should().BeApproximately(3f / 8f, 1e-4f);
        }
        foreach (var band in bands)
        {
            foreach (BrushStrokeRecord r in band)
            {
                area.Contains(r.Center.X, r.Center.Y).Should().BeTrue();
                r.Angle.Should().BeApproximately(30f, 1e-3f);
                r.Bend.Should().BeApproximately(0f, 1e-5f);
                r.Color.Should().Be(ColorAt(r.Center.X, r.Center.Y));
                r.StartTime.Should().Be(BrushStrokeRecord.Always);
            }
        }
        for (int i = 1; i < bands[0].Count; i++) { if (bands[0][i].Seed != bands[0][i - 1].Seed) { seedsDiffer = true; } }
        foreach (BrushStrokeRecord r in jittered[0]) { if (MathF.Abs(r.Angle - 30f) > 1f) { angleMoved = true; } }
        (left && right && seedsDiffer && angleMoved).Should().BeTrue();
        SameRecords(StrokeLayout.Fill(area, field, detail, AreaRect, ColorAt, Options(3, 0f)), bands, true);
        SameRecords(StrokeLayout.Fill(area, field, detail, AreaRect, ColorAt, Options(4, 0f)), bands, false);
        plain[0].Count.Should().BeGreaterThan(0);
        plain[1].Count.Should().Be(0);
    }

    [Fact]
    public void Fill_says_which_option_is_unusable()
    {
        //Arrange
        FormationArea area = FormationArea.FromGeometry(PathGeometry.Rectangle(AreaRect));
        DirectionField field = DirectionField.FromGuides(new Size(4, 4), AreaRect, Array.Empty<DirectionGuide>());

        //Act + Assert
        ((Action)(() => StrokeLayout.Fill(area, field, null, default, ColorAt, new StrokeLayoutOptions())))
            .Should().Throw<ArgumentException>().WithMessage("*at least one stroke size*");
        ((Action)(() => StrokeLayout.Fill(area, field, null, default, ColorAt, new StrokeLayoutOptions { Sizes = new List<StrokeSize> { new StrokeSize(10f, 0f, 5f) } })))
            .Should().Throw<ArgumentException>().WithMessage("Stroke size 0*");
        ((Action)(() => StrokeLayout.Fill(area, field, null, default, ColorAt, new StrokeLayoutOptions { Sizes = new List<StrokeSize> { new StrokeSize(10f, 2f, 5f) { Variation = 1f } } })))
            .Should().Throw<ArgumentException>().WithMessage("*variation*");
    }

    [Fact]
    public void ElementArea_is_in_the_elements_own_coordinates()
    {
        //Arrange
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(200, 100) });
        session.AddLayer("Ink", Color.Black);
        DrawingShape rectangle = session.DrawRectangle(10f, 20f, 50f, 30f, filled: true);
        rectangle.Transform = DrawingTransform.Translate(70f, 5f);
        DrawingShape circle = session.DrawCircle(150f, 50f, 10f, filled: true);
        using var elsewhere = new DrawingSession(new DrawingSessionOptions());
        elsewhere.AddLayer("Ink", Color.Black);
        DrawingShape missing = elsewhere.DrawRectangle(0f, 0f, 1f, 1f, filled: true);

        //Act
        FormationArea area = StrokeLayout.ElementArea(session, rectangle, 0.0);
        FormationArea round = StrokeLayout.ElementArea(session, circle, 0.0);

        //Assert
        area.Bounds.X.Should().BeApproximately(10f, 1e-3f);
        area.Bounds.Y.Should().BeApproximately(20f, 1e-3f);
        area.Bounds.Width.Should().BeApproximately(50f, 1e-3f);
        area.Bounds.Height.Should().BeApproximately(30f, 1e-3f);
        area.Contains(30f, 30f).Should().BeTrue();
        area.Contains(90f, 30f).Should().BeFalse();
        round.Contains(150f, 50f).Should().BeTrue();
        round.Contains(150f, 62f).Should().BeFalse();
        ((Action)(() => StrokeLayout.ElementArea(session, missing, 0.0))).Should().Throw<ArgumentException>().WithMessage("*has no such element*");
    }
}
