//The names the Skia backend (DrawingSvg.Backend.cs, Rendering/SkiaSvgModel.cs and
//Rendering/SkiaManagedFilterLayer.cs) uses for the real Skia types, as global using aliases - the same
//deliberate exception to the "no global usings" convention as SvgTypeAliases.cs. Those files also use
//the vendored compiler's display-list types, which are named SKPicture, SKPaint, ... themselves, so the
//real types need a name of their own: SkiaPicture, SkiaPaint, ... The GraphicsCore flavour's SVG
//assembly links this file with GRAPHICSCORE defined, and the same names map onto
//CodeBrix.GraphicsCore.Skia's types there. Keep the two lists equal, and to the names those files use.

#if GRAPHICSCORE
global using SkiaAlphaType = CodeBrix.GraphicsCore.Skia.GfxAlphaType;
global using SkiaBitmap = CodeBrix.GraphicsCore.Skia.GfxBitmap;
global using SkiaBlendMode = CodeBrix.GraphicsCore.Skia.GfxBlendMode;
global using SkiaCanvas = CodeBrix.GraphicsCore.Skia.GfxCanvas;
global using SkiaClipOperation = CodeBrix.GraphicsCore.Skia.GfxClipOperation;
global using SkiaColor = CodeBrix.GraphicsCore.Skia.GfxColor;
global using SkiaColorFilter = CodeBrix.GraphicsCore.Skia.GfxColorFilter;
global using SkiaColorType = CodeBrix.GraphicsCore.Skia.GfxColorType;
global using SkiaColors = CodeBrix.GraphicsCore.Skia.GfxColors;
global using SkiaCubicResampler = CodeBrix.GraphicsCore.Skia.GfxCubicResampler;
global using SkiaDrawable = CodeBrix.GraphicsCore.Skia.GfxDrawable;
global using SkiaFilterMode = CodeBrix.GraphicsCore.Skia.GfxFilterMode;
global using SkiaImage = CodeBrix.GraphicsCore.Skia.GfxImage;
global using SkiaImageFilter = CodeBrix.GraphicsCore.Skia.GfxImageFilter;
global using SkiaImageInfo = CodeBrix.GraphicsCore.Skia.GfxImageInfo;
global using SkiaMatrix = CodeBrix.GraphicsCore.Skia.GfxMatrix;
global using SkiaMipmapMode = CodeBrix.GraphicsCore.Skia.GfxMipmapMode;
global using SkiaPaint = CodeBrix.GraphicsCore.Skia.GfxPaint;
global using SkiaPaintStyle = CodeBrix.GraphicsCore.Skia.GfxPaintStyle;
global using SkiaPath = CodeBrix.GraphicsCore.Skia.GfxPath;
global using SkiaPathEffect = CodeBrix.GraphicsCore.Skia.GfxPathEffect;
global using SkiaPicture = CodeBrix.GraphicsCore.Skia.GfxPicture;
global using SkiaPictureRecorder = CodeBrix.GraphicsCore.Skia.GfxPictureRecorder;
global using SkiaPoint = CodeBrix.GraphicsCore.Skia.GfxPoint;
global using SkiaRect = CodeBrix.GraphicsCore.Skia.GfxRect;
global using SkiaRectI = CodeBrix.GraphicsCore.Skia.GfxRectI;
global using SkiaSamplingOptions = CodeBrix.GraphicsCore.Skia.GfxSamplingOptions;
global using SkiaShader = CodeBrix.GraphicsCore.Skia.GfxShader;
global using SkiaShaderTileMode = CodeBrix.GraphicsCore.Skia.GfxShaderTileMode;
global using SkiaStrokeCap = CodeBrix.GraphicsCore.Skia.GfxStrokeCap;
global using SkiaStrokeJoin = CodeBrix.GraphicsCore.Skia.GfxStrokeJoin;
global using SkiaSurface = CodeBrix.GraphicsCore.Skia.GfxSurface;
#else
global using SkiaAlphaType = SkiaSharp.SKAlphaType;
global using SkiaBitmap = SkiaSharp.SKBitmap;
global using SkiaBlendMode = SkiaSharp.SKBlendMode;
global using SkiaCanvas = SkiaSharp.SKCanvas;
global using SkiaClipOperation = SkiaSharp.SKClipOperation;
global using SkiaColor = SkiaSharp.SKColor;
global using SkiaColorFilter = SkiaSharp.SKColorFilter;
global using SkiaColorType = SkiaSharp.SKColorType;
global using SkiaColors = SkiaSharp.SKColors;
global using SkiaCubicResampler = SkiaSharp.SKCubicResampler;
global using SkiaDrawable = SkiaSharp.SKDrawable;
global using SkiaFilterMode = SkiaSharp.SKFilterMode;
global using SkiaImage = SkiaSharp.SKImage;
global using SkiaImageFilter = SkiaSharp.SKImageFilter;
global using SkiaImageInfo = SkiaSharp.SKImageInfo;
global using SkiaMatrix = SkiaSharp.SKMatrix;
global using SkiaMipmapMode = SkiaSharp.SKMipmapMode;
global using SkiaPaint = SkiaSharp.SKPaint;
global using SkiaPaintStyle = SkiaSharp.SKPaintStyle;
global using SkiaPath = SkiaSharp.SKPath;
global using SkiaPathEffect = SkiaSharp.SKPathEffect;
global using SkiaPicture = SkiaSharp.SKPicture;
global using SkiaPictureRecorder = SkiaSharp.SKPictureRecorder;
global using SkiaPoint = SkiaSharp.SKPoint;
global using SkiaRect = SkiaSharp.SKRect;
global using SkiaRectI = SkiaSharp.SKRectI;
global using SkiaSamplingOptions = SkiaSharp.SKSamplingOptions;
global using SkiaShader = SkiaSharp.SKShader;
global using SkiaShaderTileMode = SkiaSharp.SKShaderTileMode;
global using SkiaStrokeCap = SkiaSharp.SKStrokeCap;
global using SkiaStrokeJoin = SkiaSharp.SKStrokeJoin;
global using SkiaSurface = SkiaSharp.SKSurface;
#endif
