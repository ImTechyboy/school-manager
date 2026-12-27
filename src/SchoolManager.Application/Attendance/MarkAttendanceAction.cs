using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Attendance;

/// <summary>One student on the register of a day. A student who is not marked yet is Present (RULE-09).</summary>
public sealed record AttendanceStudent(long EnrolmentId, string Name, int? RollNo, AttendanceStatus Status);

/// <param name="Marked">False if nobody has saved this day yet, so every status is the default.</param>
/// <param name="Version">The register's version, so two people saving the same day are not mixed up.</param>
public sealed record AttendanceSheet(
    long SectionId, string SectionName, DateOnly Date, bool Marked, long Version, IReadOnlyList<AttendanceStudent> Students);

public sealed record AttendanceMark(long EnrolmentId, AttendanceStatus Status);

/// <summary>The school's days off and how many days back a teacher may correct a day.</summary>
public sealed record AttendanceRules(SchoolCalendar Calendar, int EditDays);

public interface IAttendanceStore
{
    Result<AttendanceRules> Rules();

    /// <param name="teacherId">Set for a teacher: only a section of theirs can be read.</param>
    Result<AttendanceSheet> Read(long sectionId, DateOnly date, long? teacherId);

    /// <summary>
    /// Saves the whole register of one section and day, with one history row that holds the old and the new marks
    /// and the reason. A student who is not in the section on that day is refused.
    /// </summary>
    Result Save(long sectionId, DateOnly date, long version, IReadOnlyList<AttendanceMark> marks, string? reason, long? teacherId, CurrentUser user);
}

/// <summary>The rules for which day may be marked or corrected, by whom (RULE-09, RULE-32).</summary>
public static class AttendanceDay
{
    public const string Future = "That day has not come yet.";

    public const string TooOld = "This date is more than 7 days old. Ask the principal.";

    public const string NeedsReason = "Give the reason for changing a day this old.";

    /// <summary>"Today is a holiday: Christmas." or "That day is a weekly day off."</summary>
    public static string? Closed(DateOnly date, DateOnly today, SchoolCalendar calendar)
    {
        var kind = calendar.Kind(date, forStudents: true);

        return kind.Off switch
        {
            DayOff.Holiday => $"{(date == today ? "Today" : "That day")} is a holiday: {kind.Name}.",
            DayOff.WeeklyOff => date == today ? "Today is a weekly day off." : "That day is a weekly day off.",
            _ => null,
        };
    }

    /// <summary>Whole days back from today. Day 0 is today.</summary>
    public static int Age(DateOnly date, DateOnly today) => today.DayNumber - date.DayNumber;

    public static string TooOldFor(int editDays) =>
        editDays == 7 ? TooOld : $"This date is more than {editDays} days old. Ask the principal.";
}

/// <summary>UI-25: the students of a section on a day, for the person who may mark them.</summary>
public sealed class ReadAttendanceAction(IAttendanceStore store, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StudentAttendance, Verb.View);

    public async Task<Result<AttendanceSheet>> RunAsync(CurrentUser user, long sectionId, DateOnly date)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<AttendanceSheet>(allowed.Error!);
        }

        if (date > clock.Today)
        {
            return Result.Failure<AttendanceSheet>(new AppError(AppErrorKind.Rule, AttendanceDay.Future));
        }

        return await Task.Run(() => store.Read(sectionId, date, TeacherScope.Id(user, allowed.Value)));
    }
}

public sealed class MarkAttendanceAction(IAttendanceStore store, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StudentAttendance, Verb.Create);

    public async Task<Result> RunAsync(
        CurrentUser user, long sectionId, DateOnly date, long version, IReadOnlyList<AttendanceMark> marks, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(marks);
        var create = RolePermissions.Check(user, Permission);

        if (!create.IsSuccess)
        {
            return create;
        }

        var edit = RolePermissions.Check(user, new Permission(Area.StudentAttendance, Verb.Edit));
        var teacherId = TeacherScope.Id(user, create.Value);
        var today = clock.Today;

        if (date > today)
        {
            return Rule(AttendanceDay.Future);
        }

        var rules = await Task.Run(store.Rules);

        if (!rules.IsSuccess)
        {
            return rules;
        }

        if (AttendanceDay.Closed(date, today, rules.Value.Calendar) is { } closed)
        {
            return Rule(closed);
        }

        var age = AttendanceDay.Age(date, today);
        var late = age > rules.Value.EditDays;
        var cleanReason = TextCleaner.Clean(reason ?? "");

        // A teacher cannot go back past the limit. The principal and an admin can, with a reason.
        if (late && teacherId is not null)
        {
            return Rule(AttendanceDay.TooOldFor(rules.Value.EditDays));
        }

        if (!edit.IsSuccess && version != 0)
        {
            return edit;
        }

        if (late && version != 0 && cleanReason.Length == 0)
        {
            return Rule(AttendanceDay.NeedsReason);
        }

        return await Task.Run(() => store.Save(sectionId, date, version, marks, cleanReason.Length > 0 ? cleanReason : null, teacherId, user));
    }

    private static Result Rule(string message) => Result.Failure(new AppError(AppErrorKind.Rule, message));
}
