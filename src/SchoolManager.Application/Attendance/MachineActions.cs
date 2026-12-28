using System.Net;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Attendance;

/// <summary>What UI-29 shows for machines: the machines, their matched IDs, the IDs not matched yet, and the staff.</summary>
public sealed record MachineList(
    IReadOnlyList<MachineRow> Machines,
    IReadOnlyList<MachineUserRow> Users,
    IReadOnlyList<UnmatchedId> Unmatched,
    IReadOnlyList<StaffRow> Staff,
    IReadOnlyList<MachineLinkRow>? Links = null);

public sealed class ReadMachinesAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.View);

    public async Task<Result<MachineList>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<MachineList>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(new MachineList(
                unit.Attendance.Machines(),
                unit.Attendance.MachineUsers(),
                unit.Attendance.UnmatchedIds(),
                unit.Staff.List(),
                unit.Attendance.MachineLinks()))));
    }
}

/// <summary>
/// Adds a machine, or changes one. The file import always works (DEC-06), so a machine needs no address;
/// the address and port are for the direct link in stage 3.
/// </summary>
public sealed class SaveMachineAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result<long>> RunAsync(CurrentUser user, long? id, MachineDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var allowed = AttendanceRules.Allowed<long>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var ip = TextCleaner.Clean(details.IpAddress);
        var clean = details with { Name = TextCleaner.Clean(details.Name), IpAddress = ip.Length == 0 ? null : ip };

        var problem = clean.Name.Length == 0 ? AttendanceRules.NoName
            : clean.IpAddress is { } address && !IsAddress(address) ? AttendanceRules.WrongAddress
            : clean.Port is < 1 or > 65535 ? AttendanceRules.WrongPort
            : null;

        if (problem is not null)
        {
            return AttendanceRules.Wrong<long>(problem);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var machines = unit.Attendance.Machines();

            if (id is { } known && machines.All(machine => machine.Id != known))
            {
                return AttendanceRules.Rule<long>(AttendanceRules.NotFound);
            }

            if (machines.Any(machine => machine.Id != id && string.Equals(machine.Name, clean.Name, StringComparison.OrdinalIgnoreCase)))
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.NameUsed);
            }

            var old = machines.FirstOrDefault(machine => machine.Id == id);
            // A new address or port switches the direct link off, and the history says so.
            var switchedOff = old is not null && (old.Details.IpAddress != clean.IpAddress || old.Details.Port != clean.Port)
                && unit.Attendance.MachineLinks().Any(link => link.MachineId == old.Id && link.LinkOn);
            var saved = id ?? unit.Attendance.AddMachine(clean, user.Id, clock.UtcNow);

            if (id is not null)
            {
                unit.Attendance.ChangeMachine(saved, clean, user.Id, clock.UtcNow);
            }

            unit.History.Add(user, new HistoryEntry(
                old is null ? "ADD" : "EDIT", "attendance_machine", saved,
                OldValues: old is null ? null : switchedOff ? new { name = old.Details.Name, ipAddress = old.Details.IpAddress, port = old.Details.Port, linkOn = true } : Describe(old.Details),
                NewValues: switchedOff ? new { name = clean.Name, ipAddress = clean.IpAddress, port = clean.Port, linkOn = false } : Describe(clean)));
            unit.Commit();
            return Result.Success(saved);
        }));
    }

    private static bool IsAddress(string text) => IPAddress.TryParse(text, out _) && text.Count(c => c == '.') == 3;

    private static object Describe(MachineDetails machine) => new { name = machine.Name, ipAddress = machine.IpAddress, port = machine.Port };
}

public sealed class SetMachineActiveAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, bool active)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var machine = unit.Attendance.Machines().FirstOrDefault(one => one.Id == id);

                if (machine is null)
                {
                    return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
                }

                if (machine.IsActive != active)
                {
                    unit.Attendance.SetMachineActive(id, active, user.Id, clock.UtcNow);
                    unit.History.Add(user, new HistoryEntry(
                        "EDIT", "attendance_machine", id, OldValues: new { name = machine.Name, inUse = !active }, NewValues: new { name = machine.Name, inUse = active }));
                    unit.Commit();
                }

                return Result.Success(true);
            }));
    }
}

/// <summary>
/// Matches a Machine User ID on one machine to a staff member. The same ID on another machine is a
/// different person's number there, so it is matched on its own. A staff member may have an ID on
/// several machines.
/// </summary>
public sealed class MatchMachineUserAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result<long>> RunAsync(CurrentUser user, long machineId, string? machineUserId, long staffId)
    {
        var allowed = AttendanceRules.Allowed<long>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var number = TextCleaner.Clean(machineUserId);

        if (number.Length == 0)
        {
            return AttendanceRules.Wrong<long>(AttendanceRules.NoMachineUser);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Attendance.Machines().All(machine => machine.Id != machineId))
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.NoMachine);
            }

            if (unit.Staff.Get(staffId) is not { } staff)
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.NoStaff);
            }

            if (staff.HasLeft)
            {
                return AttendanceRules.Rule<long>(AttendanceRules.StaffLeft);
            }

            // IDs are compared as typed, so "007" and "7" are two different numbers on the machine.
            if (unit.Attendance.MachineUsers().Any(one => one.MachineId == machineId && one.MachineUserId == number))
            {
                return AttendanceRules.Wrong<long>(AttendanceRules.MachineUserUsed);
            }

            var id = unit.Attendance.AddMachineUser(machineId, number, staffId, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "machine_user", id,
                NewValues: new
                {
                    machine = unit.Attendance.Machines().First(machine => machine.Id == machineId).Name,
                    machineUserId = number,
                    staff = AttendanceRules.StaffText(staff),
                }));

            // The punches of this ID were waiting for a name. Those days are worked out again.
            if (unit.Attendance.StaffPunches(DateOnly.MinValue, DateOnly.MaxValue).Where(punch => punch.StaffId == staffId).Select(punch => punch.Day).ToList() is { Count: > 0 } days)
            {
                WorkOutDaysAction.Refresh(unit, user, clock, days.Min(), clock.Today, new HashSet<long> { staffId });
            }

            unit.Commit();
            return Result.Success(id);
        }));
    }
}

/// <summary>Takes a match away. The punches already kept stay in <c>raw_punches</c> (RULE-33).</summary>
public sealed class UnmatchMachineUserAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.MachinesAndShifts, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var found = unit.Attendance.MachineUsers().FirstOrDefault(one => one.Id == id);

                if (found is null)
                {
                    return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
                }

                // The days of this person's punches were worked out with this match. Without it they are worked out again, so that
                // nobody keeps the attendance of somebody else.
                var days = unit.Attendance.StaffPunches(DateOnly.MinValue, DateOnly.MaxValue)
                    .Where(punch => punch.StaffId == found.StaffId).Select(punch => punch.Day).ToList();
                unit.Attendance.RemoveMachineUser(id);

                if (days.Count > 0)
                {
                    WorkOutDaysAction.Refresh(unit, user, clock, days.Min(), clock.Today, new HashSet<long> { found.StaffId });
                }

                unit.History.Add(user, new HistoryEntry(
                    "REMOVE", "machine_user", id,
                    OldValues: new
                    {
                        machine = unit.Attendance.Machines().FirstOrDefault(machine => machine.Id == found.MachineId)?.Name,
                        machineUserId = found.MachineUserId,
                        staff = unit.Staff.Get(found.StaffId) is { } who ? AttendanceRules.StaffText(who) : null,
                    }));
                unit.Commit();
                return Result.Success(true);
            }));
    }
}
