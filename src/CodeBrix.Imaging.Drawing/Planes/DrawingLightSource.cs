using System;
using System.Numerics;

namespace CodeBrix.Imaging.Drawing.Planes;

/// <summary>
/// The light of <see cref="DrawingFilterPrimitives.DiffuseLighting"/> and
/// <see cref="DrawingFilterPrimitives.SpecularLighting"/> - the SVG <c>feDistantLight</c>,
/// <c>fePointLight</c> and <c>feSpotLight</c> elements. Positions are in the PIXELS of the image
/// being lit (x right, y down), with z the height above the image plane in pixels; the surface the
/// light falls on rises from that plane by <c>surfaceScale</c> times each pixel's alpha. Create one
/// with <see cref="Distant(float, float)"/>, <see cref="Point(Vector3)"/> or
/// <see cref="Spot(Vector3, Vector3, float, float?)"/>; an instance never changes.
/// </summary>
public sealed class DrawingLightSource
{
    private DrawingLightSource(DrawingLightSourceKind kind, Vector3 direction, Vector3 position, Vector3 pointsAt,
        float specularExponent, float? limitingConeAngle)
    {
        Kind = kind;
        Direction = direction;
        Position = position;
        PointsAt = pointsAt;
        SpecularExponent = specularExponent;
        LimitingConeAngle = limitingConeAngle;
    }

    /// <summary>Which of the three kinds of light this is.</summary>
    public DrawingLightSourceKind Kind { get; }

    /// <summary>
    /// For a distant light, the unit vector from the surface towards the light (the same at
    /// every pixel); <see cref="Vector3.Zero"/> for the other kinds.
    /// </summary>
    public Vector3 Direction { get; }

    /// <summary>For a point or spot light, where the light is (pixels; z above the image plane).</summary>
    public Vector3 Position { get; }

    /// <summary>For a spot light, the point it shines towards (pixels; z above the image plane).</summary>
    public Vector3 PointsAt { get; }

    /// <summary>
    /// For a spot light, how tightly its light gathers around the direction it points in: the
    /// light falls off as the cosine of the angle off that direction raised to this power.
    /// </summary>
    public float SpecularExponent { get; }

    /// <summary>
    /// For a spot light, the half-angle in degrees of the cone outside which it gives no light (its
    /// edge softened over a narrow band); <c>null</c> for no cone.
    /// </summary>
    public float? LimitingConeAngle { get; }

    /// <summary>
    /// Creates a distant light from the SVG <c>azimuth</c> and <c>elevation</c> angles, in degrees:
    /// the direction is (cos azimuth * cos elevation, sin azimuth * cos elevation, sin elevation),
    /// computed in double precision and rounded to float once per component.
    /// </summary>
    /// <param name="azimuth">The angle in the image plane, clockwise from +x (y down), in degrees.</param>
    /// <param name="elevation">The angle above the image plane, in degrees.</param>
    /// <returns>The light.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when an angle is NaN or infinite.</exception>
    public static DrawingLightSource Distant(float azimuth, float elevation)
    {
        if (!Single.IsFinite(azimuth)) { throw new ArgumentOutOfRangeException(nameof(azimuth)); }
        if (!Single.IsFinite(elevation)) { throw new ArgumentOutOfRangeException(nameof(elevation)); }
        double a = azimuth * Math.PI / 180.0;
        double e = elevation * Math.PI / 180.0;
        var direction = new Vector3(
            (float)(Math.Cos(a) * Math.Cos(e)),
            (float)(Math.Sin(a) * Math.Cos(e)),
            (float)Math.Sin(e));
        return Distant(direction);
    }

    /// <summary>
    /// Creates a distant light from its direction - the vector from the surface towards the light,
    /// used exactly as given (pass a unit vector).
    /// </summary>
    /// <param name="direction">The direction towards the light.</param>
    /// <returns>The light.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a component is NaN or infinite.</exception>
    public static DrawingLightSource Distant(Vector3 direction)
    {
        Validate(direction, nameof(direction));
        return new DrawingLightSource(DrawingLightSourceKind.Distant, direction, Vector3.Zero, Vector3.Zero, 1f, null);
    }

    /// <summary>Creates a point light at a position.</summary>
    /// <param name="position">Where the light is, in pixels (z above the image plane).</param>
    /// <returns>The light.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a component is NaN or infinite.</exception>
    public static DrawingLightSource Point(Vector3 position)
    {
        Validate(position, nameof(position));
        return new DrawingLightSource(DrawingLightSourceKind.Point, Vector3.Zero, position, Vector3.Zero, 1f, null);
    }

    /// <summary>Creates a spot light.</summary>
    /// <param name="position">Where the light is, in pixels (z above the image plane).</param>
    /// <param name="pointsAt">The point it shines towards, in pixels.</param>
    /// <param name="specularExponent">The focus: the falloff power around the pointing direction (SVG default 1).</param>
    /// <param name="limitingConeAngle">The cone's half-angle in degrees, or <c>null</c> for no cone.</param>
    /// <returns>The light.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when a value is NaN or infinite.</exception>
    public static DrawingLightSource Spot(Vector3 position, Vector3 pointsAt, float specularExponent = 1f, float? limitingConeAngle = null)
    {
        Validate(position, nameof(position));
        Validate(pointsAt, nameof(pointsAt));
        if (!Single.IsFinite(specularExponent)) { throw new ArgumentOutOfRangeException(nameof(specularExponent)); }
        if (limitingConeAngle.HasValue && !Single.IsFinite(limitingConeAngle.Value)) { throw new ArgumentOutOfRangeException(nameof(limitingConeAngle)); }
        return new DrawingLightSource(DrawingLightSourceKind.Spot, Vector3.Zero, position, pointsAt, specularExponent, limitingConeAngle);
    }

    private static void Validate(Vector3 value, string name)
    {
        if (!Single.IsFinite(value.X) || !Single.IsFinite(value.Y) || !Single.IsFinite(value.Z))
        {
            throw new ArgumentOutOfRangeException(name);
        }
    }
}
