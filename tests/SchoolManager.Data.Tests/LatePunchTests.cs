using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-143 to TEST-148 and TEST-187: a late first punch needs the Principal (TASK-086, RULE-33, DEC-124).</summary>
public sealed class LatePunchTests : IDisposable
{
    // 1 March 2027 is a Monday, and the school's clock says 10 March. The shift starts at 08:00.
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private readonly LoginSchool _school = new();
    private readonly long _staff;
    private readonly long _machine;

    public LatePunchTests()
    {
        _staff = new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        var shift = new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), null, new ShiftDetails("Early", new TimeOnly(8, 0), new TimeOnly(14, 0), 20, 240, 2, [7])).GetAwaiter().GetResult().Value;
        Assert.True(new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, shift, Monday).GetAwaiter().GetResult().IsSuccess);
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("principal"), null, new MachineDetails("Gate", null, null)).GetAwaiter().GetResult().Value;
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _machine, "5", _staff).GetAwaiter().GetResult().IsSuccess);
    }

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    private StaffDayRow Day(DateOnly day) =>
        _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(day, day))).Value.Single(row => row.StaffId == _staff);

    private void Punch(DateOnly day, params string[] times)
    {
        foreach (var time in times)
        {
            _school.Execute(
                $"INSERT INTO raw_punches (machine_id, machine_user_id, punched_at, source, created_at, created_by) VALUES ({_machine}, '5', '{day:yyyy-MM-dd}T{time}:00', 'FILE', '2027-03-10T00:00:00Z', 1);");
        }
    }

    private async Task Cutoff(int? minutes) =>
        Assert.True((await new SaveFirstPunchCutoffAction(_school.Data, _school.Clock).RunAsync(Who("principal"), minutes)).IsSuccess);

    private Task WorkOut(DateOnly day) => new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who("principal"), day, day);

    private Task<Result> Mark(string who, DateOnly day, DayStatus status) =>
        new MarkStaffDayAction(_school.Data, _school.Clock).RunAsync(Who(who), _staff, day, status);

    private Task<Result> Decide(string who, DateOnly day, LateChoice choice, string? reason = "Came after the meeting") =>
        new DecideLatePunchAction(_school.Data, _school.Clock).RunAsync(Who(who), _staff, day, choice, reason);

    [Fact]
    public async Task With_the_setting_empty_a_late_punch_is_worked_out_as_before()
    {
        Punch(Monday, "11:42", "16:00");
        await WorkOut(Monday);

        Assert.Equal((DayStatus.Late, null), (Day(Monday).Status, Day(Monday).ReviewReason));
    }

    [Fact]
    public async Task A_late_first_punch_is_absent_with_its_real_time_and_cannot_be_finalised()
    {
        await Cutoff(120);
        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);

        var day = Day(Monday);
        Assert.Equal(DayStatus.Absent, day.Status);
        Assert.Equal("Late punch needs approval: first punch 11:42", day.ReviewReason);
        Assert.Equal(new TimeOnly(11, 42), day.FirstIn);
        Assert.Equal(FinaliseDayAction.NeedsReview, (await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, Monday)).Error!.Message);
        Assert.False((await new FinaliseDateAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Monday)).IsSuccess);
    }

    [Fact]
    public async Task A_first_punch_exactly_at_the_cutoff_is_not_late()
    {
        await Cutoff(120);
        Punch(Monday, "10:00", "16:00");
        await WorkOut(Monday);

        Assert.Null(Day(Monday).ReviewReason);
    }

    [Theory]
    [InlineData(LateChoice.Late, DayStatus.Late)]
    [InlineData(LateChoice.HalfDay, DayStatus.HalfDay)]
    [InlineData(LateChoice.KeepAbsent, DayStatus.Absent)]
    public async Task The_principal_decides_and_the_choice_is_kept_when_the_day_is_worked_out_again(LateChoice choice, DayStatus expected)
    {
        await Cutoff(120);
        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);

        Assert.True((await Decide("principal", Monday, choice)).IsSuccess);
        await WorkOut(Monday);
        await Cutoff(180);
        await Cutoff(null);

        var day = Day(Monday);
        Assert.Equal((expected, DaySource.Manual, null), (day.Status, day.Source, day.ReviewReason));
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE action = 'LATE_PUNCH' AND new_json LIKE '%Came after the meeting%';"));
        Assert.True((await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, Monday)).IsSuccess);
    }

    [Fact]
    public async Task A_decision_stays_when_the_account_of_the_principal_gets_another_role_later()
    {
        await Cutoff(120);
        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);
        Assert.True((await Decide("principal", Monday, LateChoice.HalfDay)).IsSuccess);

        _school.Execute("UPDATE app_user SET role = 'ADMIN' WHERE username = 'principal';");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who("admin"), Monday, Monday);

        var day = Day(Monday);
        Assert.Equal((DayStatus.HalfDay, DaySource.Manual, null), (day.Status, day.Source, day.ReviewReason));
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("accountant")]
    [InlineData("reception")]
    [InlineData("admissions")]
    public async Task Nobody_but_the_principal_decides_or_marks_a_day_that_waits(string who)
    {
        await Cutoff(120);
        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);

        var decided = await Decide(who, Monday, LateChoice.Late);
        var marked = await Mark(who, Monday, DayStatus.Present);

        Assert.False(decided.IsSuccess);
        Assert.False(marked.IsSuccess);
        Assert.Equal(DayStatus.Absent, Day(Monday).Status);

        if (who != "admissions")
        {
            Assert.Equal(LatePunchRules.Waiting, marked.Error!.Message);
        }
    }

    [Fact]
    public async Task A_reason_is_needed_and_a_day_that_does_not_wait_is_refused()
    {
        await Cutoff(120);
        Punch(Monday, "11:42", "14:00");
        Punch(Monday.AddDays(1), "08:05", "14:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Monday, Monday.AddDays(1));

        Assert.Equal(LatePunchRules.NeedsReason, (await Decide("principal", Monday, LateChoice.Late, " ")).Error!.Message);
        Assert.Equal(LatePunchRules.NotWaiting, (await Decide("principal", Monday.AddDays(1), LateChoice.Late)).Error!.Message);
    }

    [Fact]
    public async Task A_mark_of_the_office_made_before_the_late_punch_does_not_end_the_wait()
    {
        await Cutoff(120);
        Assert.True((await Mark("reception", Monday, DayStatus.Present)).IsSuccess);
        Assert.Null(Day(Monday).ReviewReason);

        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);

        var day = Day(Monday);
        Assert.Equal((DayStatus.Present, DaySource.Manual), (day.Status, day.Source));
        Assert.Equal("Late punch needs approval: first punch 11:42 (Office marked Present)", day.ReviewReason);
        Assert.False((await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, Monday)).IsSuccess);
        Assert.Equal(LatePunchRules.Waiting, (await Mark("admin", Monday, DayStatus.Present)).Error!.Message);

        var page = (await new ReadStaffDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Monday)).Value;
        Assert.Single(page.NeedsReview);

        Assert.True((await Decide("principal", Monday, LateChoice.Late)).IsSuccess);
        Assert.Equal((DayStatus.Late, null), (Day(Monday).Status, Day(Monday).ReviewReason));
        Assert.Equal(LatePunchRules.Decided, (await Mark("reception", Monday, DayStatus.Present)).Error!.Message);
        Assert.True((await Mark("principal", Monday, DayStatus.Present)).IsSuccess);
    }

    [Fact]
    public async Task A_hand_mark_of_the_principal_made_earlier_still_wins()
    {
        await Cutoff(120);
        Assert.True((await Mark("principal", Monday, DayStatus.Present)).IsSuccess);
        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);

        Assert.Equal((DayStatus.Present, null), (Day(Monday).Status, Day(Monday).ReviewReason));
    }

    [Fact]
    public async Task Switching_the_setting_off_clears_a_wait_and_on_starts_it_again_but_never_for_a_final_day()
    {
        Punch(Monday, "11:42", "14:00");
        Punch(Monday.AddDays(1), "11:42", "14:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Monday, Monday.AddDays(1));
        Assert.True((await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, Monday)).IsSuccess);

        await Cutoff(120);

        Assert.True(Day(Monday).IsFinal);
        Assert.Null(Day(Monday).ReviewReason);
        Assert.Equal("Late punch needs approval: first punch 11:42", Day(Monday.AddDays(1)).ReviewReason);

        await Cutoff(null);

        Assert.Null(Day(Monday.AddDays(1)).ReviewReason);
    }

    [Fact]
    public async Task A_holiday_or_leave_comes_first_and_a_person_with_no_shift_is_not_asked()
    {
        await Cutoff(120);
        var holiday = Monday.AddDays(1);
        _school.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Fair', '{holiday:yyyy-MM-dd}', '{holiday:yyyy-MM-dd}', 'STAFF', '2027-03-01T00:00:00Z', 1);");
        Assert.True((await new AddLeaveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, Monday.AddDays(2), Monday.AddDays(2), true, "Ill")).IsSuccess);
        Punch(Monday.AddDays(1), "11:42", "14:00");
        Punch(Monday.AddDays(2), "11:42", "14:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who("principal"), Monday.AddDays(1), Monday.AddDays(2));

        Assert.Equal((DayStatus.Holiday, null), (Day(holiday).Status, Day(holiday).ReviewReason));
        Assert.Equal((DayStatus.PaidLeave, null), (Day(Monday.AddDays(2)).Status, Day(Monday.AddDays(2)).ReviewReason));
    }

    [Fact]
    public async Task The_waiting_days_are_listed_for_the_home_and_only_the_principal_changes_the_cutoff()
    {
        await Cutoff(120);
        Punch(Monday, "11:42", "14:00");
        await WorkOut(Monday);

        var list = (await new ReadLatePunchesAction(_school.Data, _school.Clock).RunAsync(Who("principal"))).Value;

        Assert.Equal([(_staff, Monday)], list.Select(line => (line.StaffId, line.Day)));

        foreach (var who in new[] { "admin", "accountant", "reception", "admissions" })
        {
            Assert.False((await new SaveFirstPunchCutoffAction(_school.Data, _school.Clock).RunAsync(Who(who), 60)).IsSuccess);
        }

        foreach (var wrong in new int?[] { 0, 481, -1 })
        {
            Assert.Equal(LatePunchRules.NoCutoff, (await new SaveFirstPunchCutoffAction(_school.Data, _school.Clock).RunAsync(Who("principal"), wrong)).Error!.Message);
        }

        Assert.Equal(120, (await new SaveFirstPunchCutoffAction(_school.Data, _school.Clock).ReadAsync(Who("principal"))).Value);
    }
}
