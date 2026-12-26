using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

// Not "Application.Settings": that name would hide the Settings class in Application.Common.
namespace SchoolManager.Application.SchoolSettings;

/// <summary>One class, such as "Class 8".</summary>
/// <param name="Used">False if the school has hidden it.</param>
public sealed record ClassRow(long Id, string Name, bool Used, long Version = 1);

public sealed record StreamRow(long Id, string Name);

/// <summary>One section of a class in the current year, such as "A" of Class 11 Science.</summary>
public sealed record SectionRow(long ClassId, long? StreamId, string Name, long Id = 0, long Version = 0);

/// <summary>What UI-42 shows under "Classes".</summary>
/// <param name="Year">The current school year, or null before it has been set up.</param>
/// <param name="Classes">In their order, Nursery first.</param>
public sealed record ClassSetup(
    string? Year,
    IReadOnlyList<ClassRow> Classes,
    IReadOnlyList<StreamRow> Streams,
    IReadOnlyList<SectionRow> Sections);

/// <summary>One press of Save.</summary>
/// <param name="Used">Every class that is ticked. The others are hidden, never deleted.</param>
public sealed record ClassChanges(IReadOnlyCollection<long> Used, IReadOnlyList<SectionRow> NewSections)
{
    /// <summary>
    /// The row version of each class as the page read it. If one has changed since, nothing is saved
    /// (DEC-47).
    /// </summary>
    public IReadOnlyDictionary<long, long>? ReadVersions { get; init; }
}

public interface IClassStore
{
    Result<ClassSetup> ReadClasses();

    /// <summary>Saves everything or nothing, with a history row for each change.</summary>
    Result SaveClasses(ClassChanges changes, CurrentUser user);

    /// <summary>Corrects a section's name (DEC-45). The version is the one the page read.</summary>
    Result RenameSection(long id, long version, string name, CurrentUser user);

    /// <summary>Removes a section that nobody was ever in (DEC-45).</summary>
    Result RemoveSection(long id, long version, CurrentUser user);
}

public static class ConcurrentChange
{
    public const string Message = "Someone else changed this. Reload and try again.";
}

/// <summary>
/// Classes and subjects are the principal's to see and change: an admin gets only the settings
/// marked A, and these are not (ARCHITECTURE.md section 8).
/// </summary>
internal static class ClassSettingsAccess
{
    public static Result Check(CurrentUser user, Permission permission)
    {
        var allowed = RolePermissions.Check(user, permission);

        if (!allowed.IsSuccess)
        {
            // The check's own words, which say when it is the licence that is missing.
            return Result.Failure(allowed.Error!);
        }

        return allowed.Value == Grant.Yes
            ? Result.Success()
            : Result.Failure(new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }
}

public sealed class ReadClassesAction(IClassStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.View);

    public async Task<Result<ClassSetup>> RunAsync(CurrentUser user)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(store.ReadClasses)
            : Result.Failure<ClassSetup>(allowed.Error!);
    }
}

public sealed class SaveClassesAction(IClassStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, ClassChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var allowed = ClassSettingsAccess.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        // Spaces, invisible characters and Hindi forms, as RULE-44 asks.
        var sections = changes.NewSections.Select(section => section with { Name = TextCleaner.Clean(section.Name) }).ToList();

        if (sections.Any(section => section.Name.Length == 0))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, "Enter the section's name."));
        }

        return await Task.Run(() => store.SaveClasses(changes with { NewSections = sections }, user));
    }
}

public sealed class RenameSectionAction(IClassStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, string name)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TextCleaner.Clean(name);

        return clean.Length == 0
            ? Result.Failure(new AppError(AppErrorKind.Input, "Enter the section's name."))
            : await Task.Run(() => store.RenameSection(id, version, clean, user));
    }
}

public sealed class RemoveSectionAction(IClassStore store) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = ClassSettingsAccess.Check(user, Permission);

        return allowed.IsSuccess ? await Task.Run(() => store.RemoveSection(id, version, user)) : allowed;
    }
}
