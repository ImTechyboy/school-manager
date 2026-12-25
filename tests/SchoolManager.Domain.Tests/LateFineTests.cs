using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-073 and the edge cases of RULE-25.</summary>
public sealed class LateFineTests
{
    private static readonly DateOnly Due = new(2026, 12, 10);
    private static readonly LateFineSettings Daily = new(FineType.Daily, Rupees(10), 5, Rupees(200));

    // TEST-073, with the due date itself
    [Theory]
    [InlineData("2026-12-10", 0)]
    [InlineData("2026-12-15", 0)]
    [InlineData("2026-12-16", 10)]
    [InlineData("2026-12-24", 90)]
    [InlineData("2027-01-04", 200)]
    [InlineData("2027-02-28", 200)]
    public void The_example_of_the_rule(string today, long rupees) =>
        Assert.Equal(Rupees(rupees), LateFine.Amount(Due, Day(today), Daily));

    [Theory]
    [InlineData("2026-12-15", 50, 0, 0)]
    [InlineData("2026-12-16", 50, 0, 50)]
    [InlineData("2027-02-28", 50, 0, 50)]
    [InlineData("2027-02-28", 50, 30, 30)]
    public void A_fixed_fine_is_the_same_every_day(string today, long amount, long maximum, long rupees) =>
        Assert.Equal(
            Rupees(rupees),
            LateFine.Amount(Due, Day(today), new LateFineSettings(FineType.Fixed, Rupees(amount), 5, Rupees(maximum))));

    [Fact]
    public void No_maximum_grows_on_and_no_fine_stays_zero()
    {
        Assert.Equal(Rupees(750), LateFine.Amount(Due, Day("2027-02-28"), Daily with { Maximum = Money.Zero }));
        Assert.Equal(Money.Zero, LateFine.Amount(Due, Day("2027-02-28"), Daily with { Type = FineType.None }));
        Assert.Equal(Money.Zero, LateFine.Amount(Due, Day("2027-02-28"), Daily with { GraceDays = int.MaxValue }));
    }

    [Fact]
    public void One_fine_for_each_due_date_and_not_for_each_fee()
    {
        var november = Due.AddMonths(-1);
        var fines = LateFine.For([Fee(Due), Fee(november), Fee(Due), Fee(Due.AddMonths(1))], [], Daily, Day("2026-12-24"));

        Assert.Equal([(november, Rupees(200)), (Due, Rupees(90))], fines.Select(fine => (fine.DueOn, fine.Owed)));
    }

    // TEST-074, without the data file
    [Fact]
    public void It_grows_until_the_last_fee_of_the_date_is_paid()
    {
        var first = Fee(Due, new FeePayment(Day("2026-12-18"), Rupees(1000)));
        var part = Fee(Due, new FeePayment(Day("2026-12-24"), Rupees(600)));
        Assert.Equal(Rupees(190), One(Day("2027-01-03"), null, Daily, first, part).Owed);

        // The receipts can come in any order.
        var full = Fee(Due, new FeePayment(Day("2026-12-24"), Rupees(600)), new FeePayment(Day("2026-12-20"), Rupees(400)));
        var saved = new SavedFine(Due, Rupees(90), Day("2026-12-24"), Money.Zero, Money.Zero);
        var fixedOn = One(Day("2027-01-03"), saved, Daily, first, full);
        Assert.Equal((Rupees(90), Day("2026-12-24")), (fixedOn.Owed, fixedOn.AsOf));
    }

    [Fact]
    public void Paid_fees_without_a_saved_fine_had_none_and_never_get_one()
    {
        var late = Fee(Due, new FeePayment(Day("2026-12-24"), Rupees(1000)));

        Assert.Empty(LateFine.For([late], [], Daily, Day("2027-02-28")));
        Assert.Equal(Rupees(200), One(Day("2027-02-28"), null, Daily, late, Fee(Due)).Owed);
    }

    [Fact]
    public void Fees_paid_in_time_or_costing_nothing_earn_no_fine()
    {
        var inTime = Fee(Due, new FeePayment(Day("2026-12-15"), Rupees(1000)));
        var free = new FinedFee(Due, Money.Zero, []);

        Assert.Empty(LateFine.For([inTime, free], [], Daily, Day("2027-02-28")));
        Assert.Empty(LateFine.For([free], [], Daily, Day("2027-02-28")));
    }

    [Fact]
    public void New_settings_never_take_back_what_was_paid_or_removed()
    {
        var saved = new SavedFine(Due, Rupees(90), Day("2026-12-24"), Rupees(40), Rupees(20));
        var today = Day("2026-12-26");

        Assert.Equal(Rupees(50), One(today, saved, Daily, Fee(Due)).Owed);

        var lower = One(today, saved, Daily with { Amount = Rupees(5) }, Fee(Due));
        Assert.Equal((Rupees(60), Money.Zero), (lower.Amount, lower.Owed));

        var none = One(today, saved, Daily with { Type = FineType.None }, Fee(Due));
        Assert.Equal((Rupees(60), Money.Zero), (none.Amount, none.Owed));
    }

    [Fact]
    public void A_saved_fine_is_fixed_when_the_fees_are_paid_and_grows_again_when_that_payment_bounces()
    {
        var saved = new SavedFine(Due, Rupees(90), Day("2026-12-24"), Money.Zero, Money.Zero);
        var other = Daily with { Amount = Rupees(15) };

        Assert.Equal(Rupees(90), One(Day("2027-01-03"), saved, other, Fee(Due, new FeePayment(Day("2026-12-24"), Rupees(1000)))).Owed);
        Assert.Equal(Rupees(190), One(Day("2027-01-03"), saved, Daily, Fee(Due)).Owed);

        // Paid again on a later day, so the saved amount of the first payment does not count any more.
        Assert.Equal(Rupees(110), One(Day("2027-01-03"), saved, Daily, Fee(Due, new FeePayment(Day("2026-12-26"), Rupees(1000)))).Owed);
    }

    [Fact]
    public void A_saved_fine_that_is_zero_now_is_still_in_the_answer()
    {
        var saved = new SavedFine(Due, Rupees(90), Day("2026-12-24"), Money.Zero, Money.Zero);

        Assert.Equal(Money.Zero, One(Day("2026-12-26"), saved, Daily with { Type = FineType.None }, Fee(Due)).Amount);
        Assert.Equal(Money.Zero, One(Day("2026-12-26"), saved, Daily).Amount);
    }

    // BUG-118
    [Fact]
    public void An_earlier_day_is_never_before_a_payment_that_is_already_saved()
    {
        var paid = Fee(Due, new FeePayment(Day("2026-12-24"), Rupees(1000)));

        var early = One(Day("2026-12-20"), null, Daily, paid, Fee(Due));
        Assert.Equal((Rupees(90), Day("2026-12-24")), (early.Amount, early.AsOf));

        // Without a later payment, the fine is the one of the receipt date.
        Assert.Equal(Rupees(50), One(Day("2026-12-20"), null, Daily, Fee(Due)).Amount);
    }

    private static FineDue One(DateOnly today, SavedFine? saved, LateFineSettings settings, params FinedFee[] fees) =>
        Assert.Single(LateFine.For(fees, saved is null ? [] : [saved], settings, today));

    private static FinedFee Fee(DateOnly dueOn, params FeePayment[] payments) => new(dueOn, Rupees(1000), payments);

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    private static DateOnly Day(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd");
}
