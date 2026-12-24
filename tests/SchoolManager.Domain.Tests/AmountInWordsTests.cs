using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class AmountInWordsTests
{
    // TEST-028 (words), and the RULE-23 examples.
    [Theory]
    [InlineData(2_16_400_00, "Rupees Two Lakh Sixteen Thousand Four Hundred Only")]
    [InlineData(1_25_00_000_00, "Rupees One Crore Twenty Five Lakh Only")]
    [InlineData(10_50, "Rupees Ten and Fifty Paise Only")]
    [InlineData(0, "Rupees Zero Only")]
    [InlineData(1_00, "Rupees One Only")]
    [InlineData(1, "Rupees Zero and One Paisa Only")]
    [InlineData(19_00, "Rupees Nineteen Only")]
    [InlineData(20_00, "Rupees Twenty Only")]
    [InlineData(101_00, "Rupees One Hundred One Only")]
    [InlineData(99_99_99_999_00, "Rupees Ninety Nine Crore Ninety Nine Lakh Ninety Nine Thousand Nine Hundred Ninety Nine Only")]
    [InlineData(100_00_00_000_00, "Rupees One Hundred Crore Only")]
    public void Amounts_are_written_in_Indian_words(long paise, string expected) =>
        Assert.Equal(expected, AmountInWords.For(new Money(paise)));

    [Fact]
    public void The_word_Million_is_never_produced()
    {
        long[] amounts = [10_00_000, 99_99_999, 100_00_000, 1_00_00_00_000, long.MaxValue / 100];

        Assert.All(amounts, rupees =>
        {
            var words = AmountInWords.For(Money.FromRupees(rupees));

            Assert.DoesNotContain("illion", words, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Amounts_below_zero_are_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => AmountInWords.For(new Money(-1)));
}
