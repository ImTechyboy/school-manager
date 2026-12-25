using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-059 and TEST-235: the due dates of a fee in a school year.</summary>
public sealed class FeeScheduleTests
{
    private static readonly DateOnly April = new(2026, 4, 1);
    private static readonly DateOnly January = new(2027, 1, 1);

    // TEST-059
    [Fact]
    public void Day_31_gives_one_correct_date_in_every_month()
    {
        var dues = FeeSchedule.Make(April, new FeeTiming(FeeFrequency.Monthly, 31));

        Assert.Equal(
            [
                "2026-04-30", "2026-05-31", "2026-06-30", "2026-07-31", "2026-08-31", "2026-09-30",
                "2026-10-31", "2026-11-30", "2026-12-31", "2027-01-31", "2027-02-28", "2027-03-31",
            ],
            dues.Select(due => due.DueOn.ToString("yyyy-MM-dd")));
        Assert.Equal(
            [
                "April", "May", "June", "July", "August", "September",
                "October", "November", "December", "January", "February", "March",
            ],
            dues.Select(due => due.Label));
    }

    [Theory]
    [InlineData(28, 28)]
    [InlineData(29, 29)]
    [InlineData(30, 29)]
    [InlineData(31, 29)]
    public void February_of_a_leap_year_has_its_29th(int day, int expected) => Assert.Equal(
        new DateOnly(2028, 2, expected),
        FeeSchedule.Make(new DateOnly(2027, 4, 1), new FeeTiming(FeeFrequency.Monthly, day)).Single(due => due.Label == "February").DueOn);

    // TEST-235
    [Theory]
    [InlineData(2, new[] { 0, 6 })]
    [InlineData(3, new[] { 0, 4, 8 })]
    [InlineData(4, new[] { 0, 3, 6, 9 })]
    public void Terms_are_equal_and_due_in_their_first_month(int terms, int[] months)
    {
        foreach (var start in new[] { April, January })
        {
            var dues = FeeSchedule.Make(start, new FeeTiming(FeeFrequency.Term, 10, terms));

            Assert.Equal(months.Select(month => start.AddMonths(month).AddDays(9)), dues.Select(due => due.DueOn));
            Assert.Equal(Enumerable.Range(1, terms).Select(term => $"Term {term}"), dues.Select(due => due.Label));
        }
    }

    // TEST-235
    [Fact]
    public void A_once_only_fee_is_due_in_the_first_month()
    {
        Assert.Equal(new DateOnly(2026, 4, 10), Assert.Single(FeeSchedule.Make(April, new FeeTiming(FeeFrequency.Once, 10))).DueOn);
        Assert.Equal(new DateOnly(2027, 1, 31), Assert.Single(FeeSchedule.Make(January, new FeeTiming(FeeFrequency.Once, 31))).DueOn);
    }

    [Fact]
    public void A_year_can_start_in_any_month_and_the_day_is_read_back()
    {
        for (var month = 1; month <= 12; month++)
        {
            for (var day = 1; day <= 31; day++)
            {
                var timing = new FeeTiming(FeeFrequency.Monthly, day);
                var dues = FeeSchedule.Make(new DateOnly(2026, month, 1), timing);

                Assert.Equal(12, dues.Select(due => (due.DueOn.Year, due.DueOn.Month)).Distinct().Count());
                Assert.Equal(timing, FeeSchedule.Read(FeeFrequency.Monthly, dues.Select(due => due.DueOn).ToList()));
            }
        }
    }

    [Fact]
    public void After_a_change_the_newest_day_is_the_one_read()
    {
        var old = FeeSchedule.Make(April, new FeeTiming(FeeFrequency.Monthly, 10)).Take(9);
        var later = FeeSchedule.Make(April, new FeeTiming(FeeFrequency.Monthly, 5)).Skip(9);

        Assert.Equal(5, FeeSchedule.Read(FeeFrequency.Monthly, old.Concat(later).Select(due => due.DueOn).ToList()).DueDay);
    }

    [Theory]
    [InlineData(FeeFrequency.Monthly, 0, 0)]
    [InlineData(FeeFrequency.Monthly, 32, 0)]
    [InlineData(FeeFrequency.Term, 10, 1)]
    [InlineData(FeeFrequency.Term, 10, 5)]
    public void Impossible_timings_are_refused(FeeFrequency frequency, int day, int terms) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FeeSchedule.Make(April, new FeeTiming(frequency, day, terms)));

    [Theory]
    [InlineData("18", 1800, "18")]
    [InlineData("12.5", 1250, "12.5")]
    [InlineData(" 5.05 % ", 505, "5.05")]
    [InlineData("100", 10000, "100")]
    [InlineData("", 0, "0")]
    public void A_percentage_is_read_exactly(string typed, int basisPoints, string shown)
    {
        Assert.True(PercentText.TryRead(typed, out var read));
        Assert.Equal(basisPoints, read);
        Assert.Equal(shown, PercentText.Write(read));
    }

    [Theory]
    [InlineData("100.01")]
    [InlineData("-1")]
    [InlineData("12.345")]
    [InlineData("12,5")]
    [InlineData(".5")]
    [InlineData("%")]
    [InlineData("१८")]
    [InlineData("999999999999")]
    public void A_wrong_percentage_is_refused(string typed) => Assert.False(PercentText.TryRead(typed, out _));
}
