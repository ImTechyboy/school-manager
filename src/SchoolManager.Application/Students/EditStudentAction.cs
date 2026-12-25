using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Students;

/// <summary>Changing a saved student. The history keeps the old and the new values.</summary>
public sealed class EditStudentAction(IStudentStore store, IPhotoShrinker photos, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.Edit);

    /// <summary>The student as saved, to be changed.</summary>
    public async Task<Result<StudentRecord>> ReadAsync(CurrentUser user, long studentId)
    {
        var allowed = StudentRules.Allowed(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.Read(studentId))
            : Result.Failure<StudentRecord>(allowed.Error!);
    }

    public async Task<Result> RunAsync(CurrentUser user, StudentChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var allowed = StudentRules.Allowed(user, Permission);

        if (allowed.IsSuccess && (change.Photo is not null || change.NewDocuments is { Count: > 0 }))
        {
            allowed = StudentRules.Allowed(user, new(Area.StudentDocuments, Verb.Edit));
        }

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var student = StudentRules.Tidy(change.Student, clock.Today);

        if (!student.IsSuccess)
        {
            return student;
        }

        var parents = StudentRules.Tidy(change.Parents);

        if (!parents.IsSuccess)
        {
            return parents;
        }

        var documents = StudentRules.Tidy(change.NewDocuments);

        if (!documents.IsSuccess)
        {
            return documents;
        }

        return await Task.Run(() =>
        {
            var photo = StudentRules.Tidy(change.Photo, photos);

            return photo.IsSuccess
                ? store.Edit(
                    change with
                    {
                        Student = student.Value,
                        Parents = parents.Value,
                        NewDocuments = documents.Value,
                        Photo = photo.Value,
                    },
                    user)
                : photo;
        });
    }
}
