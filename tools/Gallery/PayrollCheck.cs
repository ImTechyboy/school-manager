using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI37_Staff;
using SchoolManager.Desktop.Screens.UI39_Payroll;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Payroll;
using DomainPart = SchoolManager.Domain.Payroll.SalaryPart;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-076: UI-39 Payroll and the Payslips tab of UI-37, on made-up pay. Writes 2 pictures.</summary>
internal static class PayrollCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(Steps(themes, folder));
        problems.AddRange(AccountantCannotFinalise(themes));
        problems.AddRange(PayslipsTab(themes));
        problems.AddRange(HalfWidth(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // A person has days that are not final: the run does not start, and the page says who. Then it goes through its steps.
    private static IEnumerable<string> Steps(ThemeService themes, string folder)
    {
        var books = new Books { Blocked = true };
        var (window, page) = Open(themes, books, Role.Principal);

        if (page.PrepareButton.IsEnabled)
        {
            yield return "Payroll: Prepare is on while a day is not final";
        }

        var words = Words(page);

        if (!words.Any(text => text.Contains("not finalised", StringComparison.Ordinal)))
        {
            yield return "Payroll: the page does not say that days are not finalised";
        }

        var link = GalleryCheck.Elements(page.BlockedPanel).OfType<Button>().SingleOrDefault();

        if (link is null || !(link.Content as string ?? string.Empty).Contains("Bina Shah", StringComparison.Ordinal))
        {
            yield return "Payroll: the person with days not final is not named in a link";
        }
        else
        {
            DateOnly? asked = null;
            page.AttendanceRequested += (_, day) => asked = day;
            link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            if (asked != new DateOnly(2027, 2, 5))
            {
                yield return "Payroll: the link does not open the first day that is not final";
            }
        }

        books.Blocked = false;
        _ = page.LoadAsync();
        Until(() => page.PrepareButton.IsEnabled);
        Pump(window);

        if (!page.PrepareButton.IsEnabled)
        {
            yield return "Payroll: Prepare is off though every day is final";
        }

        Click(window, page.PrepareButton);
        Until(() => page.View?.Status == RunStatus.Draft);
        Pump(window);

        if (page.Table.Items.Count != 2 || !page.FinaliseButton.IsVisible)
        {
            yield return $"Payroll: after Prepare the table has {page.Table.Items.Count} rows and Make run final is {(page.FinaliseButton.IsVisible ? "shown" : "hidden")}";
        }

        page.Table.SelectedIndex = 0;
        Pump(window);

        if (page.LinesTable.Items.Count < 1)
        {
            yield return "Payroll: a chosen payslip does not show its lines";
        }

        page.LineNameBox.Text = "February pay was short";
        page.LineAmountBox.Text = "500";
        Click(window, page.AddLineButton);
        Until(() => books.Lines > 0);
        Pump(window);

        page.AskToFinalise = () => true;
        Click(window, page.FinaliseButton);
        Until(() => page.View?.Status == RunStatus.Final);
        Pump(window);

        if (page.PrepareButton.IsVisible || page.FinaliseButton.IsVisible || !page.PrintButton.IsVisible || !page.PayButton.IsVisible)
        {
            yield return "Payroll: a final run still offers Prepare or Make final, or does not offer Print and Mark paid";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "payroll-final.png"));
        page.Table.SelectedIndex = 0;
        Pump(window);
        Click(window, page.PayButton);
        Until(() => books.Paid > 0);

        // The message comes after the list is read again, which is after the books have the payment (Issue 180).
        Until(() => page.Done.Text.Length > 0);
        Pump(window);

        if (page.Done.Text.Length == 0)
        {
            yield return "Payroll: marking a payslip as paid says nothing";
        }

        Click(window, page.PrintButton);
        Until(() => page.PrintDrawer.IsOpen && page.PrintNowButton.IsEnabled);

        if (!page.PrintDrawer.IsOpen)
        {
            yield return "Payroll: Print payslips does not open the printer drawer";
        }

        window.Close();
    }

    // The accountant prepares but the principal makes it final.
    private static IEnumerable<string> AccountantCannotFinalise(ThemeService themes)
    {
        var (window, page) = Open(themes, new Books { Status = RunStatus.Draft }, Role.Accountant);

        if (page.FinaliseButton.IsVisible || page.View?.MayFinalise == true)
        {
            yield return "Payroll: the accountant is offered Make run final";
        }

        if (!page.PrepareButton.IsVisible)
        {
            yield return "Payroll: the accountant is not offered Work out again";
        }

        window.Close();
    }

    // The Payslips tab is in the drawer of a staff member, for a role that may see salaries.
    private static IEnumerable<string> PayslipsTab(ThemeService themes)
    {
        var books = new Books { Status = RunStatus.Final };
        var tab = new PayslipsTab(books, new CurrentUser(2, "Test user", Role.Principal));
        var window = new Window { Content = tab, Width = 500, Height = 400 };
        window.Show();
        _ = tab.ShowAsync(1);
        Until(() => tab.Table.Items.Count > 0);
        Pump(window);

        if (tab.Table.Items.Count != 1)
        {
            yield return $"Payslips tab: {tab.Table.Items.Count} rows for one payslip";
        }

        window.Close();
        var none = new PayslipsTab(new Books(), new CurrentUser(2, "Test user", Role.Principal));
        _ = none.ShowAsync(1);

        if (!WaitFor(() => none.Empty.Visibility == Visibility.Visible))
        {
            yield return "Payslips tab: no words for a person with no payslip";
        }

        if (new PayslipsTab(books, new CurrentUser(3, "Test user", Role.Admin)).MayView)
        {
            yield return "Payslips tab: an admin may view salaries";
        }
    }

    // Issue 253 (DEC-155): Payroll in a window of half a screen and in the smallest one, with a person whose days are not final, with the
    // prepared run, with a payslip chosen, and with the final run. No sideways scroll bar, nothing past the right edge, nothing cut, no
    // dots, no word broken over two lines, and the net pay and the paid state stay in the table.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var books = new Books { Blocked = true };
            var (window, page) = Open(themes, books, Role.Principal, width, height);

            IEnumerable<string> Look(string state)
            {
                var where = $"Payroll, {state}, at {width} wide";

                foreach (var problem in HalfWidthProbe.Problems(window, page, where))
                {
                    yield return problem;
                }

                foreach (var problem in StaffCheck.BrokenWords(page, where))
                {
                    yield return problem;
                }

                if (page.Table.IsVisible && page.Table.Items.Count > 0)
                {
                    foreach (var heading in new[] { "Name", "Net pay", "Paid" })
                    {
                        if (!page.Table.Columns.Any(column => Equals(column.Header, heading) && column.Visibility == Visibility.Visible))
                        {
                            yield return $"{where}: the column {heading} is not shown";
                        }
                    }
                }
            }

            foreach (var problem in Look("days not final"))
            {
                yield return problem;
            }

            books.Blocked = false;
            _ = page.LoadAsync();
            Until(() => page.PrepareButton.IsEnabled);
            Pump(window);
            Click(window, page.PrepareButton);
            Until(() => page.View?.Status == RunStatus.Draft);
            Pump(window);

            foreach (var problem in Look("the prepared run"))
            {
                yield return problem;
            }

            foreach (var problem in FitsInOneLayout(window, page, $"Payroll, the prepared run, at {width} wide"))
            {
                yield return problem;
            }

            foreach (var problem in FitsAfterBeingHidden(window, page, $"Payroll, the prepared run, at {width} wide"))
            {
                yield return problem;
            }

            page.Table.SelectedIndex = 0;
            Pump(window);
            page.LineNameBox.Text = "February pay was short, a correction of an earlier month";
            page.LineAmountBox.Text = "500";
            Click(window, page.AddLineButton);
            Until(() => books.Lines > 0);
            Pump(window);

            foreach (var problem in Look("a payslip chosen"))
            {
                yield return problem;
            }

            page.AskToFinalise = () => true;
            Click(window, page.FinaliseButton);
            Until(() => page.View?.Status == RunStatus.Final);
            page.Table.SelectedIndex = 0;
            Pump(window);

            foreach (var problem in Look("the final run"))
            {
                yield return problem;
            }

            window.Close();
        }
    }

    // The table gets narrower while it is open: the spare columns are hidden in the ONE layout that is done (ListTable fits them in the layout
    // pass, before the grid is drawn). Before that, the grid was drawn with all seven columns and was not drawn again when four were hidden, so
    // "Net pay" and "Paid" stayed past the edge ("Net pay ends at 569 of 478"). The words of the headings and of the rows must end inside the table.
    private static IEnumerable<string> FitsInOneLayout(ShellWindow window, PayrollPage page, string where)
    {
        var table = page.Table;
        var own = table.ActualWidth;

        // The table is made as narrow as it can be while the columns that stay still fit: every spare column is then to go, in this layout.
        var stay = table.Columns.Where(column => !table.Spare.Contains(column)).Sum(column => column.MinWidth);
        var narrow = Math.Ceiling(stay) + 40;
        var room = narrow - 30;

        if (own < narrow + 20)
        {
            yield break;
        }

        table.Width = narrow;
        window.UpdateLayout();
        var need = table.Columns.Where(column => column.Visibility == Visibility.Visible).Sum(column => column.MinWidth);

        if (need > room + 0.5)
        {
            yield return $"{where}: after one layout the table of {narrow:0} wide still has columns that need {need:0}";
        }

        Pump(window);

        foreach (var word in GalleryCheck.Elements(table).OfType<TextBlock>()
            .Where(one => one.IsVisible && one.ActualWidth > 0 && one.Text.Length > 0)
            .Select(one => (Text: one.Text, Edge: one.TranslatePoint(new Point(one.ActualWidth, 0), table).X))
            .Where(one => one.Edge > table.ActualWidth + 0.5)
            .Take(4))
        {
            yield return $"{where}: in the table of {table.ActualWidth:0} wide the word {word.Text} ends at {word.Edge:0}";
        }

        table.ClearValue(FrameworkElement.WidthProperty);
        Pump(window);
    }

    // A table that has no width for a moment (its own width is 0) and is then made narrow before the second fit of its size change has run must still
    // hide its spare columns in that one layout (BUG-815). The old code kept 0 as the width the columns were fitted to, and a table that is made
    // narrower than 0 never happens, so the narrow table was never fitted and showed all its columns. Hiding the table does not do this: the size
    // it had stays in WPF, so here the table is given the width 0, which is a size change. The check is red with that old code and green with this.
    private static IEnumerable<string> FitsAfterBeingHidden(ShellWindow window, PayrollPage page, string where)
    {
        var table = page.Table;
        var stay = table.Columns.Where(column => !table.Spare.Contains(column)).Sum(column => column.MinWidth);
        var narrow = Math.Ceiling(stay) + 40;

        if (table.ActualWidth < narrow + 20)
        {
            yield break;
        }

        // No width: the second fit runs with a width of 0 (pumped here), which the old code took for the width the columns were fitted to.
        table.Width = 0;
        window.UpdateLayout();
        Pump(window);

        // The table is wide again, with all its columns as they are in a wide table, and its next fit is still waiting (not pumped).
        foreach (var column in table.Spare)
        {
            column.Visibility = Visibility.Visible;
        }

        table.ClearValue(FrameworkElement.WidthProperty);
        window.UpdateLayout();
        table.Width = narrow;
        window.UpdateLayout();
        var need = table.Columns.Where(column => column.Visibility == Visibility.Visible).Sum(column => column.MinWidth);

        if (need > narrow - 30 + 0.5)
        {
            yield return $"{where}: the table that had no width and is then {narrow:0} wide still has columns that need {need:0}";
        }

        table.ClearValue(FrameworkElement.WidthProperty);
        Pump(window);
    }

    private static (ShellWindow Window, PayrollPage Page) Open(ThemeService themes, Books books, Role role, int width = 1366, int height = 900)
    {
        var user = new CurrentUser(2, "Test user", role);
        var page = new PayrollPage(new PayrollParts(books, books, books, books), user);
        var office = new StaffCheck.Office();
        var shown = new StaffPayrollPage(new StaffPage(office, office, user), page);
        var window = ShellCheck.Open(themes, role, width, height, false, at => at == PageId.Staff ? shown : null);
        window.AskToLeave = () => true;
        window.Go(PageId.Staff);
        Pump(window);
        shown.Choice.SelectedIndex = 1;
        Pump(window);
        _ = page.LoadAsync();
        Until(() => page.View is not null);
        Pump(window);
        return (window, page);
    }

    private static bool WaitFor(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
        {
            ShellCheck.Pump();
            Thread.Sleep(20);
        }

        return done();
    }

    private static void Click(Window window, Button button)
    {
        Pump(window);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Pump(window);
    }

    private static void Pump(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static void Until(
        Func<bool> done, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(done))] string what = "",
        [System.Runtime.CompilerServices.CallerFilePath] string file = "", [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) =>
        SettingsCheck.Until(done, what, file, line);

    private static List<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    /// <summary>February 2027 for two people, in memory. The clock says 10 March.</summary>
    private sealed class Books : IPayrollStore, IPayslipPaper, IPcSettings, IClock
    {
        private readonly List<PayslipRow> _slips = [];
        private long _next = 100;

        public bool Blocked { get; set; }

        public RunStatus Status { get; set; }

        public int Lines { get; private set; }

        public int Paid { get; private set; }

        public DateTimeOffset UtcNow => new(2027, 3, 10, 9, 0, 0, TimeSpan.Zero);

        public DateOnly Today => new(2027, 3, 10);

        private static readonly DomainPart[] Parts = [new(1, "Basic", PartKind.Earning, true, new Money(2_800_000), null, true)];

        public Result<PayrollInputs> Inputs(int year, int month)
        {
            var feb = new DateOnly(2027, 2, 1);
            var all = Enumerable.Range(0, 28).Select(feb.AddDays).ToList();
            PayslipDay Final(DateOnly day) => new(day, true, DayStatus.Present);
            PayrollPerson Person(long id, string no, string name, IEnumerable<PayslipDay> days) =>
                new(id, no, name, "Teacher", [new EmployedSpan(feb, new DateOnly(2027, 2, 28))], [.. days], Parts, []);

            return Result.Success(new PayrollInputs(
                year, month,
                [
                    Person(1, "S0001", "Asha Rao", all.Select(Final)),
                    Person(2, "S0002", "Bina Shah", all.Select(day => Blocked && day.Day is >= 5 and <= 6 ? new PayslipDay(day, false, DayStatus.Present) : Final(day))),
                ]));
        }

        public Result<PayrollView> Read(int year, int month, CurrentUser user) => Result.Success(new PayrollView(
            year, month, Status, Status == RunStatus.Final ? new DateTimeOffset(2027, 3, 5, 9, 0, 0, TimeSpan.Zero) : null,
            Status == RunStatus.Final ? "Principal" : null, [.. _slips], [], [], [], false, false));

        public Result<bool> SaveDraft(int year, int month, IReadOnlyList<PreparedPayslip> payslips, CurrentUser user)
        {
            var kept = _slips.ToDictionary(row => row.StaffId, row => row.Lines.Where(line => line.IsCorrection).ToList());
            _slips.Clear();
            _slips.AddRange(payslips.Select(one => new PayslipRow(
                _next++, one.Person.StaffId, one.Person.StaffNo, one.Person.Name, one.Person.Designation, string.Empty, one.Result.DaysInMonth,
                one.Result.PayableHalfDays, one.Result.Earnings, one.Result.Deductions, one.Result.Net, null, null, null,
                [.. one.Result.Lines.Select(line => new PayslipLine(0, line.Name, line.Kind, line.Amount, line.AdvanceId is not null, false, line.AdvanceId, line.ComponentId)), .. kept.GetValueOrDefault(one.Person.StaffId) ?? []])));
            Status = RunStatus.Draft;
            return Result.Success(true);
        }

        public Result<bool> Finalise(int year, int month, CurrentUser user)
        {
            Status = RunStatus.Final;

            for (var i = 0; i < _slips.Count; i++)
            {
                _slips[i] = _slips[i] with { Number = $"2026-27/P-{i + 1:D4}" };
            }

            return Result.Success(true);
        }

        public Result<bool> UndoPaid(long payslipId, string reason, CurrentUser user)
        {
            var at = _slips.FindIndex(row => row.Id == payslipId);
            _slips[at] = _slips[at] with { PaidOn = null, PaidMode = null };
            return Result.Success(true);
        }

        public Result<bool> MarkPaid(long payslipId, DateOnly on, PaymentMode mode, string? reference, CurrentUser user)
        {
            var at = _slips.FindIndex(row => row.Id == payslipId);
            _slips[at] = _slips[at] with { PaidOn = on, PaidMode = mode };
            Paid++;
            return Result.Success(true);
        }

        public Result<bool> AddCorrection(long payslipId, string name, PartKind kind, Money amount, CurrentUser user)
        {
            var at = _slips.FindIndex(row => row.Id == payslipId);
            _slips[at] = _slips[at] with
            {
                Earnings = _slips[at].Earnings + (kind == PartKind.Earning ? amount : Money.Zero),
                Net = _slips[at].Net + (kind == PartKind.Earning ? amount : Money.Zero),
                Lines = [.. _slips[at].Lines, new PayslipLine(900, name, kind, amount, false, true)],
            };
            Lines++;
            return Result.Success(true);
        }

        public Result<bool> RemoveCorrection(long lineId, CurrentUser user) => Result.Success(true);

        public Result<IReadOnlyList<PayslipPrint>> ForPrint(int year, int month, IReadOnlyList<long>? staffIds) =>
            Result.Success<IReadOnlyList<PayslipPrint>>([]);

        public Result<IReadOnlyList<StaffPayslipRow>> OfStaff(long staffId) => Result.Success<IReadOnlyList<StaffPayslipRow>>(
            Status == RunStatus.Final
                ? [new StaffPayslipRow(2027, 2, "2026-27/P-0001", new Money(2_800_000), Money.Zero, new Money(2_800_000), null, null, true)]
                : []);

        public Result<IReadOnlyList<SalaryRegisterRow>> Register(DateOnly from, DateOnly to) => Result.Success<IReadOnlyList<SalaryRegisterRow>>([]);

        public Result<IReadOnlyList<AdvanceReportRow>> Advances(DateOnly from, DateOnly to) => Result.Success<IReadOnlyList<AdvanceReportRow>>([]);

        public IReadOnlyList<string> Printers() => ["Office printer"];

        public TestPrint Print(IReadOnlyList<PayslipPrint> slips, string printer) => new(true, string.Empty);

        public Result SavePdf(IReadOnlyList<PayslipPrint> slips, string path) => Result.Success();

        public PcSettings Read() => new(null, ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();
    }
}
