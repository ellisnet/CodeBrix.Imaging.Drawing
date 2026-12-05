using System;

namespace CodeBrix.Imaging.Drawing.Planes;

//The Perlin turbulence function of the SVG feTurbulence filter primitive, translated to C# from
//  the reference C code in the SVG specification, which defines the primitive by that code:
//
//  This software includes material derived from "Scalable Vector Graphics (SVG) 1.1 (Second
//  Edition)", section 15.25 "Filter primitive 'feTurbulence'"
//  (https://www.w3.org/TR/SVG11/filters.html#feTurbulenceElement).
//  Copyright © 2011 W3C® (MIT, ERCIM, Keio). Used under the W3C Document License
//  (https://www.w3.org/copyright/document-license-2023/), which permits derivative works in
//  software to implement the specification; the full notice is in THIRD-PARTY-NOTICES.txt.
//
//  The pseudo-random generator is the Park and Miller "minimal standard" generator the reference
//  code cites (CACM vol. 31 no. 10 p. 1195, Oct. 1988).
//
//  The SVG 1.1 code is followed, not the later Filter Effects Module Level 1 copy, which adds a loop
//  rejecting gradient vectors longer than 1: browsers and other renderers produce the SVG 1.1
//  lattice, so this is what matches them.
//
//  Changes from the reference code: C# syntax; the tables are per instance (one per seed) instead
//  of static, so instances may run on several threads; the stitching state is a struct passed by
//  reference; the C "long" arithmetic is done in int (every product fits: 16807 * 127772 is
//  below 2^31); the fractal / turbulence choice and the conversion to a colour value (the
//  specification's prose) are folded into Sample. The arithmetic and its order are the reference's.
internal sealed class TurbulenceNoise
{
    private const int RandM = 2147483647; //2**31 - 1
    private const int RandA = 16807;      //7**5; primitive root of m
    private const int RandQ = 127773;     //m / a
    private const int RandR = 2836;       //m % a
    private const int BSize = 0x100;
    private const int BM = 0xff;
    private const int PerlinN = 0x1000;

    private readonly int[] _latticeSelector = new int[BSize + BSize + 2];
    private readonly double[,,] _gradient = new double[4, BSize + BSize + 2, 2];

    internal struct StitchInfo
    {
        public int Width;  //How much to subtract to wrap for stitching
        public int Height;
        public int WrapX;  //Minimum value to wrap
        public int WrapY;
    }

    internal TurbulenceNoise(int seed)
    {
        Init(seed);
    }

    //Produces results in the range [1, 2**31 - 2]; r = (a * r) mod m. With seed 1 the 10,000th
    //  number is 1043618065 (the reference's own test)
    internal static int SetupSeed(int seed)
    {
        long s = seed;
        if (s <= 0) { s = -(s % (RandM - 1)) + 1; }
        if (s > RandM - 1) { s = RandM - 1; }
        return (int)s;
    }

    internal static int Random(int seed)
    {
        int result = (RandA * (seed % RandQ)) - (RandR * (seed / RandQ));
        if (result <= 0) { result += RandM; }
        return result;
    }

    private void Init(int seed)
    {
        double s;
        int i, j, k;
        seed = SetupSeed(seed);
        i = 0;
        for (k = 0; k < 4; k++)
        {
            for (i = 0; i < BSize; i++)
            {
                _latticeSelector[i] = i;
                for (j = 0; j < 2; j++)
                {
                    seed = Random(seed);
                    _gradient[k, i, j] = (double)((seed % (BSize + BSize)) - BSize) / BSize;
                }
                s = Math.Sqrt((_gradient[k, i, 0] * _gradient[k, i, 0]) + (_gradient[k, i, 1] * _gradient[k, i, 1]));
                _gradient[k, i, 0] /= s;
                _gradient[k, i, 1] /= s;
            }
        }
        while (--i != 0)
        {
            k = _latticeSelector[i];
            seed = Random(seed);
            j = seed % BSize;
            _latticeSelector[i] = _latticeSelector[j];
            _latticeSelector[j] = k;
        }
        for (i = 0; i < BSize + 2; i++)
        {
            _latticeSelector[BSize + i] = _latticeSelector[i];
            for (k = 0; k < 4; k++)
            {
                for (j = 0; j < 2; j++)
                {
                    _gradient[k, BSize + i, j] = _gradient[k, i, j];
                }
            }
        }
    }

    private static double SCurve(double t) => t * t * (3.0 - (2.0 * t));

    private static double Lerp(double t, double a, double b) => a + (t * (b - a));

    internal double Noise2(int colorChannel, double vecX, double vecY, bool stitching, ref StitchInfo stitch)
    {
        int bx0, bx1, by0, by1, b00, b10, b01, b11;
        double rx0, rx1, ry0, ry1, sx, sy, a, b, t, u, v;
        int i, j;
        t = vecX + PerlinN;
        bx0 = (int)t;
        bx1 = bx0 + 1;
        rx0 = t - (int)t;
        rx1 = rx0 - 1.0f;
        t = vecY + PerlinN;
        by0 = (int)t;
        by1 = by0 + 1;
        ry0 = t - (int)t;
        ry1 = ry0 - 1.0f;
        //If stitching, adjust lattice points accordingly
        if (stitching)
        {
            if (bx0 >= stitch.WrapX) { bx0 -= stitch.Width; }
            if (bx1 >= stitch.WrapX) { bx1 -= stitch.Width; }
            if (by0 >= stitch.WrapY) { by0 -= stitch.Height; }
            if (by1 >= stitch.WrapY) { by1 -= stitch.Height; }
        }
        bx0 &= BM;
        bx1 &= BM;
        by0 &= BM;
        by1 &= BM;
        i = _latticeSelector[bx0];
        j = _latticeSelector[bx1];
        b00 = _latticeSelector[i + by0];
        b10 = _latticeSelector[j + by0];
        b01 = _latticeSelector[i + by1];
        b11 = _latticeSelector[j + by1];
        sx = SCurve(rx0);
        sy = SCurve(ry0);
        u = (rx0 * _gradient[colorChannel, b00, 0]) + (ry0 * _gradient[colorChannel, b00, 1]);
        v = (rx1 * _gradient[colorChannel, b10, 0]) + (ry0 * _gradient[colorChannel, b10, 1]);
        a = Lerp(sx, u, v);
        u = (rx0 * _gradient[colorChannel, b01, 0]) + (ry1 * _gradient[colorChannel, b01, 1]);
        v = (rx1 * _gradient[colorChannel, b11, 0]) + (ry1 * _gradient[colorChannel, b11, 1]);
        b = Lerp(sx, u, v);
        return Lerp(sy, a, b);
    }

    //The reference's turbulence(): the sum over the octaves at (pointX, pointY), user units
    internal double Turbulence(int colorChannel, double pointX, double pointY, double baseFreqX, double baseFreqY,
        int numOctaves, bool fractalSum, bool doStitching, double tileX, double tileY, double tileWidth, double tileHeight)
    {
        var stitch = new StitchInfo();
        bool stitching = false; //Not stitching when false (the reference's NULL)
        //Adjust the base frequencies if necessary for stitching
        if (doStitching)
        {
            //When stitching tiled turbulence, the frequencies must be adjusted so that the tile
            //  borders will be continuous
            if (baseFreqX != 0.0)
            {
                double loFreq = Math.Floor(tileWidth * baseFreqX) / tileWidth;
                double hiFreq = Math.Ceiling(tileWidth * baseFreqX) / tileWidth;
                baseFreqX = baseFreqX / loFreq < hiFreq / baseFreqX ? loFreq : hiFreq;
            }
            if (baseFreqY != 0.0)
            {
                double loFreq = Math.Floor(tileHeight * baseFreqY) / tileHeight;
                double hiFreq = Math.Ceiling(tileHeight * baseFreqY) / tileHeight;
                baseFreqY = baseFreqY / loFreq < hiFreq / baseFreqY ? loFreq : hiFreq;
            }
            //Set up initial stitch values
            stitching = true;
            stitch.Width = (int)((tileWidth * baseFreqX) + 0.5f);
            stitch.WrapX = (int)((tileX * baseFreqX) + PerlinN + stitch.Width);
            stitch.Height = (int)((tileHeight * baseFreqY) + 0.5f);
            stitch.WrapY = (int)((tileY * baseFreqY) + PerlinN + stitch.Height);
        }
        double sum = 0.0f;
        double vecX = pointX * baseFreqX;
        double vecY = pointY * baseFreqY;
        double ratio = 1;
        for (int octave = 0; octave < numOctaves; octave++)
        {
            if (fractalSum)
            {
                sum += Noise2(colorChannel, vecX, vecY, stitching, ref stitch) / ratio;
            }
            else
            {
                sum += Math.Abs(Noise2(colorChannel, vecX, vecY, stitching, ref stitch)) / ratio;
            }
            vecX *= 2;
            vecY *= 2;
            ratio *= 2;
            if (stitching)
            {
                //Update stitch values. Subtracting PerlinN before the multiplication and adding it
                //  afterward simplifies to subtracting it once
                stitch.Width *= 2;
                stitch.WrapX = (2 * stitch.WrapX) - PerlinN;
                stitch.Height *= 2;
                stitch.WrapY = (2 * stitch.WrapY) - PerlinN;
            }
        }
        return sum;
    }

    //One channel's colour value at a point: (sum + 1) / 2 for fractal noise, the sum for
    //  turbulence, clamped to 0..1 (the specification's conversion)
    internal float Sample(int colorChannel, double pointX, double pointY, double baseFreqX, double baseFreqY,
        int numOctaves, bool fractalSum, bool doStitching, double tileX, double tileY, double tileWidth, double tileHeight)
    {
        double value = Turbulence(colorChannel, pointX, pointY, baseFreqX, baseFreqY, numOctaves, fractalSum,
            doStitching, tileX, tileY, tileWidth, tileHeight);
        if (fractalSum) { value = (value + 1.0) / 2.0; }
        if (!(value > 0.0)) { return 0f; }
        if (value >= 1.0) { return 1f; }
        return (float)value;
    }
}
