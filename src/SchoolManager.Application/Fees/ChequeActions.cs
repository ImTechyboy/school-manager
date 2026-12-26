using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

public enum ChequeStatus
{
    Pending,
    Cleared,
    Bounced,

    /// <summary>The receipt was cancelled, so the cheque no longer matters.</summary>
    Cancelled,
}

/// <param name="Text">Part of a cheque number, a receipt number or a student's name.</param>
public sealed record ChequeFilter(ChequeStatus? Status = null, string? Text = null);

/// <summary>One cheque of the list.</summary>
/// <param name="ChequeNumber">Null if nobody wrote it down. It is optional (RULE-04).</param>
/// <param name="ReceivedOn">The date of the receipt.</param>
/// <param name="DaysWaiting">Null once the cheque is no longer pending.</param>
public sealed record ChequeRow(
    long ReceiptId, string ReceiptNumber, string? ChequeNumber, DateOnly ReceivedOn, string Student, Money Amount,
    ChequeStatus Status, int? DaysWaiting);

/// <param name="Any">False only when the school has no cheque at all, whatever the filters.</param>
public sealed record ChequeList(IReadOnlyList<ChequeRow> Rows, bool Any);

/// <summary>One saved line of the receipt, which is unpaid again after a bounce.</summary>
/// <param name="DueOn">Its first due date, which stays.</param>
/// <param name="EndsWithLeaving">The student left before this fee was due, so it is not owed, and neither is its late fine (DEC-81).</param>
public sealed record ReopenedFee(string Fee, string Period, DateOnly DueOn, Money Amount, bool IsFine, bool EndsWithLeaving);

/// <summary>One cheque for the drawer.</summary>
/// <param name="Fees">What the receipt paid, in its own order.</param>
/// <param name="BounceCharge">What the school adds today if it bounces. Zero means none.</param>
/// <param name="ClearRefusal">Why this user cannot mark it Cleared, or null if they can.</param>
/// <param name="BounceRefusal">Why this user cannot mark it Bounced, or null if they can.</param>
public sealed record ChequeDetails(
    ChequeRow Row, IReadOnlyList<ReopenedFee> Fees, Money BounceCharge, IReadOnlyList<ReceiptEvent> History,
    string? ClearRefusal, string? BounceRefusal);

/// <summary>Finding cheques, and marking them Cleared or Bounced.</summary>
public interface IChequeRecords
{
    /// <summary>The pending ones first, the longest waiting on top. Then the others, the newest first.</summary>
    Result<ChequeList> List(ChequeFilter filter);

    Result<ChequeDetails> ReadCheque(long receiptId, CurrentUser user);

    Result<ChequeRow> Clear(long receiptId, CurrentUser user);

    /// <param name="reason">Empty if none was given, which is allowed only for a pending cheque.</param>
    Result<ChequeRow> Bounce(long receiptId, string reason, CurrentUser user);
}

/// <summary>
/// The only changes RULE-04 allows: Pending to Cleared or Bounced by the accountant and the principal, and
/// Cleared to Bounced by the principal, with a reason. Bounced never changes.
/// </summary>
public static class ChequeRules
{
    public const string NotFound = "This cheque was not found.";
    public const string NoReason = "Enter the reason.";
    public const string AlreadyCleared = "This cheque is already cleared.";
    public const string AlreadyBounced = "This cheque has bounced. That cannot be changed.";
    public const string IsCancelled = "The receipt of this cheque is cancelled, so the cheque cannot be changed.";
    public const string HasRefund = "Money of this receipt was paid back, so the cheque cannot be marked as bounced.";
    public const string OnlyPrincipal = "This cheque is cleared. Only the principal can mark it as bounced.";

    public static string? ClearRefusal(CurrentUser user, ChequeStatus status) => Refusal(user, status)
        ?? (status == ChequeStatus.Cleared ? AlreadyCleared : null);

    public static string? BounceRefusal(CurrentUser user, ChequeStatus status, bool isRefunded) => Refusal(user, status) ?? status switch
    {
        ChequeStatus.Cleared when !RolePermissions.Check(user, new(Area.ChequeBounceAfterCleared, Verb.Edit)).IsSuccess => OnlyPrincipal,
        _ when isRefunded => HasRefund,
        _ => null,
    };

    private static string? Refusal(CurrentUser user, ChequeStatus status)
    {
        var allowed = RolePermissions.Check(user, ClearChequeAction.Permission);

        return !allowed.IsSuccess ? allowed.Error!.Message : status switch
        {
            ChequeStatus.Cancelled => IsCancelled,
            ChequeStatus.Bounced => AlreadyBounced,
            _ => null,
        };
    }
}

public sealed class ReadChequesAction(IChequeRecords records) : IAction
{
    public static Permission Permission => new(Area.FeesOwedAndReceipts, Verb.View);

    public Task<Result<ChequeList>> RunAsync(CurrentUser user, ChequeFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return FeeSetupAccess.IfAllowedAsync(user, Permission, () => records.List(filter));
    }
}

public sealed class ReadChequeAction(IChequeRecords records) : IAction
{
    public static Permission Permission => ReadChequesAction.Permission;

    public Task<Result<ChequeDetails>> RunAsync(CurrentUser user, long receiptId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => records.ReadCheque(receiptId, user));
}

/// <summary>The bank paid the cheque. No fee changes, because the dues went down when it was received.</summary>
public sealed class ClearChequeAction(IChequeRecords records) : IAction
{
    public static Permission Permission => new(Area.ChequeStatus, Verb.Edit);

    public Task<Result<ChequeRow>> RunAsync(CurrentUser user, long receiptId) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => records.Clear(receiptId, user));
}

/// <summary>
/// The bank did not pay the cheque. The receipt stops counting, so exactly the fees it paid are unpaid again
/// with their old due dates, and the school's bounce charge is added (RULE-04).
/// </summary>
public sealed class BounceChequeAction(IChequeRecords records) : IAction
{
    public static Permission Permission => ClearChequeAction.Permission;

    public Task<Result<ChequeRow>> RunAsync(CurrentUser user, long receiptId, string reason) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => records.Bounce(receiptId, TextCleaner.Clean(reason), user));
}
