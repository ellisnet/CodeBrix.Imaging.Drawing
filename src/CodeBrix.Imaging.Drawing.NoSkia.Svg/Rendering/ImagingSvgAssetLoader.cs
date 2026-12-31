using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;
using CodeBrix.Imaging.Drawing.NoSkia.Svg.ShimSkiaSharp;
using CodeBrix.Imaging.Fonts;
using CodeBrix.Imaging.Fonts.Unicode;

#if NOSKIA
namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Rendering;
#else
namespace CodeBrix.Imaging.Drawing.Svg.Rendering;
#endif

// <summary>
// A fully managed <see cref="ISvgAssetLoader"/> implementation backed by the CodeBrix.Imaging
// font and image machinery (no SkiaSharp, no HarfBuzz, no native code). Text measurement,
// font metrics, and text-to-path conversion are performed against fonts registered in a
// <see cref="SvgFontRegistry"/>; when a requested family is not registered the first
// registered font is used as a fallback, and when no fonts are registered at all every text
// operation returns safe defaults (zero metrics and empty paths) instead of throwing.
// </summary>
internal sealed class ImagingSvgAssetLoader : ISvgAssetLoader, ISvgExternalResourceOptions
{
    private readonly SvgFontRegistry _fontRegistry;

    // <summary>
    // Initializes a new instance of the <see cref="ImagingSvgAssetLoader"/> class.
    // </summary>
    // <param name="fontRegistry">The registry supplying the fonts used for text operations.</param>
    public ImagingSvgAssetLoader(SvgFontRegistry fontRegistry)
    {
        _fontRegistry = fontRegistry ?? throw new ArgumentNullException(nameof(fontRegistry));
    }

    // <summary>Gets the registry supplying the fonts used for text operations.</summary>
    public SvgFontRegistry FontRegistry => _fontRegistry;

    // <summary>
    // Gets or sets a value indicating whether SVG fonts (fonts defined via SVG
    // <c>&lt;font&gt;</c> elements) are enabled. Defaults to <c>true</c>.
    // </summary>
    public bool EnableSvgFonts { get; set; } = true;

    // <summary>
    // Gets or sets a value indicating whether what a document links to outside itself is
    // fetched. Defaults to <c>true</c>.
    // </summary>
    public bool EnableExternalResources { get; set; } = true;

    // <inheritdoc />
    public SKImage LoadImage(Stream stream)
    {
        if (stream is null)
        {
            throw new ArgumentNullException(nameof(stream));
        }

        var data = SKImage.FromStream(stream);
        float width = 0f;
        float height = 0f;
        try
        {
            using var memoryStream = new MemoryStream(data, writable: false);
            var info = Image.Identify(memoryStream);
            if (info is { })
            {
                width = info.Width;
                height = info.Height;
            }
        }
        catch (Exception)
        {
            // Undecodable image data: keep the raw bytes but report zero dimensions.
        }

        return new SKImage { Data = data, Width = width, Height = height };
    }

    // <inheritdoc />
    public List<TypefaceSpan> FindTypefaces(string text, SKPaint paintPreferredTypeface)
    {
        var ret = new List<TypefaceSpan>();

        if (string.IsNullOrEmpty(text))
        {
            return ret;
        }

        var preferredTypeface = paintPreferredTypeface?.Typeface;
        var weight = preferredTypeface?.FontWeight ?? SKFontStyleWeight.Normal;
        var width = preferredTypeface?.FontWidth ?? SKFontStyleWidth.Normal;
        var slant = preferredTypeface?.FontSlant ?? SKFontStyleSlant.Upright;
        var textSize = paintPreferredTypeface?.TextSize ?? 0f;

        // The family the run asks for (or the first registered font's), then every registered
        // family in registration order, are searched for each character: the face of each is the
        // one the run's weight, width and slope choose
        var preferredFamily = _fontRegistry.ResolveFamilyName(preferredTypeface?.FamilyName);
        if (preferredFamily is null)
        {
            // No fonts registered at all: return a single span covering everything so the
            // caller can still lay the text out with the paint it already has.
            ret.Add(new TypefaceSpan(text, 0f, preferredTypeface));
            return ret;
        }

        var allFamilies = _fontRegistry.GetFamilyNamesInOrder();
        var coverageCache = new Dictionary<string, CodeBrix.Imaging.Fonts.FontMetrics>(StringComparer.OrdinalIgnoreCase);

        CodeBrix.Imaging.Fonts.FontMetrics GetMetrics(string family)
        {
            if (!coverageCache.TryGetValue(family, out var metrics))
            {
                metrics = CreateFont(family, weight, width, slant, 1f, false).FontMetrics;
                coverageCache[family] = metrics;
            }

            return metrics;
        }

        bool MatchCharacter(int codepoint, out string matched)
        {
            if (CanRenderCodepoint(GetMetrics(preferredFamily), codepoint))
            {
                matched = preferredFamily;
                return true;
            }

            foreach (var family in allFamilies)
            {
                if (CanRenderCodepoint(GetMetrics(family), codepoint))
                {
                    matched = family;
                    return true;
                }
            }

            matched = null;
            return false;
        }

        var currentHasFamily = false;
        string currentFamily = null;
        var currentTypefaceStartIndex = 0;
        var i = 0;

        void YieldCurrentTypefaceText()
        {
            var currentTypefaceText = text.Substring(currentTypefaceStartIndex, i - currentTypefaceStartIndex);
            var advanceFamily = currentHasFamily ? currentFamily : preferredFamily;
            var advance = MeasureAdvance(currentTypefaceText, CreateFont(advanceFamily, weight, width, slant, textSize, true), textSize);
            var typeface = currentHasFamily
                ? SKTypeface.FromFamilyName(currentFamily, weight, width, slant)
                : null;
            ret.Add(new TypefaceSpan(currentTypefaceText, advance, typeface));
        }

        for (; i < text.Length; i++)
        {
            // A joiner in front is in the font of the letter after it.
            var letterIndex = i;
            while (i == 0 && letterIndex + 1 < text.Length && IsInvisibleJoiner(text[letterIndex]))
            {
                letterIndex++;
            }

            var hasMatch = MatchCharacter(char.ConvertToUtf32(text, letterIndex), out var matchedFamily);
            if (i > 0 && currentHasFamily && !char.IsWhiteSpace(text, i) && ExtendsPreviousCharacter(text, i) &&
                (IsInvisibleJoiner(text[i]) || CanRenderCodepoint(GetMetrics(currentFamily), char.ConvertToUtf32(text, i))))
            {
                // A mark, a joiner and what it joins stay in the font of the letter they belong to.
                hasMatch = true;
                matchedFamily = currentFamily;
            }
            else if (currentHasFamily && char.IsWhiteSpace(text, i))
            {
                // Keep whitespace in the active span so the run stays attached to the
                // surrounding text instead of splitting on a font fallback for spaces.
                hasMatch = true;
                matchedFamily = currentFamily;
            }

            if (i == 0)
            {
                currentHasFamily = hasMatch;
                currentFamily = matchedFamily;
            }
            else if (currentHasFamily != hasMatch ||
                     (currentHasFamily && hasMatch &&
                      !string.Equals(currentFamily, matchedFamily, StringComparison.OrdinalIgnoreCase)))
            {
                YieldCurrentTypefaceText();

                currentTypefaceStartIndex = i;
                currentHasFamily = hasMatch;
                currentFamily = matchedFamily;
            }

            if (char.IsHighSurrogate(text[i]))
            {
                i++;
            }
        }

        YieldCurrentTypefaceText();

        return ret;
    }

    private static bool ExtendsPreviousCharacter(string text, int index)
    {
        return IsInvisibleJoiner(text[index]) ||
               text[index - 1] == '\u200D' ||
               System.Globalization.CharUnicodeInfo.GetUnicodeCategory(text, index) is
                   System.Globalization.UnicodeCategory.NonSpacingMark or
                   System.Globalization.UnicodeCategory.SpacingCombiningMark or
                   System.Globalization.UnicodeCategory.EnclosingMark;
    }

    // The zero width joiner and non-joiner and the variation selectors draw nothing themselves.
    private static bool IsInvisibleJoiner(char value) => value is '\u200C' or '\u200D' or >= '\uFE00' and <= '\uFE0F';

    // <inheritdoc />
    public SKFontMetrics GetFontMetrics(SKPaint paint)
    {
        var font = ResolveFont(paint);
        if (font is null)
        {
            return default;
        }

        var metrics = font.FontMetrics;
        var scale = font.Size / metrics.UnitsPerEm;
        var ascent = -(metrics.Ascender * scale);
        var descent = Math.Abs(metrics.Descender) * scale;
        return new SKFontMetrics
        {
            Top = ascent,
            Ascent = ascent,
            Descent = descent,
            Bottom = descent,
            Leading = metrics.LineGap * scale,
            // The font tables express the underline position with negative values below the
            // baseline and the strikeout position with positive values above it; the Skia
            // convention this shim mirrors is the opposite sign in both cases.
            UnderlinePosition = -(metrics.UnderlinePosition * scale),
            UnderlineThickness = metrics.UnderlineThickness * scale,
            StrikeoutPosition = -(metrics.StrikeoutPosition * scale),
            StrikeoutThickness = metrics.StrikeoutSize * scale
        };
    }

    // <inheritdoc />
    public float MeasureText(string text, SKPaint paint, ref SKRect bounds)
    {
        bounds = default;

        var font = ResolveFont(paint);
        if (font is null || string.IsNullOrEmpty(text))
        {
            return 0f;
        }

        var options = CreateTextOptions(font);
        var advance = MeasureAdvance(text, options);
        var ink = TextMeasurer.MeasureBounds(text, options);

        // MeasureBounds reports coordinates from the top-left of the layout box; convert to
        // Skia semantics where the text origin sits on the baseline (top is typically negative).
        var ascent = font.FontMetrics.Ascender * font.Size / font.FontMetrics.UnitsPerEm;
        bounds = new SKRect(ink.Left, ink.Top - ascent, ink.Right, ink.Bottom - ascent);

        return advance;
    }

    // <inheritdoc />
    public SKPath GetTextPath(string text, SKPaint paint, float x, float y)
    {
        var path = new SKPath();

        var font = ResolveFont(paint);
        if (font is null || string.IsNullOrEmpty(text))
        {
            return path;
        }

        var options = CreateTextOptions(font);

        var alignedX = x;
        var textAlign = paint?.TextAlign ?? SKTextAlign.Left;
        if (textAlign != SKTextAlign.Left)
        {
            var advance = MeasureAdvance(text, options);
            alignedX = textAlign == SKTextAlign.Center ? x - advance / 2f : x - advance;
        }

        // The layout origin is the top-left of the text box; offset it upward by the ascent so
        // that the requested Y coordinate lands on the text baseline (Skia semantics).
        var ascent = font.FontMetrics.Ascender * font.Size / font.FontMetrics.UnitsPerEm;
        options.Origin = new Vector2(alignedX, y - ascent);

        TextRenderer.RenderTextTo(new PathGlyphRenderer(path), text, options);

        return path;
    }

    private static TextOptions CreateTextOptions(Font font)
    {
        // At 72 DPI one point equals one pixel, so the paint's TextSize maps 1:1 to user units.
        return new TextOptions(font)
        {
            Dpi = 72f
        };
    }

    private Font ResolveFont(SKPaint paint)
    {
        if (paint is null || paint.TextSize <= 0f)
        {
            return null;
        }

        var typeface = paint.Typeface;
        return CreateFont(
            typeface?.FamilyName,
            typeface?.FontWeight ?? SKFontStyleWeight.Normal,
            typeface?.FontWidth ?? SKFontStyleWidth.Normal,
            typeface?.FontSlant ?? SKFontStyleSlant.Upright,
            paint.TextSize,
            true);
    }

    // The face the registry's CSS matching chooses for a family at the typeface's weight, width
    // and slant (at the instance a variable face is asked for unless withInstance is false)
    private Font CreateFont(string familyName, SKFontStyleWeight weight, SKFontStyleWidth width, SKFontStyleSlant slant, float size, bool withInstance)
    {
        var slope = slant switch
        {
            SKFontStyleSlant.Italic => SvgFontSlope.Italic,
            SKFontStyleSlant.Oblique => SvgFontSlope.Oblique,
            _ => SvgFontSlope.Normal,
        };
        var cssWeight = weight == SKFontStyleWeight.Invisible ? 400f : Math.Clamp((float)(int)weight, 1f, 1000f);
        return _fontRegistry.CreateFont(familyName, cssWeight, StretchPercent(width), slope, size, withInstance);
    }

    // The CSS font-stretch percentage of a width class
    private static float StretchPercent(SKFontStyleWidth width) => width switch
    {
        SKFontStyleWidth.UltraCondensed => 50f,
        SKFontStyleWidth.ExtraCondensed => 62.5f,
        SKFontStyleWidth.Condensed => 75f,
        SKFontStyleWidth.SemiCondensed => 87.5f,
        SKFontStyleWidth.SemiExpanded => 112.5f,
        SKFontStyleWidth.Expanded => 125f,
        SKFontStyleWidth.ExtraExpanded => 150f,
        SKFontStyleWidth.UltraExpanded => 200f,
        _ => 100f,
    };

    private static float MeasureAdvance(string text, Font font, float textSize)
    {
        if (string.IsNullOrEmpty(text) || textSize <= 0f || font is null)
        {
            return 0f;
        }

        var options = CreateTextOptions(font);
        return MeasureAdvance(text, options);
    }

    // The width the pen moves by. TextMeasurer.Measure rounds up to whole units, and the scene compiler takes the
    // kerning of a pair from the difference of two widths, so the advances are added up here. Joiners draw nothing
    // and have no width.
    private static float MeasureAdvance(string text, TextOptions options)
    {
        var advance = 0f;
        foreach (var glyph in TextShaper.ShapeText(text, options))
        {
            var index = glyph.StringIndex;
            if (index < 0 || index >= text.Length || !IsInvisibleJoiner(text[index]))
            {
                advance += glyph.AdvanceX;
            }
        }

        return advance;
    }

    private static bool CanRenderCodepoint(CodeBrix.Imaging.Fonts.FontMetrics metrics, int codepoint)
    {
        foreach (var glyphMetrics in metrics.GetGlyphMetrics(new CodePoint(codepoint), ColorFontSupport.None))
        {
            return glyphMetrics.GlyphType != GlyphType.Fallback;
        }

        return false;
    }

    // <summary>
    // An <see cref="IGlyphRenderer"/> that records glyph outlines into a shim
    // <see cref="SKPath"/> as move/line/quad/cubic/close commands.
    // </summary>
    private sealed class PathGlyphRenderer : IGlyphRenderer
    {
        private readonly SKPath _path;

        public PathGlyphRenderer(SKPath path)
        {
            _path = path;
        }

        public void BeginText(FontRectangle bounds)
        {
        }

        public bool BeginGlyph(FontRectangle bounds, GlyphRendererParameters parameters)
        {
            return true;
        }

        public void BeginFigure()
        {
        }

        public void MoveTo(Vector2 point)
        {
            _path.MoveTo(point.X, point.Y);
        }

        public void LineTo(Vector2 point)
        {
            _path.LineTo(point.X, point.Y);
        }

        public void QuadraticBezierTo(Vector2 secondControlPoint, Vector2 point)
        {
            _path.QuadTo(secondControlPoint.X, secondControlPoint.Y, point.X, point.Y);
        }

        public void CubicBezierTo(Vector2 secondControlPoint, Vector2 thirdControlPoint, Vector2 point)
        {
            _path.CubicTo(
                secondControlPoint.X, secondControlPoint.Y,
                thirdControlPoint.X, thirdControlPoint.Y,
                point.X, point.Y);
        }

        public void EndFigure()
        {
            _path.Close();
        }

        public void EndGlyph()
        {
        }

        public void EndText()
        {
        }
    }
}
