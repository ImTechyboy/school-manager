using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>
/// Makes one worked-out day final, so that payroll can use it (RULE-33). A day that needs review cannot be final until the
/// office has fixed it. A day that is final already is left as it is. The working out never changes a final day.
/// </summary>
public sealed class FinaliseDayAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public const string NotWorkedOut = "This day is not worked out yet.";
    public const string NeedsReview = "This day needs review. Fix it before it is final.";
    public const string NotYet = "A day that has not come yet cannot be final.";
    public const string Today = "Today can be made final from tomorrow.";

    public static Permission Permission => new(Area.StaffAttendance, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long staffId, DateOnly day)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (day >= clock.Today)
        {
            return AttendanceRules.Rule<bool>(day == clock.Today ? Today : NotYet);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var row = unit.Attendance.StaffDays(day, day).FirstOrDefault(one => one.StaffId == staffId);

            if (row is null)
            {
                return AttendanceRules.Rule<bool>(NotWorkedOut);
            }

            if (row.IsFinal)
            {
                return Result.Success(true);
            }

            if (row.ReviewReason is not null)
            {
                return AttendanceRules.Rule<bool>(NeedsReview);
            }


            // A day marked by hand is made final as what it shows now. After that it is read as stored, and never worked out again (DEC-115).
            var shown = row.Source == DaySource.Manual ? WorkOutDaysAction.Effective(unit, staffId, day, row.Status) : null;
            unit.Attendance.FinaliseStaffDay(row.Id, shown?.Status ?? row.Status, shown?.Source ?? row.Source, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "FINALISE", "staff_attendance", row.Id,
                NewValues: new
                {
                    staff = unit.Staff.Get(staffId) is { } who ? AttendanceRules.StaffText(who) : staffId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    day = AttendanceRules.Text(day),
                    status = StatusWords(shown?.Status ?? row.Status),
                }));
            unit.Commit();
            return Result.Success(true);
        }));
    }

    private static string StatusWords(DayStatus status) => status switch
    {
        DayStatus.HalfDay => "Half day",
        DayStatus.PaidLeave => "Paid leave",
        DayStatus.UnpaidLeave => "Unpaid leave",
        DayStatus.WeeklyOff => "Weekly off",
        _ => status.ToString(),
    };
}
