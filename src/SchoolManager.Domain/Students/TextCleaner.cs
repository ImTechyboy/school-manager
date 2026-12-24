using System.Text;

namespace SchoolManager.Domain.Students;

/// <summary>RULE-44: how typed text is tidied before it is saved.</summary>
public static class TextCleaner
{
    /// <summary>
    /// Returns the text in its standard combined form (NFC), with no spaces at the ends and one
    /// ordinary space wherever there were several. Tabs and line breaks count as spaces.
    /// </summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        var clean = new StringBuilder(text.Length);
        var spaceWaiting = false;

        foreach (var c in text.Normalize(NormalizationForm.FormC))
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
}
