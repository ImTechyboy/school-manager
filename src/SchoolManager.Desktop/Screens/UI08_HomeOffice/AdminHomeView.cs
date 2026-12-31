using SchoolManager.Domain.Amounts;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Shell;

namespace SchoolManager.Desktop.Screens.UI08_HomeOffice;

/// <summary>
/// UI-08 for the admin (Issue 256, DEC-157): a plain page with no money. Buttons only for the pages that the menu
/// shows this admin, the state of the backups, and the last changes in the history, in words and without values.
/// </summary>
public sealed class AdminHomeView : HomeView, IFitsNarrow
{
    public const string NoBackup = "No backup has been made yet.";
    public const string FailedBackup = "The last backup did not work.";
    public const string OldBackup = "There is no backup from the last 2 days.";
    public const string PracticeBackup = "Practice data is not backed up. Backups are made only of the school's real data.";
    public const string BackupUnread = "The state of the backups could not be read.";
    public const string NoChanges = "Nothing has been changed yet.";
    public const string ChangesUnread = "The last changes could not be read.";

    /// <summary>The Home wraps and gives up room like the other pages (DEC-155), so it fits half a screen.</summary>
    public bool FitsNarrow => true;

    /// <summary>The changes that are listed.</summary>
    public const int Shown = 10;

    private readonly bool _practice;
    private readonly bool _mayOpenBackup;
    private readonly Func<Task<BackupStatus?>>? _backup;
    private readonly Func<Task<Result<HistoryPage>>>? _changes;

    /// <param name="pages">The pages of this admin's menu. Only some of them get a button here.</param>
    /// <param name="backup">Null where there are no backups to read.</param>
    /// <param name="changes">Null if this admin may not open the history. The block is left out then.</param>
    public AdminHomeView(
        string name, IClock clock, IReadOnlyList<PageId> pages, bool practice,
        Func<Task<BackupStatus?>>? backup, Func<Task<Result<HistoryPage>>>? changes)
        : base(name, clock)
    {
        ArgumentNullException.ThrowIfNull(pages);
        _practice = practice;
        _backup = backup;
        _changes = changes;
        _mayOpenBackup = pages.Contains(PageId.Backup);
        Page.Children.Insert(1, FormParts.Text(IndianFormat.Date(DateOnly.FromDateTime(clock.UtcNow.ToLocalTime().DateTime)), below: 8));
        var main = true;

        foreach (var (page, title, ask) in Pages)
        {
            if (pages.Contains(page))
            {
                AddButton(title, ask, main);
                main = false;
            }
        }
    }

    // Money is not on this page, so Fees, the daily book and Reports have no button. Backup has its own block.
    private static readonly (PageId Page, string Title, HomeAsk Ask)[] Pages =
    [
        (PageId.Students, "Students", HomeAsk.OpenStudents),
        (PageId.Staff, "Staff", HomeAsk.OpenStaff),
        (PageId.Certificates, "Certificates", HomeAsk.OpenCertificates),
        (PageId.Exams, "Exams", HomeAsk.OpenExams),
        (PageId.Settings, "Settings", HomeAsk.OpenSettings),
    ];

    protected override async Task<string?> ShowNumbersAsync(Panel into)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (_mayOpenBackup)
        {
            into.Children.Add(await BackupCard());
        }

        if (_changes is not null)
        {
            into.Children.Add(await ChangesCard());
        }

        return null;
    }

    private async Task<UIElement> BackupCard()
    {
        var words = new StackPanel();

        if (_practice)
        {
            words.Children.Add(FormParts.Text(PracticeBackup, below: 8));
        }
        else
        {
            var status = _backup is null ? null : await _backup();

            words.Children.Add(FormParts.Text(
                status is null ? BackupUnread
                : status.Failed ? (status.LastBackupAt is { } good ? $"{FailedBackup} The last good one was made {FormParts.Moment(good)}." : FailedBackup)
                : status.LastBackupAt is not { } last ? NoBackup
                : status.Old ? $"{OldBackup} The last one was made {FormParts.Moment(last)}."
                : $"The last backup was made {FormParts.Moment(last)}.",
                below: 8));
        }

        var open = FormParts.Button("Open backups", "SecondButton", () => Ask(HomeAsk.Backup));
        open.Name = "HomeBackup";
        open.HorizontalAlignment = HorizontalAlignment.Left;
        words.Children.Add(open);
        return FormParts.Card("Backups", words);
    }

    private async Task<UIElement> ChangesCard()
    {
        var read = await _changes!();

        if (!read.IsSuccess)
        {
            return FormParts.Card("Last changes", FormParts.Text(ChangesUnread));
        }

        // The kind of change in words. The values, about whom it was and the reason stay in the history.
        return FormParts.Card(
            "Last changes",
            read.Value.Lines.Count == 0
                ? FormParts.Text(NoChanges)
                : Wrapping(
                    Table(
                        ["When", "User", "What"],
                        read.Value.Lines.Take(Shown).Select(line => (IReadOnlyList<string>)[FormParts.Moment(line.At), line.User, line.What])),
                    1, 2));
    }
}
