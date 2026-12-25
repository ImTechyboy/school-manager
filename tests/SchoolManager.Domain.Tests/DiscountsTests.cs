using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-070 and RULE-02.</summary>
public sealed class DiscountsTests
{
    // Fee, sibling %, manual %, manual rupees, GST %, already paid; then sibling, manual, GST and to pay.
    [Theory]
    [InlineData(1000, 10, 20, null, 0, 0, 100, 180, 0, 720)] // TEST-070
    [InlineData(1000, 10, 20, null, 18, 0, 100, 180, 130, 850)] // 720 x 18% is 129.60
    [InlineData(1000, 0, 100, null, 18, 0, 0, 1000, 0, 0)]
    [InlineData(1000, 100, 20, null, 18, 0, 1000, 0, 0, 0)]
    [InlineData(1000, 10, null, 5000, 0, 0, 100, 900, 0, 0)] // More than what is left
    [InlineData(1000, 10, null, 250, 0, 0, 100, 250, 0, 650)]
    [InlineData(333, 10, 50, null, 0, 0, 33, 150, 0, 150)] // 33.30 and 150.00
    [InlineData(1000, 0, 100, null, 0, 300, 0, 700, 0, 300)] // Never below what was paid
    [InlineData(1000, 0, 100, null, 18, 590, 0, 500, 90, 590)]
    [InlineData(1000, 0, 100, null, 18, 1180, 0, 0, 180, 1180)]
    public void The_four_steps_are_taken_in_order_and_rounded(
        long fee, int siblingPercent, int? percent, int? rupees, int gst, long paid, long sibling, long manual, long gstOut, long toPay)
    {
        var gross = Money.FromRupees(fee);
        var discount = new ManualDiscount(1, percent * 100, rupees is { } amount ? Money.FromRupees(amount) : null);

        var after = Discounts.Work(
            gross, Rounding.Percent(gross, siblingPercent * 100), [discount], gst * 100, Money.FromRupees(paid));

        Assert.Equal(
            (sibling, manual, gstOut, toPay),
            (Rupees(after.Sibling), Rupees(after.Manual[0]), Rupees(after.Gst), Rupees(after.ToPay)));
    }

    [Fact]
    public void A_second_discount_is_taken_from_what_the_first_left()
    {
        var after = Discounts.Work(
            Money.FromRupees(1000), Money.Zero, [new(1, 5000, null), new(2, 5000, null), new(3, null, Money.FromRupees(900))], 0);

        Assert.Equal([500, 250, 250], after.Manual.Select(Rupees));
        Assert.Equal(Money.Zero, after.ToPay);
    }

    [Fact]
    public void Children_are_ordered_by_birth_date_and_twins_by_admission_number()
    {
        var joined = new DateOnly(2026, 4, 1);
        FamilyChild Child(long id, int born, string no) => new(id, new DateOnly(born, 1, 1), no, joined, null);
        FamilyChild[] family = [Child(1, 2014, "9"), Child(2, 2012, "7"), Child(3, 2014, "8")];

        Assert.Equal([3, 1, 2], family.Select(child => Discounts.PlaceOf(child, family, joined, true)));
    }

    [Theory]
    [InlineData(true, "2026-12-31", 2)]
    [InlineData(true, "2027-03-10", 2)]
    [InlineData(false, "2026-12-31", 2)]
    [InlineData(false, "2027-01-01", 1)]
    public void An_older_child_who_leaves_counts_to_the_year_end_or_to_the_month_end(bool keep, string due, int place)
    {
        var joined = new DateOnly(2026, 4, 1);
        var older = new FamilyChild(1, new DateOnly(2012, 1, 1), "1", joined, new DateOnly(2026, 12, 5));
        var younger = new FamilyChild(2, new DateOnly(2014, 1, 1), "2", joined, null);
        var late = younger with { EnrolmentId = 3, JoinedOn = new DateOnly(2026, 12, 6) };
        var day = DateOnly.Parse(due, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(place, Discounts.PlaceOf(younger, [older, younger], day, keep));

        // Someone who joined after that never had the discount.
        Assert.Equal(1, Discounts.PlaceOf(late, [older, late], day, keep));
    }

    [Theory]
    [InlineData(1000, 180, 0, 1800)]
    [InlineData(1000, 180, 1800, 1800)]
    [InlineData(1000, 0, 1800, 0)]
    [InlineData(0, 0, 1800, 1800)]
    public void A_billed_fee_keeps_the_rate_it_was_made_with(long amount, long gst, int today, int rate) =>
        Assert.Equal(rate, Discounts.GstRateOf(Money.FromRupees(amount), Money.FromRupees(gst), today));

    private static long Rupees(Money amount) => amount.Paise / Money.PaisePerRupee;
}
