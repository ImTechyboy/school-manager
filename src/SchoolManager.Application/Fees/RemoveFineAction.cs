using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

/// <summary>Late fines that are saved (TBL-30 and TBL-32).</summary>
public interface ILateFineStore
{
    /// <param name="amount">Whole rupees above zero.</param>
    /// <param name="approval">The principal's, if one was asked for.</param>
    Result Remove(
        long studentId, DateOnly dueOn, Money amount, string reason, Approval? approval, CurrentUser user);
}

/// <summary>
/// Takes off all or part of the late fine of one due date. It counts towards the accountant's limit,
/// together with discounts (RULE-03). Above the limit the principal has to approve it.
/// </summary>
public sealed class RemoveFineAction(ILateFineStore store) : IAction
{
    public const string NoReason = "Enter the reason.";
    public const string NoAmount = "Enter the amount to remove, in whole rupees above zero.";
    public const string NoFine = "There is no unpaid late fine for this due date.";
    public const string TooMuch = "This is more than the late fine that is still unpaid.";

    public static Permission Permission => new(Area.Discounts, Verb.Create);

    public async Task<Result> RunAsync(
        CurrentUser user, long studentId, DateOnly dueOn, Money amount, string? reason, Approval? approval = null)
    {
        var clean = TextCleaner.Clean(reason);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () =>
        {
            if (amount <= Money.Zero || amount.Paise % Money.PaisePerRupee != 0)
            {
                return FeeSetupAccess.Wrong<bool>(NoAmount);
            }

            return clean.Length == 0
                ? FeeSetupAccess.Wrong<bool>(NoReason)
                : FeeSetupAccess.Done(store.Remove(studentId, dueOn, amount, clean, approval, user));
        });
    }
}
