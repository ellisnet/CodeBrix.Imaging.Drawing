#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// The one place a <see cref="SessionBlendMode"/> becomes a canvas blend mode, and the paints
/// that composite a save-layer in a mode at an alpha.
/// </summary>
internal static class BlendModes
{
    //The canvas blend mode for a session blend mode (Normal is source-over)
    internal static SKBlendMode ToBackend(SessionBlendMode mode) => mode switch
    {
        SessionBlendMode.Multiply => SKBlendMode.Multiply,
        SessionBlendMode.Screen => SKBlendMode.Screen,
        SessionBlendMode.Overlay => SKBlendMode.Overlay,
        SessionBlendMode.Darken => SKBlendMode.Darken,
        SessionBlendMode.Lighten => SKBlendMode.Lighten,
        SessionBlendMode.Add => SKBlendMode.Plus,
        _ => SKBlendMode.SrcOver,
    };

    //A paint that composites a save-layer (or a bitmap) at an alpha in a mode
    internal static SKPaint CreateCompositePaint(byte alpha, SessionBlendMode mode) => new SKPaint
    {
        Color = SKColors.White.WithAlpha(alpha),
        BlendMode = ToBackend(mode),
    };
}
