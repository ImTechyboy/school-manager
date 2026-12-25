using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Students;

/// <summary>A student who can be linked as a brother or sister.</summary>
/// <param name="SamePhone">A parent has the same phone number, so it may well be one.</param>
public sealed record SiblingChoice(StudentSummary Student, bool SamePhone);

/// <summary>What one press of Link did.</summary>
/// <param name="Saved">False if both students already have brothers and sisters. Then staff are asked first.</param>
/// <param name="Everyone">All who are one group after it, the student included.</param>
public sealed record SiblingLink(bool Saved, IReadOnlyList<StudentSummary> Everyone);

public interface ISiblingStore
{
    /// <summary>Students who are not in the group yet: those with the same phone first, then those who fit the words.</summary>
    Result<IReadOnlyList<SiblingChoice>> FindToLink(long studentId, string? text);

    /// <summary>Links two students, with the brothers and sisters of both. Unbilled fees follow (RULE-02).</summary>
    /// <param name="agreed">Whom staff said yes to as one group, or null if nobody was asked yet.</param>
    Result<SiblingLink> Link(long studentId, long otherId, IReadOnlyCollection<long>? agreed, CurrentUser user);

    /// <summary>Takes one brother or sister out of the student's group. Unbilled fees follow.</summary>
    Result Remove(long studentId, long siblingId, CurrentUser user);
}

/// <summary>Links a saved student to a brother or sister who is in the school already (DEC-75).</summary>
public sealed class LinkSiblingAction(ISiblingStore store) : IAction
{
    public static Permission Permission => EditStudentAction.Permission;

    public async Task<Result<IReadOnlyList<SiblingChoice>>> FindAsync(CurrentUser user, long studentId, string? text)
    {
        var allowed = StudentRules.Allowed(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.FindToLink(studentId, text))
            : Result.Failure<IReadOnlyList<SiblingChoice>>(allowed.Error!);
    }

    public async Task<Result<SiblingLink>> RunAsync(
        CurrentUser user, long studentId, long otherId, IReadOnlyCollection<long>? agreed = null)
    {
        var allowed = StudentRules.Allowed(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.Link(studentId, otherId, agreed, user))
            : Result.Failure<SiblingLink>(allowed.Error!);
    }
}

/// <summary>Takes a brother or sister out of the group, for one that was linked by mistake (DEC-75).</summary>
public sealed class RemoveSiblingAction(ISiblingStore store) : IAction
{
    public static Permission Permission => EditStudentAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long studentId, long siblingId)
    {
        var allowed = StudentRules.Allowed(user, Permission);
        return allowed.IsSuccess ? await Task.Run(() => store.Remove(studentId, siblingId, user)) : allowed;
    }
}
