namespace SchoolManager.Domain.Attendance;

/// <summary>One mark on one date, for the percentage.</summary>
public readonly record struct DayMark(DateOnly Day, AttendanceStatus Status);

/// <summary>RULE-32: (Present + Late + half of Half days) / marked days. Leave counts as a marked day.</summary>
public static class AttendancePercent
{
    /// <summary>
    /// The marks as they are kept. Marks on days that are not school days are left out, so a holiday added later
    /// does not change the marks, only what is counted. Marks outside <paramref name="from"/> and
    /// <paramref name="to"/> (the student's joining and leaving dates) are left out too.
    /// Null if no day is counted.
    /// </summary>
    /// <returns>Whole percent, rounded half up.</returns>
    public static int? Of(IEnumerable<DayMark> marks, SchoolCalendar calendar, DateOnly? from = null, DateOnly? to = null)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(calendar);
        var counted = marks
            .Where(mark => calendar.IsSchoolDay(mark.Day, forStudents: true)
                && (from is not { } start || mark.Day >= start) && (to is not { } end || mark.Day <= end))
            .ToList();

        if (counted.Count == 0)
        {
            return null;
        }

        // In halves, so nothing is lost before the one rounding.
        var halves = counted.Sum(mark => mark.Status switch
        {
            AttendanceStatus.Present or AttendanceStatus.Late => 2,
            AttendanceStatus.HalfDay => 1,
            _ => 0,
        });

        // Leave is a marked day that is not present: it only adds to the days.
        return (int)((halves * 100L + counted.Count) / (2L * counted.Count));
    }

    /// <summary>
    /// The same percentage in tenths of a percent, cut and not rounded: 74.51% is 745 and 74.99% is 749, so a list of those
    /// below 75% never shows "75.0%". Null if no day is counted.
    /// </summary>
    public static int? Tenths(IEnumerable<DayMark> marks, SchoolCalendar calendar, DateOnly? from = null, DateOnly? to = null)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(calendar);
        var counted = marks
            .Where(mark => calendar.IsSchoolDay(mark.Day, forStudents: true)
                && (from is not { } start || mark.Day >= start) && (to is not { } end || mark.Day <= end))
            .ToList();

        if (counted.Count == 0)
        {
            return null;
        }

        var halves = counted.Sum(mark => mark.Status switch
        {
            AttendanceStatus.Present or AttendanceStatus.Late => 2,
            AttendanceStatus.HalfDay => 1,
            _ => 0,
        });

        return (int)(halves * 1000L / (2L * counted.Count));
    }

    /// <summary>
    /// Whether the percentage, before it is rounded, is under <paramref name="limit"/>. A student with 74.51% is under 75, although
    /// <see cref="Of"/> rounds that to 75. False if no day is counted.
    /// </summary>
    public static bool Below(IEnumerable<DayMark> marks, SchoolCalendar calendar, int limit, DateOnly? from = null, DateOnly? to = null)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(calendar);
        var counted = marks
            .Where(mark => calendar.IsSchoolDay(mark.Day, forStudents: true)
                && (from is not { } start || mark.Day >= start) && (to is not { } end || mark.Day <= end))
            .ToList();

        if (counted.Count == 0)
        {
            return false;
        }

        var halves = counted.Sum(mark => mark.Status switch
        {
            AttendanceStatus.Present or AttendanceStatus.Late => 2,
            AttendanceStatus.HalfDay => 1,
            _ => 0,
        });

        // halves / (2 days) < limit / 100, without any division.
        return halves * 100L < limit * 2L * counted.Count;
    }
}
