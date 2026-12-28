using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Students;

/// <summary>New admission (UI-12).</summary>
public sealed class AdmitStudentAction(IStudentStore store, IPhotoShrinker photos, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.Create);

    /// <param name="continueAnyway">True once staff have seen the warnings and chosen to go on.</param>
    public async Task<Result<AdmitOutcome>> RunAsync(CurrentUser user, Admission admission, bool continueAnyway = false)
    {
        ArgumentNullException.ThrowIfNull(admission);
        var allowed = StudentRules.Allowed(user, Permission);

        if (allowed.IsSuccess && (admission.Photo is not null || admission.Documents is { Count: > 0 }))
        {
            allowed = StudentRules.Allowed(user, new(Area.StudentDocuments, Verb.Create));
        }

        // Giving a bus stop needs the right to change Transport, as AssignStopAction does (BUG-571).
        if (allowed.IsSuccess && admission.BusStopId is not null)
        {
            allowed = RolePermissions.Check(user, Transport.TransportRules.Change);
        }

        if (!allowed.IsSuccess)
        {
            return Result.Failure<AdmitOutcome>(allowed.Error!);
        }

        var student = StudentRules.Tidy(admission.Student, clock.Today);

        if (!student.IsSuccess)
        {
            return Result.Failure<AdmitOutcome>(student.Error!);
        }

        var parents = StudentRules.Tidy(admission.Parents);

        if (!parents.IsSuccess)
        {
            return Result.Failure<AdmitOutcome>(parents.Error!);
        }

        if (admission.ClassSectionId is null)
        {
            return StudentRules.Refuse<AdmitOutcome>("Choose a class and section.");
        }

        var documents = StudentRules.Tidy(admission.Documents);

        if (!documents.IsSuccess)
        {
            return Result.Failure<AdmitOutcome>(documents.Error!);
        }

        return await Task.Run(() =>
        {
            var photo = StudentRules.Tidy(admission.Photo, photos);

            return photo.IsSuccess
                ? store.Admit(
                    admission with
                    {
                        Student = student.Value,
                        Parents = parents.Value,
                        Documents = documents.Value,
                        Photo = photo.Value,
                    },
                    continueAnyway,
                    user)
                : Result.Failure<AdmitOutcome>(photo.Error!);
        });
    }
}
