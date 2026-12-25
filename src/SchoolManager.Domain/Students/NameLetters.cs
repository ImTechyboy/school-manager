using System.Text;

namespace SchoolManager.Domain.Students;

/// <summary>DEC-77: receipts and certificates are printed with letters for English and Hindi only.</summary>
public static class NameLetters
{
    /// <summary>False if any letter or sign of the name would be printed as an empty box.</summary>
    public static bool CanPrint(string? name) => (name ?? "").EnumerateRunes().All(rune => IsKnown(rune.Value) || Rune.IsWhiteSpace(rune));

    // Every one of these is in the fonts of the prints.
    private static bool IsKnown(int letter) => letter
        is (>= 0x20 and <= 0x7E)
        or (>= 0xA0 and <= 0x24F) // English letters with accents
        or (>= 0x300 and <= 0x36F) // accents on their own
        or (>= 0x1E00 and <= 0x1EFF)
        or (>= 0x900 and <= 0x97F) // Hindi
        or 0x200C or 0x200D // how two Hindi letters join
        or (>= 0x2010 and <= 0x201F); // dashes and curved quotes, as in O’Brien
}
