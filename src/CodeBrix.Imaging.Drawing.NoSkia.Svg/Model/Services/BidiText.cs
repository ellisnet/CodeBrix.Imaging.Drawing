using System.Collections.Generic;
using System.Globalization;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;

// <summary>A piece of text in one direction.</summary>
internal readonly record struct BidiTextRun(int Start, int Length, bool IsRightToLeft);

// <summary>
// The order in which the pieces of a line with left-to-right and right-to-left text stand: the rules of the Unicode
// Bidirectional Algorithm (UAX 9) for one line without nested embeddings. The base direction is left-to-right, unless
// the text begins with an embedding or override character, which then holds for all of it.
// </summary>
internal static class BidiText
{
    private const char LeftToRightEmbedding = '\u202A';
    private const char RightToLeftEmbedding = '\u202B';
    private const char PopDirection = '\u202C';
    private const char LeftToRightOverride = '\u202D';
    private const char RightToLeftOverride = '\u202E';

    private enum CharacterType
    {
        Left,
        Right,
        Number,
        Separator,
        Neutral
    }

    // <summary>The runs from left to right, or <c>null</c> when there is no right-to-left text.</summary>
    internal static List<BidiTextRun> GetVisualRuns(string text)
    {
        var start = 0;
        var end = text.Length;
        var control = text[0];
        if (control is >= LeftToRightEmbedding and <= RightToLeftOverride and not PopDirection)
        {
            start++;
            if (end > start && text[end - 1] == PopDirection)
            {
                end--;
            }

            if (control is LeftToRightOverride or RightToLeftOverride)
            {
                return end > start ? new List<BidiTextRun> { new(start, end - start, control == RightToLeftOverride) } : null;
            }
        }

        var baseLevel = control == RightToLeftEmbedding ? 1 : 0;
        var types = GetTypes(text, start, end);
        if (types.Count == 0 || (baseLevel == 0 && !types.Exists(static type => type.Type == CharacterType.Right)))
        {
            return null;
        }

        var levels = GetLevels(types, baseLevel);
        var runs = new List<(BidiTextRun Run, int Level)>();
        for (var i = 0; i < types.Count; i++)
        {
            var length = (i + 1 < types.Count ? types[i + 1].Index : end) - types[i].Index;
            if (runs.Count > 0 && runs[^1].Level == levels[i])
            {
                var last = runs[^1];
                runs[^1] = (last.Run with { Length = last.Run.Length + length }, last.Level);
                continue;
            }

            runs.Add((new BidiTextRun(types[i].Index, length, levels[i] % 2 == 1), levels[i]));
        }

        // L2: from the highest level down, what stands together at that level or above is turned around.
        for (var level = 2; level >= 1; level--)
        {
            for (var i = 0; i < runs.Count; i++)
            {
                var next = i;
                while (next < runs.Count && runs[next].Level >= level)
                {
                    next++;
                }

                runs.Reverse(i, next - i);
                i = next;
            }
        }

        return runs.ConvertAll(static run => run.Run);
    }

    private static List<(int Index, CharacterType Type)> GetTypes(string text, int start, int end)
    {
        var types = new List<(int Index, CharacterType Type)>(end - start);
        for (var i = start; i < end; i++)
        {
            var isPair = i + 1 < end && char.IsSurrogatePair(text[i], text[i + 1]);
            var scalar = isPair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            var category = CharUnicodeInfo.GetUnicodeCategory(text, i);
            var isMark = category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.Format;
            types.Add((i, isMark && types.Count > 0 ? types[^1].Type : GetCharacterType(scalar, category)));
            if (isPair)
            {
                i++;
            }
        }

        // W4: one separator between two numbers belongs to them.
        for (var i = 0; i < types.Count; i++)
        {
            if (types[i].Type == CharacterType.Separator)
            {
                var isInNumber = i > 0 && i + 1 < types.Count && types[i - 1].Type == CharacterType.Number && types[i + 1].Type == CharacterType.Number;
                types[i] = (types[i].Index, isInNumber ? CharacterType.Number : CharacterType.Neutral);
            }
        }

        return types;
    }

    private static CharacterType GetCharacterType(int scalar, UnicodeCategory category)
    {
        if (category == UnicodeCategory.DecimalDigitNumber)
        {
            return CharacterType.Number;
        }

        if (scalar is '.' or ',' or ':' or '/' or '+' or '-')
        {
            return CharacterType.Separator;
        }

        if (IsRightToLeft(scalar))
        {
            return category is UnicodeCategory.OtherPunctuation or UnicodeCategory.MathSymbol or UnicodeCategory.OtherSymbol && scalar < 0x0700 && scalar >= 0x0600 && scalar != 0x061B && scalar != 0x061F
                ? CharacterType.Neutral
                : CharacterType.Right;
        }

        return category <= UnicodeCategory.OtherLetter || category is UnicodeCategory.LetterNumber or UnicodeCategory.SpacingCombiningMark
            ? CharacterType.Left
            : CharacterType.Neutral;
    }

    internal static bool IsRightToLeft(int scalar)
    {
        return scalar is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EEFF;
    }

    private static int[] GetLevels(List<(int Index, CharacterType Type)> types, int baseLevel)
    {
        var baseType = baseLevel == 0 ? CharacterType.Left : CharacterType.Right;

        // W7: a number after left-to-right text is a part of it.
        var strong = baseType;
        for (var i = 0; i < types.Count; i++)
        {
            if (types[i].Type is CharacterType.Left or CharacterType.Right)
            {
                strong = types[i].Type;
            }
            else if (types[i].Type == CharacterType.Number && strong == CharacterType.Left)
            {
                types[i] = (types[i].Index, CharacterType.Left);
            }
        }

        // N1 and N2: what is neutral goes with its two sides when they agree, otherwise with the base. A number counts
        // as right-to-left here.
        var levels = new int[types.Count];
        for (var i = 0; i < types.Count; i++)
        {
            var type = types[i].Type;
            if (type == CharacterType.Neutral)
            {
                var next = i;
                while (next < types.Count && types[next].Type == CharacterType.Neutral)
                {
                    next++;
                }

                var before = i == 0 ? baseType : Side(types[i - 1].Type);
                var after = next == types.Count ? baseType : Side(types[next].Type);
                type = before == after ? before : baseType;
                for (var j = i; j < next; j++)
                {
                    levels[j] = GetLevel(type, baseLevel);
                }

                i = next - 1;
                continue;
            }

            levels[i] = GetLevel(type, baseLevel);
        }

        return levels;
    }

    private static CharacterType Side(CharacterType type) => type == CharacterType.Left ? type : CharacterType.Right;

    private static int GetLevel(CharacterType type, int baseLevel)
    {
        return type switch
        {
            CharacterType.Right => 1,
            CharacterType.Number => 2,
            _ => baseLevel == 0 ? 0 : 2
        };
    }
}
