using System.Globalization;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Printing.Certificates;

/// <summary>A date in words, as a Transfer Certificate shows the date of birth: "First May Two Thousand Thirteen".</summary>
public static class DateWords
{
    private static readonly string[] Days =
    [
        "", "First", "Second", "Third", "Fourth", "Fifth", "Sixth", "Seventh", "Eighth", "Ninth", "Tenth", "Eleventh",
        "Twelfth", "Thirteenth", "Fourteenth", "Fifteenth", "Sixteenth", "Seventeenth", "Eighteenth", "Nineteenth",
        "Twentieth", "Twenty-first", "Twenty-second", "Twenty-third", "Twenty-fourth", "Twenty-fifth", "Twenty-sixth",
        "Twenty-seventh", "Twenty-eighth", "Twenty-ninth", "Thirtieth", "Thirty-first",
    ];

    public static string For(DateOnly date) =>
        $"{Days[date.Day]} {CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(date.Month)} {Year(date.Year)}";

    // The number words of receipts, without their rupees.
    private static string Year(int year) => AmountInWords.For(Money.FromRupees(year))["Rupees ".Length..^" Only".Length];
}
