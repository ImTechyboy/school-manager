using System.Globalization;

namespace SchoolManager.Domain.Time;

/// <summary>The April to March year, used for receipt numbers and reports (DEC-05).</summary>
public sealed record FinancialYear
{
    private const int FirstMonth = 4;

    private FinancialYear(int startYear)
    {
        Start = new DateOnly(startYear, FirstMonth, 1);
        End = Start.AddYears(1).AddDays(-1);
    }

    public DateOnly Start { get; }

    public DateOnly End { get; }

    /// <summary>Like 2026-27.</summary>
    public string Label => string.Create(CultureInfo.InvariantCulture, $"{Start.Year}-{End.Year % 100:00}");

    public static FinancialYear For(DateOnly date) =>
        new(date.Month >= FirstMonth ? date.Year : date.Year - 1);
}
