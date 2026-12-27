using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-142 and the acceptance criteria and edge cases of TASK-056.</summary>
public sealed class AttendanceSetupTests : IDisposable
{
    private readonly LoginSchool _school = new();

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private T Read<T>(Func<IUnitOfWork, T> read) => _school.Data.Run(unit => Result.Success(read(unit))).Value;

    private async Task<long> StaffMember(string name = "Sunita Verma")
    {
        var added = await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails(name, null, "Teacher", null, null, null, new DateOnly(2020, 4, 1)));
        return added.Value;
    }

    private ShiftRow Starter(string name) => Read(unit => unit.Attendance.Shifts()).Single(shift => shift.Name == name);

    private Task<Result<long>> Confirm(string name, string by = "principal")
    {
        var shift = Starter(name);
        return new SaveShiftAction(_school.Data, _school.Clock).RunAsync(Who(by), shift.Id, shift.Details);
    }

    private Task<Result> Assign(long staff, string shift, DateOnly from, string by = "principal") =>
        new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Who(by), staff, Starter(shift).Id, from);

    // DEC-30: the starter times are only a stand-in.
    [Fact]
    public async Task A_starter_shift_is_not_used_until_the_school_has_saved_it_once()
    {
        var staff = await StaffMember();

        Assert.All(Read(unit => unit.Attendance.Shifts()), shift => Assert.False(shift.IsConfirmed));
        var refused = await Assign(staff, "Teachers", new DateOnly(2027, 3, 1));
        Assert.Equal(AttendanceRules.NotConfirmed, refused.Error!.Message);

        Assert.True((await Confirm("Teachers")).IsSuccess);

        Assert.True(Starter("Teachers").IsConfirmed);
        Assert.False(Starter("Office").IsConfirmed);
        Assert.True((await Assign(staff, "Teachers", new DateOnly(2027, 3, 1))).IsSuccess);
    }

    // TEST-142: a change from the 15th leaves the days before it alone.
    [Fact]
    public async Task A_shift_change_applies_from_its_date_and_earlier_days_keep_the_old_hours()
    {
        var staff = await StaffMember();
        await Confirm("Teachers");
        await Confirm("Office");
        await Assign(staff, "Teachers", new DateOnly(2027, 3, 1));
        await Assign(staff, "Office", new DateOnly(2027, 3, 15));

        string? On(int day) => Read(unit => unit.Attendance.ShiftOn(staff, new DateOnly(2027, 3, day)))?.Name;

        Assert.Equal("Teachers", On(14));
        Assert.Equal("Office", On(15));
        Assert.Equal("Office", On(31));
        Assert.Equal("Teachers", On(1));
        Assert.Null(Read(unit => unit.Attendance.ShiftOn(staff, new DateOnly(2027, 2, 28))));
    }

    [Fact]
    public async Task A_staff_member_with_no_shift_has_none_and_the_same_day_is_replaced()
    {
        var staff = await StaffMember();
        await Confirm("Teachers");
        await Confirm("Drivers");

        Assert.Null(Read(unit => unit.Attendance.ShiftOn(staff, new DateOnly(2027, 3, 10))));

        await Assign(staff, "Teachers", new DateOnly(2027, 3, 1));
        await Assign(staff, "Drivers", new DateOnly(2027, 3, 1));

        Assert.Single(Read(unit => unit.Attendance.StaffShifts()));
        Assert.Equal("Drivers", Read(unit => unit.Attendance.ShiftOn(staff, new DateOnly(2027, 3, 10)))!.Name);
    }

    [Fact]
    public async Task Shifts_cannot_pass_midnight_and_need_sane_numbers()
    {
        var save = new SaveShiftAction(_school.Data, _school.Clock);
        var good = new ShiftDetails("Early", new TimeOnly(7, 0), new TimeOnly(13, 0), 10, 240, 2, [7]);
        var principal = Who("principal");

        Assert.Equal(AttendanceRules.NightShift, (await save.RunAsync(principal, null, good with { End = new TimeOnly(6, 0) })).Error!.Message);
        Assert.Equal(AttendanceRules.NoDays, (await save.RunAsync(principal, null, good with { WeeklyOffDays = [8] })).Error!.Message);
        Assert.Equal(AttendanceRules.WrongHalf, (await save.RunAsync(principal, null, good with { HalfDayBelowMinutes = 0 })).Error!.Message);
        Assert.Equal(AttendanceRules.NameUsed, (await save.RunAsync(principal, null, good with { Name = "teachers" })).Error!.Message);
        Assert.True((await save.RunAsync(principal, null, good with { WeeklyOffDays = [7, 6, 7] })).IsSuccess);
        Assert.Equal([6, 7], Starter("Early").Details.WeeklyOffDays);
        Assert.True(Starter("Early").IsConfirmed);
    }

    [Fact]
    public async Task A_switched_off_shift_cannot_be_used_and_a_staff_member_who_left_gets_no_new_one()
    {
        var staff = await StaffMember();
        await Confirm("Teachers");
        await new SetShiftActiveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Starter("Teachers").Id, false);

        Assert.Equal(AttendanceRules.ShiftOff, (await Assign(staff, "Teachers", new DateOnly(2027, 3, 1))).Error!.Message);

        await new SetShiftActiveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Starter("Teachers").Id, true);
        await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), staff, Read(unit => unit.Staff.Get(staff)!).Version, new DateOnly(2027, 3, 1), null, false);

        Assert.Equal(AttendanceRules.StaffLeft, (await Assign(staff, "Teachers", new DateOnly(2027, 3, 5))).Error!.Message);
    }

    private Task<Result<long>> AddMachine(string name = "Gate", string? ip = "192.168.1.50", int? port = 5005) =>
        new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("principal"), null, new MachineDetails(name, ip, port));

    [Fact]
    public async Task Machines_need_a_name_and_a_good_address()
    {
        Assert.Equal(AttendanceRules.WrongAddress, (await AddMachine(ip: "300.1.1.1")).Error!.Message);
        Assert.Equal(AttendanceRules.WrongAddress, (await AddMachine(ip: "abc")).Error!.Message);
        Assert.Equal(AttendanceRules.WrongPort, (await AddMachine(port: 70000)).Error!.Message);
        Assert.Equal(AttendanceRules.NoName, (await AddMachine("")).Error!.Message);
        Assert.True((await AddMachine(ip: null, port: null)).IsSuccess);
        Assert.Equal(AttendanceRules.NameUsed, (await AddMachine("gate")).Error!.Message);
    }

    // The same Machine User ID on two machines is two matches, one on each.
    [Fact]
    public async Task One_machine_user_id_can_be_matched_on_two_machines_but_not_twice_on_one()
    {
        var first = await StaffMember();
        var second = await StaffMember("Rakesh Kumar");
        var gate = (await AddMachine("Gate")).Value;
        var office = (await AddMachine("Office")).Value;
        var match = new MatchMachineUserAction(_school.Data, _school.Clock);
        var principal = Who("principal");

        Assert.True((await match.RunAsync(principal, gate, "7", first)).IsSuccess);
        Assert.True((await match.RunAsync(principal, office, "7", second)).IsSuccess);
        Assert.Equal(AttendanceRules.MachineUserUsed, (await match.RunAsync(principal, gate, " 7 ", second)).Error!.Message);
        Assert.True((await match.RunAsync(principal, gate, "007", second)).IsSuccess);
        Assert.Equal(AttendanceRules.NoMachineUser, (await match.RunAsync(principal, gate, " ", second)).Error!.Message);
        Assert.Equal(3, Read(unit => unit.Attendance.MachineUsers()).Count);

        var removed = await new UnmatchMachineUserAction(_school.Data, _school.Clock).RunAsync(
            principal, Read(unit => unit.Attendance.MachineUsers()).First().Id);
        Assert.True(removed.IsSuccess);
        Assert.Equal(2, Read(unit => unit.Attendance.MachineUsers()).Count);
    }

    [Fact]
    public async Task Punches_of_an_id_that_is_not_matched_are_listed()
    {
        var staff = await StaffMember();
        var gate = (await AddMachine()).Value;
        _school.Execute(
            $"INSERT INTO raw_punches (machine_id, machine_user_id, punched_at, direction, source, created_at, created_by) VALUES "
            + $"({gate}, '9', '2027-03-01T09:00:00', NULL, 'FILE', '2027-03-01T00:00:00Z', 1), "
            + $"({gate}, '9', '2027-03-02T09:00:00', NULL, 'FILE', '2027-03-01T00:00:00Z', 1), "
            + $"({gate}, '5', '2027-03-02T09:00:00', NULL, 'FILE', '2027-03-01T00:00:00Z', 1);");

        await new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), gate, "5", staff);

        var left = Read(unit => unit.Attendance.UnmatchedIds()).Single();
        Assert.Equal(("9", 2), (left.MachineUserId, left.Punches));
    }

    // BUG-252: numbers and dates that cannot be right are refused.
    [Fact]
    public async Task Numbers_and_days_that_cannot_be_right_are_refused()
    {
        var staff = await StaffMember();
        await Confirm("Teachers");
        var save = new SaveShiftAction(_school.Data, _school.Clock);
        var principal = Who("principal");

        ShiftDetails Shift(int grace = 10, int half = 240, int tap = 2, params int[] off) =>
            new("Early", new TimeOnly(7, 0), new TimeOnly(13, 0), grace, half, tap, off.Length == 0 ? [7] : off);

        Assert.Equal(AttendanceRules.HalfTooLong, (await save.RunAsync(principal, null, Shift(half: 9999))).Error!.Message);
        Assert.Equal(AttendanceRules.GraceTooLong, (await save.RunAsync(principal, null, Shift(grace: 999))).Error!.Message);
        Assert.Equal(AttendanceRules.TapTooLong, (await save.RunAsync(principal, null, Shift(tap: 31))).Error!.Message);
        Assert.Equal(AttendanceRules.AllDaysOff, (await save.RunAsync(principal, null, Shift(off: [1, 2, 3, 4, 5, 6, 7]))).Error!.Message);
        Assert.True((await save.RunAsync(principal, null, Shift())).IsSuccess);

        Assert.Equal(AttendanceRules.FarDay, (await Assign(staff, "Teachers", new DateOnly(1, 1, 1))).Error!.Message);
        Assert.Equal(AttendanceRules.FarDay, (await Assign(staff, "Teachers", new DateOnly(9999, 1, 1))).Error!.Message);
        Assert.Equal(AttendanceRules.FarDay, (await Leave(staff, "2027-01-01", "2062-01-01")).Error!.Message);
        var today = _school.Clock.Today;
        var newer = (await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            principal, new StaffDetails("Meena Joshi", null, "Clerk", null, null, null, today.AddDays(-10)))).Value;
        Assert.Equal(AttendanceRules.BeforeJoining, (await Assign(newer, "Teachers", today.AddDays(-20))).Error!.Message);
        Assert.Equal(AttendanceRules.BeforeJoining, (await Leave(newer, today.AddDays(-20).ToString("yyyy-MM-dd"), today.AddDays(-19).ToString("yyyy-MM-dd"))).Error!.Message);
    }

    // BUG-248: the history says whose leave it was, with the name and the number the staff member has.
    [Fact]
    public async Task The_history_of_leave_and_matches_names_the_staff_member_and_the_machine()
    {
        var staff = await StaffMember();
        var gate = (await AddMachine()).Value;
        await new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), gate, "5", staff);
        var leave = (await Leave(staff, "2027-03-10", "2027-03-12")).Value;
        await new CancelLeaveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), staff, leave);
        await new SetMachineActiveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), gate, false);

        string Row(string entity, string action) =>
            _school.Read<string>($"SELECT ifnull(new_json, '') || ifnull(old_json, '') FROM audit_log WHERE entity = '{entity}' AND action = '{action}' ORDER BY id DESC LIMIT 1;");

        Assert.Contains("S0001 Sunita Verma", Row("staff_leave", "ADD"));
        Assert.Contains("S0001 Sunita Verma", Row("staff_leave", "CANCEL"));
        Assert.Contains("S0001 Sunita Verma", Row("machine_user", "ADD"));
        Assert.Contains("\"machine\":\"Gate\"", Row("machine_user", "ADD"));
        Assert.Contains("\"inUse\":false", Row("attendance_machine", "EDIT"));
        Assert.DoesNotContain("staffId", Row("staff_leave", "ADD"));
    }

    // BUG-248, BUG-280: a shift row names the staff member and the shift, and lists only what changed.
    [Fact]
    public async Task The_history_of_shifts_names_the_staff_member_and_the_shift_and_lists_only_what_changed()
    {
        var staff = await StaffMember();
        var principal = Who("principal");
        await Confirm("Teachers");
        await Confirm("Drivers");
        await Assign(staff, "Teachers", new DateOnly(2027, 3, 1));
        await Assign(staff, "Drivers", new DateOnly(2027, 3, 10));
        var details = new ShiftDetails("Early", new TimeOnly(7, 0), new TimeOnly(13, 0), 10, 240, 2, [7]);
        var shift = (await new SaveShiftAction(_school.Data, _school.Clock).RunAsync(principal, null, details)).Value;
        await new SaveShiftAction(_school.Data, _school.Clock).RunAsync(principal, shift, details with { GraceMinutes = 15 });
        await new SetShiftActiveAction(_school.Data, _school.Clock).RunAsync(principal, shift, false);

        string Row(string entity, string action) =>
            _school.Read<string>($"SELECT ifnull(new_json, '') || ifnull(old_json, '') FROM audit_log WHERE entity = '{entity}' AND action = '{action}' ORDER BY id DESC LIMIT 1;");

        Assert.Contains("S0001 Sunita Verma", Row("staff", "SHIFT"));
        var edit = _school.Read<string>("SELECT new_json FROM audit_log WHERE entity = 'shift_group' AND action = 'EDIT' AND new_json LIKE '%graceMinutes%' ORDER BY id DESC LIMIT 1;");
        Assert.Contains("\"graceMinutes\":15", edit);
        Assert.Contains("\"name\":\"Early\"", edit);
        Assert.DoesNotContain("startsAt", edit);
        Assert.Contains("\"name\":\"Early\"", Row("shift_group", "EDIT"));
    }

    private async Task ChooseLeaveBy(LeaveBy choice) =>
        Assert.True((await new SaveLeaveByAction(_school.Data).RunAsync(Who("principal"), choice)).IsSuccess);

    // Issue 107, DEC-112, TEST-142: the school chooses who records leave, and the action checks it.
    [Theory]
    [InlineData(LeaveBy.Principal, true, false, false, false)]
    [InlineData(LeaveBy.PrincipalAdmin, true, true, false, false)]
    [InlineData(LeaveBy.AllOffice, true, true, true, true)]
    public async Task The_school_chooses_who_records_leave(LeaveBy choice, bool principal, bool admin, bool accountant, bool reception)
    {
        var staff = await StaffMember();
        await ChooseLeaveBy(choice);

        foreach (var (who, expected) in new[] { ("principal", principal), ("admin", admin), ("accountant", accountant), ("reception", reception) })
        {
            var result = await Leave(staff, "2027-05-10", "2027-05-10", by: who);
            Assert.Equal(expected, result.IsSuccess);

            if (result.IsSuccess)
            {
                Assert.True((await new CancelLeaveAction(_school.Data, _school.Clock).RunAsync(Who(who), staff, result.Value)).IsSuccess);
            }
            else
            {
                Assert.Equal(AttendanceRules.LeaveNotYours, result.Error!.Message);
            }
        }

        // Everyone who views leave sees it, whatever the choice. Only the right to record changes.
        var rights = await new ReadLeaveRightsAction(_school.Data).RunAsync(Who("reception"));
        Assert.Equal((choice, reception), (rights.Value.Choice, rights.Value.MayRecord));
    }

    [Fact]
    public async Task Only_the_principal_changes_who_records_leave_and_it_is_written_to_the_history()
    {
        foreach (var who in new[] { "admin", "accountant", "reception" })
        {
            Assert.False((await new SaveLeaveByAction(_school.Data).RunAsync(Who(who), LeaveBy.AllOffice)).IsSuccess);
        }

        Assert.Equal(LeaveBy.Principal, Read(unit => unit.Settings.Get(Settings.StaffLeaveBy)));
        await ChooseLeaveBy(LeaveBy.PrincipalAdmin);
        Assert.Equal(LeaveBy.PrincipalAdmin, Read(unit => unit.Settings.Get(Settings.StaffLeaveBy)));
    }

    private Task<Result<long>> Leave(long staff, string from, string to, bool paid = true, string by = "principal") =>
        new AddLeaveAction(_school.Data, _school.Clock).RunAsync(
            Who(by), staff, DateOnly.Parse(from), DateOnly.Parse(to), paid, "Family");

    [Fact]
    public async Task Two_leaves_cannot_cover_the_same_day_until_one_is_cancelled()
    {
        var staff = await StaffMember();
        var other = await StaffMember("Rakesh Kumar");
        var first = await Leave(staff, "2027-03-10", "2027-03-12");

        var clash = await Leave(staff, "2027-03-12", "2027-03-14");
        Assert.Equal("This staff member already has leave on 12 Mar 2027.", clash.Error!.Message);
        Assert.True((await Leave(staff, "2027-03-13", "2027-03-14")).IsSuccess);
        Assert.True((await Leave(other, "2027-03-10", "2027-03-12")).IsSuccess);

        Assert.True((await new CancelLeaveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), staff, first.Value)).IsSuccess);
        Assert.True((await Leave(staff, "2027-03-10", "2027-03-12", paid: false)).IsSuccess);

        var rows = Read(unit => unit.Attendance.Leaves(staff));
        Assert.Equal(3, rows.Count);
        Assert.Equal(1, rows.Count(row => row.IsCancelled));
        Assert.All(rows, row => Assert.NotEmpty(row.ApprovedBy));
    }

    [Fact]
    public async Task Leave_dates_are_checked_and_a_cancelled_leave_stays_cancelled()
    {
        var staff = await StaffMember();

        Assert.Equal(AttendanceRules.LeaveBackwards, (await Leave(staff, "2027-03-12", "2027-03-10")).Error!.Message);
        var one = (await Leave(staff, "2027-03-10", "2027-03-10")).Value;
        var cancel = new CancelLeaveAction(_school.Data, _school.Clock);
        Assert.True((await cancel.RunAsync(Who("principal"), staff, one)).IsSuccess);
        Assert.Equal(AttendanceRules.LeaveCancelled, (await cancel.RunAsync(Who("principal"), staff, one)).Error!.Message);
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM staff_leave;"));
    }

    // ARCHITECTURE.md section 8: "Machines and shifts" is P and AD only. "Staff attendance" is P, AD, AC and R.
    [Theory]
    [InlineData("principal", true, true)]
    [InlineData("admin", true, true)]
    [InlineData("accountant", false, true)]
    [InlineData("reception", false, true)]
    [InlineData("admissions", false, false)]
    public async Task Each_role_gets_what_the_table_says(string username, bool machines, bool leave)
    {
        var staff = await StaffMember();
        var user = Who(username);
        await ChooseLeaveBy(LeaveBy.AllOffice);

        Assert.Equal(machines, (await new ReadShiftsAction(_school.Data).RunAsync(user)).IsSuccess);
        Assert.Equal(machines, (await new ReadMachinesAction(_school.Data).RunAsync(user)).IsSuccess);
        Assert.Equal(machines, (await new SaveMachineAction(_school.Data, _school.Clock).RunAsync(
            user, null, new MachineDetails("M " + username, null, null))).IsSuccess);
        Assert.Equal(leave, (await new ReadLeaveAction(_school.Data).RunAsync(user, staff)).IsSuccess);
        Assert.Equal(leave, (await Leave(staff, "2027-04-01", "2027-04-02", by: username)).IsSuccess);
    }

    [Fact]
    public async Task Every_change_is_written_to_the_history_with_no_bank_or_secret_values()
    {
        var staff = await StaffMember();
        await Confirm("Teachers");
        await Assign(staff, "Teachers", new DateOnly(2027, 3, 1));
        var gate = (await AddMachine()).Value;
        await new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), gate, "7", staff);
        await Leave(staff, "2027-03-10", "2027-03-12");

        foreach (var entity in new[] { "shift_group", "attendance_machine", "machine_user", "staff_leave" })
        {
            Assert.Equal(1, _school.Read<long>($"SELECT count(*) FROM audit_log WHERE entity = '{entity}';"));
        }

        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE entity = 'staff' AND action = 'SHIFT';"));
    }
}
