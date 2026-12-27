using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-147 and TEST-148: finalising and changing staff days (TASK-058, RULE-33, DEC-114, DEC-115).</summary>
public sealed class MarkDaysTests : IDisposable
{
    // 1 March 2027 is a Monday, and the school's clock says 10 March.
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private readonly LoginSchool _school = new();
    private readonly long _staff;
    private readonly long _second;
    private readonly long _machine;
    private readonly long _shift;

    public MarkDaysTests()
    {
        var add = new AddStaffAction(_school.Data, _school.Clock);
        _staff = add.RunAsync(Principal, new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        _second = add.RunAsync(Principal, new StaffDetails("Ravi Kumar", null, "Clerk", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        _shift = new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
            Principal, null, new ShiftDetails("Early", new TimeOnly(8, 0), new TimeOnly(14, 0), 20, 240, 2, [7])).GetAwaiter().GetResult().Value;
        var assign = new AssignShiftAction(_school.Data, _school.Clock);
        Assert.True(assign.RunAsync(Principal, _staff, _shift, Monday).GetAwaiter().GetResult().IsSuccess);
        Assert.True(assign.RunAsync(Principal, _second, _shift, Monday).GetAwaiter().GetResult().IsSuccess);
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Principal, null, new MachineDetails("Gate", null, null)).GetAwaiter().GetResult().Value;
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Principal, _machine, "5", _staff).GetAwaiter().GetResult().IsSuccess);
    }

    private CurrentUser Principal => As(Role.Principal);

    public void Dispose() => _school.Dispose();

    private CurrentUser As(Role role)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == "principal");
        return new CurrentUser(row.Id, row.DisplayName, role);
    }

    private Task<Result> Mark(CurrentUser user, long staff, DateOnly day, DayStatus status, string? reason = null) =>
        new MarkStaffDayAction(_school.Data, _school.Clock).RunAsync(user, staff, day, status, reason);

    private StaffDayRow Day(DateOnly day, long staff) =>
        _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(day, day))).Value.Single(row => row.StaffId == staff);

    private void Punch(DateOnly day, params string[] times)
    {
        foreach (var time in times)
        {
            _school.Execute(
                $"INSERT INTO raw_punches (machine_id, machine_user_id, punched_at, source, created_at, created_by) VALUES ({_machine}, '5', '{day:yyyy-MM-dd}T{time}:00', 'FILE', '2027-03-10T00:00:00Z', 1);");
        }
    }

    // TEST-147: a day with a missing OUT cannot be final, the hand mark that fixes it can, and the names are listed.
    [Fact]
    public async Task A_day_with_a_missing_out_is_refused_until_it_is_fixed_by_hand()
    {
        Punch(Monday, "08:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Principal, Monday, Monday);
        var finalise = new FinaliseDayAction(_school.Data, _school.Clock);

        Assert.Equal(FinaliseDayAction.NeedsReview, (await finalise.RunAsync(Principal, _staff, Monday)).Error!.Message);

        Assert.True((await Mark(As(Role.Receptionist), _staff, Monday, DayStatus.Present)).IsSuccess);
        var fixedDay = Day(Monday, _staff);
        Assert.Equal((DayStatus.Present, DaySource.Manual, null), (fixedDay.Status, fixedDay.Source, fixedDay.ReviewReason));
        Assert.True((await finalise.RunAsync(As(Role.Receptionist), _staff, Monday)).IsSuccess);
        Assert.True(Day(Monday, _staff).IsFinal);
    }

    // TEST-148: only the Principal changes a final day, with a reason, and never after the payroll of the month is final.
    [Fact]
    public async Task Only_the_principal_changes_a_final_day_with_a_reason_and_never_after_payroll_is_final()
    {
        Assert.True((await Mark(Principal, _staff, Monday, DayStatus.Present)).IsSuccess);
        Assert.True((await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(Principal, _staff, Monday)).IsSuccess);

        foreach (var role in new[] { Role.Admin, Role.Accountant, Role.Receptionist, Role.Teacher })
        {
            var refused = await Mark(As(role), _staff, Monday, DayStatus.Absent, "Wrong day");
            Assert.False(refused.IsSuccess);
            Assert.Equal(DayStatus.Present, Day(Monday, _staff).Status);
        }

        Assert.Equal(MarkRules.NeedsReason, (await Mark(Principal, _staff, Monday, DayStatus.Absent, "  ")).Error!.Message);
        Assert.True((await Mark(Principal, _staff, Monday, DayStatus.Absent, "He was ill")).IsSuccess);
        var changed = Day(Monday, _staff);
        Assert.Equal((DayStatus.Absent, true), (changed.Status, changed.IsFinal));
        Assert.Equal(1, _school.Read<long>("SELECT count(*) FROM audit_log WHERE action = 'CHANGE_FINAL' AND new_json LIKE '%He was ill%';"));

        _school.Execute($"INSERT INTO payroll_run (month, status, finalised_at, finalised_by, created_at, created_by) VALUES ('2027-03', 'FINAL', '2027-03-09T00:00:00Z', 1, '2027-03-09T00:00:00Z', 1);");
        Assert.Equal(MarkRules.PayrollFinal, (await Mark(Principal, _staff, Monday, DayStatus.Present, "Again")).Error!.Message);
        Assert.Equal(MarkRules.PayrollFinal, (await Mark(Principal, _staff, Monday.AddDays(1), DayStatus.Present)).Error!.Message);
    }

    // REQ-47: a school with no machine marks everyone present in one step, and then fixes the few who were not.
    [Fact]
    public async Task Everyone_can_be_marked_present_in_one_step_and_the_few_who_were_not_fixed_after()
    {
        var holiday = Monday.AddDays(1);
        _school.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Fair', '{holiday:yyyy-MM-dd}', '{holiday:yyyy-MM-dd}', 'STAFF', '2027-03-01T00:00:00Z', 1);");
        Punch(Monday, "08:00", "14:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Principal, Monday, holiday);
        var all = new MarkEveryonePresentAction(_school.Data, _school.Clock);

        var first = await all.RunAsync(As(Role.Receptionist), Monday);

        Assert.Equal(1, first.Value);
        Assert.Equal(DaySource.Machine, Day(Monday, _staff).Source);
        Assert.Equal((DayStatus.Present, DaySource.Manual), (Day(Monday, _second).Status, Day(Monday, _second).Source));
        Assert.Equal(0, (await all.RunAsync(Principal, Monday)).Value);
        Assert.Equal(0, (await all.RunAsync(Principal, holiday)).Value);
        Assert.True((await Mark(Principal, _second, Monday, DayStatus.Absent)).IsSuccess);
        Assert.Equal(DayStatus.Absent, Day(Monday, _second).Status);
        Assert.Equal(MarkRules.NotYet, (await Mark(Principal, _second, _school.Clock.Today.AddDays(1), DayStatus.Present)).Error!.Message);
        Assert.Equal(MarkRules.NotMarkable, (await Mark(Principal, _second, Monday, DayStatus.Holiday)).Error!.Message);

        // A row that needs review (a missing OUT) is left for somebody to look at, not cleared by Mark everyone present.
        var wednesday = Monday.AddDays(2);
        Punch(wednesday, "08:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Principal, wednesday, wednesday);
        Assert.NotNull(Day(wednesday, _staff).ReviewReason);
        await all.RunAsync(Principal, wednesday);
        Assert.NotNull(Day(wednesday, _staff).ReviewReason);
        Assert.NotEqual(DaySource.Manual, Day(wednesday, _staff).Source);

        // A weekly day off that was never worked out shows after Mark everyone present, so the day can be made final (BUG-341).
        var sunday = Monday.AddDays(6);
        _school.Execute($"DELETE FROM daily_staff_attendance WHERE attendance_date = '{sunday:yyyy-MM-dd}';");
        await all.RunAsync(Principal, sunday);
        Assert.Equal(DayStatus.WeeklyOff, Day(sunday, _staff).Status);
        Assert.Equal(DayStatus.WeeklyOff, Day(sunday, _second).Status);
        Assert.True((await new FinaliseDateAction(_school.Data, _school.Clock).RunAsync(Principal, sunday)).IsSuccess);
    }

    // UI-27: who needs review is first, a hand mark gives way to a holiday on the page, and Finalise day lists the names.
    [Fact]
    public async Task The_day_page_puts_review_first_and_Finalise_day_is_refused_with_the_names()
    {
        var holiday = Monday.AddDays(1);
        _school.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Fair', '{holiday:yyyy-MM-dd}', '{holiday:yyyy-MM-dd}', 'STAFF', '2027-03-01T00:00:00Z', 1);");
        Punch(Monday, "08:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Principal, Monday, holiday);
        var read = new ReadStaffDayAction(_school.Data, _school.Clock);

        var page = (await read.RunAsync(As(Role.Receptionist), Monday)).Value;

        Assert.Equal(["Sunita Verma"], page.NeedsReview.Select(line => line.Name));
        Assert.Equal(PunchDay.MissingOut, page.NeedsReview[0].ReviewReason);
        Assert.False(page.CanFinalise);
        var refused = await new FinaliseDateAction(_school.Data, _school.Clock).RunAsync(Principal, Monday);
        Assert.Contains("Sunita Verma", refused.Error!.Message, StringComparison.Ordinal);
        Assert.False((await read.RunAsync(As(Role.Teacher), Monday)).IsSuccess);

        // A mark under a holiday shows as the holiday, and the mark is still stored as typed.
        Assert.True((await Mark(Principal, _staff, holiday, DayStatus.Absent)).IsSuccess);
        Assert.Equal(DayStatus.Holiday, (await read.RunAsync(Principal, holiday)).Value.All.Single(line => line.StaffId == _staff).Status);
        Assert.Equal(DayStatus.Absent, Day(holiday, _staff).Status);

        Assert.True((await Mark(Principal, _staff, Monday, DayStatus.Present)).IsSuccess);
        Assert.True((await read.RunAsync(Principal, Monday)).Value.CanFinalise);
        var done = await new FinaliseDateAction(_school.Data, _school.Clock).RunAsync(As(Role.Receptionist), Monday);
        Assert.True(done.IsSuccess, done.Error?.Message);
        Assert.True(Day(Monday, _staff).IsFinal && Day(Monday, _second).IsFinal);
        Assert.False((await read.RunAsync(Principal, Monday)).Value.CanFinalise);
        await new FinaliseDateAction(_school.Data, _school.Clock).RunAsync(Principal, holiday);
        Assert.Equal((DayStatus.Holiday, true), (Day(holiday, _staff).Status, Day(holiday, _staff).IsFinal));
    }

    [Fact]
    public async Task The_month_report_counts_each_kind_of_day_as_it_shows_now()
    {
        Punch(Monday, "08:00", "14:00");
        Punch(Monday.AddDays(1), "09:00", "11:00");
        await new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Principal, Monday, Monday.AddDays(6));
        await Mark(Principal, _second, Monday, DayStatus.Late);

        var report = (await new ReadStaffMonthAction(_school.Data).RunAsync(As(Role.Accountant), 2027, 3)).Value;

        var sunita = report.Single(line => line.StaffId == _staff);
        Assert.Equal((1, 0, 1, 7, 1, 360 + 120), (sunita.Present, sunita.Late, sunita.HalfDay, sunita.Absent, sunita.WeeklyOff, sunita.WorkedMinutes));
        Assert.Equal(1, report.Single(line => line.StaffId == _second).Late);
        Assert.False((await new ReadStaffMonthAction(_school.Data).RunAsync(As(Role.Teacher), 2027, 3)).IsSuccess);
    }

    // DEC-112 and DEC-119: no day before somebody first joined, and none between leaving and coming back.
    [Fact]
    public async Task A_day_cannot_be_marked_before_joining_or_while_away_and_coming_back_does_not_hide_the_old_days()
    {
        var newcomer = (await new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Principal, new StaffDetails("Meena Das", null, "Clerk", null, null, null, new DateOnly(2027, 2, 20)))).Value;
        Assert.Equal(AttendanceRules.BeforeJoining, (await Mark(Principal, newcomer, new DateOnly(2027, 2, 10), DayStatus.Present)).Error!.Message);
        var version = _school.Read<long>($"SELECT row_version FROM staff WHERE id = {_staff};");
        Assert.True((await new MarkStaffLeftAction(_school.Data, _school.Clock).RunAsync(Principal, _staff, version, Monday.AddDays(2), "Moved", false)).IsSuccess);
        version = _school.Read<long>($"SELECT row_version FROM staff WHERE id = {_staff};");
        Assert.True((await new RejoinStaffAction(_school.Data, _school.Clock).RunAsync(Principal, _staff, version, Monday.AddDays(6))).IsSuccess);

        Assert.Equal(MarkRules.AfterLeaving, (await Mark(Principal, _staff, Monday.AddDays(4), DayStatus.Present)).Error!.Message);
        Assert.True((await Mark(Principal, _staff, Monday.AddDays(1), DayStatus.Late)).IsSuccess);
        Assert.Contains((await new ReadStaffDayAction(_school.Data, _school.Clock).RunAsync(Principal, Monday.AddDays(1))).Value.All, line => line.StaffId == _staff);
        Assert.DoesNotContain((await new ReadStaffDayAction(_school.Data, _school.Clock).RunAsync(Principal, Monday.AddDays(4))).Value.All, line => line.StaffId == _staff);

        // Mark everyone present uses the same check: nobody gets a day before joining or while away.
        var before = new DateOnly(2027, 2, 10);
        await new MarkEveryonePresentAction(_school.Data, _school.Clock).RunAsync(Principal, before);
        await new MarkEveryonePresentAction(_school.Data, _school.Clock).RunAsync(Principal, Monday.AddDays(4));
        Assert.DoesNotContain(_school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(before, before))).Value, row => row.StaffId == newcomer);
        Assert.DoesNotContain(_school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(Monday.AddDays(4), Monday.AddDays(4)))).Value, row => row.StaffId == _staff);
    }
}
