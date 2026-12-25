using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-244: the GST inside the lines of a fee.</summary>
public sealed class GstPartTests
{
    [Fact]
    public void The_lines_of_a_fee_never_have_more_than_its_GST_and_the_last_one_completes_it()
    {
        var random = new Random(30);

        for (var round = 0; round < 5_000; round++)
        {
            var before = random.Next(1, 5_000);
            var gst = Rounding.Percent(Money.FromRupees(before), random.Next(0, 10_001));
            var fee = Money.FromRupees(before) + gst;
            var (paid, parts) = (Money.Zero, Money.Zero);

            while (paid < fee)
            {
                var line = Money.FromRupees(random.NextInt64(1, ((fee - paid).Paise / 100) + 1));
                var part = GstPart.Of(line, fee, gst, paid, parts);

                Assert.True(part >= Money.Zero && part <= line);
                Assert.Equal(0, part.Paise % 100);
                (paid, parts) = (paid + line, parts + part);
                Assert.True(parts <= gst);
            }

            Assert.Equal(gst, parts);
        }
    }

    [Theory]
    [InlineData(100, 90, 0, 0)] // Earlier lines already have more than their share.
    [InlineData(5, 0, 500, 5)] // They have too little, but a line never has more GST than money.
    public void A_part_stays_between_nothing_and_the_line(long line, long gstBefore, long paidBefore, long expected) =>
        Assert.Equal(
            Money.FromRupees(expected),
            GstPart.Of(Money.FromRupees(line), Money.FromRupees(1180), Money.FromRupees(180), Money.FromRupees(paidBefore), Money.FromRupees(gstBefore)));

    [Fact]
    public void A_share_is_rounded_once_and_half_a_rupee_goes_up()
    {
        Assert.Equal(Money.FromRupees(1), Rounding.Share(Money.FromRupees(1), Money.FromRupees(1), Money.FromRupees(2)));
        Assert.Equal(Money.FromRupees(0), Rounding.Share(Money.FromRupees(1), new Money(4999), Money.FromRupees(100)));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rounding.Share(Money.Zero, Money.Zero, Money.Zero));
    }
}
