using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI17_Cheques;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>UI-17. The rules are checked in ChequeTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> Cheques(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(ChequesLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(ChequesLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(ChequesLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(ClearOne(themes));
        problems.AddRange(BounceOne(themes));
        problems.AddRange(BounceCleared(themes));
        problems.AddRange(ChequeStates(themes));
        return problems;
    }

    private static IEnumerable<string> ChequesLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var name = $"cheques-{theme}-{width}";
        var (window, view) = OpenCheques(themes, new ChequeBox { BounceCharge = Rupees(200) }, Role.Accountant, width, height, theme == AppTheme.Dark);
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

        // The accountant has both buttons on a pending cheque, and none on a cleared, bounced or cancelled one.
        if (RowButtonsOf(view) != "4: Cleared Bounced, 3: Cleared Bounced, 5: , 2: , 1: ")
        {
            problems.Add($"{name}: the buttons in the rows are {RowButtonsOf(view)}");
        }

        foreach (var button in ButtonsInRows(view))
        {
            if (!InView(window, button))
            {
                problems.Add($"{name}: {button.Content} in a row is out of view");
            }
        }

        Picture("list");
        PressInRow(view, 4, ChequeStatus.Cleared);
        Picture("cleared");
        ShellCheck.Click(Named<Button>(view, "GoBack"));
        Settle(window);
        Picture("cheque");
        ShellCheck.Click(Named<Button>(view, "AskBounce"));
        Picture("bounced");

        if (!InView(window, Named<Button>(view, "BounceCheque")))
        {
            problems.Add($"{name}: Mark as bounced is out of view");
        }

        // What becomes unpaid is seen before anything is scrolled.
        if (!InView(window, GalleryCheck.Elements(view).OfType<TextBlock>().First(text => text.Text == "Unpaid again")))
        {
            problems.Add($"{name}: what becomes unpaid again is out of view");
        }

        window.Close();
        return problems;
    }

    private static IEnumerable<string> ClearOne(ThemeService themes)
    {
        var box = new ChequeBox();
        var (window, view) = OpenCheques(themes, box, Role.Accountant);
        var status = ShellCheck.Part<TextBlock>(window, "StatusLine");

        if (status.Text != "2 cheques are waiting: ₹5,500")
        {
            yield return $"The footer says \"{status.Text}\" of the waiting cheques";
        }

        PressInRow(view, 4, ChequeStatus.Cleared);

        if (box.Marked.Count > 0 || !SettingsCheck.Words(view).Contains("Did the bank pay this cheque?") || !IsOn(window, Named<Button>(view, "ClearCheque")))
        {
            yield return "Cleared in a row does not ask first";
        }

        ShellCheck.Click(Named<Button>(view, "ClearCheque"));
        Until(() => view.IsReady && !view.Side.IsOpen);
        Settle(window);

        if (!box.Marked.SequenceEqual([(4L, ChequeStatus.Cleared, "")]) || status.Text != "Cheque 004512 is cleared."
            || !IsOn(window, Named<TextBox>(view, "ChequeSearch")))
        {
            yield return $"A cleared cheque is not said, or the keyboard is lost: \"{status.Text}\"";
        }

        // The filters, and back to all of them.
        Pick(Named<ComboBox>(view, "ChequeStatusFilter"), "Pending");
        Until(() => view.IsReady);
        Named<TextBox>(view, "ChequeSearch").Text = "nobody";
        Until(() => view.IsReady);
        Settle(window);

        if (box.Asked is not { Status: ChequeStatus.Pending, Text: "nobody" } || !SettingsCheck.Words(view).Contains("Nothing matches these filters"))
        {
            yield return "The filters of the cheques do not work together";
        }

        ShellCheck.Click(GalleryCheck.Elements(view).OfType<Button>().First(button => Equals(button.Content, "Clear filters")));
        Until(() => view.IsReady);
        Settle(window);

        if (box.Asked is not { Status: null, Text: "" } || status.Text != "1 cheque is waiting: ₹1,500")
        {
            yield return "Clear filters does not show every cheque";
        }

        window.Close();
    }

    private static IEnumerable<string> BounceOne(ThemeService themes)
    {
        var box = new ChequeBox { BounceCharge = Rupees(200) };
        var (window, view) = OpenCheques(themes, box, Role.Accountant);
        PressInRow(view, 4, ChequeStatus.Bounced);
        var words = SettingsCheck.Words(view);

        foreach (var expected in new[]
        {
            "Tuition, November 2026, due 10 Nov 2026", "₹2,500", "Late fine, Due 10 Nov 2026", "₹50", "Not owed, because the student left",
            "Tuition, December 2026, due 10 Dec 2026", "₹1,450", "Bounce charge", "₹200", "Reason (optional)",
            $"{ChequeDrawer.FinesNote} {ChequeDrawer.NoWayBack}",
        }.Where(expected => !words.Contains(expected)))
        {
            yield return $"Bounced does not show \"{expected}\"";
        }

        // Typed words are not lost to another row, and a refusal of the data is shown.
        var reason = Named<TextBox>(view, "BounceReason");
        reason.Text = "No money";
        view.Side.AskToLeave = _ => false;
        PressInRow(view, 3, ChequeStatus.Cleared);

        if (reason.Text != "No money" || !window.HoldsUnsavedWork)
        {
            yield return "Another cheque takes the place of a typed reason without a question";
        }

        box.Problem = ChequeRules.OnlyPrincipal;
        ShellCheck.Click(Named<Button>(view, "BounceCheque"));
        Until(() => view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains(ChequeRules.OnlyPrincipal) || reason.Text != "No money")
        {
            yield return "A refused bounce is not said, or the reason is lost";
        }

        box.Problem = null;
        ShellCheck.Click(Named<Button>(view, "BounceCheque"));
        Until(() => view.IsReady && !view.Side.IsOpen);
        Settle(window);
        var status = ShellCheck.Part<TextBlock>(window, "StatusLine").Text;

        if (!box.Marked.SequenceEqual([(4L, ChequeStatus.Bounced, "No money")]) || window.HoldsUnsavedWork
            || status != "Cheque 004512 bounced. ₹2,550 is unpaid again.")
        {
            yield return $"A bounced cheque is not saved with its reason, or not said: \"{status}\"";
        }

        window.Close();
    }

    private static IEnumerable<string> BounceCleared(ThemeService themes)
    {
        var (window, view) = OpenCheques(themes, new ChequeBox(), Role.Accountant);
        OpenCheque(view, 5);

        if (!SettingsCheck.Words(view).Contains(ChequeRules.OnlyPrincipal) || Below(view.Side).OfType<Button>().Any(button => button.Name.StartsWith("Ask", StringComparison.Ordinal)))
        {
            yield return "The accountant is not told that only the principal can bounce a cleared cheque";
        }

        window.Close();
        var box = new ChequeBox();
        (window, view) = OpenCheques(themes, box, Role.Principal);

        if (RowButtonsOf(view) != "4: Cleared Bounced, 3: Cleared Bounced, 5: Bounced, 2: , 1: ")
        {
            yield return $"The principal's buttons in the rows are {RowButtonsOf(view)}";
        }

        PressInRow(view, 5, ChequeStatus.Bounced);
        ShellCheck.Click(Named<Button>(view, "BounceCheque"));
        Until(() => view.IsReady);
        Settle(window);

        if (box.Marked.Count > 0 || !SettingsCheck.Words(view).Contains(ChequeRules.NoReason) || SettingsCheck.Words(view).Contains("Bounce charge")
            || !IsOn(window, Named<TextBox>(view, "BounceReason")))
        {
            yield return "A cleared cheque bounces without a reason, or a charge of zero is shown";
        }

        window.Close();
    }

    private static IEnumerable<string> ChequeStates(ThemeService themes)
    {
        var (window, view) = OpenCheques(themes, new ChequeBox { IsEmpty = true }, Role.Accountant);

        if (!SettingsCheck.Words(view).Contains("No cheques yet"))
        {
            yield return "A school without cheques is not told so";
        }

        window.Close();
        (window, view) = OpenCheques(themes, new ChequeBox { Fails = true }, Role.Accountant);

        if (!SettingsCheck.Words(view).Contains("The list could not be loaded. Your data is safe. Try again."))
        {
            yield return "Cheques that cannot be read are not told so";
        }

        window.Close();
    }

    private static (ShellWindow Window, ChequesView View) OpenCheques(
        ThemeService themes, ChequeBox box, Role role, int width = 1366, int height = 720, bool dark = false)
    {
        var page = Fees(new Till(), role, box);
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Fees ? page : null);
        window.Go(PageId.Fees);
        Settle(window);
        page.Open("Cheques");
        Settle(window);
        var view = (ChequesView)page.Screen;
        Until(() => view.IsReady);
        Settle(window);
        return (window, view);
    }

    private static IEnumerable<Button> ButtonsInRows(ChequesView view) =>
        GalleryCheck.Elements(view).OfType<Button>().Where(button => button is { DataContext: ChequeLine, Tag: ChequeStatus, IsVisible: true });

    // The buttons of each row, in the order of the table.
    private static string RowButtonsOf(ChequesView view)
    {
        var buttons = ButtonsInRows(view).ToLookup(button => ((ChequeLine)button.DataContext).Row.ReceiptId, button => button.Content);
        return string.Join(", ", GalleryCheck.Elements(view).OfType<ListTable>().Single().Items.Cast<ChequeLine>()
            .Select(line => $"{line.Row.ReceiptId}: {string.Join(' ', buttons[line.Row.ReceiptId])}"));
    }

    private static void PressInRow(ChequesView view, long receipt, ChequeStatus asks)
    {
        ShellCheck.Click(ButtonsInRows(view).Single(button => ((ChequeLine)button.DataContext).Row.ReceiptId == receipt && Equals(button.Tag, asks)));
        Until(() => view.IsReady);
        Settle(Window.GetWindow(view)!);
    }

    private static void OpenCheque(ChequesView view, long receipt)
    {
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
        table.SelectedItem = table.Items.Cast<ChequeLine>().Single(line => line.Row.ReceiptId == receipt);
        table.UpdateLayout();
        var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromItem(table.SelectedItem);
        row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Until(() => view.IsReady);
        Settle(Window.GetWindow(view)!);
    }

    /// <summary>Five made-up cheques, with the real rules.</summary>
    private sealed class ChequeBox : IChequeRecords
    {
        private static readonly DateOnly Today = new School().Today;

        private readonly List<ChequeRow> _rows =
        [
            new(4, "2026-27/0004", "004512", Today.AddDays(-12), "Asha Rao", Rupees(4000), ChequeStatus.Pending, 12),
            new(3, "2026-27/0003", null, Today.AddDays(-2), "Venkatasubramanian Krishnamurthy", Rupees(1500), ChequeStatus.Pending, 2),
            new(5, "2026-27/0005", "771204", Today.AddDays(-3), "Mohan Das", Rupees(900), ChequeStatus.Cleared, null),
            new(2, "2026-27/0002", "000318", Today.AddDays(-20), "Asha Rao", Rupees(2500), ChequeStatus.Bounced, null),
            new(1, "2026-27/0001", "104000", Today.AddDays(-30), "Imran Khan", Rupees(104000), ChequeStatus.Cancelled, null),
        ];

        public Money BounceCharge { get; init; }

        public bool IsEmpty { get; init; }

        public bool Fails { get; init; }

        public string? Problem { get; set; }

        public ChequeFilter? Asked { get; private set; }

        public List<(long Id, ChequeStatus To, string Reason)> Marked { get; } = [];

        public Result<ChequeList> List(ChequeFilter filter)
        {
            Asked = filter;

            return Fails
                ? Result.Failure<ChequeList>(new AppError(AppErrorKind.Outside, Busy))
                : Result.Success(new ChequeList(
                    IsEmpty ? [] : [.. _rows.Where(row => (filter.Status is null || row.Status == filter.Status)
                        && $"{row.ChequeNumber} {row.ReceiptNumber} {row.Student}".Contains(filter.Text ?? string.Empty, StringComparison.OrdinalIgnoreCase))],
                    !IsEmpty));
        }

        public Result<ChequeDetails> ReadCheque(long receiptId, CurrentUser user)
        {
            var row = _rows.Single(one => one.ReceiptId == receiptId);
            var at = new DateTimeOffset(row.ReceivedOn.ToDateTime(new TimeOnly(11, 5)), TimeSpan.Zero);
            var fees = receiptId == 4
                ? new ReopenedFee[]
                {
                    new("Tuition", "November 2026", new(2026, 11, 10), Rupees(2500), false, false),
                    new("Late fine", "Due 10 Nov 2026", new(2026, 11, 10), Rupees(50), true, false),
                    new("Tuition", "December 2026", new(2026, 12, 10), Rupees(1450), false, true),
                }
                : [new("Tuition", "November 2026", new(2026, 11, 10), row.Amount, false, false)];
            var history = new List<ReceiptEvent> { new(at, "Saved", "Test user", null) };

            if (row.Status == ChequeStatus.Cleared)
            {
                history.Add(new(at.AddDays(1), "Cheque cleared", "Test user", null));
            }

            return Result.Success(new ChequeDetails(
                row, fees, BounceCharge, history, ChequeRules.ClearRefusal(user, row.Status),
                ChequeRules.BounceRefusal(user, row.Status, isRefunded: false)));
        }

        public Result<ChequeRow> Clear(long receiptId, CurrentUser user) => Mark(receiptId, ChequeStatus.Cleared, string.Empty);

        public Result<ChequeRow> Bounce(long receiptId, string reason, CurrentUser user) =>
            _rows.Single(one => one.ReceiptId == receiptId).Status == ChequeStatus.Cleared && reason.Length == 0
                ? Result.Failure<ChequeRow>(new AppError(AppErrorKind.Rule, ChequeRules.NoReason))
                : Mark(receiptId, ChequeStatus.Bounced, reason);

        private Result<ChequeRow> Mark(long receiptId, ChequeStatus status, string reason)
        {
            if (Problem is not null)
            {
                return Result.Failure<ChequeRow>(new AppError(AppErrorKind.Rule, Problem));
            }

            Marked.Add((receiptId, status, reason));
            var at = _rows.FindIndex(row => row.ReceiptId == receiptId);
            _rows[at] = _rows[at] with { Status = status, DaysWaiting = null };
            return Result.Success(_rows[at]);
        }
    }
}
