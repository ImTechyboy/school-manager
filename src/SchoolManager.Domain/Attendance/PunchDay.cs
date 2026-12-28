namespace SchoolManager.Domain.Attendance;

/// <summary>The results of TBL-50 `status`.</summary>
public enum DayStatus
{
    Present,
    Late,
    HalfDay,
    Absent,
    PaidLeave,
    UnpaidLeave,
    Holiday,
    WeeklyOff,
}

/// <summary>Where a day's result came from (TBL-50 `source`).</summary>
public enum DaySource
{
    Machine,
    Manual,
    Calendar,
}

/// <summary>Approved leave on the day, if any.</summary>
public enum LeaveOnDay
{
    None,
    Paid,
    Unpaid,
}

/// <summary>The hours of a shift on one day (TBL-45). Shifts never pass midnight (N-10).</summary>
/// <param name="HalfDayBelowMinutes">Worked time below this is a half day.</param>
/// <param name="DoubleTapMinutes">A punch this close to the last one kept is a double tap.</param>
public sealed record DayShift(TimeOnly Start, TimeOnly End, int GraceMinutes, int HalfDayBelowMinutes, int DoubleTapMinutes);

/// <summary>Everything RULE-33 needs to know about one staff member on one day.</summary>
/// <param name="WeeklyOffDays">1 is Monday, 7 is Sunday. From the shift, or from the school calendar if there is no shift.</param>
/// <param name="Shift">Null if the staff member follows no shift on this day.</param>
/// <param name="ByHand">The result somebody marked by hand, or null.</param>
/// <param name="Punches">The times of the day's punches, in any order. Punches of other days are not given.</param>
/// <param name="LateCutoffMinutes">The setting `attendance.first_punch_cutoff_minutes`, or null when it is off (TASK-086).</param>
/// <param name="ByPrincipal">The hand mark was made by the Principal. Only that mark approves a late first punch (TASK-086).</param>
public sealed record DayFacts(
    DateOnly Day,
    IReadOnlySet<int> WeeklyOffDays,
    bool IsHoliday,
    LeaveOnDay Leave,
    DayStatus? ByHand,
    DayShift? Shift,
    IReadOnlyList<TimeOnly> Punches,
    int? LateCutoffMinutes = null,
    bool ByPrincipal = false);

/// <summary>The worked-out day. A <see cref="ReviewReason"/> means the office must fix it before it is final.</summary>
public sealed record DayResult(
    DayStatus Status, DaySource Source, TimeOnly? FirstIn, TimeOnly? LastOut, int? WorkedMinutes, string? ReviewReason);

/// <summary>RULE-33 and DEC-06: turns one staff member's punches, leave and holidays into one result for a day.</summary>
public static class PunchDay
{
    public const string MissingOut = "Missing OUT";
    public const string NoShift = "No shift";

    /// <summary>The start of the review reason of a late first punch (TASK-086). A day with this reason waits for the Principal.</summary>
    public const string LatePunch = "Late punch needs approval: first punch ";

    /// <summary>
    /// The 5 steps in order. A hand mark comes after a holiday, a weekly day off and approved leave, and before the punches,
    /// so punches never change it. The caller must always give the hand mark in <see cref="DayFacts.ByHand"/>, and keeps the
    /// marked value stored (DEC-115). A day with one punch is Absent and sent for review as "Missing OUT", so that it
    /// cannot be finalised, and so that nobody is paid for a day nobody has looked at.
    /// </summary>
    public static DayResult WorkOut(DayFacts day)
    {
        ArgumentNullException.ThrowIfNull(day);

        // 1. A holiday or weekly day off is never Absent, even with punches.
        if (day.IsHoliday)
        {
            return Calendar(DayStatus.Holiday);
        }

        if (day.WeeklyOffDays.Contains(IsoDay(day.Day)))
        {
            return Calendar(DayStatus.WeeklyOff);
        }

        // 2. Approved leave.
        if (day.Leave != LeaveOnDay.None)
        {
            return Calendar(day.Leave == LeaveOnDay.Paid ? DayStatus.PaidLeave : DayStatus.UnpaidLeave);
        }

        // 3. Marked by hand: keep it. A late first punch is approved only by the Principal, so a mark of the office does not end
        // the wait: it stays, with the review reason and a note of what the office marked (TASK-086).
        if (day.ByHand is { } mark)
        {
            var late = day.ByPrincipal ? null : LateFirstPunch(day);

            return new DayResult(
                mark, DaySource.Manual, null, null, null,
                late is { } at ? $"{LatePunch}{At(at)} (Office marked {Words(mark)})" : null);
        }

        // 5. No punches.
        if (day.Punches.Count == 0)
        {
            return new DayResult(DayStatus.Absent, DaySource.Machine, null, null, null, day.Shift is null ? NoShift : null);
        }

        // Without a shift there is no start time or half-day limit to judge by.
        if (day.Shift is not { } shift)
        {
            return new DayResult(DayStatus.Absent, DaySource.Machine, null, null, null, NoShift);
        }

        // 4. Punches.
        // The machine gives seconds. Every rule uses the minute, so 08:20:30 is 08:20 (DEC-119).
        var kept = WithoutDoubleTaps(day.Punches.Select(punch => new TimeOnly(punch.Hour, punch.Minute)), shift.DoubleTapMinutes);
        var (first, last) = (kept[0], kept[^1]);

        // 4a. A first punch later than the start plus the cut-off waits for the Principal, whatever else the punches say (TASK-086).
        if (day.LateCutoffMinutes is { } cutoff && IsLate(first, shift.Start, cutoff))
        {
            return new DayResult(
                DayStatus.Absent, DaySource.Machine, first, kept.Count > 1 ? last : null,
                kept.Count > 1 ? (int)(last.ToTimeSpan() - first.ToTimeSpan()).TotalMinutes : null, $"{LatePunch}{At(first)}");
        }

        if (kept.Count == 1)
        {
            return new DayResult(DayStatus.Absent, DaySource.Machine, first, null, null, MissingOut);
        }

        var worked = (int)(last.ToTimeSpan() - first.ToTimeSpan()).TotalMinutes;
        var status = worked < shift.HalfDayBelowMinutes ? DayStatus.HalfDay
            : first.ToTimeSpan() > shift.Start.ToTimeSpan() + TimeSpan.FromMinutes(shift.GraceMinutes) ? DayStatus.Late
            : DayStatus.Present;

        return new DayResult(status, DaySource.Machine, first, last, worked, null);
    }

    /// <summary>
    /// The first punch of the day when it is later than the shift's start plus the cut-off, or null (TASK-086). Null when the
    /// setting is off, when there is no shift or no punch, or when a holiday, a weekly day off or leave comes first.
    /// </summary>
    public static TimeOnly? LateFirstPunch(DayFacts day)
    {
        ArgumentNullException.ThrowIfNull(day);

        if (day.LateCutoffMinutes is not { } cutoff || day.Shift is not { } shift || day.Punches.Count == 0
            || day.IsHoliday || day.WeeklyOffDays.Contains(IsoDay(day.Day)) || day.Leave != LeaveOnDay.None)
        {
            return null;
        }

        var first = WithoutDoubleTaps(day.Punches.Select(punch => new TimeOnly(punch.Hour, punch.Minute)), shift.DoubleTapMinutes)[0];

        return IsLate(first, shift.Start, cutoff) ? first : null;
    }

    /// <summary>Exactly at the cut-off is not late.</summary>
    private static bool IsLate(TimeOnly first, TimeOnly start, int cutoffMinutes) =>
        first.ToTimeSpan() > start.ToTimeSpan() + TimeSpan.FromMinutes(cutoffMinutes);

    private static string At(TimeOnly time) => time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    internal static string Words(DayStatus status) => status switch
    {
        DayStatus.HalfDay => "Half day",
        DayStatus.PaidLeave => "Paid leave",
        DayStatus.UnpaidLeave => "Unpaid leave",
        DayStatus.WeeklyOff => "Weekly off",
        _ => status.ToString(),
    };

    /// <summary>
    /// Sorts the punches and skips any punch within the double-tap time of the last one kept. "Within" includes
    /// exactly that many minutes.
    /// </summary>
    public static IReadOnlyList<TimeOnly> WithoutDoubleTaps(IEnumerable<TimeOnly> punches, int doubleTapMinutes)
    {
        ArgumentNullException.ThrowIfNull(punches);
        var kept = new List<TimeOnly>();

        foreach (var punch in punches.Order())
        {
            if (kept.Count == 0 || (punch.ToTimeSpan() - kept[^1].ToTimeSpan()).TotalMinutes > doubleTapMinutes)
            {
                kept.Add(punch);
            }
        }

        return kept;
    }

    /// <summary>
    /// Only a final day is never changed (RULE-33). A day marked by hand may give way to a holiday, a weekly day off or approved
    /// leave: <see cref="WorkOut"/> puts those first when the hand mark is given in <see cref="DayFacts.ByHand"/>, and the day
    /// shows the hand mark again when they go. Punches never change a hand mark.
    /// </summary>
    public static bool MayReplace(bool isFinal, DaySource existing) => !isFinal;

    /// <summary>1 is Monday and 7 is Sunday, as in the school calendar.</summary>
    public static int IsoDay(DateOnly day) => day.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)day.DayOfWeek;

    private static DayResult Calendar(DayStatus status) => new(status, DaySource.Calendar, null, null, null, null);
}
