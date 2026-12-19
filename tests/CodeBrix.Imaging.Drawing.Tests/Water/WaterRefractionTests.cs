using System;
using System.Linq;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Rendering;
using CodeBrix.Imaging.Drawing.Shapes;
using CodeBrix.Imaging.Drawing.Water;
using SilverAssertions;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Water;

/// <summary>
/// Water seen through and mirrored - ports of the reference crate's CPU mirrors of the composite
/// shader's water (the per-pixel ripple loop equals the field's own queries, a pixel's water point and
/// offset follow the drawing space, strength 0 without light leaves the picture unchanged, shading,
/// glints and the caustic light by their formulas, a height picture's red channel and four-tap slope,
/// the mirror and its fade, the region growth) and the layer and session paths (live after seeks equal
/// fresh, the looks, the cap's report, one thread equals many).
/// </summary>
public class WaterRefractionTests
{
    private static RectangleF Place() => new RectangleF(0f, 0f, 640f, 360f);

    private static RippleField Field() => new RippleField(Place())
        .WithDrops(new[] { new RippleDrop(new PointF(200f, 150f), 0.5), new RippleDrop(new PointF(420f, 220f), 1.2) { Strength = 0.7f, Size = 1.3f } })
        .WithRain(new RippleRain(3f, 9))
        .WithSwell(RippleSwell.Gentle(4, 160f, 0.6f));

    private static DrawingPlaneImage Picture(int w, int h)
    {
        var image = new DrawingPlaneImage(w, h);
        image.Fill((x, y) => new Vector4(((x / 8) + (y / 8)) % 2 == 0 ? 0.85f : 0.2f, x / (float)w, y / (float)h, 1f));
        return image;
    }

    private static DrawingSession Session(Action<DrawingLayer> setUp, float x = 0f, float y = 0f, float w = 640f, float h = 360f)
    {
        var session = new DrawingSession(new DrawingSessionOptions { CalibrationSize = new Size(640, 360), LayerOpacity = 255 });
        DrawingLayer layer = session.AddLayer("Pool", Color.White);
        session.DrawShape(new RectangleShape(x, y, w, h, 1f, Color.FromRgb(90, 150, 200), true));
        session.DrawShape(new EllipseShape(x + (w / 2f), y + (h / 2f), w / 4f, h / 4f, 1f, Color.FromRgb(230, 200, 60), true));
        setUp(layer);
        return session;
    }

    private static byte[] Live(DrawingSession session, SessionRenderOptions options = null)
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
    public void The_per_pixel_water_equals_the_fields_own_queries_through_the_drawing_map()
    {
        //Arrange
        RippleField walled = new RippleField(new RectangleF(100f, 50f, 300f, 200f), new RippleOptions { Walls = true })
            .WithDrop(new RippleDrop(new PointF(150f, 120f), 0.2));
        foreach (double t in new[] { 0.75, 1.9, 3.3, 6.0, 11.25 })
        {
            foreach (RippleField f in new[] { Field(), walled })
            {
                //Act
                WaterTap tap = WaterSource.Ripples(f).CreateTap(t);

                //Assert
                for (int i = 0; i < 60; i++)
                {
                    float x = 7f + (i * 10.6f), y = 13f + ((i * 37 % 60) * 5.7f);
                    RippleSample s = tap.Evaluate(x, y);
                    s.Height.Should().Be(f.HeightAt(x, y, t));
                    PointF slope = f.SlopeAt(x, y, t);
                    (s.SlopeX, s.SlopeY).Should().Be((slope.X, slope.Y));
                    s.Focus.Should().Be(f.FocusAt(x, y, t));
                }
            }
        }
    }

    [Fact]
    public void A_refraction_of_strength_0_without_shading_glints_or_caustics_leaves_the_picture_unchanged()
    {
        //Arrange
        DrawingPlaneImage picture = Picture(160, 90);
        DrawingPlaneImage copy = picture.Clone();
        var refraction = new WaterRefraction(WaterSource.Ripples(Field())) { Strength = 0f, Shading = 0f };

        //Act
        refraction.ApplyTo(copy, 3.0, Matrix3x2.CreateScale(0.25f));

        //Assert
        copy.ToRgba().Should().Equal(picture.ToRgba());
    }

    [Fact]
    public void A_refraction_bends_the_view_by_the_slope_seen_on_the_device()
    {
        //Arrange: one swell wave; the picture's value at a pixel moves to where the offset points
        var wave = new SwellWave { Angle = 0f, Wavelength = 200f, Height = 2f, Speed = 0f };
        RippleField f = new RippleField(Place()).WithSwell(new RippleSwell(new[] { wave }));
        var image = new DrawingPlaneImage(200, 20);
        image.Fill((x, y) => new Vector4(x / 199f, 0.5f, 0.5f, 1f));
        var refraction = new WaterRefraction(WaterSource.Ripples(f)) { Strength = 5f, Shading = 0f };

        //Act
        refraction.ApplyTo(image, 0.0);

        //Assert: at x the content is read at x + 5 dh/dx, so the red ramp shifts by that much
        for (int x = 20; x < 180; x += 17)
        {
            float slope = f.SlopeAt(x + 0.5f, 10.5f, 0.0).X;
            float expected = (x + (5f * slope)) / 199f;
            MathF.Abs(image.R.Data[(10 * 200) + x] - expected).Should().BeLessThan(1e-4f);
        }
    }

    [Fact]
    public void Shading_is_1_on_flat_water_and_glints_follow_the_formula()
    {
        //Arrange: a still field (flat water) and a picture of one grey
        var picture = new DrawingPlaneImage(8, 8);
        picture.Fill((x, y) => new Vector4(0.3f, 0.3f, 0.3f, 1f));
        var flat = new WaterRefraction(WaterSource.Ripples(new RippleField(Place())))
        {
            Glints = new WaterGlints { Amount = 0.8f, Sharpness = 20f, Color = Color.White },
        };

        //Act
        DrawingPlaneImage lit = picture.Clone();
        flat.ApplyTo(lit, 0.0);

        //Assert
        WaterRefraction.LightVector(225f, 45f, out _, out _, out float lz);
        float glintFlat = 0.8f * MathF.Pow(MathF.Max((-lz) + (2f * lz * 1f), 1e-6f), 20f);
        MathF.Abs(lit.R.Data[0] - (picture.R.Data[0] + glintFlat)).Should().BeLessThan(1e-6f);
    }

    [Fact]
    public void The_caustic_light_lights_the_contents_colour_and_black_stays_black()
    {
        //Arrange
        var picture = new DrawingPlaneImage(40, 30);
        picture.Fill((x, y) => x < 20 ? new Vector4(0.4f, 0.4f, 0.4f, 1f) : new Vector4(0f, 0f, 0f, 1f));
        var refraction = new WaterRefraction(WaterSource.Ripples(new RippleField(Place())))
        {
            Shading = 0f,
            Caustics = new CausticLight { Strength = 1f, Focus = 0f, Color = Color.White },
        };

        //Act
        DrawingPlaneImage lit = picture.Clone();
        refraction.ApplyTo(lit, 8.0);

        //Assert
        int brighter = 0;
        for (int y = 0; y < 30; y++)
        {
            for (int x = 0; x < 40; x++)
            {
                int i = (y * 40) + x;
                float v = ShaderNoise.Caustics(0u, (x + 0.5f) * 0.02f, (y + 0.5f) * 0.02f, 2f);
                float expected = x < 20 ? MathF.Min(0.4f + (0.4f * 0.5f * (v + 1f)), 1f) : 0f;
                MathF.Abs(lit.R.Data[i] - expected).Should().BeLessThan(1e-5f);
                if (lit.R.Data[i] > 0.4f) { brighter++; }
            }
        }
        brighter.Should().BeGreaterThan(0);
    }

    [Fact]
    public void A_height_picture_is_decoded_from_its_red_channel_and_its_slope_comes_from_four_taps()
    {
        //Arrange: a 64 x 32 picture whose red byte rises by 2 per pixel
        var rgba = new byte[64 * 32 * 4];
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int o = ((y * 64) + x) * 4;
                rgba[o] = (byte)(64 + (2 * x));
                rgba[o + 3] = 255;
            }
        }
        using ImageSource picture = ImageSource.FromRgba(rgba, 64, 32);
        WaterSource source = WaterSource.Picture(picture, new RectangleF(0f, 0f, 320f, 160f), 5f);

        //Act
        RippleSample water = source.CreateTap(0.0).Evaluate(100f, 80f);

        //Assert: per texel (5 units) the byte rises by 2: dh/dx = 2 / 255 x 10 / 5
        MathF.Abs(water.SlopeX - (2f / 255f * 10f / 5f)).Should().BeLessThan(1e-4f);
        MathF.Abs(water.SlopeY).Should().BeLessThan(1e-6f);
        MathF.Abs(water.Focus).Should().BeLessThan(1e-4f);
        (source.PictureWidth, source.PictureHeight, source.Height).Should().Be((64, 32, 5f));
    }

    [Fact]
    public void A_reflection_mirrors_device_points_about_the_waterline_and_fades_with_depth()
    {
        //Arrange: a level line at y 200 (device = calibrated here), with a gap of 10
        LayerSurfacePass level = LayerSurfacePass.Create(null, null, new WaterReflection(200f), Matrix3x2.Identity, Matrix3x2.Identity, 0.0);
        LayerSurfacePass gapped = LayerSurfacePass.Create(null, null, new WaterReflection(200f) { Gap = 10f }, Matrix3x2.Identity, Matrix3x2.Identity, 0.0);
        var camera = Matrix3x2.CreateRotation(30f * MathF.PI / 180f, new Vector2(320f, 180f));
        LayerSurfacePass rolled = LayerSurfacePass.Create(null, null, new WaterReflection(200f) { Gap = 5f }, camera, camera, 0.0);

        //Act
        level.Mirror(50.0, 260.0, out double mx, out double my);
        gapped.Mirror(50.0, 260.0, out double gx, out double gy);
        Vector2 onLine = Vector2.Transform(new Vector2(77f, 200f), camera);
        Vector2 below = Vector2.Transform(new Vector2(77f, 260f), camera);
        Vector2 mirrored = Vector2.Transform(new Vector2(77f, 150f), camera);
        rolled.Mirror(below.X, below.Y, out double rx, out double ry);

        //Assert
        (mx, my).Should().Be((50.0, 140.0));
        (gx, gy).Should().Be((50.0, 160.0));
        Math.Abs(rolled.Depth(onLine.X, onLine.Y)).Should().BeLessThan(1e-3);
        Math.Abs(rx - mirrored.X).Should().BeLessThan(1e-3);
        Math.Abs(ry - mirrored.Y).Should().BeLessThan(1e-3);
    }

    [Fact]
    public void A_reflection_puts_the_faded_tinted_mirror_under_the_content_below_the_line()
    {
        //Arrange: a picture opaque above y 40 and empty below; the line at 40
        var image = new DrawingPlaneImage(30, 100);
        image.Fill((x, y) => y < 40 ? new Vector4(0.8f, 0.4f, 0.2f, 1f) : Vector4.Zero);
        var reflection = new WaterReflection(40f) { Streak = 0f, FadeDistance = 50f, Opacity = 0.6f, Tint = Color.FromRgba(255, 255, 255, 0) };

        //Act
        reflection.ApplyTo(image, 0.0);

        //Assert: just below the line nearly the opacity; half way the half; past the fade nothing
        image.A.Data[(41 * 30) + 5].Should().BeInRange(0.55f, 0.6f);
        MathF.Abs(image.A.Data[(65 * 30) + 5] - 0.3f).Should().BeLessThan(0.02f);
        image.A.Data[(95 * 30) + 5].Should().Be(0f);
        MathF.Abs(image.R.Data[(50 * 30) + 5] - 0.8f).Should().BeLessThan(1e-5f);
        image.A.Data[(20 * 30) + 5].Should().Be(1f);
    }

    [Fact]
    public void The_region_grows_by_the_refractions_reach_and_the_mirrored_content_box()
    {
        //Arrange
        LayerSurfacePass refracted = LayerSurfacePass.Create(null, new WaterRefraction(WaterSource.Ripples(Field())), null, Matrix3x2.Identity,
            Matrix3x2.Identity, 2.0);
        LayerSurfacePass reflected = LayerSurfacePass.Create(null, null, new WaterReflection(200f) { Streak = 0f }, Matrix3x2.Identity,
            Matrix3x2.Identity, 2.0);

        //Act
        bool mirrored = reflected.TryGetReflectionRegion(100f, 60f, 300f, 180f, out float x0, out float y0, out float x1, out float y1);
        bool none = reflected.TryGetReflectionRegion(100f, 250f, 300f, 300f, out _, out _, out _, out _);

        //Assert
        refracted.RefractionReach.Should().BeInRange(2, (int)LayerSurfacePass.MaxWaterOffset);
        mirrored.Should().BeTrue();
        (x0, y0, x1, y1).Should().Be((99f, 219f, 301f, 341f));
        none.Should().BeFalse();
    }

    [Fact]
    public void Refraction_and_reflection_are_checked_and_a_layer_keeps_its_own_when_a_new_one_is_unusable()
    {
        //Arrange
        var session = new DrawingSession();
        DrawingLayer layer = session.AddLayer("Pool", Color.White);
        layer.Refraction = new WaterRefraction(WaterSource.Ripples(Field()));

        //Act
        Action elevation = () => layer.Refraction = new WaterRefraction(WaterSource.Ripples(Field())) { LightElevation = 0f };
        Action glints = () => layer.Refraction = new WaterRefraction(WaterSource.Ripples(Field())) { Glints = new WaterGlints { Sharpness = 0f } };
        Action caustics = () => layer.Refraction = new WaterRefraction(WaterSource.Ripples(Field())) { Caustics = new CausticLight { Frequency = 0f } };
        Action opacity = () => layer.Reflection = new WaterReflection(10f) { Opacity = 2f };
        Action fade = () => layer.Reflection = new WaterReflection(10f) { FadeDistance = 0f };
        Action place = () => WaterSource.Picture(ImageSource.FromRgba(new byte[16], 2, 2), new RectangleF(0f, 0f, 0f, 1f), 1f);

        //Assert
        elevation.Should().Throw<ArgumentException>().Which.Message.Should().Contain("LightElevation");
        glints.Should().Throw<ArgumentException>().Which.Message.Should().Contain("Sharpness");
        caustics.Should().Throw<ArgumentException>().Which.Message.Should().Contain("Frequency");
        opacity.Should().Throw<ArgumentException>().Which.Message.Should().Contain("Opacity");
        fade.Should().Throw<ArgumentException>().Which.Message.Should().Contain("FadeDistance");
        place.Should().Throw<ArgumentException>().Which.Message.Should().Contain("place");
        layer.Refraction.Strength.Should().Be(12f);
        layer.Reflection.Should().BeNull();
    }

    [Fact]
    public void A_refracted_layer_draws_the_water_and_a_live_render_after_seeks_equals_a_fresh_one()
    {
        //Arrange
        var refraction = new WaterRefraction(WaterSource.Ripples(Field()))
        {
            Glints = new WaterGlints(),
            Caustics = new CausticLight(),
        };
        DrawingSession still = Session(_ => { });
        DrawingSession pool = Session(layer => layer.Refraction = refraction);

        //Act
        pool.Time = 2.0;
        byte[] first = Live(pool);
        pool.Time = 5.0;
        Live(pool);
        pool.Time = 2.0;
        byte[] again = Live(pool);
        DrawingSession fresh = Session(layer => layer.Refraction = refraction);
        fresh.Time = 2.0;
        byte[] freshBytes = Live(fresh);

        //Assert
        again.Should().Equal(first);
        freshBytes.Should().Equal(first);
        first.Should().NotEqual(Live(still));
    }

    [Fact]
    public void The_water_stays_under_the_line_look_and_with_effects_off()
    {
        //Arrange
        var refraction = new WaterRefraction(WaterSource.Ripples(Field())) { Shading = 0.6f };
        DrawingSession still = Session(_ => { });
        DrawingSession pool = Session(layer => layer.Refraction = refraction);
        pool.Time = still.Time = 3.0;
        var off = new SessionRenderOptions { Effects = false };

        //Act / Assert
        Live(pool, off).Should().NotEqual(Live(still, off));
    }

    [Fact]
    public void A_reflected_layer_shows_its_mirror_below_the_line()
    {
        //Arrange: a bank above the waterline at 200 (y 60 .. 180)
        DrawingSession bank = Session(layer => layer.Reflection = new WaterReflection(200f), 100f, 60f, 200f, 120f);
        DrawingSession plain = Session(_ => { }, 100f, 60f, 200f, 120f);

        //Act
        byte[] with = Live(bank);
        byte[] without = Live(plain);

        //Assert: at (150, 240) calibrated = (75, 120) live there is the mirror, at (150, 120) the bank as it was
        int below = ((120 * 320) + 75) * 4, above = ((60 * 320) + 75) * 4;
        without[below + 3].Should().Be((byte)0);
        with[below + 3].Should().BeGreaterThan((byte)50);
        with.Skip(above).Take(4).Should().Equal(without.Skip(above).Take(4));
    }

    [Fact]
    public void A_session_refraction_bends_the_whole_live_picture()
    {
        //Arrange
        DrawingSession session = Session(_ => { });
        session.Time = 2.5;
        var options = new SessionRenderOptions { Refraction = new WaterRefraction(WaterSource.Ripples(Field())) };
        var flat = new SessionRenderOptions { Refraction = new WaterRefraction(WaterSource.Ripples(Field())) { Strength = 0f, Shading = 0f } };

        //Act
        byte[] bent = Live(session, options);
        byte[] plain = Live(session);
        byte[] unbent = Live(session, flat);

        //Assert
        bent.Should().NotEqual(plain);
        unbent.Should().Equal(plain);
    }

    [Fact]
    public void A_field_past_the_cap_is_reported_once()
    {
        //Arrange
        RippleField many = new RippleField(Place()).WithDrops(Enumerable.Range(0, 300)
            .Select(i => new RippleDrop(new PointF((i % 20) * 30f, (i / 20) * 20f), 1.0 + (i * 0.001)) { Strength = 1f }));
        DrawingSession session = Session(layer => layer.Refraction = new WaterRefraction(WaterSource.Ripples(many)));
        session.Time = 2.0;

        //Act
        Live(session);
        Live(session);
        var reports = session.TakeReports();

        //Assert
        reports.Count.Should().Be(1);
        reports[0].Kind.Should().Be(SessionReportKind.Water);
        reports[0].Message.Should().Contain("44");
        session.TakeReports().Should().BeEmpty();
    }

    [Fact]
    public void ApplyTo_is_the_same_at_one_thread_and_at_many()
    {
        //Arrange
        var refraction = new WaterRefraction(WaterSource.Ripples(Field())) { Glints = new WaterGlints(), Caustics = new CausticLight() };
        var reflection = new WaterReflection(40f) { Water = WaterSource.Ripples(Field()) };
        int saved = PlaneKernels.MaxDegreeOfParallelism;
        byte[] one, many;

        //Act
        try
        {
            PlaneKernels.MaxDegreeOfParallelism = 1;
            DrawingPlaneImage a = Picture(200, 120);
            refraction.ApplyTo(a, 2.5, Matrix3x2.CreateScale(0.5f));
            reflection.ApplyTo(a, 2.5, Matrix3x2.CreateScale(0.5f));
            one = a.ToRgba();
            PlaneKernels.MaxDegreeOfParallelism = 0;
            DrawingPlaneImage b = Picture(200, 120);
            refraction.ApplyTo(b, 2.5, Matrix3x2.CreateScale(0.5f));
            reflection.ApplyTo(b, 2.5, Matrix3x2.CreateScale(0.5f));
            many = b.ToRgba();
        }
        finally
        {
            PlaneKernels.MaxDegreeOfParallelism = saved;
        }

        //Assert
        one.Should().Equal(many);
        one.Should().NotEqual(Picture(200, 120).ToRgba());
    }
}
