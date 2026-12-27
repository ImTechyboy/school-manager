using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Attendance;

/// <summary>One student on the register of a day. A student who is not marked yet is Present (RULE-09).</summary>
public sealed record AttendanceStudent(long EnrolmentId, string Name, int? RollNo, AttendanceStatus Status)
{
    /// <summary>False for a student who joined after the register was saved: shown Present, but nothing is stored yet.</summary>
    public bool Stored { get; init; } = true;
}

/// <param name="Marked">False if nobody has saved this day yet, so every status is the default.</param>
/// <param name="Version">The register's version, so two people saving the same day are not mixed up.</param>
public sealed record AttendanceSheet(
    long SectionId, string SectionName, DateOnly Date, bool Marked, long Version, IReadOnlyList<AttendanceStudent> Students)
{
    /// <summary>Why nobody can mark this day: "Today is a holiday: Christmas." Null on a school day.</summary>
    public string? Closed { get; init; }

    /// <summary>Why this person cannot change a day this old: "This date is more than 7 days old. Ask the principal."</summary>
    public string? Locked { get; init; }

    /// <summary>A marked day older than the teachers' limit: the principal or an admin gives a reason to change it.</summary>
    public bool NeedsReason { get; init; }
}

public sealed record AttendanceSection(long Id, string Name);

/// <summary>How today stands for the sections of a person: the ones without a register yet, and why nobody marks today, if so.</summary>
/// <param name="Sections">How many sections the person has.</param>
/// <param name="NotMarked">The sections that have no register for today. Empty on a day off.</param>
/// <param name="Closed">"Today is a holiday: Diwali." or null on a school day.</param>
public sealed record AttendanceToday(int Sections, IReadOnlyList<long> NotMarked, string? Closed)
{
    /// <summary>Students marked Present, Late or Half day today, in the sections already marked.</summary>
    public int PresentToday { get; init; }

    /// <summary>Students on today's registers, so "380 of 410".</summary>
    public int MarkedToday { get; init; }
}

public sealed record AttendanceCounts(int Present, int Marked);

/// <summary>A student marked Absent today, with the parent to call (UI-08).</summary>
public sealed record AbsentStudent(string Name, string ClassName, string? Parent, string? Phone);

public sealed record AttendanceMark(long EnrolmentId, AttendanceStatus Status);

/// <summary>The school's days off and how many days back a teacher may correct a day.</summary>
public sealed record AttendanceDayRules(SchoolCalendar Calendar, int EditDays);

public interface IAttendanceStore
{
    Result<AttendanceDayRules> Rules();

    /// <summary>How many students were present and how many were marked on all registers of this day.</summary>
    Result<AttendanceCounts> Counts(DateOnly day);

    /// <summary>The students marked Absent on this day, in class order.</summary>
    Result<IReadOnlyList<AbsentStudent>> Absent(DateOnly day);

    /// <summary>The sections of this school year that have no register for <paramref name="today"/>.</summary>
    Result<IReadOnlyList<long>> NotMarked(DateOnly today, long? teacherId);

    /// <summary>The sections of this school year, in class order. For a teacher: their own only.</summary>
    Result<IReadOnlyList<AttendanceSection>> Sections(long? teacherId);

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
        editDays == 7 ? TooOld
        : editDays == 0 ? "A teacher can mark today only. Ask the principal."
        : $"This date is more than {editDays} {(editDays == 1 ? "day" : "days")} old. Ask the principal.";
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

        var teacherId = TeacherScope.Id(user, allowed.Value);

        return await Task.Run(() =>
        {
            var sheet = store.Read(sectionId, date, teacherId);
            var rules = store.Rules();

            if (!sheet.IsSuccess || !rules.IsSuccess)
            {
                return sheet.IsSuccess ? Result.Failure<AttendanceSheet>(rules.Error!) : sheet;
            }

            var old = AttendanceDay.Age(date, clock.Today) > rules.Value.EditDays;

            return Result.Success(sheet.Value with
            {
                Closed = AttendanceDay.Closed(date, clock.Today, rules.Value.Calendar),
                Locked = old && teacherId is not null ? AttendanceDay.TooOldFor(rules.Value.EditDays) : null,
                NeedsReason = old && teacherId is null && sheet.Value.Marked,
            });
        });
    }
}

/// <summary>The sections that the person may mark: all for the principal and an admin, their own for a teacher.</summary>
public sealed class ReadAttendanceSectionsAction(IAttendanceStore store) : IAction
{
    public static Permission Permission => new(Area.StudentAttendance, Verb.View);

    public async Task<Result<IReadOnlyList<AttendanceSection>>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.Sections(TeacherScope.Id(user, allowed.Value)))
            : Result.Failure<IReadOnlyList<AttendanceSection>>(allowed.Error!);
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


/// <summary>"Attendance not marked" on the home screens: today, for the sections of the person.</summary>
public sealed class ReadAttendanceTodayAction(IAttendanceStore store, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StudentAttendance, Verb.View);

    public async Task<Result<AttendanceToday>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<AttendanceToday>(allowed.Error!);
        }

        var teacherId = TeacherScope.Id(user, allowed.Value);

        return await Task.Run(() =>
        {
            var sections = store.Sections(teacherId);
            var rules = store.Rules();

            if (!sections.IsSuccess || !rules.IsSuccess)
            {
                return Result.Failure<AttendanceToday>((sections.Error ?? rules.Error)!);
            }

            var closed = AttendanceDay.Closed(clock.Today, clock.Today, rules.Value.Calendar);

            if (closed is not null)
            {
                return Result.Success(new AttendanceToday(sections.Value.Count, [], closed));
            }

            var open = store.NotMarked(clock.Today, teacherId);
            var counts = teacherId is null ? store.Counts(clock.Today) : Result.Success(new AttendanceCounts(0, 0));

            return !open.IsSuccess ? Result.Failure<AttendanceToday>(open.Error!)
                : !counts.IsSuccess ? Result.Failure<AttendanceToday>(counts.Error!)
                : Result.Success(new AttendanceToday(sections.Value.Count, open.Value, null)
                {
                    PresentToday = counts.Value.Present,
                    MarkedToday = counts.Value.Marked,
                });
        });
    }
}


/// <summary>"Absent today" for the receptionist: who to phone. Not for a teacher, who sees only their own classes.</summary>
public sealed class ReadAbsentTodayAction(IAttendanceStore store, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StudentAttendance, Verb.View);

    public async Task<Result<IReadOnlyList<AbsentStudent>>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess || TeacherScope.Id(user, allowed.Value) is not null)
        {
            return Result.Failure<IReadOnlyList<AbsentStudent>>(allowed.Error ?? new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
        }

        return await Task.Run(() => store.Absent(clock.Today));
    }
}
