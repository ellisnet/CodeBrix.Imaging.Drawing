namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// One drawing primitive of a <see cref="LottieDrawList"/>, in DRAWING order, each with its final
/// transform (the path's own coordinates to the list's output units): <see cref="LottieGroupCommand"/>,
/// <see cref="LottieClipCommand"/>, <see cref="LottieFillCommand"/>, <see cref="LottieStrokeCommand"/>,
/// <see cref="LottieImageCommand"/> and <see cref="LottiePopCommand"/>. Every group and clip is closed
/// by a pop. Plain data: an application may draw a list with its own code. Immutable.
/// </summary>
public abstract class LottieDrawCommand
{
    private protected LottieDrawCommand()
    {
    }

    /// <summary>Which command this is.</summary>
    public abstract LottieDrawCommandKind Kind { get; }

    /// <summary>True for a fill, a stroke or an image.</summary>
    public bool IsDraw => Kind == LottieDrawCommandKind.Fill || Kind == LottieDrawCommandKind.Stroke || Kind == LottieDrawCommandKind.Image;
}
