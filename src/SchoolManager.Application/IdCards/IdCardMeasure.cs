namespace SchoolManager.Application.IdCards;

/// <summary>
/// A cautious guess of how wide a text is on an ID card, in millimetres, for the font Inter and for Hindi letters. The
/// cards use it to choose a font size and to decide how much room a long name needs (DEC-125). It is a little wide on
/// purpose: a text that is said to fit must fit.
/// </summary>
public static class IdCardMeasure
{
    private const float MillimetresPerPoint = 0.3528f;

    public static float WidthMm(string? text, float points, bool bold = false)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var em = 0f;

        foreach (var letter in text)
        {
            em += letter switch
            {
                ' ' => 0.29f,
                >= '\u0900' and <= '\u097F' => IsMark(letter) ? 0f : 0.62f,
                >= '0' and <= '9' => 0.62f,
                >= 'A' and <= 'Z' => bold ? 0.74f : 0.70f,
                'i' or 'l' or 'j' or '.' or ',' or '\'' or ':' or ';' or '|' or '!' => bold ? 0.32f : 0.29f,
                'm' or 'w' or 'M' or 'W' => bold ? 0.92f : 0.86f,
                _ => bold ? 0.60f : 0.56f,
            };
        }

        return em * points * MillimetresPerPoint;
    }

    // Vowel signs and the like are drawn over or beside the letter, so they add no width.
    private static bool IsMark(char letter) =>
        letter is >= '\u0900' and <= '\u0903' or '\u093A' or '\u093C' or >= '\u093E' and <= '\u094F' or >= '\u0951' and <= '\u0957' or '\u0962' or '\u0963';

    /// <summary>How many lines a text needs at this size in a space this wide, breaking at spaces.</summary>
    public static int Lines(string? text, float points, float widthMm, bool bold = false)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 1;
        }

        var lines = 1;
        var used = 0f;
        var space = WidthMm(" ", points, bold);

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var size = WidthMm(word, points, bold);

            if (used > 0 && used + space + size > widthMm)
            {
                lines++;
                used = size;
            }
            else
            {
                used += (used > 0 ? space : 0) + size;
            }

            // A word wider than the line is broken at the edge.
            while (used > widthMm)
            {
                lines++;
                used -= widthMm;
            }
        }

        return lines;
    }

    /// <summary>The largest size from the list at which the text is one line in this width, or the last (smallest) size.</summary>
    public static float OneLine(string? text, float widthMm, bool bold, params float[] sizes)
    {
        foreach (var size in sizes)
        {
            if (WidthMm(text, size, bold) <= widthMm)
            {
                return size;
            }
        }

        return sizes[^1];
    }
}
