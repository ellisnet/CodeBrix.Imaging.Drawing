//The SVG tests this suite links from the NoSkia suite (see the project file) spell the managed
//engine's names - DrawingBitmap, DrawingCanvas, DrawingRect, ... - whose types mirror SkiaSharp's.
//In this suite those names are global aliases of the SkiaSharp types, the same correspondence as
//src/CodeBrix.Imaging.Drawing.Svg/SvgTypeAliases.cs; the NoSkia suite (which compiles this file
//too, with NOSKIA defined) has the real types, so there the file is empty. The GraphicsCore suite
//(GRAPHICSCORE defined) maps them onto CodeBrix.GraphicsCore.Skia's types; keep the two lists equal.
#if !NOSKIA
#if GRAPHICSCORE
global using DrawingAlphaType = CodeBrix.GraphicsCore.Skia.SKAlphaType;
global using DrawingBitmap = CodeBrix.GraphicsCore.Skia.SKBitmap;
global using DrawingCanvas = CodeBrix.GraphicsCore.Skia.SKCanvas;
global using DrawingColor = CodeBrix.GraphicsCore.Skia.SKColor;
global using DrawingColors = CodeBrix.GraphicsCore.Skia.SKColors;
global using DrawingColorType = CodeBrix.GraphicsCore.Skia.SKColorType;
global using DrawingImageInfo = CodeBrix.GraphicsCore.Skia.SKImageInfo;
global using DrawingPicture = CodeBrix.GraphicsCore.Skia.SKPicture;
global using DrawingPoint = CodeBrix.GraphicsCore.Skia.SKPoint;
global using DrawingRect = CodeBrix.GraphicsCore.Skia.SKRect;
#else
global using DrawingAlphaType = SkiaSharp.SKAlphaType;
global using DrawingBitmap = SkiaSharp.SKBitmap;
global using DrawingCanvas = SkiaSharp.SKCanvas;
global using DrawingColor = SkiaSharp.SKColor;
global using DrawingColors = SkiaSharp.SKColors;
global using DrawingColorType = SkiaSharp.SKColorType;
global using DrawingImageInfo = SkiaSharp.SKImageInfo;
global using DrawingPicture = SkiaSharp.SKPicture;
global using DrawingPoint = SkiaSharp.SKPoint;
global using DrawingRect = SkiaSharp.SKRect;
#endif
#endif
