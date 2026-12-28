using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Students;

/// <param name="RowVersion">As read, so that two people cannot overwrite each other.</param>
/// <param name="OptionalSubjectIds">Those of the new class. Not used if only the section changes.</param>
public sealed record SectionChange(
    long StudentId, long RowVersion, long? SectionId, IReadOnlyList<long>? OptionalSubjectIds = null);

/// <param name="RowVersion">As read, so that two people cannot overwrite each other.</param>
public sealed record Leaving(long StudentId, long RowVersion, DateOnly? LeftOn, string? Reason);

/// <param name="BackOn">The first day the student is in school again.</param>
public sealed record Returning(long StudentId, long RowVersion, DateOnly? BackOn);

/// <summary>Changes that also change what the student owes. Each is saved with its fees, or not at all.</summary>
public interface IStudentMoves
{
    Result ChangeSection(SectionChange change, CurrentUser user);

    Result MarkLeft(Leaving leaving, CurrentUser user);

    Result TakeBack(Returning returning, CurrentUser user);
}

/// <summary>
/// Puts a student into another section or class of this school year. The fees follow the class
/// (DEC-61, DEC-64). The roll number belonged to the old section, so it is emptied.
/// </summary>
public sealed class ChangeSectionAction(IStudentMoves moves) : IAction
{
    public const string NoSection = "Choose a class and section.";
    public const string ResultsFinalised = "The results of this student are finalised. The principal must unlock them before the section is changed.";

    public const string NewSectionFinalised = "The results of the new section are finalised. The principal must unlock them before a student joins it.";
    public const string SameSection = "The student is already in this section.";

    public static Permission Permission => new(Area.StudentDetails, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, SectionChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var allowed = StudentRules.Allowed(user, Permission);

        return !allowed.IsSuccess ? allowed
            : change.SectionId is null ? StudentRules.Refuse<bool>(NoSection)
            : await Task.Run(() => moves.ChangeSection(change, user));
    }
}
