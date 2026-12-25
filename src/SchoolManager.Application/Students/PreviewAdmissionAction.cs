using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Students;

/// <summary>
/// What UI-12 shows before saving: the next admission number and the year's fees of the class. It is a price
/// list and not money owed, so whoever may admit a student sees it (DEC-71).
/// </summary>
public sealed class PreviewAdmissionAction(IStudentStore store) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.Create);

    public async Task<Result<AdmissionPreview>> RunAsync(CurrentUser user, AdmissionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var allowed = StudentRules.Allowed(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.Preview(plan, user))
            : Result.Failure<AdmissionPreview>(allowed.Error!);
    }
}
