using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.DailyBook;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI22_DailyBook;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>UI-22 and UI-23 on a made-up day. The sums are checked in DailyBookTests and CashBookTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> DailyBookPage(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(BookLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(BookLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(BookLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(BookDays(themes));
        problems.AddRange(BookExpense(themes));
        problems.AddRange(BookEscapeKeepsPanel(themes));
        problems.AddRange(BookCancel(themes));
        problems.AddRange(BookEarlierDay(themes));
        problems.AddRange(BookRefused(themes));
        problems.AddRange(BookCount(themes, folder));
        problems.AddRange(BookReopen(themes));
        problems.AddRange(BookPrint(themes));
        problems.AddRange(BookBusy(themes));
        problems.AddRange(BookHalfWidth(themes));
        problems.AddRange(BookDrawersBeside(themes));
        return problems;
    }

    // 2 pictures: the day, and the expense drawer filled in.
    private static IEnumerable<string> BookLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var name = $"book-{theme}-{width}";
        var (window, view) = OpenBook(themes, new Book(), Role.Accountant, width, height, theme == AppTheme.Dark);
        var problems = new List<string>();

        void Picture(string part)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"{name} {part}: {problem}"));

            if (((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                problems.Add($"{name} {part}: the whole page scrolls");
            }

            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
        }

        // The buttons are in the footer, which never scrolls away.
        if (!view.MainButton!.IsVisible || !view.SecondButton!.IsVisible)
        {
            problems.Add($"{name}: Add expense or Cash to bank is not in the footer");
        }

        Picture("day");
        ShellCheck.Click(view.MainButton!);
        Until(() => view.IsReady && view.Side.IsOpen);
        Settle(window);
        Named<TextBox>(view, "ExpensePaidTo").Text = "Power company";
        Named<MoneyBox>(view, "BookAmount").Text = "800";
        Picture("expense");
        view.Side.AskToLeave = _ => true;
        window.AskToLeave = () => true;
        window.Close();
        return problems;
    }

    // The cash, and the money that does not touch it, are what the worked example of TEST_PLAN.md says.
    private static IEnumerable<string> BookDays(ThemeService themes)
    {
        var (window, view) = OpenBook(themes, new Book(), Role.Accountant);
        var words = SettingsCheck.Words(view);

        foreach (var expected in new[]
        {
            "Money in", "Money out", "Opening cash", "₹10,000", "Expected cash", "₹10,700", "Cheques pending (not received yet)", "₹3,000",
            "Cheques cleared", "₹2,500", "UPI received", "₹1,500", "UPI paid out", "₹300", "UPI net", "₹1,200", "Receipt 2026-27/0001", "Pending", "Cleared",
        })
        {
            if (!words.Contains(expected))
            {
                yield return $"The daily book does not say \"{expected}\"";
            }
        }

        if (ShellCheck.Part<TextBlock>(window, "StatusLine").Text != "Expected cash: ₹10,700")
        {
            yield return $"The footer says \"{ShellCheck.Part<TextBlock>(window, "StatusLine").Text}\" of the cash";
        }

        // The day before has nothing, and tomorrow cannot be chosen.
        if (Named<Button>(view, "DayAfter").IsEnabled)
        {
            yield return "The day after today can be chosen";
        }

        ShellCheck.Click(Named<Button>(view, "DayBefore"));
        Until(() => view.IsReady && SettingsCheck.Words(view).Contains(DailyBookView.NothingIn));
        Settle(window);

        if (!SettingsCheck.Words(view).Contains(DailyBookView.NothingOut) || !Named<Button>(view, "DayAfter").IsEnabled
            || view.Date != new DateOnly(2026, 12, 23))
        {
            yield return "A day with nothing does not say so, or the arrows do not work";
        }

        // BUG-166: the arrow that reaches today is switched off, and the keyboard goes to the other one.
        Named<Button>(view, "DayAfter").Focus();
        ShellCheck.Click(Named<Button>(view, "DayAfter"));
        Until(() => view.IsReady);
        Settle(window);

        if (!IsOn(window, Named<Button>(view, "DayBefore")))
        {
            yield return "The keyboard is lost when the arrow reaches today";
        }

        window.Close();
    }

    private static IEnumerable<string> BookExpense(ThemeService themes)
    {
        var book = new Book();
        var (window, view) = OpenBook(themes, book, Role.Accountant);
        ShellCheck.Click(view.MainButton!);
        Until(() => view.IsReady && view.Side.IsOpen);
        Settle(window);

        // Nothing chosen: the first problem is said under its box, and nothing is saved.
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady);
        Settle(window);

        if (book.Expenses.Count > 0 || !SettingsCheck.Words(view).Contains(DailyBookRules.NoCategory))
        {
            yield return "An expense without a category is saved, or the problem is not said";
        }

        Pick(Named<ComboBox>(view, "ExpenseCategory"), "Electricity");
        Named<TextBox>(view, "ExpensePaidTo").Text = " Power  company ";
        Named<MoneyBox>(view, "BookAmount").Text = "800";

        // BUG-164: an empty date box is said, and nothing crashes.
        Named<DatePicker>(view, "ExpenseDate").SelectedDate = null;
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady);
        Settle(window);

        if (book.Expenses.Count > 0 || !SettingsCheck.Words(view).Contains(DailyBookRules.NoDate))
        {
            yield return "An expense without a date is saved, or the problem is not said";
        }

        Named<DatePicker>(view, "ExpenseDate").SelectedDate = new DateTime(2026, 12, 24);
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady && !view.Side.IsOpen);
        Settle(window);

        if (book.Expenses.Count != 1 || book.Expenses[0].Amount != Money.FromRupees(800) || book.Expenses[0].Mode != PaymentMode.Cash
            || book.Expenses[0].CategoryId != 1 || Named<MessageBar>(view, "BookMessage").Text != "Expense 2026-27/E-0001 saved: ₹800.")
        {
            yield return $"A saved expense is not sent or said: \"{Named<MessageBar>(view, "BookMessage").Text}\"";
        }

        // Cash to the bank.
        ShellCheck.Click(view.SecondButton!);
        Until(() => view.IsReady && view.Side.IsOpen);
        Settle(window);
        Named<MoneyBox>(view, "BookAmount").Text = "5000";
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady && !view.Side.IsOpen);

        if (book.Movements is not [{ Kind: MovementKind.ToBank } moved] || moved.Amount != Money.FromRupees(5000))
        {
            yield return "Cash to the bank is not sent";
        }

        view.Side.AskToLeave = _ => true;
        window.AskToLeave = () => true;
        window.Close();
    }

    private static IEnumerable<string> BookCancel(ThemeService themes)
    {
        var book = new Book();
        var (window, view) = OpenBook(themes, book, Role.Principal);
        var cancels = CancelButtons(view);

        // The expense and the cash to the bank can be cancelled. Receipts and refunds are cancelled elsewhere.
        if (cancels.Count != 3 || cancels.Any(button => !AutomationProperties.GetName(button).StartsWith("Cancel ", StringComparison.Ordinal)))
        {
            yield return $"The Cancel buttons of the day are {cancels.Count}";
            window.Close();
            yield break;
        }

        ShellCheck.Click(cancels.First(button => AutomationProperties.GetName(button).Contains("2026-27/E-0001", StringComparison.Ordinal)));
        Until(() => view.IsReady && view.Side.IsOpen);
        Settle(window);

        // A reason is needed, and it is said under its box.
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady);

        if (book.CancelledExpenses.Count > 0 || !SettingsCheck.Words(view).Contains(DailyBookRules.NoReason))
        {
            yield return "An expense is cancelled without a reason";
        }

        Named<TextBox>(view, "CancelReason").Text = "Typed twice";
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady && !view.Side.IsOpen);

        if (!book.CancelledExpenses.SequenceEqual([(1L, "Typed twice")]))
        {
            yield return "A cancelled expense is not sent with its reason";
        }

        window.Close();
    }

    // The accountant cannot cancel what was made on an earlier day, so the buttons are not there.
    private static IEnumerable<string> BookEarlierDay(ThemeService themes)
    {
        var (window, view) = OpenBook(themes, new Book { Refusal = DailyBookRules.OnlyToday }, Role.Accountant);

        if (CancelButtons(view).Count > 0)
        {
            yield return "The accountant has Cancel buttons for entries of an earlier day";
        }

        window.Close();
    }

    // BUG-168: a save that is refused gives the keyboard back, also when no box is at fault.
    private static IEnumerable<string> BookRefused(ThemeService themes)
    {
        var (window, view) = OpenBook(themes, new Book { Closed = true }, Role.Accountant);
        ShellCheck.Click(view.SecondButton!);
        Until(() => view.IsReady && view.Side.IsOpen);
        Settle(window);
        Named<MoneyBox>(view, "BookAmount").Text = "100";
        Named<Button>(view, "SaveBookEntry").Focus();
        ShellCheck.Click(Named<Button>(view, "SaveBookEntry"));
        Until(() => view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains(DailyBookRules.MoveClosed) || !IsOn(window, Named<Button>(view, "SaveBookEntry")))
        {
            yield return "A refused save is not said, or the keyboard is lost";
        }

        view.Side.AskToLeave = _ => true;
        window.AskToLeave = () => true;
        window.Close();
    }

    // UI-24. 2 pictures: the drawer with a gap, and the counted day.
    private static IEnumerable<string> BookCount(ThemeService themes, string folder)
    {
        var book = new Book();
        var (window, view) = OpenBook(themes, book, Role.Accountant);
        var problems = new List<string>();

        void Picture(string part)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"book {part}: {problem}"));
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"book-Light-1366-{part}.png"));
        }

        if (!Named<Button>(view, "CountCash").IsVisible || Named<Button>(view, "ReopenDay").IsVisible)
        {
            problems.Add("The accountant has no Count cash button, or has Reopen day");
        }

        ShellCheck.Click(Named<Button>(view, "CountCash"));
        Until(() => view.IsReady && view.Counting.IsOpen);
        Settle(window);

        // A typed total stands for itself, and the notes give a total of their own.
        Named<TextBox>(view, "Count500").Text = "2";
        Named<MoneyBox>(view, "CountTotal").Text = "99";

        if (Named<TextBox>(view, "Count500").Text.Length > 0)
        {
            problems.Add("A typed total leaves the notes filled");
        }

        Named<TextBox>(view, "Count500").Text = "21";
        Named<MoneyBox>(view, "CountCoins").Text = "0";

        if (Named<MoneyBox>(view, "CountTotal").Amount != Money.FromRupees(10500)
            || Named<TextBlock>(view, "CountGap").Text != "Gap: ₹200 short")
        {
            problems.Add($"The notes add up to \"{Named<MoneyBox>(view, "CountTotal").Text}\", gap \"{Named<TextBlock>(view, "CountGap").Text}\"");
        }

        // A gap needs a note, and it is said under its box.
        ShellCheck.Click(Named<Button>(view, "SaveCount"));
        Until(() => view.IsReady);
        Settle(window);

        if (book.Counted is not null || !SettingsCheck.Words(view).Contains(CountCashRules.NeedsNote(Money.FromRupees(-200))))
        {
            problems.Add("A count with a gap and no note is saved, or the problem is not said");
        }

        Named<TextBox>(view, "CountNote").Text = "Change given by mistake";
        Picture("count");
        ShellCheck.Click(Named<Button>(view, "SaveCount"));
        Until(() => view.IsReady && !view.Counting.IsOpen && Named<MessageBar>(view, "BookMessage").Text.Length > 0);
        Settle(window);

        if (book.Counted is not { } counted || counted.Counted != Money.FromRupees(10500)
            || Named<MessageBar>(view, "BookMessage").Text != "The day is closed. Counted ₹10,500. ₹200 short."
            || Named<Button>(view, "CountCash").IsVisible || !SettingsCheck.Words(view).Contains("Counted cash"))
        {
            problems.Add($"A closed day is not sent or shown: \"{Named<MessageBar>(view, "BookMessage").Text}\"");
        }

        Picture("counted");
        window.Close();
        return problems;
    }

    // Only the principal reopens a counted day, with a reason.
    private static IEnumerable<string> BookReopen(ThemeService themes)
    {
        var book = new Book { Counted = new NewCount(new DateOnly(2026, 12, 24), Money.FromRupees(10700)) };
        var (window, view) = OpenBook(themes, book, Role.Principal);

        if (!Named<Button>(view, "ReopenDay").IsVisible || Named<Button>(view, "CountCash").IsVisible)
        {
            yield return "The principal cannot reopen a counted day";
        }

        // Home's "Count cash" on a counted day only says so, and leaves the keyboard on Close (BUG-206).
        _ = view.OpenCountAsync();
        Until(() => view.IsReady && view.Counting.IsOpen);
        Settle(window);

        if (FocusManager.GetFocusedElement(window) is not Button { Name: "PART_Close" })
        {
            yield return $"On a counted day the keyboard is not on Close: {FocusManager.GetFocusedElement(window)}";
        }

        view.Counting.RequestClose();

        ShellCheck.Click(Named<Button>(view, "ReopenDay"));
        Until(() => view.IsReady && view.Counting.IsOpen);
        Settle(window);
        ShellCheck.Click(Named<Button>(view, "SaveCount"));
        Until(() => view.IsReady);

        if (book.Counted is null || !SettingsCheck.Words(view).Contains(DailyBookRules.NoReason))
        {
            yield return "A day is reopened without a reason";
        }

        Named<TextBox>(view, "ReopenReason").Text = "A late fee";
        ShellCheck.Click(Named<Button>(view, "SaveCount"));
        Until(() => view.IsReady && !view.Counting.IsOpen);
        Until(() => view.IsReady && Named<Button>(view, "CountCash").IsVisible);

        if (book.Counted is not null)
        {
            yield return "A reopened day is not sent";
        }

        window.Close();
    }

    // A day that could not be read can be tried again, and the keyboard is not lost.
    private static IEnumerable<string> BookBusy(ThemeService themes)
    {
        var book = new Book { Fails = true };
        var view = new DailyBookView(book, User(Role.Accountant), book, new Books(new School()).Parts);
        var window = ShellCheck.Open(themes, Role.Accountant, 1366, 720, false, at => at == PageId.DailyBook ? view : null);
        window.Go(PageId.DailyBook);

        // The page reads only once it is loaded, and it says it is ready before then too.
        Until(() => view.IsReady && Below(view).OfType<Button>().Any(button => button.Name == "TryAgain"));
        Settle(window);
        book.Fails = false;
        var again = Named<Button>(view, "TryAgain");
        again.Focus();
        ShellCheck.Click(again);
        Until(() => view.IsReady && SettingsCheck.Words(view).Contains("Expected cash"));
        Settle(window);

        if (!IsOn(window, Named<Button>(view, "DayBefore")))
        {
            yield return "After Try again on the daily book the keyboard is lost";
        }

        window.Close();
    }

    // Print on UI-22 prints the day on the screen.
    private static IEnumerable<string> BookPrint(ThemeService themes)
    {
        var books = new Books(new School());
        var (window, view) = OpenBook(themes, new Book(), Role.Accountant, reports: books.Parts);
        window.Shortcut(Key.P, ModifierKeys.Control);
        Until(() => view.IsReady && view.Export!.IsOpen);
        Settle(window);

        if (view.PrintButton != view.Export!.PrintNow)
        {
            yield return "Print of the drawer is not the page's Print while it is open";
        }

        ShellCheck.Click(view.PrintButton!);
        Until(() => view.IsReady && !view.Export.IsOpen);
        Settle(window);

        if (books.Printed is not (_, { Title: "Daily book", About: "24 Dec 2026", Rows.Count: 10 })
            || !SettingsCheck.Words(view).Contains("Sent to the printer: Daily book.")
            || !IsOn(window, Named<Button>(view, "PrintBook")))
        {
            yield return $"The day is not printed: {books.Printed?.Table.Title}, {books.Printed?.Table.Rows.Count} rows";
        }

        window.Close();
    }

    // Issue 253 (DEC-155): the Daily book in a window of half a screen and in the smallest one, with the page and with the drawer for an expense
    // open: no sideways scroll bar, nothing past the right edge, nothing cut, no dots, no word broken. In a wide window (1366) it looks as before:
    // the day and its buttons on one row, and the money in beside the money out.
    // BUG-797: in a window of about half of a 1920 screen each drawer (expense, count cash, print) takes its 430 and the page stops where it starts:
    // nothing of the day, its buttons or its amounts stands under the drawer.
    private static IEnumerable<string> BookDrawersBeside(ThemeService themes)
    {
        foreach (var (which, width) in new[] { "expense", "count cash", "print" }.SelectMany(one => new[] { 900, 960, 1100 }.Select(wide => (one, wide))))
        {
            var (window, view) = OpenBook(themes, new Book(), Role.Accountant, width, 720);

            if (which == "expense")
            {
                ShellCheck.Click(view.MainButton!);
                Until(() => view.IsReady && view.Side.IsOpen);
            }
            else if (which == "count cash")
            {
                _ = view.OpenCountAsync();
                Until(() => view.IsReady && view.Counting.IsOpen);
            }
            else
            {
                window.Shortcut(Key.P, ModifierKeys.Control);
                Until(() => view.IsReady && view.Export!.IsOpen);
            }

            Settle(window);
            var drawer = GalleryCheck.Elements(view).OfType<Drawer>().First(one => one.IsOpen);
            var left = drawer.TranslatePoint(default, view).X;

            // A page too narrow for the list beside the drawer gives the drawer the whole page, as on the other pages.
            if (drawer.ActualWidth >= view.ActualWidth - 1)
            {
                window.Close();
                continue;
            }

            foreach (var part in GalleryCheck.Elements(view).OfType<FrameworkElement>()
                .Where(one => one.IsVisible && one.ActualWidth > 0 && (one is TextBlock || one is Button || one is DatePicker) && !drawer.IsAncestorOf(one)))
            {
                var right = part.TranslatePoint(new Point(part.ActualWidth, 0), view).X;

                if (right > left + 1)
                {
                    yield return $"Daily book, {which} drawer open, at {width} wide: {part.GetType().Name} {(part as TextBlock)?.Text ?? (part as Button)?.Content as string ?? part.Name} stands under the drawer ({right:0} past {left:0})";
                }
            }

            // A part of the day's row that goes onto a second row starts at the left edge, like the first (the space stands on the right of each part).
            var head = (Panel)Named<DatePicker>(view, "BookDay").Parent;
            var parts = head.Children.OfType<FrameworkElement>().Where(one => one.IsVisible).ToList();

            foreach (var part in parts.Where(one => one.TranslatePoint(default, view).Y > parts[0].TranslatePoint(default, view).Y + 2))
            {
                if (Math.Abs(part.TranslatePoint(default, view).X - parts[0].TranslatePoint(default, view).X) > 1)
                {
                    yield return $"Daily book, {which} drawer open, at {width} wide: {part.Name} starts its second row away from the left edge";
                }
            }

            window.Close();
        }
    }

    private static IEnumerable<string> BookHalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1366, 720)))
        {
            foreach (var drawer in new[] { false, true })
            {
                var (window, view) = OpenBook(themes, new Book(), Role.Accountant, width, height);
                var where = $"Daily book{(drawer ? ", expense drawer open" : string.Empty)}, at {width} wide";

                if (drawer)
                {
                    ShellCheck.Click(view.MainButton!);
                    Until(() => view.IsReady && view.Side.IsOpen);
                    Settle(window);
                }

                foreach (var problem in HalfWidthProbe.Problems(window, view, where))
                {
                    yield return problem;
                }

                foreach (var problem in StaffCheck.BrokenWords(view, where))
                {
                    yield return problem;
                }

                if (width == 1366 && !drawer)
                {
                    var day = Named<DatePicker>(view, "BookDay");
                    var after = Named<Button>(view, "DayAfter");
                    var words = GalleryCheck.Elements(view).OfType<TextBlock>().Where(one => one.IsVisible).ToList();
                    var moneyIn = words.FirstOrDefault(one => one.Text == "Money in");
                    var moneyOut = words.FirstOrDefault(one => one.Text == "Money out");

                    if (Math.Abs(day.TranslatePoint(default, view).Y - after.TranslatePoint(default, view).Y) > 2)
                    {
                        yield return $"{where}: the day and its buttons are not on one row, as before";
                    }

                    if (moneyIn is null || moneyOut is null || Math.Abs(moneyIn.TranslatePoint(default, view).Y - moneyOut.TranslatePoint(default, view).Y) > 2)
                    {
                        yield return $"{where}: the money in and the money out are not side by side, as before";
                    }
                }

                // BUG-848: at 546 wide "Print" stands on the same row as "Count cash" (the last part keeps nothing on its right).
                if (width == 546 && !drawer)
                {
                    var count = Named<Button>(view, "CountCash");
                    var print = Named<Button>(view, "PrintBook");

                    if (!count.IsVisible || !print.IsVisible)
                    {
                        yield return $"{where}: Count cash or Print is not shown";
                    }
                    else if (Math.Abs(count.TranslatePoint(default, view).Y - print.TranslatePoint(default, view).Y) > 2)
                    {
                        yield return $"{where}: Print wraps to a second row that it does not need (BUG-848)";
                    }
                }

                window.Close();
            }
        }
    }

    private static List<Button> CancelButtons(DailyBookView view) =>
        [.. GalleryCheck.Elements(view).OfType<Button>().Where(button => Equals(button.Content, "Cancel") && button.IsVisible)];

    private static (ShellWindow Window, DailyBookView View) OpenBook(
        ThemeService themes, Book book, Role role, int width = 1366, int height = 720, bool dark = false,
        ReportParts? reports = null)
    {
        var view = new DailyBookView(book, User(role), book, reports ?? new Books(new School()).Parts);
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.DailyBook ? view : null);
        window.Go(PageId.DailyBook);
        Until(() => view.IsReady && SettingsCheck.Words(view).Contains("Expected cash"));
        Settle(window);
        return (window, view);
    }

    /// <summary>The day of the worked example in TEST_PLAN.md, in memory. Today is 24 December 2026.</summary>
    private sealed class Book : IDailyBookStore, IClock
    {
        private static readonly ModeTotals None = new(Money.Zero, Money.Zero);

        public DateTimeOffset UtcNow => new(2026, 12, 24, 6, 0, 0, TimeSpan.Zero);

        public DateOnly Today => new(2026, 12, 24);

        /// <summary>Why nothing can be cancelled, or null.</summary>
        public string? Refusal { get; init; }

        /// <summary>Today's count is closed, so no cash can be added.</summary>
        public bool Closed { get; init; }

        /// <summary>Today's count, or null while today is open.</summary>
        public NewCount? Counted { get; set; }

        public List<NewExpense> Expenses { get; } = [];

        public List<NewCashMovement> Movements { get; } = [];

        public List<(long Id, string Reason)> CancelledExpenses { get; } = [];

        public Result<IReadOnlyList<CashDayFlag>> CashDays(DateOnly from, CurrentUser user) =>
            Result.Success<IReadOnlyList<CashDayFlag>>([]);

        /// <summary>The data is busy, so no day can be read.</summary>
        public bool Fails { get; set; }

        public Result<DailyBookDay> Read(DateOnly date, CurrentUser user)
        {
            if (Fails)
            {
                return Result.Failure<DailyBookDay>(new AppError(AppErrorKind.Outside, "The data is busy."));
            }

            if (date != Today)
            {
                return Result.Success(new DailyBookDay(
                    date, Money.FromRupees(10700), [], Money.Zero, Money.Zero, Money.FromRupees(10700), None, None, None,
                    Money.Zero, Money.Zero, null));
            }

            static Money R(long rupees) => Money.FromRupees(rupees);

            BookEntry Entry(BookSource source, long id, string number, string about, PaymentMode mode, long rupees, bool isIn, bool inCash, string tag = "", bool cancels = false) =>
                new(source, id, number, about, mode, R(rupees), isIn, inCash, false, tag, cancels ? Refusal : string.Empty);

            return Result.Success(new DailyBookDay(
                date,
                R(10000),
                [
                    Entry(BookSource.Receipt, 1, "2026-27/0001", "Asha Rao", PaymentMode.Cash, 4000, true, true),
                    Entry(BookSource.Receipt, 2, "2026-27/0002", "Dev Shah", PaymentMode.Cash, 2000, true, true),
                    Entry(BookSource.Receipt, 3, "2026-27/0003", "Ira Nair", PaymentMode.Upi, 1500, true, false),
                    Entry(BookSource.Receipt, 4, "2026-27/0004", "Zoya Mirza", PaymentMode.Cheque, 3000, true, false, "Pending"),
                    Entry(BookSource.Receipt, 5, "2026-27/0000", "Tara Bose", PaymentMode.Cheque, 2500, true, false, "Cleared"),
                    Entry(BookSource.CashMovement, 1, string.Empty, "Cash added", PaymentMode.Cash, 1000, true, true, cancels: true),
                    Entry(BookSource.Refund, 1, "2026-27/R-0001", "Pooja Iyer", PaymentMode.Cash, 500, false, true),
                    Entry(BookSource.Expense, 1, "2026-27/E-0001", "Electricity: Power company", PaymentMode.Cash, 800, false, true, cancels: true),
                    Entry(BookSource.Expense, 2, "2026-27/E-0002", "Repairs: Sharma Hardware", PaymentMode.Upi, 300, false, false),
                    Entry(BookSource.CashMovement, 2, string.Empty, "Cash to bank", PaymentMode.Cash, 5000, false, true, cancels: true),
                ],
                R(7000), R(6300), R(10700), new ModeTotals(R(1500), R(300)), None, None, R(2500), R(3000),
                Counted is { } count ? new CashCount(count.Counted, count.Counted - R(10700), count.Note) : null));
        }

        public Result<IReadOnlyList<DailyBookDay>> ReadDays(DateOnly from, DateOnly to, CurrentUser user) =>
            Result.Success<IReadOnlyList<DailyBookDay>>([Read(from, user).Value]);

        public Result<IReadOnlyList<ExpenseCategory>> Categories() =>
            Result.Success<IReadOnlyList<ExpenseCategory>>([new(1, "Electricity"), new(2, "Repairs"), new(3, "Stationery")]);

        public Result<SavedExpense> AddExpense(NewExpense expense, CurrentUser user)
        {
            Expenses.Add(expense);
            return Result.Success(new SavedExpense(Expenses.Count, $"2026-27/E-{Expenses.Count:D4}"));
        }

        public Result<long> AddMovement(NewCashMovement movement, CurrentUser user)
        {
            if (Closed)
            {
                return Result.Failure<long>(new AppError(AppErrorKind.Rule, DailyBookRules.MoveClosed));
            }

            Movements.Add(movement);
            return Result.Success((long)Movements.Count);
        }

        public Result<bool> CancelExpense(long id, string reason, CurrentUser user)
        {
            CancelledExpenses.Add((id, reason));
            return Result.Success(true);
        }

        public Result<bool> CancelMovement(long id, string reason, CurrentUser user) => Result.Success(true);

        public Result<CashCount> CloseDay(NewCount count, CurrentUser user)
        {
            var gap = count.Counted - Money.FromRupees(10700);

            if (gap != Money.Zero && count.Note is null)
            {
                return Result.Failure<CashCount>(new AppError(AppErrorKind.Rule, CountCashRules.NeedsNote(gap)));
            }

            Counted = count;
            return Result.Success(new CashCount(count.Counted, gap, count.Note));
        }

        public Result<bool> ReopenDay(DateOnly date, string reason, CurrentUser user)
        {
            Counted = null;
            return Result.Success(true);
        }
    }
}
