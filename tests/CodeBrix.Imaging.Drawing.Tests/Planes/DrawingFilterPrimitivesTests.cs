using System;
using System.Numerics;
using CodeBrix.Imaging.Drawing.Planes;
using SilverAssertions;
using Xunit;

namespace CodeBrix.Imaging.Drawing.Tests.Planes;

public class DrawingFilterPrimitivesTests
{
    private const float Tolerance = 1e-5f;

    private static DrawingPlaneImage Image(int width, int height, Func<int, int, Vector4> pixel)
        => new DrawingPlaneImage(width, height).Fill(pixel);

    //A busy image large enough for the row-parallel paths (more than 16384 pixels)
    private static DrawingPlaneImage Busy(int width = 160, int height = 120)
        => Image(width, height, (x, y) => new Vector4(((x * 7) % 31) / 31f, ((y * 5) % 23) / 23f, ((x + y) % 17) / 17f,
            ((x / 9) + (y / 7)) % 4 == 0 ? 0f : 0.25f + (((x * y) % 13) / 17f)));

    private static void ShouldBe(Vector4 actual, Vector4 expected)
    {
        actual.X.Should().BeApproximately(expected.X, Tolerance);
        actual.Y.Should().BeApproximately(expected.Y, Tolerance);
        actual.Z.Should().BeApproximately(expected.Z, Tolerance);
        actual.W.Should().BeApproximately(expected.W, Tolerance);
    }

    private static byte[] Bits(DrawingPlaneImage image)
    {
        var bytes = new byte[image.Width * image.Height * 16];
        int o = 0;
        foreach (DrawingPlane plane in new[] { image.R, image.G, image.B, image.A })
        {
            Buffer.BlockCopy(plane.Data, 0, bytes, o, plane.Data.Length * 4);
            o += plane.Data.Length * 4;
        }
        return bytes;
    }

    private static void SameForEveryThreadCount(Func<DrawingPlaneImage> operation)
    {
        int previous = PlaneKernels.MaxDegreeOfParallelism;
        try
        {
            PlaneKernels.MaxDegreeOfParallelism = 1;
            byte[] expected = Bits(operation());
            foreach (int threads in new[] { 2, 3, 0 })
            {
                PlaneKernels.MaxDegreeOfParallelism = threads;
                Bits(operation()).Should().Equal(expected);
            }
        }
        finally
        {
            PlaneKernels.MaxDegreeOfParallelism = previous;
        }
    }

    //---------------------------------------------------------------------------------------------
    //Tile

    [Fact]
    public void Tile_repeats_the_source_aligned_with_its_own_place()
    {
        //Arrange - a 2 x 2 tile at (1, 1): its pixels are distinct reds
        DrawingPlaneImage input = Image(6, 6, (x, y) => new Vector4((x * 10 + y) / 100f, 0f, 0f, 1f));

        //Act
        DrawingPlaneImage tiled = DrawingFilterPrimitives.Tile(input, new Rectangle(1, 1, 2, 2), new Rectangle(0, 0, 6, 6));

        //Assert - (0, 0) lies one tile left and up of (1, 1): it repeats (2, 2); (3, 4) repeats (1, 2)
        tiled.GetPixel(1, 1).Should().Be(input.GetPixel(1, 1));
        tiled.GetPixel(0, 0).Should().Be(input.GetPixel(2, 2));
        tiled.GetPixel(3, 4).Should().Be(input.GetPixel(1, 2));
        tiled.GetPixel(5, 5).Should().Be(input.GetPixel(1, 1));
    }

    [Fact]
    public void Tile_leaves_everything_outside_the_destination_transparent()
    {
        //Arrange
        DrawingPlaneImage input = Image(6, 6, (x, y) => new Vector4(1f, 1f, 1f, 1f));

        //Act
        DrawingPlaneImage tiled = DrawingFilterPrimitives.Tile(input, new Rectangle(0, 0, 2, 2), new Rectangle(2, 2, 3, 3));

        //Assert
        tiled.GetPixel(1, 1).Should().Be(Vector4.Zero);
        tiled.GetPixel(5, 5).Should().Be(Vector4.Zero);
        tiled.GetPixel(2, 2).Should().Be(new Vector4(1f, 1f, 1f, 1f));
    }

    [Fact]
    public void Tile_with_an_empty_source_is_transparent()
        => DrawingFilterPrimitives.Tile(Busy(8, 8), new Rectangle(2, 2, 0, 3), new Rectangle(0, 0, 8, 8)).A.Data
            .Should().OnlyContain(a => a == 0f);

    //---------------------------------------------------------------------------------------------
    //Morphology

    [Fact]
    public void Morphology_dilate_grows_a_pixel_into_the_radius_rectangle()
    {
        //Arrange
        DrawingPlaneImage input = Image(7, 7, (x, y) => x == 3 && y == 3 ? new Vector4(1f, 0f, 0f, 1f) : Vector4.Zero);

        //Act
        DrawingPlaneImage dilated = DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Dilate, 2, 1);

        //Assert - 5 wide (radius 2), 3 high (radius 1)
        for (int y = 0; y < 7; y++)
        {
            for (int x = 0; x < 7; x++)
            {
                bool inside = Math.Abs(x - 3) <= 2 && Math.Abs(y - 3) <= 1;
                dilated.GetPixel(x, y).W.Should().Be(inside ? 1f : 0f);
            }
        }
    }

    [Fact]
    public void Morphology_erode_shrinks_a_block_and_ignores_the_image_edges()
    {
        //Arrange - a fully opaque image: the window is clipped to the image, so the edges stay
        DrawingPlaneImage full = Image(5, 5, (x, y) => new Vector4(0.5f, 0.5f, 0.5f, 1f));
        DrawingPlaneImage block = Image(7, 7, (x, y) => x >= 2 && x <= 4 && y >= 2 && y <= 4 ? new Vector4(1f, 1f, 1f, 1f) : Vector4.Zero);

        //Act
        DrawingPlaneImage erodedFull = DrawingFilterPrimitives.Morphology(full, DrawingMorphologyOperator.Erode, 2, 2);
        DrawingPlaneImage erodedBlock = DrawingFilterPrimitives.Morphology(block, DrawingMorphologyOperator.Erode, 1, 1);

        //Assert
        erodedFull.A.Data.Should().OnlyContain(a => a == 1f);
        erodedBlock.GetPixel(3, 3).W.Should().Be(1f);
        erodedBlock.GetPixel(2, 3).W.Should().Be(0f);
        erodedBlock.GetPixel(3, 2).W.Should().Be(0f);
    }

    [Fact]
    public void Morphology_takes_each_premultiplied_channel_separately()
    {
        //Arrange - opaque red beside half-transparent blue
        DrawingPlaneImage input = Image(2, 1, (x, y) => x == 0 ? new Vector4(1f, 0f, 0f, 1f) : new Vector4(0f, 0f, 1f, 0.5f));

        //Act
        DrawingPlaneImage dilated = DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Dilate, 1, 0);
        DrawingPlaneImage eroded = DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Erode, 1, 0);

        //Assert - max(1, 0) red, max(0, 0.5) blue, max alpha 1; erode: min everything, alpha 0.5
        ShouldBe(dilated.GetPixel(0, 0), new Vector4(1f, 0f, 0.5f, 1f));
        ShouldBe(eroded.GetPixel(1, 0), new Vector4(0f, 0f, 0f, 0.5f));
    }

    [Fact]
    public void Morphology_with_zero_radius_copies_the_input()
    {
        //Arrange
        DrawingPlaneImage input = Busy(20, 10);

        //Act
        DrawingPlaneImage result = DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Dilate, 0, 0);

        //Assert - premultiplying and dividing again may move a straight colour by an ulp
        for (int y = 0; y < 10; y++)
        {
            for (int x = 0; x < 20; x++)
            {
                Vector4 a = input.GetPixel(x, y);
                if (a.W == 0f) { continue; }
                ShouldBe(result.GetPixel(x, y), a);
            }
        }
    }

    [Fact]
    public void Morphology_with_a_huge_radius_takes_the_whole_image()
    {
        //Arrange
        DrawingPlaneImage input = Image(9, 4, (x, y) => x == 8 && y == 0 ? new Vector4(0f, 1f, 0f, 1f) : Vector4.Zero);

        //Act
        DrawingPlaneImage dilated = DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Dilate, 9999, 9999);

        //Assert
        dilated.A.Data.Should().OnlyContain(a => a == 1f);
    }

    [Fact]
    public void Morphology_throws_on_a_negative_radius()
        => Assert.Throws<ArgumentOutOfRangeException>(() => DrawingFilterPrimitives.Morphology(Busy(4, 4), DrawingMorphologyOperator.Erode, -1, 0));

    //---------------------------------------------------------------------------------------------
    //DisplacementMap

    [Fact]
    public void DisplacementMap_with_a_mid_grey_map_moves_nothing()
    {
        //Arrange
        DrawingPlaneImage input = Busy(12, 8);
        DrawingPlaneImage map = Image(12, 8, (x, y) => new Vector4(0.5f, 0.5f, 0.5f, 0.5f));

        //Act
        DrawingPlaneImage moved = DrawingFilterPrimitives.DisplacementMap(input, map, 40f, 40f, DrawingColorChannel.R, DrawingColorChannel.A);

        //Assert
        Bits(moved).Should().Equal(Bits(input));
    }

    [Fact]
    public void DisplacementMap_reads_the_selected_channels_as_straight_values()
    {
        //Arrange - red 1 moves x by scale * 0.5 = 1 pixel; the map's alpha is 0.25, which a
        //  premultiplied reading would have mixed in
        DrawingPlaneImage input = Image(5, 3, (x, y) => new Vector4(x / 10f, y / 10f, 0f, 1f));
        DrawingPlaneImage map = Image(5, 3, (x, y) => new Vector4(1f, 0.5f, 0f, 0.25f));

        //Act
        DrawingPlaneImage moved = DrawingFilterPrimitives.DisplacementMap(input, map, 2f, 2f, DrawingColorChannel.R, DrawingColorChannel.G);

        //Assert
        moved.GetPixel(1, 1).Should().Be(input.GetPixel(2, 1));
        moved.GetPixel(4, 1).Should().Be(Vector4.Zero);
    }

    [Fact]
    public void DisplacementMap_uses_the_y_channel_for_rows()
    {
        //Arrange - alpha 0 moves y by -scale/2 = -2 rows
        DrawingPlaneImage input = Image(3, 6, (x, y) => new Vector4(y / 10f, 0f, 0f, 1f));
        DrawingPlaneImage map = Image(3, 6, (x, y) => new Vector4(0.5f, 0.5f, 0.5f, 0f));

        //Act
        DrawingPlaneImage moved = DrawingFilterPrimitives.DisplacementMap(input, map, 4f, 4f, DrawingColorChannel.R, DrawingColorChannel.A);

        //Assert
        moved.GetPixel(1, 4).Should().Be(input.GetPixel(1, 2));
        moved.GetPixel(1, 1).Should().Be(Vector4.Zero);
    }

    //---------------------------------------------------------------------------------------------
    //ConvolveMatrix

    [Fact]
    public void ConvolveMatrix_with_an_identity_kernel_keeps_the_image()
    {
        //Arrange
        DrawingPlaneImage input = Image(6, 5, (x, y) => new Vector4(x / 6f, y / 5f, 0.5f, 1f));

        //Act
        DrawingPlaneImage result = DrawingFilterPrimitives.ConvolveMatrix(input, 3, 3, new float[] { 0, 0, 0, 0, 1, 0, 0, 0, 0 },
            1f, 0f, 1, 1, DrawingEdgeMode.Duplicate, false);

        //Assert
        for (int y = 0; y < 5; y++)
        {
            for (int x = 0; x < 6; x++) { ShouldBe(result.GetPixel(x, y), input.GetPixel(x, y)); }
        }
    }

    [Fact]
    public void ConvolveMatrix_applies_the_kernel_rotated_as_the_specification_writes_it()
    {
        //Arrange - kernelMatrix[0, 0] (top-left) weighs SOURCE(X - targetX + 2, Y - targetY + 2),
        //  the pixel to the bottom right
        DrawingPlaneImage input = Image(5, 5, (x, y) => new Vector4((x + (5 * y)) / 25f, 0f, 0f, 1f));

        //Act
        DrawingPlaneImage result = DrawingFilterPrimitives.ConvolveMatrix(input, 3, 3, new float[] { 1, 0, 0, 0, 0, 0, 0, 0, 0 },
            1f, 0f, 1, 1, DrawingEdgeMode.Duplicate, true);

        //Assert
        result.GetPixel(2, 2).X.Should().BeApproximately(input.GetPixel(3, 3).X, Tolerance);
        result.GetPixel(0, 1).X.Should().BeApproximately(input.GetPixel(1, 2).X, Tolerance);
    }

    [Theory]
    [InlineData(DrawingEdgeMode.Duplicate, (0.1f + 0.1f + 0.2f) / 3f)]
    [InlineData(DrawingEdgeMode.Wrap, (0.4f + 0.1f + 0.2f) / 3f)]
    [InlineData(DrawingEdgeMode.None, (0f + 0.1f + 0.2f) / 3f)]
    public void ConvolveMatrix_extends_the_edges_by_the_edge_mode(DrawingEdgeMode edgeMode, float expected)
    {
        //Arrange - one row 0.1, 0.2, 0.3, 0.4 (colour only; alpha kept)
        DrawingPlaneImage input = Image(4, 1, (x, y) => new Vector4((x + 1) / 10f, 0f, 0f, 1f));

        //Act
        DrawingPlaneImage result = DrawingFilterPrimitives.ConvolveMatrix(input, 3, 1, new float[] { 1, 1, 1 }, 3f, 0f, 1, 0, edgeMode, true);

        //Assert
        result.GetPixel(0, 0).X.Should().BeApproximately(expected, Tolerance);
        result.GetPixel(0, 0).W.Should().Be(1f);
    }

    [Fact]
    public void ConvolveMatrix_convolves_alpha_unless_it_is_preserved()
    {
        //Arrange - a half-transparent pixel beside a transparent one
        DrawingPlaneImage input = Image(2, 1, (x, y) => x == 0 ? new Vector4(1f, 0f, 0f, 0.5f) : Vector4.Zero);
        float[] average = { 1, 1 };

        //Act
        DrawingPlaneImage convolved = DrawingFilterPrimitives.ConvolveMatrix(input, 2, 1, average, 2f, 0f, 0, 0, DrawingEdgeMode.None, false);
        DrawingPlaneImage preserved = DrawingFilterPrimitives.ConvolveMatrix(input, 2, 1, average, 2f, 0f, 0, 0, DrawingEdgeMode.None, true);

        //Assert - pixel 0 averages itself and pixel 1: premultiplied red 0.25, alpha 0.25 -> red 1;
        //  preserved: straight red (1 + 0) / 2 = 0.5 with its own alpha 0.5
        ShouldBe(convolved.GetPixel(0, 0), new Vector4(1f, 0f, 0f, 0.25f));
        ShouldBe(preserved.GetPixel(0, 0), new Vector4(0.5f, 0f, 0f, 0.5f));
    }

    [Fact]
    public void ConvolveMatrix_adds_the_bias_after_the_divisor()
    {
        //Arrange
        DrawingPlaneImage input = Image(3, 3, (x, y) => new Vector4(0.2f, 0.4f, 0.6f, 1f));

        //Act
        DrawingPlaneImage result = DrawingFilterPrimitives.ConvolveMatrix(input, 1, 1, new float[] { 1 }, 2f, 0.25f, 0, 0,
            DrawingEdgeMode.Duplicate, true);

        //Assert
        ShouldBe(result.GetPixel(1, 1), new Vector4(0.35f, 0.45f, 0.55f, 1f));
    }

    [Fact]
    public void ConvolveMatrix_throws_on_a_kernel_of_the_wrong_length()
        => Assert.Throws<ArgumentOutOfRangeException>(() => DrawingFilterPrimitives.ConvolveMatrix(Busy(4, 4), 3, 3,
            new float[] { 1, 2, 3 }, 1f, 0f, 1, 1, DrawingEdgeMode.Duplicate, false));

    //---------------------------------------------------------------------------------------------
    //Turbulence

    [Fact]
    public void Turbulence_random_generator_matches_the_reference_test_value()
    {
        //Arrange - the reference code's own check: seed 1, the 10,000th number is 1043618065
        int seed = TurbulenceNoise.SetupSeed(1);

        //Act
        for (int i = 0; i < 10000; i++) { seed = TurbulenceNoise.Random(seed); }

        //Assert
        seed.Should().Be(1043618065);
    }

    [Fact]
    public void Turbulence_at_frequency_zero_is_lattice_noise()
    {
        //Arrange - every point is a lattice point, where the noise is 0
        var fractal = new DrawingTurbulence { Type = DrawingTurbulenceType.FractalNoise, NumOctaves = 3 };
        var turbulence = new DrawingTurbulence { Type = DrawingTurbulenceType.Turbulence, NumOctaves = 3 };

        //Act
        DrawingPlaneImage f = DrawingFilterPrimitives.Turbulence(4, 4, fractal, Matrix3x2.Identity);
        DrawingPlaneImage t = DrawingFilterPrimitives.Turbulence(4, 4, turbulence, Matrix3x2.Identity);

        //Assert - fractal noise maps 0 to 0.5, turbulence keeps 0
        f.R.Data.Should().OnlyContain(v => v == 0.5f);
        f.A.Data.Should().OnlyContain(v => v == 0.5f);
        t.G.Data.Should().OnlyContain(v => v == 0f);
    }

    [Fact]
    public void Turbulence_truncates_the_seed()
    {
        //Arrange
        var a = new DrawingTurbulence { BaseFrequencyX = 0.05, BaseFrequencyY = 0.05, Seed = 2.9 };
        var b = new DrawingTurbulence { BaseFrequencyX = 0.05, BaseFrequencyY = 0.05, Seed = 2 };
        var c = new DrawingTurbulence { BaseFrequencyX = 0.05, BaseFrequencyY = 0.05, Seed = 3 };

        //Act
        byte[] first = Bits(DrawingFilterPrimitives.Turbulence(32, 32, a, Matrix3x2.Identity));
        byte[] second = Bits(DrawingFilterPrimitives.Turbulence(32, 32, b, Matrix3x2.Identity));
        byte[] third = Bits(DrawingFilterPrimitives.Turbulence(32, 32, c, Matrix3x2.Identity));

        //Assert
        first.Should().Equal(second);
        third.Should().NotEqual(second);
    }

    [Fact]
    public void Turbulence_samples_through_the_pixel_to_user_transform()
    {
        //Arrange - at 2 pixels per unit, pixel (2x, 2y) samples the point unit (x, y) does at 1
        var settings = new DrawingTurbulence { Type = DrawingTurbulenceType.FractalNoise, BaseFrequencyX = 0.07, BaseFrequencyY = 0.05, NumOctaves = 2, Seed = 4 };

        //Act
        DrawingPlaneImage one = DrawingFilterPrimitives.Turbulence(16, 16, settings, Matrix3x2.Identity);
        DrawingPlaneImage two = DrawingFilterPrimitives.Turbulence(32, 32, settings, Matrix3x2.CreateScale(0.5f));

        //Assert
        for (int y = 0; y < 16; y++)
        {
            for (int x = 0; x < 16; x++) { two.GetPixel(2 * x, 2 * y).Should().Be(one.GetPixel(x, y)); }
        }
    }

    [Fact]
    public void Turbulence_stitched_tiles_repeat_without_a_seam()
    {
        //Arrange - a 32-unit tile (the frequency becomes 4/32: lattice cells of 8 units). The
        //  stitched lattice wraps at the tile's right edge, so the noise just past it - the first
        //  cell of the next copy - continues exactly as the tile's own first cell began
        var stitched = new DrawingTurbulence
        {
            Type = DrawingTurbulenceType.FractalNoise,
            BaseFrequencyX = 0.11,
            BaseFrequencyY = 0.11,
            NumOctaves = 3,
            Seed = 6,
            StitchTiles = true,
            Tile = new RectangleF(0, 0, 32, 32),
        };
        var plain = new DrawingTurbulence { Type = DrawingTurbulenceType.FractalNoise, BaseFrequencyX = 0.11, BaseFrequencyY = 0.11, NumOctaves = 3, Seed = 6 };

        //Act
        DrawingPlaneImage s = DrawingFilterPrimitives.Turbulence(64, 32, stitched, Matrix3x2.Identity);
        DrawingPlaneImage p = DrawingFilterPrimitives.Turbulence(64, 32, plain, Matrix3x2.Identity);

        //Assert - stitched: columns 32..39 repeat 0..7; unstitched they do not
        float stitchedWorst = 0f, plainWorst = 0f;
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                stitchedWorst = Math.Max(stitchedWorst, Math.Abs(s.R[x, y] - s.R[x + 32, y]));
                plainWorst = Math.Max(plainWorst, Math.Abs(p.R[x, y] - p.R[x + 32, y]));
            }
        }
        stitchedWorst.Should().Be(0f);
        plainWorst.Should().BeGreaterThan(0.05f);
    }

    [Fact]
    public void Turbulence_throws_on_a_negative_frequency()
        => Assert.Throws<ArgumentOutOfRangeException>(() => DrawingFilterPrimitives.Turbulence(4, 4,
            new DrawingTurbulence { BaseFrequencyX = -0.1 }, Matrix3x2.Identity));

    //---------------------------------------------------------------------------------------------
    //Lighting

    [Fact]
    public void DiffuseLighting_of_a_flat_surface_is_kd_times_the_cosine_of_the_elevation()
    {
        //Arrange
        DrawingPlaneImage flat = Image(6, 6, (x, y) => new Vector4(0f, 0f, 0f, 0.7f));
        var color = new Vector3(1f, 0.5f, 0.25f);

        //Act
        DrawingPlaneImage overhead = DrawingFilterPrimitives.DiffuseLighting(flat, DrawingLightSource.Distant(0f, 90f), color, 3f, 0.8f);
        DrawingPlaneImage low = DrawingFilterPrimitives.DiffuseLighting(flat, DrawingLightSource.Distant(0f, 30f), color, 3f, 1f);

        //Assert - N = (0, 0, 1): N.L = sin(elevation); the result is opaque
        ShouldBe(overhead.GetPixel(0, 0), new Vector4(0.8f, 0.4f, 0.2f, 1f));
        ShouldBe(low.GetPixel(3, 3), new Vector4(0.5f, 0.25f, 0.125f, 1f));
    }

    [Fact]
    public void DiffuseLighting_normals_use_the_edge_kernels_of_the_specification()
    {
        //Arrange - alpha rises by 1/4 per pixel along x; with surfaceScale 2 the interior kernel
        //  gives Nx = -2 * 1/4 * 4 * (2/4) = -1 and the left and right columns' kernels (factor 1/2,
        //  one-sided differences) give the same -1, so N = (-1, 0, 1) / sqrt 2 everywhere
        DrawingPlaneImage ramp = Image(5, 3, (x, y) => new Vector4(0f, 0f, 0f, x / 4f));
        DrawingLightSource fromLeft = DrawingLightSource.Distant(new Vector3(-1f, 0f, 0f));

        //Act
        DrawingPlaneImage lit = DrawingFilterPrimitives.DiffuseLighting(ramp, fromLeft, Vector3.One, 2f, 1f);

        //Assert - N.L = 1 / sqrt 2 in the interior, on both edge columns and in the corners
        float expected = 1f / MathF.Sqrt(2f);
        foreach ((int x, int y) in new[] { (2, 1), (0, 1), (4, 1), (0, 0), (4, 2), (2, 0), (2, 2) })
        {
            lit.GetPixel(x, y).X.Should().BeApproximately(expected, 1e-4f);
        }
    }

    [Fact]
    public void SpecularLighting_alpha_is_the_largest_channel()
    {
        //Arrange - flat surface, light overhead: H = (0, 0, 1), N.H = 1
        DrawingPlaneImage flat = Image(4, 4, (x, y) => new Vector4(0f, 0f, 0f, 1f));
        var color = new Vector3(1f, 0.5f, 0.25f);

        //Act
        DrawingPlaneImage lit = DrawingFilterPrimitives.SpecularLighting(flat, DrawingLightSource.Distant(0f, 90f), color, 1f, 0.5f, 20f);

        //Assert - (0.5, 0.25, 0.125) premultiplied, alpha 0.5: straight (1, 0.5, 0.25)
        ShouldBe(lit.GetPixel(1, 1), new Vector4(1f, 0.5f, 0.25f, 0.5f));
    }

    [Fact]
    public void Point_light_directly_above_a_flat_pixel_lights_it_fully()
    {
        //Arrange
        DrawingPlaneImage flat = Image(9, 9, (x, y) => Vector4.Zero);

        //Act
        DrawingPlaneImage lit = DrawingFilterPrimitives.DiffuseLighting(flat, DrawingLightSource.Point(new Vector3(4f, 4f, 10f)), Vector3.One, 1f, 1f);

        //Assert - pixel (4, 4) sees the light along N; (8, 4) at 4 / sqrt(116) off the plane... N.L = 10 / sqrt(116)
        lit.GetPixel(4, 4).X.Should().BeApproximately(1f, 1e-5f);
        lit.GetPixel(8, 4).X.Should().BeApproximately(10f / MathF.Sqrt(116f), 1e-5f);
    }

    [Fact]
    public void Spot_light_gives_no_light_outside_its_cone()
    {
        //Arrange - pointing straight down from 10 above (4, 4), a 10 degree cone: (6, 4) is
        //  atan(2/10) = 11.3 degrees off the axis
        DrawingPlaneImage flat = Image(9, 9, (x, y) => Vector4.Zero);
        DrawingLightSource spot = DrawingLightSource.Spot(new Vector3(4f, 4f, 10f), new Vector3(4f, 4f, 0f), 2f, 10f);
        DrawingLightSource noCone = DrawingLightSource.Spot(new Vector3(4f, 4f, 10f), new Vector3(4f, 4f, 0f), 2f, null);

        //Act
        DrawingPlaneImage lit = DrawingFilterPrimitives.DiffuseLighting(flat, spot, Vector3.One, 1f, 1f);
        DrawingPlaneImage open = DrawingFilterPrimitives.DiffuseLighting(flat, noCone, Vector3.One, 1f, 1f);

        //Assert - on the axis: (-L.S)^2 * N.L = 1; off the cone: 0; without a cone:
        //  cos^2 * cos = (10 / sqrt 104)^3
        lit.GetPixel(4, 4).X.Should().BeApproximately(1f, 1e-5f);
        lit.GetPixel(6, 4).X.Should().Be(0f);
        open.GetPixel(6, 4).X.Should().BeApproximately(MathF.Pow(10f / MathF.Sqrt(104f), 3f), 1e-5f);
    }

    [Fact]
    public void Lighting_a_one_pixel_wide_image_gives_finite_values()
        => DrawingFilterPrimitives.SpecularLighting(Image(1, 5, (x, y) => new Vector4(0f, 0f, 0f, y / 4f)),
            DrawingLightSource.Distant(30f, 40f), Vector3.One, 4f, 1f, 8f).R.Data.Should().OnlyContain(v => Single.IsFinite(v));

    //---------------------------------------------------------------------------------------------
    //Same bits for any number of threads

    [Fact]
    public void Every_primitive_gives_the_same_bits_for_every_thread_count()
    {
        //Arrange
        DrawingPlaneImage input = Busy();
        DrawingPlaneImage map = Busy().Multiply(0.7f);
        var turbulence = new DrawingTurbulence { Type = DrawingTurbulenceType.FractalNoise, BaseFrequencyX = 0.04, BaseFrequencyY = 0.06, NumOctaves = 4, Seed = 3 };
        DrawingLightSource spot = DrawingLightSource.Spot(new Vector3(30f, 20f, 60f), new Vector3(90f, 80f, 0f), 3f, 35f);

        //Act + Assert
        SameForEveryThreadCount(() => DrawingFilterPrimitives.Tile(input, new Rectangle(5, 7, 13, 11), new Rectangle(0, 0, 160, 120)));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Dilate, 3, 5));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.Morphology(input, DrawingMorphologyOperator.Erode, 4, 2));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.DisplacementMap(input, map, 17f, -9f, DrawingColorChannel.G, DrawingColorChannel.A));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.ConvolveMatrix(input, 3, 3, new float[] { -2, -1, 0, -1, 1, 1, 0, 1, 2 },
            1f, 0.1f, 1, 1, DrawingEdgeMode.Wrap, false));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.Turbulence(160, 120, turbulence, Matrix3x2.CreateScale(0.5f)));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.DiffuseLighting(input, spot, new Vector3(1f, 0.9f, 0.8f), 5f, 1.2f));
        SameForEveryThreadCount(() => DrawingFilterPrimitives.SpecularLighting(input, DrawingLightSource.Point(new Vector3(80f, 60f, 40f)),
            Vector3.One, 3f, 1f, 16f));
    }
}
