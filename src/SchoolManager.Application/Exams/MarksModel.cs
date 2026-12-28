using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Exams;

/// <summary>What one student has in one paper. A blank is "not entered" (RULE-10).</summary>
public enum MarkStatus
{
    NotEntered,
    Scored,
    Absent,
    Medical,
    Retest,
}

/// <summary>One main subject of a class in an exam, with its maximum in hundredths.</summary>
public sealed record MarkPaper(long ExamSubjectId, string Subject, int MaxX100);

/// <summary>One activity subject (not a main subject), graded and not added up.</summary>
public sealed record MarkActivity(long ClassSubjectId, string Subject);

/// <summary>A section and what the person may enter there for an exam.</summary>
/// <param name="CanRemark">True for the class teacher, anyone who takes a subject in the section, and the office.</param>
/// <param name="Locked">The results of the class are finalised, so nothing can be entered.</param>
public sealed record MarkSection(
    long SectionId, string Name, IReadOnlyList<MarkPaper> Papers, IReadOnlyList<MarkActivity> Activities, bool CanRemark, bool Locked);

public sealed record MarkExam(long ExamId, string Name, IReadOnlyList<MarkSection> Sections);

/// <summary>What UI-31 can open for this person, and the grades an activity can get.</summary>
public sealed record MarkChoices(IReadOnlyList<MarkExam> Exams, IReadOnlyList<string> Grades);

/// <summary>One line of the grid. <paramref name="Version"/> is 0 if nothing is saved for the student yet.</summary>
public sealed record MarkRow(
    long EnrolmentId, int? RollNo, string Name, MarkStatus Status, int? MarksX100, int GraceX100, string? GraceReason, long Version);

public sealed record MarkSheet(string Exam, string Section, string Subject, int MaxX100, bool Locked, IReadOnlyList<MarkRow> Rows);

/// <summary>What is typed on one line. Marks are in hundredths, so 80.5 is 8050.</summary>
public sealed record MarkEntry(MarkStatus Status, int? MarksX100, int GraceX100 = 0, string? GraceReason = null);

public sealed record ActivityRow(long EnrolmentId, int? RollNo, string Name, string? Grade, long Version);

public sealed record ActivitySheet(string Exam, string Section, string Subject, bool Locked, IReadOnlyList<ActivityRow> Rows);

public sealed record RemarkRow(long EnrolmentId, int? RollNo, string Name, string? Remark, long Version);

public sealed record RemarkSheet(string Exam, string Section, bool Locked, IReadOnlyList<RemarkRow> Rows);

/// <summary>
/// Marks, activity grades and remarks (TBL-57, TBL-58, TBL-59). A save gives the new version of the line, or 0 if it was cleared. <c>teacherUserId</c> is set for a teacher: only a section where
/// that login takes the subject (or, for remarks, teaches) can be read or saved.
/// </summary>
public interface IMarksStore
{
    Result<MarkChoices> Choices(long? teacherUserId);

    Result<MarkSheet> ReadMarks(long examSubjectId, long sectionId, long? teacherUserId);

    Result<long> SaveMark(long examSubjectId, long sectionId, long enrolmentId, long version, MarkEntry entry, bool principal, long? teacherUserId, CurrentUser user);

    Result<ActivitySheet> ReadActivities(long examId, long classSubjectId, long sectionId, long? teacherUserId);

    Result<long> SaveActivityGrade(long examId, long classSubjectId, long sectionId, long enrolmentId, long version, string? grade, long? teacherUserId, CurrentUser user);

    Result<RemarkSheet> ReadRemarks(long examId, long sectionId, long? teacherUserId);

    Result<long> SaveRemark(long examId, long sectionId, long enrolmentId, long version, string? remark, long? teacherUserId, CurrentUser user);
}

internal static class MarksAccess
{
    public static Permission View => new(Area.Marks, Verb.View);

    public static Permission Edit => new(Area.Marks, Verb.Edit);

    /// <summary>Only the principal approves a medical paper, a retest and grace marks.</summary>
    public static bool IsPrincipal(CurrentUser user) => RolePermissions.Check(user, new Permission(Area.FinalResults, Verb.Approve)).IsSuccess;

    public static Result<long?> Scope(CurrentUser user, Permission permission)
    {
        var allowed = RolePermissions.Check(user, permission);

        return allowed.IsSuccess
            ? Result.Success(TeacherScope.Id(user, allowed.Value))
            : Result.Failure<long?>(allowed.Error!);
    }

    public static Result<long> Rule(string message) => Result.Failure<long>(new AppError(AppErrorKind.Rule, message));
}

public sealed class ReadMarkChoicesAction(IMarksStore store) : IAction
{
    public static Permission Permission => MarksAccess.View;

    public async Task<Result<MarkChoices>> RunAsync(CurrentUser user)
    {
        var scope = MarksAccess.Scope(user, Permission);

        return scope.IsSuccess ? await Task.Run(() => store.Choices(scope.Value)) : Result.Failure<MarkChoices>(scope.Error!);
    }
}

public sealed class ReadMarkSheetAction(IMarksStore store) : IAction
{
    public static Permission Permission => MarksAccess.View;

    public async Task<Result<MarkSheet>> RunAsync(CurrentUser user, long examSubjectId, long sectionId)
    {
        var scope = MarksAccess.Scope(user, Permission);

        return scope.IsSuccess
            ? await Task.Run(() => store.ReadMarks(examSubjectId, sectionId, scope.Value))
            : Result.Failure<MarkSheet>(scope.Error!);
    }
}
