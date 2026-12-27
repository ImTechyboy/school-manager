using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>Marks staff days by hand, so that a school with no machine can keep attendance (REQ-47, RULE-33, DEC-115).</summary>
public static class MarkRules
{
    public const string NotMarkable = "Mark a day as Present, Late, Half day or Absent. Leave and holidays are set elsewhere.";
    public const string NotYet = "A day that has not come yet cannot be marked.";
    public const string FinalForPrincipal = "This day is final. Only the Principal can change it.";
    public const string NeedsReason = "Enter the reason for changing a final day.";
    public const string PayrollFinal = "The payroll of this month is final, so its days cannot change.";
    public const string AfterLeaving = "This staff member left before this day.";

    /// <summary>A status as the office reads it.</summary>
    public static string Words(DayStatus status) => status switch
    {
        DayStatus.HalfDay => "Half day",
        DayStatus.PaidLeave => "Paid leave",
        DayStatus.UnpaidLeave => "Unpaid leave",
        DayStatus.WeeklyOff => "Weekly off",
        _ => status.ToString(),
    };

    /// <summary>The statuses a person can type.</summary>
    public static bool Markable(DayStatus status) => status is DayStatus.Present or DayStatus.Late or DayStatus.HalfDay or DayStatus.Absent;
}

/// <summary>
/// One staff day marked by hand. A day that is not final needs only the Edit right. A final day can be changed by the Principal
/// only, with a reason, and never in a month whose payroll is final (DEC-114). The mark is kept as it is typed, and readers
/// put a holiday, a weekly day off or leave before it (DEC-115).
/// </summary>
public sealed class MarkStaffDayAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long staffId, DateOnly day, DayStatus status, string? reason = null)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (!MarkRules.Markable(status))
        {
            return AttendanceRules.Wrong<bool>(MarkRules.NotMarkable);
        }

        if (day > clock.Today)
        {
            return AttendanceRules.Rule<bool>(MarkRules.NotYet);
        }

        if (!AttendanceRules.Near(day, clock.Today))
        {
            return AttendanceRules.Wrong<bool>(AttendanceRules.FarDay);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var person = unit.Staff.Get(staffId);

            if (person is null)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
            }

            if (person.LeftOn is { } left && day > left)
            {
                return AttendanceRules.Rule<bool>(MarkRules.AfterLeaving);
            }

            var old = unit.Attendance.StaffDays(day, day).FirstOrDefault(row => row.StaffId == staffId);
            var text = reason?.Trim() ?? "";

            if (old is { IsFinal: true })
            {
                if (user.Role != Role.Principal)
                {
                    return AttendanceRules.Rule<bool>(MarkRules.FinalForPrincipal);
                }

                if (text.Length == 0)
                {
                    return AttendanceRules.Wrong<bool>(MarkRules.NeedsReason);
                }

                if (unit.Attendance.PayrollIsFinal(day))
                {
                    return AttendanceRules.Rule<bool>(MarkRules.PayrollFinal);
                }
            }
            else if (unit.Attendance.PayrollIsFinal(day))
            {
                return AttendanceRules.Rule<bool>(MarkRules.PayrollFinal);
            }

            unit.Attendance.MarkStaffDay(staffId, day, status, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                old is { IsFinal: true } ? "CHANGE_FINAL" : "MARK", "staff_attendance", old?.Id,
                OldValues: old is null ? null : new { status = MarkRules.Words(old.Status) },
                NewValues: new
                {
                    staff = AttendanceRules.StaffText(person), day = AttendanceRules.Text(day), status = MarkRules.Words(status),
                    reason = text.Length == 0 ? null : text,
                }));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// "Mark everyone present" for one day: everyone who works that day and has no result yet, or a result that needs review, is
/// marked Present. A day that has punches and needs no review, a final day, and a holiday, day off or leave are left as they are.
/// </summary>
public sealed class MarkEveryonePresentAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => MarkStaffDayAction.Permission;

    public async Task<Result<int>> RunAsync(CurrentUser user, DateOnly day)
    {
        var allowed = AttendanceRules.Allowed<int>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (day > clock.Today)
        {
            return AttendanceRules.Rule<int>(MarkRules.NotYet);
        }

        if (!AttendanceRules.Near(day, clock.Today))
        {
            return AttendanceRules.Wrong<int>(AttendanceRules.FarDay);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Attendance.PayrollIsFinal(day))
            {
                return AttendanceRules.Rule<int>(MarkRules.PayrollFinal);
            }

            var rows = unit.Attendance.StaffDays(day, day).ToDictionary(row => row.StaffId);
            var marked = 0;

            foreach (var person in unit.Staff.List().Where(one => one.LeftOn is null || one.LeftOn >= day))
            {
                rows.TryGetValue(person.Id, out var old);

                // A day with punches that needs no review is the machine's result. Absent with no punches is only what the working
                // out says when nobody came, so a hand mark may replace it. A holiday, a day off and leave are skipped below.
                if (old is { IsFinal: true } or { Source: DaySource.Manual }
                    || old is { ReviewReason: null, FirstIn: not null })
                {
                    continue;
                }

                if (WorkOutDaysAction.Effective(unit, person.Id, day, DayStatus.Present).Status != DayStatus.Present)
                {
                    continue;
                }

                unit.Attendance.MarkStaffDay(person.Id, day, DayStatus.Present, user.Id, clock.UtcNow);
                marked++;
            }

            if (marked > 0)
            {
                unit.History.Add(user, new HistoryEntry(
                    "MARK_ALL", "staff_attendance", null,
                    NewValues: new { day = AttendanceRules.Text(day), marked }));
            }

            unit.Commit();
            return Result.Success(marked);
        }));
    }
}
