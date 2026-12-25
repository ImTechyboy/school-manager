using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Fees;

/// <summary>
/// A fee type that one student does not pay this year, such as Computer (TBL-28). Unbilled fees of
/// that type are cancelled, and billed ones stay owed.
/// </summary>
public sealed class OptOutAction(IChargeStore store) : IAction
{
    public const string NoReason = "Enter the reason.";

    public static Permission Permission => new(Area.FeeSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long studentId, long feeTypeId, string? reason)
    {
        var clean = TextCleaner.Clean(reason);

        return await FeeSetupAccess.IfAllowedAsync(user, Permission, () => clean.Length == 0
            ? FeeSetupAccess.Wrong<bool>(NoReason)
            : FeeSetupAccess.Done(store.OptOut(studentId, feeTypeId, clean, user)));
    }

    /// <summary>The student pays this fee type again.</summary>
    public async Task<Result> UndoAsync(CurrentUser user, long studentId, long feeTypeId) =>
        await FeeSetupAccess.IfAllowedAsync(
            user, Permission, () => FeeSetupAccess.Done(store.OptIn(studentId, feeTypeId, user)));
}
