using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

/// <summary>What decides whether a receipt may be cancelled.</summary>
/// <param name="MadeAt">When it was saved, which can be later than the date printed on it.</param>
/// <param name="DayClosed">The cash count of the receipt's date is closed.</param>
/// <param name="CashCounted">The receipt was paid in cash, and today's count is closed.</param>
public sealed record CancelFacts(
    ReceiptStatus Status, bool IsRefunded, DateTimeOffset MadeAt, bool DayClosed, bool CashCounted = false);

/// <summary>
/// Cancels a receipt (RULE-28). It stays on record with its number, and what it paid is unpaid again.
/// The accountant may do it on the day the receipt was made, and only the principal after that.
/// </summary>
public sealed class CancelReceiptAction(IReceiptRecords records) : IAction
{
    public const string NoReason = "Enter the reason.";
    public const string NotFound = "This receipt was not found.";
    public const string AlreadyCancelled = "This receipt is already cancelled.";
    public const string HasBounced = "The cheque of this receipt bounced, so there is nothing to cancel.";
    public const string HasRefund = "Money of this receipt was paid back, so it cannot be cancelled.";
    public const string OnlyToday = "This receipt was made on an earlier day. Only the principal can cancel it.";
    public const string CountClosed = "The cash count of that day is closed. Only the principal can cancel this receipt.";

    public const string TodayCounted = 
        "Today's cash count is closed, so a cash receipt cannot be cancelled. The principal can reopen the day.";

    public static Permission Permission => new(Area.ReceiptCancel, Verb.Cancel);

    public Task<Result<ReceiptRow>> RunAsync(CurrentUser user, long receiptId, string reason)
    {
        var clean = TextCleaner.Clean(reason);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => clean.Length == 0
            ? FeeSetupAccess.Wrong<ReceiptRow>(NoReason)
            : records.Cancel(receiptId, clean, user));
    }

    /// <summary>What the page says before the reason is asked.</summary>
    /// <param name="afterLeaving">The part of it for fees after the student left (DEC-81).</param>
    public static string Warning(Money total, Money afterLeaving = default) => string.Join(' ', new[]
    {
        afterLeaving < total ? $"{IndianFormat.Rupees(total - afterLeaving)} will become unpaid again." : null,
        afterLeaving > Money.Zero ? $"{IndianFormat.Rupees(afterLeaving)} was for fees after the student left, and is not owed." : null,
        "The receipt stays on record.",
    }.OfType<string>());

    /// <summary>What the page says when it is done.</summary>
    public static string Done(Money total, Money afterLeaving = default) => afterLeaving < total
        ? $"The receipt is cancelled. {IndianFormat.Rupees(total - afterLeaving)} is unpaid again."
        : "The receipt is cancelled.";

    /// <summary>Why this user cannot cancel the receipt, or null if they can.</summary>
    /// <param name="today">The PC's local date.</param>
    /// <param name="zone">The PC's time zone. A receipt of 11:59 PM is yesterday's one minute later.</param>
    public static string? Refusal(CurrentUser user, CancelFacts receipt, DateOnly today, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed.Error!.Message;
        }

        var made = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(receipt.MadeAt, zone).DateTime);

        return receipt switch
        {
            { Status: ReceiptStatus.Cancelled } => AlreadyCancelled,
            { Status: ReceiptStatus.Bounced } => HasBounced,
            { IsRefunded: true } => HasRefund,
            _ when allowed.Value == Grant.SameDay && made != today => OnlyToday,
            // Cancelling takes the cash out of the box today, whoever does it, and today is counted (BUG-170).
            { CashCounted: true } => TodayCounted,
            { DayClosed: true } when allowed.Value == Grant.SameDay => CountClosed,
            _ => null,
        };
    }
}
