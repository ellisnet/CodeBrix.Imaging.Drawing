using System;
using CodeBrix.Imaging.Drawing.Animation;
using CodeBrix.Imaging.Drawing.Planes;

namespace CodeBrix.Imaging.Drawing.Rendering;

/// <summary>
/// A transition between two layers of a renderer (<c>DrawingSession.SetLayerTransition</c>): the
/// layer names, the transition and its fraction - a fixed number, a function of the render time or
/// a float track. Slides and pushes move the layers by whole device pixels at composite time; the
/// other kinds are a pass over the INCOMING layer's bitmap (<see cref="LayerFrame"/>).
/// </summary>
internal sealed class LayerTransitionState
{
    private readonly float _fraction;
    private readonly Func<double, float> _fractionAt;

    internal LayerTransitionState(string outgoing, string incoming, DrawingTransition transition, float fraction, Func<double, float> fractionAt)
    {
        Outgoing = outgoing;
        Incoming = incoming;
        Transition = transition;
        _fraction = fraction;
        _fractionAt = fractionAt;
    }

    internal static LayerTransitionState FromTrack(string outgoing, string incoming, DrawingTransition transition, KeyframeTrack<float> track)
        => new LayerTransitionState(outgoing, incoming, transition, 0f, t => track.Evaluate(t));

    internal string Outgoing { get; }

    internal string Incoming { get; }

    internal DrawingTransition Transition { get; }

    //The fraction at a render time, clamped to 0..1 (a function's NaN counts as 0)
    internal float FractionAt(double time)
    {
        float f = _fractionAt == null ? _fraction : _fractionAt(time);
        if (float.IsNaN(f)) { return 0f; }
        return f < 0f ? 0f : (f > 1f ? 1f : f);
    }

    //True for the kinds drawn as a pass over the incoming layer
    internal bool IsPass
        => Transition.Kind == DrawingTransitionKind.Dissolve || Transition.Kind == DrawingTransitionKind.Wipe
            || Transition.Kind == DrawingTransitionKind.AngledWipe || Transition.Kind == DrawingTransitionKind.Iris
            || Transition.Kind == DrawingTransitionKind.FadeThroughColor;

    //True when the layer is the incoming layer of a pass
    internal bool IsPassFor(string layerName) => IsPass && String.Equals(layerName, Incoming, StringComparison.Ordinal);

    //The whole-pixel shift a slide or push gives the layer in a frame of this extent (device
    //  pixels); false when the layer does not move. The offset is floor(fraction x extent + 0.5),
    //  the planes' rule; a slide moves the incoming layer in over the outgoing one, a push moves both
    internal bool TryGetShift(string layerName, float frameWidth, float frameHeight, double time, out float dx, out float dy)
    {
        dx = 0f;
        dy = 0f;
        DrawingTransitionKind kind = Transition.Kind;
        if (kind != DrawingTransitionKind.Slide && kind != DrawingTransitionKind.Push) { return false; }
        bool incoming = String.Equals(layerName, Incoming, StringComparison.Ordinal);
        bool outgoing = String.Equals(layerName, Outgoing, StringComparison.Ordinal);
        if (!incoming && !outgoing) { return false; }
        if (!incoming && kind != DrawingTransitionKind.Push) { return false; }
        DrawingTransitionDirection direction = Transition.Direction;
        bool horizontal = direction == DrawingTransitionDirection.Left || direction == DrawingTransitionDirection.Right;
        double extent = horizontal ? frameWidth : frameHeight;
        double offset = Math.Floor((FractionAt(time) * extent) + 0.5);
        offset = offset < 0.0 ? 0.0 : (offset > extent ? extent : offset);
        bool positive = direction == DrawingTransitionDirection.Right || direction == DrawingTransitionDirection.Down;
        double shift = incoming
            ? (positive ? offset - extent : extent - offset)
            : (positive ? offset : -offset);
        if (horizontal) { dx = (float)shift; }
        else { dy = (float)shift; }
        return true;
    }
}
