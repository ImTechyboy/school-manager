using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Exams;

/// <summary>One line of UI-32. <paramref name="Result"/> is the working out of today unless the class is finalised, when it is what was saved.</summary>
public sealed record StudentResult(
    long EnrolmentId, int? RollNo, string Name, ResultOutput Result, string? Decision, string? DecisionReason, long UnpaidPaise);

public sealed record ResultsSheet(
    string Section, bool Finalised, string? SharesProblem, IReadOnlyList<StudentResult> Lines, IReadOnlyList<string> NotReady)
{
    /// <summary>The students with no report card remark in the last exam (they lock with the results).</summary>
    public int NoRemark { get; init; }
}

internal static class ResultsAccess
{
    public static string Code(ResultSuggestion suggestion) => suggestion switch { ResultSuggestion.Promote => "PROMOTE", ResultSuggestion.Repeat => "REPEAT", _ => "PRINCIPAL_TO_DECIDE" };

    public static string Word(ResultSuggestion suggestion) => suggestion switch { ResultSuggestion.Promote => "Promote", ResultSuggestion.Repeat => "Repeat", _ => "Principal decides" };

    public static Permission View => new(Area.FinalResults, Verb.View);

    public static Permission Approve => new(Area.FinalResults, Verb.Approve);

    public static Result<T> Rule<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    /// <summary>The papers with no mark, one line each: "Asha Verma: Maths in Final".</summary>
    public static List<string> Missing(IEnumerable<WorkedResult> worked) =>
        [.. worked.SelectMany(item => item.Output.Missing.Select(paper => $"{item.Name}: {paper}"))];
}

public sealed class ReadResultClassesAction(IResultsStore store) : IAction
{
    public static Permission Permission => ResultsAccess.View;

    public async Task<Result<IReadOnlyList<ResultClass>>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(store.Classes) : Result.Failure<IReadOnlyList<ResultClass>>(allowed.Error!);
    }
}

/// <summary>The results of a class as they stand, with what is not ready for finalising (UI-32).</summary>
public sealed class ReadResultsAction(IResultsStore store) : IAction
{
    public static Permission Permission => ResultsAccess.View;

    public async Task<Result<ResultsSheet>> RunAsync(CurrentUser user, long sectionId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<ResultsSheet>(allowed.Error!);
        }

        return await Task.Run(() =>
        {
            var read = store.ReadInputs(sectionId);
            var saved = store.ReadSaved(sectionId);

            if (!read.IsSuccess || !saved.IsSuccess)
            {
                return Result.Failure<ResultsSheet>((read.Error ?? saved.Error)!);
            }

            var worked = WorkOutResultsAction.WorkOut(read.Value);
            var notReady = ResultsAccess.Missing(worked);
            var lines = read.Value.Students.Zip(worked, (student, item) =>
            {
                saved.Value.Students.TryGetValue(student.EnrolmentId, out var own);

                // A finalised class shows what was saved, not a new working out (BUG-395).
                var output = saved.Value.Finalised && own?.Saved is { } kept ? kept : item.Output;
                var decision = own?.Decision;

                // A decision made against an older suggestion is asked for again (BUG-389).
                if (!saved.Value.Finalised && decision is not null && own!.SavedSuggestion != ResultsAccess.Code(item.Output.Suggestion))
                {
                    notReady.Add($"{item.Name} has a new suggestion: {ResultsAccess.Word(item.Output.Suggestion)}. Decide again.");
                    decision = null;
                }
                else if (!saved.Value.Finalised && decision is null && item.Output.Outcome == ResultOutcome.NoResult && item.Output.Missing.Count == 0)
                {
                    notReady.Add($"{item.Name} has no result. Choose Promote or Repeat.");
                }

                return new StudentResult(student.EnrolmentId, student.RollNo, student.Name, output, decision, decision is null ? null : own?.Reason, own?.UnpaidPaise ?? 0);
            }).ToList();

            return Result.Success(new ResultsSheet(read.Value.Section, saved.Value.Finalised, saved.Value.SharesProblem, lines, notReady) { NoRemark = read.Value.NoRemark });
        });
    }
}

/// <summary>The principal's decision to move a student up or keep them in the class, with a reason when it differs from the suggestion (RULE-11, RULE-35).</summary>
public sealed class DecideResultAction(IResultsStore store) : IAction
{
    public static Permission Permission => ResultsAccess.Approve;

    public async Task<Result> RunAsync(CurrentUser user, long sectionId, long enrolmentId, string? decision, string? reason)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure(allowed.Error!);
        }

        // The result must be saved before there is something to decide about.
        var worked = await new WorkOutResultsAction(store).RunAsync(user, sectionId, enrolmentId);

        if (!worked.IsSuccess)
        {
            return Result.Failure(worked.Error!);
        }

        var clean = TextCleaner.Clean(reason);

        return await Task.Run(() => store.Decide(sectionId, enrolmentId, decision, clean.Length == 0 ? null : clean, user));
    }
}

/// <summary>
/// Finalises the results of a class (RULE-10). The shares must total 100, every paper must have a mark, and a student with no
/// result needs the principal's decision. A refusal names what is wrong. Only the principal does this.
/// </summary>
public sealed class FinaliseResultsAction(IResultsStore store) : IAction
{
    public static Permission Permission => ResultsAccess.Approve;

    public async Task<Result> RunAsync(CurrentUser user, long sectionId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure(allowed.Error!);
        }

        var sheet = await new ReadResultsAction(store).RunAsync(user, sectionId);

        if (!sheet.IsSuccess)
        {
            return Result.Failure(sheet.Error!);
        }

        if (sheet.Value.SharesProblem is { } shares)
        {
            return Result.Failure(new AppError(AppErrorKind.Rule, shares));
        }

        if (sheet.Value.NotReady.Count > 0)
        {
            var more = sheet.Value.NotReady.Count - 1;

            return Result.Failure(new AppError(
                AppErrorKind.Rule, $"{Sentence(sheet.Value.NotReady[0])}{(more > 0 ? $" {more} more {(more == 1 ? "is" : "are")} not ready." : string.Empty)}"));
        }

        var worked = await new WorkOutResultsAction(store).RunAsync(user, sectionId);

        return !worked.IsSuccess ? Result.Failure(worked.Error!) : await Task.Run(() => store.Finalise(sectionId, user));
    }

    /// <summary>"Asha Verma: Maths in Final" as "Maths in Final is not entered for Asha Verma."</summary>
    public static string Sentence(string line)
    {
        var parts = line.Split(": ", 2);

        return parts.Length == 2 && parts[1].Contains(" in ", StringComparison.Ordinal) ? $"{parts[1]} is not entered for {parts[0]}." : $"{line}";
    }
}

/// <summary>Opens a finalised class again, with a reason. The marks can be changed until it is finalised again.</summary>
public sealed class UnlockResultsAction(IResultsStore store) : IAction
{
    public static Permission Permission => new(Area.FinalResults, Verb.Approve);

    public const string NeedsReason = "Give a reason to unlock the results.";

    public async Task<Result> RunAsync(CurrentUser user, long sectionId, string? reason)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure(allowed.Error!);
        }

        var clean = TextCleaner.Clean(reason);

        return clean.Length == 0
            ? Result.Failure(new AppError(AppErrorKind.Input, NeedsReason))
            : await Task.Run(() => store.Unlock(sectionId, clean, user));
    }
}
