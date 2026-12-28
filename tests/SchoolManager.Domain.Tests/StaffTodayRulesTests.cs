using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Domain.Tests;

/// <summary>TEST-147 and TEST-187: the live view of a staff member today (TASK-085, RULE-33, DEC-124).</summary>
public sealed class StaffTodayRulesTests
{
    // 1 March 2027 is a Monday. The shift is 09:00 to 15:00 with 15 minutes of grace, and a weekly day off on Sunday.
    private static readonly DateOnly Monday = new(2027, 3, 1);
    private static readonly DayShift Shift = new(new TimeOnly(9, 0), new TimeOnly(15, 0), 15, 240, 2);

    private static DayFacts Facts(
        string[]? punches = null, int? cutoff = null, DayShift? shift = null, LeaveOnDay leave = LeaveOnDay.None, bool holiday = false,
        DayStatus? byHand = null, DateOnly? day = null, bool noShift = false) =>
        new(
            day ?? Monday, new HashSet<int> { 7 }, holiday, leave, byHand, noShift ? null : shift ?? Shift,
            [.. (punches ?? []).Select(TimeOnly.Parse)], cutoff);

    private static TodayResult? At(DayFacts facts, string now) => StaffTodayRules.WorkOut(facts, TimeOnly.Parse(now));

    [Fact]
    public void A_punch_at_08_55_is_present_and_one_punch_leaves_the_out_blank()
    {
        var result = At(Facts(["08:55"]), "09:00")!;

        Assert.Equal((TodayStatus.Present, new TimeOnly(8, 55), (TimeOnly?)null), (result.Status, result.In, result.Out));
    }

    [Theory]
    [InlineData("09:15", TodayStatus.Present)]
    [InlineData("09:16", TodayStatus.Late)]
    public void The_first_punch_is_late_after_the_start_and_the_grace(string punch, TodayStatus expected) =>
        Assert.Equal(expected, At(Facts([punch]), "12:00")!.Status);

    [Fact]
    public void Two_punches_give_the_in_and_the_out_and_a_double_tap_is_one_punch()
    {
        var two = At(Facts(["08:55", "14:05"]), "14:10")!;
        Assert.Equal((new TimeOnly(8, 55), new TimeOnly(14, 5)), (two.In!.Value, two.Out!.Value));

        var tapped = At(Facts(["08:55:10", "08:56:00"]), "14:10")!;
        Assert.Null(tapped.Out);
    }

    [Theory]
    [InlineData("08:00", TodayStatus.NotArrivedYet)]
    [InlineData("14:59", TodayStatus.NotArrivedYet)]
    [InlineData("15:00", TodayStatus.Absent)]
    public void With_no_cutoff_nobody_is_absent_before_the_shift_ends(string now, TodayStatus expected) =>
        Assert.Equal(expected, At(Facts(), now)!.Status);

    [Theory]
    [InlineData("10:59", TodayStatus.NotArrivedYet)]
    [InlineData("11:00", TodayStatus.Absent)]
    public void With_a_cutoff_nobody_is_absent_before_the_start_and_the_cutoff(string now, TodayStatus expected) =>
        Assert.Equal(expected, At(Facts(cutoff: 120), now)!.Status);

    [Fact]
    public void A_shift_that_ends_before_the_cutoff_makes_a_person_absent_when_it_ends()
    {
        var short_ = new DayShift(new TimeOnly(9, 0), new TimeOnly(10, 0), 15, 60, 2);

        Assert.Equal(TodayStatus.NotArrivedYet, At(Facts(cutoff: 120, shift: short_), "09:59")!.Status);
        Assert.Equal(TodayStatus.Absent, At(Facts(cutoff: 120, shift: short_), "10:00")!.Status);
    }

    [Fact]
    public void A_first_punch_after_the_cutoff_is_absent_with_its_time_and_waits_for_the_principal()
    {
        var result = At(Facts(["11:42"], cutoff: 120), "12:00")!;

        Assert.Equal((TodayStatus.Absent, "Punched 11:42, needs approval"), (result.Status, result.Note));
        Assert.Equal(TodayStatus.Late, At(Facts(["10:00"], cutoff: 120), "12:00")!.Status);
    }

    [Fact]
    public void Leave_and_a_holiday_are_never_absent_and_a_weekly_day_off_is_not_counted()
    {
        Assert.Equal(TodayStatus.OnLeave, At(Facts(leave: LeaveOnDay.Paid), "16:00")!.Status);
        Assert.Equal(TodayStatus.OnLeave, At(Facts(leave: LeaveOnDay.Unpaid), "16:00")!.Status);
        Assert.Equal(TodayStatus.OffToday, At(Facts(holiday: true, leave: LeaveOnDay.Paid), "16:00")!.Status);
        Assert.Equal(TodayStatus.OffToday, At(Facts(day: new DateOnly(2027, 3, 7)), "16:00")!.Status);
    }

    [Theory]
    [InlineData(DayStatus.Present, TodayStatus.Present)]
    [InlineData(DayStatus.Late, TodayStatus.Late)]
    [InlineData(DayStatus.Absent, TodayStatus.Absent)]
    [InlineData(DayStatus.PaidLeave, TodayStatus.OnLeave)]
    public void A_hand_mark_for_today_is_kept_before_the_punches(DayStatus mark, TodayStatus expected) =>
        Assert.Equal(expected, At(Facts(["12:00"], byHand: mark), "13:00")!.Status);

    [Fact]
    public void Somebody_with_no_shift_is_listed_only_with_a_punch_and_is_never_not_arrived_or_absent()
    {
        Assert.Null(At(Facts(noShift: true), "16:00"));
        Assert.Equal(TodayStatus.Present, At(Facts(["10:30"], noShift: true), "16:00")!.Status);
    }
}
