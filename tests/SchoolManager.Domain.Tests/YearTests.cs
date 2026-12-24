using SchoolManager.Domain.Time;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class YearTests
{
    // TEST-029: 31 March 2027 and 1 April 2027.
    [Theory]
    [InlineData(2027, 3, 31, "2026-27", 2026)]
    [InlineData(2027, 4, 1, "2027-28", 2027)]
    [InlineData(2028, 2, 29, "2027-28", 2027)]
    [InlineData(2099, 4, 1, "2099-00", 2099)]
    public void The_financial_year_runs_April_to_March(int year, int month, int day, string label, int startYear)
    {
        var found = FinancialYear.For(new DateOnly(year, month, day));

        Assert.Equal(label, found.Label);
        Assert.Equal(new DateOnly(startYear, 4, 1), found.Start);
        Assert.Equal(new DateOnly(startYear + 1, 3, 31), found.End);
    }

    [Theory]
    [InlineData("2027-05-31", 6, "2026-27", "2026-06-01", "2027-05-31")]
    [InlineData("2027-06-01", 6, "2027-28", "2027-06-01", "2028-05-31")]
    [InlineData("2028-02-29", 3, "2027-28", "2027-03-01", "2028-02-29")]
    [InlineData("2027-03-31", 4, "2026-27", "2026-04-01", "2027-03-31")]
    [InlineData("2027-12-31", 1, "2027", "2027-01-01", "2027-12-31")]
    public void The_academic_year_starts_in_the_schools_month(
        string date, int startMonth, string label, string start, string end)
    {
        var found = AcademicYear.For(DateOnly.ParseExact(date, "yyyy-MM-dd"), startMonth);

        Assert.Equal(label, found.Label);
        Assert.Equal(DateOnly.ParseExact(start, "yyyy-MM-dd"), found.Start);
        Assert.Equal(DateOnly.ParseExact(end, "yyyy-MM-dd"), found.End);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(13)]
    public void A_month_that_does_not_exist_is_refused(int startMonth) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AcademicYear.For(new DateOnly(2027, 1, 1), startMonth));
}
