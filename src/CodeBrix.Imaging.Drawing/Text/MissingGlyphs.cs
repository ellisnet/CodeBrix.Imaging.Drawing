using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using CodeBrix.Imaging.Fonts;
using CodeBrix.Imaging.Fonts.Unicode;

namespace CodeBrix.Imaging.Drawing.Text;

/// <summary>
/// Which characters a font lacks, and the hollow box drawn for one under
/// <see cref="MissingCharacterMode.ShowTofu"/> when the font's <c>.notdef</c> glyph has no ink.
/// A character is missing when the font's character map has no glyph for it; default-ignorable
/// code points (they draw nothing in any font) and control characters are never missing.
/// </summary>
internal static class MissingGlyphs
{
    //Adds the characters of text[start, start + length) the font lacks, in text order, each with
    //  its index in the text plus indexOffset
    internal static void Find(Font font, string text, int start, int length, int indexOffset, List<MissingCharacter> into)
    {
        int index = start;
        int end = start + length;
        while (index < end)
        {
            Rune.DecodeFromUtf16(text.AsSpan(index, end - index), out Rune rune, out int consumed);
            if (consumed < 1) { consumed = 1; }
            if (IsMissing(font, rune)) { into.Add(new MissingCharacter(index + indexOffset, rune)); }
            index += consumed;
        }
    }

    //True when the font has no glyph for the character (and it is one that would draw something)
    internal static bool IsMissing(Font font, Rune rune)
    {
        if (TextShaping.IsIgnorable(rune.Value) || Rune.IsControl(rune)) { return false; }
        return IsFallback(font, rune.Value);
    }

    private static bool IsFallback(Font font, int codePoint)
    {
        GlyphMetrics metrics = font.FontMetrics.GetGlyphMetrics(new CodePoint(codePoint), ColorFontSupport.None).FirstOrDefault();
        return metrics == null || metrics.GlyphType == GlyphType.Fallback;
    }

    //The hollow box for a missing character whose font's .notdef has no ink: inside the
    //  character's missing advance (the .notdef glyph's own when above 0; else the space's; else
    //  half an em), inset by a tenth of an em on each side, from the baseline to the cap height,
    //  its wall 0.06 em - two contours of opposite winding, so it fills as one path. penX and
    //  baseline place it; font units are scaled to the em size
    internal static void AppendTofu(TextOutline.Builder builder, Font font, Rune missing, float size, float penX, float baseline)
    {
        FontMetrics metrics = font.FontMetrics;
        double em = metrics.UnitsPerEm;
        double scale = size / em;
        double advance = MissingAdvance(font, missing.Value, em);
        double inset = Math.Min(em * 0.1, advance * 0.25);
        double x0 = inset;
        double x1 = Math.Max(advance - inset, inset + (em * 0.15));
        double y0 = 0.0;
        double y1 = Math.Max(CapHeight(font), em * 0.3);
        double wall = em * 0.06;
        AppendRectangle(builder, x0, y0, x1, y1, false, scale, penX, baseline);
        AppendRectangle(builder, x0 + wall, y0 + wall, x1 - wall, y1 - wall, true, scale, penX, baseline);
    }

    private static double MissingAdvance(Font font, int codePoint, double em)
    {
        GlyphMetrics notdef = font.FontMetrics.GetGlyphMetrics(new CodePoint(codePoint), ColorFontSupport.None).FirstOrDefault();
        if (notdef != null && notdef.AdvanceWidth > 0) { return notdef.AdvanceWidth; }
        GlyphMetrics space = font.FontMetrics.GetGlyphMetrics(new CodePoint(' '), ColorFontSupport.None).FirstOrDefault();
        if (space != null && space.GlyphType != GlyphType.Fallback && space.AdvanceWidth > 0) { return space.AdvanceWidth; }
        return em * 0.5;
    }

    //The height of the capital H (font units), or 0 when the font has none
    private static double CapHeight(Font font)
    {
        GlyphMetrics h = font.FontMetrics.GetGlyphMetrics(new CodePoint('H'), ColorFontSupport.None).FirstOrDefault();
        return h == null || h.GlyphType == GlyphType.Fallback ? 0.0 : h.Height;
    }

    //One rectangle in font units (y up), as a closed contour placed at the pen on the baseline (y down)
    private static void AppendRectangle(TextOutline.Builder builder, double x0, double y0, double x1, double y1, bool clockwise,
        double scale, float penX, float baseline)
    {
        (double X, double Y)[] corners = clockwise
            ? new[] { (x0, y0), (x0, y1), (x1, y1), (x1, y0) }
            : new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };
        builder.AppendPoint(TextOutline.VerbMove, (float)(penX + (corners[0].X * scale)), (float)(baseline - (corners[0].Y * scale)));
        for (int i = 1; i < 4; i++)
        {
            builder.AppendPoint(TextOutline.VerbLine, (float)(penX + (corners[i].X * scale)), (float)(baseline - (corners[i].Y * scale)));
        }
        builder.Verbs.Add(TextOutline.VerbClose);
    }
}
