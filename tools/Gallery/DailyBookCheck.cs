using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        problems.AddRange(BookCancel(themes));
        problems.AddRange(BookEarlierDay(themes));
        problems.AddRange(BookRefused(themes));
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
            "Cheques cleared", "₹2,500", "UPI", "₹1,500", "Receipt 2026-27/0001", "Pending", "Cleared",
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

        if (!SettingsCheck.Words(view).Contains(DailyBookRules.CountClosed) || !IsOn(window, Named<Button>(view, "SaveBookEntry")))
        {
            yield return "A refused save is not said, or the keyboard is lost";
        }

        view.Side.AskToLeave = _ => true;
        window.AskToLeave = () => true;
        window.Close();
    }

    private static List<Button> CancelButtons(DailyBookView view) =>
        [.. GalleryCheck.Elements(view).OfType<Button>().Where(button => Equals(button.Content, "Cancel") && button.IsVisible)];

    private static (ShellWindow Window, DailyBookView View) OpenBook(
        ThemeService themes, Book book, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var view = new DailyBookView(book, User(role), book);
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.DailyBook ? view : null);
        window.Go(PageId.DailyBook);
        Until(() => view.IsReady && SettingsCheck.Words(view).Contains("Expected cash"));
        Settle(window);
        return (window, view);
    }

    /// <summary>The day of the worked example in TEST_PLAN.md, in memory. Today is 24 December 2026.</summary>
    private sealed class Book : IDailyBookStore, IClock
    {
        public DateTimeOffset UtcNow => new(2026, 12, 24, 6, 0, 0, TimeSpan.Zero);

        public DateOnly Today => new(2026, 12, 24);

        /// <summary>Why nothing can be cancelled, or null.</summary>
        public string? Refusal { get; init; }

        /// <summary>Today's count is closed, so no cash can be added.</summary>
        public bool Closed { get; init; }

        public List<NewExpense> Expenses { get; } = [];

        public List<NewCashMovement> Movements { get; } = [];

        public List<(long Id, string Reason)> CancelledExpenses { get; } = [];

        public Result<DailyBookDay> Read(DateOnly date, CurrentUser user)
        {
            if (date != Today)
            {
                return Result.Success(new DailyBookDay(
                    date, Money.FromRupees(10700), [], Money.Zero, Money.Zero, Money.FromRupees(10700), Money.Zero, Money.Zero, Money.Zero,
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
                R(7000), R(6300), R(10700), R(1500), Money.Zero, Money.Zero, R(2500), R(3000), null));
        }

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
                return Result.Failure<long>(new AppError(AppErrorKind.Rule, DailyBookRules.CountClosed));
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
    }
}
