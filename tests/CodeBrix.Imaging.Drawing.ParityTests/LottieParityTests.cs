extern alias noskia;
extern alias skia;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Text;
using CodeBrix.Imaging;
using CodeBrix.Imaging.Drawing.TestSupport;
using CodeBrix.Imaging.Formats.Png;
using CodeBrix.Imaging.PixelFormats;
using SilverAssertions;
#if GRAPHICSCORE
using CodeBrix.GraphicsCore.Skia;
#else
using SkiaSharp;
#endif
using Xunit;
using NCanvas = noskia::CodeBrix.Imaging.Drawing.NoSkia;
using NImages = noskia::CodeBrix.Imaging.Drawing.Images;
using NL = noskia::CodeBrix.Imaging.Drawing.Lottie;
using NP = noskia::CodeBrix.Imaging.Drawing.Paths;
using NRoot = noskia::CodeBrix.Imaging.Drawing;
using NSession = noskia::CodeBrix.Imaging.Drawing.DrawingSession;
using NSessionOptions = noskia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;
using SImages = skia::CodeBrix.Imaging.Drawing.Images;
using SL = skia::CodeBrix.Imaging.Drawing.Lottie;
using SP = skia::CodeBrix.Imaging.Drawing.Paths;
using SRoot = skia::CodeBrix.Imaging.Drawing;
using SSession = skia::CodeBrix.Imaging.Drawing.DrawingSession;
using SSessionOptions = skia::CodeBrix.Imaging.Drawing.DrawingSessionOptions;

namespace CodeBrix.Imaging.Drawing.ParityTests;

/// <summary>
/// Parity for Lottie animations. What the shared managed code COMPUTES - the draw list of a document
/// at a frame (every command, transform, path, paint, stroke, opacity and image placement), the
/// frames play options choose, markers' session times and the reports - is compared EXACTLY across
/// the two assemblies (round-trip text of every number). What the element DRAWS goes through each
/// backend's canvas and matches within the image tolerance, as authored and under the looks.
/// </summary>
public class LottieParityTests
{
    private static readonly string Assets = Path.GetFullPath(Path.Combine(SvgTestAssets.AssetsDirectory, "..", "LottieAssets"));
    private static readonly Size Frame = new Size(240, 240);

    private static readonly string[] Documents =
    {
        "basics", "masks-mattes", "not-drawn", "repeater", "solid-image", "features-transforms", "features-shapes",
        "features-gradients", "features-trim-repeater", "features-masks-mattes", "features-keyframes-image",
    };

    private static string Json(string name) => File.ReadAllText(Path.Combine(Assets, name + ".json"));

    //Every public property of a draw-list object as round-trip text, recursively (paths as SVG path data)
    private static void Describe(object value, StringBuilder text)
    {
        switch (value)
        {
            case null:
                text.Append("null");
                return;
            case float f:
                text.Append(f.ToString("R", CultureInfo.InvariantCulture));
                return;
            case double d:
                text.Append(d.ToString("R", CultureInfo.InvariantCulture));
                return;
            case string s:
                text.Append('"').Append(s).Append('"');
                return;
            case Matrix3x2 m:
                text.Append('[');
                foreach (float c in new[] { m.M11, m.M12, m.M21, m.M22, m.M31, m.M32 }) { Describe(c, text); text.Append(','); }
                text.Append(']');
                return;
            case Color c:
                text.Append(c.ToHex());
                return;
            case Enum or bool or int:
                text.Append(value);
                return;
            case RectangleF r:
                text.Append('(');
                Describe(r.X, text); text.Append(','); Describe(r.Y, text); text.Append(','); Describe(r.Width, text); text.Append(','); Describe(r.Height, text);
                text.Append(')');
                return;
            case PointF p:
                text.Append('(');
                Describe(p.X, text); text.Append(','); Describe(p.Y, text);
                text.Append(')');
                return;
            case SizeF z:
                text.Append('(');
                Describe(z.Width, text); text.Append(','); Describe(z.Height, text);
                text.Append(')');
                return;
            case IEnumerable list:
                text.Append('{');
                foreach (object item in list) { Describe(item, text); text.Append(';'); }
                text.Append('}');
                return;
        }
        Type type = value.GetType();
        MethodInfo svg = type.GetMethod("ToSvgPathData", Type.EmptyTypes);
        if (svg != null)
        {
            text.Append(type.GetProperty("FillRule").GetValue(value)).Append('|').Append(svg.Invoke(value, null));
            return;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
        {
            Describe(type.GetProperty("Value").GetValue(value), text);
            return;
        }
        text.Append(type.Name).Append('<');
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance).OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (property.GetIndexParameters().Length > 0) { continue; }
            text.Append(property.Name).Append('=');
            Describe(property.GetValue(value), text);
            text.Append(' ');
        }
        text.Append('>');
    }

    private static string Describe(object value)
    {
        var text = new StringBuilder();
        Describe(value, text);
        return text.ToString();
    }

    [Fact]
    public void Draw_lists_are_identical_in_both_flavours()
    {
        foreach (string name in Documents)
        {
            //Arrange
            SL.DrawingLottie skia = SL.DrawingLottie.FromJson(Json(name));
            NL.DrawingLottie noSkia = NL.DrawingLottie.FromJson(Json(name));
            var transform = Matrix3x2.CreateRotation(0.3f) * Matrix3x2.CreateScale(1.7f, 1.3f) * Matrix3x2.CreateTranslation(12.5f, -3f);

            foreach (double frame in new[] { 0d, 3.25d, 12d, 29.9d, 37.5d })
            {
                foreach (bool fold in new[] { true, false })
                {
                    //Act
                    string s = Describe(skia.GetDrawList(frame, transform, 0.8f, fold));
                    string n = Describe(noSkia.GetDrawList(frame, transform, 0.8f, fold));

                    //Assert
                    s.Should().Be(n, $"{name} at frame {frame} (fold {fold})");
                }
            }
        }
    }

    [Fact]
    public void Reports_frames_ranges_and_marker_times_are_identical_in_both_flavours()
    {
        foreach (string name in Documents)
        {
            //Arrange
            SL.DrawingLottie skia = SL.DrawingLottie.FromJson(Json(name));
            NL.DrawingLottie noSkia = NL.DrawingLottie.FromJson(Json(name));

            //Act + Assert
            skia.GetReport().Should().Equal(noSkia.GetReport());
            Describe(skia.Markers).Should().Be(Describe(noSkia.Markers));
            Describe(skia.Images).Should().Be(Describe(noSkia.Images));
            foreach (SL.LottiePlayback playback in Enum.GetValues<SL.LottiePlayback>())
            {
                var so = new SL.LottiePlayOptions { Playback = playback, Speed = 0.75, BeginTime = 0.4, StartOffset = 0.3 };
                var no = new NL.LottiePlayOptions { Playback = (NL.LottiePlayback)playback, Speed = 0.75, BeginTime = 0.4, StartOffset = 0.3 };
                var sShape = new SL.DrawingLottieShape(skia, new RectangleF(5f, 7f, 300f, 200f), SL.DrawingLottieAspect.Slice, so);
                var nShape = new NL.DrawingLottieShape(noSkia, new RectangleF(5f, 7f, 300f, 200f), NL.DrawingLottieAspect.Slice, no);
                foreach (double t in new[] { -1d, 0d, 0.77d, 3.1d, 17.25d })
                {
                    sShape.GetFrameAt(t).Should().Be(nShape.GetFrameAt(t));
                    sShape.IsFinished(t).Should().Be(nShape.IsFinished(t));
                    Describe(sShape.GetDrawList(t)).Should().Be(Describe(nShape.GetDrawList(t)));
                }
                Describe(sShape.GetMarkerTimes()).Should().Be(Describe(nShape.GetMarkerTimes()));
                Describe(sShape.ContentBounds).Should().Be(Describe(nShape.ContentBounds));
            }
        }
    }

    private static byte[] CheckerRgba()
    {
        var rgba = new byte[64 * 48 * 4];
        for (int y = 0; y < 48; y++)
        {
            for (int x = 0; x < 64; x++)
            {
                int i = ((y * 64) + x) * 4;
                bool check = ((x / 8) + (y / 8)) % 2 == 0;
                rgba[i] = (byte)(check ? 60 : 200);
                rgba[i + 1] = (byte)(check ? 120 : 210);
                rgba[i + 2] = (byte)(check ? 200 : 230);
                rgba[i + 3] = 255;
            }
        }
        return rgba;
    }

    private static byte[] RawToPng(byte[] rgba)
    {
        using Image<Rgba32> image = Image.LoadPixelData<Rgba32>(rgba, Frame.Width, Frame.Height, PngFormat.Instance);
        using var stream = new MemoryStream();
        image.Save(stream, new PngEncoder());
        return stream.ToArray();
    }

    private static byte[] DrawSkia(string name, double time, SRoot.SessionRenderOptions options, bool background)
    {
        using var session = new SSession(new SSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = background ? Color.White : Color.Transparent });
        session.AddLayer("Lottie", Color.White);
        SL.DrawingLottieShape shape = SL.DrawingLottieSessionExtensions.DrawLottie(session, SL.DrawingLottie.FromJson(Json(name)), new RectangleF(0f, 0f, 240f, 240f));
        using SImages.ImageSource picture = SImages.ImageSource.FromRgba(CheckerRgba(), 64, 48);
        shape.SetImage("photo", picture);
        shape.SetImage("picture", picture);
        session.Time = time;
        if (options == null) { return session.ExportPng(Frame, background); }
        var info = new SKImageInfo(Frame.Width, Frame.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(bitmap)) { session.Render(canvas, info, options); }
        return RawToPng(bitmap.Bytes);
    }

    private static byte[] DrawNoSkia(string name, double time, NRoot.SessionRenderOptions options, bool background)
    {
        using var session = new NSession(new NSessionOptions { CalibrationSize = Frame, LayerOpacity = 255, BackgroundFillColor = background ? Color.White : Color.Transparent });
        session.AddLayer("Lottie", Color.White);
        NL.DrawingLottieShape shape = NL.DrawingLottieSessionExtensions.DrawLottie(session, NL.DrawingLottie.FromJson(Json(name)), new RectangleF(0f, 0f, 240f, 240f));
        using NImages.ImageSource picture = NImages.ImageSource.FromRgba(CheckerRgba(), 64, 48);
        shape.SetImage("photo", picture);
        shape.SetImage("picture", picture);
        session.Time = time;
        if (options == null) { return session.ExportPng(Frame, background); }
        var info = new NCanvas.DrawingImageInfo(Frame.Width, Frame.Height, NCanvas.DrawingColorType.Rgba8888, NCanvas.DrawingAlphaType.Premul);
        using var bitmap = new NCanvas.DrawingBitmap(info);
        using (var canvas = new NCanvas.DrawingCanvas(bitmap)) { session.Render(canvas, info, options); }
        return RawToPng(bitmap.Bytes);
    }

    /// <summary>The documents and session times drawn, as xUnit theory data.</summary>
    public static IEnumerable<object[]> Drawings()
    {
        foreach (string name in Documents)
        {
            foreach (double t in new[] { 0.2d, 1.1d })
            {
                yield return new object[] { name, t };
            }
        }
    }

    [Theory]
    [MemberData(nameof(Drawings))]
    public void Every_document_draws_alike_in_both_flavours(string name, double time)
    {
        //Act + Assert - over a background and over transparency
        ImageComparison.AssertSimilar(DrawSkia(name, time, null, true), DrawNoSkia(name, time, null, true), $"Lottie '{name}' at {time} s over white");
        ImageComparison.AssertSimilar(DrawSkia(name, time, null, false), DrawNoSkia(name, time, null, false), $"Lottie '{name}' at {time} s over transparency");
    }

    [Theory]
    [InlineData("features-masks-mattes")]
    [InlineData("features-gradients")]
    [InlineData("features-keyframes-image")]
    public void Every_look_draws_alike_in_both_flavours(string name)
    {
        //Arrange
        var sLine = new SRoot.SessionRenderOptions { Paint = SRoot.SessionPaint.Line(new SRoot.LinePaint(new SP.PathStrokeStyle(1.5f), Color.Black, Color.FromRgb(250, 248, 240))) };
        var nLine = new NRoot.SessionRenderOptions { Paint = NRoot.SessionPaint.Line(new NRoot.LinePaint(new NP.PathStrokeStyle(1.5f), Color.Black, Color.FromRgb(250, 248, 240))) };
        var sFlat = new SRoot.SessionRenderOptions { Paint = SRoot.SessionPaint.Flat };
        var nFlat = new NRoot.SessionRenderOptions { Paint = NRoot.SessionPaint.Flat };

        //Act + Assert
        ImageComparison.AssertSimilar(DrawSkia(name, 0.5d, sLine, true), DrawNoSkia(name, 0.5d, nLine, true), $"Lottie '{name}' in a line look");
        ImageComparison.AssertSimilar(DrawSkia(name, 0.5d, sFlat, true), DrawNoSkia(name, 0.5d, nFlat, true), $"Lottie '{name}' in a flat look");
    }
}
