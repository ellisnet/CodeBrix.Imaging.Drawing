namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>Ends the innermost group or clip.</summary>
public sealed class LottiePopCommand : LottieDrawCommand
{
    private LottiePopCommand()
    {
    }

    /// <summary>The one pop command.</summary>
    public static LottiePopCommand Instance { get; } = new LottiePopCommand();

    /// <inheritdoc />
    public override LottieDrawCommandKind Kind => LottieDrawCommandKind.Pop;
}
