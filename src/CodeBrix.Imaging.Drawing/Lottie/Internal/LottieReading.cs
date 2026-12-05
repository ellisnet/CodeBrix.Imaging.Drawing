using System;
using System.Collections.Generic;
using CodeBrix.Imaging.Drawing.Images;
using CodeBrix.Imaging.Drawing.Lottie.Velato;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//Everything a read document gives besides the composition
internal sealed class LottieReading
{
    public LottieComposition Composition;
    public readonly List<LottieMarker> Markers = new List<LottieMarker>();
    public readonly List<LottieImageAsset> Images = new List<LottieImageAsset>();
    public readonly List<DrawingLottieWarning> Warnings = new List<DrawingLottieWarning>();
    public readonly Dictionary<string, ImageSource> EmbeddedImages = new Dictionary<string, ImageSource>(StringComparer.Ordinal);

    public void Warn(DrawingLottieWarningKind kind, string message)
    {
        var warning = new DrawingLottieWarning(kind, message);
        if (!Warnings.Contains(warning)) { Warnings.Add(warning); }
    }
}
