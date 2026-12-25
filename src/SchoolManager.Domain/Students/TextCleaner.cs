using System.Text;

namespace SchoolManager.Domain.Students;

/// <summary>RULE-44: how typed text is tidied before it is saved.</summary>
public static class TextCleaner
{
    /// <summary>
    /// Returns the text in its standard combined form (NFC), with no spaces at the ends and one
    /// ordinary space wherever there were several. Tabs and line breaks count as spaces. The
    /// zero-width space, the byte order mark and broken characters are dropped.
    /// </summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var clean = new StringBuilder(text.Length);
        var spaceWaiting = false;

        foreach (var c in Usable(text).Normalize(NormalizationForm.FormC))
        {
            if (char.IsWhiteSpace(c))
            {
                spaceWaiting = clean.Length > 0;
                continue;
            }

            if (spaceWaiting)
            {
                clean.Append(' ');
                spaceWaiting = false;
            }

            clean.Append(c);
        }

        return clean.ToString();
    }

    // Must run before Normalize, which stops with an error on half of a surrogate pair. It
    // also refuses U+FFFE, a byte order mark read backwards.
    private static string Usable(string text)
    {
        var usable = new StringBuilder(text.Length);

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                usable.Append(c).Append(text[++i]);
            }
            else if (!char.IsSurrogate(c) && c is not ('\u200B' or '\uFEFF' or '\uFFFE'))
            {
                usable.Append(c);
            }
        }

        return usable.ToString();
    }
}
