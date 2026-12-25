using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.SchoolSettings;

/// <summary>One subject of the school.</summary>
/// <param name="Activity">True for one that is graded outside the main subjects.</param>
public sealed record SubjectRow(long Id, string Name, string? HindiName, bool Activity, long Version = 0);

public sealed record NewSubject(string Name, string? HindiName, bool Activity);

/// <summary>A subject that a class studies. Names are unique, so a new one can be chosen too.</summary>
public sealed record StudiedSubject(string Name, bool Optional);

/// <summary>What UI-42 shows under "Subjects" for one class and stream in the current year.</summary>
public sealed record SubjectSetup(IReadOnlyList<SubjectRow> Subjects, IReadOnlyList<StudiedSubject> Studied)
{
    /// <summary>For each subject studied: the row version of that line, by subject id (DEC-47).</summary>
    public IReadOnlyDictionary<long, long> ReadVersions { get; init; } = new Dictionary<long, long>();
}

/// <summary>One press of Save.</summary>
/// <param name="ClassId">Null to add subjects to the school's list only.</param>
/// <param name="Studied">Everything this class and stream study, in order.</param>
public sealed record SubjectChanges(
    long? ClassId,
    long? StreamId,
    IReadOnlyList<NewSubject> NewSubjects,
    IReadOnlyList<StudiedSubject> Studied)
{
    /// <summary>
    /// <see cref="SubjectSetup.ReadVersions"/> as the page read them. If a line has been changed,
    /// added or removed since, nothing is saved (DEC-47).
    /// </summary>
    public IReadOnlyDictionary<long, long>? ReadVersions { get; init; }
}

public interface ISubjectStore
{
    Result<SubjectSetup> ReadSubjects(long? classId, long? streamId);

    /// <summary>Saves everything or nothing, with a history row for each change.</summary>
    Result SaveSubjects(SubjectChanges changes, CurrentUser user);

    Result RenameSubject(long id, long version, string name, string? hindiName, CurrentUser user);

    /// <summary>Deletes a subject never used, hides one used only in closed years (DEC-45).</summary>
    Result RemoveSubject(long id, long version, CurrentUser user);
}

public sealed class ReadSubjectsAction(ISubjectStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<SubjectSetup>> RunAsync(CurrentUser user, long? classId, long? streamId)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.ReadSubjects(classId, streamId))
            : Result.Failure<SubjectSetup>(allowed.Error!);
    }
}

public sealed class SaveSubjectsAction(ISubjectStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, SubjectChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var allowed = ClassSettingsAccess.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var added = changes.NewSubjects
            .Select(subject => subject with
            {
                Name = TextCleaner.Clean(subject.Name),
                HindiName = TextCleaner.Clean(subject.HindiName) is { Length: > 0 } hindi ? hindi : null,
            })
            .ToList();

        // Subjects are matched by name, so the chosen names are cleaned the same way.
        var studied = changes.Studied.Select(subject => subject with { Name = TextCleaner.Clean(subject.Name) }).ToList();

        if (added.Any(subject => subject.Name.Length == 0))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Enter the subject's name."));
        }

        return await Task.Run(() => store.SaveSubjects(changes with { NewSubjects = added, Studied = studied }, user));
    }
}

public sealed class RenameSubjectAction(ISubjectStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, string name, string? hindiName)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TextCleaner.Clean(name);
        var hindi = TextCleaner.Clean(hindiName) is { Length: > 0 } typed ? typed : null;

        return clean.Length == 0
            ? Result.Failure(new AppError(AppErrorKind.Input, "Enter the subject's name."))
            : await Task.Run(() => store.RenameSubject(id, version, clean, hindi, user));
    }
}

public sealed class RemoveSubjectAction(ISubjectStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(() => store.RemoveSubject(id, version, user)) : allowed;
    }
}
