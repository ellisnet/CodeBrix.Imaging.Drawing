using System;

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// The time a renderer is drawing its elements at, named for the drawing thread
/// (<see cref="Enter"/>) - a [ThreadStatic] scope like the look and the device raster. Elements
/// whose picture is a function of the session's time (a self-animating SVG document, a Lottie
/// animation) read it in their <c>Draw</c>: drawn by a session's renderer - live, in an export,
/// inside a mask - they show the renderer's time; drawn on a canvas outside a renderer there is
/// no clock (<see cref="TryGetTime"/> is false).
/// </summary>
internal static class RenderClock
{
    [ThreadStatic] private static bool t_hasTime;
    [ThreadStatic] private static double t_time;

    //Names the render time for the draws made on this thread until the scope is disposed
    internal static Scope Enter(double time)
    {
        var scope = new Scope(t_hasTime, t_time);
        t_hasTime = true;
        t_time = time;
        return scope;
    }

    //The render time of the draw in progress on this thread, when a renderer named one
    internal static bool TryGetTime(out double time)
    {
        time = t_time;
        return t_hasTime;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly bool _hadTime;
        private readonly double _time;

        internal Scope(bool hadTime, double time)
        {
            _hadTime = hadTime;
            _time = time;
        }

        public void Dispose()
        {
            t_hasTime = _hadTime;
            t_time = _time;
        }
    }
}
