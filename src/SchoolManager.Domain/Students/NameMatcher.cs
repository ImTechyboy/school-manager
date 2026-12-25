namespace SchoolManager.Domain.Students;

/// <summary>
/// RULE-36: names are compared after removing extra spaces and ignoring capital letters. Both are
/// tidied first as in RULE-44, so a Hindi name typed in either Unicode form matches itself.
/// </summary>
public static class NameMatcher
{
    /// <summary>False if either name is empty.</summary>
    public static bool SameName(string? first, string? second) => Same(TextCleaner.Clean(first), TextCleaner.Clean(second));

    /// <summary>The first word of each. A one-word name is its own first name.</summary>
    public static bool SameFirstName(string? first, string? second) =>
        Same(FirstWord(TextCleaner.Clean(first)), FirstWord(TextCleaner.Clean(second)));

    private static string FirstWord(string clean)
    {
        var space = clean.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? clean : clean[..space];
    }

    private static bool Same(string first, string second) =>
        first.Length > 0 && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
