using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.DailyBook;

/// <summary>Where a line of the daily book comes from.</summary>
public enum BookSource
{
    Receipt,
    Refund,
    Expense,
    CashMovement,
}

/// <summary>The three kinds of cash movement (TBL-40).</summary>
public enum MovementKind
{
    ToBank,
    Added,
    TakenByOwner,
}

/// <summary>One line of the daily book.</summary>
/// <param name="Id">Of the receipt, refund, expense or cash movement.</param>
/// <param name="Number">The receipt number or the voucher number. Empty for a cash movement.</param>
/// <param name="About">Who or what: the student, who was paid, or the note.</param>
/// <param name="InCash">True if it went into or out of the cash box. UPI, card, bank and cheque money does not.</param>
/// <param name="IsReversal">A cancelled receipt, expense or movement, on the day it was cancelled.</param>
/// <param name="Tag">A word beside the line, such as Pending, Cleared or Cancelled. Empty for none.</param>
/// <param name="CancelRefusal">
/// Why this user cannot cancel it. Null if they can. Empty for a line that cannot be cancelled here.
/// </param>
public sealed record BookEntry(
    BookSource Source, long Id, string Number, string About, PaymentMode Mode, Money Amount, bool IsIn, bool InCash,
    bool IsReversal, string Tag, string? CancelRefusal = "");

/// <summary>The count of the day, once it is closed (TASK-039).</summary>
public sealed record CashCount(Money Counted, Money Gap, string? Note);

/// <summary>One day of UI-22.</summary>
/// <param name="Opening">The cash of the last count (RULE-30). Zero before the first count.</param>
/// <param name="Expected">Opening + cash in - cash out.</param>
/// <param name="Upi">What came in by UPI. A receipt cancelled that day comes off it.</param>
/// <param name="ClearedCheques">The cheques that cleared that day.</param>
/// <param name="PendingCheques">
/// The cheques received that day which had neither cleared, bounced nor been cancelled by its end. They are not counted
/// as received (REQ-42).
/// </param>
/// <param name="Count">Null while the day is open.</param>
public sealed record DailyBookDay(
    DateOnly Date, Money Opening, IReadOnlyList<BookEntry> Entries, Money CashIn, Money CashOut, Money Expected,
    Money Upi, Money Card, Money Bank, Money ClearedCheques, Money PendingCheques, CashCount? Count);

/// <summary>A kind of expense (TBL-38).</summary>
public sealed record ExpenseCategory(long Id, string Name);

/// <summary>One press of Save in the expense drawer.</summary>
/// <param name="Date">Not after today.</param>
/// <param name="Reference">Optional. Not kept for cash.</param>
public sealed record NewExpense(
    DateOnly Date, long CategoryId, string PaidTo, Money Amount, PaymentMode Mode, string? Reference = null, string? Note = null);

/// <param name="Voucher">Like 2026-27/E-0001.</param>
public sealed record SavedExpense(long Id, string Voucher);

/// <summary>One press of Save in the cash drawer. Its date is always today.</summary>
public sealed record NewCashMovement(MovementKind Kind, Money Amount, string? Note = null);

/// <summary>Reading the daily book, and adding and cancelling its entries (RULE-30, RULE-31).</summary>
public interface IDailyBookStore
{
    Result<DailyBookDay> Read(DateOnly date, CurrentUser user);

    Result<IReadOnlyList<ExpenseCategory>> Categories();

    Result<SavedExpense> AddExpense(NewExpense expense, CurrentUser user);

    Result<long> AddMovement(NewCashMovement movement, CurrentUser user);

    Result<bool> CancelExpense(long id, string reason, CurrentUser user);

    Result<bool> CancelMovement(long id, string reason, CurrentUser user);
}
