using System.Text;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Students;

/// <summary>The short address kept for the ID card, as saved (DEC-125, TASK-087).</summary>
/// <param name="ByHand">True once a user has typed it. The full address never refills it after that.</param>
/// <param name="Check">True until a user saves it by hand, or if it has no text.</param>
public readonly record struct CardAddress(string Text, bool ByHand, bool Check);

/// <summary>
/// The ID card address: at most 28 characters on one line. Until a user types it, it is the full address cut at
/// the end of a word. The full address is never changed by it.
/// </summary>
public static class IdCardAddress
{
    public const int Longest = 28;

    public const string Empty = "Enter the address for the ID card.";
    public const string TooLong = "The address for the ID card can have 28 characters at most.";

    /// <summary>Whole characters, so Hindi counts as one each and not as bytes.</summary>
    public static int Length(string? text) => (text ?? "").EnumerateRunes().Count();

    /// <summary>
    /// The full address cut at the end of a word within 28 characters. An address of 28 or less is kept whole.
    /// One with no space in its first 28 characters is cut at 28.
    /// </summary>
    public static string Cut(string? address)
    {
        var runes = TextCleaner.Clean(address).EnumerateRunes().ToList();

        if (runes.Count <= Longest)
        {
            return Text(runes);
        }

        // A space right after the 28th character: the last word ends at 28.
        if (Rune.IsWhiteSpace(runes[Longest]))
        {
            return Text(runes.Take(Longest)).TrimEnd();
        }

        var space = runes.Take(Longest).ToList().FindLastIndex(Rune.IsWhiteSpace);

        return space > 0 ? Text(runes.Take(space)).TrimEnd() : Text(runes.Take(Longest));
    }

    /// <summary>What is saved, from what was typed and what was there (TASK-087 rules 3 to 5).</summary>
    /// <param name="address">The full address as it is now.</param>
    /// <param name="typed">The box. Used only if <paramref name="byHand"/>.</param>
    /// <param name="byHand">True if a user typed the box in this session.</param>
    /// <param name="check">True to flag a copy that nobody has looked at, as the import without the column does.</param>
    /// <param name="saved">What was saved before, or null for a new student.</param>
    /// <param name="savedAddress">The full address that was saved before.</param>
    public static CardAddress Resolve(
        string? address, string? typed, bool byHand, bool check, CardAddress? saved = null, string? savedAddress = null)
    {
        var full = TextCleaner.Clean(address);

        if (byHand)
        {
            var text = TextCleaner.Clean(typed);
            return new(text, true, text.Length == 0);
        }

        // Typed before: it stays, and a new full address asks for a check.
        if (saved is { ByHand: true } was)
        {
            return new(was.Text, true, was.Check || full != TextCleaner.Clean(savedAddress));
        }

        var cut = Cut(full);

        return new(cut, false, check || saved is { Check: true } || cut.Length == 0);
    }

    private static string Text(IEnumerable<Rune> runes) => string.Concat(runes.Select(rune => rune.ToString()));
}
