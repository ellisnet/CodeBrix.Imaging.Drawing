using System;
using System.Collections.Generic;

namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// A Lottie document evaluated for one frame: the drawing primitives in drawing order
/// (<see cref="Commands"/>). Computed by shared managed code, so both packages give the same list,
/// value for value. Immutable.
/// </summary>
public sealed class LottieDrawList
{
    internal LottieDrawList(IReadOnlyList<LottieDrawCommand> commands, double frame, int foldedGroups, int unsupported)
    {
        Commands = commands ?? Array.Empty<LottieDrawCommand>();
        Frame = frame;
        FoldedGroups = foldedGroups;
        Unsupported = unsupported;
    }

    /// <summary>The commands in drawing order.</summary>
    public IReadOnlyList<LottieDrawCommand> Commands { get; }

    /// <summary>The Lottie frame number the list was evaluated at.</summary>
    public double Frame { get; }

    /// <summary>How many groups that held a single draw were folded into that draw (their opacity multiplied in, their area kept as a clip only when the draw could reach outside it).</summary>
    public int FoldedGroups { get; }

    /// <summary>How many group, clip or draw calls of the evaluation could not be represented (none are known; counted so that none is dropped silently).</summary>
    public int Unsupported { get; }

    /// <summary>The number of fills, strokes and images.</summary>
    public int DrawCount
    {
        get
        {
            int n = 0;
            foreach (LottieDrawCommand c in Commands) { if (c.IsDraw) { n++; } }
            return n;
        }
    }

    /// <summary>The number of groups.</summary>
    public int GroupCount => Count(LottieDrawCommandKind.PushGroup);

    /// <summary>The number of clips.</summary>
    public int ClipCount => Count(LottieDrawCommandKind.PushClip);

    /// <summary>The deepest nesting of groups and clips.</summary>
    public int MaxDepth
    {
        get
        {
            int depth = 0;
            int max = 0;
            foreach (LottieDrawCommand c in Commands)
            {
                if (c.Kind == LottieDrawCommandKind.PushGroup || c.Kind == LottieDrawCommandKind.PushClip)
                {
                    depth++;
                    max = Math.Max(max, depth);
                }
                else if (c.Kind == LottieDrawCommandKind.Pop)
                {
                    depth = Math.Max(0, depth - 1);
                }
            }
            return max;
        }
    }

    private int Count(LottieDrawCommandKind kind)
    {
        int n = 0;
        foreach (LottieDrawCommand c in Commands) { if (c.Kind == kind) { n++; } }
        return n;
    }
}
