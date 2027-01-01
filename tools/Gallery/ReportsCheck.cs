using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI40_Reports;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>
/// UI-40, and Excel and Print of the Students and Receipts lists, on made-up answers. The rows and totals are
/// checked in ReportTests, and the paper and the Excel file in TableReportTests.
/// </summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> Reports(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(ReportsLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(ReportsLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(ReportsLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(ReportsOfRoles(themes));
        problems.AddRange(ReportChoices(themes));
        problems.AddRange(ReportStates(themes));
        problems.AddRange(ReportExports(themes));
        problems.AddRange(LongReport(themes));
        problems.AddRange(WholeWords(themes));
        problems.AddRange(WideNumbers(themes));
        problems.AddRange(RegisterLook(themes, folder));
        problems.AddRange(StudentExports(themes, folder));
        problems.AddRange(ReceiptExports(themes));
        return problems;
    }

    // 3 pictures of the links, 3 of a report and 3 of its print drawer.
    private static IEnumerable<string> ReportsLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, width, height, theme == AppTheme.Dark);
        var name = $"reports-{theme}-{width}";
        var problems = new List<string>();
        Picture("links", mayScroll: true);
        var view = OpenReport(window, page, ReportKind.DailyCollection);
        Picture("report");
        ShellCheck.Click(page.PrintButton!);
        Until(() => view.IsReady);
        Picture("print");

        if (!InView(window, view.Export.PrintNow) || !IsOn(window, Named<ComboBox>(view, "ExportPrinter")))
        {
            problems.Add($"{name}: Print is out of view, or the printers do not have the keyboard");
        }

        window.Close();
        return problems;

        void Picture(string part, bool mayScroll = false)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut(page).Select(problem => $"{name} {part}: {problem}"));

            if (!mayScroll && ((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                problems.Add($"{name} {part}: the whole page scrolls");
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
        }
    }

    // Only the reports that work, and only those the role may export.
    private static IEnumerable<string> ReportsOfRoles(ThemeService themes)
    {
        foreach (var (role, links) in new (Role, string)[]
        {
            (Role.Principal, "DailyCollection FeeTypes UnpaidFees Discounts CancelledReceipts Refunds Cheques DailyBook Expenses ClassList Admissions Left Birthdays MonthlyRegister LowAttendance ClassResults SubjectAverages SalaryRegister Advances"),
            (Role.Accountant, "DailyCollection FeeTypes UnpaidFees CancelledReceipts Refunds Cheques DailyBook Expenses ClassList Admissions Left Birthdays SalaryRegister Advances"),
            (Role.AdmissionClerk, "ClassList Admissions Left Birthdays"),
        })
        {
            var (window, page) = OpenReports(themes, new Books(new School()), role);
            var shown = string.Join(' ', GalleryCheck.Elements(page).OfType<Button>()
                .Where(button => button.Name.StartsWith("Open", StringComparison.Ordinal)).Select(button => button.Name[4..]));

            if (shown != links)
            {
                yield return $"The {role} sees the reports {shown}";
            }

            window.Close();
        }

        if (new ReportsPage(new Books(new School()).Parts, User(Role.Teacher)).Content is not Panel { Children: [TextBlock { Text: ReportsPage.NoReports }] })
        {
            yield return "A teacher can open a report";
        }
    }

    private static IEnumerable<string> ReportChoices(ThemeService themes)
    {
        var books = new Books(new School());
        var (window, page) = OpenReports(themes, books, Role.Accountant);
        var view = OpenReport(window, page, ReportKind.FeeTypes);
        var period = Named<ComboBox>(view, "Period");
        var names = string.Join(", ", period.Items.Cast<object>());

        // UI-40: a year says which kind of year it is.
        if (names != "Today, This month, Financial year 2026-27, Financial year 2025-26, School year 2026-27, Other dates")
        {
            yield return $"The periods are {names}";
        }

        if (books.Asked != ReportPeriod.Month(Today) || Below(view).OfType<DatePicker>().Any(box => box.IsVisible))
        {
            yield return $"Collection by fee type opens with {books.Asked}";
        }

        Choose("Financial year 2026-27");

        if (view.Table?.About.Contains("Financial year 2026-27", StringComparison.Ordinal) != true
            || !SettingsCheck.Words(view).Any(words => words.Contains("Financial year 2026-27", StringComparison.Ordinal)))
        {
            yield return $"The report does not say which year it is for: {view.Table?.About}";
        }

        Choose("Other dates");
        var (from, to) = (Named<DatePicker>(view, "From"), Named<DatePicker>(view, "To"));

        if (!from.IsVisible || from.SelectedDate != new DateTime(2026, 4, 1) || books.Asked is not { Name: null })
        {
            yield return "Other dates does not begin with the period before it";
        }

        from.SelectedDate = new DateTime(2026, 12, 1);
        to.SelectedDate = new DateTime(2026, 11, 1);
        Ready();

        if (view.Table is not null || !SettingsCheck.Words(view).Contains(ReadReceiptsAction.WrongDates) || page.PrintButton!.IsEnabled)
        {
            yield return "A first date after the last date is not refused";
        }

        to.SelectedDate = null;
        Ready();

        if (!SettingsCheck.Words(view).Contains(ReportView.BothDates))
        {
            yield return "A missing date is not said";
        }

        to.SelectedDate = new DateTime(2026, 12, 5);
        Ready();

        if (books.Asked != new ReportPeriod(new(2026, 12, 1), new(2026, 12, 5)) || view.Table is null || !page.PrintButton!.IsEnabled)
        {
            yield return $"Own dates ask for {books.Asked}";
        }

        // Only the answer to the last choice is shown, also when an earlier one comes later.
        books.Wait.Reset();
        books.SlowFrom = new DateOnly(2025, 4, 1);
        Pick(period, "Financial year 2025-26");
        Until(() => books.Asked?.From == books.SlowFrom);
        Pick(period, "Today");
        Ready();
        var last = view.Table;
        books.Wait.Set();
        Until(() => books.Answered == books.Questions);
        Settle(window);

        if (last is null || view.Table != last || !last.About.Contains(IndianFormat.Date(Today), StringComparison.Ordinal))
        {
            yield return $"A late answer replaces the last choice: {view.Table?.About}";
        }

        Back();

        if (!IsOn(window, Named<Button>(page, "OpenFeeTypes")))
        {
            yield return "Back does not lead to the link that was pressed";
        }

        view = OpenReport(window, page, ReportKind.ClassList);

        if (Named<ComboBox>(view, "Section").IsEnabled || view.Table?.Rows.Count != 3)
        {
            yield return $"The class list starts with {view.Table?.Rows.Count} students, or a section without a class";
        }

        Pick(Named<ComboBox>(view, "Class"), "Class 1");
        Pick(Named<ComboBox>(view, "Section"), "B");
        Ready();

        if (view.Table is not { Rows.Count: 1 } || !SettingsCheck.Words(view).Contains("Binu Shah"))
        {
            yield return $"Class 1 B has {view.Table?.Rows.Count} students";
        }

        Back();
        view = OpenReport(window, page, ReportKind.Birthdays);

        if (books.Month != 12)
        {
            yield return $"Birthdays open with month {books.Month}";
        }

        Pick(Named<ComboBox>(view, "Month"), "January");
        Ready();

        if (books.Month != 1 || !SettingsCheck.Words(view).Contains(ReportTable.NoRows))
        {
            yield return "A month without birthdays does not say so";
        }

        window.Close();

        void Choose(string name)
        {
            Pick(period, name);
            Ready();
        }

        void Ready()
        {
            Until(() => view.IsReady);
            Settle(window);
        }

        void Back()
        {
            ShellCheck.Click(Named<Button>(view, "Back"));
            Settle(window);
        }
    }

    private static IEnumerable<string> ReportStates(ThemeService themes)
    {
        var books = new Books(new School()) { Fails = true };
        var (window, page) = OpenReports(themes, books, Role.Accountant);
        var view = OpenReport(window, page, ReportKind.FeeTypes);

        if (!SettingsCheck.Words(view).Contains("The data is busy.") || page.PrintButton!.IsEnabled)
        {
            yield return "A report that could not start does not say why";
        }

        books.Fails = false;
        ShellCheck.Click(Named<Button>(view, "TryAgain"));
        Until(() => view.IsReady);
        Settle(window);

        if (view.Table is null)
        {
            yield return "Try again does not make the report";
        }

        books.Fails = true;
        Pick(Named<ComboBox>(view, "Period"), "Today");
        Until(() => view.IsReady);
        Settle(window);

        if (view.Table is not null || !SettingsCheck.Words(view).Contains("The data is busy.") || page.PrintButton!.IsEnabled)
        {
            yield return "A report that failed leaves the old one on show";
        }

        window.Close();
    }

    // What is printed and saved is the very table on show.
    private static IEnumerable<string> ReportExports(ThemeService themes)
    {
        var books = new Books(new School()) { Message = "The printer is off." };
        var (window, page) = OpenReports(themes, books, Role.Accountant);
        var view = OpenReport(window, page, ReportKind.DailyCollection);
        view.Export.ChooseWhere = (name, _) => name;
        Press(Named<Button>(view, "PART_Excel"));

        if (books.Saved is not ("Daily collection 2026-12-24.xlsx", var excel) || excel != view.Table
            || !SettingsCheck.Words(view).Any(words => words.StartsWith("Saved: Daily collection, ", StringComparison.Ordinal))
            || !IsOn(window, Named<Button>(view, "PART_Excel")))
        {
            yield return $"Excel saves {books.Saved?.Path}";
        }

        Press(Named<Button>(view, "PART_Pdf"));

        if (books.Saved is not ("Daily collection 2026-12-24.pdf", var pdf) || pdf != view.Table)
        {
            yield return $"PDF saves {books.Saved?.Path}";
        }

        window.Shortcut(Key.P, ModifierKeys.Control);
        Ready();

        if (!view.Export.IsOpen || Named<ComboBox>(view, "ExportPrinter").SelectedItem as string != "Office")
        {
            yield return "Ctrl+P does not offer the A4 printer";
        }

        // BUG-150: what is printed is what the choices say.
        if (Named<ComboBox>(view, "Period").IsEnabled)
        {
            yield return "The period can be changed while the Print drawer is open";
        }

        window.Shortcut(Key.P, ModifierKeys.Control);
        Ready();

        if (!view.Export.IsOpen || !SettingsCheck.Words(view).Contains("The printer is off."))
        {
            yield return "A printer that is off is not said in the drawer";
        }

        books.Message = null;
        Press(view.Export.PrintNow);

        if (view.Export.IsOpen || books.Printed is not ("Office", var paper) || paper != view.Table
            || !SettingsCheck.Words(view).Contains("Sent to the printer: Daily collection.")
            || !IsOn(window, Named<Button>(view, "PART_Print")))
        {
            yield return "A report that printed does not close the drawer, say so and give the keyboard back";
        }

        if (!Named<ComboBox>(view, "Period").IsEnabled)
        {
            yield return "The period stays off after the Print drawer has closed";
        }

        // Closed without choosing a place.
        books.Forget();
        view.Export.ChooseWhere = (_, _) => null;
        Press(Named<Button>(view, "PART_Excel"));

        if (books.Saved is not null || !Named<Button>(view, "PART_Excel").IsEnabled)
        {
            yield return "Excel saves without a place, or stays off";
        }

        window.Close();
        (window, page) = OpenReports(themes, books = new Books(new School()) { HasPrinters = false }, Role.Accountant);
        view = OpenReport(window, page, ReportKind.DailyCollection);
        view.Export.ChooseWhere = (name, _) => name;
        Press(page.PrintButton!);

        if (view.Export.PrintNow.IsEnabled || !IsOn(window, Named<Button>(view, "ExportPdf")))
        {
            yield return "Without a printer the drawer does not lead to the PDF";
        }

        Press(Named<Button>(view, "ExportPdf"));

        if (view.Export.IsOpen || books.Saved is not ("Daily collection 2026-12-24.pdf", _))
        {
            yield return "The drawer does not save the PDF";
        }

        window.Close();

        void Press(Button button)
        {
            ShellCheck.Click(button);
            Ready();
        }

        void Ready()
        {
            Until(() => view.IsReady);
            Settle(window);
        }
    }

    // On the smallest window a phone, a number or an amount stays in one piece (UI_GUIDE section 12).
    private static IEnumerable<string> WholeWords(ThemeService themes)
    {
        foreach (var kind in new[] { ReportKind.UnpaidFees, ReportKind.DailyCollection, ReportKind.Refunds })
        {
            var (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, 1080, 560);
            var view = OpenReport(window, page, kind);

            foreach (var text in Below(Named<ListBox>(view, "PaperLines")).OfType<TextBlock>())
            {
                if (text.Text.Length is 0 or > 14 || text.Text.Contains(' ', StringComparison.Ordinal))
                {
                    continue;
                }

                var one = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                one.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                if (one.DesiredSize.Width > text.ActualWidth + 0.5)
                {
                    yield return $"{kind} at 1080 x 560 breaks {text.Text} in two";
                }
            }

            window.Close();
        }
    }

    // BUG-212: on ten columns, as the daily book of a period has them, no column is pushed off the page. BUG-214 and
    // BUG-216: an amount of 1s and a date above the line of totals stay whole while the words can still give way.
    private static IEnumerable<string> WideNumbers(ThemeService themes)
    {
        string[] book =
        [
            "Date", "Opening cash", "Cash in", "Cash out", "Expected cash", "Counted cash", "Short or extra", "UPI net", "Card net",
            "Bank net",
        ];

        static ReportTable Table(IReadOnlyList<ReportColumn> columns, object? cell, long rupees) => new(
            "Daily book", "December 2026", new ReportHead("Sunrise Public School", Today), columns,
            [new ReportRow([Today, .. columns.Skip(1).Select(column => column.IsNumber ? Rupees(rupees) : cell)])],
            new Permission(Area.DailyBook, Verb.View));

        var numbers = book.Select((heading, at) => new ReportColumn(heading, 11, at > 0, at > 0)).ToList();
        List<ReportColumn> words =
        [
            new("Date", 9), .. Enumerable.Range(1, 7).Select(at => new ReportColumn("Reason", 14)), new("Amount", 6, true, true),
        ];

        // The room for the paper on the smallest and on the usual window.
        var cases = new (string Name, int Width, ReportTable Table, bool Whole)[]
        {
            ("ten columns", 714, Table(numbers, null, 44_44_444), false),
            ("ten columns", 1000, Table(numbers, null, 44_44_444), false),
            ("ten columns", 1000, Table(numbers, null, 1_11_111), true),
            ("long words", 714, Table(words, "Subrahmanyeswara", 1_11_111), true),
        };

        foreach (var (name, width, table, whole) in cases)
        {
            var paper = new PaperTable { Width = width, Height = 400 };
            var window = new Window { Content = paper, SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, ShowInTaskbar = false };
            window.Show();
            paper.Show(table);
            Settle(window);

            foreach (var text in Below(paper).OfType<TextBlock>().Where(text => text.IsVisible && text.Text.Length > 0))
            {
                if (text.TranslatePoint(new Point(text.ActualWidth, 0), paper).X > width + 0.5)
                {
                    yield return $"{name}, {width} wide: {text.Text} is off the page";
                }

                if (!whole || !text.Text.Any(char.IsAsciiDigit))
                {
                    continue;
                }

                foreach (var word in text.Text.Split(' '))
                {
                    var one = new TextBlock { Text = word, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
                    Typography.SetNumeralAlignment(one, Typography.GetNumeralAlignment(text));
                    one.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                    if (one.DesiredSize.Width > text.ActualWidth + 0.5)
                    {
                        yield return $"{name}, {width} wide: {word} is broken in two";
                    }
                }
            }

            window.Close();
        }
    }

    // A month of attendance with 31 days, the widest paper there is.
    private static ReportTable RegisterTable()
    {
        List<ReportColumn> columns = [new("Roll", 3, true), new("Student", 12)];
        columns.AddRange(Enumerable.Range(1, 31).Select(day => new ReportColumn(day.ToString(System.Globalization.CultureInfo.InvariantCulture), 1.6, false, false, Tight: true)));
        columns.AddRange(new[] { "P", "A", "L", "H", "V" }.Select(heading => new ReportColumn(heading, 3.8, true, true, Tight: true)));
        columns.Add(new("%", 3.5, true, false, Tight: true));
        var rows = Enumerable.Range(1, 12).Select(roll =>
        {
            var marks = Enumerable.Range(1, 31).Select(day => (day, sunday: day % 7 == 5))
                .Select(pair => pair.sunday ? "-" : roll % 5 == 0 && pair.day < 6 ? "A" : roll % 4 == 0 && pair.day % 9 == 0 ? "L" : "P").ToList();
            var count = (string letter) => marks.Count(mark => mark == letter);

            return new ReportRow([roll, $"Student {roll:00}", .. marks, count("P"), count("A"), count("L"), 0, 0, "100%"]);
        }).ToList();
        return new ReportTable(
            "Monthly register", "Class 1 A, July 2026", new ReportHead("Sunrise Public School", Today), columns, rows, new Permission(Area.StudentAttendance, Verb.Export));
    }

    // The monthly register of one section on the screen: 31 days of one letter each, six totals, and the word "Total" under the names. One
    // picture of it in Light, and no heading, letter or number that breaks into two lines (BUG-409, BUG-413).
    private static IEnumerable<string> RegisterLook(ThemeService themes, string folder)
    {
        var table = RegisterTable();
        var paper = new PaperTable { Width = 1000, Height = 520 };
        var window = new Window { Content = paper, SizeToContent = SizeToContent.WidthAndHeight, Left = -20000, ShowInTaskbar = false };
        window.Show();
        paper.Show(table);
        Settle(window);

        foreach (var text in Below(paper).OfType<TextBlock>().Where(text => text.IsVisible && text.Text.Length > 0))
        {
            var one = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
            Typography.SetNumeralAlignment(one, Typography.GetNumeralAlignment(text));
            one.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            // Whole on one line is as wide as it is, so a word that is wider than its place is broken, as in WideNumbers.
            if (one.DesiredSize.Width > text.ActualWidth + 0.5 && text.Text.Length < 6)
            {
                yield return $"The register: {text.Text} is broken into two lines";
            }

            if (text.TranslatePoint(new Point(text.ActualWidth, 0), paper).X > paper.Width + 0.5)
            {
                yield return $"The register: {text.Text} is off the page";
            }
        }

        GalleryCheck.Save(paper, 1, Path.Combine(folder, "reports-register-1000.png"));
        window.Close();
    }

    // Only the lines in view are drawn, and the last one can be reached. Too many rows go only to Excel.
    private static IEnumerable<string> LongReport(ThemeService themes)
    {
        var books = new Books(new School()) { Moves = ReportOutput.MostRows + 1 };
        var (window, page) = OpenReports(themes, books, Role.AdmissionClerk);
        var view = OpenReport(window, page, ReportKind.Admissions);
        view.Export.ChooseWhere = (name, _) => name;
        var lines = Named<ListBox>(view, "PaperLines");
        var drawn = Enumerable.Range(0, lines.Items.Count).Count(at => lines.ItemContainerGenerator.ContainerFromIndex(at) is not null);

        if (view.Table?.Rows.Count != books.Moves || drawn is 0 or > 200)
        {
            yield return $"Of {view.Table?.Rows.Count} rows {drawn} are drawn";
        }

        lines.ScrollIntoView(lines.Items[^1]);
        Settle(window);

        if (lines.ItemContainerGenerator.ContainerFromIndex(lines.Items.Count - 1) is not FrameworkElement last
            || last.TranslatePoint(new Point(0, last.ActualHeight), lines).Y > lines.ActualHeight + 0.5)
        {
            yield return "The end of a long report cannot be reached";
        }

        ShellCheck.Click(Named<Button>(view, "PART_Pdf"));
        Until(() => view.IsReady);
        Settle(window);

        if (books.Saved is not null || !SettingsCheck.Words(view).Contains(ReportOutput.TooMany))
        {
            yield return "A PDF of too many rows is not refused";
        }

        ShellCheck.Click(Named<Button>(view, "PART_Print"));
        Until(() => view.IsReady);
        Settle(window);

        if (view.Export.IsOpen || !SettingsCheck.Words(view).Contains(ReportOutput.TooMany))
        {
            yield return "Too many rows can be printed";
        }

        ShellCheck.Click(Named<Button>(view, "PART_Excel"));
        Until(() => view.IsReady);

        if (books.Saved is not ("Admissions 2026-12-24.xlsx", _))
        {
            yield return "Too many rows are not saved for Excel";
        }

        window.Close();
    }

    // DEC-71. The rows of the filters, in the order of the screen. 1 picture.
    private static IEnumerable<string> StudentExports(ThemeService themes, string folder)
    {
        var school = new School();
        var books = new Books(school);
        var page = new StudentsPage(Parts(school) with { Reports = books.Parts }, User(Role.AdmissionClerk));
        var window = ShellCheck.Open(themes, Role.AdmissionClerk, 1366, 720, false, at => at == PageId.Students ? page : null);
        window.Go(PageId.Students);
        Until(() => SettingsCheck.Words(page).Contains("Asha Rao"));
        Settle(window);
        page.List.Export!.Drawer.ChooseWhere = (name, _) => name;
        var table = GalleryCheck.Elements(page).OfType<ListTable>().Single();
        table.Source!.Sort(nameof(StudentLine.Name), true);
        Press("PART_Excel");

        if (books.Saved is not ("Students 2026-12-24.xlsx", var all) || Names(all) != "Ravi Kumar, Binu Shah, Asha Rao")
        {
            yield return $"Excel of the students has {(books.Saved is { } saved ? Names(saved.Table) : "nothing")}";
        }

        // Pressed at once after typing.
        Named<TextBox>(page, "NameBox").Text = "asha";
        Press("PART_Excel");

        if (books.Saved is not (_, var one) || Names(one) != "Asha Rao")
        {
            yield return "Excel right after typing a name does not use it";
        }

        window.Shortcut(Key.P, ModifierKeys.Control);
        Until(() => page.List.Export.IsReady);
        Settle(window);
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-print.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"students-print: {problem}";
        }

        // BUG-150 on a list: what is printed is what the filters say.
        if (Named<TextBox>(page, "NameBox").IsEnabled)
        {
            yield return "The students' filters can be changed while the Print drawer is open";
        }

        ShellCheck.Click(page.PrintButton!);
        Until(() => page.List.Export.IsReady);
        Settle(window);

        if (books.Printed is not ("Office", var printed) || Names(printed) != "Asha Rao"
            || !SettingsCheck.Words(page).Contains("Sent to the printer: Students."))
        {
            yield return "Ctrl+P and Print do not print the students";
        }

        if (!Named<TextBox>(page, "NameBox").IsEnabled)
        {
            yield return "The students' filters stay off after the Print drawer has closed";
        }

        // BUG-203: Ctrl+P at once after a name that nobody has, before the list has changed.
        Named<TextBox>(page, "NameBox").Focus();
        Named<TextBox>(page, "NameBox").Text = "nobody";
        window.Shortcut(Key.P, ModifierKeys.Control);
        Until(() => page.List.Export.IsReady && !Named<Button>(page, "PART_Print").IsVisible);
        Settle(window);

        if (!IsOn(window, Named<TextBox>(page, "NameBox")))
        {
            yield return "The keyboard is lost when Print finds no rows";
        }

        window.Close();
        (window, page) = Open(themes, new School(), Role.Receptionist);

        if (page.PrintButton is not null || page.List.Export is not null || Named<Button>(page, "PART_Excel").IsVisible)
        {
            yield return "A receptionist can export the students";
        }

        window.Close();

        void Press(string button)
        {
            ShellCheck.Click(Named<Button>(page, button));
            Until(() => page.List.Export!.IsReady);
            Settle(window);
        }

        static string Names(ReportTable table) => string.Join(", ", table.Rows.Select(row => row.Cells[3]));
    }

    private static IEnumerable<string> ReceiptExports(ThemeService themes)
    {
        var till = new Till();
        var (window, _, view) = OpenReceipts(themes, till, Role.Accountant);
        view.Export!.Drawer.ChooseWhere = (name, _) => name;
        ShellCheck.Click(Named<Button>(view, "PART_Excel"));
        Until(() => view.IsReady);
        Settle(window);

        if (till.Books.Saved is not ("Receipts 2026-12-24.xlsx", { Rows.Count: 3 } table) || !table.Totals.Contains(Rupees(5500)))
        {
            yield return $"Excel of the receipts has {till.Books.Saved?.Table.Rows.Count} rows";
        }

        window.Shortcut(Key.P, ModifierKeys.Control);
        Until(() => view.IsReady);
        Settle(window);

        if (!view.Export.Drawer.IsOpen)
        {
            yield return "Ctrl+P on the receipts does not ask for the printer";
        }

        if (Named<TextBox>(view, "NumberOrName").IsEnabled)
        {
            yield return "The receipts' filters can be changed while the Print drawer is open";
        }

        Named<Drawer>(view.Export.Drawer, "ExportSide").RequestClose();
        Settle(window);

        if (view.Export.Drawer.IsOpen || !Named<TextBox>(view, "NumberOrName").IsEnabled
            || !IsOn(window, Named<Button>(view, "PART_Print")))
        {
            yield return "Closing the print drawer does not give the keyboard back";
        }

        window.Close();
    }

    private static ReportView OpenReport(ShellWindow window, ReportsPage page, ReportKind kind)
    {
        ShellCheck.Click(Named<Button>(page, $"Open{kind}"));
        Settle(window);
        var view = page.Report!;
        Until(() => view.IsReady && !Named<TextBlock>(view, "State").IsVisible || SettingsCheck.Words(view).Contains("The data is busy."));
        Settle(window);
        return view;
    }

    private static (ShellWindow Window, ReportsPage Page) OpenReports(
        ThemeService themes, Books books, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var page = new ReportsPage(books.Parts, User(role));
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Reports ? page : null);
        window.Go(PageId.Reports);
        Settle(window);
        return (window, page);
    }

    /// <summary>What the reports read, and a printer and a folder that only remember.</summary>
    private sealed class Books : IReportStore, IReportPaper, IPcSettings
    {
        public Books(School school, IReceiptRecords? receipts = null) => Parts = new(
            new ReportMaker(
                this, new FeeReportsAction(this, receipts ?? new Counter(), new Owing(), new ChequeBox()), new DiscountReportAction(this),
                new StudentReportsAction(this, school), new MoneyReportsAction(this, new Book())),
            new ReportOutput(this, this));

        public ReportParts Parts { get; }

        public bool Fails { get; set; }

        public bool HasPrinters { get; init; } = true;

        /// <summary>What a printer that does not print says.</summary>
        public string? Message { get; set; }

        /// <summary>How many students were admitted.</summary>
        public int Moves { get; init; } = 2;

        public ReportPeriod? Asked { get; private set; }

        public int Month { get; private set; }

        /// <summary>The answer for a period from this day comes only after <see cref="Wait"/>.</summary>
        public DateOnly? SlowFrom { get; set; }

        public ManualResetEventSlim Wait { get; } = new(true);

        public int Questions { get; private set; }

        public int Answered { get; private set; }

        public (string Path, ReportTable Table)? Saved { get; private set; }

        public (string Printer, ReportTable Table)? Printed { get; private set; }

        public void Forget() => (Saved, Printed) = (null, null);

        public Result<ReportHead> Head() => Ready(() => new ReportHead("Sunrise Public School", Today));

        public Result<ReportYears> Years() => Ready(() =>
        {
            var school = new ReportPeriod(new(2026, 4, 1), new(2027, 3, 31), "School year 2026-27");
            return new ReportYears(
                Today,
                [
                    new(new(2026, 4, 1), new(2027, 3, 31), "Financial year 2026-27"),
                    new(new(2025, 4, 1), new(2026, 3, 31), "Financial year 2025-26"),
                ],
                [school], school);
        });

        public Result<IReadOnlyList<FeeTypeMoney>> FeeTypes(ReportPeriod period)
        {
            Questions++;
            Asked = period;

            if (period.From == SlowFrom)
            {
                Wait.Wait(TimeSpan.FromSeconds(10));
            }

            Answered++;
            return Ready<IReadOnlyList<FeeTypeMoney>>(() =>
            [
                new("Tuition", Rupees(104000), Money.Zero, Rupees(1500), Money.Zero), new("Exam", Rupees(900), Money.Zero, Money.Zero, Rupees(300)),
            ]);
        }

        public Result<IReadOnlyList<GivenBy>> Given(ReportPeriod period) =>
            Ready<IReadOnlyList<GivenBy>>(() => [new("Test user", Rupees(200), Rupees(50))]);

        public Result<IReadOnlyList<CancelledReceipt>> Cancelled(ReportPeriod period) => Ready<IReadOnlyList<CancelledReceipt>>(() => []);

        public Result<IReadOnlyList<PaidBack>> Refunds(ReportPeriod period) => Ready<IReadOnlyList<PaidBack>>(() =>
            [new(Today, "2026-27/R-0001", "2026-27/0001", "Asha Rao", "Class 1 A", PaymentMode.Cash, "Test user", "Left the bus", Rupees(500))]);

        public Result<IReadOnlyList<ExpenseLine>> Expenses(ReportPeriod period) => Ready<IReadOnlyList<ExpenseLine>>(() =>
            [new(Today, "2026-27/E-0001", "Electricity", "Power company", PaymentMode.Cash, null, Rupees(800), false)]);

        public Result<IReadOnlyList<StudentMove>> Admitted(ReportPeriod period) => Ready<IReadOnlyList<StudentMove>>(() =>
            [.. Enumerable.Range(1, Moves).Select(at => new StudentMove(
                Today, $"2026/{at}", $"Student {at}", null, "Class 1 A", "Mohan", "9876500000", false, null))]);

        public Result<IReadOnlyList<StudentMove>> Left(ReportPeriod period) => Ready<IReadOnlyList<StudentMove>>(() => []);

        public Result<IReadOnlyList<StudentMove>> LastAdmitted(int count) => Admitted(new(Today, Today));

        public Result<IReadOnlyList<StudentBirthday>> Birthdays(int month)
        {
            Month = month;
            return Ready<IReadOnlyList<StudentBirthday>>(() =>
                month == 1 ? [] : [new(new(2015, 12, 3), "2026/1", "Asha Rao", "आशा राव", "Class 1 A", "9876500001")]);
        }

        public IReadOnlyList<string> Printers() => HasPrinters ? ["Counter", "Office"] : [];

        public TestPrint Print(ReportTable table, string printer)
        {
            Printed = Message is null ? (printer, table) : null;
            return new TestPrint(Message is null, Message ?? "Sent to the printer.");
        }

        public Result SavePdf(ReportTable table, string path) => Save(table, path);

        public Result SaveExcel(ReportTable table, string path) => Save(table, path);

        // Receipts print on 80mm paper here, so a report needs the other printer.
        public PcSettings Read() => new("Counter", ReceiptLayout.Thermal);

        public Result Save(PcSettings settings) => throw new NotSupportedException();

        private Result Save(ReportTable table, string path)
        {
            Saved = (path, table);
            return Result.Success();
        }

        private Result<T> Ready<T>(Func<T> make) =>
            Fails ? Result.Failure<T>(new AppError(AppErrorKind.Outside, "The data is busy.")) : Result.Success(make());
    }

    /// <summary>The receipts of a busy day.</summary>
    private sealed class Counter : IReceiptRecords
    {
        public Result<ReceiptList> List(ReceiptFilter filter) => Result.Success(new ReceiptList(
            [.. Enumerable.Range(1, 14).Select(id => new ReceiptRow(
                id, $"2026-27/{id:0000}", Today, id == 3 ? "Venkatasubramanian Krishnamurthy" : $"Student {id}", "Class 1 A", Rupees(500 * id),
                id % 3 == 0 ? PaymentMode.Cheque : id % 2 == 0 ? PaymentMode.Upi : PaymentMode.Cash,
                id % 3 == 0 ? ReceiptStatus.Pending : ReceiptStatus.Valid, "Test user", Money.Zero))],
            true));

        public Result<ReceiptDetails> Read(long receiptId, CurrentUser user) => throw new NotSupportedException();

        public Result<ReceiptRow> Cancel(long receiptId, string reason, CurrentUser user) => throw new NotSupportedException();
    }
}
