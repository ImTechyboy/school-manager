using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Fees;

public enum ReceiptStatus
{
    Valid,

    /// <summary>Valid, but its cheque has not cleared yet.</summary>
    Pending,
    Cancelled,
    Bounced,
}

/// <summary>What UI-16 is asked to show. The filters work together.</summary>
/// <param name="From">The first receipt date, or null for no limit.</param>
/// <param name="To">The last receipt date, or null for no limit.</param>
/// <param name="Text">Part of a receipt number, or of the student's name now or on the receipt.</param>
public sealed record ReceiptFilter(
    DateOnly? From, DateOnly? To, PaymentMode? PaidBy = null, ReceiptStatus? Status = null, string? Text = null);

/// <summary>One receipt of the list.</summary>
/// <param name="Student">The student's name now.</param>
/// <param name="Class">As printed on the receipt. Empty if the student was in none.</param>
/// <param name="Refunded">Paid back later.</param>
/// <param name="ClassOrder">Sorts Nursery before Class 1, and Class 2 before Class 10.</param>
/// <param name="MadeAt">When it was saved, for the time of day on Home (UI-05).</param>
public sealed record ReceiptRow(
    long Id, string Number, DateOnly Date, string Student, string Class, Money Total, PaymentMode PaidBy,
    ReceiptStatus Status, string CollectedBy, Money Refunded, int ClassOrder = int.MaxValue, DateTimeOffset? MadeAt = null);

/// <summary>Receipt numbers, such as 2026-27/0001. They have more than four digits after 9999 (RULE-05).</summary>
public static class ReceiptNumber
{
    /// <summary>Sorts by the financial year, and then by the number: 9999 comes before 10000.</summary>
    public static (string Year, long Number) Order(string number)
    {
        ArgumentNullException.ThrowIfNull(number);
        var at = number.LastIndexOf('/');

        return (
            number[..Math.Max(at, 0)],
            long.TryParse(number[(at + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0);
    }
}

/// <param name="Any">False only when the school has no receipt at all, whatever the filters.</param>
public sealed record ReceiptList(IReadOnlyList<ReceiptRow> Rows, bool Any);

/// <summary>One step in the life of a receipt.</summary>
public sealed record ReceiptEvent(DateTimeOffset At, string What, string By, string? Reason);

/// <summary>One receipt for the drawer.</summary>
/// <param name="Saved">The exact lines, as they were printed.</param>
/// <param name="History">The oldest first.</param>
/// <param name="CancelRefusal">Why this user cannot cancel it now, or null if they can.</param>
/// <param name="AfterLeaving">
/// The part for fees after the student left, and for their late fines. It is not unpaid again (DEC-81).
/// </param>
/// <param name="RefundRefusal">Why this user cannot refund it now, or null if they can.</param>
/// <param name="Refunds">The vouchers of the money that was given back, the oldest first.</param>
public sealed record ReceiptDetails(
    ReceiptRow Row, ReceiptSnapshot Saved, IReadOnlyList<ReceiptEvent> History, string? CancelRefusal,
    Money AfterLeaving = default, string? RefundRefusal = null, IReadOnlyList<SavedRefund>? Refunds = null);

/// <summary>Finding and cancelling saved receipts.</summary>
public interface IReceiptRecords
{
    /// <summary>The newest first.</summary>
    Result<ReceiptList> List(ReceiptFilter filter);

    Result<ReceiptDetails> Read(long receiptId, CurrentUser user);

    /// <summary>Changes only the status, with its reason. The dues open again by themselves (RULE-28).</summary>
    Result<ReceiptRow> Cancel(long receiptId, string reason, CurrentUser user);
}

public sealed class ReadReceiptsAction(IReceiptRecords records) : IAction
{
    public const string WrongDates = "The first date is after the last date.";

    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.View);

    public Task<Result<ReceiptList>> RunAsync(CurrentUser user, ReceiptFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => filter.From > filter.To
            ? FeeSetupAccess.Wrong<ReceiptList>(WrongDates)
            : records.List(filter));
    }
}

public sealed class ReadReceiptAction(IReceiptRecords records) : IAction
{
    public static Permission Permission => ReadReceiptsAction.Permission;

    public Task<Result<ReceiptDetails>> RunAsync(CurrentUser user, long receiptId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => records.Read(receiptId, user));
}
