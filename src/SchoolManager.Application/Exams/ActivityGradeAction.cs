using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Exams;

public sealed class ReadActivityGradesAction(IMarksStore store) : IAction
{
    public static Permission Permission => MarksAccess.View;

    public async Task<Result<ActivitySheet>> RunAsync(CurrentUser user, long examId, long classSubjectId, long sectionId)
    {
        var scope = MarksAccess.Scope(user, Permission);

        return scope.IsSuccess
            ? await Task.Run(() => store.ReadActivities(examId, classSubjectId, sectionId, scope.Value))
            : Result.Failure<ActivitySheet>(scope.Error!);
    }
}

/// <summary>The grade of a student in an activity outside the main subjects (REQ-55). A blank takes the grade away.</summary>
public sealed class ActivityGradeAction(IMarksStore store) : IAction
{
    public static Permission Permission => MarksAccess.Edit;

    public async Task<Result<long>> RunAsync(CurrentUser user, long examId, long classSubjectId, long sectionId, long enrolmentId, long version, string? grade)
    {
        var scope = MarksAccess.Scope(user, Permission);

        if (!scope.IsSuccess)
        {
            return Result.Failure<long>(scope.Error!);
        }

        var clean = TextCleaner.Clean(grade);

        return await Task.Run(() => store.SaveActivityGrade(
            examId, classSubjectId, sectionId, enrolmentId, version, clean.Length == 0 ? null : clean, scope.Value, user));
    }
}
