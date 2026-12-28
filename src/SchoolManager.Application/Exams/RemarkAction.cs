using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Exams;

public sealed class ReadRemarksAction(IMarksStore store) : IAction
{
    public static Permission Permission => MarksAccess.View;

    public async Task<Result<RemarkSheet>> RunAsync(CurrentUser user, long examId, long sectionId)
    {
        var scope = MarksAccess.Scope(user, Permission);

        return scope.IsSuccess
            ? await Task.Run(() => store.ReadRemarks(examId, sectionId, scope.Value))
            : Result.Failure<RemarkSheet>(scope.Error!);
    }
}

/// <summary>The remark on a student's report card, up to 300 letters (TBL-59). A blank takes the remark away.</summary>
public sealed class RemarkAction(IMarksStore store) : IAction
{
    public const string TooLong = "A remark can have up to 300 letters.";

    public static Permission Permission => MarksAccess.Edit;

    public async Task<Result<long>> RunAsync(CurrentUser user, long examId, long sectionId, long enrolmentId, long version, string? remark)
    {
        var scope = MarksAccess.Scope(user, Permission);

        if (!scope.IsSuccess)
        {
            return Result.Failure<long>(scope.Error!);
        }

        var clean = TextCleaner.Clean(remark);

        return clean.Length > 300
            ? MarksAccess.Rule(TooLong)
            : await Task.Run(() => store.SaveRemark(examId, sectionId, enrolmentId, version, clean.Length == 0 ? null : clean, scope.Value, user));
    }
}
