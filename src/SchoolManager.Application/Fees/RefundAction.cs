using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

/// <summary>One line of a receipt, as far as a refund needs it.</summary>
/// <param name="Refunded">Given back earlier.</param>
public sealed record RefundableLine(long ReceiptLineId, string Fee, string Period, Money Paid, Money Refunded)
{
    /// <summary>The most that can still be given back.</summary>
    public Money Left => Paid - Refunded;
}

/// <summary>One receipt for UI-18.</summary>
/// <param name="Refusal">Why this user cannot refund it now, or null if they can.</param>
/// <param name="HasLateFine">The school asks a late fine, so a fee that is due again can get one (DEC-87).</param>
public sealed record RefundDetails(ReceiptRow Receipt, IReadOnlyList<RefundableLine> Lines, string? Refusal, bool HasLateFine);

/// <summary>What is given back of one line.</summary>
public sealed record RefundLine(long ReceiptLineId, Money Amount, RefundEffect Effect = RefundEffect.FeeCancelled);

/// <summary>One press of Refund. Its date is always today (DEC-83).</summary>
/// <param name="RequestId">Made once for each refund, so that the same one is never saved twice.</param>
/// <param name="PaidBy">Cash, UPI or bank.</param>
/// <param name="Reference">Optional. Not kept for cash.</param>
public sealed record RefundMoney(
    Guid RequestId, long ReceiptId, IReadOnlyList<RefundLine> Lines, PaymentMode PaidBy, string Reason, string? Reference = null);

/// <param name="Number">Like 2026-27/R-0001.</param>
/// <param name="Repeated">True if the request was saved before, and this is its voucher.</param>
public sealed record SavedRefund(long Id, string Number, RefundSnapshot Print, bool Repeated = false);

public interface IRefundStore
{
    Result<RefundDetails> ReadRefund(long receiptId, CurrentUser user);

    /// <summary>Saves the refund completely, or not at all. The receipt itself never changes.</summary>
    Result<SavedRefund> Save(RefundMoney refund, CurrentUser user);
}

/// <summary>When a receipt can be refunded (RULE-06), in words for the page.</summary>
public static class RefundRules
{
    public const string OnlyPrincipal = "Only the principal can refund a receipt.";
    public const string IsCancelled = "This receipt is cancelled, so there is nothing to refund.";
    public const string HasBounced = "The cheque of this receipt bounced, so there is nothing to refund.";
    public const string IsPending = "The cheque of this receipt has not cleared yet, so it cannot be refunded.";
    public const string NothingLeft = "All the money of this receipt was paid back.";

    /// <summary>The modes money can be given back in.</summary>
    public static IReadOnlyList<PaymentMode> Modes { get; } = [PaymentMode.Cash, PaymentMode.Upi, PaymentMode.Bank];

    /// <summary>The mode the page starts on: the way it was paid, and bank for card and cheque.</summary>
    public static PaymentMode StartsOn(PaymentMode paidBy) => Modes.Contains(paidBy) ? paidBy : PaymentMode.Bank;

    /// <param name="left">What was not given back yet.</param>
    public static string? Refusal(CurrentUser user, ReceiptStatus status, Money left) => status switch
    {
        _ when RolePermissions.For(user.Role, RefundAction.Permission) == Grant.No => OnlyPrincipal,
        // A principal without a licence key is told that, and not that only the principal may.
        _ when RolePermissions.Check(user, RefundAction.Permission) is { IsSuccess: false } refused => refused.Error!.Message,
        ReceiptStatus.Cancelled => IsCancelled,
        ReceiptStatus.Bounced => HasBounced,
        ReceiptStatus.Pending => IsPending,
        _ => left > Money.Zero ? null : NothingLeft,
    };

    public static string TooMuch(RefundableLine line)
    {
        ArgumentNullException.ThrowIfNull(line);

        return line.Left > Money.Zero
            ? $"Only {IndianFormat.Rupees(line.Left)} of {line.Fee}, {line.Period} can still be paid back."
            : $"{line.Fee}, {line.Period} is already paid back.";
    }
}

public sealed class ReadRefundAction(IRefundStore store) : IAction
{
    public static Permission Permission => RefundAction.Permission;

    public Task<Result<RefundDetails>> RunAsync(CurrentUser user, long receiptId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.ReadRefund(receiptId, user));
}

/// <summary>
/// Gives money of one receipt back (RULE-06). Being logged in as the principal, with a reason, is the
/// approval: nobody else sees the page (DEC-83).
/// </summary>
public sealed class RefundAction(IRefundStore store) : IAction
{
    public const string NoAmount = "Enter what to pay back.";
    public const string WrongAmount = CollectFeeAction.WrongAmount;
    public const string WrongMode = "Choose cash, UPI or bank.";
    public const string NoReason = "Enter the reason.";
    public const string NotFound = CancelReceiptAction.NotFound;
    public const string OtherLines = "The lines of this receipt could not be read. Please open it again.";
    public const string CountClosed = "Today's cash count is closed, so no cash can be paid back today. Choose UPI or bank.";
    public const string UsedRequest = "This refund was already saved with other details. Please open the receipt again.";

    public static Permission Permission => new(Area.Refund, Verb.Create);

    public Task<Result<SavedRefund>> RunAsync(CurrentUser user, RefundMoney refund)
    {
        ArgumentNullException.ThrowIfNull(refund);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            var reason = TextCleaner.Clean(refund.Reason);
            var reference = refund.PaidBy == PaymentMode.Cash ? "" : TextCleaner.Clean(refund.Reference);
            var problem = refund.Lines.Count == 0 ? NoAmount
                : refund.Lines.Any(line => line.Amount <= Money.Zero || line.Amount.Paise % Money.PaisePerRupee != 0) ? WrongAmount
                : refund.Lines.DistinctBy(line => line.ReceiptLineId).Count() != refund.Lines.Count ? OtherLines
                : !RefundRules.Modes.Contains(refund.PaidBy) ? WrongMode
                : reason.Length == 0 ? NoReason
                : null;

            return problem is null
                ? store.Save(refund with { Reason = reason, Reference = reference.Length > 0 ? reference : null }, user)
                : FeeSetupAccess.Wrong<SavedRefund>(problem);
        });
    }
}

/// <summary>What the printing needs besides the saved voucher.</summary>
/// <param name="Logo">Null if the school has none.</param>
/// <param name="Duplicate">True for every print after the first.</param>
public sealed record RefundPrint(RefundSnapshot Saved, byte[]? Logo, bool Duplicate);

/// <summary>Prints a saved voucher on this PC's printer, in its receipt layout. Whoever prints receipts may do it.</summary>
public sealed class PrintRefundAction(IReceiptStore store, IPcSettings pc, IReceiptPaper paper) : IAction
{
    public static Permission Permission => PrintReceiptAction.Permission;

    public Task<Result<TestPrint>> RunAsync(CurrentUser user, RefundSnapshot saved, bool duplicate)
    {
        ArgumentNullException.ThrowIfNull(saved);

        return PrintReceiptAction.PrintAsync(
            user, store, pc, saved.School, (logo, here) => paper.PrintRefund(new RefundPrint(saved, logo, duplicate), here.Layout, here.Printer!));
    }
}
