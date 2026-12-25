namespace SchoolManager.Domain.Students;

/// <summary>RULE-36: a phone number is 10 digits after removing spaces, +91 and a leading 0.</summary>
public static class PhoneNumber
{
    public static bool TryDigits(string? text, out string digits)
    {
        var rest = new string((text ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('\u200B' or '\uFEFF')).ToArray());

        if (rest.StartsWith("+91", StringComparison.Ordinal))
        {
            rest = rest[3..];
        }

        // A 0 in front is never one of the 10 digits, so a number with one digit forgotten is refused.
        if (rest.StartsWith('0'))
        {
            rest = rest[1..];
        }

        var good = rest.Length == 10 && rest.All(char.IsAsciiDigit);
        digits = good ? rest : "";
        return good;
    }
}
