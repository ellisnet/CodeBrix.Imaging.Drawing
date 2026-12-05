using System;

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// The render-time LOOK the content is drawn under (<see cref="SessionRenderOptions.Paint"/> and
/// <see cref="SessionRenderOptions.Effects"/>), named for the drawing thread while a renderer draws a
/// layer's elements (<see cref="Enter"/>). Shapes, the element painter and the fill paint ask
/// <see cref="Current"/>; inside a mask's coverage (<see cref="EnterCoverage"/>) there is no look,
/// so a mask keeps its shape in every look. Nothing outside a look render ever sees one, so the
/// authored drawing code is untouched.
/// </summary>
internal sealed class SceneLook
{
    [ThreadStatic] private static SceneLook t_look;
    [ThreadStatic] private static int t_coverageDepth;

    internal SceneLook(SessionPaint paint, bool effects)
    {
        Paint = paint ?? SessionPaint.AsAuthored;
        Effects = effects;
    }

    internal SessionPaint Paint { get; }

    internal bool Effects { get; }

    //True when shapes are painted differently from how they were authored
    internal bool ChangesPaint => Paint.Kind != SessionPaintKind.AsAuthored;

    //The look the current draw is under; null outside a look render and inside a mask's coverage
    internal static SceneLook Current => t_coverageDepth > 0 ? null : t_look;

    //True when the current draw repaints shapes (line or flat)
    internal static bool PaintsDifferently => Current?.ChangesPaint == true;

    //True when the current draw leaves elements' effects out
    internal static bool EffectsOff => Current != null && !Current.Effects;

    //The look for a layer of a render with these options: null when the layer is drawn as
    //  authored (no options, no look, or the layer is one of the exceptions)
    internal static SceneLook ForLayer(SessionRenderOptions options, string layerName)
    {
        if (options == null || !options.HasLook) { return null; }
        foreach (string name in options.AuthoredLayers)
        {
            if (String.Equals(name, layerName, StringComparison.Ordinal)) { return null; }
        }
        return new SceneLook(options.Paint, options.Effects);
    }

    //Names the look for the draws made on this thread until the scope is disposed (null: none)
    internal static Scope Enter(SceneLook look)
    {
        var scope = new Scope(t_look, t_coverageDepth);
        t_look = look;
        t_coverageDepth = 0;
        return scope;
    }

    //Marks the draws until the scope is disposed as a mask's coverage: no look applies there
    internal static Scope EnterCoverage()
    {
        var scope = new Scope(t_look, t_coverageDepth);
        t_coverageDepth++;
        return scope;
    }

    internal readonly struct Scope : IDisposable
    {
        private readonly SceneLook _look;
        private readonly int _coverageDepth;

        internal Scope(SceneLook look, int coverageDepth)
        {
            _look = look;
            _coverageDepth = coverageDepth;
        }

        public void Dispose()
        {
            t_look = _look;
            t_coverageDepth = _coverageDepth;
        }
    }
}
