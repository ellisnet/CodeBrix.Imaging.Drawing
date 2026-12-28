//This project's counterpart of src/CodeBrix.Imaging.Drawing.NoSkia/NoSkiaTypeAliases.cs, and the same
//deliberate exception to the "no global usings" convention.
//
//This assembly compiles the SAME linked source files as CodeBrix.Imaging.Drawing. Those files spell the
//SkiaSharp type names (SKColor, SKCanvas, SKBitmap, ...); CodeBrix.GraphicsCore names the same types
//Gfx... (GfxColor, GfxCanvas, GfxBitmap, ...), so the aliases below map every name the linked files use.
//Keep the list to those names. Code compiled only for this flavour writes the Gfx names.

global using SKAlphaType = CodeBrix.GraphicsCore.Skia.GfxAlphaType;
global using SKBitmap = CodeBrix.GraphicsCore.Skia.GfxBitmap;
global using SKBlendMode = CodeBrix.GraphicsCore.Skia.GfxBlendMode;
global using SKCanvas = CodeBrix.GraphicsCore.Skia.GfxCanvas;
global using SKColor = CodeBrix.GraphicsCore.Skia.GfxColor;
global using SKColorFilter = CodeBrix.GraphicsCore.Skia.GfxColorFilter;
global using SKColorType = CodeBrix.GraphicsCore.Skia.GfxColorType;
global using SKColors = CodeBrix.GraphicsCore.Skia.GfxColors;
global using SKCubicResampler = CodeBrix.GraphicsCore.Skia.GfxCubicResampler;
global using SKData = CodeBrix.GraphicsCore.Skia.GfxData;
global using SKEncodedImageFormat = CodeBrix.GraphicsCore.Skia.GfxEncodedImageFormat;
global using SKFilterMode = CodeBrix.GraphicsCore.Skia.GfxFilterMode;
global using SKImage = CodeBrix.GraphicsCore.Skia.GfxImage;
global using SKImageInfo = CodeBrix.GraphicsCore.Skia.GfxImageInfo;
global using SKMatrix = CodeBrix.GraphicsCore.Skia.GfxMatrix;
global using SKMipmapMode = CodeBrix.GraphicsCore.Skia.GfxMipmapMode;
global using SKPaint = CodeBrix.GraphicsCore.Skia.GfxPaint;
global using SKPaintStyle = CodeBrix.GraphicsCore.Skia.GfxPaintStyle;
global using SKPath = CodeBrix.GraphicsCore.Skia.GfxPath;
global using SKPathBuilder = CodeBrix.GraphicsCore.Skia.GfxPathBuilder;
global using SKPathFillType = CodeBrix.GraphicsCore.Skia.GfxPathFillType;
global using SKPathVerb = CodeBrix.GraphicsCore.Skia.GfxPathVerb;
global using SKPoint = CodeBrix.GraphicsCore.Skia.GfxPoint;
global using SKPointI = CodeBrix.GraphicsCore.Skia.GfxPointI;
global using SKRect = CodeBrix.GraphicsCore.Skia.GfxRect;
global using SKSamplingOptions = CodeBrix.GraphicsCore.Skia.GfxSamplingOptions;
global using SKShader = CodeBrix.GraphicsCore.Skia.GfxShader;
global using SKShaderTileMode = CodeBrix.GraphicsCore.Skia.GfxShaderTileMode;
global using SKSize = CodeBrix.GraphicsCore.Skia.GfxSize;
global using SKSizeI = CodeBrix.GraphicsCore.Skia.GfxSizeI;
global using SKStrokeCap = CodeBrix.GraphicsCore.Skia.GfxStrokeCap;
global using SKStrokeJoin = CodeBrix.GraphicsCore.Skia.GfxStrokeJoin;
global using SKSurface = CodeBrix.GraphicsCore.Skia.GfxSurface;
