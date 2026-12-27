using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Attendance;

/// <summary>The rules of shifts, machines and leave (RULE-33, DEC-06, DEC-30).</summary>
public static class AttendanceRules
{
    public const string NoName = "Enter the name.";
    public const string NameUsed = "This name is already used. Choose another.";
    public const string NotFound = "This was not found. Reload and try again.";
    public const string NightShift = "A shift cannot pass midnight. The end must be after the start.";
    public const string NoDays = "A day off is a number from 1 (Monday) to 7 (Sunday).";
    public const string WrongGrace = "The grace time cannot be negative.";
    public const string WrongHalf = "The half-day limit must be more than 0.";
    public const string WrongTap = "The time for a second tap cannot be negative.";
    public const string GraceTooLong = "The grace time cannot be more than 120 minutes.";
    public const string HalfTooLong = "The half-day limit cannot be longer than the shift.";
    public const string TapTooLong = "A second tap is ignored for 30 minutes at most.";
    public const string AllDaysOff = "At least one day of the week must be a working day.";
    public const string FarDay = "Enter a day within one year of today.";
    public const string BeforeJoining = "This day is before the staff member joined.";
    public const string LeaveTooLong = "Leave can be for 366 days at most.";
    public const string NotConfirmed = "Check this shift's times and save it once before putting staff on it.";
    public const string ShiftOff = "This shift is switched off.";
    public const string NoShift = "Choose the shift.";
    public const string NoStaff = "Choose the staff member.";
    public const string NoDay = "Enter the day.";
    public const string StaffLeft = "This staff member has left.";
    public const string WrongPort = "A port is a number from 1 to 65535.";
    public const string WrongAddress = "An IP address looks like 192.168.1.50.";
    public const string NoMachine = "Choose the machine.";
    public const string NoMachineUser = "Enter the Machine User ID.";
    public const string MachineUserUsed = "This Machine User ID is already matched on this machine.";
    public const string LeaveOverlap = "This staff member already has leave on {0}.";
    public const string LeaveBackwards = "The last day of leave is before the first day.";
    public const string LeaveNotYours = "The school has not given you the right to record staff leave. The Principal can change this.";
    public const string LeaveCancelled = "This leave is already cancelled.";

    internal static Result<T> Allowed<T>(CurrentUser user, Permission permission)
    {
        ArgumentNullException.ThrowIfNull(user);
        var check = RolePermissions.Check(user, permission);

        return check.IsSuccess && check.Value == Grant.Yes
            ? Result.Success<T>(default!)
            : Result.Failure<T>(check.Error ?? new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }

    internal static Result<T> Wrong<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Input, message));

    /// <summary>Whether the school's choice lets this role record leave. The Principal always may.</summary>
    internal static bool MayRecordLeave(Role role, LeaveBy by) => role switch
    {
        Role.Principal => true,
        Role.Admin => by is LeaveBy.PrincipalAdmin or LeaveBy.AllOffice,
        Role.Accountant or Role.Receptionist => by == LeaveBy.AllOffice,
        _ => false,
    };

    internal static Result<T> Rule<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    /// <summary>The staff number and name, as the history and the screens read them.</summary>
    internal static string StaffText(StaffRow staff) => $"{staff.StaffNo} {staff.FullName}";

    /// <summary>A day that can be right: within a year of today.</summary>
    internal static bool Near(DateOnly day, DateOnly today) => day >= today.AddYears(-1) && day <= today.AddYears(1);

    internal static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>What UI-29 shows for shifts: the shifts, who follows which from when, and the staff.</summary>
public sealed record ShiftList(
    IReadOnlyList<ShiftRow> Shifts, IReadOnlyList<StaffShiftRow> StaffShifts, IReadOnlyList<StaffRow> Staff);

public sealed class ReadShiftsAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.View);

    public async Task<Result<ShiftList>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<ShiftList>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(
                new ShiftList(unit.Attendance.Shifts(), unit.Attendance.StaffShifts(), unit.Staff.List()))));
    }
}

/// <summary>
/// Adds a shift, or changes one. Saving it, even with nothing changed, confirms it (DEC-30): the three
/// starter shifts have stand-in times and are not used until then.
/// </summary>
public sealed class SaveShiftAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result<long>> RunAsync(CurrentUser user, long? id, ShiftDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var allowed = AttendanceRules.Allowed<long>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = details with
        {
            Name = TextCleaner.Clean(details.Name),
            WeeklyOffDays = [.. details.WeeklyOffDays.Distinct().Order()],
        };

        var problem = clean.Name.Length == 0 ? AttendanceRules.NoName
            : clean.End <= clean.Start ? AttendanceRules.NightShift
            : clean.WeeklyOffDays.Any(day => day is < 1 or > 7) ? AttendanceRules.NoDays
            : clean.GraceMinutes < 0 ? AttendanceRules.WrongGrace
            : clean.HalfDayBelowMinutes <= 0 ? AttendanceRules.WrongHalf
            : clean.DoubleTapMinutes < 0 ? AttendanceRules.WrongTap
            : clean.WeeklyOffDays.Count >= 7 ? AttendanceRules.AllDaysOff
            : clean.GraceMinutes > 120 ? AttendanceRules.GraceTooLong
            : clean.DoubleTapMinutes > 30 ? AttendanceRules.TapTooLong
            : clean.HalfDayBelowMinutes > (clean.End - clean.Start).TotalMinutes ? AttendanceRules.HalfTooLong
            : null;

        if (problem is not null)
        {
            return AttendanceRules.Wrong<long>(problem);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var shifts = unit.Attendance.Shifts();

            if (id is { } known && shifts.All(shift => shift.Id != known))
            {
                return AttendanceRules.Rule<long>(AttendanceRules.NotFound);
            }

            if (shifts.Any(shift => shift.Id != id && string.Equals(shift.Name, clean.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.NameUsed);
            }

            var old = id is { } one ? shifts.First(shift => shift.Id == one) : null;
            var saved = unit.Attendance.SaveShift(id, clean, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                old is null ? "ADD" : "EDIT", "shift_group", saved,
                OldValues: old is null ? null : Changed(Describe(old.Details), Describe(clean)),
                NewValues: old is null ? Describe(clean) : Changed(Describe(clean), Describe(old.Details))));

            // The hours change the days of everyone on this shift that are not final yet (DEC-112).
            var onIt = unit.Attendance.StaffShifts().Where(row => row.ShiftId == saved).ToList();

            if (onIt.Count > 0)
            {
                WorkOutDaysAction.Refresh(unit, user, clock, onIt.Min(row => row.FromDate), clock.Today, onIt.Select(row => row.StaffId).ToHashSet());
            }

            unit.Commit();
            return Result.Success(saved);
        }));
    }

    private static Dictionary<string, object?> Describe(ShiftDetails shift) => new()
    {
        ["name"] = shift.Name,
        ["startsAt"] = shift.Start.ToString("HH:mm", CultureInfo.InvariantCulture),
        ["endsAt"] = shift.End.ToString("HH:mm", CultureInfo.InvariantCulture),
        ["graceMinutes"] = shift.GraceMinutes,
        ["halfDayBelowMinutes"] = shift.HalfDayBelowMinutes,
        ["doubleTapMinutes"] = shift.DoubleTapMinutes,
        ["weeklyOffDays"] = string.Join(',', shift.WeeklyOffDays),
    };

    // The history lists the name, and only the values that changed (BUG-280).
    private static Dictionary<string, object?> Changed(Dictionary<string, object?> mine, Dictionary<string, object?> other) =>
        mine.Where(pair => pair.Key == "name" || !Equals(pair.Value, other[pair.Key])).ToDictionary(pair => pair.Key, pair => pair.Value);
}

/// <summary>Switches a shift off or on. A shift that staff follow stays in the old records.</summary>
public sealed class SetShiftActiveAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, bool active)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var shift = unit.Attendance.Shifts().FirstOrDefault(one => one.Id == id);

                if (shift is null)
                {
                    return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
                }

                if (shift.IsActive != active)
                {
                    unit.Attendance.SetShiftActive(id, active, user.Id, clock.UtcNow);
                    unit.History.Add(user, new HistoryEntry(
                        "EDIT", "shift_group", id, OldValues: new { name = shift.Name, inUse = !active }, NewValues: new { name = shift.Name, inUse = active }));
                    unit.Commit();
                }

                return Result.Success(true);
            }));
    }
}

/// <summary>
/// Puts a staff member on a shift from a day. Days before it keep the shift they had (TEST-142).
/// A shift whose times the school has not saved yet cannot be used (DEC-30).
/// </summary>
public sealed class AssignShiftAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long staffId, long shiftId, DateOnly? from)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (from is not { } day)
        {
            return AttendanceRules.Wrong<bool>(AttendanceRules.NoDay);
        }

        if (!AttendanceRules.Near(day, clock.Today))
        {
            return AttendanceRules.Wrong<bool>(AttendanceRules.FarDay);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var staff = unit.Staff.Get(staffId);
            var shift = unit.Attendance.Shifts().FirstOrDefault(one => one.Id == shiftId);

            if (staff is null)
            {
                return AttendanceRules.Wrong<bool>(AttendanceRules.NoStaff);
            }

            if (shift is null)
            {
                return AttendanceRules.Wrong<bool>(AttendanceRules.NoShift);
            }

            if (!shift.IsConfirmed)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.NotConfirmed);
            }

            if (!shift.IsActive)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.ShiftOff);
            }

            if (staff.LeftOn is { } left && day > left)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.StaffLeft);
            }

            if (day < staff.Details.JoinedOn)
            {
                return AttendanceRules.Wrong<bool>(AttendanceRules.BeforeJoining);
            }

            var before = unit.Attendance.ShiftOn(staffId, day);

            if (before?.Id == shiftId)
            {
                return Result.Success(true);
            }

            unit.Attendance.AssignShift(staffId, shiftId, day, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "SHIFT", "staff", staffId,
                OldValues: new { shift = before?.Name },
                NewValues: new { staff = AttendanceRules.StaffText(staff), shift = shift.Name, from = AttendanceRules.Text(day) }));
            WorkOutDaysAction.Refresh(unit, user, clock, day, clock.Today, new HashSet<long> { staffId });
            unit.Commit();
            return Result.Success(true);
        }));
    }
}
