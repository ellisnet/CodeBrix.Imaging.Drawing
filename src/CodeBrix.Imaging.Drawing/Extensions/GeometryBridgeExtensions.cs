#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
#elif GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif

namespace CodeBrix.Imaging.Drawing.Extensions;

#if NOSKIA
/// <summary>
/// Extension methods that convert between the CodeBrix.Imaging geometry value types
/// (<see cref="Size"/>, <see cref="SizeF"/>, <see cref="Point"/>, <see cref="PointF"/>,
/// <see cref="RectangleF"/>) and the equivalent types used by this package's managed
/// rendering backend, so applications can work entirely with CodeBrix.Imaging types while
/// this library renders and calibrates through the backend. These are the companions of
/// the color conversions in <see cref="ColorBridgeExtensions"/>.
/// </summary>
public static class GeometryBridgeExtensions
{
    /// <summary>Converts a CodeBrix.Imaging integer size to a <see cref="DrawingSizeI"/>.</summary>
    /// <param name="size">The CodeBrix.Imaging size to convert.</param>
    /// <returns>The equivalent backend size.</returns>
    public static DrawingSizeI ToDrawingSizeI(this Size size) => GraphicsInterop.ToGraphics(size);

    /// <summary>Converts a <see cref="DrawingSizeI"/> to a CodeBrix.Imaging <see cref="Size"/>.</summary>
    /// <param name="size">The backend size to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging size.</returns>
    public static Size ToImagingSize(this DrawingSizeI size) => GraphicsInterop.ToImaging(size);

    /// <summary>Converts a CodeBrix.Imaging floating-point size to a <see cref="DrawingSize"/>.</summary>
    /// <param name="size">The CodeBrix.Imaging size to convert.</param>
    /// <returns>The equivalent backend size.</returns>
    public static DrawingSize ToDrawingSize(this SizeF size) => GraphicsInterop.ToGraphics(size);

    /// <summary>Converts a <see cref="DrawingSize"/> to a CodeBrix.Imaging <see cref="SizeF"/>.</summary>
    /// <param name="size">The backend size to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging size.</returns>
    public static SizeF ToImagingSizeF(this DrawingSize size) => GraphicsInterop.ToImaging(size);

    /// <summary>Converts a CodeBrix.Imaging integer point to a <see cref="DrawingPointI"/>.</summary>
    /// <param name="point">The CodeBrix.Imaging point to convert.</param>
    /// <returns>The equivalent backend point.</returns>
    public static DrawingPointI ToDrawingPointI(this Point point) => GraphicsInterop.ToGraphics(point);

    /// <summary>Converts a <see cref="DrawingPointI"/> to a CodeBrix.Imaging <see cref="Point"/>.</summary>
    /// <param name="point">The backend point to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging point.</returns>
    public static Point ToImagingPoint(this DrawingPointI point) => GraphicsInterop.ToImaging(point);

    /// <summary>Converts a CodeBrix.Imaging floating-point point to a <see cref="DrawingPoint"/>.</summary>
    /// <param name="point">The CodeBrix.Imaging point to convert.</param>
    /// <returns>The equivalent backend point.</returns>
    public static DrawingPoint ToDrawingPoint(this PointF point) => GraphicsInterop.ToGraphics(point);

    /// <summary>Converts a <see cref="DrawingPoint"/> to a CodeBrix.Imaging <see cref="PointF"/>.</summary>
    /// <param name="point">The backend point to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging point.</returns>
    public static PointF ToImagingPointF(this DrawingPoint point) => GraphicsInterop.ToImaging(point);

    /// <summary>
    /// Converts a CodeBrix.Imaging <see cref="RectangleF"/> (X/Y/Width/Height) to a
    /// <see cref="DrawingRect"/> (Left/Top/Right/Bottom).
    /// </summary>
    /// <param name="rect">The CodeBrix.Imaging rectangle to convert.</param>
    /// <returns>The equivalent backend rectangle.</returns>
    public static DrawingRect ToDrawingRect(this RectangleF rect) => GraphicsInterop.ToGraphics(rect);

    /// <summary>
    /// Converts a <see cref="DrawingRect"/> (Left/Top/Right/Bottom) to a CodeBrix.Imaging
    /// <see cref="RectangleF"/> (X/Y/Width/Height).
    /// </summary>
    /// <param name="rect">The backend rectangle to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging rectangle.</returns>
    public static RectangleF ToImagingRectangleF(this DrawingRect rect) => GraphicsInterop.ToImaging(rect);
}
#elif GRAPHICSCORE
/// <summary>
/// Extension methods that convert between the CodeBrix.Imaging geometry value types
/// (<see cref="Size"/>, <see cref="SizeF"/>, <see cref="Point"/>, <see cref="PointF"/>,
/// <see cref="RectangleF"/>) and the equivalent CodeBrix.GraphicsCore types, so applications can work
/// entirely with CodeBrix.Imaging types while this library renders and calibrates through
/// CodeBrix.GraphicsCore. These are the companions of the color conversions in
/// <see cref="ColorBridgeExtensions"/>.
/// </summary>
public static class GeometryBridgeExtensions
{
    /// <summary>Converts a CodeBrix.Imaging integer size to a CodeBrix.GraphicsCore <see cref="GfxSizeI"/>.</summary>
    /// <param name="size">The CodeBrix.Imaging size to convert.</param>
    /// <returns>The equivalent CodeBrix.GraphicsCore size.</returns>
    public static GfxSizeI ToGfxSizeI(this Size size) => GraphicsInterop.ToGraphics(size);

    //The Skia flavour's name for it, which the linked sources use
    internal static SKSizeI ToSKSizeI(this Size size) => ToGfxSizeI(size);

    /// <summary>Converts a CodeBrix.GraphicsCore <see cref="GfxSizeI"/> to a CodeBrix.Imaging <see cref="Size"/>.</summary>
    /// <param name="size">The CodeBrix.GraphicsCore size to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging size.</returns>
    public static Size ToImagingSize(this GfxSizeI size) => GraphicsInterop.ToImaging(size);

    /// <summary>Converts a CodeBrix.Imaging floating-point size to a CodeBrix.GraphicsCore <see cref="GfxSize"/>.</summary>
    /// <param name="size">The CodeBrix.Imaging size to convert.</param>
    /// <returns>The equivalent CodeBrix.GraphicsCore size.</returns>
    public static GfxSize ToGfxSize(this SizeF size) => GraphicsInterop.ToGraphics(size);

    //The Skia flavour's name for it, which the linked sources use
    internal static SKSize ToSKSize(this SizeF size) => ToGfxSize(size);

    /// <summary>Converts a CodeBrix.GraphicsCore <see cref="GfxSize"/> to a CodeBrix.Imaging <see cref="SizeF"/>.</summary>
    /// <param name="size">The CodeBrix.GraphicsCore size to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging size.</returns>
    public static SizeF ToImagingSizeF(this GfxSize size) => GraphicsInterop.ToImaging(size);

    /// <summary>Converts a CodeBrix.Imaging integer point to a CodeBrix.GraphicsCore <see cref="GfxPointI"/>.</summary>
    /// <param name="point">The CodeBrix.Imaging point to convert.</param>
    /// <returns>The equivalent CodeBrix.GraphicsCore point.</returns>
    public static GfxPointI ToGfxPointI(this Point point) => GraphicsInterop.ToGraphics(point);

    //The Skia flavour's name for it, which the linked sources use
    internal static SKPointI ToSKPointI(this Point point) => ToGfxPointI(point);

    /// <summary>Converts a CodeBrix.GraphicsCore <see cref="GfxPointI"/> to a CodeBrix.Imaging <see cref="Point"/>.</summary>
    /// <param name="point">The CodeBrix.GraphicsCore point to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging point.</returns>
    public static Point ToImagingPoint(this GfxPointI point) => GraphicsInterop.ToImaging(point);

    /// <summary>Converts a CodeBrix.Imaging floating-point point to a CodeBrix.GraphicsCore <see cref="GfxPoint"/>.</summary>
    /// <param name="point">The CodeBrix.Imaging point to convert.</param>
    /// <returns>The equivalent CodeBrix.GraphicsCore point.</returns>
    public static GfxPoint ToGfxPoint(this PointF point) => GraphicsInterop.ToGraphics(point);

    //The Skia flavour's name for it, which the linked sources use
    internal static SKPoint ToSKPoint(this PointF point) => ToGfxPoint(point);

    /// <summary>Converts a CodeBrix.GraphicsCore <see cref="GfxPoint"/> to a CodeBrix.Imaging <see cref="PointF"/>.</summary>
    /// <param name="point">The CodeBrix.GraphicsCore point to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging point.</returns>
    public static PointF ToImagingPointF(this GfxPoint point) => GraphicsInterop.ToImaging(point);

    /// <summary>
    /// Converts a CodeBrix.Imaging <see cref="RectangleF"/> (X/Y/Width/Height) to a CodeBrix.GraphicsCore
    /// <see cref="GfxRect"/> (Left/Top/Right/Bottom).
    /// </summary>
    /// <param name="rect">The CodeBrix.Imaging rectangle to convert.</param>
    /// <returns>The equivalent CodeBrix.GraphicsCore rectangle.</returns>
    public static GfxRect ToGfxRect(this RectangleF rect) => GraphicsInterop.ToGraphics(rect);

    //The Skia flavour's name for it, which the linked sources use
    internal static SKRect ToSKRect(this RectangleF rect) => ToGfxRect(rect);

    /// <summary>
    /// Converts a CodeBrix.GraphicsCore <see cref="GfxRect"/> (Left/Top/Right/Bottom) to a CodeBrix.Imaging
    /// <see cref="RectangleF"/> (X/Y/Width/Height).
    /// </summary>
    /// <param name="rect">The CodeBrix.GraphicsCore rectangle to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging rectangle.</returns>
    public static RectangleF ToImagingRectangleF(this GfxRect rect) => GraphicsInterop.ToImaging(rect);
}
#else
/// <summary>
/// Extension methods that convert between the CodeBrix.Imaging geometry value types
/// (<see cref="Size"/>, <see cref="SizeF"/>, <see cref="Point"/>, <see cref="PointF"/>,
/// <see cref="RectangleF"/>) and the equivalent SkiaSharp types, so applications can work
/// entirely with CodeBrix.Imaging types while this library renders and calibrates through
/// SkiaSharp. These are the companions of the color conversions in
/// <see cref="ColorBridgeExtensions"/>.
/// </summary>
public static class GeometryBridgeExtensions
{
    /// <summary>Converts a CodeBrix.Imaging integer size to a SkiaSharp <see cref="SKSizeI"/>.</summary>
    /// <param name="size">The CodeBrix.Imaging size to convert.</param>
    /// <returns>The equivalent SkiaSharp size.</returns>
    public static SKSizeI ToSKSizeI(this Size size) => GraphicsInterop.ToGraphics(size);

    /// <summary>Converts a SkiaSharp <see cref="SKSizeI"/> to a CodeBrix.Imaging <see cref="Size"/>.</summary>
    /// <param name="size">The SkiaSharp size to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging size.</returns>
    public static Size ToImagingSize(this SKSizeI size) => GraphicsInterop.ToImaging(size);

    /// <summary>Converts a CodeBrix.Imaging floating-point size to a SkiaSharp <see cref="SKSize"/>.</summary>
    /// <param name="size">The CodeBrix.Imaging size to convert.</param>
    /// <returns>The equivalent SkiaSharp size.</returns>
    public static SKSize ToSKSize(this SizeF size) => GraphicsInterop.ToGraphics(size);

    /// <summary>Converts a SkiaSharp <see cref="SKSize"/> to a CodeBrix.Imaging <see cref="SizeF"/>.</summary>
    /// <param name="size">The SkiaSharp size to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging size.</returns>
    public static SizeF ToImagingSizeF(this SKSize size) => GraphicsInterop.ToImaging(size);

    /// <summary>Converts a CodeBrix.Imaging integer point to a SkiaSharp <see cref="SKPointI"/>.</summary>
    /// <param name="point">The CodeBrix.Imaging point to convert.</param>
    /// <returns>The equivalent SkiaSharp point.</returns>
    public static SKPointI ToSKPointI(this Point point) => GraphicsInterop.ToGraphics(point);

    /// <summary>Converts a SkiaSharp <see cref="SKPointI"/> to a CodeBrix.Imaging <see cref="Point"/>.</summary>
    /// <param name="point">The SkiaSharp point to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging point.</returns>
    public static Point ToImagingPoint(this SKPointI point) => GraphicsInterop.ToImaging(point);

    /// <summary>Converts a CodeBrix.Imaging floating-point point to a SkiaSharp <see cref="SKPoint"/>.</summary>
    /// <param name="point">The CodeBrix.Imaging point to convert.</param>
    /// <returns>The equivalent SkiaSharp point.</returns>
    public static SKPoint ToSKPoint(this PointF point) => GraphicsInterop.ToGraphics(point);

    /// <summary>Converts a SkiaSharp <see cref="SKPoint"/> to a CodeBrix.Imaging <see cref="PointF"/>.</summary>
    /// <param name="point">The SkiaSharp point to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging point.</returns>
    public static PointF ToImagingPointF(this SKPoint point) => GraphicsInterop.ToImaging(point);

    /// <summary>
    /// Converts a CodeBrix.Imaging <see cref="RectangleF"/> (X/Y/Width/Height) to a SkiaSharp
    /// <see cref="SKRect"/> (Left/Top/Right/Bottom).
    /// </summary>
    /// <param name="rect">The CodeBrix.Imaging rectangle to convert.</param>
    /// <returns>The equivalent SkiaSharp rectangle.</returns>
    public static SKRect ToSKRect(this RectangleF rect) => GraphicsInterop.ToGraphics(rect);

    /// <summary>
    /// Converts a SkiaSharp <see cref="SKRect"/> (Left/Top/Right/Bottom) to a CodeBrix.Imaging
    /// <see cref="RectangleF"/> (X/Y/Width/Height).
    /// </summary>
    /// <param name="rect">The SkiaSharp rectangle to convert.</param>
    /// <returns>The equivalent CodeBrix.Imaging rectangle.</returns>
    public static RectangleF ToImagingRectangleF(this SKRect rect) => GraphicsInterop.ToImaging(rect);
}
#endif
