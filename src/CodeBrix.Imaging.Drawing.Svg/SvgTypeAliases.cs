//This file is the Skia flavour's counterpart of src/CodeBrix.Imaging.Drawing.NoSkia/NoSkiaTypeAliases.cs,
//and the same deliberate exception to the "no global usings" convention, pointing the other way.
//
//This assembly compiles the SVG facade (DrawingSvg and its companion types) and the
//backend-neutral parts of Rendering/ from the SAME source files as
//CodeBrix.Imaging.Drawing.NoSkia.Svg (linked, see the project file). Those files spell the
//managed engine's names (DrawingCanvas, DrawingPicture, DrawingRect, ...), whose types mirror the
//shape of SkiaSharp's. In this assembly there is no managed engine: the global using aliases below
//map every Drawing* name those files use onto the SkiaSharp type of the same shape, which is what
//keeps the shared files identical between the two packages. Keep this list to the names the linked
//files actually use; the vendored compiler names none of them.
//
//The GraphicsCore flavour's SVG assembly (src/CodeBrix.Imaging.Drawing.GraphicsCore.Svg) links this
//file with GRAPHICSCORE defined: there the same names map onto CodeBrix.GraphicsCore.Skia's types.
//Keep the two lists equal.

#if GRAPHICSCORE
global using DrawingAlphaType = CodeBrix.GraphicsCore.Skia.GfxAlphaType;
global using DrawingBitmap = CodeBrix.GraphicsCore.Skia.GfxBitmap;
global using DrawingCanvas = CodeBrix.GraphicsCore.Skia.GfxCanvas;
global using DrawingClipOperation = CodeBrix.GraphicsCore.Skia.GfxClipOperation;
global using DrawingColor = CodeBrix.GraphicsCore.Skia.GfxColor;
global using DrawingColorType = CodeBrix.GraphicsCore.Skia.GfxColorType;
global using DrawingData = CodeBrix.GraphicsCore.Skia.GfxData;
global using DrawingEncodedImageFormat = CodeBrix.GraphicsCore.Skia.GfxEncodedImageFormat;
global using DrawingImage = CodeBrix.GraphicsCore.Skia.GfxImage;
global using DrawingImageInfo = CodeBrix.GraphicsCore.Skia.GfxImageInfo;
global using DrawingPath = CodeBrix.GraphicsCore.Skia.GfxPath;
global using DrawingPathBuilder = CodeBrix.GraphicsCore.Skia.GfxPathBuilder;
global using DrawingPathFillType = CodeBrix.GraphicsCore.Skia.GfxPathFillType;
global using DrawingPicture = CodeBrix.GraphicsCore.Skia.GfxPicture;
global using DrawingPoint = CodeBrix.GraphicsCore.Skia.GfxPoint;
global using DrawingRect = CodeBrix.GraphicsCore.Skia.GfxRect;
#else
global using DrawingAlphaType = SkiaSharp.SKAlphaType;
global using DrawingBitmap = SkiaSharp.SKBitmap;
global using DrawingCanvas = SkiaSharp.SKCanvas;
global using DrawingClipOperation = SkiaSharp.SKClipOperation;
global using DrawingColor = SkiaSharp.SKColor;
global using DrawingColorType = SkiaSharp.SKColorType;
global using DrawingData = SkiaSharp.SKData;
global using DrawingEncodedImageFormat = SkiaSharp.SKEncodedImageFormat;
global using DrawingImage = SkiaSharp.SKImage;
global using DrawingImageInfo = SkiaSharp.SKImageInfo;
global using DrawingPath = SkiaSharp.SKPath;
global using DrawingPathBuilder = SkiaSharp.SKPathBuilder;
global using DrawingPathFillType = SkiaSharp.SKPathFillType;
global using DrawingPicture = SkiaSharp.SKPicture;
global using DrawingPoint = SkiaSharp.SKPoint;
global using DrawingRect = SkiaSharp.SKRect;
#endif
