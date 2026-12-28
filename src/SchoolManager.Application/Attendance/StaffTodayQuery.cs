using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Application.Attendance;

/// <summary>One line of "Staff today". <paramref name="Shift"/> is such as "8:00 AM - 2:00 PM", or null when there is no shift.</summary>
public sealed record StaffTodayRow(long StaffId, string Name, string? Shift, TimeOnly? In, TimeOnly? Out, TodayStatus Status, string? Note);

/// <summary>What the line about the machine says (TASK-085).</summary>
/// <param name="HasMachine">False for a school with no machine on the direct link: there is no line, and the card uses hand marks and imported punches only.</param>
/// <param name="Fresh">False when the machine was not read today, not read for more than 3 check intervals, or its last read failed.</param>
/// <param name="LastRead">The oldest last good read of the machines on the link, or null if none was ever read.</param>
public sealed record TodayMachine(bool HasMachine, bool Fresh, DateTime? LastRead);

/// <summary>
/// "Staff today" for Home and for the Today tab of UI-27. The counts of Absent and Not arrived yet are null while the machine is not fresh,
/// because nobody can say who has not punched.
/// </summary>
public sealed record StaffToday(
    DateTime Now, IReadOnlyList<StaffTodayRow> Rows, int Present, int Late, int OnLeave, int? NotArrived, int? Absent, TodayMachine Machine,
    StaffTodayOrder Order)
{
    /// <summary>The rows with this status, or all of them. Already in the order of the setting.</summary>
    public IReadOnlyList<StaffTodayRow> Filter(TodayStatus? status) => status is null ? Rows : [.. Rows.Where(row => row.Status == status)];
}

/// <summary>
/// A live, read-only view of today (TASK-085, DEC-124). It never writes a stored day: the day is worked out and made final by
/// RULE-33 afterwards. A person is judged by <see cref="StaffTodayRules"/> in the order of RULE-33.
/// </summary>
public sealed class ReadStaffTodayAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => MachineLinkRules.ViewPermission;

    public async Task<Result<StaffToday>> RunAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<StaffToday>(user, Permission);

        return !allowed.IsSuccess ? allowed : await Task.Run(() => data.Run(unit => Result.Success(Read(unit))));
    }

    private StaffToday Read(IUnitOfWork unit)
    {
        var local = clock.UtcNow.ToLocalTime().DateTime;
        var today = clock.Today;
        var now = TimeOnly.FromDateTime(local);
        var firstValid = unit.Settings.Get(Settings.FirstValidDate);
        var cutoff = unit.Settings.Get(Settings.FirstPunchCutoffMinutes);
        var order = unit.Settings.Get(Settings.HomeStaffTodayOrder);
        var calendarOff = unit.Settings.Get(Settings.WeeklyOffDays);
        var shifts = unit.Attendance.StaffShifts();
        var punches = unit.Attendance.StaffPunches(today, today)
            .Where(punch => !BadDates.IsBad(punch.Day, punch.Time, firstValid, local))
            .ToLookup(punch => punch.StaffId, punch => punch.Time);
        var holidays = unit.Attendance.StaffHolidays(today, today);
        var leaves = unit.Attendance.Leaves(null).Where(leave => !leave.IsCancelled).ToLookup(leave => leave.StaffId);
        var marked = unit.Attendance.StaffDays(today, today).Where(day => day.Source == DaySource.Manual).ToDictionary(day => day.StaffId);
        var rows = new List<StaffTodayRow>();

        var machine = MachineOf(unit, local);
        var fresh = machine is not { HasMachine: true, Fresh: false };

        foreach (var person in unit.Staff.List())
        {
            // Not at the school today: after they left and until they came back, and before they joined (DEC-112, DEC-119).
            var away = unit.Attendance.AwayRanges(person.Id);

            if ((person.LeftOn is { } left && today > left) || away.Any(range => today >= range.From && today <= range.To)
                || (away.Count == 0 && today < person.Details.JoinedOn))
            {
                continue;
            }

            var leave = leaves[person.Id].FirstOrDefault(one => one.From <= today && one.To >= today);
            var hasMark = marked.TryGetValue(person.Id, out var hand);
            var facts = WorkOutDaysAction.FactsOf(
                unit, person.Id, today, calendarOff, holidays, leave, [.. punches[person.Id]], hasMark ? hand!.Status : null, cutoff) with
            {
                ByPrincipal = hasMark && hand!.ByPrincipal,
            };

            if (StaffTodayRules.WorkOut(facts, now) is not { } result)
            {
                continue;
            }

            // Without a punch and without a hand mark, "not arrived" and "absent" are guesses while the machine is not read in time.
            if (!fresh && result.Status is TodayStatus.NotArrivedYet or TodayStatus.Absent && result.In is null && !hasMark)
            {
                result = result with { Status = TodayStatus.NotKnown };
            }

            var shift = facts.Shift;
            rows.Add(new StaffTodayRow(
                person.Id, person.Details.FullName, shift is null ? null : $"{Clock(shift.Start)} - {Clock(shift.End)}", result.In, result.Out, result.Status,
                result.Note));
        }

        var count = (TodayStatus status) => rows.Count(row => row.Status == status);

        return new StaffToday(
            local, Sorted(rows, order), count(TodayStatus.Present), count(TodayStatus.Late), count(TodayStatus.OnLeave),
            fresh ? count(TodayStatus.NotArrivedYet) : null, fresh ? count(TodayStatus.Absent) : null, machine, order);
    }

    // On the direct link, every machine must have been read today, not longer than 3 check intervals ago, and without a failed read since.
    private static TodayMachine MachineOf(IUnitOfWork unit, DateTime local)
    {
        var links = unit.Attendance.MachineLinks().Where(link => link.LinkOn).ToList();

        if (links.Count == 0)
        {
            return new TodayMachine(false, true, null);
        }

        var reads = links.Select(link => link.LastReadOkAt?.ToLocalTime().DateTime).ToList();
        var fresh = links.Zip(reads).All(pair => pair.Second is { } at && at.Date == local.Date
            && local - at <= TimeSpan.FromMinutes(3 * pair.First.CheckMinutes) && pair.First.FailedReads == 0);

        return new TodayMachine(true, fresh, reads.All(at => at is not null) ? reads.Min() : null);
    }

    private static IReadOnlyList<StaffTodayRow> Sorted(List<StaffTodayRow> rows, StaffTodayOrder order) => order switch
    {
        StaffTodayOrder.ByName => [.. rows.OrderBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)],

        // Those who came first, then those who did not come.
        StaffTodayOrder.ByInTime => [.. rows.OrderBy(row => row.In is null).ThenBy(row => row.In).ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)],

        // Absent, Late, Not arrived yet, On leave, Present, and off today last.
        _ => [.. rows.OrderBy(row => Rank(row.Status)).ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase)],
    };

    private static int Rank(TodayStatus status) => status switch
    {
        TodayStatus.Absent => 0,
        TodayStatus.Late => 1,
        TodayStatus.NotArrivedYet => 2,
        TodayStatus.NotKnown => 3,
        TodayStatus.OnLeave => 4,
        TodayStatus.Present => 5,
        _ => 6,
    };

    private static string Clock(TimeOnly time) => time.ToString("h:mm tt", CultureInfo.InvariantCulture);
}

/// <summary>Only the Principal changes the order of the staff on Home (TASK-085). It changes no stored day.</summary>
public sealed class SaveStaffTodayOrderAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.Settings, Verb.Edit);

    public async Task<Result<StaffTodayOrder>> ReadAsync(CurrentUser user)
    {
        var allowed = AttendanceRules.Allowed<StaffTodayOrder>(user, new Permission(Area.StaffAttendance, Verb.View));

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(unit.Settings.Get(Settings.HomeStaffTodayOrder))));
    }

    public async Task<Result> RunAsync(CurrentUser user, StaffTodayOrder order)
    {
        var allowed = SettingsAccess.Check(user, Permission, Settings.HomeStaffTodayOrder.Owner);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => SettingChange.Run(
                data, change => change.Change(Settings.HomeStaffTodayOrder, order, "Choose how the staff are put on Home."), user));
    }
}
