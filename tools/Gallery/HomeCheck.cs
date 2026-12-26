using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI05_HomeAccountant;
using SchoolManager.Desktop.Screens.UI06_HomePrincipal;
using SchoolManager.Desktop.Screens.UI08_HomeOffice;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>UI-05, UI-06 and UI-08 on made-up numbers. The numbers themselves are checked in ReportTests.</summary>
internal static class HomeCheck
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    internal static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            var dark = theme == AppTheme.Dark;
            problems.AddRange(Look(themes, Role.Accountant, Accountant(Ok(Money())), dark, folder, $"home-accountant-{theme}"));
            problems.AddRange(Look(themes, Role.Principal, Principal(Ok(Money()), old: true), dark, folder, $"home-principal-{theme}"));
            problems.AddRange(Look(themes, Role.AdmissionClerk, Office(), dark, folder, $"home-clerk-{theme}"));
        }

        problems.AddRange(Asks(themes));
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, Role role, HomeView view, bool dark, string folder, string name)
    {
        var window = Open(themes, role, view, dark);
        var problems = GalleryCheck.Cut(view).Select(problem => $"{name}: {problem}").ToList();
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
        return problems;
    }

    // Each button and number asks for its own list.
    private static IEnumerable<string> Asks(ThemeService themes)
    {
        var view = Accountant(Ok(Money()));
        var window = Open(themes, Role.Accountant, view, dark: false);
        var asked = new List<HomeAsk>();
        view.Asked += (_, what) => asked.Add(what);

        foreach (var button in new[]
        {
            "HomeCollectFee", "HomeUnpaidFees", "HomeAddExpense", "NumberCollectedToday", "NumberChequesWaiting",
            "NumberUnpaidFees", "HomeReceipts",
        })
        {
            ShellCheck.Click(Part<Button>(view, button));
        }

        ShellCheck.Pump();

        if (string.Join(' ', asked) != "CollectFee UnpaidFees AddExpense CollectedToday ChequesWaiting UnpaidFees Receipts")
        {
            yield return $"The accountant's Home asks for {string.Join(' ', asked)}";
        }

        window.Close();

        // A read that failed can be tried again, and the keyboard stays on the page (BUG-194).
        var busy = Result.Failure<MoneyHome>(new AppError(AppErrorKind.Outside, "The data is busy."));

        foreach (var (second, expected) in new[] { (Ok(Money()), "NumberCollectedToday"), (busy, "TryAgain") })
        {
            var reads = 0;
            var tried = new AccountantHomeView("Anita", new Morning(), () => Task.FromResult(reads++ == 0 ? busy : second));
            window = Open(themes, Role.Accountant, tried, dark: false);
            var again = Part<Button>(tried, "TryAgain");
            again.Focus();
            ShellCheck.Click(again);
            SettingsCheck.Until(() => tried.IsReady && reads == 2);
            window.UpdateLayout();
            ShellCheck.Pump();

            if (FocusManager.GetFocusedElement(window) is not Button { Name: var name } || name != expected)
            {
                yield return $"After Try again the keyboard is not on {expected}: {FocusManager.GetFocusedElement(window)}";
            }

            window.Close();
        }
    }

    private static ShellWindow Open(ThemeService themes, Role role, HomeView view, bool dark)
    {
        var window = ShellCheck.Open(themes, role, 1366, 720, dark, at => at == PageId.Home ? view : null);
        SettingsCheck.Until(() => view.IsReady);
        window.UpdateLayout();
        ShellCheck.Pump();
        return window;
    }

    private static T Part<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static Result<MoneyHome> Ok(MoneyHome home) => Result.Success(home);

    private static AccountantHomeView Accountant(Result<MoneyHome> read) => new("Anita", new Morning(), () => Task.FromResult(read));

    private static PrincipalHomeView Principal(Result<MoneyHome> read, bool old) => new(
        "Meera", new Morning(), () => Task.FromResult(read),
        () => Task.FromResult<BackupStatus?>(new BackupStatus(true, null, old, false, false)));

    private static OfficeHomeView Office() => new("Cara", new Morning(), () => Task.FromResult(
        Result.Success<IReadOnlyList<StudentMove>>(
        [
            .. Enumerable.Range(1, ReadAdmissionsHomeAction.Shown).Select(at => new StudentMove(
                Today.AddDays(-at), $"A-{100 + at}", $"Student {at}", null, "Class 1 A", "Parent", "98765 43210", false, null)),
        ])));

    private static MoneyHome Money()
    {
        var rupees = Domain.Amounts.Money.FromRupees;
        return new(
            Today, rupees(48_250), rupees(9_86_400),
            [.. Enumerable.Range(0, ReadMoneyHomeAction.DaysShown).Select(at => new DayMoney(Today.AddDays(at - 13), rupees((at * 7919) % 50_000)))],
            3, rupees(12_600), rupees(2_16_400),
            [
                new(1, "2026-27/0042", Today, "Asha Rao", "Class 1 A", rupees(1_500), PaymentMode.Cash, ReceiptStatus.Valid, "Anita", Domain.Amounts.Money.Zero, MadeAt: new Morning().UtcNow),
                new(2, "2026-27/0041", Today, "Ravi Kumar", "Class 10 B", rupees(12_600), PaymentMode.Cheque, ReceiptStatus.Pending, "Anita", Domain.Amounts.Money.Zero, MadeAt: new Morning().UtcNow),
            ]);
    }

    private sealed class Morning : IClock
    {
        public DateTimeOffset UtcNow => new(new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Local));

        public DateOnly Today => HomeCheck.Today;
    }
}
