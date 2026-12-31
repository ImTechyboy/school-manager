using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Desktop.Screens.UI17_Cheques;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>UI-16 and the tabs of the Fees page (DEC-79). The rules are checked in ReceiptRecordsTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> Receipts(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(ReceiptsLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(ReceiptsLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(ReceiptsLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(ReceiptFilters(themes));
        problems.AddRange(CancelOne(themes, folder));
        problems.AddRange(NotCancelled(themes));
        problems.AddRange(PrintOneAgain(themes));
        problems.AddRange(ReceiptStates(themes));
        problems.AddRange(FeesTabs(themes));
        problems.AddRange(FoundReceipt(themes));
        return problems;
    }

    private static IEnumerable<string> ReceiptsLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var name = $"receipts-{theme}-{width}";
        // Issue 235: one receipt of a very large amount makes the total as long as it can be.
        var (window, page, view) = OpenReceipts(themes, new Till { Huge = true }, Role.Accountant, width, height, theme == AppTheme.Dark);
        var problems = new List<string>();

        void Picture(string part)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"{name} {part}: {problem}"));
            problems.AddRange(GalleryCheck.TotalRowProblems(view).Select(problem => $"{name} {part}: {problem}"));

            if (((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                problems.Add($"{name} {part}: the whole page scrolls");
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
        }

        var tabs = (SegmentedChoice)page.TitlePart;
        var title = ShellCheck.Part<TextBlock>(window, "PageName");

        // In the line of the title: the page starts where it does without tabs.
        if (!tabs.IsVisible || tabs.ActualHeight > 52 || view.TranslatePoint(default, (UIElement)window.FindName("PageScroll")).Y > 0.5
            || tabs.TranslatePoint(default, title).X < title.ActualWidth)
        {
            problems.Add($"{name}: the tabs are not in the line of the title");
        }

        Picture("list");

        // A long name may end in "...", but never what tells one receipt from another.
        foreach (var words in GalleryCheck.Elements(view).OfType<ListTable>().Single().Items.Cast<ReceiptListLine>()
            .SelectMany(line => new[] { line.Number, line.Date, line.Amount }).Distinct())
        {
            var cell = GalleryCheck.Elements(view).OfType<TextBlock>().First(block => block.Text == words);
            var whole = new TextBlock
            {
                Text = words, FontFamily = cell.FontFamily, FontSize = cell.FontSize, FontWeight = cell.FontWeight,
            };
            whole.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (whole.DesiredSize.Width > cell.ActualWidth - cell.Padding.Left - cell.Padding.Right + 0.5)
            {
                problems.Add($"{name}: \"{words}\" is not shown whole");
            }
        }

        OpenReceipt(view, "2026-27/0004");
        Until(() => view.IsReady);
        Settle(window);
        var print = Named<Button>(view, "PrintAgain");

        if (!InView(window, print) || !IsOn(window, print))
        {
            problems.Add($"{name}: Print again is out of view, or does not have the keyboard");
        }

        Picture("drawer");

        // BUG-719: a click on a cell of a column that is hidden while the panel is open. The keyboard comes back to the list.
        if (width == 1366 && theme == AppTheme.Light)
        {
            var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
            view.Side.RequestClose();
            Settle(window);
            GalleryCheck.Elements(view).OfType<DataGridCell>()
                .First(cell => cell.IsVisible && (cell.Column.Header as string) == "Class").Focus();
            OpenReceipt(view, "2026-27/0004");
            Until(() => view.IsReady);
            Settle(window);
            view.Side.RequestClose();
            Settle(window);

            if (!table.IsKeyboardFocusWithin)
            {
                problems.Add($"{name}: after the panel closes, the keyboard is not in the list (the Class cell was hidden while it was open)");
            }
        }
        else
        {
            view.Side.RequestClose();
            Settle(window);
        }

        // BUG-717: the Print panel lies beside the list too, and does not cover the total.
        ShellCheck.Click(view.PrintButton!);
        Until(() => view.IsReady && view.Export!.Drawer.IsOpen);
        Picture("print");
        window.Close();
        return problems;
    }

    private static IEnumerable<string> ReceiptFilters(ThemeService themes)
    {
        var till = new Till();
        var (window, _, view) = OpenReceipts(themes, till, Role.Accountant);
        var status = ShellCheck.Part<TextBlock>(window, "StatusLine");

        // Today only, with the cancelled one in the list and not in the total.
        if (Numbers(view) != "0004 0003 0002" || !SettingsCheck.Words(view).Contains("₹5,500") || status.Text != ReceiptsView.TotalNote)
        {
            yield return $"Receipts does not start with today's: {Numbers(view)}, \"{status.Text}\"";
        }

        void Wait()
        {
            Until(() => view.IsReady);
            Settle(window);
        }

        Pick(Named<ComboBox>(view, "PaidByFilter"), "Cheque");
        Wait();
        var cheques = Numbers(view);
        Pick(Named<ComboBox>(view, "PaidByFilter"), "All");
        Wait();
        Pick(Named<ComboBox>(view, "StatusFilter"), "Cancelled");
        Wait();

        if (cheques != "0003" || Numbers(view) != "0002" || till.Asked is not { PaidBy: null, Status: ReceiptStatus.Cancelled })
        {
            yield return $"The filters give {cheques} and {Numbers(view)}";
        }

        Named<TextBox>(view, "NumberOrName").Text = "nobody";
        Wait();

        if (!SettingsCheck.Words(view).Contains("Nothing matches these filters") || status.Text.Length > 0)
        {
            yield return "No match is not said";
        }

        // The last day before the first one.
        Named<DatePicker>(view, "To").SelectedDate = new DateTime(2026, 12, 1);
        Wait();

        if (!SettingsCheck.Words(view).Contains(ReadReceiptsAction.WrongDates))
        {
            yield return "Dates the wrong way round are not said";
        }

        ShellCheck.Click(GalleryCheck.Elements(view).OfType<Button>().First(button => Equals(button.Content, "Clear filters")));
        Wait();

        if (Numbers(view) != "0004 0003 0002 0001" || till.Asked is not { From: null, To: null, Status: null, PaidBy: null }
            || SettingsCheck.Words(view).Contains(ReadReceiptsAction.WrongDates))
        {
            yield return $"Clear filters does not show every receipt: {Numbers(view)}";
        }

        // BUG-185: 9999 before 10000, and Class 2 before Class 10, in both directions.
        till.Grow();
        Named<TextBox>(view, "NumberOrName").Text = "sorted";
        Wait();

        foreach (var (column, down, expected) in new[]
        {
            (nameof(ReceiptListLine.Number), false, "9999 0000"), (nameof(ReceiptListLine.Number), true, "0000 9999"),
            (nameof(ReceiptListLine.Class), false, "0000 9999"), (nameof(ReceiptListLine.Class), true, "9999 0000"),
        })
        {
            var source = GalleryCheck.Elements(view).OfType<ListTable>().Single().Source!;
            source.Sort(column, down);

            if (Numbers(view) != expected)
            {
                yield return $"Receipts sorted by {column}, down {down}, are {Numbers(view)}";
            }
        }

        window.Close();
    }

    private static IEnumerable<string> CancelOne(ThemeService themes, string folder)
    {
        var till = new Till();
        var (window, _, view) = OpenReceipts(themes, till, Role.Accountant, 1080, 560);
        OpenReceipt(view, "2026-27/0004");
        Until(() => view.IsReady);
        ShellCheck.Click(Named<Button>(view, "AskCancel"));
        Settle(window);
        var reason = Named<TextBox>(view, "CancelReason");

        if (!SettingsCheck.Words(view).Contains("₹4,000 will become unpaid again. The receipt stays on record.") || !IsOn(window, reason))
        {
            yield return "Cancel receipt does not say what happens, or does not ask for the reason";
        }

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
        {
            yield return $"receipts-cancel: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "receipts-cancel.png"));
        ShellCheck.Click(Named<Button>(view, "CancelReceipt"));
        Until(() => view.IsReady);
        Settle(window);

        if (till.Cancelled.Count > 0 || !SettingsCheck.Words(view).Contains(CancelReceiptAction.NoReason) || !IsOn(window, reason))
        {
            yield return "A receipt can be cancelled without a reason";
        }

        // A typed reason is not lost without a question.
        reason.Text = "Wrong student";
        var asked = 0;
        view.Side.AskToLeave = _ =>
        {
            asked++;
            return false;
        };
        OpenReceipt(view, "2026-27/0003");

        if (asked != 1 || reason.Text != "Wrong student" || !window.HoldsUnsavedWork)
        {
            yield return "Another receipt takes the place of a typed reason without a question";
        }

        if (!ReferenceEquals(GalleryCheck.Elements(view).OfType<ListTable>().Single().SelectedItem, Line(view, "2026-27/0004")))
        {
            yield return "The list marks another receipt than the one in the open panel (BUG-735)";
        }

        ShellCheck.Click(Named<Button>(view, "KeepReceipt"));
        Settle(window);

        if (window.HoldsUnsavedWork || till.Cancelled.Count > 0 || !IsOn(window, Named<Button>(view, "AskCancel")))
        {
            yield return "Keep receipt does not go back to the receipt";
        }

        ShellCheck.Click(Named<Button>(view, "AskCancel"));
        Settle(window);
        Named<TextBox>(view, "CancelReason").Text = "Wrong student";
        ShellCheck.Click(Named<Button>(view, "CancelReceipt"));
        Until(() => view.IsReady && till.Cancelled.Count > 0);
        Settle(window);
        var words = SettingsCheck.Words(view);

        if (!till.Cancelled.SequenceEqual([(4L, "Wrong student")]) || !words.Contains("The receipt is cancelled. ₹4,000 is unpaid again.")
            || !words.Contains("Cancelled by Test user") || Below(view).OfType<Button>().Any(button => button.Name is "AskCancel" or "CancelReceipt")
            || !IsOn(window, Named<Button>(view, "PrintAgain")) || window.HoldsUnsavedWork)
        {
            yield return "The drawer does not show the cancelled receipt";
        }

        if (Numbers(view) != "0004 0003 0002" || Line(view, "2026-27/0004").Status != "Cancelled" || !words.Contains("₹1,500"))
        {
            yield return "A cancelled receipt does not stay in the list, or stays in the total";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "receipts-cancelled.png"));
        window.Close();
    }

    // Off with the reason beside it, and a refusal of the data that comes later is shown too.
    private static IEnumerable<string> NotCancelled(ThemeService themes)
    {
        var till = new Till();
        var (window, _, view) = OpenReceipts(themes, till, Role.Accountant);
        Named<DatePicker>(view, "From").SelectedDate = null;
        Until(() => view.IsReady);
        OpenReceipt(view, "2026-27/0001");
        Until(() => view.IsReady);
        Settle(window);

        if (Named<Button>(view, "AskCancel").IsEnabled || !SettingsCheck.Words(view).Contains(CancelReceiptAction.OnlyToday))
        {
            yield return "The accountant is not told why yesterday's receipt cannot be cancelled";
        }

        OpenReceipt(view, "2026-27/0004");
        Until(() => view.IsReady);
        ShellCheck.Click(Named<Button>(view, "AskCancel"));
        Settle(window);
        till.Problem = CancelReceiptAction.CountClosed;
        Named<TextBox>(view, "CancelReason").Text = "Wrong";
        ShellCheck.Click(Named<Button>(view, "CancelReceipt"));
        Until(() => view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains(CancelReceiptAction.CountClosed) || Named<TextBox>(view, "CancelReason").Text != "Wrong"
            || !Named<Button>(view, "CancelReceipt").IsEnabled)
        {
            yield return "A refused cancel is not said, or the reason is lost";
        }

        view.Side.AskToLeave = _ => true;
        window.AskToLeave = () => true;
        window.Close();
    }

    private static IEnumerable<string> PrintOneAgain(ThemeService themes)
    {
        var till = new Till();
        var (window, _, view) = OpenReceipts(themes, till, Role.Principal);

        foreach (var number in new[] { "2026-27/0004", "2026-27/0002" })
        {
            OpenReceipt(view, number);
            Until(() => view.IsReady);
            ShellCheck.Click(Named<Button>(view, "PrintAgain"));
            Until(() => view.IsReady);
            Settle(window);
        }

        if (!till.Desk.Prints.Select(print => (print.Saved.Number, print.Duplicate, print.Status))
                .SequenceEqual([("2026-27/0004", true, ReceiptStatus.Valid), ("2026-27/0002", true, ReceiptStatus.Cancelled)])
            || !SettingsCheck.Words(view).Contains(CollectFeeView.Printed))
        {
            yield return "Print again does not print the saved receipt as a duplicate, and as cancelled if it is";
        }

        till.Desk.PrintProblem = NoPaper;
        ShellCheck.Click(Named<Button>(view, "PrintAgain"));
        Until(() => view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains($"{ReceiptDrawer.NotPrinted} {NoPaper}") || !IsOn(window, Named<Button>(view, "PrintAgain")))
        {
            yield return "A printer problem is not said";
        }

        window.Close();
    }

    private static IEnumerable<string> ReceiptStates(ThemeService themes)
    {
        var (window, page, view) = OpenReceipts(themes, new Till { IsEmpty = true }, Role.Accountant);

        if (!SettingsCheck.Words(view).Contains("No receipts yet"))
        {
            yield return "A school without receipts is not told so";
        }

        ShellCheck.Click(Named<Button>(view, "FirstReceipt"));
        Settle(window);

        if (page.Screen is not CollectFeeView)
        {
            yield return "Collect fee on the empty list does not open Collect fee";
        }

        window.Close();
        (window, _, view) = OpenReceipts(themes, new Till { Fails = true }, Role.Accountant);

        if (!SettingsCheck.Words(view).Contains("The list could not be loaded. Your data is safe. Try again."))
        {
            yield return "A list that cannot be read is not told so";
        }

        window.Close();
    }

    // DEC-79: Collect fee first, a question before typed work is lost, and the footer of the shown tab.
    private static IEnumerable<string> FeesTabs(ThemeService themes)
    {
        var till = new Till();
        FeesPage page = null!;
        var window = ShellCheck.Open(
            themes, Role.Accountant, 1366, 720, false, at => at == PageId.Fees ? page = Fees(till, Role.Accountant) : null);
        window.Go(PageId.Fees);
        Settle(window);
        var tabs = (SegmentedChoice)page.TitlePart;
        var footer = ShellCheck.Part<ContentControl>(window, "Footer");

        if (page.Screen is not CollectFeeView collect || tabs.SelectedIndex != 0
            || !tabs.Items.Cast<string>().SequenceEqual(["Collect fee", "Receipts", "Cheques"]) || footer.Content != collect.MainButton)
        {
            yield return "Fees does not open on Collect fee";
            window.Close();
            yield break;
        }

        Until(() => collect.IsReady);
        Named<TextBox>(collect, "StudentBox").Text = "asha";
        ShellCheck.Press(Named<TextBox>(collect, "StudentBox"), Key.Enter);
        Until(() => collect.IsReady && Named<MoneyBox>(collect, "AmountReceived").IsEnabled);
        Named<MoneyBox>(collect, "AmountReceived").Text = "4000";
        Until(() => collect.IsReady);
        var asked = 0;
        var leave = false;
        page.AskToLeave = () =>
        {
            asked++;
            return leave;
        };
        tabs.SelectedIndex = 1;
        Settle(window);

        if (asked != 1 || page.Screen != collect || tabs.SelectedIndex != 0 || Named<MoneyBox>(collect, "AmountReceived").Text.Length == 0)
        {
            yield return "A tab takes typed work away without a question, or after the answer to stay";
        }

        leave = true;
        tabs.SelectedIndex = 1;
        Settle(window);

        if (asked != 2 || page.Screen is not ReceiptsView || footer.Content is not null || window.HoldsUnsavedWork
            || ShellCheck.Part<ContentControl>(window, "SecondFooter").Content is not null)
        {
            yield return "Receipts does not open after Leave, or keeps the buttons of Collect fee";
        }

        window.Shortcut(Key.F, ModifierKeys.Alt);
        Settle(window);

        if (page.Screen is not CollectFeeView)
        {
            yield return "Alt+F on Receipts does not go to Collect fee";
        }

        window.Go(PageId.Home);
        Settle(window);

        if (ShellCheck.Part<ContentControl>(window, "TitlePart").Content is not null)
        {
            yield return "The tabs stay on another page";
        }

        window.Close();
    }

    // UI-09: the quick search opens a receipt of any day, and Ctrl+P is its Print button.
    private static IEnumerable<string> FoundReceipt(ThemeService themes)
    {
        var till = new Till();
        var page = Fees(till, Role.Accountant);
        page.Open("Receipts");
        var view = (ReceiptsView)page.Screen;
        view.Find(till.List(new ReceiptFilter(null, null, Text: "0001")).Value.Rows.Single());
        var window = ShellCheck.Open(themes, Role.Accountant, 1366, 720, false, at => at == PageId.Fees ? page : null);
        window.Go(PageId.Fees);
        Settle(window);
        Until(() => view.IsReady);
        Settle(window);

        if (Numbers(view) != "0001" || !view.Side.IsOpen || !SettingsCheck.Words(view.Side).Any(words => words.Contains("2026-27/0001", StringComparison.Ordinal)))
        {
            yield return $"A receipt of yesterday from the search does not open: {Numbers(view)}";
        }

        if (!window.Shortcut(Key.P, ModifierKeys.Control))
        {
            yield return "Ctrl+P does not print the open receipt";
        }

        Until(() => view.IsReady);
        window.Close();
    }

    private static FeesPage Fees(Till till, Role role, ChequeBox? cheques = null)
    {
        FeesPage page = null!;
        page = new FeesPage(
        [
            new("Collect fee", () => new CollectFeeView(
                new CollectFeeParts(
                    new School(), till.Desk, till.Desk, till.Desk, till.Desk, new PrincipalApproval(new Nobody()), new School(),
                    "Sunrise Public School", till.Desk.Logged.Add),
                User(role))),
            new("Receipts", () =>
            {
                var receipts = new ReceiptsView(
                    new ReceiptParts(till, till, till.Desk, till.Desk, till.Desk, new School(), till.Desk.Logged.Add)
                    {
                        Reports = till.Books.Parts,
                    },
                    User(role));
                receipts.CollectAsked += (_, _) => page.Open("Collect fee");
                return receipts;
            }),
            new("Cheques", () => new ChequesView(cheques ?? new ChequeBox(), User(role))),
        ]);
        return page;
    }

    private static (ShellWindow Window, FeesPage Page, ReceiptsView View) OpenReceipts(
        ThemeService themes, Till till, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var page = Fees(till, role);
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Fees ? page : null);
        window.Go(PageId.Fees);
        Settle(window);
        page.Open("Receipts");
        Settle(window);
        var view = (ReceiptsView)page.Screen;
        Until(() => view.IsReady);
        Settle(window);
        return (window, page, view);
    }

    private static ReceiptListLine Line(ReceiptsView view, string number) =>
        GalleryCheck.Elements(view).OfType<ListTable>().Single().Items.Cast<ReceiptListLine>().Single(line => line.Number == number);

    // The last four figures of each number, in the order of the table.
    private static string Numbers(ReceiptsView view) => string.Join(' ', GalleryCheck.Elements(view).OfType<ListTable>()
        .SelectMany(table => table.Items.Cast<ReceiptListLine>()).Select(line => line.Number[^4..]));

    private static void OpenReceipt(ReceiptsView view, string number)
    {
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
        table.SelectedItem = Line(view, number);
        table.UpdateLayout();

        // Beside an open panel the table is narrow and short: a row out of view is drawn only when it is scrolled to.
        if (table.ItemContainerGenerator.ContainerFromItem(table.SelectedItem) is null)
        {
            table.ScrollIntoView(table.SelectedItem);
            table.UpdateLayout();
        }

        var row = (DataGridRow?)table.ItemContainerGenerator.ContainerFromItem(table.SelectedItem)
            ?? throw new InvalidOperationException(
                $"Receipt {number} has no row on show: the table is {table.ActualWidth:0} x {table.ActualHeight:0}, {table.Items.Count} rows, "
                + $"selected {table.SelectedIndex}, rows made: {table.ItemContainerGenerator.Status}");
        row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Settle(Window.GetWindow(view)!);
    }

    /// <summary>Four made-up receipts, the oldest of yesterday, with the real rule for cancelling.</summary>
    private sealed class Till : IReceiptRecords, IRefundStore
    {
        private static readonly DateOnly Today = new School().Today;

        private readonly List<ReceiptRow> _rows =
        [
            new(4, "2026-27/0004", Today, "Asha Rao", "Class 1 A", Rupees(4000), PaymentMode.Cash, ReceiptStatus.Valid, "Test user", Money.Zero),
            new(3, "2026-27/0003", Today, "Venkatasubramanian Krishnamurthy", "Class 11 Science A", Rupees(1500), PaymentMode.Cheque, ReceiptStatus.Pending, "Test user", Money.Zero),
            new(2, "2026-27/0002", Today, "Asha Rao", "Class 1 A", Rupees(500), PaymentMode.Upi, ReceiptStatus.Cancelled, "Test user", Money.Zero),
            new(1, "2026-27/0001", Today.AddDays(-1), "Mohan Das", "Class 2 A", Rupees(900), PaymentMode.Cash, ReceiptStatus.Valid, "Test user", Money.Zero),
        ];

        public Till() => Books = new Books(new School(), this);

        /// <summary>One more receipt of today, of ten crore rupees less one (Issue 235: the longest total).</summary>
        public bool Huge
        {
            init
            {
                if (value)
                {
                    _rows.Insert(0, new(7, "2026-27/0005", Today, "Big Payer", "Class 3 A", Rupees(9_99_99_999), PaymentMode.Cash, ReceiptStatus.Valid, "Test user", Money.Zero));
                }
            }
        }

        public Desk Desk { get; } = new();

        public Books Books { get; }

        /// <summary>The school asks a late fine.</summary>
        public bool HasLateFine { get; init; } = true;

        /// <summary>Two more, for sorting: 10000 of Class 2, and 9999 of Class 10.</summary>
        public void Grow() => _rows.AddRange(
        [
            new(6, "2026-27/10000", Today, "Sorted One", "Class 2 A", Rupees(100), PaymentMode.Cash, ReceiptStatus.Valid, "Test user", Money.Zero, 5),
            new(5, "2026-27/9999", Today, "Sorted Two", "Class 10 A", Rupees(100), PaymentMode.Cash, ReceiptStatus.Valid, "Test user", Money.Zero, 13),
        ]);

        public bool IsEmpty { get; init; }

        public bool Fails { get; init; }

        public string? Problem { get; set; }

        public ReceiptFilter? Asked { get; private set; }

        public List<(long Id, string Reason)> Cancelled { get; } = [];

        public Result<ReceiptList> List(ReceiptFilter filter)
        {
            Asked = filter;

            return Fails
                ? Result.Failure<ReceiptList>(new AppError(AppErrorKind.Outside, Busy))
                : Result.Success(new ReceiptList(
                    IsEmpty ? [] : [.. _rows.Where(row => !(row.Date < filter.From) && !(row.Date > filter.To)
                        && (filter.PaidBy is null || row.PaidBy == filter.PaidBy) && (filter.Status is null || row.Status == filter.Status)
                        && $"{row.Number} {row.Student}".Contains(filter.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase))],
                    !IsEmpty));
        }

        public Result<ReceiptDetails> Read(long receiptId, CurrentUser user)
        {
            var row = _rows.Single(one => one.Id == receiptId);
            var at = new DateTimeOffset(row.Date.ToDateTime(new TimeOnly(11, 5)), TimeSpan.Zero);
            var lines = Lines(row);
            var history = new List<ReceiptEvent> { new(at, "Saved", row.CollectedBy, null) };

            if (row.Status == ReceiptStatus.Cancelled)
            {
                history.Add(new(at.AddMinutes(20), "Cancelled", user.Name, Cancelled.Select(one => one.Reason).LastOrDefault() ?? "Paid twice"));
            }

            return Result.Success(new ReceiptDetails(
                row,
                new ReceiptSnapshot(
                    row.Number, row.Date, "2026-27", "2026-27",
                    new SchoolSnapshot("Sunrise Public School", null, "MG Road, Pune", null, "9876543210", null, null, null, "Authorised signature"),
                    new StudentSnapshot(row.Student, null, "2026/1", row.Class, null), lines, row.Total.Paise, 80000, row.PaidBy, null, row.CollectedBy),
                history,
                CancelReceiptAction.Refusal(user, new CancelFacts(row.Status, row.Refunded > Money.Zero, at, false), Today, TimeZoneInfo.Utc),
                RefundRefusal: RefundRules.Refusal(user, row.Status, row.Total - row.Refunded),
                Refunds: [.. Refunds.Where(refund => refund.Asked.ReceiptId == receiptId).Select(refund => refund.Saved)]));
        }

        private static ReceiptSnapshotLine[] Lines(ReceiptRow row) => row.Total == Rupees(4000)
            ?
            [
                new("Tuition", null, "December 2026", 250000, 0), new("Transport", null, "December 2026", 120000, 0),
                new("Exam", null, "December 2026", 30000, 0),
            ]
            : [new("Tuition", null, "December 2026", row.Total.Paise, 0)];

        public List<(RefundMoney Asked, SavedRefund Saved)> Refunds { get; } = [];

        // The lines of a receipt are numbered from ten times its id.
        public Result<RefundDetails> ReadRefund(long receiptId, CurrentUser user)
        {
            var row = _rows.Single(one => one.Id == receiptId);

            return Result.Success(new RefundDetails(
                row,
                [.. Lines(row).Select((line, i) => new RefundableLine(
                    (receiptId * 10) + i, line.Fee, line.Period, new Money(line.AmountPaise),
                    Refunds.SelectMany(refund => refund.Asked.Lines).Where(back => back.ReceiptLineId == (receiptId * 10) + i)
                        .Aggregate(Money.Zero, (sum, back) => sum + back.Amount)))],
                RefundRules.Refusal(user, row.Status, row.Total - row.Refunded),
                HasLateFine));
        }

        public Result<SavedRefund> Save(RefundMoney refund, CurrentUser user)
        {
            if (Problem is not null)
            {
                return Result.Failure<SavedRefund>(new AppError(AppErrorKind.Rule, Problem));
            }

            var at = _rows.FindIndex(row => row.Id == refund.ReceiptId);
            var row = _rows[at];
            var total = refund.Lines.Aggregate(Money.Zero, (sum, line) => sum + line.Amount);
            var number = $"2026-27/R-{Refunds.Count + 1:0000}";
            var saved = new SavedRefund(Refunds.Count + 1, number, new RefundSnapshot(
                number, Today, "2026-27", row.Number, row.Date,
                new SchoolSnapshot("Sunrise Public School", null, "MG Road, Pune", null, "9876543210", null, null, null, "Authorised signature"),
                new StudentSnapshot(row.Student, null, "2026/1", row.Class, null),
                [.. refund.Lines.Select(line => new RefundSnapshotLine(
                    Lines(row)[line.ReceiptLineId % 10].Fee, null, "December 2026", line.Amount.Paise, line.Effect))],
                total.Paise, refund.PaidBy, refund.Reference, refund.Reason, user.Name));
            Refunds.Add((refund, saved));
            _rows[at] = row with { Refunded = row.Refunded + total };
            return Result.Success(saved);
        }

        public Result<ReceiptRow> Cancel(long receiptId, string reason, CurrentUser user)
        {
            if (Problem is not null)
            {
                return Result.Failure<ReceiptRow>(new AppError(AppErrorKind.Rule, Problem));
            }

            Cancelled.Add((receiptId, reason));
            var at = _rows.FindIndex(row => row.Id == receiptId);
            _rows[at] = _rows[at] with { Status = ReceiptStatus.Cancelled };
            return Result.Success(_rows[at]);
        }
    }
}
