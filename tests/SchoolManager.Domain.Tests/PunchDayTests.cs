using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-143 to TEST-145 and the edge cases of TASK-057, as pure logic.</summary>
public sealed class PunchDayTests
{
    private static readonly DayShift Teachers = new(new TimeOnly(8, 0), new TimeOnly(14, 0), 10, 240, 2);

    // Monday 15 March 2027.
    private static readonly DateOnly Monday = new(2027, 3, 15);

    private static TimeOnly T(string time) => TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture);

    private static DayFacts Day(
        DateOnly? day = null, bool holiday = false, LeaveOnDay leave = LeaveOnDay.None, DayStatus? byHand = null,
        DayShift? shift = null, bool noShift = false, params string[] punches) => new(
            day ?? Monday, new HashSet<int> { 7 }, holiday, leave, byHand, noShift ? null : shift ?? Teachers, [.. punches.Select(T)]);

    // TEST-143
    [Theory]
    [InlineData("08:10", "14:00", DayStatus.Present)]
    [InlineData("08:11", "14:00", DayStatus.Late)]
    [InlineData("08:00", "14:00", DayStatus.Present)]
    public void The_grace_limit_is_the_last_minute_that_is_still_on_time(string first, string last, DayStatus expected)
    {
        var result = PunchDay.WorkOut(Day(punches: [first, last]));

        Assert.Equal(expected, result.Status);
        Assert.Equal(DaySource.Machine, result.Source);
        Assert.Null(result.ReviewReason);
    }

    // TEST-144
    [Fact]
    public void A_double_tap_is_skipped_and_the_first_and_last_are_kept()
    {
        var result = PunchDay.WorkOut(Day(punches: ["08:00", "08:01", "14:00"]));

        Assert.Equal((T("08:00"), T("14:00"), 360, DayStatus.Present), (result.FirstIn!.Value, result.LastOut!.Value, result.WorkedMinutes!.Value, result.Status));
    }

    [Fact]
    public void A_tap_exactly_at_the_double_tap_time_is_skipped_and_one_minute_more_is_kept()
    {
        Assert.Equal([T("08:00")], PunchDay.WithoutDoubleTaps([T("08:00"), T("08:02")], 2));
        Assert.Equal([T("08:00"), T("08:03")], PunchDay.WithoutDoubleTaps([T("08:00"), T("08:03")], 2));
        // Each tap is compared with the last one kept, not with the one skipped.
        Assert.Equal([T("08:00"), T("08:03")], PunchDay.WithoutDoubleTaps([T("08:00"), T("08:02"), T("08:03")], 2));
    }

    [Fact]
    public void Punches_out_of_order_are_sorted_first()
    {
        var result = PunchDay.WorkOut(Day(punches: ["14:00", "08:05", "08:00"]));

        Assert.Equal((T("08:00"), T("14:00")), (result.FirstIn!.Value, result.LastOut!.Value));
    }

    // TEST-145
    [Fact]
    public void One_punch_is_sent_for_review_as_missing_out()
    {
        var result = PunchDay.WorkOut(Day(punches: ["08:00"]));

        Assert.Equal((PunchDay.MissingOut, T("08:00"), (TimeOnly?)null), (result.ReviewReason, result.FirstIn!.Value, result.LastOut));
    }

    [Fact]
    public void Two_taps_that_are_one_double_tap_count_as_one_punch()
    {
        Assert.Equal(PunchDay.MissingOut, PunchDay.WorkOut(Day(punches: ["08:00", "08:01"])).ReviewReason);
    }

    [Theory]
    [InlineData("08:00", "11:59", DayStatus.HalfDay)]
    [InlineData("08:00", "12:00", DayStatus.Present)]
    [InlineData("09:00", "12:30", DayStatus.HalfDay)]
    public void Worked_time_below_the_half_day_limit_is_a_half_day_even_if_late(string first, string last, DayStatus expected)
    {
        Assert.Equal(expected, PunchDay.WorkOut(Day(punches: [first, last])).Status);
    }

    [Fact]
    public void No_punches_is_absent()
    {
        var result = PunchDay.WorkOut(Day());

        Assert.Equal((DayStatus.Absent, (string?)null), (result.Status, result.ReviewReason));
    }

    // The acceptance criterion: never Absent on a holiday, weekly day off or approved leave.
    [Fact]
    public void Nobody_is_absent_on_a_holiday_a_weekly_off_or_leave_even_with_a_punch()
    {
        var sunday = new DateOnly(2027, 3, 14);

        Assert.Equal(DayStatus.Holiday, PunchDay.WorkOut(Day(holiday: true, punches: ["08:00", "14:00"])).Status);
        Assert.Equal(DayStatus.WeeklyOff, PunchDay.WorkOut(Day(sunday)).Status);
        Assert.Equal(DayStatus.WeeklyOff, PunchDay.WorkOut(Day(sunday, punches: ["08:00"])).Status);
        Assert.Equal(DayStatus.PaidLeave, PunchDay.WorkOut(Day(leave: LeaveOnDay.Paid)).Status);
        Assert.Equal(DayStatus.UnpaidLeave, PunchDay.WorkOut(Day(leave: LeaveOnDay.Unpaid, punches: ["08:00"])).Status);
        Assert.All(
            new[] { Day(holiday: true), Day(sunday), Day(leave: LeaveOnDay.Paid) },
            facts => Assert.Equal(DaySource.Calendar, PunchDay.WorkOut(facts).Source));
    }

    [Fact]
    public void The_steps_come_in_order_holiday_then_leave_then_hand_mark_then_punches()
    {
        Assert.Equal(DayStatus.Holiday, PunchDay.WorkOut(Day(holiday: true, leave: LeaveOnDay.Paid, byHand: DayStatus.Present)).Status);
        Assert.Equal(DayStatus.PaidLeave, PunchDay.WorkOut(Day(leave: LeaveOnDay.Paid, byHand: DayStatus.Present)).Status);

        var marked = PunchDay.WorkOut(Day(byHand: DayStatus.HalfDay, punches: ["08:00", "14:00"]));
        Assert.Equal((DayStatus.HalfDay, DaySource.Manual), (marked.Status, marked.Source));
    }

    [Fact]
    public void A_staff_member_with_no_shift_is_sent_for_review_unless_the_day_is_off()
    {
        Assert.Equal(PunchDay.NoShift, PunchDay.WorkOut(Day(noShift: true, punches: ["08:00", "14:00"])).ReviewReason);
        Assert.Equal(PunchDay.NoShift, PunchDay.WorkOut(Day(noShift: true)).ReviewReason);
        Assert.Equal(DayStatus.Holiday, PunchDay.WorkOut(Day(noShift: true, holiday: true)).Status);
        Assert.Equal(DayStatus.Present, PunchDay.WorkOut(Day(noShift: true, byHand: DayStatus.Present)).Status);
    }

    // TEST-146: working out again never changes a final day. A hand mark gives way only to what comes before it.
    [Theory]
    [InlineData(false, DaySource.Machine, true)]
    [InlineData(false, DaySource.Calendar, true)]
    [InlineData(false, DaySource.Manual, true)]
    [InlineData(true, DaySource.Machine, false)]
    [InlineData(true, DaySource.Manual, false)]
    public void Working_out_again_never_changes_a_final_day(bool isFinal, DaySource existing, bool replaced)
    {
        Assert.Equal(replaced, PunchDay.MayReplace(isFinal, existing));
    }

    // TEST-146, DEC-115: a hand mark of Absent gives way to a holiday, a day off and leave, and comes back, and punches never change it.
    [Fact]
    public void A_hand_mark_gives_way_to_a_holiday_a_day_off_or_leave_and_comes_back_and_punches_do_not_change_it()
    {
        Assert.Equal(DayStatus.Holiday, PunchDay.WorkOut(Day(holiday: true, byHand: DayStatus.Absent)).Status);
        Assert.Equal(DayStatus.WeeklyOff, PunchDay.WorkOut(Day(day: new DateOnly(2027, 3, 21), byHand: DayStatus.Absent)).Status);
        Assert.Equal(DayStatus.PaidLeave, PunchDay.WorkOut(Day(leave: LeaveOnDay.Paid, byHand: DayStatus.Absent)).Status);
        Assert.Equal((DayStatus.Absent, DaySource.Manual), (PunchDay.WorkOut(Day(byHand: DayStatus.Absent)).Status, PunchDay.WorkOut(Day(byHand: DayStatus.Absent)).Source));
        Assert.Equal(DayStatus.Absent, PunchDay.WorkOut(Day(byHand: DayStatus.Absent, punches: ["08:00", "14:00"])).Status);
    }

    // BUG-263: a very long grace time never makes the first punch late by wrapping past midnight.
    [Fact]
    public void A_very_long_grace_time_never_makes_anyone_late()
    {
        var shift = new DayShift(new TimeOnly(8, 0), new TimeOnly(23, 0), 1000, 240, 2);

        Assert.Equal(DayStatus.Present, PunchDay.WorkOut(Day(shift: shift, punches: ["09:00", "14:00"])).Status);
    }

    // BUG-265: a double tap when leaving is skipped too, and the last punch kept is the first of the two.
    [Fact]
    public void A_double_tap_when_leaving_is_skipped()
    {
        var result = PunchDay.WorkOut(Day(punches: ["08:00", "14:00", "14:01"]));

        Assert.Equal((new TimeOnly(8, 0), new TimeOnly(14, 0), 360), (result.FirstIn, result.LastOut, result.WorkedMinutes));
    }

    [Theory]
    [InlineData(2027, 3, 15, 1)]
    [InlineData(2027, 3, 20, 6)]
    [InlineData(2027, 3, 21, 7)]
    public void Days_are_numbered_from_Monday_as_1_to_Sunday_as_7(int year, int month, int day, int expected)
    {
        Assert.Equal(expected, PunchDay.IsoDay(new DateOnly(year, month, day)));
    }

    // TEST-143 to TEST-148 and TEST-187: the late first punch of TASK-086 (the shift starts at 08:00).
    private static DayFacts Late(
        int? cutoff, bool holiday = false, LeaveOnDay leave = LeaveOnDay.None, DayStatus? byHand = null, bool byPrincipal = false,
        bool noShift = false, params string[] punches) => new(
            Monday, new HashSet<int> { 7 }, holiday, leave, byHand, noShift ? null : Teachers, [.. punches.Select(T)], cutoff, byPrincipal);

    [Fact]
    public void A_late_first_punch_is_absent_and_waits_with_its_real_time()
    {
        var result = PunchDay.WorkOut(Late(120, punches: ["11:42", "14:00"]));

        Assert.Equal(DayStatus.Absent, result.Status);
        Assert.Equal("Late punch needs approval: first punch 11:42", result.ReviewReason);
        Assert.Equal(T("11:42"), result.FirstIn);
        Assert.Equal(T("14:00"), result.LastOut);
    }

    [Theory]
    [InlineData("10:00", false)]
    [InlineData("10:01", true)]
    public void A_first_punch_exactly_at_the_cutoff_is_not_late(string first, bool waits)
    {
        var result = PunchDay.WorkOut(Late(120, punches: [first, "14:00"]));

        Assert.Equal(waits, result.ReviewReason is not null);
    }

    [Fact]
    public void With_the_setting_off_nothing_changes()
    {
        var result = PunchDay.WorkOut(Late(null, punches: ["11:42", "16:00"]));

        Assert.Equal(DayStatus.Late, result.Status);
        Assert.Null(result.ReviewReason);
    }

    [Fact]
    public void A_late_single_punch_waits_for_the_principal_before_it_is_missing_an_out()
    {
        var result = PunchDay.WorkOut(Late(120, punches: ["11:42"]));

        Assert.StartsWith(PunchDay.LatePunch, result.ReviewReason);
        Assert.Null(result.LastOut);
    }

    [Fact]
    public void A_holiday_leave_or_a_person_with_no_shift_does_not_wait()
    {
        Assert.Null(PunchDay.WorkOut(Late(120, holiday: true, punches: ["11:42", "14:00"])).ReviewReason);
        Assert.Null(PunchDay.WorkOut(Late(120, leave: LeaveOnDay.Paid, punches: ["11:42", "14:00"])).ReviewReason);
        Assert.Equal(PunchDay.NoShift, PunchDay.WorkOut(Late(120, noShift: true, punches: ["11:42", "14:00"])).ReviewReason);
    }

    [Fact]
    public void Two_punches_before_and_after_the_cutoff_use_the_first_one()
    {
        var result = PunchDay.WorkOut(Late(120, punches: ["08:05", "11:42", "14:00"]));

        Assert.Null(result.ReviewReason);
        Assert.Equal(DayStatus.Present, result.Status);
    }

    [Fact]
    public void A_mark_of_the_office_does_not_end_the_wait_but_the_principal_does()
    {
        var office = PunchDay.WorkOut(Late(120, byHand: DayStatus.Present, punches: ["11:42", "14:00"]));
        var principal = PunchDay.WorkOut(Late(120, byHand: DayStatus.HalfDay, byPrincipal: true, punches: ["11:42", "14:00"]));

        Assert.Equal(DayStatus.Present, office.Status);
        Assert.Equal("Late punch needs approval: first punch 11:42 (Office marked Present)", office.ReviewReason);
        Assert.Equal(DayStatus.HalfDay, principal.Status);
        Assert.Null(principal.ReviewReason);
    }

    [Fact]
    public void A_mark_of_the_office_before_any_late_punch_is_kept_as_it_is()
    {
        Assert.Null(PunchDay.WorkOut(Late(120, byHand: DayStatus.Present, punches: ["08:05", "14:00"])).ReviewReason);
        Assert.Null(PunchDay.WorkOut(Late(120, byHand: DayStatus.Present)).ReviewReason);
        Assert.Null(PunchDay.WorkOut(Late(null, byHand: DayStatus.Present, punches: ["11:42", "14:00"])).ReviewReason);
    }
}
