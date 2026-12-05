using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Planes;
using CodeBrix.Imaging.Drawing.Strokes;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Strokes;

/// <summary>
/// BrushTips and BrushTip: resampling to one size, the mip chain to one texel, the checks, and a
/// tip from a picture (the reference crate's strokes/tests_gpu.rs).
/// </summary>
public class BrushTipsTests
{
    private static byte Byte(float v) => PlaneKernels.UnitToByte(v);

    [Fact]
    public void Tips_are_resampled_to_their_size_with_a_mip_chain_to_one_texel()
    {
        //Arrange
        var half = new DrawingPlane(5, 3, 0.5f);
        var ramp = new DrawingPlane(4, 1, new[] { 0f, 1f, 1f, 0f });

        //Act
        var tips = new BrushTips(64, 16, new[] { new BrushTip(half), new BrushTip(ramp, half) });

        //Assert
        tips.Count.Should().Be(2);
        tips.MipLevels.Should().Be(7);
        var sizes = new List<(int, int)>();
        for (int level = 0; level < 7; level++) { sizes.Add((tips.LevelWidth(level), tips.LevelHeight(level))); }
        sizes.Should().Equal((64, 16), (32, 8), (16, 4), (8, 2), (4, 1), (2, 1), (1, 1));
        for (int level = 0; level < 7; level++)
        {
            byte[] t0 = tips.GetTexels(0, level);
            for (int k = 0; k < t0.Length; k += 2)
            {
                t0[k].Should().Be((byte)128);
                t0[k + 1].Should().Be((byte)255);
            }
            byte[] t1 = tips.GetTexels(1, level);
            for (int k = 1; k < t1.Length; k += 2) { t1[k].Should().Be((byte)128); }
        }
        DrawingPlane resized = ramp.Resized(64, 16);
        byte[] level0 = tips.GetTexels(1, 0);
        for (int k = 0; k < resized.Data.Length; k++) { level0[2 * k].Should().Be(Byte(resized.Data[k])); }
        tips.GetTexels(1, 1)[0].Should().Be(Byte(resized.Downsampled(2).Data[0]));
        tips.ByteCount.Should().Be(2 * 2 * ((64 * 16) + (32 * 8) + (16 * 4) + (8 * 2) + 4 + 2 + 1));
        ((Action)(() => tips.GetTexels(2, 0))).Should().Throw<ArgumentOutOfRangeException>();
        ((Action)(() => tips.GetTexels(0, 7))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Tips_refuse_sizes_that_do_not_halve_and_counts_out_of_range()
    {
        //Arrange
        var p = new DrawingPlane(2, 2, 1f);
        var many = new BrushTip[256];
        for (int i = 0; i < many.Length; i++) { many[i] = new BrushTip(new DrawingPlane(1, 1, 1f)); }

        //Act
        Action notPower = () => new BrushTips(48, 16, new[] { new BrushTip(p) });
        Action tooLarge = () => new BrushTips(4096, 16, new[] { new BrushTip(p) });
        Action none = () => new BrushTips(16, 16, Array.Empty<BrushTip>());
        Action tooMany = () => new BrushTips(1, 1, many);
        Action enough = () => new BrushTips(1, 1, many[..255]);

        //Assert
        notPower.Should().Throw<ArgumentException>().WithMessage("*power of two*");
        tooLarge.Should().Throw<ArgumentException>();
        none.Should().Throw<ArgumentException>().WithMessage("*1 to 255*");
        tooMany.Should().Throw<ArgumentException>();
        enough.Should().NotThrow();
    }

    [Fact]
    public void FromImage_takes_the_alpha_and_the_luminance()
    {
        //Arrange
        using ImageSource picture = ImageSource.FromRgba(new byte[] { 255, 255, 255, 0, 0, 0, 0, 255 }, 2, 1);

        //Act
        BrushTip tip = BrushTip.FromImage(picture, true);

        //Assert
        tip.Coverage.Data.Should().Equal(0f, 1f);
        tip.Height.Data[0].Should().BeApproximately(1f, 1e-6f);
        tip.Height.Data[1].Should().Be(0f);
        BrushTip.FromImage(picture, false).Height.Should().BeNull();
    }
}
