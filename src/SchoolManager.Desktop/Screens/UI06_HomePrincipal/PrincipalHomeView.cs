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

    public const string Nothing = "Nothing needs you now.";

    private readonly Func<Task<Result<MoneyHome>>> _read;
    private readonly Func<Task<BackupStatus?>> _backup;
    private readonly Func<Task<Result<AttendanceToday>>>? _attendance;

    /// <param name="finishSetup">The card of the skipped steps, or null.</param>
    public PrincipalHomeView(
        string name, IClock clock, Func<Task<Result<MoneyHome>>> read, Func<Task<BackupStatus?>> backup,
        FrameworkElement? finishSetup = null, Func<Task<Result<AttendanceToday>>>? attendance = null)
        : base(name, clock)
    {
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
        numbers.Children.Add(Number("Collected today", IndianFormat.Rupees(home.Collected), HomeAsk.CollectedToday));
        numbers.Children.Add(Number("Collected this month", IndianFormat.Rupees(home.Month), HomeAsk.CollectedMonth));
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

        if (_attendance is not null && await _attendance() is { IsSuccess: true } today && today.Value is { Closed: null, NotMarked.Count: > 0 } waiting)
        {
            needs.Children.Add(FormParts.Text(
                waiting.NotMarked.Count == 1 ? "Attendance is not marked in 1 class today." : $"Attendance is not marked in {IndianFormat.Count(waiting.NotMarked.Count)} classes today.",
                below: 8));
            var mark = FormParts.Button("Mark attendance", "SecondButton", () => Ask(HomeAsk.MarkAttendance));
            mark.Name = "HomeMarkAttendance";
            mark.HorizontalAlignment = HorizontalAlignment.Left;
            mark.Margin = new Thickness(0, 0, 0, 12);
            needs.Children.Add(mark);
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
