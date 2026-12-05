using System;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// A solid colour, opaque: its opacity is the command's (<see cref="LottieFillCommand.Opacity"/>,
/// <see cref="LottieStroke.Opacity"/>).
/// </summary>
public sealed class LottieSolidPaint : LottiePaint, IEquatable<LottieSolidPaint>
{
    /// <summary>Creates a solid paint.</summary>
    /// <param name="color">The colour (its alpha is 255 in a draw list).</param>
    public LottieSolidPaint(Color color)
    {
        Color = color;
    }

    /// <inheritdoc />
    public override LottiePaintKind Kind => LottiePaintKind.Solid;

    /// <summary>The colour.</summary>
    public Color Color { get; }

    /// <summary>Whether another solid paint has the same colour.</summary>
    /// <param name="other">The other paint.</param>
    /// <returns><c>true</c> when equal.</returns>
    public bool Equals(LottieSolidPaint other) => other != null && Color.Equals(other.Color);

    /// <inheritdoc />
    public override bool Equals(object obj) => Equals(obj as LottieSolidPaint);

    /// <inheritdoc />
    public override int GetHashCode() => Color.GetHashCode();
}
