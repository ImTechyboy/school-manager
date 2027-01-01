using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Fees;

namespace SchoolManager.Gallery;

/// <summary>TEST-089 to TEST-092 and the rest of UI-14. The saving itself is checked in ReceiptRepositoryTests.</summary>
internal static partial class StudentsCheck
{
    private const string Busy = "The data is busy. Please try again.";
    private const string NoPaper = "The printer is off.";

    private static readonly CurrentUser Head = new(1, "Asha Principal", Role.Principal);

    private static IEnumerable<string> CollectFees(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(CollectLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(CollectLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(CollectLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(CollectByKeyboard(themes, folder));
        problems.AddRange(TooMuch(themes, folder));
        problems.AddRange(PrinterOff(themes, folder));
        problems.AddRange(MonthsAhead(themes, folder));
        problems.AddRange(WhoOwes(themes, folder));
        problems.AddRange(Refusals(themes));
        problems.AddRange(OtherDate(themes, folder));
        problems.AddRange(HalfTypedName(themes));
        problems.AddRange(HalfChosenDate(themes));
        problems.AddRange(OwnSplit(themes, folder));
        problems.AddRange(SplitTakenBack(themes));
        problems.AddRange(PickStudent(themes, folder));
        problems.AddRange(CollectButtons(themes));
        return problems;
    }

    // One row for the five buttons, every row of the table, and nothing cut off.
    private static IEnumerable<string> CollectLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var name = $"collect-{theme}-{width}";
        var (window, view) = OpenCollect(themes, new Desk(), Role.Accountant, width, height, theme == AppTheme.Dark, student: 1);
        var amount = Named<MoneyBox>(view, "AmountReceived");
        amount.Text = "4000";
        Until(() => view.IsReady);
        Settle(window);

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
        {
            yield return $"{name}: {problem}";
        }

        var items = GalleryCheck.Elements(Named<SegmentedChoice>(view, "PaidBy")).OfType<ListBoxItem>().ToList();
        var least = width == 1366 ? 120 : 100;

        if (items.Count != 5 || items.Select(item => item.TranslatePoint(default, view).Y).Distinct().Count() != 1
            || items.Any(item => item.ActualWidth < least))
        {
            yield return $"{name}: the payment buttons are {string.Join(", ", items.Select(item => $"{item.ActualWidth:0}"))} wide, or not on one row";
        }

        var table = Named<FeeTable>(view, "FeeTable");
        var above = LogicalTreeHelper.GetParent(table);

        while (above is not ScrollViewer)
        {
            above = LogicalTreeHelper.GetParent(above);
        }

        var left = (ScrollViewer)above;

        // The headings, December and its four fees.
        if (Math.Abs(table.ActualHeight - ((6 * 31) + 2)) > 1 || (width == 1366 && left.ScrollableHeight > 0.5)
            || ((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
        {
            yield return $"{name}: the table is {table.ActualHeight} high, or the page scrolls by {left.ScrollableHeight}";
        }

        var receipt = Named<ReceiptPreview>(view, "ReceiptPreview");

        if (Math.Abs(receipt.ActualWidth - 316) > 1 || (width == 1366 && Math.Abs(left.ActualWidth - 798) > 1)
            || receipt.Background.ToString() != "#FFFFFFFF")
        {
            yield return $"{name}: the columns are {left.ActualWidth} and {receipt.ActualWidth} wide, or the receipt is not white";
        }

        var status = ShellCheck.Part<TextBlock>(window, "StatusLine").Text;
        var split = ShellCheck.Part<ContentControl>(window, "SecondFooter").Content as Button;

        if (status != "Balanced: ₹4,000 / ₹4,000 ✓" || split is not { IsEnabled: false } || !view.MainButton!.IsEnabled)
        {
            yield return $"{name}: the footer shows \"{status}\", or its buttons are wrong";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));

        if (width == 1080)
        {
            left.ScrollToEnd();
            Settle(window);
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-end.png"));
        }

        LeaveCollect(window, view);
    }

    // TEST-089, and a second press of Save.
    private static IEnumerable<string> CollectByKeyboard(ThemeService themes, string folder)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Accountant);
        var student = Named<TextBox>(view, "StudentBox");
        var amount = Named<MoneyBox>(view, "AmountReceived");

        if (!IsOn(window, student) || amount.IsEnabled || view.MainButton!.IsEnabled || view.HasUnsavedWork)
        {
            yield return "Collect fee does not start with the cursor in the student box and the rest off";
        }

        student.Text = "asha";
        ShellCheck.Press(student, Key.Enter);
        Until(() => view.IsReady && amount.IsEnabled);
        Settle(window);
        var words = SettingsCheck.Words(view);

        if (student.Text != "Asha Rao (2026/1), Class 1 A" || !IsOn(window, amount) || !words.Contains("Due ₹4,800")
            || !words.Contains("Fill ₹4,800"))
        {
            yield return $"Enter does not take the student and go to the amount: {student.Text}";
        }

        amount.Text = "4000";
        desk.Slow = true;

        // The second one is pressed while the first is still saving.
        window.Shortcut(Key.S, ModifierKeys.Control);
        var isOff = !view.MainButton!.IsEnabled && !amount.IsEnabled && view.HasUnsavedWork;
        window.Shortcut(Key.S, ModifierKeys.Control);
        ShellCheck.Click(view.MainButton);
        Until(() => view.Saved is not null && view.IsReady);
        Settle(window);
        words = SettingsCheck.Words(view);

        if (!isOff || desk.Saved is not [{ } fee] || fee.Payment is not { StudentId: 1 } || fee.Payment.Amount != Rupees(4000)
            || fee.Payment.On != Today || fee.PaidBy != PaymentMode.Cash || fee.Reference is not null
            || !fee.Shown.Select(line => line.Amount).SequenceEqual([Rupees(2500), Rupees(1200), Rupees(300), Rupees(0)]))
        {
            yield return $"₹4,000 typed with the keyboard saved {desk.Saved.Count} receipts";
        }

        if (desk.Prints is not [{ Duplicate: false, Saved.Number: "2026-27/0001" }] || !words.Contains("Receipt 2026-27/0001")
            || !words.Contains(CollectFeeView.Printed) || !words.Contains("Balance still due: ₹800") || !words.Contains("Receipt no. 2026-27/0001")
            || view.MainButton is not null || view.HasUnsavedWork || !IsOn(window, Named<Button>(view, "NextStudent")))
        {
            yield return $"The page after saving is not right: {string.Join(" / ", words)}";
        }

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"collect saved: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-saved.png"));
        ShellCheck.Click(Named<Button>(view, "PrintAgain"));
        Until(() => view.IsReady);

        if (desk.Prints is not [_, { Duplicate: true }] || desk.Saved.Count != 1)
        {
            yield return "Print again does not print a duplicate";
        }

        // The next student starts with nothing of the last one, and Collect fee works again.
        ShellCheck.Click(Named<Button>(view, "NextStudent"));
        Settle(window);

        if (student.Text.Length + amount.Text.Length > 0 || !IsOn(window, student) || view.MainButton is not { IsEnabled: false }
            || GalleryCheck.Elements(view).OfType<FeeTable>().Any())
        {
            yield return "Next student does not start an empty page";
        }

        student.Text = "ravi";
        ShellCheck.Press(student, Key.Enter);
        Until(() => view.IsReady && amount.IsEnabled);
        amount.Text = "100";
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);

        if (desk.Saved.Count != 2 || desk.Saved[1].Payment.StudentId != 3 || desk.Saved[0].RequestId == desk.Saved[1].RequestId
            || desk.Prints is not [_, _, { Duplicate: false }])
        {
            yield return "A second receipt is not saved and printed like the first";
        }

        window.Close();
    }

    // TEST-090, and amounts that cannot be read.
    private static IEnumerable<string> TooMuch(ThemeService themes, string folder)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Accountant, student: 1);
        var amount = Named<MoneyBox>(view, "AmountReceived");
        amount.Text = "9000";
        Until(() => view.IsReady);
        Settle(window);

        if (Message(view) != "₹9,000 is more than the ₹4,800 that can be paid now." || view.MainButton!.IsEnabled
            || view.Status.Length > 0 || !FieldLabel.GetHasError(amount))
        {
            yield return $"₹9,000 for ₹4,800 shows \"{Message(view)}\", or Save is on";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-too-much.png"));
        window.Shortcut(Key.S, ModifierKeys.Control);

        foreach (var wrong in new[] { "40.5", "0", "abc" })
        {
            amount.Text = wrong;
            amount.Check();
            Until(() => view.IsReady);

            if (Message(view) != CollectFeeAction.WrongAmount || view.MainButton!.IsEnabled)
            {
                yield return $"\"{wrong}\" shows \"{Message(view)}\", or Save is on";
            }
        }

        ShellCheck.Click(Named<Button>(view, "Fill"));
        Until(() => view.IsReady);

        if (amount.Amount != Rupees(4800) || Message(view).Length > 0 || !view.MainButton!.IsEnabled || desk.Saved.Count > 0
            || view.Status != "Balanced: ₹4,800 / ₹4,800 ✓")
        {
            yield return "Fill does not fill in what is due";
        }

        LeaveCollect(window, view);
    }

    // TEST-091
    private static IEnumerable<string> PrinterOff(ThemeService themes, string folder)
    {
        var desk = new Desk { PrintProblem = NoPaper };
        var (window, view) = OpenCollect(themes, desk, Role.Principal, student: 1);
        Named<MoneyBox>(view, "AmountReceived").Text = "4000";
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);
        Settle(window);
        var again = Named<Button>(view, "PrintAgain");
        var state = Named<MessageBar>(view, "PrintState");

        if (desk.Saved.Count != 1 || state is not { Kind: MessageKind.Problem, Text: $"{CollectFeeView.NotPrinted} {NoPaper}" } || !IsOn(window, again))
        {
            yield return $"With the printer off, {desk.Saved.Count} receipts are saved and the page says \"{state.Text}\"";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-not-printed.png"));

        // A fault in the printing is no fault in the saving.
        desk.PrintFails = true;
        ShellCheck.Click(again);
        Until(() => view.IsReady);

        if (state.Text != CollectFeeView.NotPrinted || desk.Logged.Count != 1)
        {
            yield return $"A fault while printing shows \"{state.Text}\"";
        }

        desk.PrintFails = false;
        desk.PrintProblem = null;
        ShellCheck.Click(again);
        Until(() => view.IsReady);

        // No paper came out before, so this is the first receipt.
        if (state is not { Kind: MessageKind.Success, Text: CollectFeeView.Printed } || desk.Saved.Count != 1
            || desk.Prints is not [_, _, { Duplicate: false }])
        {
            yield return "Print again does not print a receipt that failed the first time";
        }

        window.Close();
    }

    // TEST-092
    private static IEnumerable<string> MonthsAhead(ThemeService themes, string folder)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Accountant, student: 1);
        var amount = Named<MoneyBox>(view, "AmountReceived");

        List<string> Offered() => [.. Months(view).Select(tick => (string)tick.Content + (tick.IsChecked == true ? " yes" : string.Empty))];

        if (!Offered().SequenceEqual(["Also pay January"]))
        {
            yield return $"The months offered at first are {string.Join(", ", Offered())}";
        }

        amount.Text = "4800";
        Tick(Months(view)[0], true);
        Until(() => view.IsReady);
        Settle(window);

        if (Message(view) != "January can only be paid in full, after everything due." || view.MainButton!.IsEnabled
            || !Offered().SequenceEqual(["Also pay January yes", "Also pay February"]))
        {
            yield return $"January with too little money shows \"{Message(view)}\" and {string.Join(", ", Offered())}";
        }

        Tick(Months(view)[1], true);
        Until(() => view.IsReady);
        ShellCheck.Click(Named<Button>(view, "Fill"));
        Until(() => view.IsReady);
        Settle(window);

        if (amount.Amount != Rupees(4800 + 4000 + 4000) || !view.MainButton!.IsEnabled || !SettingsCheck.Words(view).Contains("February 2027"))
        {
            yield return "Fill does not fill in what is due and the ticked months";
        }

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"collect months: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-months.png"));

        // Without January there is no February.
        Tick(Months(view)[0], false);
        Until(() => view.IsReady);

        if (!Offered().SequenceEqual(["Also pay January"]) || Message(view) != "₹12,800 is more than the ₹4,800 that can be paid now.")
        {
            yield return $"Taking January back leaves {string.Join(", ", Offered())} and \"{Message(view)}\"";
        }

        Tick(Months(view)[0], true);
        Until(() => view.IsReady);
        amount.Text = "8800";
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);

        if (desk.Saved is not [{ Payment.Ahead: [{ Year: 2027, Month: 1 }] }])
        {
            yield return "January is not saved";
        }

        window.Close();
    }

    private static IEnumerable<string> WhoOwes(ThemeService themes, string folder)
    {
        // Nothing owed, with a future month.
        var (window, view) = OpenCollect(themes, new Desk(), Role.Accountant, student: 2);
        var none = Named<TextBlock>(view, "NothingOwed");

        if (none.Text != "Binu Shah has no unpaid fees. Future months can be paid above." || view.MainButton!.IsEnabled || Named<Button>(view, "Fill").IsEnabled)
        {
            yield return $"A student who owes nothing shows \"{none.Text}\"";
        }

        Tick(Months(view)[0], true);
        Until(() => view.IsReady);
        ShellCheck.Click(Named<Button>(view, "Fill"));
        Until(() => view.IsReady);
        Settle(window);

        if (!view.MainButton!.IsEnabled || view.Status != "Balanced: ₹4,000 / ₹4,000 ✓")
        {
            yield return "A student who owes nothing cannot pay the next month";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-nothing-owed.png"));
        LeaveCollect(window, view);

        // Three months, the oldest first, each with a fine.
        (window, view) = OpenCollect(themes, new Desk(), Role.Accountant, student: 3);
        Named<MoneyBox>(view, "AmountReceived").Text = "5500";
        Until(() => view.IsReady);
        Settle(window);
        var words = SettingsCheck.Words(Named<FeeTable>(view, "FeeTable"));

        // A due date of today reads "Due today", not "Not due yet" and not "Overdue".
        var (zero, hundred) = (Money.Zero, Money.FromRupees(100));
        var pills = new[] { Today.AddDays(-1), Today, Today.AddDays(1) }.Select(day => FeeTable.Status(hundred, zero, day, Today).Words).ToList();

        if (!pills.SequenceEqual(["Overdue", "Due today", "Not due yet"]) || FeeTable.Status(hundred, hundred, Today, Today).Words != "Part paid")
        {
            yield return $"The status of a fee row is {string.Join(" / ", pills)}";
        }

        if (words.Where(word => word.EndsWith("2026", StringComparison.Ordinal)).ToList() is not ["October 2026", "November 2026", "December 2026"]
            || words.Count(word => word == "Paid") != 5 || words.Count(word => word == "Part paid") != 2 || words.Count(word => word == "Overdue") != 5)
        {
            yield return $"Three months owed show {string.Join(" / ", words)}";
        }

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"collect three months: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-three-months.png"));
        LeaveCollect(window, view);

        // Nobody is left to pay anything.
        (window, view) = OpenCollect(themes, new Desk(), Role.Accountant, student: 4);

        if (Named<TextBlock>(view, "NothingOwed").Text != "Old Student has no unpaid fees" || Months(view).Count > 0)
        {
            yield return "A student with no fees at all is not said to owe nothing";
        }

        window.Close();
    }

    // DEC-76: only the very same press keeps its id. What the data says is shown, and nothing typed is lost.
    private static IEnumerable<string> Refusals(ThemeService themes)
    {
        var desk = new Desk { SaveProblem = Busy };
        var (window, view) = OpenCollect(themes, desk, Role.Accountant, student: 1);
        var (amount, reference) = (Named<MoneyBox>(view, "AmountReceived"), Named<TextBox>(view, "Reference"));
        var paidBy = Named<SegmentedChoice>(view, "PaidBy");

        if (reference.IsEnabled)
        {
            yield return "Cash has a reference";
        }

        amount.Text = "4000";
        paidBy.SelectedIndex = 1;
        reference.Text = "UPI-1";

        void Save()
        {
            window.Shortcut(Key.S, ModifierKeys.Control);
            Until(() => view.IsReady);
        }

        Save();
        Settle(window);

        if (Message(view) != Busy || !amount.IsEnabled || !view.MainButton!.IsEnabled || amount.Amount != Rupees(4000) || !view.HasUnsavedWork
            || !SettingsCheck.Words(view).Contains("UPI reference"))
        {
            yield return $"A save that failed shows \"{Message(view)}\"";
        }

        // The box takes its commas out and puts them back. That is not a change.
        paidBy.Focus();
        amount.Focus();
        Save();
        reference.Text = "UPI-2";
        Save();
        amount.Text = "3000";
        Save();
        paidBy.SelectedIndex = 2;
        Save();
        var ids = desk.Tried.Select(fee => fee.RequestId).ToList();

        if (ids.Count != 5 || ids[0] != ids[1] || ids.Distinct().Count() != 4 || desk.Tried[2].Reference != "UPI-2" || desk.Tried[4].PaidBy != PaymentMode.Cheque)
        {
            yield return $"{ids.Count} presses of Save used {ids.Distinct().Count()} ids";
        }

        // Somebody else took money meanwhile.
        desk.SaveProblem = CollectFeeAction.FeesChanged;
        desk.Paid = Rupees(1000);
        Save();
        desk.SaveProblem = null;

        if (Message(view) != CollectFeeAction.FeesChanged || !SettingsCheck.Words(view).Contains("Due ₹3,800") || !view.MainButton!.IsEnabled)
        {
            yield return $"Fees that changed show \"{Message(view)}\", or the old amounts";
        }

        // The PC's clock (RULE-23).
        desk.IsClockWrong = true;
        Save();
        Settle(window);
        var right = Named<Button>(view, "DateIsRight");
        var asked = 0;
        view.AskPrincipal = () =>
        {
            asked++;
            return asked == 1 ? null : new Approval(Head, "Checked");
        };

        if (Message(view) != StartupCheck.ClockWrong || view.MainButton!.IsEnabled || !right.IsVisible)
        {
            yield return $"A wrong clock shows \"{Message(view)}\", or Save is on";
        }

        ShellCheck.Click(right);
        ShellCheck.Pump();
        var stillWrong = desk.IsClockWrong && !view.MainButton!.IsEnabled;
        ShellCheck.Click(right);
        Until(() => !desk.IsClockWrong && view.IsReady && view.MainButton!.IsEnabled);

        if (!stillWrong || asked != 2 || Message(view).Length > 0 || right.IsVisible)
        {
            yield return "The date is right does not ask the principal, or Save stays off";
        }

        Save();

        if (desk.Saved.Count != 1)
        {
            yield return "Nothing can be saved after the refusals";
        }

        window.Close();

        // Seen before anything is typed. And dues that cannot be read say so.
        (window, view) = OpenCollect(themes, new Desk { IsClockWrong = true }, Role.Accountant, student: 1);

        if (Message(view) != StartupCheck.ClockWrong)
        {
            yield return "A wrong clock is not said before an amount is typed";
        }

        window.Close();
        (window, view) = OpenCollect(themes, new Desk { ReadProblem = Busy }, Role.Accountant, student: 1);

        if (Message(view) != Busy || view.MainButton!.IsEnabled)
        {
            yield return "Dues that cannot be read are not said to be so";
        }

        window.Close();
    }

    // DEC-70
    private static IEnumerable<string> OtherDate(ThemeService themes, string folder)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Principal, student: 1);
        var date = Named<DatePicker>(view, "NewDate", drawn: false);
        var reason = Named<TextBox>(view, "DateReason", drawn: false);
        var use = Named<Button>(view, "UseDate", drawn: false);
        Named<MoneyBox>(view, "AmountReceived").Text = "4000";
        ShellCheck.Click(Named<Button>(view, "ChangeDate"));
        Settle(window);

        (DateTime? Day, string Message)[] wrong =
        [
            (null, CollectFeeView.NoDate), (new(2026, 12, 25), CollectFeeAction.DateAhead), (new(1999, 12, 31), CollectFeeAction.TooEarly),
            (new(2026, 12, 20), CollectFeeAction.NoDateReason),
        ];

        foreach (var (day, message) in wrong)
        {
            date.DisplayDateEnd = null;
            date.SelectedDate = day;
            ShellCheck.Click(use);

            if (Message(view) != message || !use.IsVisible)
            {
                yield return $"The date {day:d} shows \"{Message(view)}\"";
            }
        }

        reason.Text = "Paid on Sunday";
        Settle(window);

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"collect date: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-date.png"));
        ShellCheck.Click(use);
        Until(() => view.IsReady);
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);

        if (desk.Saved is not [{ DateApproval: { By.Id: 2, Reason: "Paid on Sunday" } } first] || first.Payment.On != new DateOnly(2026, 12, 20))
        {
            yield return "The principal's earlier date is not saved with its reason";
        }

        // The next receipt has the date of today again.
        ShellCheck.Click(Named<Button>(view, "NextStudent"));
        Settle(window);

        if (!SettingsCheck.Words(view).Contains("24 Dec 2026"))
        {
            yield return "The earlier date stays for the next student";
        }

        window.Close();

        // Somebody else needs the principal, also for a year that is closed.
        desk = new Desk { SaveProblem = CollectFeeAction.ClosedYearReason };
        (window, view) = OpenCollect(themes, desk, Role.Accountant, student: 1);
        var answers = new Queue<Approval?>([null, new Approval(Head, "Old cash"), new Approval(Head, "Year closed early")]);
        view.AskPrincipal = answers.Dequeue;
        use = Named<Button>(view, "UseDate", drawn: false);
        Named<MoneyBox>(view, "AmountReceived").Text = "4000";
        ShellCheck.Click(Named<Button>(view, "ChangeDate"));
        Settle(window);
        Named<DatePicker>(view, "NewDate").SelectedDate = new DateTime(2026, 12, 20);
        ShellCheck.Click(use);
        var waits = use.IsVisible && answers.Count == 2;
        ShellCheck.Click(use);
        Until(() => view.IsReady);
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.IsReady);
        Settle(window);

        if (!waits || Message(view) != CollectFeeAction.ClosedYearReason || !use.IsVisible)
        {
            yield return $"A closed year shows \"{Message(view)}\"";
        }

        desk.SaveProblem = null;
        ShellCheck.Click(use);
        Until(() => view.IsReady);
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);

        if (desk.Saved is not [{ DateApproval: { By.Id: 1, Reason: "Year closed early" } }])
        {
            yield return "The principal's approval of a closed year is not saved";
        }

        window.Close();
    }

    // Ctrl+S, and a click that arrives although the button is off.
    private static void TrySave(ShellWindow window, CollectFeeView view)
    {
        window.Shortcut(Key.S, ModifierKeys.Control);

        if (view.MainButton is { } save)
        {
            ShellCheck.Click(save);
        }

        Until(() => view.IsReady);
    }

    // BUG-177: the money is never saved for the student before while another name is in the box.
    private static IEnumerable<string> HalfTypedName(ThemeService themes)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Accountant, student: 1);
        var (box, amount) = (Named<TextBox>(view, "StudentBox"), Named<MoneyBox>(view, "AmountReceived"));
        amount.Text = "4000";
        Until(() => view.IsReady);
        box.Focus();
        box.Text = "ravi";
        TrySave(window, view);

        if (desk.Tried.Count > 0 || view.MainButton is not { IsEnabled: false } || Message(view) != CollectFeeView.NoStudent)
        {
            yield return $"With another name typed, {desk.Tried.Count} receipts are saved";
            window.Close();
            yield break;
        }

        // The list is open, but nobody was taken from it.
        TrySave(window, view);
        ShellCheck.Press(box, Key.Escape);

        if (desk.Tried.Count > 0 || !view.MainButton!.IsEnabled || Message(view).Length > 0)
        {
            yield return "Esc in the student box does not switch Save on again, or a receipt was saved with the list open";
        }

        // Enter is pressed, and Ctrl+S before the answer is there.
        box.Text = "ravi";
        ShellCheck.Press(box, Key.Enter);
        TrySave(window, view);
        Until(() => view.IsReady && box.Text.StartsWith("Ravi", StringComparison.Ordinal));

        if (desk.Tried.Count > 0 || amount.Text.Length > 0)
        {
            yield return "Ctrl+S right after Enter saves the money for the student before";
        }

        // Letters typed after Enter: the answer to the old ones takes nobody.
        box.Text = "asha";
        ShellCheck.Press(box, Key.Enter);
        box.Text = "binu";
        Until(() => view.IsReady);
        ShellCheck.Pump();

        if (box.Text != "binu")
        {
            yield return $"Enter takes {box.Text} after another name was typed";
        }

        window.Close();
    }

    // BUG-179: a date that is chosen but not used yet is never left out without a word.
    private static IEnumerable<string> HalfChosenDate(ThemeService themes)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Principal, student: 3);
        Named<MoneyBox>(view, "AmountReceived").Text = "100";
        Until(() => view.IsReady);
        ShellCheck.Click(Named<Button>(view, "ChangeDate"));
        Settle(window);
        Named<DatePicker>(view, "NewDate").SelectedDate = new DateTime(2026, 12, 20);
        Named<TextBox>(view, "DateReason").Text = "Paid on Sunday";
        TrySave(window, view);

        if (desk.Tried.Count > 0 || view.MainButton is not { IsEnabled: false } || Message(view) != CollectFeeView.DateOpen)
        {
            yield return $"With a date half chosen, {desk.Tried.Count} receipts are saved";
            window.Close();
            yield break;
        }

        ShellCheck.Click(Named<Button>(view, "CancelDate"));

        if (!view.MainButton!.IsEnabled || Message(view).Length > 0)
        {
            yield return "Cancel of the date does not switch Save on again";
        }

        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);

        if (desk.Saved is not [{ Payment.StudentId: 3 } fee] || fee.Payment.On != Today || fee.DateApproval is not null)
        {
            yield return "After Cancel the receipt is not saved with the date of today";
        }

        window.Close();
    }

    private static IReadOnlyList<MoneyBox> SplitBoxes(CollectFeeView view) =>
        [.. GalleryCheck.Elements(view).OfType<MoneyBox>().Where(box => box.Name == "SplitBox")];

    // TEST-094 and TEST-095
    private static IEnumerable<string> OwnSplit(ThemeService themes, string folder)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Principal, student: 1);
        var amount = Named<MoneyBox>(view, "AmountReceived");
        var split = view.SecondButton!;

        if (split.IsEnabled || (string)split.Content != "Change split")
        {
            yield return "The principal can change a split before an amount is typed";
        }

        // Everything is paid in full, so nothing can move.
        amount.Text = "4800";
        Until(() => view.IsReady);
        var isOffWhenPaid = !split.IsEnabled && (string?)split.ToolTip == CollectFeeView.NothingToMove;
        amount.Text = "4000";
        Until(() => view.IsReady);

        if (!isOffWhenPaid || !split.IsEnabled)
        {
            yield return "Change split is on with everything paid, or off with a month that is part paid";
        }

        ShellCheck.Click(split);
        Settle(window);
        var boxes = SplitBoxes(view);
        var reason = Named<TextBox>(view, "SplitReason");

        if (!boxes.Select(box => box.Amount).SequenceEqual([Rupees(2500), Rupees(1200), Rupees(300), Money.Zero])
            || !IsOn(window, boxes[0]) || (string)split.Content != "Undo change" || view.MainButton!.IsEnabled
            || Message(view) != OverridePanel.NothingChanged)
        {
            yield return $"Change split opens with {string.Join(", ", boxes.Select(box => box.Text))} and \"{Message(view)}\"";
        }

        // ₹500 from Tuition to Computer.
        (int Box, string Text, string Message, string Status)[] steps =
        [
            (0, "2000", "₹500 is not given to any fee yet.", "Not balanced: ₹3,500 / ₹4,000"),
            (3, "900", "Computer cannot get more than the ₹800 it owes.", "Not balanced: ₹4,400 / ₹4,000"),
            (3, "50.5", CollectFeeAction.WrongAmount, "Not balanced: ₹3,500 / ₹4,000"),
            (3, "abc", CollectFeeAction.WrongAmount, "Not balanced: ₹3,500 / ₹4,000"),
            (3, "", CollectFeeAction.WrongAmount, "Not balanced: ₹3,500 / ₹4,000"),
            (3, "600", "The fees get ₹100 too much.", "Not balanced: ₹4,100 / ₹4,000"),
            (3, "500", CollectFeeAction.NoSplitReason, "Balanced: ₹4,000 / ₹4,000 ✓"),
        ];

        foreach (var (box, text, message, status) in steps)
        {
            boxes[box].Text = text;
            TrySave(window, view);

            if (Message(view) != message || view.Status != status || view.MainButton is not { IsEnabled: false } || desk.Tried.Count > 0
                || !ReferenceEquals(SplitBoxes(view)[box], boxes[box]))
            {
                yield return $"\"{text}\" shows \"{Message(view)}\" and \"{view.Status}\", or Save is on";
            }
        }

        reason.Text = "  ";
        Until(() => view.IsReady);
        var isOff = !view.MainButton!.IsEnabled;
        reason.Text = "Computer class first";
        Until(() => view.IsReady);
        Settle(window);
        var words = SettingsCheck.Words(view);

        if (!isOff || !view.MainButton.IsEnabled || Message(view).Length > 0 || !words.Contains("How it was split: Changed by the principal."))
        {
            yield return $"A changed split with a reason shows \"{Message(view)}\", or Save is off";
        }

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"collect split: {problem}";
        }

        // Right above the footer, however many fees there are.
        if (Math.Abs(reason.TranslatePoint(new Point(0, reason.ActualHeight), view).Y - view.ActualHeight) > 1 || reason.ActualHeight < 40)
        {
            yield return $"The reason is {reason.ActualHeight} high, or not at the end of the page";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-split.png"));

        // Enter goes through the boxes to the reason and to Save.
        boxes[2].Focus();
        ShellCheck.Press(boxes[2], Key.Enter);
        var onLast = IsOn(window, boxes[3]);
        ShellCheck.Press(boxes[3], Key.Enter);
        var onReason = IsOn(window, reason);
        ShellCheck.Press(reason, Key.Enter);

        if (!onLast || !onReason || !IsOn(window, view.MainButton))
        {
            yield return "Enter does not go through the split to Save";
        }

        // The amounts and the reason stay when a save fails.
        desk.SaveProblem = Busy;
        TrySave(window, view);
        desk.SaveProblem = null;
        var stays = Message(view) == Busy && reason.Text == "Computer class first" && SplitBoxes(view).Count == 4 && boxes[3].Amount == Rupees(500);
        var tried = desk.Tried.Count;
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);
        words = SettingsCheck.Words(Named<ReceiptPreview>(view, "ReceiptPreview"));

        if (!stays || tried is 0 || desk.Saved is not [{ SplitApproval: { By.Role: Role.Principal, Reason: "Computer class first" } } fee]
            || !fee.Shown.Select(line => line.Amount).SequenceEqual([Rupees(2000), Rupees(1200), Rupees(300), Rupees(500)])
            || desk.Prints is not [{ Saved.Lines: [{ AmountPaise: 200_000 }, _, _, { AmountPaise: 50_000 }] }]
            || !words.Contains("Computer") || !words.Contains("₹500"))
        {
            yield return "The changed split is not saved, or not on the receipt";
        }

        // It was for one receipt only.
        ShellCheck.Click(Named<Button>(view, "NextStudent"));
        Settle(window);
        var student = Named<TextBox>(view, "StudentBox");
        student.Text = "2026/1";
        ShellCheck.Press(student, Key.Enter);
        Until(() => view.IsReady && amount.IsEnabled);
        amount.Text = "4000";
        window.Shortcut(Key.S, ModifierKeys.Control);
        Until(() => view.Saved is not null && view.IsReady);

        if (desk.Saved is not [_, { SplitApproval: null, Payment.NewAmounts: null }])
        {
            yield return "The changed split stays for the next receipt";
        }

        window.Close();
    }

    // A changed split belongs to the money it was made for.
    private static IEnumerable<string> SplitTakenBack(ThemeService themes)
    {
        var desk = new Desk();
        var (window, view) = OpenCollect(themes, desk, Role.Principal, student: 1);
        var amount = Named<MoneyBox>(view, "AmountReceived");
        var split = view.SecondButton!;
        amount.Text = "4000";
        Until(() => view.IsReady);

        void Change()
        {
            ShellCheck.Click(split);
            Settle(window);
            var boxes = SplitBoxes(view);
            boxes[0].Text = "2000";
            boxes[3].Text = "500";
            Named<TextBox>(view, "SplitReason").Text = "Computer first";
            Until(() => view.IsReady);
        }

        bool IsBack(string status) => SplitBoxes(view).Count == 0 && (string)split.Content == "Change split" && split.IsEnabled
            && view.MainButton!.IsEnabled && view.Status == status
            && !SettingsCheck.Words(view).Contains("How it was split: Changed by the principal.");

        Change();
        split.Focus();
        ShellCheck.Click(split);
        Until(() => view.IsReady);
        Settle(window);

        if (!IsBack("Balanced: ₹4,000 / ₹4,000 ✓") || !IsOn(window, split))
        {
            yield return "Undo change does not bring the school's split back";
        }

        // Another way to pay is no reason to take it back. Another amount is.
        Change();
        Named<SegmentedChoice>(view, "PaidBy").SelectedIndex = 1;
        Until(() => view.IsReady);
        var stays = SplitBoxes(view).Count == 4 && view.MainButton!.IsEnabled;
        amount.Text = "3900";
        Until(() => view.IsReady);
        Settle(window);

        if (!stays || !IsBack("Balanced: ₹3,900 / ₹3,900 ✓"))
        {
            yield return "Another amount does not take the changed split back, or UPI does";
        }

        // The reason of the last time is gone too.
        ShellCheck.Click(split);
        Settle(window);

        if (Named<TextBox>(view, "SplitReason").Text.Length > 0)
        {
            yield return "The old reason is still there";
        }

        ShellCheck.Click(split);
        Until(() => view.IsReady);
        amount.Text = "4000";
        Until(() => view.IsReady);
        Change();

        // Somebody else took money meanwhile: nothing is saved, and the page says that the split is gone.
        desk.SaveProblem = CollectFeeAction.FeesChanged;
        desk.Paid = Rupees(100);
        TrySave(window, view);
        desk.SaveProblem = null;
        Settle(window);

        if (Message(view) != $"{CollectFeeAction.FeesChanged} {CollectFeeView.SplitTakenBack}" || desk.Saved.Count > 0
            || !IsBack("Balanced: ₹4,000 / ₹4,000 ✓"))
        {
            yield return $"With changed fees the page says \"{Message(view)}\"";
        }

        LeaveCollect(window, view);
    }

    private static IEnumerable<string> PickStudent(ThemeService themes, string folder)
    {
        var (window, view) = OpenCollect(themes, new Desk(), Role.Accountant);
        var box = Named<TextBox>(view, "StudentBox");
        var list = Named<Border>(view, "StudentList", drawn: false);
        box.Text = "a";
        Until(() => list.IsVisible && view.IsReady);
        Settle(window);
        var lines = GalleryCheck.Elements(list).OfType<TextBlock>().Where(text => text.Text.Contains('(')).Select(text => text.Text).ToList();

        // Active students first, and also those who left.
        if (lines is not ["Asha Rao (2026/1), Class 1 A", "Binu Shah (2026/2), Class 1 B", "Ravi Kumar (2026/10), Class 2 A"])
        {
            yield return $"The students found are {string.Join(" / ", lines)}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "collect-search.png"));
        ShellCheck.Press(box, Key.Down);
        ShellCheck.Press(box, Key.Down);
        ShellCheck.Press(box, Key.Up);
        ShellCheck.Press(box, Key.Enter);
        Until(() => view.IsReady && box.Text.Length > 1);

        if (box.Text != "Binu Shah (2026/2), Class 1 B" || list.IsVisible)
        {
            yield return $"The arrow keys and Enter take {box.Text}";
        }

        // Esc brings the student back. A number that is typed in full comes first.
        box.Text = "old";
        ShellCheck.Press(box, Key.Escape);

        if (box.Text != "Binu Shah (2026/2), Class 1 B" || list.IsVisible)
        {
            yield return "Esc does not bring the student back";
        }

        box.Text = "nobody";
        ShellCheck.Press(box, Key.Enter);
        Until(() => list.IsVisible && view.IsReady);

        if (!SettingsCheck.Words(list).Contains("No student matches. Check the name, number or phone."))
        {
            yield return "A name that matches nobody does not say so";
        }

        var amount = Named<MoneyBox>(view, "AmountReceived");
        amount.Text = "50";
        box.Text = "2025/7";
        ShellCheck.Press(box, Key.Enter);
        Until(() => view.IsReady && box.Text.StartsWith("Old", StringComparison.Ordinal));

        if (box.Text != "Old Student (2025/7), Class 2 A" || amount.Text.Length > 0)
        {
            yield return $"A student who left is not found, or gets the money of another one: {box.Text}";
        }

        // Enter goes from box to box, over Fill, and never saves by itself.
        box.Text = "2026/1";
        ShellCheck.Press(box, Key.Enter);
        Until(() => view.IsReady && box.Text.StartsWith("Asha", StringComparison.Ordinal));
        amount.Text = "4000";
        Until(() => view.IsReady);
        amount.Focus();
        var paidBy = Named<SegmentedChoice>(view, "PaidBy");
        ShellCheck.Press(amount, Key.Enter);
        var onCash = IsOn(window, (ListBoxItem)paidBy.ItemContainerGenerator.ContainerFromIndex(0));
        paidBy.SelectedIndex = 1;
        Until(() => view.IsReady);
        Settle(window);
        ShellCheck.Press((ListBoxItem)paidBy.ItemContainerGenerator.ContainerFromIndex(1), Key.Enter);
        var onReference = IsOn(window, Named<TextBox>(view, "Reference"));
        ShellCheck.Press(Named<TextBox>(view, "Reference"), Key.Enter);
        var onMonth = IsOn(window, Months(view)[0]);
        ShellCheck.Press(Months(view)[0], Key.Enter);

        if (!onCash || !onReference || !onMonth || !IsOn(window, view.MainButton!) || view.Saved is not null)
        {
            yield return $"Enter goes to the choice {onCash}, the reference {onReference}, the month {onMonth}";
        }

        // Tab goes in the order of UI-14.
        // The reference stands between Paid by and the months for every way except cash (TEST-025).
        string[] order = ["StudentBox", "AmountReceived", "Fill", "", "Reference", "", "ChangeDate", "SaveAndPrint"];

        foreach (var way in new[] { 1, 2, 3, 4 })
        {
            paidBy.SelectedIndex = way;
            Until(() => view.IsReady);
            Settle(window);
            var reached = new List<string>();
            box.Focus();

            for (var i = 0; i < order.Length; i++)
            {
                var now = (FrameworkElement)FocusManager.GetFocusedElement(window);
                reached.Add(now.Name);
                now.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }

            if (!reached.SequenceEqual(order))
            {
                yield return $"Tab goes to {string.Join(", ", reached)} when paid by {(PaymentMode)way}";
            }
        }

        LeaveCollect(window, view);
    }

    // DEC-71, and Alt+F.
    private static IEnumerable<string> CollectButtons(ThemeService themes)
    {
        foreach (var (role, may) in new[] { (Role.Principal, true), (Role.Accountant, true), (Role.AdmissionClerk, false), (Role.Teacher, false) })
        {
            var (window, page) = Open(themes, new School(), role);
            var asked = new List<long>();
            page.CollectAsked += (_, id) => asked.Add(id);
            OpenRow(page, "Asha Rao");
            Until(() => Named<Button>(page, "OpenProfile").IsEnabled);
            Settle(window);
            Press();
            OpenProfile(page, "Ravi Kumar");

            if (Named<SegmentedChoice>(page, "Tabs").Items.Contains("Fees"))
            {
                Choose(page, "Fees");
                Press();
            }

            window.Close();

            if (role is Role.Principal or Role.AdmissionClerk)
            {
                (window, page, var view) = OpenAdmission(themes, new School(), role);
                page.CollectAsked += (_, id) => asked.Add(id);
                FillAdmission(page, NewPhone);
                Until(() => view.IsReady);
                ShellCheck.Click(page.MainButton!);
                Until(() => view.Form is null);
                Settle(window);
                Press();
                window.Close();
            }

            if (asked.Count != (!may ? 0 : role == Role.Principal ? 3 : 2) || (may && (asked[0] != 1 || asked[1] != 3)))
            {
                yield return $"{role} can collect a fee for {string.Join(", ", asked)}";
            }

            void Press()
            {
                if (GalleryCheck.Elements(page).OfType<Button>().FirstOrDefault(button => button.Name == "CollectFee") is { } button)
                {
                    ShellCheck.Click(button);
                }
            }
        }

        foreach (var (role, page) in new[] { (Role.Accountant, PageId.Fees), (Role.Admin, PageId.Home) })
        {
            var window = ShellCheck.Open(themes, role, 1366, 720);
            window.Shortcut(Key.F, ModifierKeys.Alt);

            if (window.Current != page)
            {
                yield return $"Alt+F takes the {role} to {window.Current}";
            }

            window.Close();
        }

        // On the page itself it does not throw away what is typed.
        var (shell, collect) = OpenCollect(themes, new Desk(), Role.Accountant, student: 1);
        Named<MoneyBox>(collect, "AmountReceived").Text = "5";
        shell.AskToLeave = () => throw new InvalidOperationException("Alt+F asked to leave the Collect fee page");
        shell.Shortcut(Key.F, ModifierKeys.Alt);
        LeaveCollect(shell, collect);
    }

    private static (ShellWindow Window, CollectFeeView View) OpenCollect(
        ThemeService themes, Desk desk, Role role, int width = 1366, int height = 720, bool dark = false, long? student = null)
    {
        var view = new CollectFeeView(
            new CollectFeeParts(
                new School(), desk, desk, desk, desk, new PrincipalApproval(new Nobody()), new School(), "Sunrise Public School", desk.Logged.Add),
            User(role), student)
        {
            AskPrincipal = () => throw new InvalidOperationException("The principal was asked"),
        };
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Fees ? view : null);
        window.Go(PageId.Fees);
        Settle(window);
        Until(() => view.IsReady && (student is null || Named<TextBox>(view, "StudentBox").Text.Length > 0));
        Settle(window);
        return (window, view);
    }

    private static void LeaveCollect(ShellWindow window, CollectFeeView view)
    {
        Named<MoneyBox>(view, "AmountReceived").Text = string.Empty;
        window.AskToLeave = () => true;
        window.Close();
    }

    private static string Message(CollectFeeView view) => Named<TextBlock>(view, "Message").Text;

    private static List<CheckBox> Months(CollectFeeView view) =>
        [.. GalleryCheck.Elements(Named<WrapPanel>(view, "Months")).OfType<CheckBox>()];

    private static void Tick(CheckBox box, bool on)
    {
        box.IsChecked = on;
        box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    // A collapsed part is not in the visual tree.
    private static T Named<T>(CollectFeeView view, string name, bool drawn)
        where T : FrameworkElement => drawn ? Named<T>(view, name) : (T)LogicalTreeHelper.FindLogicalNode(view, name);

    private static Money Rupees(long rupees) => Money.FromRupees(rupees);

    /// <summary>Made-up dues, split by the real rules, and a printer.</summary>
    private sealed class Desk : IReceiptStore, IClockStore, IPcSettings, IReceiptPaper
    {
        public List<CollectFee> Tried { get; } = [];

        public List<CollectFee> Saved { get; } = [];

        public List<ReceiptPrint> Prints { get; } = [];

        public List<RefundPrint> Vouchers { get; } = [];

        public List<Exception> Logged { get; } = [];

        public string? ReadProblem { get; init; }

        public string? SaveProblem { get; set; }

        public string? PrintProblem { get; set; }

        public bool PrintFails { get; set; }

        public bool IsClockWrong { get; set; }

        public bool Slow { get; set; }

        /// <summary>What Asha paid to somebody else.</summary>
        public Money Paid { get; set; } = Money.Zero;

        public Result<PaymentPreview> Preview(Payment payment)
        {
            if (ReadProblem is not null)
            {
                return Refuse<PaymentPreview>(ReadProblem);
            }

            var split = PaymentPlan.WorkOut(new UnpaidFees(Dues(payment.StudentId), SplitMode.PriorityOrder, 10), payment);
            return split.IsSuccess ? Result.Success(split.Value with { ClockWrong = IsClockWrong }) : split;
        }

        public Result<SavedReceipt> Save(CollectFee fee, CurrentUser user)
        {
            Tried.Add(fee);

            if (Slow)
            {
                Thread.Sleep(300);
            }

            if ((IsClockWrong ? StartupCheck.ClockWrong : SaveProblem) is { } problem)
            {
                return Refuse<SavedReceipt>(problem);
            }

            Saved.Add(fee);
            var number = $"2026-27/{Saved.Count:0000}";
            var preview = Preview(fee.Payment).Value;
            return Result.Success(new SavedReceipt(Saved.Count, number, new ReceiptSnapshot(
                number, fee.Payment.On, "2026-27", "2026-27",
                new SchoolSnapshot("Sunrise Public School", null, "MG Road, Pune", null, "9876543210", null, null, null, "Authorised signature"),
                new StudentSnapshot("Asha Rao", null, "2026/1", "Class 1 A", null),
                [.. fee.Shown.Where(line => line.Amount > Money.Zero).Select(line => new ReceiptSnapshotLine(line.Fee, null, line.Period, line.Amount.Paise, 0))],
                fee.Payment.Amount.Paise, preview.Balance.Paise, fee.PaidBy, fee.Reference, user.Name)));
        }

        public Result<byte[]?> Logo(long id) => Result.Success<byte[]?>(null);

        public Result<bool> ConfirmClock(CurrentUser user)
        {
            IsClockWrong = false;
            return Result.Success(true);
        }

        public PcSettings Read() => new("Test printer", ReceiptLayout.A4);

        public Result Save(PcSettings settings) => throw new NotSupportedException();

        public TestPrint Print(ReceiptPrint receipt, ReceiptLayout layout, string printer)
        {
            Prints.Add(receipt);
            return PrintFails ? throw new InvalidOperationException("The printing broke") : new(PrintProblem is null, PrintProblem ?? "Sent.");
        }

        public TestPrint PrintRefund(RefundPrint refund, ReceiptLayout layout, string printer)
        {
            Vouchers.Add(refund);
            return PrintFails ? throw new InvalidOperationException("The printing broke") : new(PrintProblem is null, PrintProblem ?? "Sent.");
        }

        private static Result<T> Refuse<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

        private List<UnpaidDate> Dues(long student) => student switch
        {
            1 =>
            [
                Month(new(2026, 12, 10), ("Tuition", 2500 - (Paid.Paise / Money.PaisePerRupee)), ("Transport", 1200), ("Exam", 300), ("Computer", 800)),
                Month(new(2027, 1, 10), ("Tuition", 2800), ("Transport", 1200)), Month(new(2027, 2, 10), ("Tuition", 2800), ("Transport", 1200)),
            ],
            2 => [Month(new(2027, 1, 10), ("Tuition", 2800), ("Transport", 1200))],
            3 =>
            [
                Late(new(2026, 10, 10)), Late(new(2026, 11, 10)), Late(new(2026, 12, 10)),
            ],
            _ => [],
        };

        private static UnpaidDate Late(DateOnly due)
        {
            var month = Month(due, ("Tuition", 2000), ("Transport", 900));
            return month with { Fees = [.. month.Fees, new UnpaidFee(null, "Late fine", null, $"Due {IndianFormat.Date(due)}", Rupees(100))] };
        }

        private static UnpaidDate Month(DateOnly due, params (string Fee, long Rupees)[] fees) => new(due, [.. fees.Select((fee, i) => new UnpaidFee(
            (due.DayNumber * 10L) + i, fee.Fee, null, due.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture),
            StudentsCheck.Rupees(fee.Rupees), i))]);
    }
}
