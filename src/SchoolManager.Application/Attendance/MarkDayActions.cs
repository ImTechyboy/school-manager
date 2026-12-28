using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>Marks staff days by hand, so that a school with no machine can keep attendance (REQ-47, RULE-33, DEC-115).</summary>
public static class MarkRules
{
    public const string NotMarkable = "Mark a day as Present, Late, Half day or Absent. Leave and holidays are set elsewhere.";
    public const string NotYet = "A day that has not come yet cannot be marked.";
    public const string FinalForPrincipal = "This day is final. Only the Principal can change it.";
    public const string NeedsReason = "Enter the reason for changing a final day.";
    public const string PayrollFinal = "The payroll of this month is final, so its days cannot change.";
    public const string AfterLeaving = "This staff member was not at the school on this day.";

    /// <summary>A status as the office reads it.</summary>
    public static string Words(DayStatus status) => status switch
    {
        DayStatus.HalfDay => "Half day",
        DayStatus.PaidLeave => "Paid leave",
        DayStatus.UnpaidLeave => "Unpaid leave",
        DayStatus.WeeklyOff => "Weekly off",
        _ => status.ToString(),
    };

    /// <summary>
    /// Why a person has no day on this date: after leaving, between leaving and coming back, or before first joining (DEC-112, DEC-119).
    /// The joining day is used only for somebody who never left, as coming back changes it. Null when the person was at the school.
    /// </summary>
    public static string? NotAtSchool(StaffRow person, IReadOnlyList<(DateOnly From, DateOnly To)> away, DateOnly day)
    {
        if ((person.LeftOn is { } left && day > left) || away.Any(range => day >= range.From && day <= range.To))
        {
            return AfterLeaving;
        }

        return away.Count == 0 && day < person.Details.JoinedOn ? AttendanceRules.BeforeJoining : null;
    }

    /// <summary>The statuses a person can type.</summary>
    public static bool Markable(DayStatus status) => status is DayStatus.Present or DayStatus.Late or DayStatus.HalfDay or DayStatus.Absent;
}

/// <summary>
/// One staff day marked by hand. A day that is not final needs only the Edit right. A final day can be changed by the Principal
/// only, with a reason, and never in a month whose payroll is final (DEC-114). The mark is kept as it is typed, and readers
/// put a holiday, a weekly day off or leave before it (DEC-115).
/// </summary>
public sealed class MarkStaffDayAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long staffId, DateOnly day, DayStatus status, string? reason = null)
    {
        var allowed = AttendanceRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (!MarkRules.Markable(status))
        {
            return AttendanceRules.Wrong<bool>(MarkRules.NotMarkable);
        }

        if (day > clock.Today)
        {
            return AttendanceRules.Rule<bool>(MarkRules.NotYet);
        }

        if (!AttendanceRules.Near(day, clock.Today))
        {
            return AttendanceRules.Wrong<bool>(AttendanceRules.FarDay);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var person = unit.Staff.Get(staffId);

            if (person is null)
            {
                return AttendanceRules.Rule<bool>(AttendanceRules.NotFound);
            }

            var away = unit.Attendance.AwayRanges(staffId);

            if (MarkRules.NotAtSchool(person, away, day) is { } refused)
            {
                return AttendanceRules.Rule<bool>(refused);
            }

            var old = unit.Attendance.StaffDays(day, day).FirstOrDefault(row => row.StaffId == staffId);
            var text = reason?.Trim() ?? "";

            // A day that waits for the Principal's decision on a late first punch takes a mark of nobody else (TASK-086).
            if (LatePunchRules.Refusal(unit, user, staffId, day, old) is { } waiting)
            {
                return AttendanceRules.Rule<bool>(waiting);
            }

            if (old is { IsFinal: true })
            {
                if (user.Role != Role.Principal)
                {
                    return AttendanceRules.Rule<bool>(MarkRules.FinalForPrincipal);
                }

                if (text.Length == 0)
                {
                    return AttendanceRules.Wrong<bool>(MarkRules.NeedsReason);
                }

                if (unit.Attendance.PayrollIsFinal(day))
                {
                    return AttendanceRules.Rule<bool>(MarkRules.PayrollFinal);
                }
            }
            else if (unit.Attendance.PayrollIsFinal(day))
            {
                return AttendanceRules.Rule<bool>(MarkRules.PayrollFinal);
            }

            unit.Attendance.MarkStaffDay(staffId, day, status, user.Id, clock.UtcNow);
            WorkOutDaysAction.Refresh(unit, user, clock, day, day, new HashSet<long> { staffId });
            unit.History.Add(user, new HistoryEntry(
                old is { IsFinal: true } ? "CHANGE_FINAL" : "MARK", "staff_attendance", old?.Id,
                OldValues: old is null ? null : new { status = MarkRules.Words(old.Status) },
                NewValues: new
                {
                    staff = AttendanceRules.StaffText(person), day = AttendanceRules.Text(day), status = MarkRules.Words(status),
                    reason = text.Length == 0 ? null : text,
                }));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// "Mark everyone present" for one day: everyone who works that day and has no result yet, or a result that needs review, is
/// marked Present. A day that has punches and needs no review, a final day, and a holiday, day off or leave are left as they are.
/// </summary>
public sealed class MarkEveryonePresentAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => MarkStaffDayAction.Permission;

    public async Task<Result<int>> RunAsync(CurrentUser user, DateOnly day)
    {
        var allowed = AttendanceRules.Allowed<int>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (day > clock.Today)
        {
            return AttendanceRules.Rule<int>(MarkRules.NotYet);
        }

        if (!AttendanceRules.Near(day, clock.Today))
        {
            return AttendanceRules.Wrong<int>(AttendanceRules.FarDay);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Attendance.PayrollIsFinal(day))
            {
                return AttendanceRules.Rule<int>(MarkRules.PayrollFinal);
            }

            // A weekly day off or a holiday is worked out first, so it shows and the day can be made final (RULE-33, DEC-115).
            WorkOutDaysAction.Refresh(unit, user, clock, day, day);
            var rows = unit.Attendance.StaffDays(day, day).ToDictionary(row => row.StaffId);
            var marked = 0;

            foreach (var person in unit.Staff.List())
            {
                if (MarkRules.NotAtSchool(person, unit.Attendance.AwayRanges(person.Id), day) is not null)
                {
                    continue;
                }

                rows.TryGetValue(person.Id, out var old);

                // A day with punches that needs no review is the machine's result. Absent with no punches is only what the working
                // out says when nobody came, so a hand mark may replace it. A holiday, a day off and leave are skipped below.
                // A row that needs review, or that has punches, is for somebody to look at, never cleared here (BUG-337).
                if (old is { IsFinal: true } or { Source: DaySource.Manual }
                    || old is { ReviewReason: not null } || old is { FirstIn: not null })
                {
                    continue;
                }

                if (WorkOutDaysAction.Effective(unit, person.Id, day, DayStatus.Present).Status != DayStatus.Present)
                {
                    continue;
                }

                unit.Attendance.MarkStaffDay(person.Id, day, DayStatus.Present, user.Id, clock.UtcNow);
                marked++;
            }

            if (marked > 0)
            {
                unit.History.Add(user, new HistoryEntry(
                    "MARK_ALL", "staff_attendance", null,
                    NewValues: new { day = AttendanceRules.Text(day), marked }));
            }

            unit.Commit();
            return Result.Success(marked);
        }));
    }
}

/// <summary>One staff member on one day, as the office reads it (UI-27).</summary>
/// <param name="Status">What the day shows now, or null if nothing has been worked out or marked.</param>
public sealed record StaffDayLine(
    long StaffId, string StaffNo, string Name, DayStatus? Status, TimeOnly? FirstIn, TimeOnly? LastOut, int? WorkedMinutes,
    DaySource? Source, string? ReviewReason, bool IsFinal)
{
    public bool NeedsReview => ReviewReason is not null && !IsFinal;
}

/// <summary>The page of one day (UI-27): who needs review comes first.</summary>
/// <param name="CanFinalise">The day is over, nothing needs review, something can be made final, and the payroll of the month is not final.</param>
public sealed record StaffDayPage(
    DateOnly Day, IReadOnlyList<StaffDayLine> NeedsReview, IReadOnlyList<StaffDayLine> Others, bool CanFinalise, bool PayrollFinal)
{
    public IEnumerable<StaffDayLine> All => NeedsReview.Concat(Others);
}

/// <summary>
/// What the office sees for one day. A day that is final is shown as it was stored. A day marked by hand that is not final is shown
/// through RULE-33, so a holiday, a weekly day off or approved leave comes first and the mark returns when they go (DEC-115).
/// </summary>
public sealed class ReadStaffDayAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffAttendance, Verb.View);

    public async Task<Result<StaffDayPage>> RunAsync(CurrentUser user, DateOnly day)
    {
        var allowed = AttendanceRules.Allowed<StaffDayPage>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (!AttendanceRules.Near(day, clock.Today))
        {
            return AttendanceRules.Wrong<StaffDayPage>(AttendanceRules.FarDay);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var rows = unit.Attendance.StaffDays(day, day).ToDictionary(row => row.StaffId);
            var lines = unit.Staff.List()
                .Where(person => rows.ContainsKey(person.Id) || (StaffDayReader.Present(unit, person, day) && !unit.Attendance.AwayRanges(person.Id).Any(range => day >= range.From && day <= range.To)))
                .Select(person =>
                {
                    rows.TryGetValue(person.Id, out var row);
                    return StaffDayReader.Line(unit, person, day, row);
                })
                .ToList();
            var paid = unit.Attendance.PayrollIsFinal(day);
            var review = lines.Where(line => line.NeedsReview).ToList();
            var others = lines.Where(line => !line.NeedsReview).ToList();
            var open = lines.Any(line => line is { IsFinal: false, Status: not null });

            return Result.Success(new StaffDayPage(day, review, others, day < clock.Today && review.Count == 0 && open && !paid, paid));
        }));
    }
}

internal static class StaffDayReader
{
    /// <summary>Whether the person is at the school on a day: not left, and joined by then. Coming back changes the joining day, so somebody who left before is judged by their history (DEC-112).</summary>
    internal static bool Present(IUnitOfWork unit, StaffRow person, DateOnly day) =>
        (person.LeftOn is null || person.LeftOn >= day)
        && (person.Details.JoinedOn is null || person.Details.JoinedOn <= day || unit.Attendance.AwayRanges(person.Id).Count > 0);

    internal static StaffDayLine Line(IUnitOfWork unit, StaffRow person, DateOnly day, StaffDayRow? row)
    {
        if (row is null)
        {
            return new StaffDayLine(person.Id, person.StaffNo, person.FullName, null, null, null, null, null, null, false);
        }

        if (row.Source == DaySource.Manual && !row.IsFinal)
        {
            var shown = WorkOutDaysAction.Effective(unit, person.Id, day, row.Status);

            // A mark of the office on a late first punch still waits for the Principal, so its reason is shown (TASK-086).
            return new StaffDayLine(
                person.Id, person.StaffNo, person.FullName, shown.Status, row.FirstIn, row.LastOut, row.WorkedMinutes, shown.Source,
                row.ReviewReason, false);
        }

        return new StaffDayLine(
            person.Id, person.StaffNo, person.FullName, row.Status, row.FirstIn, row.LastOut, row.WorkedMinutes, row.Source, row.ReviewReason, row.IsFinal);
    }
}

/// <summary>"Finalise day": makes every day of one date final, so that payroll can use it. It is off while anything needs review (TEST-147).</summary>
public sealed class FinaliseDateAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public const string NothingToFinalise = "There is nothing to make final on this day.";

    public static Permission Permission => FinaliseDayAction.Permission;

    public async Task<Result<int>> RunAsync(CurrentUser user, DateOnly day)
    {
        var allowed = AttendanceRules.Allowed<int>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (day >= clock.Today)
        {
            return AttendanceRules.Rule<int>(FinaliseDayAction.NotYet);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            if (unit.Attendance.PayrollIsFinal(day))
            {
                return AttendanceRules.Rule<int>(MarkRules.PayrollFinal);
            }

            var people = unit.Staff.List().ToDictionary(person => person.Id);
            var rows = unit.Attendance.StaffDays(day, day).Where(row => !row.IsFinal && people.ContainsKey(row.StaffId)).ToList();
            var review = rows.Where(row => row.ReviewReason is not null).Select(row => people[row.StaffId].FullName).Order().ToList();

            if (review.Count > 0)
            {
                return AttendanceRules.Rule<int>($"{FinaliseDayAction.NeedsReview} {string.Join(", ", review)}.");
            }

            if (rows.Count == 0)
            {
                return AttendanceRules.Rule<int>(NothingToFinalise);
            }

            foreach (var row in rows)
            {
                var shown = row.Source == DaySource.Manual ? WorkOutDaysAction.Effective(unit, row.StaffId, day, row.Status) : null;
                unit.Attendance.FinaliseStaffDay(row.Id, shown?.Status ?? row.Status, shown?.Source ?? row.Source, user.Id, clock.UtcNow);
            }

            unit.History.Add(user, new HistoryEntry(
                "FINALISE", "staff_attendance", null,
                NewValues: new { day = AttendanceRules.Text(day), finalised = rows.Count }));
            unit.Commit();
            return Result.Success(rows.Count);
        }));
    }
}
