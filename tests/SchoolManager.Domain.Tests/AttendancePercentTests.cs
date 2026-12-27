using SchoolManager.Domain.Attendance;
using Xunit;

namespace SchoolManager.Domain.Tests;

public sealed class AttendancePercentTests
{
    // Monday to Saturday are school days; Sunday is the weekly day off.
    private static readonly SchoolCalendar Week = new([7], []);

    private static List<DayMark> Marks(DateOnly first, params (AttendanceStatus Status, int Count)[] runs)
    {
        var marks = new List<DayMark>();
        var day = first;

        foreach (var (status, count) in runs)
        {
            for (var i = 0; i < count; i++)
            {
                while (!Week.IsSchoolDay(day, forStudents: true))
                {
                    day = day.AddDays(1);
                }

                marks.Add(new DayMark(day, status));
                day = day.AddDays(1);
            }
        }

        return marks;
    }

    // TEST-139: 18 Present, 2 Late, 2 Half day, 2 Absent, 1 Leave in 25 days is 84%.
    [Fact]
    public void Eighteen_present_two_late_two_half_two_absent_one_leave_is_84_percent()
    {
        var marks = Marks(new DateOnly(2026, 6, 1),
            (AttendanceStatus.Present, 18), (AttendanceStatus.Late, 2), (AttendanceStatus.HalfDay, 2),
            (AttendanceStatus.Absent, 2), (AttendanceStatus.Leave, 1));

        Assert.Equal(25, marks.Count);
        Assert.Equal(84, AttendancePercent.Of(marks, Week));
    }

    [Fact]
    public void No_marks_give_no_percentage()
    {
        Assert.Null(AttendancePercent.Of([], Week));
    }

    [Fact]
    public void A_half_is_rounded_up()
    {
        // 1 present of 8 marked is 12.5, which shows as 13.
        var marks = Marks(new DateOnly(2026, 6, 1), (AttendanceStatus.Present, 1), (AttendanceStatus.Absent, 7));

        Assert.Equal(13, AttendancePercent.Of(marks, Week));
    }

    [Fact]
    public void Leave_counts_as_a_marked_day_and_adds_nothing()
    {
        var marks = Marks(new DateOnly(2026, 6, 1), (AttendanceStatus.Present, 1), (AttendanceStatus.Leave, 1));

        Assert.Equal(50, AttendancePercent.Of(marks, Week));
    }

    [Fact]
    public void Marks_on_a_holiday_or_weekly_off_are_kept_out_of_the_percentage()
    {
        var holiday = new HolidayRange("Christmas", new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 25), true, true);
        var calendar = new SchoolCalendar([7], [holiday]);
        var marks = new List<DayMark>
        {
            new(new DateOnly(2026, 12, 24), AttendanceStatus.Present),
            new(new DateOnly(2026, 12, 25), AttendanceStatus.Absent), // holiday added later
            new(new DateOnly(2026, 12, 27), AttendanceStatus.Absent), // Sunday
        };

        Assert.Equal(100, AttendancePercent.Of(marks, calendar));
    }

    [Fact]
    public void Only_days_between_joining_and_leaving_count()
    {
        var marks = Marks(new DateOnly(2026, 6, 1), (AttendanceStatus.Absent, 2), (AttendanceStatus.Present, 2));
        var joined = marks[2].Day;

        Assert.Equal(100, AttendancePercent.Of(marks, Week, from: joined));
        Assert.Equal(0, AttendancePercent.Of(marks, Week, to: marks[1].Day));
        Assert.Null(AttendancePercent.Of(marks, Week, from: marks[3].Day.AddDays(1)));
    }

    [Fact]
    public void A_holiday_for_staff_only_does_not_stop_students()
    {
        var staffOnly = new HolidayRange("Staff day", new DateOnly(2026, 6, 2), new DateOnly(2026, 6, 2), false, true);
        var calendar = new SchoolCalendar([7], [staffOnly]);

        Assert.True(calendar.IsSchoolDay(new DateOnly(2026, 6, 2), forStudents: true));
        Assert.False(calendar.IsSchoolDay(new DateOnly(2026, 6, 2), forStudents: false));
    }

    [Fact]
    public void A_holiday_wins_over_a_weekly_off_in_the_message()
    {
        var holiday = new HolidayRange("Diwali", new DateOnly(2026, 11, 8), new DateOnly(2026, 11, 8), true, true); // a Sunday
        var calendar = new SchoolCalendar([7], [holiday]);

        var kind = calendar.Kind(new DateOnly(2026, 11, 8), forStudents: true);

        Assert.Equal(DayOff.Holiday, kind.Off);
        Assert.Equal("Diwali", kind.Name);
        Assert.Equal(DayOff.WeeklyOff, calendar.Kind(new DateOnly(2026, 11, 15), forStudents: true).Off);
    }

    [Theory]
    [InlineData('P', AttendanceStatus.Present)]
    [InlineData('A', AttendanceStatus.Absent)]
    [InlineData('L', AttendanceStatus.Late)]
    [InlineData('H', AttendanceStatus.HalfDay)]
    [InlineData('V', AttendanceStatus.Leave)]
    public void Keys_and_codes_round_trip(char key, AttendanceStatus status)
    {
        Assert.Equal(status, AttendanceStatusText.FromKey(key));
        Assert.Equal(status, AttendanceStatusText.FromCode(AttendanceStatusText.Code(status)));
    }
}
