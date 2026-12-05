using System;

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// The HEIGHT RECORD of a layer with a surface finish while it is drawn: a float per device pixel
/// of the layer bitmap into which every stroke set on the layer adds its paint (the stroke
/// rasteriser's height pass: tip height x coverage x load x the stroke's thin-pixel factor), times
/// the element's opacity and the finish's impasto - the reference renderer's fs_stroke_height. The
/// renderer names the sink for the drawing thread (<see cref="Enter"/>); element painting
/// multiplies the opacity in (<see cref="EnterOpacity"/>). Adds happen in element order on the
/// drawing thread, so the record is the same at any thread count.
/// </summary>
internal sealed class HeightSink
{
    [ThreadStatic] private static HeightSink t_sink;
    [ThreadStatic] private static float t_opacity;

    internal HeightSink(int width, int height, float impasto)
    {
        Width = width;
        Height = height;
        Impasto = impasto;
        Heights = new float[width * height];
    }

    internal int Width { get; }

    internal int Height { get; }

    //The finish's thickness scale
    internal float Impasto { get; }

    //Width x height values, row by row
    internal float[] Heights { get; }

    //The sink of the draws on this thread (null: no height pass)
    internal static HeightSink Current => t_sink;

    //The opacity the current element is drawn at (its own and its groups')
    internal static float CurrentOpacity => t_sink == null ? 1f : t_opacity;

    //Names the sink for the draws made on this thread until the scope is disposed
    internal static Scope Enter(HeightSink sink)
    {
        var scope = new Scope(t_sink, t_opacity);
        t_sink = sink;
        t_opacity = 1f;
        return scope;
    }

    //Multiplies an element's opacity into the height pass's opacity until the scope is disposed
    internal static Scope EnterOpacity(float opacity)
    {
        var scope = new Scope(t_sink, t_opacity);
        if (t_sink != null) { t_opacity *= opacity; }
        return scope;
    }

    //Adds a device box of heights (width x height values at left, top) times the opacity and the impasto
    internal void Add(int left, int top, int width, int height, float[] heights)
    {
        float factor = CurrentOpacity * Impasto;
        if (!(factor > 0f)) { return; }
        for (int y = 0; y < height; y++)
        {
            int dy = top + y;
            if (dy < 0 || dy >= Height) { continue; }
            for (int x = 0; x < width; x++)
            {
                int dx = left + x;
                if (dx < 0 || dx >= Width) { continue; }
                float h = heights[(y * width) + x];
                if (h != 0f) { Heights[(dy * Width) + dx] += h * factor; }
            }
        }
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly HeightSink _sink;
        private readonly float _opacity;

        internal Scope(HeightSink sink, float opacity)
        {
            _sink = sink;
            _opacity = opacity;
        }

        public void Dispose()
        {
            t_sink = _sink;
            t_opacity = _opacity;
        }
    }
}
