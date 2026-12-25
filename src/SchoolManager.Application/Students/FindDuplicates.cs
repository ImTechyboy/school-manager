using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Students;

/// <summary>
/// Looks for the student being typed among those saved, and for brothers and sisters by a parent's
/// phone. It only suggests: staff decide.
/// </summary>
public sealed class FindDuplicates(IStudentStore store) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.Create);

    public async Task<Result<IReadOnlyList<Duplicate>>> RunAsync(CurrentUser user, DuplicateSearch search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var allowed = StudentRules.Allowed(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.FindDuplicates(search))
            : Result.Failure<IReadOnlyList<Duplicate>>(allowed.Error!);
    }

    /// <summary>A phone that is not yet complete finds nothing.</summary>
    public async Task<Result<IReadOnlyList<StudentSummary>>> SiblingsAsync(
        CurrentUser user, IReadOnlyList<string?> parentPhones, long? exceptStudentId = null)
    {
        ArgumentNullException.ThrowIfNull(parentPhones);
        var allowed = StudentRules.Allowed(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<StudentSummary>>(allowed.Error!);
        }

        var digits = parentPhones
            .Select(phone => PhoneNumber.TryDigits(phone, out var found) ? found : "")
            .Where(found => found.Length > 0)
            .Distinct()
            .ToList();

        return await Task.Run(() => store.FindByParentPhone(digits, exceptStudentId));
    }
}
