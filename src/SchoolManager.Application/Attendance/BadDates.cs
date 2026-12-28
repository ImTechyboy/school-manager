namespace SchoolManager.Application.Attendance;

/// <summary>
/// A bad date is a punch before the setting `attendance.first_valid_date`, or later than the PC time plus 5 minutes (RULE-33, DEC-124,
/// TASK-078). It is stored as it came and never marked: whether it is bad is worked out again each time a day is worked out, so a punch
/// that was a few minutes ahead of the PC counts as soon as the PC time catches up.
/// </summary>
public static class BadDates
{
    /// <summary>How far ahead of the PC a punch may be.</summary>
    public static readonly TimeSpan Ahead = TimeSpan.FromMinutes(5);

    public static bool IsBad(DateOnly day, TimeOnly time, DateOnly firstValid, DateTime pcNow) =>
        IsBad(day.ToDateTime(time), firstValid, pcNow);

    public static bool IsBad(DateTime punch, DateOnly firstValid, DateTime pcNow) =>
        DateOnly.FromDateTime(punch) < firstValid || punch > pcNow + Ahead;
}
