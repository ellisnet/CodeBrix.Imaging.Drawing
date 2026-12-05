namespace CodeBrix.Imaging.Drawing.Lottie;

/// <summary>
/// One gradient stop: an offset 0..1 and a straight-alpha colour. The alpha carries the stop's own
/// opacity TIMES the opacity of everything above the draw (layers, groups, the fill or stroke),
/// which is multiplied into the gradient.
/// </summary>
/// <param name="Offset">The offset, 0..1.</param>
/// <param name="Color">The colour with its alpha.</param>
public readonly record struct LottieGradientStop(float Offset, Color Color);
