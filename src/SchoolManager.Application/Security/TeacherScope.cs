using SchoolManager.Application.Common;

namespace SchoolManager.Application.Security;

/// <summary>One class card of UI-07.</summary>
/// <param name="Name">"Class 8 A".</param>
/// <param name="Students">Students in the section now.</param>
/// <param name="IsClassTeacher">False if the teacher only teaches subjects there.</param>
/// <param name="Subjects">The subjects this teacher takes there. Empty for a class teacher who takes none in particular.</param>
public sealed record TeacherClass(long SectionId, string Name, int Students, bool IsClassTeacher, IReadOnlyList<string> Subjects);

/// <summary>What a teacher may open: only the sections where they are the class teacher or take a subject (TBL-15, TBL-18).</summary>
public interface ITeacherQueries
{
    /// <summary>
    /// The sections of the current school year for this login, in class order. Empty if none. If teacher logins
    /// are switched off, the refusal is <see cref="TeacherScope.Off"/>, so it takes effect at the next action.
    /// </summary>
    Result<IReadOnlyList<TeacherClass>> Classes(long userId);
}

/// <summary>
/// The limit on a teacher (REQ-16, ARCHITECTURE.md section 8). The actions apply it, never the screens.
/// A teacher sees the students of their own classes only. Fees and salaries are not part of this scope at all.
/// </summary>
public static class TeacherScope
{
    public const string LoginsOff = "Teacher logins are switched off. Ask the principal.";

    /// <summary>
    /// The login whose classes limit a query, or null if the user is not limited. Every query that reads
    /// students takes this value, so a teacher cannot ask for another class.
    /// </summary>
    public static long? Id(CurrentUser user, Grant grant)
    {
        ArgumentNullException.ThrowIfNull(user);

        return grant is Grant.OwnClasses or Grant.OwnClassesSevenDays or Grant.OwnSubjects ? user.Id : null;
    }

    /// <summary>The refusal that a teacher gets at the next action after the principal switches teacher logins off.</summary>
    public static AppError Off() => new(AppErrorKind.Permission, LoginsOff);
}

/// <summary>UI-07: the teacher's own classes as cards. Nothing about fees or salaries is read.</summary>
public sealed class ReadTeacherHomeAction(ITeacherQueries queries) : IAction
{
    public static Permission Permission => new(Area.StudentDetails, Verb.View);

    public async Task<Result<IReadOnlyList<TeacherClass>>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<TeacherClass>>(allowed.Error!);
        }

        if (allowed.Value != Grant.OwnClasses)
        {
            // Only a teacher has own classes. Everybody else sees every class on their own Home.
            return Result.Success<IReadOnlyList<TeacherClass>>([]);
        }

        return await Task.Run(() => queries.Classes(user.Id));
    }
}
