using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Exams;

/// <summary>One main subject of a class in an exam. Marks are in hundredths, so 80 is 8000.</summary>
public sealed record ExamSubjectRow(long ClassSubjectId, string Subject, int MaxX100, int PassX100, DateOnly? Date);

/// <summary>One class in an exam, with its share and subjects (TBL-54, TBL-55).</summary>
/// <param name="StreamId">Null for a class with no streams.</param>
public sealed record ExamClassRow(
    long Id, long ClassLevelId, long? StreamId, string ClassName, int Share, long Version, bool IsLocked,
    IReadOnlyList<ExamSubjectRow> Subjects);

/// <summary>One exam of the school year, such as Half-yearly (TBL-52).</summary>
public sealed record ExamRow(long Id, string Name, long Version, IReadOnlyList<ExamClassRow> Classes);

public sealed record ExamSubjectChoice(long ClassSubjectId, string Name);

/// <summary>A class of this year that an exam can be set for, with its main subjects.</summary>
public sealed record ExamClassChoice(long ClassLevelId, long? StreamId, string Name, IReadOnlyList<ExamSubjectChoice> Subjects);

/// <summary>What the shares of all exams of a class add up to. Results can be finalised only at exactly 100 (RULE-10).</summary>
public sealed record ClassShare(long ClassLevelId, long? StreamId, string ClassName, int Total);

/// <summary>What UI-30 shows.</summary>
public sealed record ExamSetup(
    string? Year, IReadOnlyList<ExamRow> Exams, IReadOnlyList<ExamClassChoice> Classes, IReadOnlyList<ClassShare> Shares);

/// <summary>One press of Save for a class in an exam. A share of 0 to 100 is kept even if the class does not total 100 yet.</summary>
/// <param name="Version">0 for a class not yet in the exam, else the version the page read.</param>
public sealed record SaveExamClass(
    long ExamId, long ClassLevelId, long? StreamId, int Share, long Version, IReadOnlyList<ExamSubjectRow> Subjects);

public interface IExamStore
{
    Result<ExamSetup> Read();

    Result AddExam(string name, CurrentUser user);

    Result RenameExam(long id, long version, string name, CurrentUser user);

    /// <summary>Removes an exam and its classes. Refused if any mark was entered for it.</summary>
    Result RemoveExam(long id, long version, CurrentUser user);

    /// <summary>
    /// Saves the share and subjects of a class in an exam, as one history row. Refused if the class is finalised, if the
    /// shares of the class would go above 100, or if a mark already entered is above a new maximum.
    /// </summary>
    Result SaveClass(SaveExamClass change, CurrentUser user);

    Result RemoveClass(long id, long version, CurrentUser user);

    /// <summary>What the shares of this class add up to, and its name.</summary>
    Result<ClassShare> ShareOf(long classLevelId, long? streamId);

    /// <summary>The grades of the school, best first.</summary>
    Result<IReadOnlyList<GradeBand>> ReadGrades();

    Result SaveGrades(IReadOnlyList<GradeBand> bands, CurrentUser user);
}

/// <summary>Exams are set up by the principal and an admin (UI-30).</summary>
internal static class ExamAccess
{
    public static Result View(CurrentUser user) => Check(user, new Permission(Area.ExamSetup, Verb.View));

    public static Result Edit(CurrentUser user) => Check(user, new Permission(Area.ExamSetup, Verb.Edit));

    private static Result Check(CurrentUser user, Permission permission)
    {
        var allowed = RolePermissions.Check(user, permission);

        return allowed.IsSuccess ? Result.Success() : Result.Failure(allowed.Error!);
    }

    public static Result Rule(string message) => Result.Failure(new AppError(AppErrorKind.Rule, message));
}

public sealed class ReadExamSetupAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.ExamSetup, Verb.View);

    public async Task<Result<ExamSetup>> RunAsync(CurrentUser user)
    {
        var allowed = ExamAccess.View(user);

        return allowed.IsSuccess ? await Task.Run(store.Read) : Result.Failure<ExamSetup>(allowed.Error!);
    }
}

public sealed class AddExamAction(IExamStore store) : IAction
{
    public const string NoName = "Give the exam a name.";
    public const string LongName = "The exam name can have up to 60 letters.";

    public static Permission Permission => new(Area.ExamSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, string name)
    {
        var allowed = ExamAccess.Edit(user);
        var clean = TextCleaner.Clean(name);

        return !allowed.IsSuccess ? allowed
            : clean.Length == 0 ? ExamAccess.Rule(NoName)
            : clean.Length > 60 ? ExamAccess.Rule(LongName)
            : await Task.Run(() => store.AddExam(clean, user));
    }
}

public sealed class RenameExamAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.ExamSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, string name)
    {
        var allowed = ExamAccess.Edit(user);
        var clean = TextCleaner.Clean(name);

        return !allowed.IsSuccess ? allowed
            : clean.Length == 0 ? ExamAccess.Rule(AddExamAction.NoName)
            : clean.Length > 60 ? ExamAccess.Rule(AddExamAction.LongName)
            : await Task.Run(() => store.RenameExam(id, version, clean, user));
    }
}

public sealed class RemoveExamAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.ExamSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = ExamAccess.Edit(user);

        return allowed.IsSuccess ? await Task.Run(() => store.RemoveExam(id, version, user)) : allowed;
    }
}

public sealed class SaveExamClassAction(IExamStore store) : IAction
{
    public const string BadShare = "The share must be between 0 and 100.";
    public const string NoSubject = "Choose at least one subject.";
    public const string TwiceSubject = "A subject is in the list twice.";
    public const string BadMarks = "The maximum must be above 0, and the pass marks cannot be above the maximum.";

    public static Permission Permission => new(Area.ExamSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, SaveExamClass change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var allowed = ExamAccess.Edit(user);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (change.Share is < 0 or > 100)
        {
            return ExamAccess.Rule(BadShare);
        }

        if (change.Subjects.Count == 0)
        {
            return ExamAccess.Rule(NoSubject);
        }

        if (change.Subjects.Select(one => one.ClassSubjectId).Distinct().Count() != change.Subjects.Count)
        {
            return ExamAccess.Rule(TwiceSubject);
        }

        if (change.Subjects.Any(one => one.MaxX100 <= 0 || one.PassX100 < 0 || one.PassX100 > one.MaxX100))
        {
            return ExamAccess.Rule(BadMarks);
        }

        return await Task.Run(() => store.SaveClass(change, user));
    }
}

public sealed class RemoveExamClassAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.ExamSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = ExamAccess.Edit(user);

        return allowed.IsSuccess ? await Task.Run(() => store.RemoveClass(id, version, user)) : allowed;
    }
}

/// <summary>
/// The check before results of a class are finalised (RULE-10): the shares of all its exams must total exactly 100. The
/// finalising itself comes with TASK-064. The principal finalises results.
/// </summary>
public sealed class CheckSharesAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.FinalResults, Verb.Approve);

    /// <summary>"Class 8 shares total 90%. They must total 100% before results are finalised."</summary>
    public static string Message(ClassShare share)
    {
        ArgumentNullException.ThrowIfNull(share);

        return $"{share.ClassName} shares total {share.Total}%. They must total 100% before results are finalised.";
    }

    public async Task<Result> RunAsync(CurrentUser user, long classLevelId, long? streamId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure(allowed.Error!);
        }

        var share = await Task.Run(() => store.ShareOf(classLevelId, streamId));

        return !share.IsSuccess ? Result.Failure(share.Error!)
            : share.Value.Total == 100 ? Result.Success()
            : ExamAccess.Rule(Message(share.Value));
    }
}
