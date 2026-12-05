using System;
using CodeBrix.Imaging.Drawing.Planes;

namespace CodeBrix.Imaging.Drawing.Painting;

//The picture measures detail maps and direction fields share - luminance, Sobel gradients - and the
//  bilinear reading of a grid laid over a rectangle. Plain float arithmetic in a fixed order
internal static class PictureMeasures
{
    //A picture's luminance: Rec. 709 weights of the encoded channels, times alpha clamped to 0..1
    //  (so the edge of an opaque shape over transparency counts as an edge)
    internal static DrawingPlane Luminance(DrawingPlaneImage picture)
    {
        float[] r = picture.R.Data, g = picture.G.Data, b = picture.B.Data, a = picture.A.Data;
        var data = new float[r.Length];
        for (int i = 0; i < data.Length; i++)
        {
            float alpha = a[i] < 0f ? 0f : (a[i] > 1f ? 1f : a[i]);
            data[i] = ((0.2126f * r[i]) + (0.7152f * g[i]) + (0.0722f * b[i])) * alpha;
        }
        return new DrawingPlane(picture.Width, picture.Height, data);
    }

    //Sobel gradients of a plane (x to the right, y down), the edge pixels repeated beyond the
    //  edges; row by row, left to right
    internal static void Sobel(DrawingPlane plane, out float[] gx, out float[] gy)
    {
        int w = plane.Width, h = plane.Height;
        float[] d = plane.Data;
        gx = new float[w * h];
        gy = new float[w * h];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                float tl = At(d, w, h, x - 1, y - 1), t = At(d, w, h, x, y - 1), tr = At(d, w, h, x + 1, y - 1);
                float l = At(d, w, h, x - 1, y), r = At(d, w, h, x + 1, y);
                float bl = At(d, w, h, x - 1, y + 1), b = At(d, w, h, x, y + 1), br = At(d, w, h, x + 1, y + 1);
                int i = (y * w) + x;
                gx[i] = (tr + (2f * r) + br) - (tl + (2f * l) + bl);
                gy[i] = (bl + (2f * b) + br) - (tl + (2f * t) + tr);
            }
        }
    }

    private static float At(float[] d, int w, int h, int x, int y)
        => d[(Math.Clamp(y, 0, h - 1) * w) + Math.Clamp(x, 0, w - 1)];

    //Bilinear sampling of a row-major grid laid over a rectangle, between cell centres, clamped to
    //  the edge cells
    internal static float Bilinear(float[] data, int width, int height, RectangleF destination, float x, float y)
    {
        Axis(x, destination.X, destination.Width, width, out int i0, out int i1, out float fx);
        Axis(y, destination.Y, destination.Height, height, out int j0, out int j1, out float fy);
        float top = data[(j0 * width) + i0] + ((data[(j0 * width) + i1] - data[(j0 * width) + i0]) * fx);
        float bottom = data[(j1 * width) + i0] + ((data[(j1 * width) + i1] - data[(j1 * width) + i0]) * fx);
        return top + ((bottom - top) * fy);
    }

    //The two cells either side of a coordinate along one axis and the weight of the second,
    //  clamped to the grid (NaN reads the first cell)
    internal static void Axis(float v, float origin, float extent, int count, out int first, out int second, out float weight)
    {
        int last = Math.Max(count - 1, 0);
        float p = (((v - origin) / extent) * count) - 0.5f;
        if (!(p > 0f))
        {
            first = second = 0;
            weight = 0f;
            return;
        }
        if (p >= last)
        {
            first = second = last;
            weight = 0f;
            return;
        }
        float floor = MathF.Floor(p);
        first = (int)floor;
        second = Math.Min(first + 1, last);
        weight = p - first;
    }
}
