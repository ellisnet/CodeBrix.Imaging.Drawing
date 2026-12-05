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
