using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;
using SchoolManager.Domain.Time;

namespace SchoolManager.Application.DailyBook;

/// <summary>The words and rules of the daily book (RULE-30, RULE-31).</summary>
public static class DailyBookRules
{
    public const string NoCategory = "Choose the kind of expense.";
    public const string NoPaidTo = "Enter who was paid.";
    public const string NoAmount = "Enter the amount, in whole rupees.";
    public const string NoReason = "Enter the reason.";
    public const string WrongMode = "Choose how it was paid.";
    public const string FutureDate = "The date cannot be after today.";
    public const string NoDate = "Choose the date.";
    public const string TooOld = "That date is too long ago.";
    public const string CancelClosed = "Today's cash count is closed, so a cash entry cannot be cancelled today.";
    public const string SalaryEntry = "This is a salary payment. Take it back from the payslip in Payroll, so the salary register stays right.";
    public const string NotFound = "This entry was not found.";
    public const string NoCategoryFound = "This kind of expense is no longer in use. Please choose another.";
    public const string AlreadyCancelled = "This entry is already cancelled.";
    public const string OnlyToday = "This entry was made on an earlier day. Only the principal can cancel it.";
    public const string CountClosed = "The cash is counted for that date or a later one, so no cash can be added. The principal can reopen the count, or choose UPI, card, bank or cheque.";
    public const string MoveClosed = "Today's cash is counted, so no cash can be moved. The principal can reopen the count.";
    public const string TooLong = "That is too long. Please shorten it.";

    public const int LongestName = 120;
    public const int LongestNote = 300;

    public static Permission View => new(Area.DailyBook, Verb.View);

    public static Permission Create => new(Area.DailyBook, Verb.Create);

    public static Permission Cancel => new(Area.DailyBook, Verb.Cancel);

    /// <summary>The modes an expense can be paid in.</summary>
    public static IReadOnlyList<PaymentMode> ExpenseModes { get; } =
        [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Cheque, PaymentMode.Card, PaymentMode.Bank];

    /// <summary>The first date an expense can have: the start of the financial year before this one.</summary>
    public static DateOnly Earliest(DateOnly today) => FinancialYear.For(today).Start.AddYears(-1);

    /// <summary>What is said of a date before <see cref="Earliest"/>.</summary>
    public static string TooOldFor(DateOnly today) => $"{TooOld} Choose {IndianFormat.Date(Earliest(today))} or later.";

    /// <summary>What a line of the book is called, on the screen and on paper.</summary>
    public static string Words(BookEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var words = entry.Source switch
        {
            BookSource.Receipt => $"Receipt {entry.Number}",
            BookSource.Refund => $"Refund {entry.Number}",
            BookSource.Expense => $"Expense {entry.Number}",
            _ => entry.About,
        };

        return entry.IsReversal ? $"{words}, cancelled" : words;
    }

    /// <summary>The words for a kind of cash movement.</summary>
    public static string Name(MovementKind kind) => kind switch
    {
        MovementKind.ToBank => "Cash to bank",
        MovementKind.Added => "Cash added",
        MovementKind.TakenByOwner => "Cash taken by the owner",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Why this user cannot cancel an entry, or null if they can. The accountant can cancel on the same day, and
    /// the principal at any time (RULE-31).
    /// </summary>
    /// <param name="madeOn">The PC's local date on which it was entered.</param>
    public static string? CancelRefusal(CurrentUser user, bool isCancelled, DateOnly madeOn, DateOnly today)
    {
        var allowed = RolePermissions.Check(user, Cancel);

        return !allowed.IsSuccess ? allowed.Error!.Message
            : isCancelled ? AlreadyCancelled
            : allowed.Value == Grant.SameDay && madeOn != today ? OnlyToday
            : null;
    }
}

public sealed class ReadDailyBookAction(IDailyBookStore store) : IAction
{
    public static Permission Permission => DailyBookRules.View;

    public Task<Result<DailyBookDay>> RunAsync(CurrentUser user, DateOnly date) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.Read(date, user));
}

public sealed class ReadExpenseCategoriesAction(IDailyBookStore store) : IAction
{
    public static Permission Permission => DailyBookRules.Create;

    public Task<Result<IReadOnlyList<ExpenseCategory>>> RunAsync(CurrentUser user) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, store.Categories);
}

/// <summary>Records money paid out (RULE-31). It gets a voucher number, and is never edited or deleted.</summary>
public sealed class AddExpenseAction(IDailyBookStore store, IClock clock) : IAction
{
    public static Permission Permission => DailyBookRules.Create;

    public Task<Result<SavedExpense>> RunAsync(CurrentUser user, NewExpense expense)
    {
        ArgumentNullException.ThrowIfNull(expense);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var paidTo = TextCleaner.Clean(expense.PaidTo);
            var reference = expense.Mode == PaymentMode.Cash ? "" : TextCleaner.Clean(expense.Reference);
            var note = TextCleaner.Clean(expense.Note);
            var problem = expense.CategoryId <= 0 ? DailyBookRules.NoCategory
                : paidTo.Length == 0 ? DailyBookRules.NoPaidTo
                : expense.Amount <= Money.Zero || expense.Amount.Paise % Money.PaisePerRupee != 0 ? DailyBookRules.NoAmount
                : !DailyBookRules.ExpenseModes.Contains(expense.Mode) ? DailyBookRules.WrongMode
                : expense.Date == default ? DailyBookRules.NoDate
                : expense.Date > clock.Today ? DailyBookRules.FutureDate
                : expense.Date < DailyBookRules.Earliest(clock.Today) ? DailyBookRules.TooOldFor(clock.Today)
                : paidTo.Length > DailyBookRules.LongestName || reference.Length > DailyBookRules.LongestName
                    || note.Length > DailyBookRules.LongestNote ? DailyBookRules.TooLong
                : null;

            return problem is null
                ? store.AddExpense(
                    expense with
                    {
                        PaidTo = paidTo,
                        Reference = reference.Length > 0 ? reference : null,
                        Note = note.Length > 0 ? note : null,
                    },
                    user)
                : FeeSetupAccess.Wrong<SavedExpense>(problem);
        });
    }
}

/// <summary>Records cash taken to the bank or by the owner, or added to the box (RULE-30). Always dated today.</summary>
public sealed class AddCashMovementAction(IDailyBookStore store) : IAction
{
    public static Permission Permission => DailyBookRules.Create;

    public Task<Result<long>> RunAsync(CurrentUser user, NewCashMovement movement)
    {
        ArgumentNullException.ThrowIfNull(movement);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var note = TextCleaner.Clean(movement.Note);
            var problem = !Enum.IsDefined(movement.Kind) ? DailyBookRules.NoCategory
                : movement.Amount <= Money.Zero || movement.Amount.Paise % Money.PaisePerRupee != 0 ? DailyBookRules.NoAmount
                : note.Length > DailyBookRules.LongestNote ? DailyBookRules.TooLong
                : null;

            return problem is null
                ? store.AddMovement(movement with { Note = note.Length > 0 ? note : null }, user)
                : FeeSetupAccess.Wrong<long>(problem);
        });
    }
}

/// <summary>Cancels an expense with a reason. It stays on record, and its money comes back on the day it is cancelled.</summary>
public sealed class CancelExpenseAction(IDailyBookStore store) : IAction
{
    public static Permission Permission => DailyBookRules.Cancel;

    public Task<Result<bool>> RunAsync(CurrentUser user, long id, string reason)
    {
        var clean = TextCleaner.Clean(reason);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => clean.Length == 0
            ? FeeSetupAccess.Wrong<bool>(DailyBookRules.NoReason)
            : store.CancelExpense(id, clean, user));
    }
}

/// <summary>Cancels a cash movement with a reason, like <see cref="CancelExpenseAction"/>.</summary>
public sealed class CancelCashMovementAction(IDailyBookStore store) : IAction
{
    public static Permission Permission => DailyBookRules.Cancel;

    public Task<Result<bool>> RunAsync(CurrentUser user, long id, string reason)
    {
        var clean = TextCleaner.Clean(reason);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => clean.Length == 0
            ? FeeSetupAccess.Wrong<bool>(DailyBookRules.NoReason)
            : store.CancelMovement(id, clean, user));
    }
}
