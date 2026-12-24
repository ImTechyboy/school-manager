using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class MoneyTests
{
    [Fact]
    public void Add_subtract_multiply_and_compare_work_in_paise()
    {
        var fee = Money.FromRupees(1000);
        var paisa = new Money(1);

        Assert.Equal(new Money(100_001), fee + paisa);
        Assert.Equal(new Money(99_999), fee - paisa);
        Assert.Equal(new Money(1_200_000), fee * 12);
        Assert.Equal(new Money(-99_999), paisa - fee);
        Assert.True(paisa < fee && fee > paisa && paisa <= fee && fee >= paisa);
        Assert.True(Money.Zero.CompareTo(paisa) < 0);
    }

    [Fact]
    public void A_result_that_does_not_fit_is_refused()
    {
        var largest = new Money(long.MaxValue);

        Assert.Throws<OverflowException>(() => largest + new Money(1));
        Assert.Throws<OverflowException>(() => new Money(long.MinValue) - new Money(1));
        Assert.Throws<OverflowException>(() => largest * 2);
        Assert.Throws<OverflowException>(() => Money.FromRupees(long.MaxValue));
    }
}
