using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Effects;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Strokes;
using CodeBrix.Imaging.Drawing.Tests.Strokes;
using SilverAssertions;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Effects;

/// <summary>
/// A layer's surface finish: the checks, the light vector, ports of the reference crate's CPU
/// mirrors of the weave and shading (a plain weave of period two threads hidden by thick paint, the
/// weave noise on the renderer's hash, flat areas unchanged and ridges facing the light brighter), the
/// height pass of a finished layer (the stroke sets' paint times opacity and impasto), the finish on a
/// plane image equal to the finished layer, the looks that draw none, and thread-count independence.
/// </summary>
public class SurfaceFinishTests
{
    private static BrushStrokeSet Strokes()
    {
        var records = new List<BrushStrokeRecord>();
        for (int i = 0; i < 20; i++)
        {
            records.Add(new BrushStrokeRecord(new PointF(40f + (i * 25f), 100f), 40f, 10f, 0f, Color.FromRgb(200, 80, 40)));
        }
        return new BrushStrokeSet(records);
    }

    private static DrawingSession Session(SurfaceFinish finish, float opacity = 1f)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(640, 360), LayerOpacity = 255 });
        DrawingLayer layer = session.AddLayer("Paint", Color.White);
        layer.SurfaceFinish = finish;
        var shape = new BrushStrokesShape(Strokes()) { Tips = StrokeRasterizerTests.TestTips(), Opacity = opacity };
        session.DrawBrushStrokes(shape);
        return session;
    }

    private static byte[] Live(DrawingSession session, SessionRenderOptions options)
    {
        var info = new SKImageInfo(320, 180, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap))
        {
            if (options == null) { session.Render(canvas, info); }
            else { session.Render(canvas, info, options); }
        }
        return EffectProcessor.ReadStraight(bitmap);
    }

    [Fact]
    public void SurfaceFinish_is_checked_and_a_layer_keeps_its_finish_when_a_new_one_is_unusable()
    {
        //Arrange
        var session = new DrawingSession();
        DrawingLayer layer = session.AddLayer("Paint", Color.White);

        //Act
        layer.SurfaceFinish = new SurfaceFinish();
        Action elevation = () => layer.SurfaceFinish = new SurfaceFinish { LightElevation = 0f };
        Action gloss = () => layer.SurfaceFinish = new SurfaceFinish { Gloss = 2f };
        Action impasto = () => layer.SurfaceFinish = new SurfaceFinish { Impasto = -1f };
        Action spacing = () => layer.SurfaceFinish = new SurfaceFinish { Weave = new CanvasWeave { Spacing = 0f } };
        Action irregularity = () => new SurfaceFinish { Weave = new CanvasWeave { Irregularity = 1.5f } }.Validate();

        //Assert
        elevation.Should().Throw<ArgumentException>().Which.Message.Should().Contain("elevation");
        gloss.Should().Throw<ArgumentException>().Which.Message.Should().Contain("gloss");
        impasto.Should().Throw<ArgumentException>().Which.Message.Should().Contain("impasto");
        spacing.Should().Throw<ArgumentException>().Which.Message.Should().Contain("spacing");
        irregularity.Should().Throw<ArgumentException>().Which.Message.Should().Contain("irregularity");
        layer.SurfaceFinish.Should().NotBeNull();
        layer.SurfaceFinish.Gloss.Should().Be(0.15f);
        layer.SurfaceFinish = null;
        layer.SurfaceFinish.Should().BeNull();
    }

    [Fact]
    public void LightVector_points_towards_the_upper_left_and_up()
    {
        //Arrange
        var finish = new SurfaceFinish();

        //Act
        finish.LightVector(out float x, out float y, out float z);

        //Assert
        float c = MathF.Cos(35f * MathF.PI / 180f), s = MathF.Sin(35f * MathF.PI / 180f);
        MathF.Abs(x - (c * MathF.Cos(225f * MathF.PI / 180f))).Should().BeLessThan(1e-6f);
        MathF.Abs(y - (c * MathF.Sin(225f * MathF.PI / 180f))).Should().BeLessThan(1e-6f);
        MathF.Abs(z - s).Should().BeLessThan(1e-6f);
        x.Should().BeLessThan(0f);
        y.Should().BeLessThan(0f);
    }

    [Fact]
    public void WeaveHeight_is_a_plain_weave_of_period_two_threads_hidden_by_thick_paint()
    {
        //Arrange
        float Plain(float u, float v) => LayerSurfacePass.WeaveHeight(0.35f, 3f, 0f, 0f, 0u, u, v);
        float Rough(float u, float v) => LayerSurfacePass.WeaveHeight(0.35f, 3f, 1f, 0f, 3u, u, v);
        float Turned(float u, float v) => LayerSurfacePass.WeaveHeight(0.35f, 3f, 0f, MathF.PI / 2f, 0u, u, v);

        //Act / Assert
        MathF.Abs(Plain(1.5f, 1.5f) - 0.35f).Should().BeLessThan(1e-6f);
        MathF.Abs(Plain(4.5f, 1.5f) - 0.35f).Should().BeLessThan(1e-6f);
        MathF.Abs(Plain(0f, 0f)).Should().BeLessThan(1e-6f);
        foreach ((float u, float v) in new[] { (0.3f, 0.7f), (2.2f, 5.1f), (7.9f, 1.3f) })
        {
            MathF.Abs(Plain(u, v) - Plain(u + 6f, v)).Should().BeLessThan(1e-5f);
            MathF.Abs(Plain(u, v) - Plain(u, v + 6f)).Should().BeLessThan(1e-5f);
            float h = Rough(u, v);
            h.Should().BeGreaterThanOrEqualTo(0f);
            h.Should().BeLessThanOrEqualTo((0.35f * 1.25f) + 1e-6f);
        }
        MathF.Abs(Turned(1.5f, -1.5f) - Plain(-1.5f, -1.5f)).Should().BeLessThan(1e-5f);
        LayerSurfacePass.WeaveShowing(0f).Should().Be(1f);
        LayerSurfacePass.WeaveShowing(0.6f).Should().Be(0f);
        LayerSurfacePass.WeaveShowing(2f).Should().Be(0f);
        LayerSurfacePass.WeaveShowing(0.3f).Should().BeInRange(0.001f, 0.999f);
    }

    [Fact]
    public void WeaveNoise_is_the_renderers_hash_at_the_lattice_and_smooth_between()
    {
        //Act / Assert
        foreach ((int x, int y) in new[] { (0, 0), (3, -2), (-7, 11) })
        {
            float corner = ((ShaderNoise.Hash(5u, x, y, 0) / 4294967295f) * 2f) - 1f;
            MathF.Abs(LayerSurfacePass.WeaveNoise(5u, x, y) - corner).Should().BeLessThan(1e-6f);
        }
        float previous = LayerSurfacePass.WeaveNoise(5u, 0f, 0.5f);
        for (int i = 1; i <= 100; i++)
        {
            float v = LayerSurfacePass.WeaveNoise(5u, i * 0.01f, 0.5f);
            v.Should().BeInRange(-1f, 1f);
            MathF.Abs(v - previous).Should().BeLessThan(0.06f);
            previous = v;
        }
    }

    [Fact]
    public void FinishShade_keeps_flat_areas_and_brightens_a_ridge_facing_the_light()
    {
        //Arrange
        new SurfaceFinish().LightVector(out float lx, out float ly, out float lz);

        //Act
        LayerSurfacePass.FinishShade(lx, ly, lz, 0.6f, 0.15f, 0f, 0f, 1f, out float flatShade, out float flatHighlight);
        LayerSurfacePass.FinishShade(lx, ly, lz, 0.6f, 0f, 0.5f, 0.5f, 1f, out float facing, out _);
        LayerSurfacePass.FinishShade(lx, ly, lz, 0.6f, 0f, -0.5f, -0.5f, 1f, out float away, out _);
        LayerSurfacePass.FinishShade(lx, ly, lz, 0f, 0f, 0.5f, 0.5f, 1f, out float noRelief, out _);
        LayerSurfacePass.FinishShade(lx, ly, lz, 0.6f, 0.5f, 0.3f, 0.3f, 1f, out _, out float glossy);
        LayerSurfacePass.FinishShade(lx, ly, lz, 0.6f, 0.5f, 0.3f, 0.3f, 0f, out _, out float bare);

        //Assert
        MathF.Abs(flatShade - 1f).Should().BeLessThan(1e-6f);
        MathF.Abs(flatHighlight).Should().BeLessThan(1e-6f);
        facing.Should().BeGreaterThan(1f);
        away.Should().BeLessThan(1f);
        noRelief.Should().Be(1f);
        glossy.Should().BeGreaterThan(0f);
        bare.Should().Be(0f);
        LayerSurfacePass.SmoothStep(0f, 1f, 0.5f).Should().Be(0.5f);
    }

    [Fact]
    public void A_finished_layers_height_record_is_its_stroke_sets_paint_times_opacity_and_impasto()
    {
        //Arrange
        var shape = new BrushStrokesShape(Strokes()) { Tips = StrokeRasterizerTests.TestTips(), Opacity = 0.6f };
        var size = new Size(640, 360);
        var sink = new HeightSink(640, 360, 1.25f);
        DrawingPlane expected = shape.RenderHeightPlane(size, Matrix3x2.Identity, 0.0);

        //Act
        using (HeightSink.Enter(sink))
        {
            using var bitmap = new SKBitmap(640, 360, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            ElementPainter.Draw(canvas, shape, SKColors.Black, 0.0);
        }

        //Assert
        float factor = (DrawingRenderer.ScaleAlpha(255, 0.6f) / 255f) * 1.25f;
        float worst = 0f;
        for (int i = 0; i < expected.Data.Length; i++) { worst = MathF.Max(worst, MathF.Abs(sink.Heights[i] - (expected.Data[i] * factor))); }
        worst.Should().BeLessThan(1e-5f);
        expected.Data.Max().Should().BeGreaterThan(0.5f);
    }

    [Fact]
    public void A_finished_layer_equals_the_finish_applied_to_its_unfinished_picture()
    {
        //Arrange
        var finish = new SurfaceFinish { Relief = 0.9f, Gloss = 0.3f, Weave = new CanvasWeave { Spacing = 4f, Irregularity = 0.5f, Seed = 2 } };
        var size = new Size(320, 180);
        DrawingSession plain = Session(null);
        DrawingSession finished = Session(finish);
        var shape = new BrushStrokesShape(Strokes()) { Tips = StrokeRasterizerTests.TestTips() };

        //Act
        DrawingPlaneImage manual = plain.ExportPlaneImage(size, false);
        finish.ApplyTo(manual, shape.RenderHeightPlane(size, Matrix3x2.CreateScale(0.5f), 0.0), Matrix3x2.CreateScale(0.5f));
        DrawingPlaneImage drawn = finished.ExportPlaneImage(size, false);
        DrawingPlaneImage unlit = plain.ExportPlaneImage(size, false);

        //Assert
        byte[] a = manual.ToRgba(), b = drawn.ToRgba(), u = unlit.ToRgba();
        int worst = 0, differs = 0;
        for (int i = 0; i < a.Length; i++)
        {
            //Premultiplied: a canvas that stores premultiplied bytes rounds faint edges' straight colour widely
            int alphaA = a[(i & ~3) + 3], alphaB = b[(i & ~3) + 3];
            int pa = (i & 3) == 3 ? a[i] : (a[i] * alphaA) / 255, pb = (i & 3) == 3 ? b[i] : (b[i] * alphaB) / 255;
            worst = Math.Max(worst, Math.Abs(pa - pb));
            if (u[i] != b[i]) { differs++; }
        }
        worst.Should().BeLessThanOrEqualTo(2);
        differs.Should().BeGreaterThan(1000);
    }

    [Fact]
    public void ApplyTo_without_relief_or_gloss_leaves_the_picture_unchanged_and_is_the_same_at_any_thread_count()
    {
        //Arrange
        var picture = new DrawingPlaneImage(120, 90);
        picture.Fill((x, y) => new Vector4(x / 119f, y / 89f, 0.4f, (x + y) % 9 == 0 ? 0f : 0.9f));
        var paint = new DrawingPlane(120, 90);
        paint.Fill((x, y) => MathF.Max(0f, 1f - (MathF.Abs(x - 60f) / 30f)));
        var none = new SurfaceFinish { Relief = 0f, Gloss = 0f };
        var lit = new SurfaceFinish { Weave = new CanvasWeave { Spacing = 5f } };
        int saved = PlaneKernels.MaxDegreeOfParallelism;
        byte[] one, many;

        //Act
        DrawingPlaneImage same = picture.Clone();
        none.ApplyTo(same, paint);
        try
        {
            PlaneKernels.MaxDegreeOfParallelism = 1;
            DrawingPlaneImage a = picture.Clone();
            lit.ApplyTo(a, paint, Matrix3x2.CreateRotation(0.3f));
            one = a.ToRgba();
            PlaneKernels.MaxDegreeOfParallelism = 0;
            DrawingPlaneImage b = picture.Clone();
            lit.ApplyTo(b, paint, Matrix3x2.CreateRotation(0.3f));
            many = b.ToRgba();
        }
        finally
        {
            PlaneKernels.MaxDegreeOfParallelism = saved;
        }

        //Assert
        same.ToRgba().Should().Equal(picture.ToRgba());
        one.Should().Equal(many);
        one.Should().NotEqual(picture.ToRgba());
    }

    [Fact]
    public void The_flat_look_and_effects_off_draw_no_finish_and_an_authored_layer_keeps_it()
    {
        //Arrange
        DrawingSession plain = Session(null);
        DrawingSession finished = Session(new SurfaceFinish { Relief = 1f });
        var flat = new SessionRenderOptions { Paint = SessionPaint.Flat };
        var off = new SessionRenderOptions { Effects = false };
        var authored = new SessionRenderOptions { Paint = SessionPaint.Flat };
        authored.AuthoredLayers.Add("Paint");

        //Act / Assert
        Live(finished, flat).Should().Equal(Live(plain, flat));
        Live(finished, off).Should().Equal(Live(plain, off));
        Live(finished, authored).Should().Equal(Live(finished, null));
        Live(finished, null).Should().NotEqual(Live(plain, null));
    }
}
