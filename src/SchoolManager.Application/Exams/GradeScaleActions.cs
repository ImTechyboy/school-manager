using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Exams;

/// <summary>The grades under Settings (RULE-34). The principal and an admin may see and change them.</summary>
public sealed class ReadGradeScaleAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.ExamSetup, Verb.View);

    public async Task<Result<IReadOnlyList<GradeBand>>> RunAsync(CurrentUser user)
    {
        var allowed = ExamAccess.View(user);

        return allowed.IsSuccess ? await Task.Run(store.ReadGrades) : Result.Failure<IReadOnlyList<GradeBand>>(allowed.Error!);
    }
}

public sealed class SaveGradeScaleAction(IExamStore store) : IAction
{
    public static Permission Permission => new(Area.ExamSetup, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, IReadOnlyList<GradeBand> bands)
    {
        ArgumentNullException.ThrowIfNull(bands);
        var allowed = ExamAccess.Edit(user);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = bands.Select(band => band with { Grade = TextCleaner.Clean(band.Grade), Remark = Remark(band.Remark) }).ToList();

        return GradeScale.Check(clean) is { } problem
            ? ExamAccess.Rule(problem)
            : await Task.Run(() => store.SaveGrades(clean, user));
    }

    private static string? Remark(string? text) => TextCleaner.Clean(text) is { Length: > 0 } clean ? clean : null;
}
