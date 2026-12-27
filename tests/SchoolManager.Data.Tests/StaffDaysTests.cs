using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-143 to TEST-146: working out and finalising staff days (TASK-057, RULE-33).</summary>
public sealed class StaffDaysTests : IDisposable
{
    // 1 March 2027 is a Monday, and the school's clock says 10 March.
    private static readonly DateOnly Monday = new(2027, 3, 1);

    private readonly LoginSchool _school = new();
    private long _staff;
    private long _shift;
    private long _machine;

    public StaffDaysTests()
    {
        _staff = new AddStaffAction(_school.Data, _school.Clock).RunAsync(
            Who("principal"), new StaffDetails("Sunita Verma", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1))).GetAwaiter().GetResult().Value;
        _shift = Save(null, 20);
        Assert.True(new AssignShiftAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, _shift, Monday).GetAwaiter().GetResult().IsSuccess);
        _machine = new SaveMachineAction(_school.Data, _school.Clock).RunAsync(Who("principal"), null, new MachineDetails("Gate", null, null)).GetAwaiter().GetResult().Value;
        Assert.True(new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _machine, "5", _staff).GetAwaiter().GetResult().IsSuccess);
    }

    public void Dispose() => _school.Dispose();

    private CurrentUser Who(string username)
    {
        var row = _school.Data.Run(unit => Result.Success(unit.Users.List())).Value.Single(user => user.Username == username);
        return new CurrentUser(row.Id, row.DisplayName, row.Role);
    }

    // Starts 08:00, ends 14:00, half day below 4 hours, double tap 2 minutes, Sunday off.
    private long Save(long? id, int grace) => new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
        Who("principal"), id, new ShiftDetails("Early", new TimeOnly(8, 0), new TimeOnly(14, 0), grace, 240, 2, [7])).GetAwaiter().GetResult().Value;

    private void Punch(DateOnly day, params string[] times)
    {
        foreach (var time in times)
        {
            _school.Execute(
                $"INSERT INTO raw_punches (machine_id, machine_user_id, punched_at, source, created_at, created_by) VALUES ({_machine}, '5', '{day:yyyy-MM-dd}T{time}:00', 'FILE', '2027-03-10T00:00:00Z', 1);");
        }
    }

    private Task<Result<DaysWorkedOut>> WorkOut(DateOnly from, DateOnly to, string by = "principal") =>
        new WorkOutDaysAction(_school.Data, _school.Clock).RunAsync(Who(by), from, to);

    private StaffDayRow Day(DateOnly day) =>
        _school.Data.Run(unit => Result.Success(unit.Attendance.StaffDays(day, day))).Value.Single();

    private long Count(string sql) => _school.Read<long>(sql);

    // TEST-143: the 5 steps, and the edges of the grace time and the double tap time.
    [Fact]
    public async Task Each_day_follows_the_five_steps_of_the_rule()
    {
        Punch(Monday, "08:20", "14:00");
        Punch(Monday.AddDays(1), "08:21", "14:00");
        Punch(Monday.AddDays(2), "09:00", "11:00");
        Punch(Monday.AddDays(3), "08:00");
        Punch(Monday.AddDays(6), "08:00", "14:00");

        var done = await WorkOut(Monday, Monday.AddDays(6));

        Assert.True(done.IsSuccess, done.Error?.Message);
        Assert.Equal(DayStatus.Present, Day(Monday).Status);
        Assert.Equal((DayStatus.Late, new TimeOnly(8, 21), 339), (Day(Monday.AddDays(1)).Status, Day(Monday.AddDays(1)).FirstIn, Day(Monday.AddDays(1)).WorkedMinutes));
        Assert.Equal(DayStatus.HalfDay, Day(Monday.AddDays(2)).Status);
        var single = Day(Monday.AddDays(3));
        Assert.Equal((DayStatus.Absent, PunchDay.MissingOut, new TimeOnly(8, 0), null), (single.Status, single.ReviewReason, single.FirstIn, single.WorkedMinutes));
        Assert.Equal((DayStatus.Absent, null), (Day(Monday.AddDays(4)).Status, Day(Monday.AddDays(4)).ReviewReason));
        Assert.Equal(DayStatus.WeeklyOff, Day(Monday.AddDays(6)).Status);
        Assert.Equal(1, done.Value.NeedReview);
    }

    // TEST-144: nobody is absent on a holiday, a weekly day off or approved leave, even with punches.
    [Fact]
    public async Task Nobody_is_absent_on_a_holiday_a_day_off_or_approved_leave()
    {
        var holiday = Monday.AddDays(1);
        var leave = Monday.AddDays(2);
        _school.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Fair', '{holiday:yyyy-MM-dd}', '{holiday:yyyy-MM-dd}', 'STAFF', '2027-03-01T00:00:00Z', 1);");
        _school.Execute($"INSERT INTO holiday (name, from_date, to_date, applies_to, created_at, created_by) VALUES ('Sports', '{Monday:yyyy-MM-dd}', '{Monday:yyyy-MM-dd}', 'STUDENTS', '2027-03-01T00:00:00Z', 1);");
        Assert.True((await new AddLeaveAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, leave, leave.AddDays(1), false, "Family")).IsSuccess);
        Punch(holiday, "08:00", "14:00");

        await WorkOut(Monday, Monday.AddDays(6));

        Assert.Equal(DayStatus.Absent, Day(Monday).Status);
        Assert.Equal(DayStatus.Holiday, Day(holiday).Status);
        Assert.Equal(DayStatus.UnpaidLeave, Day(leave).Status);
        Assert.Equal(DayStatus.UnpaidLeave, Day(leave.AddDays(1)).Status);
        Assert.Equal(DayStatus.WeeklyOff, Day(Monday.AddDays(6)).Status);
    }

    // TEST-145: a final day and a hand mark never change, and a shift changes only days that are not final.
    [Fact]
    public async Task A_final_day_and_a_hand_mark_never_change_and_a_shift_changes_only_days_not_final()
    {
        Punch(Monday, "08:15", "14:00");
        Punch(Monday.AddDays(1), "08:15", "14:00");
        Punch(Monday.AddDays(2), "08:15", "14:00");
        await WorkOut(Monday, Monday.AddDays(2));
        Assert.Equal(DayStatus.Present, Day(Monday).Status);

        // With a grace of 10 minutes, 08:15 is late. Monday is final first; Wednesday is marked by hand.
        Assert.True((await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _staff, Monday)).IsSuccess);
        Save(_shift, 10);
        _school.Execute($"UPDATE daily_staff_attendance SET status = 'ABSENT', source = 'MANUAL' WHERE attendance_date = '{Monday.AddDays(2):yyyy-MM-dd}';");

        var done = await WorkOut(Monday, Monday.AddDays(2));

        Assert.Equal(2, done.Value.Kept);
        Assert.Equal(DayStatus.Present, Day(Monday).Status);
        Assert.Equal(DayStatus.Late, Day(Monday.AddDays(1)).Status);
        Assert.Equal((DayStatus.Absent, DaySource.Manual), (Day(Monday.AddDays(2)).Status, Day(Monday.AddDays(2)).Source));
    }

    // TEST-146: only a day without a review reason can be final, and the machine's punches are never changed.
    [Fact]
    public async Task Only_a_day_that_needs_no_review_can_be_final_and_the_punches_stay_as_they_are()
    {
        Punch(Monday, "08:00", "14:00");
        Punch(Monday.AddDays(1), "08:00");
        var punches = Count("SELECT count(*) FROM raw_punches;");
        await WorkOut(Monday, Monday.AddDays(1));
        var finalise = new FinaliseDayAction(_school.Data, _school.Clock);
        var principal = Who("principal");

        Assert.Equal(FinaliseDayAction.NeedsReview, (await finalise.RunAsync(principal, _staff, Monday.AddDays(1))).Error!.Message);
        Assert.Equal(FinaliseDayAction.NotWorkedOut, (await finalise.RunAsync(principal, _staff, Monday.AddDays(-5))).Error!.Message);
        Assert.Equal(FinaliseDayAction.NotYet, (await finalise.RunAsync(principal, _staff, new DateOnly(2027, 3, 10))).Error!.Message);
        Assert.True((await finalise.RunAsync(principal, _staff, Monday)).IsSuccess);
        Assert.True((await finalise.RunAsync(principal, _staff, Monday)).IsSuccess);
        Assert.True(Day(Monday).IsFinal);
        Assert.Equal(punches, Count("SELECT count(*) FROM raw_punches;"));
    }

    [Fact]
    public async Task Nothing_is_worked_out_before_the_first_shift_or_for_days_that_have_not_come_and_it_is_written_to_the_history()
    {
        Punch(Monday, "08:00", "14:00");

        var done = await WorkOut(Monday.AddDays(-10), new DateOnly(2027, 3, 20));

        Assert.True(done.IsSuccess);
        Assert.Equal(0, Count("SELECT count(*) FROM daily_staff_attendance WHERE attendance_date < '2027-03-01' OR attendance_date > '2027-03-10';"));
        Assert.Equal(1, Count("SELECT count(*) FROM audit_log WHERE entity = 'staff_attendance' AND action = 'WORK_OUT';"));

        // Again with nothing changed: nothing is saved, and nothing is written.
        var again = await WorkOut(Monday.AddDays(-10), new DateOnly(2027, 3, 20));

        Assert.Equal(0, again.Value.Saved);
        Assert.Equal(1, Count("SELECT count(*) FROM audit_log WHERE entity = 'staff_attendance' AND action = 'WORK_OUT';"));
        Assert.Equal(WorkOutDaysAction.Backwards, (await WorkOut(Monday, Monday.AddDays(-1))).Error!.Message);
        Assert.Equal(WorkOutDaysAction.TooManyDays, (await WorkOut(Monday, Monday.AddDays(400))).Error!.Message);
    }

    // TEST-143 to TEST-146: what changes a day works it out again, by itself, for the staff member and the days it touches.
    [Fact]
    public async Task Leave_a_shift_and_a_holiday_work_the_days_out_again_by_themselves()
    {
        Punch(Monday, "08:15", "14:00");
        Punch(Monday.AddDays(1), "08:15", "14:00");
        await WorkOut(Monday, Monday.AddDays(3));
        var principal = Who("principal");
        Assert.Equal(DayStatus.Absent, Day(Monday.AddDays(2)).Status);

        // Leave on a day with no punches, and then cancelled.
        var leave = (await new AddLeaveAction(_school.Data, _school.Clock).RunAsync(principal, _staff, Monday.AddDays(2), Monday.AddDays(2), true, "Family")).Value;
        Assert.Equal(DayStatus.PaidLeave, Day(Monday.AddDays(2)).Status);
        await new CancelLeaveAction(_school.Data, _school.Clock).RunAsync(principal, _staff, leave);
        Assert.Equal(DayStatus.Absent, Day(Monday.AddDays(2)).Status);

        // A shorter grace time makes 08:15 late, on both days that are not final.
        Assert.True((await new FinaliseDayAction(_school.Data, _school.Clock).RunAsync(principal, _staff, Monday)).IsSuccess);
        Save(_shift, 10);
        Assert.Equal((DayStatus.Present, DayStatus.Late), (Day(Monday).Status, Day(Monday.AddDays(1)).Status));

        // A holiday for staff, added and removed.
        var holidays = new HolidayStore(_school.Database(), _school.Clock);
        Assert.True((await new AddHolidayAction(holidays).RunAsync(principal, new NewHoliday("Fair", Monday.AddDays(1), Monday.AddDays(1), HolidayFor.Staff), true)).IsSuccess);
        Assert.Equal(DayStatus.Holiday, Day(Monday.AddDays(1)).Status);
        var id = _school.Read<long>("SELECT id FROM holiday;");
        var version = _school.Read<long>("SELECT row_version FROM holiday;");
        Assert.True((await new RemoveHolidayAction(holidays).RunAsync(principal, id, version)).IsSuccess);
        Assert.Equal(DayStatus.Late, Day(Monday.AddDays(1)).Status);

        // Another shift from Wednesday: only the days from then on.
        var other = (await new SaveShiftAction(_school.Data, _school.Clock).RunAsync(
            principal, null, new ShiftDetails("Late", new TimeOnly(10, 0), new TimeOnly(16, 0), 10, 240, 2, [7]))).Value;
        Punch(Monday.AddDays(2), "10:00", "16:00");
        Assert.True((await new AssignShiftAction(_school.Data, _school.Clock).RunAsync(principal, _staff, other, Monday.AddDays(2))).IsSuccess);
        Assert.Equal(DayStatus.Present, Day(Monday.AddDays(2)).Status);
        Assert.Equal(DayStatus.Late, Day(Monday.AddDays(1)).Status);
    }

    // DEC-115: a hand mark is kept as it is. A holiday does not overwrite it, and it is there when the holiday goes.
    [Fact]
    public async Task A_hand_mark_is_kept_when_a_holiday_comes_and_goes()
    {
        var principal = Who("principal");
        var day = Monday.AddDays(1);
        await WorkOut(Monday, Monday.AddDays(3));
        _school.Execute($"UPDATE daily_staff_attendance SET status = 'PRESENT', source = 'MANUAL' WHERE attendance_date = '{day:yyyy-MM-dd}';");
        Punch(day, "11:00", "11:30");
        var holidays = new HolidayStore(_school.Database(), _school.Clock);

        Assert.True((await new AddHolidayAction(holidays).RunAsync(principal, new NewHoliday("Fair", day, day, HolidayFor.Both), true)).IsSuccess);
        Assert.Equal((DayStatus.Present, DaySource.Manual), (Day(day).Status, Day(day).Source));

        // A reader puts the holiday before the mark (RULE-33), and the mark is still there.
        var facts = new DayFacts(day, new HashSet<int> { 7 }, true, LeaveOnDay.None, Day(day).Status, null, []);
        Assert.Equal(DayStatus.Holiday, PunchDay.WorkOut(facts).Status);

        var id = _school.Read<long>("SELECT id FROM holiday;");
        var version = _school.Read<long>("SELECT row_version FROM holiday;");
        Assert.True((await new RemoveHolidayAction(holidays).RunAsync(principal, id, version)).IsSuccess);
        await WorkOut(Monday, Monday.AddDays(3));
        Assert.Equal((DayStatus.Present, DaySource.Manual), (Day(day).Status, Day(day).Source));
    }

    // Punches of a Machine User ID that is matched later are worked out when it is matched.
    [Fact]
    public async Task Matching_a_machine_user_id_works_its_waiting_punches_out()
    {
        _school.Execute($"INSERT INTO raw_punches (machine_id, machine_user_id, punched_at, source, created_at, created_by) VALUES ({_machine}, '9', '2027-03-02T08:00:00', 'FILE', '2027-03-10T00:00:00Z', 1), ({_machine}, '9', '2027-03-02T14:00:00', 'FILE', '2027-03-10T00:00:00Z', 1);");
        Assert.Equal(DayStatus.Absent, Day(Monday.AddDays(1)).Status);

        Assert.True((await new MatchMachineUserAction(_school.Data, _school.Clock).RunAsync(Who("principal"), _machine, "9", _staff)).IsSuccess);

        Assert.Equal((DayStatus.Present, 360), (Day(Monday.AddDays(1)).Status, Day(Monday.AddDays(1)).WorkedMinutes));
    }

    // TEST-146, DEC-115: a final day is read as stored. Finalised as the hand mark, a later holiday does not change it. Finalised
    // under a holiday, it is stored as HOLIDAY, and removing the holiday does not change it.
    [Fact]
    public async Task A_final_hand_marked_day_is_stored_as_it_showed_and_is_never_worked_out_again()
    {
        var principal = Who("principal");
        var finalise = new FinaliseDayAction(_school.Data, _school.Clock);
        var holidays = new HolidayStore(_school.Database(), _school.Clock);
        var first = Monday.AddDays(1);
        var second = Monday.AddDays(2);
        await WorkOut(Monday, Monday.AddDays(3));
        _school.Execute($"UPDATE daily_staff_attendance SET status = 'ABSENT', source = 'MANUAL' WHERE attendance_date IN ('{first:yyyy-MM-dd}', '{second:yyyy-MM-dd}');");

        // Final as the hand mark, and a holiday comes later.
        Assert.True((await finalise.RunAsync(principal, _staff, first)).IsSuccess);
        Assert.True((await new AddHolidayAction(holidays).RunAsync(principal, new NewHoliday("Fair", first, first, HolidayFor.Both), true)).IsSuccess);
        Assert.Equal((DayStatus.Absent, DaySource.Manual, true), (Day(first).Status, Day(first).Source, Day(first).IsFinal));

        // A holiday is there first, and the day is made final.
        Assert.True((await new AddHolidayAction(holidays).RunAsync(principal, new NewHoliday("Rain", second, second, HolidayFor.Both), true)).IsSuccess);
        Assert.Equal(DayStatus.Absent, Day(second).Status);
        Assert.True((await finalise.RunAsync(principal, _staff, second)).IsSuccess);
        Assert.Equal((DayStatus.Holiday, DaySource.Calendar, true), (Day(second).Status, Day(second).Source, Day(second).IsFinal));

        var rain = _school.Read<long>("SELECT id FROM holiday WHERE name = 'Rain';");
        var version = _school.Read<long>("SELECT row_version FROM holiday WHERE name = 'Rain';");
        Assert.True((await new RemoveHolidayAction(holidays).RunAsync(principal, rain, version)).IsSuccess);
        Assert.Equal((DayStatus.Holiday, true), (Day(second).Status, Day(second).IsFinal));
    }
}
