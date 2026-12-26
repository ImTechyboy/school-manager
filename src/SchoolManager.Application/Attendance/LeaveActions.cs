using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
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

        var why = TextCleaner.Clean(reason);

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Staff.Get(staffId) is not { } staff)
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.NoStaff);
            }

            if (staff.LeftOn is { } left && first > left)
            {
                return AttendanceRules.Rule<long>(AttendanceRules.StaffLeft);
            }

            if (unit.Attendance.LeaveOverlapping(staffId, first, last) is { } clash)
            {
                var day = first > clash.From ? first : clash.From;
                return AttendanceRules.Wrong<long>(string.Format(
                    System.Globalization.CultureInfo.InvariantCulture, AttendanceRules.LeaveOverlap, day.ToString("dd-MM-yyyy", System.Globalization.CultureInfo.InvariantCulture)));
            }

            var id = unit.Attendance.AddLeave(staffId, first, last, paid, why, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "staff_leave", id, Reason: why.Length == 0 ? null : why,
                NewValues: new { staffId, from = AttendanceRules.Text(first), to = AttendanceRules.Text(last), paid }));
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
                    OldValues: new { from = AttendanceRules.Text(leave.From), to = AttendanceRules.Text(leave.To), paid = leave.IsPaid }));
                unit.Commit();
                return Result.Success(true);
            }));
    }
}
