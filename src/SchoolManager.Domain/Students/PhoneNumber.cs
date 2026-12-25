namespace SchoolManager.Domain.Students;

/// <summary>
/// RULE-36, DEC-50 and DEC-51: a phone number is 10 digits after removing spaces, dashes, dots, brackets, +91
/// (or 91 in front of 10 digits) and a leading 0. The 10 digits do not start with 0.
/// </summary>
public static class PhoneNumber
{
    public static bool TryDigits(string? text, out string digits)
    {
        var rest = new string((text ?? "").Where(c => !Ignored(c)).ToArray());

        if (rest.StartsWith("+91", StringComparison.Ordinal))
        {
            rest = rest[3..];
        }
        else if (rest.Length == 12 && rest.StartsWith("91", StringComparison.Ordinal))
        {
            rest = rest[2..];
        }

        // A 0 in front is never one of the 10 digits, so a number with one digit forgotten is refused. Only
        // one is taken off: with two, a digit is missing.
        if (rest.StartsWith('0'))
        {
            rest = rest[1..];
        }

        var good = rest.Length == 10 && rest[0] != '0' && rest.All(char.IsAsciiDigit);
        digits = good ? rest : "";
        return good;
    }

    // Dash punctuation covers the long dashes that pasted numbers carry. U+2212 is the minus sign.
    private static bool Ignored(char c) =>
        char.IsWhiteSpace(c)
        || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.DashPunctuation
        || c is '.' or '(' or ')' or '[' or ']' or '\u2212' or '\u200B' or '\uFEFF';
}
