using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>Words and checks of the late first punch (RULE-33, DEC-124, TASK-086).</summary>
public static class LatePunchRules
{
    public const string Waiting = "Waiting for the Principal's approval of a late punch.";
    public const string Decided = "The Principal decided this late punch. Only the Principal can change it.";
    public const string OnlyPrincipal = "Only the Principal can decide a late punch.";
    public const string NotWaiting = "This day is not waiting for the decision on a late punch.";
    public const string NeedsReason = "Enter a short reason for the decision.";
    public const string NoCutoff = "Choose from 1 to 480 minutes, or leave it empty to switch it off.";

    /// <summary>Whether a day waits for the Principal: it has the review reason of a late first punch and is not final.</summary>
    public static bool IsWaiting(StaffDayRow? row) =>
        row is { IsFinal: false, ReviewReason: { } reason } && reason.StartsWith(PunchDay.LatePunch, StringComparison.Ordinal);

    /// <summary>The first punch of the day if it is late under the setting as it is now, or null (holiday, leave and no shift come first).</summary>
    internal static TimeOnly? LateFirst(IUnitOfWork unit, long staffId, DateOnly day)
    {
        var cutoff = unit.Settings.Get(Settings.FirstPunchCutoffMinutes);

        if (cutoff is null)
        {
            return null;
        }

        var punches = unit.Attendance.StaffPunches(day, day).Where(punch => punch.StaffId == staffId).Select(punch => punch.Time).ToList();
        var leave = unit.Attendance.Leaves(staffId).FirstOrDefault(one => !one.IsCancelled && one.From <= day && one.To >= day);
        var facts = WorkOutDaysAction.FactsOf(
            unit, staffId, day, unit.Settings.Get(Settings.WeeklyOffDays), unit.Attendance.StaffHolidays(day, day), leave, punches, null, cutoff);

        return PunchDay.LateFirstPunch(facts);
    }

    /// <summary>
    /// Why a hand mark of this user is refused for this person and day, or null. While a day waits for the Principal, and after the
    /// Principal decided it, nobody else may mark it (TASK-086).
    /// </summary>
    internal static string? Refusal(IUnitOfWork unit, CurrentUser user, long staffId, DateOnly day, StaffDayRow? row)
    {
        if (user.Role == Role.Principal || row is { IsFinal: true })
        {
            return null;
        }

        if (IsWaiting(row))
        {
            return Waiting;
        }

        return row is { Source: DaySource.Manual, ByPrincipal: true } && LateFirst(unit, staffId, day) is not null ? Decided : null;
    }
}

/// <summary>What the Principal may choose for a late first punch.</summary>
public enum LateChoice
{
    Late,
    HalfDay,
    KeepAbsent,
}

/// <summary>
/// The Principal decides a late first punch: Late, Half day or Keep absent, with a short reason. It is a hand mark (source MANUAL)
/// of the Principal, written to the history with the old value, the new value, the user and the time, and it beats the punches from
/// then on. Nobody punches again. Admin and the office are refused here (TASK-086).
/// </summary>
public sealed class DecideLatePunchAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => MarkStaffDayAction.Permission;

    public async Task<Result> RunAsync(CurrentUser user, long staffId, DateOnly day, LateChoice choice, string? reason)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (user.Role != Role.Principal)
        {
            return AttendanceRules.Rule<bool>(LatePunchRules.OnlyPrincipal);
        }

        var text = reason?.Trim() ?? "";

        if (text.Length == 0)
        {
            return AttendanceRules.Wrong<bool>(LatePunchRules.NeedsReason);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var person = unit.Staff.Get(staffId);
            var old = unit.Attendance.StaffDays(day, day).FirstOrDefault(row => row.StaffId == staffId);

            if (person is null)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
            }

            if (!LatePunchRules.IsWaiting(old))
            {
                return AttendanceRules.Rule<bool>(LatePunchRules.NotWaiting);
            }

            if (unit.Attendance.PayrollIsFinal(day))
            {
                return AttendanceRules.Rule<bool>(MarkRules.PayrollFinal);
            }

            var status = choice switch
            {
                LateChoice.Late => DayStatus.Late,
                LateChoice.HalfDay => DayStatus.HalfDay,
                _ => DayStatus.Absent,
            };

            unit.Attendance.MarkStaffDay(staffId, day, status, user.Id, clock.UtcNow);
            WorkOutDaysAction.Refresh(unit, user, clock, day, day, new HashSet<long> { staffId });
            unit.History.Add(user, new HistoryEntry(
                "LATE_PUNCH", "staff_attendance", old!.Id,
                OldValues: new { status = MarkRules.Words(old.Status), note = old.ReviewReason },
                NewValues: new
                {
                    staff = AttendanceRules.StaffText(person), day = AttendanceRules.Text(day), status = MarkRules.Words(status), reason = text,
                }));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>One day that waits for the Principal.</summary>
public sealed record LatePunchLine(long StaffId, string StaffNo, string Name, DateOnly Day, string Note);

/// <summary>The days that wait for the Principal's decision on a late first punch, oldest first. Used by "Needs you" on the Principal's Home (UI-06).</summary>
public sealed class ReadLatePunchesAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.View);

    public async Task<Result<IReadOnlyList<LatePunchLine>>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<IReadOnlyList<LatePunchLine>>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var people = unit.Staff.List().ToDictionary(person => person.Id);
            IReadOnlyList<LatePunchLine> lines = [.. unit.Attendance.StaffDays(clock.Today.AddDays(-366), clock.Today)
                .Where(row => LatePunchRules.IsWaiting(row) && people.ContainsKey(row.StaffId))
                .OrderBy(row => row.Day).ThenBy(row => people[row.StaffId].FullName, StringComparer.CurrentCulture)
                .Select(row => new LatePunchLine(row.StaffId, people[row.StaffId].StaffNo, people[row.StaffId].FullName, row.Day, row.ReviewReason!))];

            return Result.Success(lines);
        }));
    }
}

/// <summary>Only the Principal changes the cut-off. Days that are not final are worked out again; a final day never changes.</summary>
public sealed class SaveFirstPunchCutoffAction(IUnitOfWorkFactory data, IClock? clock = null) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result<int?>> ReadAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<int?>(user, new Permission(Area.StaffAttendance, Verb.View));

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(unit.Settings.Get(Settings.FirstPunchCutoffMinutes))));
    }

    /// <param name="minutes">1 to 480 minutes after the shift start, or null to switch it off.</param>
    public async Task<Result> RunAsync(CurrentUser user, int? minutes)
    {
        var allowed = SettingsAccess.Check(user, Permission, Settings.FirstPunchCutoffMinutes.Owner);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => SettingChange.Run(
                data,
                change => change.Change(Settings.FirstPunchCutoffMinutes, minutes, LatePunchRules.NoCutoff),
                user,
                changed =>
                {
                    var open = changed.Attendance.StaffDays(DateOnly.MinValue, DateOnly.MaxValue).Where(day => !day.IsFinal).ToList();

                    if (open.Count > 0)
                    {
                        WorkOutDaysAction.Refresh(changed, user, clock ?? new SystemClock(), open.Min(day => day.Day), open.Max(day => day.Day));
                    }
                }));
    }
}
