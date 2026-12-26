using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;
using SchoolManager.Domain.Time;

namespace SchoolManager.Application.DailyBook;

/// <summary>The words and rules of counting the cash (RULE-30, UI-24).</summary>
public static class CountCashRules
{
    public const string NoCount = "Enter the cash counted, in whole rupees.";
    public const string AlreadyClosed = "This day is already counted. The principal can reopen it.";
    public const string NotClosed = "This day is not counted, so there is nothing to reopen.";

    /// <summary>A day is reopened only after every later count (DEC-99), or it would take no cash anyway.</summary>
    public static string LaterCounted(DateOnly latest) =>
        $"Days up to {IndianFormat.Date(latest)} are counted too. Reopen those first, starting with the latest.";

    /// <summary>The notes that can be counted one kind at a time, in rupees. Coins are entered as one amount.</summary>
    public static IReadOnlyList<int> Notes { get; } = [500, 200, 100, 50, 20, 10];

    /// <summary>More than any school has in a box. It keeps a slip of the keys out of the records.</summary>
    public static Money Most => new(10_00_00_000 * (long)Money.PaisePerRupee);

    public static Permission Close => new(Area.CashCount, Verb.Create);

    public static Permission Reopen => new(Area.CashCount, Verb.Reopen);

    /// <summary>How far the count is from the expected cash, such as "₹50 short". Empty when they are the same.</summary>
    public static string Gap(Money gap) =>
        gap == Money.Zero ? string.Empty
        : gap < Money.Zero ? $"{IndianFormat.Rupees(Money.Zero - gap)} short"
        : $"{IndianFormat.Rupees(gap)} extra";

    public static string NeedsNote(Money gap) => $"The count is {Gap(gap)}. Enter a note that says why.";
}

/// <summary>Records the cash in the box and closes the day, so that no cash can be added to it (RULE-30, DEC-83).</summary>
public sealed class CloseDayAction(IDailyBookStore store, IClock clock) : IAction
{
    public static Permission Permission => CountCashRules.Close;

    public Task<Result<CashCount>> RunAsync(CurrentUser user, NewCount count)
    {
        ArgumentNullException.ThrowIfNull(count);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var note = TextCleaner.Clean(count.Note);
            var problem = count.Date == default ? DailyBookRules.NoDate
                : count.Date > clock.Today ? DailyBookRules.FutureDate
                : count.Date < DailyBookRules.Earliest(clock.Today) ? DailyBookRules.TooOldFor(clock.Today)
                : count.Counted < Money.Zero || count.Counted > CountCashRules.Most
                    || count.Counted.Paise % Money.PaisePerRupee != 0 ? CountCashRules.NoCount
                : note.Length > DailyBookRules.LongestNote ? DailyBookRules.TooLong
                : null;

            return problem is null
                ? store.CloseDay(count with { Note = note.Length > 0 ? note : null }, user)
                : FeeSetupAccess.Wrong<CashCount>(problem);
        });
    }
}

/// <summary>Opens a counted day again, with a reason. Only the principal may (RULE-30).</summary>
public sealed class ReopenDayAction(IDailyBookStore store) : IAction
{
    public static Permission Permission => CountCashRules.Reopen;

    public Task<Result<bool>> RunAsync(CurrentUser user, DateOnly date, string reason)
    {
        var clean = TextCleaner.Clean(reason);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => clean.Length == 0
            ? FeeSetupAccess.Wrong<bool>(DailyBookRules.NoReason)
            : clean.Length > DailyBookRules.LongestNote
                ? FeeSetupAccess.Wrong<bool>(DailyBookRules.TooLong)
                : store.ReopenDay(date, clean, user));
    }
}
