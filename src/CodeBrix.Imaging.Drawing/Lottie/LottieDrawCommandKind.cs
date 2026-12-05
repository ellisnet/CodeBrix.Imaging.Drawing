namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>The kind of a <see cref="LottieDrawCommand"/>.</summary>
public enum LottieDrawCommandKind
{
    /// <summary>Starts a group (<see cref="LottieGroupCommand"/>).</summary>
    PushGroup = 0,

    /// <summary>Starts a clip (<see cref="LottieClipCommand"/>).</summary>
    PushClip = 1,

    /// <summary>Fills a path (<see cref="LottieFillCommand"/>).</summary>
    Fill = 2,

    /// <summary>Strokes a path (<see cref="LottieStrokeCommand"/>).</summary>
    Stroke = 3,

    /// <summary>Draws an image asset (<see cref="LottieImageCommand"/>).</summary>
    Image = 4,

    /// <summary>Ends the innermost group or clip (<see cref="LottiePopCommand"/>).</summary>
    Pop = 5,
}
