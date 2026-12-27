namespace SchoolManager.Domain.Attendance;

/// <summary>One holiday as a range of dates, for students, staff or both (TBL-42).</summary>
public sealed record HolidayRange(string Name, DateOnly From, DateOnly To, bool ForStudents, bool ForStaff);

/// <summary>Why a date is not a school day.</summary>
public enum DayOff
{
    WeeklyOff,
    Holiday,
}

/// <summary>The answer for one date. <see cref="Name"/> is the holiday's name, for the message.</summary>
public readonly record struct DayKind(DayOff? Off, string? Name)
{
    public bool IsSchoolDay => Off is null;

    public static DayKind School { get; } = new(null, null);
}

/// <summary>
/// Decides whether a date is a school day (RULE-09, REQ-46): not a weekly day off and not inside a holiday for
/// that group. Staff attendance (TASK-057) uses the same calendar with <c>forStudents: false</c>.
/// </summary>
public sealed class SchoolCalendar
{
    private readonly HashSet<DayOfWeek> _weeklyOff;
    private readonly IReadOnlyList<HolidayRange> _holidays;

    /// <param name="weeklyOffDays">1 (Monday) to 7 (Sunday), as the setting keeps them.</param>
    public SchoolCalendar(IEnumerable<int> weeklyOffDays, IEnumerable<HolidayRange> holidays)
    {
        ArgumentNullException.ThrowIfNull(weeklyOffDays);
        ArgumentNullException.ThrowIfNull(holidays);
        _weeklyOff = weeklyOffDays.Where(day => day is >= 1 and <= 7).Select(day => (DayOfWeek)(day % 7)).ToHashSet();
        _holidays = holidays.ToList();
    }

    /// <summary>A holiday wins over a weekly day off, so the message names the holiday.</summary>
    public DayKind Kind(DateOnly day, bool forStudents)
    {
        var holiday = _holidays.FirstOrDefault(one => day >= one.From && day <= one.To && (forStudents ? one.ForStudents : one.ForStaff));

        if (holiday is not null)
        {
            return new DayKind(DayOff.Holiday, holiday.Name);
        }

        return _weeklyOff.Contains(day.DayOfWeek) ? new DayKind(DayOff.WeeklyOff, null) : DayKind.School;
    }

    public bool IsSchoolDay(DateOnly day, bool forStudents) => Kind(day, forStudents).IsSchoolDay;
}
