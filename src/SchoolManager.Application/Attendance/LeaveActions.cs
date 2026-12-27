using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Attendance;

/// <summary>Approved leave of one staff member, for the Leave tab of UI-37 (TBL-51).</summary>
public sealed class ReadLeaveAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.View);

    public async Task<Result<IReadOnlyList<LeaveRow>>> RunAsync(CurrentUser user, long staffId)
    {
        var allowed = AttendanceRules.Allowed<IReadOnlyList<LeaveRow>>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(unit.Attendance.Leaves(staffId))));
    }
}

/// <summary>
/// Records approved leave. The person who records it is the approver, and is kept with it. Two leaves
/// cannot cover the same day (RULE-33 counts a day once). Leave on a holiday or weekly off stays as
/// leave here; working out the day is TASK-057.
/// </summary>
public sealed class AddLeaveAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.Create);

    public async Task<Result<long>> RunAsync(
        CurrentUser user, long staffId, DateOnly? from, DateOnly? to, bool paid, string? reason)
    {
        var allowed = AttendanceRules.Allowed<long>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (from is not { } first || to is not { } last)
        {
            return AttendanceRules.Wrong<long>(AttendanceRules.NoDay);
        }

        if (last < first)
        {
            return AttendanceRules.Wrong<long>(AttendanceRules.LeaveBackwards);
        }

        if (!AttendanceRules.Near(first, clock.Today) || !AttendanceRules.Near(last, clock.Today))
        {
            return AttendanceRules.Wrong<long>(AttendanceRules.FarDay);
        }

        if (last.DayNumber - first.DayNumber >= 366)
        {
            return AttendanceRules.Wrong<long>(AttendanceRules.LeaveTooLong);
        }

        var why = TextCleaner.Clean(reason);

        return await Task.Run(() => data.Run(unit =>
        {
            if (!AttendanceRules.MayRecordLeave(user.Role, unit.Settings.Get(Settings.StaffLeaveBy)))
            {
                return Result.Failure<long>(new AppError(AppErrorKind.Permission, AttendanceRules.LeaveNotYours));
            }

            if (unit.Staff.Get(staffId) is not { } staff)
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.NoStaff);
            }

            if (first < staff.Details.JoinedOn)
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.BeforeJoining);
            }

            if (staff.LeftOn is { } left && first > left)
            {
                return AttendanceRules.Rule<long>(AttendanceRules.StaffLeft);
            }

            if (unit.Attendance.LeaveOverlapping(staffId, first, last) is { } clash)
            {
                var day = first > clash.From ? first : clash.From;
                return AttendanceRules.Wrong<long>(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture, AttendanceRules.LeaveOverlap, IndianFormat.Date(day)));
            }

            var id = unit.Attendance.AddLeave(staffId, first, last, paid, why, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "staff_leave", id, Reason: why.Length == 0 ? null : why,
                NewValues: new { staff = AttendanceRules.StaffText(staff), from = AttendanceRules.Text(first), to = AttendanceRules.Text(last), paid }));
            WorkOutDaysAction.Refresh(unit, user, clock, first, last, new HashSet<long> { staffId });
            unit.Commit();
            return Result.Success(id);
        }));
    }
}

/// <summary>Cancels leave. It stays in the records, marked cancelled.</summary>
public sealed class CancelLeaveAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long staffId, long leaveId)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                if (!AttendanceRules.MayRecordLeave(user.Role, unit.Settings.Get(Settings.StaffLeaveBy)))
                {
                    return Result.Failure<bool>(new AppError(AppErrorKind.Permission, AttendanceRules.LeaveNotYours));
                }

                var leave = unit.Attendance.Leaves(staffId).FirstOrDefault(one => one.Id == leaveId);

                if (leave is null)
                {
                    return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
                }

                if (leave.IsCancelled)
                {
                    return AttendanceRules.Rule<bool>(AttendanceRules.LeaveCancelled);
                }

                unit.Attendance.CancelLeave(leaveId, clock.UtcNow);
                unit.History.Add(user, new HistoryEntry(
                    "CANCEL", "staff_leave", leaveId,
                    OldValues: new
                    {
                        staff = unit.Staff.Get(staffId) is { } who ? AttendanceRules.StaffText(who) : null,
                        from = AttendanceRules.Text(leave.From),
                        to = AttendanceRules.Text(leave.To),
                        paid = leave.IsPaid,
                    }));
                WorkOutDaysAction.Refresh(unit, user, clock, leave.From, leave.To, new HashSet<long> { staffId });
                unit.Commit();
                return Result.Success(true);
            }));
    }
}

/// <summary>What UI-37 and the Staff attendance page need to know: the school's choice, and whether this user may record leave.</summary>
public sealed record LeaveRights(LeaveBy Choice, bool MayRecord);

public sealed class ReadLeaveRightsAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.View);

    public async Task<Result<LeaveRights>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<LeaveRights>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var choice = unit.Settings.Get(Settings.StaffLeaveBy);
                return Result.Success(new LeaveRights(choice, AttendanceRules.MayRecordLeave(user.Role, choice)));
            }));
    }
}

/// <summary>Only the Principal changes who may record leave. The change is written to the history.</summary>
public sealed class SaveLeaveByAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, LeaveBy choice)
    {
        var allowed = SettingsAccess.Check(user, Permission, Settings.StaffLeaveBy.Owner);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => SettingChange.Run(
                data, change => change.Change(Settings.StaffLeaveBy, choice, "Choose who may record staff leave."), user));
    }
}
