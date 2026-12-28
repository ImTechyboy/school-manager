using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>What one run did.</summary>
/// <param name="Saved">Days that were added or changed.</param>
/// <param name="NeedReview">Days in the range that the office must fix before they can be final.</param>
/// <param name="Kept">Days that were left as they are because they are final or marked by hand.</param>
public sealed record DaysWorkedOut(int Saved, int NeedReview, int Kept);

/// <summary>
/// RULE-33 for every staff member and every day between two days (TASK-057). It runs again whenever punches, leave,
/// holidays or shifts change, and never changes a final day or a hand mark. A shift's hours change only the days that are
/// not final yet (DEC-112). A day starts with a staff member's first shift: nothing is worked out before it, and a staff
/// member's join day is not used to find old days (DEC-112). Nothing is worked out after the day someone left, or for a
/// day that has not come yet. `raw_punches` is only read.
/// </summary>
public sealed class WorkOutDaysAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public const string TooManyDays = "Work out one year or less at a time.";
    public const string Backwards = "The last day is before the first day.";

    public static Permission Permission => new(Area.StaffAttendance, Verb.Edit);

    public async Task<Result<DaysWorkedOut>> RunAsync(CurrentUser user, DateOnly from, DateOnly to)
    {
        var allowed = AttendanceRules.Allowed<DaysWorkedOut>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (to < from)
        {
            return AttendanceRules.Wrong<DaysWorkedOut>(Backwards);
        }

        if (to.DayNumber - from.DayNumber > 365)
        {
            return AttendanceRules.Wrong<DaysWorkedOut>(TooManyDays);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var done = WorkOut(unit, user, from, to, clock, null);

            if (done.Saved > 0)
            {
                unit.History.Add(user, new HistoryEntry(
                    "WORK_OUT", "staff_attendance", null,
                    NewValues: new { from = AttendanceRules.Text(from), to = AttendanceRules.Text(to), days = done.Saved }));
            }

            unit.Commit();
            return Result.Success(done);
        }));
    }

    /// <summary>
    /// Works the days out again inside the transaction of the caller, for what changes a day: leave, a shift, a holiday or a weekly
    /// day off. Only these staff members (all if null) and these days are looked at, and never a final day or a hand mark.
    /// </summary>
    public static DaysWorkedOut Refresh(IUnitOfWork unit, CurrentUser user, IClock clock, DateOnly from, DateOnly to, IReadOnlySet<long>? only = null)
    {
        ArgumentNullException.ThrowIfNull(unit);
        return to < from ? new DaysWorkedOut(0, 0, 0) : WorkOut(unit, user, from, to, clock, only);
    }

    private static DaysWorkedOut WorkOut(IUnitOfWork unit, CurrentUser user, DateOnly from, DateOnly to, IClock clock, IReadOnlySet<long>? only)
    {
        var last = to < clock.Today ? to : clock.Today;
        var (saved, review, kept) = (0, 0, 0);

        if (last < from)
        {
            return new DaysWorkedOut(0, 0, 0);
        }

        var staff = unit.Staff.List();
        var shifts = unit.Attendance.StaffShifts();
        var existing = unit.Attendance.StaffDays(from, last).ToDictionary(row => (row.StaffId, row.Day));
        var firstValid = unit.Settings.Get(Settings.FirstValidDate);
        var now = clock.UtcNow.ToLocalTime().DateTime;

        // A bad date never changes a day: it is left out here each time, and counts when the PC time has passed it (TASK-078).
        var punches = unit.Attendance.StaffPunches(from, last)
            .Where(punch => !BadDates.IsBad(punch.Day, punch.Time, firstValid, now))
            .ToLookup(punch => (punch.StaffId, punch.Day), punch => punch.Time);
        var holidays = unit.Attendance.StaffHolidays(from, last);
        var leaves = unit.Attendance.Leaves(null).Where(leave => !leave.IsCancelled).ToLookup(leave => leave.StaffId);
        var calendarOff = unit.Settings.Get(Settings.WeeklyOffDays);
        var cutoff = unit.Settings.Get(Settings.FirstPunchCutoffMinutes);

        foreach (var person in staff.Where(one => only is null || only.Contains(one.Id)))
        {
            var first = shifts.Where(row => row.StaffId == person.Id).Select(row => row.FromDate).DefaultIfEmpty(DateOnly.MaxValue).Min();
            var away = unit.Attendance.AwayRanges(person.Id);

            for (var day = from; day <= last; day = day.AddDays(1))
            {
                existing.TryGetValue((person.Id, day), out var old);

                // A final day never changes, and a hand mark is kept as it is (DEC-115). RULE-33 puts a holiday, a weekly day off
                // and approved leave before a hand mark, so a reader applies that order to the day (`PunchDay.WorkOut` with the
                // hand mark in `DayFacts.ByHand`). The mark itself stays, and is there again when the holiday or leave goes.
                if (old is { IsFinal: true })
                {
                    kept++;
                    continue;
                }

                var todays = punches[(person.Id, day)].ToList();
                var leave = leaves[person.Id].FirstOrDefault(one => one.From <= day && one.To >= day);

                if (old is { Source: DaySource.Manual })
                {
                    // A mark of the office does not approve a late first punch: only the review reason changes, never the mark
                    // (TASK-086). A mark of the Principal is the approval and is never judged again.
                    if (!old.ByPrincipal && (cutoff is not null || old.ReviewReason is not null))
                    {
                        var noted = PunchDay.WorkOut(FactsOf(unit, person.Id, day, calendarOff, holidays, leave, todays, old.Status, cutoff)).ReviewReason;

                        if (noted != old.ReviewReason)
                        {
                            unit.Attendance.NoteStaffDayReview(person.Id, day, noted);
                            saved++;
                        }

                        review += noted is null ? 0 : 1;
                    }

                    kept++;
                    continue;
                }

                // A day has no row when somebody was not at the school: after they left, until they came back, and before they first
                // joined (DEC-112; the joining day is used only for somebody who never left, as coming back changes it). With no shift
                // yet, a day has a row only with a punch or approved leave (DEC-119). A row that is there for another reason is removed.
                var notThere = (person.LeftOn is { } left && day > left) || away.Any(range => day >= range.From && day <= range.To)
                    || (away.Count == 0 && day < person.Details.JoinedOn);

                if (notThere || (day < first && todays.Count == 0 && leave is null))
                {
                    if (old is not null)
                    {
                        unit.Attendance.RemoveOpenStaffDay(person.Id, day);
                        saved++;
                    }

                    continue;
                }

                var facts = FactsOf(unit, person.Id, day, calendarOff, holidays, leave, todays, null, cutoff);
                var result = PunchDay.WorkOut(facts);

                if (result.ReviewReason is not null)
                {
                    review++;
                }

                var row = new StaffDayRow(
                    old?.Id ?? 0, person.Id, day, result.Status, result.FirstIn, result.LastOut, result.WorkedMinutes, result.Source,
                    result.ReviewReason, false, old?.Version ?? 1);

                if (old is not null && Same(old, row))
                {
                    continue;
                }

                unit.Attendance.SaveStaffDay(row, user.Id, clock.UtcNow);
                saved++;
            }
        }

        return new DaysWorkedOut(saved, review, kept);
    }

    internal static DayFacts FactsOf(
        IUnitOfWork unit, long staffId, DateOnly day, IReadOnlyList<int> calendarOff, IReadOnlySet<DateOnly> holidays, LeaveRow? leave,
        IReadOnlyList<TimeOnly> punches, DayStatus? byHand, int? cutoff)
    {
        var shift = unit.Attendance.ShiftOn(staffId, day);

        return new DayFacts(
            day,
            shift is null ? calendarOff.ToHashSet() : shift.Details.WeeklyOffDays.ToHashSet(),
            holidays.Contains(day),
            leave is null ? LeaveOnDay.None : leave.IsPaid ? LeaveOnDay.Paid : LeaveOnDay.Unpaid,
            byHand,
            shift is null ? null : new DayShift(
                shift.Details.Start, shift.Details.End, shift.Details.GraceMinutes, shift.Details.HalfDayBelowMinutes,
                shift.Details.DoubleTapMinutes),
            punches,
            cutoff);
    }

    /// <summary>
    /// What a day that is marked by hand shows now: a holiday, a weekly day off or approved leave comes before the hand mark
    /// (RULE-33). Used when the day is made final, so that the stored row says what the day is (DEC-115).
    /// </summary>
    internal static DayResult Effective(IUnitOfWork unit, long staffId, DateOnly day, DayStatus byHand)
    {
        var shift = unit.Attendance.ShiftOn(staffId, day);
        var leave = unit.Attendance.Leaves(staffId).FirstOrDefault(one => !one.IsCancelled && one.From <= day && one.To >= day);

        return PunchDay.WorkOut(new DayFacts(
            day,
            shift is null ? unit.Settings.Get(Settings.WeeklyOffDays).ToHashSet() : shift.Details.WeeklyOffDays.ToHashSet(),
            unit.Attendance.StaffHolidays(day, day).Contains(day),
            leave is null ? LeaveOnDay.None : leave.IsPaid ? LeaveOnDay.Paid : LeaveOnDay.Unpaid,
            byHand,
            null,
            []));
    }

    // The day keeps the time to the minute, and a machine gives seconds, so they are not compared (BUG-384).
    private static bool Same(StaffDayRow old, StaffDayRow row) =>
        (old.Status, Minute(old.FirstIn), Minute(old.LastOut), old.WorkedMinutes, old.Source, old.ReviewReason)
        == (row.Status, Minute(row.FirstIn), Minute(row.LastOut), row.WorkedMinutes, row.Source, row.ReviewReason);

    private static TimeOnly? Minute(TimeOnly? time) => time is { } at ? new TimeOnly(at.Hour, at.Minute) : null;
}
