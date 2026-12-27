using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Reports;

/// <summary>One staff member's month (UI-27 report).</summary>
public sealed record StaffMonthLine(
    long StaffId, string StaffNo, string Name, int Present, int Late, int HalfDay, int Absent, int PaidLeave, int UnpaidLeave,
    int Holidays, int WeeklyOff, int WorkedMinutes, int NeedsReview);

/// <summary>The staff monthly report (TASK-058): days of each kind and hours worked, as the days show now.</summary>
public sealed class ReadStaffMonthAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => ReadStaffDayAction.Permission;

    public async Task<Result<IReadOnlyList<StaffMonthLine>>> RunAsync(CurrentUser user, int year, int month)
    {
        var allowed = AttendanceRules.Allowed<IReadOnlyList<StaffMonthLine>>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (month is < 1 or > 12 || year is < 2000 or > 2100)
        {
            return AttendanceRules.Wrong<IReadOnlyList<StaffMonthLine>>(AttendanceRules.FarDay);
        }

        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);

        return await Task.Run(() => data.Run(unit =>
        {
            var people = unit.Staff.List().ToDictionary(person => person.Id);
            var lines = unit.Attendance.StaffDays(first, last)
                .Where(row => people.ContainsKey(row.StaffId))
                .Select(row => (Row: row, Line: StaffDayReader.Line(unit, people[row.StaffId], row.Day, row)))
                .ToLookup(pair => pair.Row.StaffId);

            IReadOnlyList<StaffMonthLine> report = [.. people.Values
                .Where(person => lines.Contains(person.Id) || ((person.LeftOn is null || person.LeftOn >= first) && (person.Details.JoinedOn is null || person.Details.JoinedOn <= last)))
                .Select(person =>
                {
                    var days = lines[person.Id].Select(pair => pair.Line).ToList();
                    int Of(DayStatus status) => days.Count(day => day.Status == status);

                    return new StaffMonthLine(
                        person.Id, person.StaffNo, person.FullName, Of(DayStatus.Present), Of(DayStatus.Late), Of(DayStatus.HalfDay),
                        Of(DayStatus.Absent), Of(DayStatus.PaidLeave), Of(DayStatus.UnpaidLeave), Of(DayStatus.Holiday), Of(DayStatus.WeeklyOff),
                        days.Where(day => day.Status is DayStatus.Present or DayStatus.Late or DayStatus.HalfDay).Sum(day => day.WorkedMinutes ?? 0),
                        days.Count(day => day.NeedsReview));
                })
                .OrderBy(line => line.Name, StringComparer.CurrentCultureIgnoreCase)];

            return Result.Success(report);
        }));
    }
}
