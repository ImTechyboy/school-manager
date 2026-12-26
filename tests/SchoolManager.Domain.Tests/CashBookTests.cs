using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TASK-038: the sums of the daily book (RULE-30).</summary>
public sealed class CashBookTests
{
    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    private static CashEntry Entry(CashKind kind, long rupees) => new(kind, Rupees(rupees));

    // TEST-106: the worked example of TEST_PLAN.md section 4.
    [Fact]
    public void The_worked_example_expects_10700()
    {
        CashEntry[] day =
        [
            Entry(CashKind.Receipt, 4000),
            Entry(CashKind.Receipt, 2000),
            Entry(CashKind.Refund, 500),
            Entry(CashKind.Expense, 800),
            Entry(CashKind.ToBank, 5000),
            Entry(CashKind.Added, 1000),
        ];

        Assert.Equal(Rupees(7000), CashBook.In(day));
        Assert.Equal(Rupees(6300), CashBook.Out(day));
        Assert.Equal(Rupees(10700), CashBook.Expected(Rupees(10000), day));
        Assert.Equal(Rupees(-50), CashBook.Gap(Rupees(10700), Rupees(10650)));
    }

    [Fact]
    public void A_day_with_nothing_expects_what_it_opened_with()
    {
        Assert.Equal(Rupees(300), CashBook.Expected(Rupees(300), []));
        Assert.Equal(Money.Zero, CashBook.Expected(Money.Zero, []));
    }

    [Theory]
    [InlineData(CashKind.Receipt, true)]
    [InlineData(CashKind.ReceiptCancelled, false)]
    [InlineData(CashKind.Refund, false)]
    [InlineData(CashKind.Expense, false)]
    [InlineData(CashKind.ExpenseCancelled, true)]
    [InlineData(CashKind.Salary, false)]
    [InlineData(CashKind.Advance, false)]
    [InlineData(CashKind.ToBank, false)]
    [InlineData(CashKind.ToBankCancelled, true)]
    [InlineData(CashKind.TakenByOwner, false)]
    [InlineData(CashKind.TakenByOwnerCancelled, true)]
    [InlineData(CashKind.Added, true)]
    [InlineData(CashKind.AddedCancelled, false)]
    public void Every_kind_is_money_in_or_money_out(CashKind kind, bool isIn)
    {
        Assert.Equal(isIn, CashBook.IsIn(kind));
        Assert.Equal(isIn ? Rupees(10) : Money.Zero, CashBook.In([Entry(kind, 10)]));
        Assert.Equal(isIn ? Money.Zero : Rupees(10), CashBook.Out([Entry(kind, 10)]));
    }

    [Fact]
    public void A_cancelled_entry_undoes_the_one_it_cancels()
    {
        CashEntry[] day =
        [
            Entry(CashKind.Receipt, 1000),
            Entry(CashKind.ReceiptCancelled, 1000),
            Entry(CashKind.Expense, 200),
            Entry(CashKind.ExpenseCancelled, 200),
            Entry(CashKind.ToBank, 300),
            Entry(CashKind.ToBankCancelled, 300),
            Entry(CashKind.Added, 400),
            Entry(CashKind.AddedCancelled, 400),
        ];

        Assert.Equal(Rupees(50), CashBook.Expected(Rupees(50), day));
    }

    [Fact]
    public void Salaries_and_advances_take_cash_out_for_Stage_3()
    {
        Assert.Equal(Rupees(4000), CashBook.Expected(Rupees(10000), [Entry(CashKind.Salary, 5000), Entry(CashKind.Advance, 1000)]));
    }
}
