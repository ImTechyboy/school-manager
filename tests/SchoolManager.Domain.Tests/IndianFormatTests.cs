using System.Globalization;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class IndianFormatTests
{
    // TEST-028 (digits).
    [Theory]
    [InlineData(2_16_400_00, "₹2,16,400")]
    [InlineData(1_25_00_000_00, "₹1,25,00,000")]
    [InlineData(0, "₹0")]
    [InlineData(1_00, "₹1")]
    [InlineData(1, "₹0.01")]
    [InlineData(10_50, "₹10.50")]
    [InlineData(999_00, "₹999")]
    [InlineData(1_000_00, "₹1,000")]
    [InlineData(1_00_000_00, "₹1,00,000")]
    [InlineData(99_99_99_999_00, "₹99,99,99,999")]
    [InlineData(-1_000_00, "-₹1,000")]
    [InlineData(long.MinValue, "-₹92,23,37,20,36,85,47,758.08")]
    public void Money_has_Indian_commas(long paise, string expected) =>
        Assert.Equal(expected, IndianFormat.Rupees(new Money(paise)));

    [Theory]
    [InlineData("4,000", 4000)]
    [InlineData("₹4000", 4000)]
    [InlineData("4000", 4000)]
    [InlineData(" ₹ 2,16,400 ", 2_16_400)]
    [InlineData("0", 0)]
    [InlineData("1", 1)]
    [InlineData("99,99,99,999", 99_99_99_999)]
    // TEST-205 (accepted). The last one is the largest amount that fits (BUG-038).
    [InlineData("2,16,400", 2_16_400)]
    [InlineData("216,400", 2_16_400)]
    [InlineData("92233720368547758", 92_233_720_368_547_758)]
    public void A_whole_rupee_box_reads_digits_commas_and_the_rupee_sign(string text, long rupees)
    {
        Assert.True(IndianFormat.TryReadRupees(text, out var amount));
        Assert.Equal(Money.FromRupees(rupees), amount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("₹")]
    [InlineData("4000.50")]
    [InlineData("-5")]
    [InlineData("4k")]
    [InlineData("४०००")]
    [InlineData("4 000")]
    [InlineData(",400")]
    [InlineData("400,")]
    [InlineData("4000₹")]
    [InlineData("999999999999999999999")]
    [InlineData("92233720368547759")]
    // TEST-205 (refused).
    [InlineData("4,50")]
    [InlineData("4000,50")]
    [InlineData("40,00")]
    [InlineData("4,,000")]
    [InlineData("1234,567")]
    [InlineData("1,2345,000")]
    public void A_whole_rupee_box_refuses_anything_else(string? text)
    {
        Assert.False(IndianFormat.TryReadRupees(text, out var amount));
        Assert.Equal(Money.Zero, amount);
        Assert.Equal("Enter whole rupees only, like 4000.", IndianFormat.WholeRupeesMessage);
    }

    [Fact]
    public void Dates_and_times_are_written_as_in_RULE_23()
    {
        var before = CultureInfo.CurrentCulture;

        try
        {
            // A PC set to another language must not change what is shown.
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            Assert.Equal("24 Dec 2026", IndianFormat.Date(new DateOnly(2026, 12, 24)));
            Assert.Equal("29 Feb 2028", IndianFormat.Date(new DateOnly(2028, 2, 29)));
            Assert.Equal("1:05 PM", IndianFormat.Time(new TimeOnly(13, 5)));
            Assert.Equal("₹2,16,400", IndianFormat.Rupees(Money.FromRupees(2_16_400)));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    // BUG-065
    [Theory]
    [InlineData(0, "0")]
    [InlineData(120, "120")]
    [InlineData(5000, "5,000")]
    [InlineData(120000, "1,20,000")]
    [InlineData(12345678, "1,23,45,678")]
    [InlineData(-120000, "-1,20,000")]
    public void Counts_are_grouped_the_Indian_way(long count, string text) =>
        Assert.Equal(text, IndianFormat.Count(count));
}
