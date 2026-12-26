using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Fees;

/// <summary>One manual discount as it was given: one line, however many fees it is on.</summary>
/// <param name="BasisPoints">Null for a rupee discount.</param>
/// <param name="Amount">For each fee. Null for a percentage.</param>
/// <param name="TakenOff">What it takes off all its fees now, before GST.</param>
/// <param name="IsEnded">It no longer reaches new or unbilled fees.</param>
/// <param name="CanCancel">False once every fee it is on was paid off after it was given.</param>
public sealed record GivenDiscount(
    long Id, string FeeType, bool IsPreviousDues, int? BasisPoints, Money? Amount, DateOnly From, DateOnly To, string Reason,
    string GivenBy, DateOnly GivenOn, Money TakenOff, bool IsEnded, bool CanCancel)
{
    public bool CanEnd => !IsEnded;
}

/// <summary>What ending or cancelling a discount does.</summary>
/// <param name="Saved">False for a preview.</param>
/// <param name="Fees">Only the fees that change.</param>
/// <param name="OwesBefore">Everything the student has to pay, fees of later months too. Late fines not yet saved are not in it.</param>
public sealed record DiscountEnd(bool Saved, IReadOnlyList<DiscountLine> Fees, Money OwesBefore, Money OwesAfter);

/// <summary>The student's manual discounts, the newest first, for the Fees tab of UI-11.</summary>
public sealed class ReadDiscountsAction(IDiscountStore store) : IAction
{
    public static Permission Permission => new(Area.Discounts, Verb.Create);

    public Task<Result<IReadOnlyList<GivenDiscount>>> RunAsync(CurrentUser user, long studentId) =>
        // Reading only, although the permission is to give a discount. The student profile needs it (RULE-16).
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.List(studentId), LicenceUse.ViewSchoolData);
}

/// <summary>End discount (DEC-67): it stops for unbilled fees, and billed fees keep it.</summary>
public sealed class EndDiscountAction(IDiscountStore store) : IAction
{
    public static Permission Permission => new(Area.Discounts, Verb.Create);

    public Task<Result<DiscountEnd>> RunAsync(CurrentUser user, long discountId, string reason) =>
        DiscountEnding.EndAsync(store, Permission, user, discountId, reason, cancel: false, save: true);

    /// <summary>What it would do, without saving. It needs no reason yet.</summary>
    public Task<Result<DiscountEnd>> PreviewAsync(CurrentUser user, long discountId) =>
        DiscountEnding.EndAsync(store, Permission, user, discountId, string.Empty, cancel: false, save: false);
}

/// <summary>
/// Cancel discount (DEC-67), for one given by mistake, by a principal only: it is also taken off billed
/// fees. A fee that was paid off after the discount was given stays closed (DEC-68).
/// </summary>
public sealed class CancelDiscountAction(IDiscountStore store) : IAction
{
    public static Permission Permission => new(Area.Discounts, Verb.Approve);

    public Task<Result<DiscountEnd>> RunAsync(CurrentUser user, long discountId, string reason) =>
        DiscountEnding.EndAsync(store, Permission, user, discountId, reason, cancel: true, save: true);

    /// <summary>What it would do, without saving. It needs no reason yet.</summary>
    public Task<Result<DiscountEnd>> PreviewAsync(CurrentUser user, long discountId) =>
        DiscountEnding.EndAsync(store, Permission, user, discountId, string.Empty, cancel: true, save: false);
}

internal static class DiscountEnding
{
    public static Task<Result<DiscountEnd>> EndAsync(
        IDiscountStore store, Permission permission, CurrentUser user, long discountId, string reason, bool cancel, bool save)
    {
        var clean = TextCleaner.Clean(reason);

        return FeeSetupAccess.IfAllowedAsync(user, permission, () => save && clean.Length == 0
            ? FeeSetupAccess.Wrong<DiscountEnd>(AddDiscountAction.NoReason)
            : store.End(discountId, cancel, clean, user, save));
    }
}
