using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using CodeBrix.Imaging.Fonts;
using CodeBrix.Imaging.Fonts.Unicode;

namespace CodeBrix.Imaging.Drawing.Text;

/// <summary>
/// The shaping half of the text engine, on CodeBrix.Imaging's managed font code: a run of text
/// is shaped ONCE as a whole (so kerning, ligatures and mark composition apply), and the shaped
/// glyphs are mapped back onto the text as clusters - the units every later step (line
/// breaking, tracking, reveal, per-character animation) works in. Each cluster is then outlined
/// on its own at the position the whole-run shaping gave it.
/// </summary>
internal static class TextShaping
{
    /// <summary>One shaped cluster of a run: which characters it covers and how far it advances the pen.</summary>
    internal struct Cluster
    {
        /// <summary>The index of its first character in the text that was shaped.</summary>
        public int Start;

        /// <summary>How many characters (UTF-16 units) it covers.</summary>
        public int Length;

        /// <summary>The pen advance the whole-run shaping gave it (kerning included when enabled).</summary>
        public float Advance;

        /// <summary>Whether every character in it is white space.</summary>
        public bool IsWhiteSpace;

        /// <summary>Whether every character in it is a space a line may break after (not a no-break space).</summary>
        public bool IsBreakingSpace;

        /// <summary>
        /// Whole-paragraph shaping only: the glyphs the run's shaping gave the cluster, each placed
        /// from the cluster's pen start; <c>null</c> for per-cluster shaping.
        /// </summary>
        public PlacedGlyph[] Glyphs;
    }

    /// <summary>One glyph of a cluster shaped with its whole run: its id and its place from the cluster's pen start.</summary>
    internal struct PlacedGlyph
    {
        /// <summary>The glyph's id in the run's font.</summary>
        public ushort GlyphId;

        /// <summary>The glyph origin's distance right of the cluster's pen start (positioning included).</summary>
        public float Dx;

        /// <summary>The glyph origin's distance below the baseline (y down; a mark's vertical placement).</summary>
        public float Dy;

        /// <summary>The character the glyph was laid out for (what a missing glyph's box is sized by).</summary>
        public int CodePoint;
    }

    /// <summary>
    /// Whole-paragraph shaping: shapes part of a text as ONE run, in the direction of its first
    /// strong character (a run that mixes directions is not reordered), and keeps every glyph the
    /// shaping produced with the cluster it belongs to. Clusters follow the shaper's glyph-to-text
    /// map, widened to whole graphemes (a base and its combining marks are one cluster; characters
    /// a ligature covers belong to it), and come out in TEXT order.
    /// </summary>
    /// <param name="font">The font, already at its size.</param>
    /// <param name="text">The whole text.</param>
    /// <param name="start">Where the run starts.</param>
    /// <param name="length">How many characters it covers.</param>
    /// <param name="kerning">Whether to kern.</param>
    /// <param name="clusters">Receives the clusters, in text order, with indices into <paramref name="text"/>.</param>
    /// <returns><c>true</c> when the run was shaped right to left (its clusters are then drawn in reverse text order).</returns>
    public static bool ShapeWhole(Font font, string text, int start, int length, bool kerning, List<Cluster> clusters)
    {
        if (length <= 0) { return false; }
        string segment = text.Substring(start, length);
        bool rightToLeft = IsFirstStrongRightToLeft(segment);
        //Shaped at ONE dot per inch, where the font stack's own layout units come out unscaled:
        //  a glyph's layout width (its advance, a tab's stop included) times 72 is then exactly the
        //  width per-cluster shaping measures at 72 DPI, and the pen the layout accumulates can be
        //  re-added in the same float order, so each glyph's own placement is recovered exactly
        //  (subtracting the layout's absolute positions would carry its rounding at large x)
        var options = new TextOptions(font)
        {
            Dpi = 1f,
            KerningMode = ModeOf(kerning),
            TextDirection = rightToLeft ? TextDirection.RightToLeft : TextDirection.LeftToRight,
        };
        IReadOnlyList<ShapedGlyph> glyphs = TextShaper.ShapeText(segment, options);
        TextMeasurer.TryMeasureCharacterDimensions(segment, options, out GlyphBounds[] widths);
        if (widths.Length != glyphs.Count) { widths = null; }

        //The start of the grapheme each character belongs to
        var graphemeStart = new int[segment.Length];
        int g = 0;
        while (g < segment.Length)
        {
            int size = Math.Max(1, StringInfo.GetNextTextElementLength(segment, g));
            for (int i = g; i < g + size && i < segment.Length; i++) { graphemeStart[i] = g; }
            g += size;
        }

        //Each glyph's cluster key: the grapheme of its first character (a glyph with no source
        //  index joins the glyph before it)
        var keys = new int[glyphs.Count];
        var starts = new SortedSet<int>();
        int previousKey = 0;
        for (int i = 0; i < glyphs.Count; i++)
        {
            int index = glyphs[i].StringIndex;
            int key = index >= 0 && index < segment.Length ? graphemeStart[index] : previousKey;
            keys[i] = key;
            starts.Add(key);
            previousKey = key;
        }
        if (starts.Count == 0)
        {
            var empty = new Cluster { Start = 0, Length = segment.Length, Advance = 0f, Glyphs = Array.Empty<PlacedGlyph>() };
            Classify(segment, ref empty);
            empty.Start += start;
            clusters.Add(empty);
            return rightToLeft;
        }
        var ordered = new List<int>(starts);
        int Find(int key)
        {
            int found = ordered.BinarySearch(key);
            return found >= 0 ? found : Math.Max(0, ~found - 1);
        }

        //Walk the glyphs in drawing order. The layout's pen (one-DPI units) is re-added glyph by
        //  glyph: a glyph's place minus the pen is its own placement (a mark's offset; 0 for a base),
        //  and each glyph's pen within its cluster is the sum of the cluster's earlier advances
        var seen = new bool[ordered.Count];
        var advances = new float[ordered.Count];
        var placed = new List<PlacedGlyph>[ordered.Count];
        float layoutPen = 0f;
        for (int i = 0; i < glyphs.Count; i++)
        {
            ShapedGlyph glyph = glyphs[i];
            int c = Find(keys[i]);
            if (!seen[c])
            {
                seen[c] = true;
                placed[c] = new List<PlacedGlyph>();
            }
            //The layout advances its pen by a glyph's layout width, which for a glyph with no advance
            //  of its own (a mark) falls back to its ink width - that one does not move the pen
            float layoutAdvance = widths == null ? glyph.AdvanceX : (glyph.AdvanceX == 0f ? 0f : widths[i].Bounds.Width);
            bool sharesPlace = glyph.GlyphType == GlyphType.ColrLayer && i + 1 < glyphs.Count
                && glyphs[i + 1].GlyphType == GlyphType.ColrLayer && glyphs[i + 1].StringIndex == glyph.StringIndex;
            float advance = IsIgnorable(glyph.CodePoint.Value) ? 0f : layoutAdvance * 72f;
            placed[c].Add(new PlacedGlyph
            {
                GlyphId = glyph.GlyphId,
                Dx = advances[c] + ((glyph.X - layoutPen) * 72f),
                Dy = (glyph.Y - glyph.BaselineY) * 72f,
                CodePoint = glyph.CodePoint.Value,
            });
            if (!sharesPlace)
            {
                advances[c] += advance;
                layoutPen += layoutAdvance;
            }
        }

        //Out in text order; characters before the first glyph's join the first cluster
        for (int c = 0; c < ordered.Count; c++)
        {
            int clusterStart = c == 0 ? 0 : ordered[c];
            int end = c + 1 < ordered.Count ? ordered[c + 1] : segment.Length;
            var cluster = new Cluster
            {
                Start = clusterStart,
                Length = Math.Max(0, end - clusterStart),
                Advance = advances[c],
                Glyphs = placed[c]?.ToArray() ?? Array.Empty<PlacedGlyph>(),
            };
            Classify(segment, ref cluster);
            cluster.Start += start;
            clusters.Add(cluster);
        }
        return rightToLeft;
    }

    /// <summary>
    /// Draws a whole-paragraph cluster's glyphs: each glyph's outline at the cluster's pen start
    /// plus its own offset, on the baseline (never re-shaped).
    /// </summary>
    /// <param name="builder">Receives the outline.</param>
    /// <param name="font">The run's font, at its size.</param>
    /// <param name="glyphs">The cluster's glyphs.</param>
    /// <param name="x">The cluster's pen start.</param>
    /// <param name="baseline">The baseline.</param>
    public static void RenderGlyphs(TextOutline.Builder builder, Font font, PlacedGlyph[] glyphs, float x, float baseline)
    {
        if (glyphs == null) { return; }
        foreach (PlacedGlyph glyph in glyphs)
        {
            //A default-ignorable character (a soft hyphen, a joiner) places nothing, as in per-cluster shaping
            if (IsIgnorable(glyph.CodePoint)) { continue; }
            float gx = x + glyph.Dx;
            builder.SetPen(gx, baseline);
            builder.SetMissingCharacter(glyph.CodePoint);
            font.RenderGlyphOutline(glyph.GlyphId, builder, new Vector2(gx, baseline + glyph.Dy), 72f);
        }
        builder.SetMissingCharacter(-1);
    }

    /// <summary>
    /// Whether a text's first strong character (bidirectional class L, R or AL) is right to left;
    /// <c>false</c> when it has none.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns><c>true</c> when the text should be shaped right to left.</returns>
    public static bool IsFirstStrongRightToLeft(string text)
    {
        int index = 0;
        while (index < text.Length)
        {
            Rune.DecodeFromUtf16(text.AsSpan(index), out Rune rune, out int consumed);
            if (consumed < 1) { consumed = 1; }
            BidiCharacterType type = CodePoint.GetBidiClass(new CodePoint(rune.Value)).CharacterType;
            if (type == BidiCharacterType.LeftToRight) { return false; }
            if (type == BidiCharacterType.RightToLeft || type == BidiCharacterType.ArabicLetter) { return true; }
            index += consumed;
        }
        return false;
    }

    /// <summary>The font stack's kerning switch for a layout's kerning flag.</summary>
    /// <param name="kerning">Whether kerning is wanted.</param>
    /// <returns>The kerning mode.</returns>
    public static KerningMode ModeOf(bool kerning) => kerning ? KerningMode.Normal : KerningMode.None;

    /// <summary>
    /// Shapes part of a text as one run and maps the shaped glyphs back onto it.
    /// </summary>
    /// <param name="font">The font, already at its size.</param>
    /// <param name="text">The whole text.</param>
    /// <param name="start">Where the run starts.</param>
    /// <param name="length">How many characters it covers.</param>
    /// <param name="kerning">Whether to kern.</param>
    /// <param name="clusters">Receives the clusters, in order, with indices into <paramref name="text"/>.</param>
    public static void Shape(Font font, string text, int start, int length, bool kerning, List<Cluster> clusters)
    {
        if (length <= 0) { return; }
        string segment = text.Substring(start, length);
        var options = new TextOptions(font) { Dpi = 72f, KerningMode = ModeOf(kerning) };
        TextMeasurer.TryMeasureCharacterDimensions(segment, options, out GlyphBounds[] glyphs);

        //The characters, as code points (a lone surrogate counts as one unit)
        var runeStarts = new List<int>(segment.Length);
        var runeValues = new List<int>(segment.Length);
        int index = 0;
        while (index < segment.Length)
        {
            Rune.DecodeFromUtf16(segment.AsSpan(index), out Rune rune, out int consumed);
            if (consumed < 1) { consumed = 1; }
            runeStarts.Add(index);
            runeValues.Add(rune.Value);
            index += consumed;
        }

        int first = clusters.Count;
        int next = 0; //the first character not yet given to a cluster
        int previousGlyphValue = -1;
        foreach (GlyphBounds glyph in glyphs)
        {
            int value = glyph.Codepoint.Value;
            float advance = IsIgnorable(value) ? 0f : glyph.Bounds.Width;
            if (next < runeValues.Count && runeValues[next] == value)
            {
                clusters.Add(new Cluster { Start = runeStarts[next], Length = 0, Advance = advance });
                next++;
            }
            else
            {
                int match = value == previousGlyphValue ? -1 : FindFrom(runeValues, next, value);
                if (match >= 0 && clusters.Count > first)
                {
                    //The characters between were folded into the previous glyph (a ligature)
                    clusters.Add(new Cluster { Start = runeStarts[match], Length = 0, Advance = advance });
                    next = match + 1;
                }
                else if (match >= 0)
                {
                    //Leading characters with no glyph of their own join the first cluster
                    clusters.Add(new Cluster { Start = runeStarts[0], Length = 0, Advance = advance });
                    next = match + 1;
                }
                else if (clusters.Count > first)
                {
                    //One character shaped into several glyphs: they all belong to the previous cluster
                    Cluster last = clusters[clusters.Count - 1];
                    last.Advance += advance;
                    clusters[clusters.Count - 1] = last;
                }
                else
                {
                    clusters.Add(new Cluster { Start = 0, Length = 0, Advance = advance });
                    next = Math.Max(next, 1);
                }
            }
            previousGlyphValue = value;
        }
        if (clusters.Count == first)
        {
            clusters.Add(new Cluster { Start = 0, Length = 0, Advance = 0f });
        }

        //Each cluster runs to the next one's start (the last to the end), then is classified
        for (int i = first; i < clusters.Count; i++)
        {
            Cluster cluster = clusters[i];
            int end = i + 1 < clusters.Count ? clusters[i + 1].Start : segment.Length;
            cluster.Length = Math.Max(0, end - cluster.Start);
            Classify(segment, ref cluster);
            cluster.Start += start;
            clusters[i] = cluster;
        }
    }

    /// <summary>
    /// Outlines one cluster's characters alone, with the pen starting at (<paramref name="x"/>,
    /// baseline) where the baseline is <paramref name="top"/> plus the font's ascent.
    /// </summary>
    /// <param name="builder">Receives the outline.</param>
    /// <param name="font">The font, already at its size.</param>
    /// <param name="text">The cluster's characters.</param>
    /// <param name="x">The pen's start.</param>
    /// <param name="top">The baseline minus the font's ascent.</param>
    /// <param name="kerning">Whether to kern (matters only inside a multi-glyph cluster).</param>
    public static void Render(TextOutline.Builder builder, Font font, string text, float x, float top, bool kerning)
    {
        var options = new TextOptions(font) { Dpi = 72f, KerningMode = ModeOf(kerning), Origin = new Vector2(x, top) };
        TextRenderer.RenderTextTo(builder, text, options);
    }

    /// <summary>The font's ascent at its size, in calibrated units (one unit per point at 72 DPI).</summary>
    /// <param name="font">The font.</param>
    /// <param name="size">The em size.</param>
    /// <returns>The ascent.</returns>
    public static float Ascent(Font font, float size) => font.FontMetrics.Ascender * size / font.FontMetrics.UnitsPerEm;

    /// <summary>The font's descent (positive, below the baseline) at its size.</summary>
    /// <param name="font">The font.</param>
    /// <param name="size">The em size.</param>
    /// <returns>The descent.</returns>
    public static float Descent(Font font, float size) => -font.FontMetrics.Descender * size / font.FontMetrics.UnitsPerEm;

    /// <summary>The font's line gap at its size.</summary>
    /// <param name="font">The font.</param>
    /// <param name="size">The em size.</param>
    /// <returns>The line gap.</returns>
    public static float LineGap(Font font, float size) => font.FontMetrics.LineGap * size / font.FontMetrics.UnitsPerEm;

    /// <summary>Whether a character never breaks a line although it is a space.</summary>
    /// <param name="value">The code point.</param>
    /// <returns><c>true</c> for the no-break spaces.</returns>
    public static bool IsNoBreakSpace(int value) => value == 0x00A0 || value == 0x2007 || value == 0x202F;

    /// <summary>
    /// Whether a code point is Unicode "default ignorable" (zero width joiners, the zero width
    /// space, direction marks, variation selectors...): the font stack draws nothing for it, so it
    /// advances the pen by nothing either.
    /// </summary>
    /// <param name="value">The code point.</param>
    /// <returns><c>true</c> when the code point takes no space.</returns>
    public static bool IsIgnorable(int value)
    {
        if (value < 0x00AD) { return false; }
        return value == 0x00AD || value == 0x034F || value == 0x061C
            || (value >= 0x17B4 && value <= 0x17B5) || (value >= 0x180B && value <= 0x180F)
            || (value >= 0x200B && value <= 0x200F) || (value >= 0x202A && value <= 0x202E)
            || (value >= 0x2060 && value <= 0x206F) || (value >= 0xFE00 && value <= 0xFE0F)
            || value == 0xFEFF || (value >= 0xFFF0 && value <= 0xFFF8)
            || (value >= 0x1D173 && value <= 0x1D17A) || (value >= 0xE0000 && value <= 0xE0FFF);
    }

    private static int FindFrom(List<int> values, int from, int value)
    {
        for (int i = from; i < values.Count; i++)
        {
            if (values[i] == value) { return i; }
        }
        return -1;
    }

    private static void Classify(string segment, ref Cluster cluster)
    {
        bool white = cluster.Length > 0;
        bool breaking = cluster.Length > 0;
        int index = cluster.Start;
        int end = cluster.Start + cluster.Length;
        while (index < end)
        {
            Rune.DecodeFromUtf16(segment.AsSpan(index, end - index), out Rune rune, out int consumed);
            if (consumed < 1) { consumed = 1; }
            if (!Rune.IsWhiteSpace(rune))
            {
                white = false;
                breaking = false;
                break;
            }
            if (IsNoBreakSpace(rune.Value)) { breaking = false; }
            index += consumed;
        }
        cluster.IsWhiteSpace = white;
        cluster.IsBreakingSpace = breaking;
    }
}
