using System.Globalization;

namespace SchoolManager.Domain.Attendance;

/// <summary>What the live view of today says about one staff member (TASK-085). It is never stored.</summary>
public enum TodayStatus
{
    Present,
    Late,
    OnLeave,
    NotArrivedYet,
    Absent,

    /// <summary>Nobody can say: no punch and no hand mark, and the machine has not been read in time. Listed, and not counted.</summary>
    NotKnown,

    /// <summary>A holiday or a weekly day off. It is listed, and not counted in the five boxes.</summary>
    OffToday,
}

/// <param name="In">The first punch, as the minute it counts for.</param>
/// <param name="Out">The last punch, or null while the person is still in (one punch only).</param>
/// <param name="Note">Such as "Punched 11:42, needs approval".</param>
public sealed record TodayResult(TodayStatus Status, TimeOnly? In, TimeOnly? Out, string? Note);

/// <summary>
/// RULE-33 as a live view of today (TASK-085, DEC-124): the same order as <see cref="PunchDay.WorkOut"/>, but a person without a
/// punch is Not arrived yet until the cut-off or the end of the shift, and only then Absent. Nothing is stored.
/// </summary>
public static class StaffTodayRules
{
    /// <summary>Null when the person is not listed: no shift and no punch, so there is nothing to judge.</summary>
    public static TodayResult? WorkOut(DayFacts day, TimeOnly now)
    {
        ArgumentNullException.ThrowIfNull(day);

        // 1. A holiday or a weekly day off is "Off today", whatever the punches say.
        if (day.IsHoliday || day.WeeklyOffDays.Contains(PunchDay.IsoDay(day.Day)))
        {
            return new TodayResult(TodayStatus.OffToday, null, null, null);
        }

        // 2. Approved leave.
        if (day.Leave != LeaveOnDay.None)
        {
            return new TodayResult(TodayStatus.OnLeave, null, null, null);
        }

        var kept = day.Shift is { } shiftForTaps
            ? PunchDay.WithoutDoubleTaps(day.Punches.Select(Minute), shiftForTaps.DoubleTapMinutes)
            : PunchDay.WithoutDoubleTaps(day.Punches.Select(Minute), 0);
        TimeOnly? first = kept.Count > 0 ? kept[0] : null;
        TimeOnly? last = kept.Count > 1 ? kept[^1] : null;

        // 3. A hand mark for today.
        if (day.ByHand is { } mark)
        {
            // The same warning as the stored day: the office said so, but the first punch came after the cut-off and only the Principal ends that wait.
            var after = !day.ByPrincipal && PunchDay.LateFirstPunch(day) is { } late
                ? $"{PunchDay.LatePunch}{At(late)} (Office marked {PunchDay.Words(mark)})"
                : null;

            return mark switch
            {
                DayStatus.Present => new TodayResult(TodayStatus.Present, first, last, after),
                DayStatus.HalfDay => new TodayResult(TodayStatus.Present, first, last, "Half day"),
                DayStatus.Late => new TodayResult(TodayStatus.Late, first, last, after),
                DayStatus.PaidLeave or DayStatus.UnpaidLeave => new TodayResult(TodayStatus.OnLeave, null, null, null),
                DayStatus.Holiday or DayStatus.WeeklyOff => new TodayResult(TodayStatus.OffToday, null, null, null),
                _ => new TodayResult(TodayStatus.Absent, first, last, null),
            };
        }

        // 4. Punches.
        if (first is { } at)
        {
            if (day.Shift is not { } shift)
            {
                return new TodayResult(TodayStatus.Present, at, last, null);
            }

            if (day.LateCutoffMinutes is { } cutoff && at.ToTimeSpan() > shift.Start.ToTimeSpan() + TimeSpan.FromMinutes(cutoff))
            {
                return new TodayResult(TodayStatus.Absent, at, last, $"Punched {At(at)}, needs approval");
            }

            var late = at.ToTimeSpan() > shift.Start.ToTimeSpan() + TimeSpan.FromMinutes(shift.GraceMinutes);

            return new TodayResult(late ? TodayStatus.Late : TodayStatus.Present, at, last, null);
        }

        // 5. No punch. Without a shift there is nobody to wait for.
        if (day.Shift is not { } own)
        {
            return null;
        }

        // Not arrived yet until the start plus the cut-off, or until the shift ends when there is no cut-off, whichever comes first.
        var until = day.LateCutoffMinutes is { } minutes
            ? TimeSpan.FromTicks(Math.Min(own.End.ToTimeSpan().Ticks, (own.Start.ToTimeSpan() + TimeSpan.FromMinutes(minutes)).Ticks))
            : own.End.ToTimeSpan();

        return new TodayResult(now.ToTimeSpan() < until ? TodayStatus.NotArrivedYet : TodayStatus.Absent, null, null, null);
    }

    private static TimeOnly Minute(TimeOnly punch) => new(punch.Hour, punch.Minute);

    private static string At(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);
}
