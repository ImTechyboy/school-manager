using System.Globalization;

namespace SchoolManager.Domain.Fees;

public enum FeeFrequency
{
    Monthly,
    Term,
    Once,
}

/// <summary>How often a fee is charged, and on which day of the month it is due.</summary>
/// <param name="DueDay">1 to 31. In a shorter month it is the last day.</param>
/// <param name="Terms">Only for <see cref="FeeFrequency.Term"/>: 2, 3 or 4.</param>
public sealed record FeeTiming(FeeFrequency Frequency, int DueDay, int Terms = 0);

/// <summary>One due date of a fee, such as "April" on 10 April 2026.</summary>
public sealed record FeeDue(string Label, DateOnly DueOn);

/// <summary>The due dates of a fee in one school year, whichever month the year starts in (TBL-27).</summary>
public static class FeeSchedule
{
    public const int LastDueDay = 31;

    private const int MonthsInYear = 12;

    /// <summary>Each spreads evenly over the 12 months.</summary>
    public static IReadOnlyList<int> TermCounts { get; } = [2, 3, 4];

    /// <param name="yearStart">The first day of the school year, which is the first of a month.</param>
    public static IReadOnlyList<FeeDue> Make(DateOnly yearStart, FeeTiming timing)
    {
        ArgumentNullException.ThrowIfNull(timing);
        ArgumentOutOfRangeException.ThrowIfLessThan(timing.DueDay, 1, nameof(timing));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(timing.DueDay, LastDueDay, nameof(timing));

        if (yearStart.Day != 1)
        {
            throw new ArgumentException("A school year starts on the first day of a month.", nameof(yearStart));
        }

        if (timing.Frequency == FeeFrequency.Term && !TermCounts.Contains(timing.Terms))
        {
            throw new ArgumentOutOfRangeException(nameof(timing), "A year has 2, 3 or 4 terms.");
        }

        FeeDue Due(int month, Func<DateOnly, string> label)
        {
            var first = yearStart.AddMonths(month);
            var day = Math.Min(timing.DueDay, DateTime.DaysInMonth(first.Year, first.Month));
            return new FeeDue(label(first), new DateOnly(first.Year, first.Month, day));
        }

        return timing.Frequency switch
        {
            FeeFrequency.Monthly => Enumerable.Range(0, MonthsInYear)
                .Select(month => Due(month, first => first.ToString("MMMM", CultureInfo.InvariantCulture)))
                .ToList(),
            FeeFrequency.Term => Enumerable.Range(0, timing.Terms)
                .Select(term => Due(
                    term * (MonthsInYear / timing.Terms),
                    _ => string.Create(CultureInfo.InvariantCulture, $"Term {term + 1}")))
                .ToList(),
            FeeFrequency.Once => [Due(0, _ => "Full year")],
            _ => throw new ArgumentOutOfRangeException(nameof(timing)),
        };
    }

    /// <summary>
    /// The timing that made these dates. The newest ones count: after a change during the year, the
    /// dates that had passed keep their old day (DEC-53).
    /// </summary>
    /// <param name="dueDates">The oldest first.</param>
    public static FeeTiming Read(FeeFrequency frequency, IReadOnlyList<DateOnly> dueDates)
    {
        ArgumentNullException.ThrowIfNull(dueDates);

        var day = 1;

        foreach (var date in dueDates.Reverse())
        {
            // An older day than the ones after it.
            if (date.Day < day)
            {
                break;
            }

            day = date.Day;

            // The last day of a month may stand for a later one, which a longer month before it tells.
            if (day < DateTime.DaysInMonth(date.Year, date.Month))
            {
                break;
            }
        }

        return new FeeTiming(frequency, day, frequency == FeeFrequency.Term ? dueDates.Count : 0);
    }
}
