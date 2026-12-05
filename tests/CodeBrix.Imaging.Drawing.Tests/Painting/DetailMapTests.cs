using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Painting;
using CodeBrix.Imaging.Drawing.Planes;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Painting;

/// <summary>DetailMap: edge strength from a picture, the full-detail percentile, and sampling (the reference crate's painting/tests_fields.rs).</summary>
public class DetailMapTests
{
    private static DrawingPlaneImage Picture(int width, int height, Func<int, int, bool> white)
    {
        var p = new DrawingPlaneImage(width, height);
        p.Fill((x, y) => white(x, y) ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0f, 0f, 0f, 1f));
        return p;
    }

    [Fact]
    public void FromPictureEdges_finds_the_edges_and_divides_by_the_largest()
    {
        //Arrange
        DrawingPlaneImage p = Picture(40, 20, (x, _) => x >= 20);

        //Act
        DrawingPlane detail = DetailMap.FromPictureEdges(p, 1f);
        DrawingPlane flat = DetailMap.FromPictureEdges(Picture(8, 8, (_, _) => false), 2f);

        //Assert
        detail.Size.Should().Be(new Size(40, 20));
        float max = 0f;
        foreach (float v in detail.Data) { max = MathF.Max(max, v); }
        max.Should().Be(1f);
        detail[19, 10].Should().BeGreaterThan(0.5f);
        detail[2, 10].Should().BeLessThan(1e-3f);
        detail[37, 10].Should().BeLessThan(1e-3f);
        flat.Data.Should().AllBeEquivalentTo(0f);
        ((Action)(() => DetailMap.FromPictureEdges(p, float.NaN))).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void A_full_detail_percentile_brings_mid_strength_edges_up_and_one_is_the_plain_result()
    {
        //Arrange: a strong edge (black to white at x = 10) and a weak one (white to 80% at x = 30)
        var p = new DrawingPlaneImage(40, 20);
        p.Fill((x, _) => x <= 9 ? new Vector4(0f, 0f, 0f, 1f) : (x <= 29 ? new Vector4(1f, 1f, 1f, 1f) : new Vector4(0.8f, 0.8f, 0.8f, 1f)));

        //Act
        DrawingPlane plain = DetailMap.FromPictureEdges(p, 1f);
        DrawingPlane one = DetailMap.FromPictureEdges(p, new EdgeDetailOptions { Smoothing = 1f, FullDetailPercentile = 1f });
        DrawingPlane defaults = DetailMap.FromPictureEdges(p, new EdgeDetailOptions());
        DrawingPlane low = DetailMap.FromPictureEdges(p, new EdgeDetailOptions { Smoothing = 1f, FullDetailPercentile = 0.5f });

        //Assert
        one.Data.Should().Equal(plain.Data);
        defaults.Data.Should().Equal(DetailMap.FromPictureEdges(p, 0f).Data);
        float weakPlain = plain[29, 10], weakLow = low[29, 10];
        weakPlain.Should().BeLessThan(0.3f);
        weakLow.Should().BeGreaterThan(weakPlain * 1.5f);
        low[9, 10].Should().Be(1f);
        foreach (float v in low.Data) { v.Should().BeInRange(0f, 1f); }
        foreach (float bad in new[] { 0f, -0.5f, 1.5f, float.NaN })
        {
            ((Action)(() => DetailMap.FromPictureEdges(p, new EdgeDetailOptions { FullDetailPercentile = bad }))).Should().Throw<ArgumentOutOfRangeException>();
        }
        DetailMap.FromPictureEdges(Picture(8, 8, (_, _) => false), new EdgeDetailOptions { FullDetailPercentile = 0.5f }).Data.Should().AllBeEquivalentTo(0f);
    }

    [Fact]
    public void Sample_reads_cell_centres_mixes_between_them_and_gives_0_outside()
    {
        //Arrange
        var plane = new DrawingPlane(2, 1, new[] { 0f, 1f });
        var area = new RectangleF(10f, 10f, 20f, 10f);

        //Assert
        DetailMap.Sample(plane, area, 15f, 15f).Should().Be(0f);
        DetailMap.Sample(plane, area, 25f, 15f).Should().Be(1f);
        DetailMap.Sample(plane, area, 20f, 12f).Should().Be(0.5f);
        DetailMap.Sample(plane, area, 11f, 19f).Should().Be(0f);
        DetailMap.Sample(plane, area, 29f, 19f).Should().Be(1f);
        DetailMap.Sample(plane, area, 31f, 15f).Should().Be(0f);
        DetailMap.Sample(plane, area, 25f, 9f).Should().Be(0f);
    }
}
