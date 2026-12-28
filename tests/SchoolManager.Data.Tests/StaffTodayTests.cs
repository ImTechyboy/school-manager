using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-147 and TEST-187: "Staff today" is read from the punches, the leave and the machine, and changes nothing (TASK-085, DEC-124).</summary>
public sealed class StaffTodayTests : IDisposable
{
    // 1 March 2027 is a Monday. The shift is 09:00 to 15:00 with 15 minutes of grace.
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private readonly LoginSchool _school = new();
    private readonly long _machine;
    private readonly long _shift;
    private readonly Dictionary<string, long> _staff = [];

    public StaffTodayTests()
    {
        _shift = new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), null, new ShiftDetails("Day", new TimeOnly(9, 0), new TimeOnly(15, 0), 15, 240, 2, [7])).GetAwaiter().GetResult().Value;
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("principal"), null, new MachineDetails("Gate", null, null)).GetAwaiter().GetResult().Value;
        At("08:00");
    }

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    // The school's clock says this time on the Monday, on the clock of this PC.
    private void At(string time) =>
        _school.Clock.UtcNow = new DateTimeOffset(Monday.ToDateTime(TimeOnly.Parse(time), DateTimeKind.Local));

    private long Person(string name, bool shift = true, int id = 0)
    {
        var staff = new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails(name, null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        _staff[name] = staff;

        if (shift)
        {
            Assert.True(new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Who("principal"), staff, _shift, new DateOnly(2027, 1, 4)).GetAwaiter().GetResult().IsSuccess);
        }

        var number = id == 0 ? _staff.Count : id;
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _machine, number.ToString(System.Globalization.CultureInfo.InvariantCulture), staff).GetAwaiter().GetResult().IsSuccess);
        return staff;
    }

    private void Punch(string name, params string[] times)
    {
        var number = _school.Data.Run(unit => Result.Success(unit.Attendance.MachineUsers())).Value.Single(user => user.StaffId == _staff[name]).MachineUserId;

        foreach (var time in times)
        {
            _school.Execute(
                $"INSERT INTO raw_punches (machine_id, machine_user_id, punched_at, source, created_at, created_by) VALUES ({_machine}, '{number}', '{Monday:yyyy-MM-dd}T{time}:00', 'FILE', '2027-03-01T00:00:00Z', 1);");
        }
    }

    private async Task<StaffToday> Read(string who = "principal") =>
        (await new ReadStaffTodayAction(_school.Data, _school.Clock).RunAsync(Who(who))).Value;

    private static TodayStatus Of(StaffToday today, string name) => today.Rows.Single(row => row.Name == name).Status;

    private void LinkOn(string lastRead, int failed = 0) => _school.Execute(
        $"UPDATE attendance_machine SET link_on = 1, check_minutes = 5, last_read_ok_at = '{lastRead}', failed_reads = {failed} WHERE id = {_machine};");

    [Fact]
    public async Task A_punch_at_08_55_is_present_and_nobody_is_absent_before_the_shift_ends()
    {
        Person("Kavita Rao");
        Person("Rohit Bhatt");
        Punch("Kavita Rao", "08:55");
        At("09:00");

        var today = await Read();

        Assert.Equal(TodayStatus.Present, Of(today, "Kavita Rao"));
        Assert.Equal(TodayStatus.NotArrivedYet, Of(today, "Rohit Bhatt"));
        Assert.Equal((1, 0, 0, 1, 0), (today.Present, today.Late, today.OnLeave, today.NotArrived, today.Absent));
        var kavita = today.Rows.Single(row => row.Name == "Kavita Rao");
        Assert.Equal((new TimeOnly(8, 55), (TimeOnly?)null, "9:00 AM - 3:00 PM"), (kavita.In, kavita.Out, kavita.Shift));

        At("15:00");
        Assert.Equal(TodayStatus.Absent, Of(await Read(), "Rohit Bhatt"));
    }

    [Fact]
    public async Task A_cutoff_makes_a_person_absent_earlier_and_a_late_first_punch_says_that_it_needs_approval()
    {
        Person("Rohit Bhatt");
        Person("Farhan Sheikh");
        Punch("Farhan Sheikh", "11:42");
        Assert.True((await new SaveFirstPunchCutoffAction(_school.Data, _school.Clock).RunAsync(Who("principal"), 120)).IsSuccess);
        At("10:59");
        Assert.Equal(TodayStatus.NotArrivedYet, Of(await Read(), "Rohit Bhatt"));

        At("12:00");
        var today = await Read();
        Assert.Equal(TodayStatus.Absent, Of(today, "Rohit Bhatt"));
        Assert.Equal((TodayStatus.Absent, "Punched 11:42, needs approval"), (Of(today, "Farhan Sheikh"), today.Rows.Single(row => row.Name == "Farhan Sheikh").Note));
    }

    [Fact]
    public async Task Staff_on_leave_are_never_absent_and_somebody_with_no_shift_and_no_punch_is_not_listed()
    {
        var anita = Person("Anita Deshmukh");
        Person("Lata Iyer", shift: false);
        Person("Meena Rao", shift: false);
        Punch("Meena Rao", "10:30");
        Assert.True((await new AddLeaveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), anita, Monday, Monday, true, "Fever")).IsSuccess);
        At("16:00");

        var today = await Read();

        Assert.Equal(TodayStatus.OnLeave, Of(today, "Anita Deshmukh"));
        Assert.DoesNotContain(today.Rows, row => row.Name == "Lata Iyer");
        Assert.Equal(TodayStatus.Present, Of(today, "Meena Rao"));
        Assert.Equal((1, 0, 1, 0, 0), (today.Present, today.Late, today.OnLeave, today.NotArrived, today.Absent));
    }

    [Fact]
    public async Task A_machine_that_was_not_read_in_time_hides_the_two_counts_and_says_so()
    {
        Person("Rohit Bhatt");
        At("12:00");

        // No machine on the link: hand marks and imported punches only, and no line about a machine.
        var none = await Read();
        Assert.Equal(new TodayMachine(false, true, null), none.Machine);
        Assert.Equal((1, 0), (none.NotArrived, none.Absent));

        // Read 11:58 PC time: fresh. 3 intervals of 5 minutes later it is too old. Not read today, or a failed read since, is not fresh either.
        string Stamp(string time) => new DateTimeOffset(Monday.ToDateTime(TimeOnly.Parse(time), DateTimeKind.Local)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
        LinkOn(Stamp("11:58"));
        var fresh = await Read();
        Assert.True(fresh.Machine.Fresh);
        Assert.Equal((1, 0), (fresh.NotArrived, fresh.Absent));

        LinkOn(Stamp("11:44"));
        var old = await Read();
        Assert.Equal((false, null, null), (old.Machine.Fresh, old.Absent, old.NotArrived));
        Assert.Equal(TodayStatus.NotKnown, Of(old, "Rohit Bhatt"));
        Assert.Equal(new TimeOnly(11, 44), TimeOnly.FromDateTime(old.Machine.LastRead!.Value));

        LinkOn(Stamp("11:58"), failed: 1);
        Assert.False((await Read()).Machine.Fresh);

        LinkOn(new DateTimeOffset(Monday.AddDays(-1).ToDateTime(new TimeOnly(11, 58), DateTimeKind.Local)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        Assert.False((await Read()).Machine.Fresh);
    }

    [Fact]
    public async Task The_order_follows_the_setting_and_the_view_never_changes_a_stored_day()
    {
        Person("Kavita Rao");
        Person("Arjun Menon");
        Person("Divya Joshi");
        Person("Mahesh Pawar");
        Punch("Kavita Rao", "08:48");
        Punch("Arjun Menon", "08:30");
        Punch("Divya Joshi", "09:30");
        At("15:00");
        var before = _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Monday, Monday))).Value;

        Assert.Equal(["Mahesh Pawar", "Divya Joshi", "Arjun Menon", "Kavita Rao"], (await Read()).Rows.Select(row => row.Name));

        Assert.True((await new SaveStaffTodayOrderAction(_school.Data).RunAsync(Who("principal"), StaffTodayOrder.ByName)).IsSuccess);
        Assert.Equal(["Arjun Menon", "Divya Joshi", "Kavita Rao", "Mahesh Pawar"], (await Read()).Rows.Select(row => row.Name));

        Assert.True((await new SaveStaffTodayOrderAction(_school.Data).RunAsync(Who("principal"), StaffTodayOrder.ByInTime)).IsSuccess);
        Assert.Equal(["Arjun Menon", "Kavita Rao", "Divya Joshi", "Mahesh Pawar"], (await Read()).Rows.Select(row => row.Name));

        Assert.Equal(before, _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Monday, Monday))).Value);
        Assert.Equal(StaffTodayOrder.ByInTime, (await new SaveStaffTodayOrderAction(_school.Data).ReadAsync(Who("principal"))).Value);
    }

    [Fact]
    public async Task Only_the_principal_changes_the_order_and_a_teacher_cannot_read_the_view()
    {
        var refused = await new SaveStaffTodayOrderAction(_school.Data).RunAsync(Who("admin"), StaffTodayOrder.ByName);

        Assert.False(refused.IsSuccess);
        Assert.Equal(StaffTodayOrder.ProblemsFirst, (await new SaveStaffTodayOrderAction(_school.Data).ReadAsync(Who("principal"))).Value);
    }

    [Fact]
    public async Task While_the_machine_is_not_read_nobody_without_a_punch_or_a_hand_mark_is_called_absent()
    {
        Person("Rohit Bhatt");
        Person("Farhan Sheikh");
        Person("Meera Iyer");
        Person("Kunal Das");
        Punch("Farhan Sheikh", "08:50");
        Assert.True((await new MarkStaffDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff["Meera Iyer"], Monday, DayStatus.Absent)).IsSuccess);
        At("16:00");

        // The machine was last read three days ago.
        LinkOn(new DateTimeOffset(Monday.AddDays(-3).ToDateTime(new TimeOnly(11, 58), DateTimeKind.Local)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture));
        var today = await Read();

        Assert.Equal((null, null), (today.Absent, today.NotArrived));
        Assert.Equal(TodayStatus.NotKnown, Of(today, "Rohit Bhatt"));
        Assert.Equal(TodayStatus.NotKnown, Of(today, "Kunal Das"));
        Assert.Equal(TodayStatus.Present, Of(today, "Farhan Sheikh"));
        Assert.Equal(TodayStatus.Absent, Of(today, "Meera Iyer"));
        Assert.Empty(today.Filter(TodayStatus.NotArrivedYet));
        Assert.Equal(["Meera Iyer", "Kunal Das", "Rohit Bhatt", "Farhan Sheikh"], today.Rows.Select(row => row.Name));
    }

    [Fact]
    public async Task A_hand_mark_wins_over_a_punch_a_future_punch_is_ignored_and_a_person_is_listed_from_the_joining_day()
    {
        Person("Rohit Bhatt");
        Person("Farhan Sheikh");
        Person("Meera Iyer");
        _school.Execute($"UPDATE staff SET joined_on = '{Monday.AddDays(1):yyyy-MM-dd}' WHERE id = {_staff["Meera Iyer"]};");
        Punch("Rohit Bhatt", "08:50");
        Punch("Farhan Sheikh", "23:00");
        Assert.True((await new MarkStaffDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff["Rohit Bhatt"], Monday, DayStatus.Absent)).IsSuccess);
        At("12:00");
        var today = await Read();

        Assert.Equal(TodayStatus.Absent, Of(today, "Rohit Bhatt"));
        Assert.Equal(TodayStatus.NotArrivedYet, Of(today, "Farhan Sheikh"));
        Assert.DoesNotContain(today.Rows, row => row.Name == "Meera Iyer");
    }

    [Fact]
    public async Task A_hand_mark_of_present_with_a_first_punch_after_the_cutoff_says_that_it_needs_approval()
    {
        Person("Rohit Bhatt");
        Punch("Rohit Bhatt", "11:42");
        Assert.True((await new SaveFirstPunchCutoffAction(_school.Data, _school.Clock).RunAsync(Who("principal"), 120)).IsSuccess);
        Assert.True((await new MarkStaffDayAction(_school.Data, _school.Clock).RunAsync(Who("admin"), _staff["Rohit Bhatt"], Monday, DayStatus.Present)).IsSuccess);
        At("12:00");
        var row = (await Read()).Rows.Single();

        Assert.Equal((TodayStatus.Present, "Late punch needs approval: first punch 11:42 (Office marked Present)"), (row.Status, row.Note));

        // The Principal's own mark approves it: the note belongs to the office's mark only.
        Assert.True((await new MarkStaffDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff["Rohit Bhatt"], Monday, DayStatus.Present)).IsSuccess);
        row = (await Read()).Rows.Single();

        Assert.Equal((TodayStatus.Present, null), (row.Status, row.Note));
    }

    [Fact]
    public async Task An_admission_clerk_cannot_read_the_view_and_a_receptionist_can()
    {
        Person("Rohit Bhatt");

        Assert.False((await new ReadStaffTodayAction(_school.Data, _school.Clock).RunAsync(Who("admissions"))).IsSuccess);
        Assert.True((await new ReadStaffTodayAction(_school.Data, _school.Clock).RunAsync(Who("reception"))).IsSuccess);
    }
}
