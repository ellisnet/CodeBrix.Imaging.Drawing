using System;
using CodeBrix.Imaging.Drawing.Images;

namespace CodeBrix.Imaging.Drawing.Lottie.Internal;

//Images embedded in a Lottie document as data: URLs (base64 PNG, JPEG ... - whatever
//  CodeBrix.Imaging decodes)
internal static class LottieImageData
{
    //The picture of a data: URL; null when it is not base64 image data that decodes
    public static ImageSource TryDecode(string location)
    {
        if (location == null || !location.StartsWith("data:", StringComparison.Ordinal)) { return null; }
        int comma = location.IndexOf(',');
        if (comma < 0) { return null; }
        string header = location.Substring(5, comma - 5);
        if (!header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) { return null; }
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(location.Substring(comma + 1).Trim());
        }
        catch (FormatException)
        {
            return null;
        }
        try
        {
            return ImageSource.FromEncoded(bytes);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
