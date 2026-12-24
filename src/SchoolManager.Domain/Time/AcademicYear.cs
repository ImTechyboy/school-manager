using System.Globalization;

namespace SchoolManager.Domain.Time;

/// <summary>The school's own year, which starts in the month set in Settings (DEC-05).</summary>
public sealed record AcademicYear
{
    private AcademicYear(int startYear, int startMonth)
    {
        Start = new DateOnly(startYear, startMonth, 1);
        End = Start.AddYears(1).AddDays(-1);
    }

    public DateOnly Start { get; }

    public DateOnly End { get; }

    /// <summary>Like 2026-27. A year that runs January to December is just 2026.</summary>
    public string Label => Start.Year == End.Year
        ? Start.Year.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Start.Year}-{End.Year % 100:00}");

    public static AcademicYear For(DateOnly date, int startMonth)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(startMonth, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(startMonth, 12);

        return new(date.Month >= startMonth ? date.Year : date.Year - 1, startMonth);
    }
}
