using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Fees;

/// <summary>One amount for everything unpaid from before the school's fees start (RULE-26).</summary>
public sealed class PreviousDuesAction(IChargeStore store) : IAction
{
    public const string AlreadyPaid =
        "Money has already been paid towards the previous dues, so they cannot be changed. Give a discount instead.";

    public static Permission Permission => new(Area.FeeSetup, Verb.Edit);

    /// <param name="amount">Zero removes the previous dues.</param>
    /// <param name="shown">
    /// What the user saw before changing it, zero for none. If another amount is saved by now, nothing is
    /// changed (TEST-111).
    /// </param>
    public async Task<Result> RunAsync(CurrentUser user, long studentId, Money amount, Money shown) =>
        await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            amount < Money.Zero || amount.Paise % Money.PaisePerRupee != 0
                ? FeeSetupAccess.Wrong<bool>(IndianFormat.WholeRupeesMessage)
                : FeeSetupAccess.Done(store.SavePreviousDues(studentId, amount, shown, user)));
}
