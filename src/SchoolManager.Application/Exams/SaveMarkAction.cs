using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Exams;

/// <summary>
/// One line of the marks grid, saved when it is left (UI-31, RULE-10). A teacher enters marks only for their own subjects and
/// sections. Medical, retest and grace marks need the principal, and grace needs a reason.
/// </summary>
public sealed class SaveMarkAction(IMarksStore store) : IAction
{
    public const string NeedsPrincipal = "Only the principal can approve a medical paper, a retest or grace marks.";
    public const string NeedsReason = "Give the reason for the grace marks.";
    public const string NeedsMarks = "Type the marks.";
    public const string NoMarksHere = "This status has no marks. Clear the marks box.";

    public static Permission Permission => MarksAccess.Edit;

    /// <summary>"The maximum is 80."</summary>
    public static string Maximum(int maxX100) => $"The maximum is {Format(maxX100)}.";

    public static string Format(int x100) => (x100 / 100m).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<Result<long>> RunAsync(CurrentUser user, long examSubjectId, long sectionId, long enrolmentId, long version, MarkEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var scope = MarksAccess.Scope(user, Permission);

        if (!scope.IsSuccess)
        {
            return Result.Failure<long>(scope.Error!);
        }

        var principal = MarksAccess.IsPrincipal(user);
        var clean = entry with { GraceReason = TextCleaner.Clean(entry.GraceReason) is { Length: > 0 } reason ? reason : null };

        if (clean.MarksX100 is < 0 || clean.GraceX100 < 0)
        {
            return MarksAccess.Rule("Marks cannot be below 0.");
        }

        if (clean.Status is MarkStatus.Scored or MarkStatus.Retest && clean.MarksX100 is null)
        {
            return MarksAccess.Rule(NeedsMarks);
        }

        if (clean.Status is MarkStatus.NotEntered or MarkStatus.Absent or MarkStatus.Medical && clean.MarksX100 is not null)
        {
            return MarksAccess.Rule(NoMarksHere);
        }

        if ((clean.Status is MarkStatus.Medical or MarkStatus.Retest || clean.GraceX100 > 0) && !principal)
        {
            return MarksAccess.Rule(NeedsPrincipal);
        }

        if (clean.GraceX100 > 0 && clean.GraceReason is null)
        {
            return MarksAccess.Rule(NeedsReason);
        }

        if (clean.GraceX100 > 0 && clean.Status is not (MarkStatus.Scored or MarkStatus.Retest))
        {
            return MarksAccess.Rule("Grace marks need marks to add to.");
        }

        if (clean.GraceReason is { Length: > 200 })
        {
            return MarksAccess.Rule("The reason can have up to 200 letters.");
        }

        return await Task.Run(() => store.SaveMark(examSubjectId, sectionId, enrolmentId, version, clean, principal, scope.Value, user));
    }
}
