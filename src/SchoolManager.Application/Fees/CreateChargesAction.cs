using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Application.Fees;

/// <param name="Made">How many fees were made.</param>
/// <param name="Cancelled">How many unbilled fees no longer fitted the student and were cancelled.</param>
public sealed record FeesMade(int Made, int Cancelled);

/// <summary>What students owe (TBL-28 and TBL-30).</summary>
public interface IChargeStore
{
    /// <summary>Makes the fees of the current school year agree with RULE-24.</summary>
    /// <param name="studentId">Null for every student.</param>
    Result<FeesMade> Create(long? studentId, CurrentUser user);

    /// <param name="amount">Zero removes the previous dues.</param>
    Result SavePreviousDues(long studentId, Money amount, Money shown, CurrentUser user);

    Result OptOut(long studentId, long feeTypeId, string reason, CurrentUser user);

    Result OptIn(long studentId, long feeTypeId, CurrentUser user);
}

/// <summary>
/// Makes the fees a student is still missing, and cancels unbilled ones that no longer fit, for
/// example after a change of class or after leaving. Running it again changes nothing.
/// Admission does the same by itself, in one transaction with the student.
/// </summary>
public sealed class CreateChargesAction(IChargeStore store) : IAction
{
    public const string FinishSetup = "Finish setup first.";

    public static Permission Permission => new(Area.FeeSetup, Verb.Edit);

    /// <param name="studentId">Null for every student.</param>
    public Task<Result<FeesMade>> RunAsync(CurrentUser user, long? studentId = null) =>
        FeeSetupAccess.IfAllowedAsync(user, Permission, () => store.Create(studentId, user));
}
