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
    public async Task<Result> RunAsync(CurrentUser user, long studentId, Money amount) =>
        await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
            amount < Money.Zero || amount.Paise % Money.PaisePerRupee != 0
                ? FeeSetupAccess.Wrong<bool>(IndianFormat.WholeRupeesMessage)
                : FeeSetupAccess.Done(store.SavePreviousDues(studentId, amount, user)));
}
