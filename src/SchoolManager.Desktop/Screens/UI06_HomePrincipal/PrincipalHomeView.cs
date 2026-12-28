using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI06_HomePrincipal;

/// <summary>
/// UI-06. "Needs you" lists what exists by now: backups, classes without attendance today, cash gaps, days
/// whose cash was not counted, and the steps of setup that were skipped.
/// </summary>
public sealed class PrincipalHomeView : HomeView
{
    public const string OldBackup = "There is no backup from the last 2 days.";
    public const string FailedBackup = "The last backup did not work.";
    public const string AllMarked = "Attendance is marked in every class today.";

    public const string AttendanceUnread = "Today's attendance could not be read.";

    public const string Nothing = "Nothing needs you now.";

    private readonly Func<Task<Result<MoneyHome>>> _read;
    private readonly Func<Task<BackupStatus?>> _backup;
    private readonly Func<Task<Result<AttendanceToday>>>? _attendance;
    private readonly Func<Task<Result<IReadOnlyList<string>>>>? _linkAlerts;

    /// <param name="finishSetup">The card of the skipped steps, or null.</param>
    public PrincipalHomeView(
        string name, IClock clock, Func<Task<Result<MoneyHome>>> read, Func<Task<BackupStatus?>> backup,
        FrameworkElement? finishSetup = null, Func<Task<Result<AttendanceToday>>>? attendance = null,
        Func<Task<Result<IReadOnlyList<string>>>>? linkAlerts = null)
        : base(name, clock)
    {
        _linkAlerts = linkAlerts;
        _read = read;
        _backup = backup;
        _attendance = attendance;

        if (finishSetup is not null)
        {
            finishSetup.Margin = new Thickness(0, 0, 0, 12);
            Page.Children.Insert(1, finishSetup);
        }
    }

    protected override async Task<string?> ShowNumbersAsync(Panel into)
    {
        ArgumentNullException.ThrowIfNull(into);
        var read = await _read();

        if (!read.IsSuccess)
        {
            return read.Error!.Message;
        }

        var home = read.Value;
        var status = await _backup();
        var numbers = new WrapPanel();
        var attendance = _attendance is null ? null : await _attendance();
        numbers.Children.Add(Number("Collected today", IndianFormat.Rupees(home.Collected), HomeAsk.CollectedToday));
        numbers.Children.Add(Number("Collected this month", IndianFormat.Rupees(home.Month), HomeAsk.CollectedMonth));

        if (attendance is { IsSuccess: true, Value: { Closed: null, MarkedToday: > 0 } marked })
        {
            numbers.Children.Add(Number(
                "Students present today",
                $"{IndianFormat.Count(marked.PresentToday)} of {IndianFormat.Count(marked.MarkedToday)}",
                HomeAsk.MarkAttendance));
        }

        into.Children.Add(numbers);
        into.Children.Add(FormParts.Card("Collected in the last 14 days", new DayBars(home.Days)));

        var needs = new StackPanel();

        if (status is { Failed: true } or { Old: true })
        {
            needs.Children.Add(FormParts.Text(status.Failed ? FailedBackup : OldBackup, below: 8));
            var open = FormParts.Button("Open backups", "SecondButton", () => Ask(HomeAsk.Backup));
            open.Name = "HomeBackup";
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 0, 0, 12);
            needs.Children.Add(open);
        }

        if (attendance is { IsSuccess: false })
        {
            needs.Children.Add(FormParts.Text(AttendanceUnread, below: 8));
        }
        else if (attendance is { Value: { Closed: null } today })
        {
            if (today.NotMarked.Count > 0)
            {
                needs.Children.Add(FormParts.Text(
                    today.NotMarked.Count == 1 ? "Attendance is not marked in 1 class today." : $"Attendance is not marked in {IndianFormat.Count(today.NotMarked.Count)} classes today.",
                    below: 8));
                var mark = FormParts.Button("Mark attendance", "SecondButton", () => Ask(HomeAsk.MarkAttendance, today.NotMarked[0]));
                mark.Name = "HomeMarkAttendance";
                mark.HorizontalAlignment = HorizontalAlignment.Left;
                mark.Margin = new Thickness(0, 0, 0, 12);
                needs.Children.Add(mark);
            }
            else if (today.Sections > 0)
            {
                needs.Children.Add(FormParts.Text(AllMarked, below: 8));
            }
        }

        // A machine on the timer that has not answered for 3 reads in a row (TASK-078).
        if (_linkAlerts is not null && await _linkAlerts() is { IsSuccess: true } alerts)
        {
            foreach (var alert in alerts.Value)
            {
                var line = FormParts.Text(alert, below: 8);
                line.Name = "HomeMachineAlert";
                needs.Children.Add(line);
            }
        }

        AddCashDays(needs, home.CashDays, flag => flag.Gap is { } gap
            ? $"The cash count of {IndianFormat.Date(flag.Day)} was {CountCashRules.Gap(gap)}."
            : NotCounted(flag));

        if (needs.Children.Count == 0)
        {
            needs.Children.Add(FormParts.Text(Nothing));
        }

        var card = FormParts.Card("Needs you", needs);
        card.Margin = new Thickness(0, 12, 0, 0);
        into.Children.Add(card);
        return null;
    }
}
