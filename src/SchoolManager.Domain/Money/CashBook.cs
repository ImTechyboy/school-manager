// The folder is Money/, but a namespace called Money would hide the type called Money.
namespace SchoolManager.Domain.Amounts;

/// <summary>What happened to the cash box. Each kind is money in or money out (RULE-30).</summary>
public enum CashKind
{
    /// <summary>A receipt paid in cash.</summary>
    Receipt,

    /// <summary>A cash receipt that was cancelled. It is counted on the day it was cancelled, never on its own day.</summary>
    ReceiptCancelled,

    Refund,

    Expense,

    /// <summary>A cash expense that was cancelled, on the day it was cancelled.</summary>
    ExpenseCancelled,

    /// <summary>Stage 3: salaries paid in cash. Nothing makes these yet.</summary>
    Salary,

    /// <summary>An advance paid to a staff member in cash (TASK-074).</summary>
    Advance,

    /// <summary>A cash advance that was cancelled, on the day it was cancelled. It gives the money back to the box.</summary>
    AdvanceCancelled,

    /// <summary>Cash taken to the bank.</summary>
    ToBank,

    /// <summary>A cash movement that was cancelled, on the day it was cancelled. It gives the money back to the box.</summary>
    ToBankCancelled,

    /// <summary>Cash taken by the owner.</summary>
    TakenByOwner,

    TakenByOwnerCancelled,

    /// <summary>Cash added to the box.</summary>
    Added,

    /// <summary>Added cash that was cancelled, on the day it was cancelled. It takes the money out of the box.</summary>
    AddedCancelled,
}

/// <summary>One amount of cash in or out of the box.</summary>
public readonly record struct CashEntry(CashKind Kind, Money Amount);

/// <summary>
/// The daily book's sums (RULE-30). Expected cash = opening + cash in - cash out. Money that does not touch the
/// box (UPI, card, bank and cheques) never comes in here. It is shown in its own totals.
/// </summary>
public static class CashBook
{
    /// <summary>True for money that goes into the box, false for money that leaves it.</summary>
    public static bool IsIn(CashKind kind) => kind switch
    {
        CashKind.Receipt or CashKind.ExpenseCancelled or CashKind.ToBankCancelled or CashKind.AdvanceCancelled
            or CashKind.TakenByOwnerCancelled or CashKind.Added => true,
        CashKind.ReceiptCancelled or CashKind.Refund or CashKind.Expense or CashKind.Salary or CashKind.Advance
            or CashKind.ToBank or CashKind.TakenByOwner or CashKind.AddedCancelled => false,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static Money In(IEnumerable<CashEntry> entries) => Sum(entries, isIn: true);

    public static Money Out(IEnumerable<CashEntry> entries) => Sum(entries, isIn: false);

    /// <summary>The cash that should be in the box at the end of the day.</summary>
    public static Money Expected(Money opening, IEnumerable<CashEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var list = entries.ToList();

        return opening + In(list) - Out(list);
    }

    /// <summary>Counted less expected: negative when the box is short.</summary>
    public static Money Gap(Money expected, Money counted) => counted - expected;

    private static Money Sum(IEnumerable<CashEntry> entries, bool isIn)
    {
        ArgumentNullException.ThrowIfNull(entries);

        return entries.Where(entry => IsIn(entry.Kind) == isIn).Aggregate(Money.Zero, (sum, entry) => sum + entry.Amount);
    }
}
