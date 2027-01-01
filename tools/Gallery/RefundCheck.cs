using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Desktop.Screens.UI18_Refund;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>UI-18. The rules are checked in RefundTests.</summary>
internal static partial class StudentsCheck
{
    private static IEnumerable<string> RefundPage(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(RefundLook(themes, AppTheme.Light, 1366, 720, folder));
        problems.AddRange(RefundLook(themes, AppTheme.Dark, 1366, 720, folder));
        problems.AddRange(RefundLook(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(WhoSeesRefund(themes));
        problems.AddRange(RefundOne(themes, folder));
        problems.AddRange(RefundRefused(themes));
        problems.AddRange(RefundFine(themes));
        return problems;
    }

    private static IEnumerable<string> RefundLook(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var name = $"refund-{theme}-{width}";
        var (window, view, refund) = OpenRefund(themes, new Till(), "2026-27/0004", width, height, theme == AppTheme.Dark);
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

        var boxes = RefundBoxes(refund);

        if (boxes.Count != 3 || !IsOn(window, boxes[0]) || !InView(window, boxes[0]) || !Named<Button>(window, "RefundAndPrint").IsVisible)
        {
            problems.Add($"{name}: the page does not start in the first refund box, with its button in view");
        }

        Picture("page");

        // A fee of ten lakh or more is shown whole in the column of what was paid (its cell has 10 before and 8 after).
        if (Named<RefundTable>(refund, "RefundTable").Child is Grid grid
            && GalleryCheck.Elements(grid).OfType<TextBlock>().FirstOrDefault(text => text.IsVisible && Grid.GetColumn(text) == 1 && text.Text.StartsWith('₹')) is { } paid)
        {
            var wide = new TextBlock { Text = "₹12,34,567", FontFamily = paid.FontFamily, FontSize = paid.FontSize, FontWeight = paid.FontWeight };
            wide.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (grid.ColumnDefinitions[1].ActualWidth < wide.DesiredSize.Width + 18 + 0.5)
            {
                problems.Add($"{name}: the column of what was paid is {grid.ColumnDefinitions[1].ActualWidth:0} wide, and ₹12,34,567 needs {wide.DesiredSize.Width + 18:0}");
            }
        }
        else
        {
            problems.Add($"{name}: the column of what was paid is not on show, so its width was not checked");
        }

        boxes[0].Text = "2600";
        boxes[1].Text = "500";
        Pick(Effects(refund)[1], "Due again");
        Named<TextBox>(refund, "RefundReason").Text = "Left the bus";
        Picture("filled");
        window.AskToLeave = () => true;
        view.Side.AskToLeave = _ => true;
        window.Close();
        return problems;
    }

    // DEC-83: nobody but the principal, and with the reason beside it when it cannot be done.
    private static IEnumerable<string> WhoSeesRefund(ThemeService themes)
    {
        foreach (var role in new[] { Role.Accountant, Role.Principal })
        {
            var (window, _, view) = OpenReceipts(themes, new Till(), role);

            foreach (var (number, refusal) in new[]
            {
                ("2026-27/0004", null), ("2026-27/0003", RefundRules.IsPending), ("2026-27/0002", "gone"),
            })
            {
                OpenReceipt(view, number);
                Until(() => view.IsReady);
                Settle(window);
                var button = Below(view).OfType<Button>().SingleOrDefault(one => one.Name == "AskRefund" && one.IsVisible);
                var words = SettingsCheck.Words(view);
                var right = role != Role.Principal || refusal == "gone" ? button is null && !words.Contains(RefundRules.IsPending)
                    : refusal is null ? button is { IsEnabled: true } && InView(window, button)
                    : button is { IsEnabled: false } && words.Contains(refusal);

                if (!right)
                {
                    yield return $"The Refund button of {number} is wrong for {role}";
                }

                foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
                {
                    yield return $"refund button, {role}, {number}: {problem}";
                }
            }

            window.Close();
        }
    }

    private static IEnumerable<string> RefundOne(ThemeService themes, string folder)
    {
        var till = new Till();
        var (window, view, refund) = OpenRefund(themes, till, "2026-27/0004");
        var save = Named<Button>(window, "RefundAndPrint");
        var boxes = RefundBoxes(refund);
        var reason = Named<TextBox>(refund, "RefundReason");
        var reference = Named<TextBox>(refund, "RefundReference");
        var mode = Named<SegmentedChoice>(refund, "RefundBy");
        var asked = new List<(string Question, string Act)>();
        var yes = false;
        refund.AskToRefund = (question, act) =>
        {
            asked.Add((question, act));
            return yes;
        };

        // Paid in cash, so it starts on cash, which has no reference.
        if (save.IsEnabled || window.HoldsUnsavedWork || !mode.Items.Cast<string>().SequenceEqual(["Cash", "UPI", "Bank"])
            || mode.SelectedIndex != 0 || reference.IsEnabled || !SettingsCheck.Words(refund).Contains("Asha Rao, Class 1 A. ₹4,000 paid by Cash on 24 Dec 2026."))
        {
            yield return "The refund page does not start with the receipt's own details";
        }

        // More than the line, and then paise.
        foreach (var (typed, problem) in new[]
        {
            ("2501", "Only ₹2,500 of Tuition, December 2026 can still be paid back."), ("0", string.Empty), ("", string.Empty),
        })
        {
            boxes[0].Text = typed;
            Settle(window);

            if (save.IsEnabled || Named<TextBlock>(refund, "RefundProblem").Text != problem || FieldLabel.GetHasError(boxes[0]) != problem.Length > 0)
            {
                yield return $"\"{typed}\" in a refund box is not handled: \"{Named<TextBlock>(refund, "RefundProblem").Text}\"";
            }
        }

        boxes[0].Text = "1200.50";
        boxes[1].Focus();
        Settle(window);

        if (save.IsEnabled || Named<TextBlock>(refund, "RefundProblem").Text != CollectFeeAction.WrongAmount)
        {
            yield return "Paise in a refund box are not refused";
        }

        // Enter goes down the boxes, then to the mode, the reference and the reason.
        boxes[0].Text = string.Empty;
        boxes[1].Text = "1200";
        ShellCheck.Press(boxes[1], Key.Enter);
        var third = IsOn(window, boxes[2]);
        boxes[2].Text = "300";
        Pick(Effects(refund)[2], "Due again");
        mode.SelectedIndex = 1;
        Settle(window);
        ShellCheck.Press(boxes[2], Key.Enter);
        var onMode = IsOn(window, (FrameworkElement)mode.ItemContainerGenerator.ContainerFromIndex(1));
        ShellCheck.Press((FrameworkElement)mode.ItemContainerGenerator.ContainerFromIndex(1), Key.Enter);
        var onReference = IsOn(window, reference);
        ShellCheck.Press(reference, Key.Enter);

        if (!third || !onMode || !onReference || !IsOn(window, reason))
        {
            yield return "Enter does not go from box to box on the refund page";
        }

        if (!save.IsEnabled || !Equals(save.Content, "Refund ₹1,500 and print") || !window.HoldsUnsavedWork)
        {
            yield return $"The refund button says \"{save.Content}\"";
        }

        ShellCheck.Click(save);
        Settle(window);

        if (asked.Count > 0 || !SettingsCheck.Words(refund).Contains(RefundAction.NoReason) || !IsOn(window, reason))
        {
            yield return "A refund can be given without a reason";
        }

        reference.Text = "UPI 77";
        reason.Text = "Left the bus";
        ShellCheck.Click(save);
        Settle(window);

        if (!asked.SequenceEqual([("Pay back ₹1,500 to Asha Rao?", "Refund ₹1,500")]) || till.Refunds.Count > 0 || !IsOn(window, save))
        {
            yield return "A refund is saved without the one question, or after Go back";
        }

        yes = true;
        ShellCheck.Click(save);
        Until(() => refund.IsReady && refund.Saved is not null);
        Settle(window);

        if (till.Refunds.SingleOrDefault() is not { Asked: { } sent }
            || !sent.Lines.SequenceEqual([new(41, Rupees(1200)), new(42, Rupees(300), RefundEffect.DueAgain)])
            || (sent.ReceiptId, sent.PaidBy, sent.Reason, sent.Reference) != (4, PaymentMode.Upi, "Left the bus", "UPI 77"))
        {
            yield return "The refund is not saved as it was typed";
        }

        var words = SettingsCheck.Words(refund);

        if (!words.Contains("Voucher 2026-27/R-0001") || !words.Contains("₹1,500 back to Asha Rao, by UPI.") || !words.Contains(RefundView.Printed)
            || till.Desk.Vouchers is not [{ Duplicate: false }] || refund.MainButton is not null || window.HoldsUnsavedWork
            || !IsOn(window, Named<Button>(refund, "ToReceipt")))
        {
            yield return "The saved refund is not shown and printed";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "refund-saved.png"));

        // Back to the same receipt, which now has a voucher.
        ShellCheck.Click(Named<Button>(refund, "ToReceipt"));
        Until(() => view.Refund is null && view.IsReady);
        Settle(window);
        words = SettingsCheck.Words(view);

        // The voucher's button is the first one in the drawer, and must not take the keyboard.
        if (!view.Side.IsOpen || !IsOn(window, Named<Button>(view, "PrintAgain")) || !words.Contains("2026-27/R-0001, 24 Dec 2026") || !words.Contains("Paid back")
            || !words.Contains(CancelReceiptAction.HasRefund) || Named<Button>(view, "AskCancel").IsEnabled || !Named<Button>(view, "AskRefund").IsEnabled)
        {
            yield return "The receipt does not show its refund";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "refund-voucher.png"));
        Named<Button>(view, "PrintVoucher").Focus();
        ShellCheck.Click(Named<Button>(view, "PrintVoucher"));
        Until(() => view.IsReady);
        Settle(window);

        if (till.Desk.Vouchers is not [_, { Duplicate: true, Saved.Number: "2026-27/R-0001" }] || till.Desk.Prints.Count > 0
            || !SettingsCheck.Words(view).Contains(RefundView.Printed) || !IsOn(window, Named<Button>(view, "PrintVoucher")))
        {
            yield return "A voucher does not print again as a duplicate";
        }

        // What was given back is taken off, and a line that is used up is off.
        till.Desk.PrintProblem = NoPaper;
        ShellCheck.Click(Named<Button>(view, "AskRefund"));
        Until(() => view.Refund is { IsReady: true });
        Settle(window);
        refund = view.Refund!;
        refund.AskToRefund = (_, _) => true;

        if (RefundBoxes(refund) is not [{ IsEnabled: true }, { IsEnabled: false }, { IsEnabled: false }] now)
        {
            yield return "A line that is paid back can be paid back again";
            window.AskToLeave = () => true;
            window.Close();
            yield break;
        }

        now[0].Text = "100";
        Named<TextBox>(refund, "RefundReason").Text = "Again";
        ShellCheck.Click(Named<Button>(window, "RefundAndPrint"));
        Until(() => refund.IsReady && refund.Saved is not null);
        Settle(window);

        if (!SettingsCheck.Words(refund).Contains($"{RefundView.NotPrinted} {NoPaper}") || !IsOn(window, Named<Button>(refund, "PrintVoucherAgain")))
        {
            yield return "A voucher that did not print is not said";
        }

        // Nothing came out, so the next print is still the first.
        till.Desk.PrintProblem = null;
        Settle(window);

        if (!window.Shortcut(Key.P, ModifierKeys.Control))
        {
            yield return "Ctrl+P does not print the voucher again";
        }

        Until(() => refund.IsReady);

        if (till.Desk.Vouchers is not [_, _, _, { Duplicate: false }])
        {
            yield return "The first voucher on paper says DUPLICATE";
        }

        window.Close();
    }

    private static IEnumerable<string> RefundRefused(ThemeService themes)
    {
        var till = new Till();
        var (window, view, refund) = OpenRefund(themes, till, "2026-27/0004");
        refund.AskToRefund = (_, _) => true;
        var box = RefundBoxes(refund)[0];
        box.Text = "2500";
        Named<TextBox>(refund, "RefundReason").Text = "Asked";
        till.Problem = RefundAction.CountClosed;
        Settle(window);
        Named<Button>(window, "RefundAndPrint").Focus();
        ShellCheck.Click(Named<Button>(window, "RefundAndPrint"));
        Until(() => refund.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(refund).Contains(RefundAction.CountClosed) || box.Amount != Rupees(2500) || refund.Saved is not null
            || !box.IsEnabled || !IsOn(window, Named<Button>(window, "RefundAndPrint")))
        {
            yield return "A refused refund is not said, or what was typed is lost";
        }

        // Another window paid some of it back meanwhile.
        till.Problem = null;
        till.Save(new RefundMoney(Guid.NewGuid(), 4, [new(40, Rupees(600))], PaymentMode.Cash, "Other"), User(Role.Principal));
        till.Problem = "Only ₹1,900 can still be paid back.";
        ShellCheck.Click(Named<Button>(window, "RefundAndPrint"));
        Until(() => refund.IsReady);
        Settle(window);

        if (Named<Button>(window, "RefundAndPrint").IsEnabled
            || Named<TextBlock>(refund, "RefundProblem").Text != "Only ₹1,900 of Tuition, December 2026 can still be paid back.")
        {
            yield return "The page does not show what can still be paid back";
        }

        // Leaving asks first, and no keeps everything.
        var asked = 0;
        var leave = false;
        refund.AskToLeave = () =>
        {
            asked++;
            return leave;
        };
        ShellCheck.Click(Named<Button>(refund, "ToReceipts"));
        Settle(window);
        var stayed = view.Refund == refund;
        leave = true;
        ShellCheck.Click(Named<Button>(refund, "ToReceipts"));
        Until(() => view.Refund is null && view.IsReady);
        Settle(window);

        if (!stayed || asked != 2 || view.Refund is not null || window.HoldsUnsavedWork || Numbers(view) != "0004 0003 0002")
        {
            yield return "Going back from a refund does not ask, or does not go to the receipts";
        }

        window.Close();
    }

    // DEC-87: a fee that is due again can get a late fine, if the school asks one.
    private static IEnumerable<string> RefundFine(ThemeService themes)
    {
        foreach (var hasFine in new[] { true, false })
        {
            var (window, _, refund) = OpenRefund(themes, new Till { HasLateFine = hasFine }, "2026-27/0004");
            var warning = Named<TextBlock>(refund, "FineWarning");
            var shown = new List<bool> { warning.IsVisible };

            foreach (var effect in new[] { "Due again", "Fee cancelled" })
            {
                Pick(Effects(refund)[1], effect);
                Settle(window);
                shown.Add(warning.IsVisible);
            }

            if (!shown.SequenceEqual([false, hasFine, false]) || warning.Text != RefundView.CanGetFine)
            {
                yield return $"The late fine of a fee that is due again: {string.Join(", ", shown)}, for a school that asks one: {hasFine}";
            }

            window.Close();
        }
    }

    private static List<ComboBox> Effects(RefundView refund) =>
        [.. GalleryCheck.Elements(refund).OfType<ComboBox>().Where(box => box.Name == "Effect")];

    private static List<MoneyBox> RefundBoxes(RefundView refund) =>
        [.. GalleryCheck.Elements(refund).OfType<MoneyBox>().Where(box => box.Name == "RefundBox")];

    private static (ShellWindow Window, ReceiptsView View, RefundView Refund) OpenRefund(
        ThemeService themes, Till till, string number, int width = 1366, int height = 720, bool dark = false)
    {
        var (window, _, view) = OpenReceipts(themes, till, Role.Principal, width, height, dark);
        OpenReceipt(view, number);
        Until(() => view.IsReady);
        ShellCheck.Click(Named<Button>(view, "AskRefund"));
        Until(() => view.Refund is { IsReady: true });
        Settle(window);
        return (window, view, view.Refund!);
    }
}
