using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Strokes;

/// <summary>
/// The stroke rasteriser: the shader's progress rule, the analytic outline against the CPU twin's
/// polygon, the oriented box holding the outline, the boil's timing and hash, anchors, the
/// thin-stroke rule, the height pass, and results that do not depend on the thread count or on how
/// the target is tiled (the reference crate's strokes/tests_gpu.rs, plus the tile rules).
/// </summary>
public class StrokeRasterizerTests
{
    private static BrushStrokeRecord Record(float bend, float profile)
        => new BrushStrokeRecord(new PointF(40f, 30f), 60f, 14f, 25f, Color.FromRgb(200, 100, 50)) { Bend = bend, Profile = profile };

    private static float Unit(uint h) => ((h / 4294967295f) * 2f) - 1f;

    private static StrokeRasterizer.Prepared Prepare(StrokeRasterizer.Frame frame, BrushStrokeRecord r, float time)
        => StrokeRasterizer.PrepareOne(frame, r, 255, time, frame.Boil != null, frame.Boil == null ? 0 : (int)StrokeBoil.GetEpoch(time, frame.Boil.Rate),
            null, 1f, false, 1000, 1000);

    private static bool InsidePolygon(PointF[] points, float x, float y)
    {
        bool inside = false;
        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
        {
            PointF a = points[i], b = points[j];
            if ((a.Y > y) != (b.Y > y) && x < ((b.X - a.X) * (y - a.Y) / (b.Y - a.Y)) + a.X) { inside = !inside; }
        }
        return inside;
    }

    private static float DistanceToPolygon(PointF[] points, float x, float y)
    {
        float best = float.PositiveInfinity;
        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
        {
            PointF a = points[j], b = points[i];
            float dx = b.X - a.X, dy = b.Y - a.Y;
            float len2 = MathF.Max((dx * dx) + (dy * dy), 1e-12f);
            float t = Math.Clamp((((x - a.X) * dx) + ((y - a.Y) * dy)) / len2, 0f, 1f);
            float px = a.X + (t * dx) - x, py = a.Y + (t * dy) - y;
            best = MathF.Min(best, MathF.Sqrt((px * px) + (py * py)));
        }
        return best;
    }

    [Fact]
    public void ProgressF32_matches_the_record_at_every_boundary()
    {
        //Arrange
        BrushStrokeRecord r = Record(0f, 4f) with { StartTime = 2f, EndTime = 6f };

        //Assert
        foreach (float t in new[] { 0f, 1.999f, 2f, 3f, 4f, 6f, 9f }) { StrokeRasterizer.ProgressF32(r.StartTime, r.EndTime, t).Should().Be(r.ProgressAt(t)); }
        StrokeRasterizer.ProgressF32(2f, 6f, 4f).Should().Be(0.5f);
        StrokeRasterizer.ProgressF32(2f, 2f, 1f).Should().Be(0f);
        StrokeRasterizer.ProgressF32(2f, 2f, 2f).Should().Be(1f);
        StrokeRasterizer.ProgressF32(BrushStrokeRecord.Always, BrushStrokeRecord.Always, -5.0e6f).Should().Be(1f);
        StrokeRasterizer.ProgressF32(2f, 6f, float.NaN).Should().Be(0f);
    }

    [Fact]
    public void The_analytic_outline_agrees_with_the_cpu_twins_polygon_away_from_the_edge()
    {
        //Arrange
        int checkedPoints = 0;
        foreach ((float bend, float profile, float progress) in new[] { (0f, 4f, 1f), (0.12f, 4f, 1f), (-0.2f, 2f, 1f), (0.08f, 6f, 0.6f), (0.15f, 3f, 0.35f) })
        {
            BrushStrokeRecord r = Record(bend, profile) with { StartTime = 0f, EndTime = 1f };
            PointF[] polygon = r.ToShape(progress).GetDrawnPoints();
            RectangleF b = r.GetBounds();
            for (int iy = 0; iy < 60; iy++)
            {
                for (int ix = 0; ix < 60; ix++)
                {
                    float x = b.X - 2f + ((b.Width + 4f) * (ix + 0.5f) / 60f), y = b.Y - 2f + ((b.Height + 4f) * (iy + 0.5f) / 60f);
                    if (DistanceToPolygon(polygon, x, y) < 0.6f) { continue; }
                    StrokeRasterizer.ToLocal(r, x, y, out float s, out float a);
                    if (MathF.Abs(s) > 0.5f - (1f / 16f)) { continue; }

                    //Act
                    float analytic = StrokeRasterizer.HardCoverage(r, progress, s, a);

                    //Assert
                    analytic.Should().Be(InsidePolygon(polygon, x, y) ? 1f : 0f);
                    checkedPoints++;
                }
            }
        }
        checkedPoints.Should().BeGreaterThan(10000);
    }

    [Fact]
    public void The_oriented_box_holds_every_point_of_the_outline()
    {
        //Arrange
        var frame = new StrokeRasterizer.Frame { Set = new BrushStrokeSet(Array.Empty<BrushStrokeRecord>()) };
        foreach ((float bend, float profile, float progress) in new[] { (0f, 4f, 1f), (0.2f, 4f, 1f), (-0.3f, 2f, 1f), (0.1f, 8f, 0.5f), (0.25f, 3f, 0.1f), (-0.15f, 1f, 0.8f) })
        {
            BrushStrokeRecord r = Record(bend, profile) with { StartTime = 0f, EndTime = 1f };

            //Act
            StrokeRasterizer.Prepared p = Prepare(frame, r, progress);

            //Assert
            p.Live.Should().BeTrue();
            foreach (PointF q in r.ToShape(progress).GetDrawnPoints())
            {
                float dx = q.X + 0.0f - p.Cx, dy = q.Y - p.Cy;
                float s = (dx * p.Sx) + (dy * p.Sy), a = (dx * p.Ax) + (dy * p.Ay);
                s.Should().BeInRange(p.SLo - 1e-3f, p.SHi + 1e-3f);
                a.Should().BeInRange(p.ALo - 1e-3f, p.AHi + 1e-3f);
            }
        }
        StrokeRasterizer.Extent(6f, 7f, 4f, -0.5f, 0.5f, out float lo, out float hi);
        (lo, hi).Should().Be((-13f, 7f));
    }

    [Fact]
    public void The_boil_redraw_number_is_the_floor_of_time_times_rate()
    {
        //Assert
        StrokeBoil.GetEpoch(0.0, 10f).Should().Be(0);
        StrokeBoil.GetEpoch(0.0999, 10f).Should().Be(0);
        StrokeBoil.GetEpoch(0.1, 10f).Should().Be(1);
        StrokeBoil.GetEpoch(1.25, 8f).Should().Be(10);
        StrokeBoil.GetEpoch(-0.05, 10f).Should().Be(-1);
        StrokeBoil.GetEpoch(-0.1, 10f).Should().Be(-1);
        StrokeBoil.GetEpoch(-0.1001, 10f).Should().Be(-2);
        StrokeBoil.GetEpoch(5.0, 0f).Should().Be(0);
        StrokeBoil.GetEpoch(5.0, -3f).Should().Be(0);
        StrokeBoil.GetEpoch(double.NaN, 10f).Should().Be(0);
        StrokeBoil.GetEpoch(5.0, float.PositiveInfinity).Should().Be(0);
    }

    [Fact]
    public void The_boil_jitter_is_the_32_bit_hash_by_hand()
    {
        //Arrange: noise_hash(7, 12345, 3, k), computed by hand from the shader (the reference test's values)
        var boil = new StrokeBoil { Rate = 10f, Offset = 2f, Turn = 5f, Size = 0.1f, Seed = 7 };
        var frame = new StrokeRasterizer.Frame { Set = new BrushStrokeSet(Array.Empty<BrushStrokeRecord>()), Boil = boil };
        BrushStrokeRecord r = Record(0f, 4f) with { Angle = 0f, Seed = 12345 };
        var still = new StrokeRasterizer.Frame { Set = frame.Set };

        //Act
        StrokeRasterizer.Prepared boiled = StrokeRasterizer.PrepareOne(frame, r, 255, 0.35f, true, 3, null, 1f, false, 1000, 1000);
        StrokeRasterizer.Prepared plain = Prepare(still, r, 0.35f);

        //Assert
        ShaderNoise.Hash(7u, 12345, 3, 0).Should().Be(0x463f3be9u);
        ShaderNoise.Hash(7u, 12345, 3, 1).Should().Be(0x8623621du);
        ShaderNoise.Hash(7u, 12345, 3, 2).Should().Be(0x0af61101u);
        ShaderNoise.Hash(7u, 12345, 3, 3).Should().Be(0x64789802u);
        boiled.Cx.Should().Be(40f + (2f * Unit(0x463f3be9u)));
        boiled.Cy.Should().Be(30f + (2f * Unit(0x8623621du)));
        float k = 1f + (0.1f * Unit(0x64789802u));
        boiled.Half.Should().Be(14f * k * 0.5f);
        plain.Half.Should().Be(7f);
        Unit(0u).Should().Be(-1f);
        Unit(uint.MaxValue).Should().Be(1f);
        ((Action)(() => new BrushStrokesShape(frame.Set, new BrushStrokesOptions { Boil = new StrokeBoil { Size = 1f } }))).Should().Throw<ArgumentException>();
        ((Action)(() => new BrushStrokesShape(frame.Set, new BrushStrokesOptions { Boil = new StrokeBoil { Rate = float.NaN } }))).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Two_anchors_blend_linearly_and_an_index_past_the_list_is_the_identity()
    {
        //Arrange
        var frame = new StrokeRasterizer.Frame
        {
            Set = new BrushStrokeSet(Array.Empty<BrushStrokeRecord>()),
            Anchors = new[] { Matrix3x2.CreateTranslation(100f, 0f), Matrix3x2.CreateRotation(MathF.PI / 2f) },
        };
        BrushStrokeRecord r = Record(0f, 4f) with { Center = new PointF(10f, 0f), Angle = 0f, FirstAnchor = 0, SecondAnchor = 1 };

        //Act
        StrokeRasterizer.Prepared first = Prepare(frame, r with { AnchorBlend = 0f }, 0f);
        StrokeRasterizer.Prepared second = Prepare(frame, r with { AnchorBlend = 1f }, 0f);
        StrokeRasterizer.Prepared half = Prepare(frame, r with { AnchorBlend = 0.5f }, 0f);
        StrokeRasterizer.Prepared missing = Prepare(frame, r with { FirstAnchor = 5, SecondAnchor = 5 }, 0f);

        //Assert
        (first.Cx, first.Cy).Should().Be((110f, 0f));
        second.Cx.Should().BeApproximately(0f, 1e-5f);
        second.Cy.Should().BeApproximately(10f, 1e-5f);
        half.Cx.Should().BeApproximately(55f, 1e-5f);
        half.Cy.Should().BeApproximately(5f, 1e-5f);
        (missing.Cx, missing.Cy).Should().Be((10f, 0f));
    }

    [Fact]
    public void A_followed_element_gives_its_transform_at_the_sessions_time_and_again_after_a_seek_back()
    {
        //Arrange
        using var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(200, 100) });
        session.AddLayer("Figure", Color.White);
        DrawingShape figure = session.DrawCircle(0f, 0f, 5f);
        var track = new PointTrack { { 0.0, new PointF(0f, 0f) }, { 2.0, new PointF(100f, 40f) } };
        session.Animations.Bind(figure, AnimatedProperty.Position, track);
        StrokeAnchor follow = StrokeAnchor.FollowElement(figure);
        StrokeAnchor fixedAnchor = StrokeAnchor.Fixed(DrawingTransform.Translate(5f, 6f));

        //Act
        session.Time = 1.0;
        Matrix3x2 atOne = follow.Resolve();
        session.Time = 2.0;
        session.Time = 1.0;
        Matrix3x2 again = follow.Resolve();

        //Assert
        atOne.Should().Be(Matrix3x2.CreateTranslation(50f, 20f));
        again.Should().Be(atOne);
        fixedAnchor.Resolve().Should().Be(Matrix3x2.CreateTranslation(5f, 6f));
        follow.ResolveFixed().Should().Be(Matrix3x2.Identity);
    }

    [Fact]
    public void A_stroke_narrower_than_a_pixel_is_one_pixel_wide_at_less_alpha()
    {
        //Arrange
        var frame = new StrokeRasterizer.Frame { Set = new BrushStrokeSet(Array.Empty<BrushStrokeRecord>()), ToDevice = Matrix3x2.CreateScale(2f) };
        BrushStrokeRecord thin = Record(0f, 4f) with { Width = 0.25f, Color = Color.FromRgb(255, 255, 255) };

        //Act
        StrokeRasterizer.Prepared p = Prepare(frame, thin, 0f);

        //Assert
        p.A.Should().BeApproximately(0.5f, 1e-6f);
        p.Half.Should().BeApproximately(0.25f, 1e-6f);
    }

    private static BrushStrokesShape VariedShape(int count, bool boil, bool pickup)
    {
        var random = new DrawingRandom(42);
        var records = new List<BrushStrokeRecord>();
        for (int i = 0; i < count; i++)
        {
            records.Add(new BrushStrokeRecord(new PointF((float)random.Uniform(-10, 266), (float)random.Uniform(-10, 266)), (float)random.Uniform(8, 60),
                (float)random.Uniform(0.4, 14), (float)random.Uniform(-180, 180), Color.FromRgba((byte)random.NextInt(256), (byte)random.NextInt(256), (byte)random.NextInt(256), (byte)random.NextInt(120, 256)))
            {
                Bend = (float)random.Uniform(-0.3, 0.3),
                Profile = random.NextInt(3) switch { 0 => 2f, 1 => 4f, _ => 6.5f },
                Tip = (ushort)random.NextInt(3),
                Seed = (uint)random.NextInt(1000000),
                Load = (float)random.Uniform(0.5, 1.0),
                StartTime = (float)random.Uniform(0, 1),
                EndTime = 1f,
            });
        }
        var shape = new BrushStrokesShape(new BrushStrokeSet(records), new BrushStrokesOptions
        {
            HeadSoftness = 0.2f,
            Boil = boil ? new StrokeBoil() : null,
            Flow = boil ? new StrokeFlow() : null,
        })
        { Tips = TestTips() };
        if (pickup)
        {
            var picture = new DrawingPlaneImage(32, 32);
            picture.Fill((x, y) => new Vector4(x / 31f, y / 31f, 0.5f, (x + y) % 7 == 0 ? 0f : 1f));
            shape.Pickup = new StrokePickup(StrokeColorSource.FromPlaneImage(picture), new RectangleF(0, 0, 256, 256)) { OwnWeight = 0.2f };
        }
        return shape;
    }

    internal static BrushTips TestTips()
    {
        var a = new DrawingPlane(32, 8);
        var b = new DrawingPlane(16, 16);
        a.Fill((x, y) => 0.4f + (0.6f * ((x * 7 + y * 3) % 5) / 4f));
        b.Fill((x, y) => (x + y) % 3 == 0 ? 0.2f : 1f);
        return new BrushTips(32, 8, new[] { new BrushTip(a, b), new BrushTip(b) });
    }

    private static void SameBits(DrawingPlaneImage a, DrawingPlaneImage b)
    {
        foreach ((DrawingPlane pa, DrawingPlane pb) in new[] { (a.R, b.R), (a.G, b.G), (a.B, b.B), (a.A, b.A) })
        {
            for (int i = 0; i < pa.Data.Length; i++)
            {
                BitConverter.SingleToInt32Bits(pa.Data[i]).Should().Be(BitConverter.SingleToInt32Bits(pb.Data[i]));
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void RenderToPlaneImage_gives_the_same_bits_on_one_thread_and_on_many(bool boil, bool pickup)
    {
        //Arrange
        BrushStrokesShape shape = VariedShape(1500, boil, pickup);
        var transform = Matrix3x2.CreateRotation(0.1f) * Matrix3x2.CreateScale(1.1f, 0.95f) * Matrix3x2.CreateTranslation(-3f, 5f);
        int saved = PlaneKernels.MaxDegreeOfParallelism;
        DrawingPlaneImage one, many;

        //Act
        try
        {
            PlaneKernels.MaxDegreeOfParallelism = 1;
            one = shape.RenderToPlaneImage(new Size(256, 256), transform, 0.7);
            PlaneKernels.MaxDegreeOfParallelism = 0;
            many = shape.RenderToPlaneImage(new Size(256, 256), transform, 0.7);
        }
        finally
        {
            PlaneKernels.MaxDegreeOfParallelism = saved;
        }

        //Assert
        SameBits(one, many);
        float covered = 0f;
        foreach (float v in one.A.Data) { covered += v; }
        covered.Should().BeGreaterThan(256f * 256f * 0.3f);
    }

    [Fact]
    public void The_pixels_do_not_depend_on_where_the_target_box_and_its_tiles_lie()
    {
        //Arrange
        BrushStrokesShape shape = VariedShape(400, true, false);
        StrokeRasterizer.Frame frame = shape.CreateFrame(0.6, Matrix3x2.Identity, true);
        StrokeRasterizer.Prepared[] prepared = StrokeRasterizer.Prepare(frame, 256, 256);
        var whole = new float[256 * 256 * 4];
        var part = new float[150 * 120 * 4];

        //Act
        StrokeRasterizer.Rasterize(prepared, frame.Tips, 0, 0, 256, 256, whole, null);
        StrokeRasterizer.Rasterize(prepared, frame.Tips, 34, 70, 150, 120, part, null);

        //Assert
        for (int y = 0; y < 120; y++)
        {
            for (int x = 0; x < 150; x++)
            {
                for (int c = 0; c < 4; c++)
                {
                    part[(((y * 150) + x) * 4) + c].Should().Be(whole[((((y + 70) * 256) + x + 34) * 4) + c]);
                }
            }
        }
    }

    [Fact]
    public void The_height_pass_adds_coverage_times_the_tips_height_times_the_load()
    {
        //Arrange
        var records = new[]
        {
            new BrushStrokeRecord(new PointF(20f, 16f), 30f, 12f, 0f, Color.FromRgb(10, 20, 30)) { Load = 0.5f },
            new BrushStrokeRecord(new PointF(20f, 16f), 30f, 12f, 0f, Color.FromRgb(10, 20, 30)) { Load = 0.5f },
        };
        var shape = new BrushStrokesShape(new BrushStrokeSet(records));
        StrokeRasterizer.Frame frame = shape.CreateFrame(0, Matrix3x2.Identity, true);
        StrokeRasterizer.Prepared[] prepared = StrokeRasterizer.Prepare(frame, 40, 32);
        var colour = new float[40 * 32 * 4];
        var heights = new float[40 * 32];

        //Act
        StrokeRasterizer.Rasterize(prepared, null, 0, 0, 40, 32, colour, heights);

        //Assert
        heights[(16 * 40) + 20].Should().Be(1f);
        heights[0].Should().Be(0f);
        colour[(((16 * 40) + 20) * 4) + 3].Should().Be(0.75f);
    }
}
