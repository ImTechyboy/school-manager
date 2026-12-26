using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

/// <summary>RULE-04.</summary>
public enum PaymentMode
{
    Cash,
    Upi,
    Cheque,
    Card,
    Bank,
}

/// <summary>One press of Save.</summary>
/// <param name="RequestId">Made once for each payment, so that the same one is never saved twice.</param>
/// <param name="Shown">The lines of the preview the user agreed to.</param>
/// <param name="Reference">Optional. Not kept for cash.</param>
/// <param name="SplitApproval">Who changed the split and why. A principal who is logged in gives their own.</param>
/// <param name="DateApproval">The same for a date before today, or a closed financial year (DEC-70).</param>
public sealed record CollectFee(
    Guid RequestId,
    Payment Payment,
    IReadOnlyList<PaymentLine> Shown,
    PaymentMode PaidBy,
    string? Reference = null,
    Approval? SplitApproval = null,
    Approval? DateApproval = null);

/// <param name="Number">Like 2026-27/0001.</param>
/// <param name="Repeated">True if the request was saved before, and this is its first receipt.</param>
public sealed record SavedReceipt(long Id, string Number, ReceiptSnapshot Print, bool Repeated = false);

/// <summary>Saves one payment completely, or not at all (RULE-27). It does not print.</summary>
public sealed class CollectFeeAction(IReceiptStore store) : IAction
{
    public const string WrongAmount = "Enter whole rupees only, like 4000.";
    public const string CountClosed =
        "The cash is counted for that date or a later one, so no cash can be added. The principal can reopen the count, or choose UPI, card, bank or cheque.";
    public const string FeesChanged = "This student's fees have changed. Please check the amounts again.";
    public const string NoSplitReason = "Enter a reason for changing the split.";
    public const string NoDateReason = "Enter a reason for the earlier date.";
    public const string ClosedYearReason = "This financial year is closed. Enter a reason for adding a receipt to it.";
    public const string DateAhead = "A receipt cannot have a date after today.";
    public const string TooEarly = "A receipt cannot have a date before the year 2000.";
    public const string UsedRequest = "This payment was already saved with other details. Please start it again.";

    /// <summary>An earlier date is a typing mistake, and the very first years have no financial year (BUG-120).</summary>
    public static DateOnly FirstDate { get; } = new(2000, 1, 1);

    public static Permission Permission => new(Area.FeeCollection, Verb.Create);

    /// <summary>A changed split and an earlier date need the same permission (DEC-70).</summary>
    public static Permission Special => new(Area.ReceiptSplit, Verb.Approve);

    public Task<Result<SavedReceipt>> RunAsync(CurrentUser user, CollectFee fee)
    {
        ArgumentNullException.ThrowIfNull(fee);

        return FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (fee.Payment.Amount <= Money.Zero || fee.Payment.Amount.Paise % Money.PaisePerRupee != 0)
            {
                return FeeSetupAccess.Wrong<SavedReceipt>(WrongAmount);
            }

            var reference = fee.PaidBy == PaymentMode.Cash ? "" : TextCleaner.Clean(fee.Reference);

            return store.Save(fee with { Reference = reference.Length > 0 ? reference : null }, user);
        });
    }

    /// <summary>Checks that a principal agreed, and gives who it was with the reason.</summary>
    public static Result<Approval> Approved(CurrentUser user, Approval? approval, string noReason)
    {
        var by = approval?.By ?? user;

        if (!RolePermissions.Check(by, Special).IsSuccess)
        {
            return Result.Failure<Approval>(new AppError(AppErrorKind.Permission, PrincipalApproval.NotPrincipal));
        }

        var reason = TextCleaner.Clean(approval?.Reason);

        return reason.Length == 0
            ? FeeSetupAccess.Wrong<Approval>(noReason)
            : Result.Success(new Approval(by, reason));
    }
}
