using System;
using System.Collections.Generic;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Models;
using CodeBrix.Imaging.Drawing.Paths;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Rendering;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Shapes;

/// <summary>
/// The live particles of a <see cref="DrawingParticleSystem"/> at one moment, drawn as soft
/// round dots - the way to put the data-only particle system into a drawing session. Each
/// particle is a dot of diameter <see cref="DrawingParticle.Size"/> centred on its
/// (<see cref="DrawingParticle.X"/>, <see cref="DrawingParticle.Y"/>), in the particle's own
/// <see cref="DrawingParticle.Color"/> with that colour's alpha multiplied by
/// <see cref="DrawingParticle.Opacity"/>; particle positions and sizes are read as calibrated
/// drawing units (pixels when the calibration size is the frame size). Dots draw in the
/// system's order (by emitter, then birth number), so later particles paint over earlier ones.
/// The layer's colour and the shape's <see cref="DrawingShape.Color"/> are not used.
/// <para>
/// The particles are computed ONCE, when the shape is created: like every shape, it is a
/// fixed piece of a drawing. To animate, create a new shape per frame (for example in a fresh
/// session, or after clearing the layer) - <see cref="DrawingParticleSystem.GetParticles(double)"/>
/// is a pure function of time, so any frame can be drawn in any order.
/// </para>
/// </summary>
public sealed class ParticlesShape : DrawingShape
{
    private readonly DrawingParticle[] _particles;

    /// <summary>The particle system the particles were taken from.</summary>
    public DrawingParticleSystem ParticleSystem { get; }

    /// <summary>The moment, in seconds, at which the particles were taken.</summary>
    public double Time { get; }

    /// <summary>
    /// How soft each dot's edge is, 0..1: the fraction of the radius, measured inwards from
    /// the edge, over which the dot fades linearly from its colour to transparent. 1 (the
    /// default) fades all the way from the centre; 0 draws a plain anti-aliased disc.
    /// </summary>
    public float Softness { get; }

    /// <summary>How each dot's soft edge is drawn; <see cref="ParticleEdgeMode.Gradient"/> by default.</summary>
    public ParticleEdgeMode EdgeMode { get; }

    /// <summary>The particles this shape draws, in drawing order.</summary>
    public IReadOnlyList<DrawingParticle> Particles => _particles;

    /// <summary>
    /// Takes the live particles of <paramref name="system"/> at <paramref name="time"/> and
    /// creates a shape that draws them as soft dots.
    /// </summary>
    /// <param name="system">The particle system to draw.</param>
    /// <param name="time">The moment, in seconds, whose particles to draw.</param>
    /// <param name="softness">How soft each dot's edge is, 0..1 (see <see cref="Softness"/>); 1 by default.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="time"/> is not finite or <paramref name="softness"/> is outside 0..1.</exception>
    public ParticlesShape(DrawingParticleSystem system, double time, float softness = 1f)
        : this(system, time, softness, ParticleEdgeMode.Gradient)
    {
    }

    /// <summary>
    /// Takes the live particles of <paramref name="system"/> at <paramref name="time"/> and
    /// creates a shape that draws them as soft dots with the given edge.
    /// </summary>
    /// <param name="system">The particle system to draw.</param>
    /// <param name="time">The moment, in seconds, whose particles to draw.</param>
    /// <param name="softness">How soft each dot's edge is, 0..1 (see <see cref="Softness"/>).</param>
    /// <param name="edgeMode">How the soft edge is drawn (<see cref="ParticleEdgeMode.Gradient"/> is the original drawing).</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="system"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="time"/> is not finite, <paramref name="softness"/> is outside 0..1 or <paramref name="edgeMode"/> is not defined.</exception>
    public ParticlesShape(DrawingParticleSystem system, double time, float softness, ParticleEdgeMode edgeMode)
        : base(Stroke.DefaultWidth, (Color?)null)
    {
        if (!Enum.IsDefined(edgeMode)) { throw new ArgumentOutOfRangeException(nameof(edgeMode)); }
        EdgeMode = edgeMode;
        if (system == null) { throw new ArgumentNullException(nameof(system)); }
        if (!double.IsFinite(time)) { throw new ArgumentOutOfRangeException(nameof(time)); }
        if (!(softness >= 0f && softness <= 1f)) { throw new ArgumentOutOfRangeException(nameof(softness)); }
        ParticleSystem = system;
        Time = time;
        Softness = softness;
        var particles = new List<DrawingParticle>();
        system.GetParticles(time, particles);
        _particles = particles.ToArray();
    }

    /// <summary>Each live particle's dot (a circle of its size, where its size is above 0) as closed contours.</summary>
    /// <returns>The outline.</returns>
    public override PathGeometry GetOutline()
    {
        var builder = new PathGeometryBuilder();
        foreach (DrawingParticle particle in Particles)
        {
            if (particle.Size > 0f) { builder.AddCircle(new PointF(particle.X, particle.Y), particle.Size / 2f); }
        }
        return builder.Build();
    }

    /// <summary>
    /// Reports the union of the dots' squares (centre plus and minus half the size); an empty
    /// rectangle when no particle is alive.
    /// </summary>
    /// <returns>The bounds in calibrated drawing units.</returns>
    public override RectangleF? GetBounds()
    {
        bool any = false;
        float left = 0f, top = 0f, right = 0f, bottom = 0f;
        foreach (DrawingParticle particle in _particles)
        {
            if (!(particle.Size > 0f)) { continue; }
            float half = particle.Size / 2f;
            float l = particle.X - half, t = particle.Y - half, r = particle.X + half, b = particle.Y + half;
            if (!any)
            {
                left = l; top = t; right = r; bottom = b;
                any = true;
                continue;
            }
            left = Math.Min(left, l);
            top = Math.Min(top, t);
            right = Math.Max(right, r);
            bottom = Math.Max(bottom, b);
        }
        return any ? new RectangleF(left, top, right - left, bottom - top) : RectangleF.Empty;
    }

    /// <summary>The area the dots cover: one disc per particle that is drawn (size above 0, alpha above 0), whatever its softness.</summary>
    /// <param name="tolerance">Not used (the discs are filled).</param>
    /// <returns>One geometry.</returns>
    public override IReadOnlyList<PathGeometry> GetCoverageAreas(float tolerance)
    {
        var builder = new PathGeometryBuilder();
        foreach (DrawingParticle particle in _particles)
        {
            if (!(particle.Size > 0f)) { continue; }
            float opacity = particle.Opacity > 0f ? Math.Min(particle.Opacity, 1f) : 0f;
            if (DrawingRenderer.ScaleAlpha(GraphicsInterop.ToGraphics(particle.Color).Alpha, opacity) == 0) { continue; }
            builder.AddCircle(new PointF(particle.X, particle.Y), particle.Size / 2f);
        }
        return new[] { builder.Build() };
    }

    /// <inheritdoc />
    public override void Draw(SKCanvas canvas, SKColor color)
    {
        if (EdgeMode == ParticleEdgeMode.Falloff)
        {
            DrawFalloff(canvas);
            return;
        }
        foreach (DrawingParticle particle in _particles)
        {
            if (!(particle.Size > 0f)) { continue; }
            float opacity = particle.Opacity > 0f ? Math.Min(particle.Opacity, 1f) : 0f;
            SKColor core = GraphicsInterop.ToGraphics(particle.Color);
            byte alpha = DrawingRenderer.ScaleAlpha(core.Alpha, opacity);
            if (alpha == 0) { continue; }
            core = core.WithAlpha(alpha);
            float radius = particle.Size / 2f;

            if (Softness <= 0f)
            {
                using SKPaint solid = CreateFillPaint(core);
                canvas.DrawCircle(particle.X, particle.Y, radius, solid);
                continue;
            }

            //A radial gradient from the dot's colour to the same colour at alpha 0 (so the
            //  fade never darkens); the paint itself is opaque because its alpha would
            //  otherwise scale the shader's output a second time
            SKColor edge = core.WithAlpha(0);
            SKColor[] colors = Softness >= 1f ? new[] { core, edge } : new[] { core, core, edge };
            float[] positions = Softness >= 1f ? new[] { 0f, 1f } : new[] { 0f, 1f - Softness, 1f };
            SKShader shader = SKShader.CreateRadialGradient(new SKPoint(particle.X, particle.Y), radius,
                colors, positions, SKShaderTileMode.Clamp);
            using (SKPaint soft = CreateFillPaint(SKColors.Black))
            {
                soft.Shader = shader;
                canvas.DrawCircle(particle.X, particle.Y, radius, soft);
                soft.Shader = null;
            }
            (shader as IDisposable)?.Dispose();
        }
    }

    //The reference renderer's dots, computed per output pixel and composited in order
    private void DrawFalloff(SKCanvas canvas)
    {
        RectangleF? bounds = GetBounds();
        if (!bounds.HasValue || !(bounds.Value.Width > 0f) || !(bounds.Value.Height > 0f)) { return; }
        Matrix3x2 total = EffectProcessor.GetTotalMatrix(canvas);
        float det = MathF.Abs((total.M11 * total.M22) - (total.M12 * total.M21));
        if (!(det > 0f)) { return; }
        //The anti-aliased rim reaches half an output pixel past the radius
        float margin = 1.5f / MathF.Sqrt(det);
        RectangleF b = bounds.Value;
        var grown = new RectangleF(b.X - margin, b.Y - margin, b.Width + (2f * margin), b.Height + (2f * margin));
        DrawingParticle[] particles = _particles;
        float softness = Softness;
        WorkingColorSpace space = WorkingColorSpaces.Default;
        DeviceRaster.Draw(canvas, grown, (left, top, width, height, toLocal, premultiplied) =>
            FillFalloff(particles, softness, total, left, top, width, height, premultiplied, space), null, space);
    }

    //The dots' pixels: each dot's alpha profile times its anti-aliased rim, composited source-over
    //  in drawing order (premultiplied, working colour space)
    internal static void FillFalloff(IReadOnlyList<DrawingParticle> particles, float softness, Matrix3x2 total,
        int left, int top, int width, int height, float[] premultiplied, WorkingColorSpace space)
    {
        float hold = 1f - softness;
        foreach (DrawingParticle particle in particles)
        {
            if (!(particle.Size > 0f)) { continue; }
            float opacity = particle.Opacity > 0f ? Math.Min(particle.Opacity, 1f) : 0f;
            SKColor core = GraphicsInterop.ToGraphics(particle.Color);
            byte alpha = DrawingRenderer.ScaleAlpha(core.Alpha, opacity);
            if (alpha == 0) { continue; }
            float ca = alpha / 255f;
            float cr = WorkingColorSpaces.ToWorking(core.Red / 255f, space) * ca;
            float cg = WorkingColorSpaces.ToWorking(core.Green / 255f, space) * ca;
            float cb = WorkingColorSpaces.ToWorking(core.Blue / 255f, space) * ca;
            float r = particle.Size / 2f;
            Vector2 c = Vector2.Transform(new Vector2(particle.X, particle.Y), total);
            float axx = total.M11 * r, axy = total.M12 * r, ayx = total.M21 * r, ayy = total.M22 * r;
            float det = (axx * ayy) - (axy * ayx);
            if (!(MathF.Abs(det) > 1e-12f)) { continue; }
            float ex = ((MathF.Abs(axx) + MathF.Abs(ayx)) * 1.08f) + 1f;
            float ey = ((MathF.Abs(axy) + MathF.Abs(ayy)) * 1.08f) + 1f;
            int x0 = Math.Max(left, (int)MathF.Floor(c.X - ex)), x1 = Math.Min(left + width, (int)MathF.Ceiling(c.X + ex));
            int y0 = Math.Max(top, (int)MathF.Floor(c.Y - ey)), y1 = Math.Min(top + height, (int)MathF.Ceiling(c.Y + ey));
            //d(u, v)/d(x, y): the inverse of the disc's axes
            float dux = ayy / det, duy = -ayx / det, dvx = -axy / det, dvy = axx / det;
            for (int y = y0; y < y1; y++)
            {
                float py = y + 0.5f - c.Y;
                for (int x = x0; x < x1; x++)
                {
                    float px = x + 0.5f - c.X;
                    float u = (px * dux) + (py * duy);
                    float v = (px * dvx) + (py * dvy);
                    float d = MathF.Sqrt((u * u) + (v * v));
                    float w = 1e-4f;
                    if (d > 0f)
                    {
                        float ddx = ((u * dux) + (v * dvx)) / d, ddy = ((u * duy) + (v * dvy)) / d;
                        w = MathF.Max(MathF.Abs(ddx) + MathF.Abs(ddy), 1e-4f);
                    }
                    float a = 1f;
                    if (softness > 0f) { a = PlaneKernels.Clamp01(1f - ((d - hold) / MathF.Max(softness, 1e-4f))); }
                    a *= PlaneKernels.Clamp01(((1f - d) / w) + 0.5f);
                    if (!(a > 0f)) { continue; }
                    int o = (((y - top) * width) + (x - left)) * 4;
                    float keep = 1f - (ca * a);
                    premultiplied[o] = (cr * a) + (premultiplied[o] * keep);
                    premultiplied[o + 1] = (cg * a) + (premultiplied[o + 1] * keep);
                    premultiplied[o + 2] = (cb * a) + (premultiplied[o + 2] * keep);
                    premultiplied[o + 3] = (ca * a) + (premultiplied[o + 3] * keep);
                }
            }
        }
    }
}
