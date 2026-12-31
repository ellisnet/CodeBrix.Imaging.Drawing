using SilverAssertions;
using Xunit;
using Shim = CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
#if NOSKIA
using CodeBrix.Imaging.Drawing.NoSkia;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
using CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

namespace CodeBrix.Imaging.Drawing.Tests.Svg;

/// <summary>
/// Covers how the backend draws a pattern paint for which there is no tiling: it paints nothing. The compiled
/// picture is recorded by hand here, because no document is known whose pattern reaches the backend without a tile.
/// </summary>
public class SvgPatternPaintTests
{
    [Theory]
    [InlineData(true, 10f, 10f, true)]
    //no tile
    [InlineData(false, 10f, 10f, false)]
    //a tile without an area, and one without an end
    [InlineData(true, 0f, 10f, false)]
    [InlineData(true, float.PositiveInfinity, 10f, false)]
    [InlineData(true, 10f, float.PositiveInfinity, false)]
    [InlineData(true, float.PositiveInfinity, float.PositiveInfinity, false)]
    public void A_pattern_paints_only_with_a_tile_of_finite_size(bool hasTile, float width, float height, bool paints)
    {
        //Arrange
        Shim.SKPicture tile = Record(Shim.SKRect.Create(0, 0, 5, 5), new Shim.SKPaint { Color = new Shim.SKColor(0, 0, 0, 255) });
        var paint = new Shim.SKPaint
        {
            Color = new Shim.SKColor(0, 0, 0, 255),
            Shader = Shim.SKShader.CreatePicture(hasTile ? tile : null, Shim.SKShaderTileMode.Repeat, Shim.SKShaderTileMode.Repeat,
                Shim.SKMatrix.Identity, Shim.SKRect.Create(0, 0, width, height)),
        };
        Shim.SKPicture picture = Record(Shim.SKRect.Create(0, 0, 100, 100), paint);

        //Act
        using var bitmap = new DrawingBitmap(new DrawingImageInfo(100, 100, DrawingColorType.Rgba8888, DrawingAlphaType.Premul));
        using (var canvas = new DrawingCanvas(bitmap)) { canvas.DrawPicture(Convert(picture)); }

        //Assert
        bool hasInk = false;
        for (int i = 0; i < 100; i++) { hasInk |= bitmap.GetPixel(i, i).Alpha > 0; }
        hasInk.Should().Be(paints);
    }

    private static Shim.SKPicture Record(Shim.SKRect rect, Shim.SKPaint paint)
    {
        var recorder = new Shim.SKPictureRecorder();
        var path = new Shim.SKPath();
        path.AddRect(rect);
        recorder.BeginRecording(rect).DrawPath(path, paint);
        return recorder.EndRecording();
    }

    private static DrawingPicture Convert(Shim.SKPicture picture)
    {
#if NOSKIA
        var model = new NoSkiaModel();
        var converter = new DrawingPictureConverter(model, null);
        model.ConvertPicture = converter.Convert;
        return converter.Convert(picture);
#else
        return new SkiaSvgModel(new ImagingSvgAssetLoader(new SvgFontRegistry())).Convert(picture);
#endif
    }
}
