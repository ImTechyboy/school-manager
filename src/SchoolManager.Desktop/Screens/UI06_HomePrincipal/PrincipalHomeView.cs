using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Desktop.Common;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Desktop.Screens.UI06_HomePrincipal;

/// <summary>
/// UI-06. Attendance comes in Stage 2, and cash gaps with the cash count (DEC-95). "Needs you" lists only
/// what exists by now: backups, and the steps of setup that were skipped.
/// </summary>
public sealed class PrincipalHomeView : HomeView
{
    public const string OldBackup = "There is no backup from the last 2 days.";
    public const string FailedBackup = "The last backup did not work.";
    public const string Nothing = "Nothing needs you now.";

    private readonly Func<Task<Result<MoneyHome>>> _read;
    private readonly Func<Task<BackupStatus?>> _backup;

    /// <param name="finishSetup">The card of the skipped steps, or null.</param>
    public PrincipalHomeView(
        string name, IClock clock, Func<Task<Result<MoneyHome>>> read, Func<Task<BackupStatus?>> backup,
        FrameworkElement? finishSetup = null)
        : base(name, clock)
    {
        _read = read;
        _backup = backup;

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
            needs.Children.Add(open);
        }
        else
        {
            needs.Children.Add(FormParts.Text(Nothing));
        }

        var card = FormParts.Card("Needs you", needs);
        card.Margin = new Thickness(0, 12, 0, 0);
        into.Children.Add(card);
        return null;
    }
}
