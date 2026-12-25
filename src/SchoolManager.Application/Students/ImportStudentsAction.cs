using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Students;

public interface IImportStore
{
    /// <summary>What a file is checked against. Refused while setup is not finished.</summary>
    Result<ImportFacts> ReadFacts();

    /// <summary>The classes and the first month of fees, for the empty sheet.</summary>
    Result<SheetChoices> ReadChoices();

    /// <summary>
    /// Saves all the students with their fees and previous dues, or nothing, with the history and TBL-10.
    /// </summary>
    /// <param name="choose">Gets the facts of this moment and gives what to save, or a refusal.</param>
    /// <param name="saved">Told now and then how many are written. They count only once all of them are.</param>
    /// <param name="stop">Until the very end, stopping leaves nothing.</param>
    /// <returns>How many students were added.</returns>
    Result<int> Import(
        StudentFile file, Func<ImportFacts, Result<ImportPlan>> choose, CurrentUser user, IProgress<int>? saved,
        CancellationToken stop);
}

/// <summary>Saves the good rows of a checked file together (UI-13, RULE-36).</summary>
public sealed class ImportStudentsAction(IImportStore store, IClock clock) : IAction
{
    public const string Changed = "The students or the classes were changed after the check. Check the file again.";

    /// <summary>It also covers the previous dues in the sheet (DEC-61).</summary>
    public static Permission Permission => new(Area.StudentDetails, Verb.Create);

    /// <param name="withPossible">Also those who may be in the app already, once staff have seen them.</param>
    /// <param name="linked">The phones of the groups that staff ticked as brothers and sisters (DEC-75).</param>
    public async Task<Result<int>> RunAsync(
        CurrentUser user, ImportCheck check, bool withPossible, IReadOnlyCollection<string>? linked = null,
        IProgress<int>? saved = null, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(check);
        var allowed = StudentRules.Allowed(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<int>(allowed.Error!);
        }

        if (check.Chosen(withPossible).Count == 0)
        {
            return StudentRules.Refuse<int>("No row is ready to import.");
        }

        var groups = linked ?? [];
        return await Task.Run(() => store.Import(
            check.File,
            facts =>
            {
                // Somebody may have saved a student since. Only what staff saw is saved.
                var now = ImportCheck.Run(check.File, facts, clock.Today);
                return Same(check.Ready, now.Ready)
                    && Same(check.Possible.Select(one => one.Student), now.Possible.Select(one => one.Student))
                    && check.HasSameGroups(now, withPossible, groups)
                    && now.Plan(withPossible, groups) is { } plan
                        ? Result.Success(plan)
                        : StudentRules.Refuse<ImportPlan>(Changed);
            },
            user,
            saved,
            stop));
    }

    private static bool Same(IEnumerable<ImportStudent> before, IEnumerable<ImportStudent> now) =>
        before.Select(one => (one.Row, one.Admission.ClassSectionId)).SequenceEqual(now.Select(one => (one.Row, one.Admission.ClassSectionId)));
}

/// <summary>Saves the empty sheet, or one with only the rows to correct (UI-13).</summary>
public sealed class SaveStudentSheetAction(IStudentSheets sheets, IImportStore store) : IAction
{
    public static Permission Permission => ImportStudentsAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, string path, IReadOnlyList<ProblemRow>? rows = null)
    {
        var allowed = StudentRules.Allowed(user, Permission);

        return !allowed.IsSuccess ? allowed : await Task.Run(() =>
        {
            var choices = store.ReadChoices();
            return choices.IsSuccess ? sheets.Write(path, choices.Value, rows ?? []) : Result.Failure(choices.Error!);
        });
    }
}
