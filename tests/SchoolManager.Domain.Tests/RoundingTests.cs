using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class RoundingTests
{
    // TEST-027: 125.49, 125.50 and 125.51 rupees.
    [Theory]
    [InlineData(12_549, 125)]
    [InlineData(12_550, 126)]
    [InlineData(12_551, 126)]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(49, 0)]
    [InlineData(50, 1)]
    [InlineData(100, 1)]
    [InlineData(99_999_99_999_00, 99_999_99_999)]
    public void Fifty_paise_or_more_goes_up(long paise, long rupees) =>
        Assert.Equal(Money.FromRupees(rupees), Rounding.ToRupee(new Money(paise)));

    [Theory]
    // The RULE-13 example: 10% of ₹1,255 is ₹125.50, which becomes ₹126.
    [InlineData(1_255_00, 1000, 126)]
    [InlineData(1_000_00, 1800, 180)]
    [InlineData(1_255_00, 0, 0)]
    [InlineData(1_255_00, 10_000, 1255)]
    // 49.995 paise is below 50, so it must not be rounded to 50 first and then up.
    [InlineData(99_99, 50, 0)]
    [InlineData(100_00, 50, 1)]
    public void A_percentage_is_rounded_once(long paise, int basisPoints, long rupees) =>
        Assert.Equal(Money.FromRupees(rupees), Rounding.Percent(new Money(paise), basisPoints));

    [Fact]
    public void A_percentage_of_a_very_large_amount_does_not_overflow_on_the_way() =>
        Assert.Equal(
            Money.FromRupees(9_999_999_999_999),
            Rounding.Percent(Money.FromRupees(9_999_999_999_999), 10_000));

    [Fact]
    public void Amounts_below_zero_are_refused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Rounding.ToRupee(new Money(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rounding.Percent(new Money(-1), 100));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rounding.Percent(new Money(100), -1));
    }
}
