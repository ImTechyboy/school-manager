using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens;
using SchoolManager.Desktop.Screens.UI14_CollectFee;
using SchoolManager.Desktop.Screens.UI15_Unpaid;
using SchoolManager.Desktop.Screens.UI44_History;
using SchoolManager.Desktop.Screens.UI16_Receipts;
using SchoolManager.Desktop.Screens.UI18_Refund;
using SchoolManager.Desktop.Screens.UI17_Cheques;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

internal static partial class StudentsCheck
{
    // Issue 253 part 2 (DEC-155): Receipts and Unpaid fees in a window of half a screen, as Students. No sideways scroll, the boxes and Excel and Print
    // inside the window, the table without a scroll bar of its own, and, with the panel open, the boxes and the list clear of it (or the panel takes
    // the whole page). Existing checks, no new test ID.
    private static IEnumerable<string> NarrowFees(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var (width, height) in new[] { (1366, 720), (683, 720), (546, 576), (540, 560) })
        {
            problems.AddRange(NarrowReceipts(themes, folder, width, height));
            problems.AddRange(NarrowUnpaid(themes, folder, width, height));
            problems.AddRange(NarrowCollect(themes, folder, width, height));
            problems.AddRange(NarrowCheques(themes, folder, width, height));
            problems.AddRange(NarrowHistory(themes, folder, width, height));

            if (width is 683 or 546 or 540)
            {
                problems.AddRange(NarrowRefund(themes, folder, width, height));
            }
        }

        return problems;
    }

    private static IEnumerable<string> NarrowReceipts(ThemeService themes, string folder, int width, int height)
    {
        var size = $"receipts {width}";
        var (window, _, view) = OpenReceipts(themes, new Till(), Role.Accountant, width, height);
        var problems = NarrowList(window, view, size, ["From", "To", "PaidByFilter", "StatusFilter", "NumberOrName"], folder, $"receipts-half-{width}");
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
        var first = table.Items.Cast<ReceiptListLine>().First();

        foreach (var cell in GalleryCheck.Elements(table).OfType<TextBlock>().Where(one => one.Text == first.Student))
        {
            var right = cell.TranslatePoint(new Point(cell.ActualWidth, 0), table).X;

            if (right > table.ActualWidth + 0.5 || cell.TextTrimming != TextTrimming.None)
            {
                problems.Add($"{size}: the student's name is cut or runs out of the table");
            }
        }

        OpenReceipt(view, first.Number);
        Until(() => GalleryCheck.Elements(view).OfType<Drawer>().Any(one => one.IsOpen));
        Until(() => view.IsReady);
        Settle(window);
        problems.AddRange(NarrowPanel(window, view, size, ["From", "To", "PaidByFilter", "StatusFilter", "NumberOrName"], folder, $"receipts-half-{width}"));
        window.Close();
        return problems;
    }

    // Issue 253: the refund form takes the place of the list and fits a window of half a screen too. No sideways scroll bar, nothing past the right edge, the table
    // without the column of what was paid, and every fee can be read (the Fee column keeps its room). A picture of the smallest size is saved.
    private static IEnumerable<string> NarrowRefund(ThemeService themes, string folder, int width, int height)
    {
        var size = $"refund {width}";
        var (window, _, refund) = OpenRefund(themes, new Till(), "2026-27/0004", width, height);
        Settle(window);
        var problems = HalfWidthProbe.Problems(window, refund, size).ToList();
        problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"{size}: {problem}"));
        var table = Named<RefundTable>(refund, "RefundTable");

        if (!table.Narrow)
        {
            problems.Add($"{size}: the table still shows the column of what was paid");
        }

        // The names of the fees are not squeezed: the first column of the table keeps at least 80.
        var fee = GalleryCheck.Elements(table).OfType<TextBlock>().FirstOrDefault(text => text.IsVisible && text.Text == "Fee");

        if (fee is null || fee.ActualWidth < 30 || Grid.GetColumn(fee) != 0 || table.Child is not Grid grid || grid.ColumnDefinitions[0].ActualWidth < 80)
        {
            problems.Add($"{size}: the Fee column of the refund table is too narrow to read the names of the fees");
        }

        foreach (var box in RefundBoxes(refund).Concat<FrameworkElement>(Effects(refund)))
        {
            var right = box.TranslatePoint(new Point(box.ActualWidth, 0), table).X;

            if (right > table.ActualWidth + 0.5)
            {
                problems.Add($"{size}: {(box is MoneyBox ? "a refund box" : "a choice of what happens to the fee")} ends at {right:0} of {table.ActualWidth:0}");
            }
        }

        // BUG-832: a refund of more than can be paid back says why in the footer beside the button, where it is in view (the message under the table is
        // out of sight when each fee takes two rows). BUG-834: a refund of ten lakh or more is shown whole in its box.
        if (RefundBoxes(refund) is [_, { IsEnabled: true } second, ..])
        {
            second.Text = "99999999";
            Settle(window);
            var line = (TextBlock)window.FindName("StatusLine");
            var seen = line.IsVisible && line.Text.Length > 0 && line.TranslatePoint(new Point(line.ActualWidth, 0), (FrameworkElement)window.Content).X <= ((FrameworkElement)window.Content).ActualWidth + 0.5;

            if (!seen || line.Text != refund.Status || refund.Status.Length == 0)
            {
                problems.Add($"{size}: a refund of more than can be paid back does not say why in the footer (\"{line.Text}\")");
            }

            second.Text = "1234567";
            Settle(window);
            var probe = new TextBlock { Text = second.Text, FontSize = second.FontSize, FontFamily = second.FontFamily };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (second.ActualWidth < probe.DesiredSize.Width + 8)
            {
                problems.Add($"{size}: the refund box ({second.ActualWidth:0}) is too narrow for 12,34,567");
            }

            second.Text = string.Empty;
            Settle(window);
        }
        else
        {
            problems.Add($"{size}: the second refund box is not there to type in, so the message in the footer was not checked");
        }

        if (width == 546)
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "refund-half-546.png"));
        }

        window.AskToLeave = () => true;
        window.Close();
        return problems;
    }

    // Collect fee is the first tab of the Fees page, opened as the program does, for a student who owes a month. Under about 960 wide the receipt stands
    // under the form, the date under the amount and the reference under the months, and under 640 the fee table leaves out its Status column. The
    // form scrolls in its own part, so only what is at the top is asked to be reached by scrolling the page.
    private static IEnumerable<string> NarrowCollect(ThemeService themes, string folder, int width, int height)
    {
        var size = $"collect fee {width}";
        var desk = new Desk();
        var page = new FeesPage(
        [
            new FeesTab("Collect fee", () => new CollectFeeView(
                new CollectFeeParts(
                    new School(), desk, desk, desk, desk, new PrincipalApproval(new Nobody()), new School(), "Sunrise Public School", desk.Logged.Add),
                User(Role.Accountant), 1)),
        ]);
        var window = ShellCheck.Open(themes, Role.Accountant, width, height, false, at => at == PageId.Fees ? page : null);
        window.Go(PageId.Fees);
        Settle(window);
        var view = (CollectFeeView)page.Screen;
        Until(() => view.IsReady && Named<TextBox>(view, "StudentBox").Text.Length > 0);
        Named<MoneyBox>(view, "AmountReceived").Text = "4000";
        Until(() => view.IsReady);
        Settle(window);
        var problems = new List<string>();
        var scroll = (ScrollViewer)window.FindName("PageScroll");

        if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
        {
            problems.Add($"{size}: the page scrolls sideways");
        }

        foreach (var name in new[] { "AmountReceived", "Fill", "PaidBy" })
        {
            if (NotReached(scroll, GalleryCheck.Elements(view).First(one => one.Name == name), size, name) is { } problem)
            {
                problems.Add(problem);
            }
        }

        // Down the form the parts are reached by its own scroll bar: only their right edge is asked for.
        foreach (var name in new[] { "FeeTable", "ReceiptPreview", "Months" })
        {
            var part = GalleryCheck.Elements(view).First(one => one.Name == name);
            var right = part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X;

            if (right > scroll.ViewportWidth + 0.5)
            {
                problems.Add($"{size}: {name} is cut off by the window ({right:0} of {scroll.ViewportWidth:0})");
            }
        }

        // The receipt stands under the form (not beside it) when the page is narrow, and the Status column is left out only under 640.
        var receipt = GalleryCheck.Elements(view).First(one => one.Name == "ReceiptPreview");
        var status = GalleryCheck.Elements(view).OfType<StatusPill>().FirstOrDefault(pill => Named<FeeTable>(view, "FeeTable").IsAncestorOf(pill));

        if (view.ActualWidth < 640 && status is { IsVisible: true })
        {
            problems.Add($"{size}: the fee table still shows its Status column at {view.ActualWidth:0} wide");
        }

        if (view.ActualWidth is >= 640 and < 960 && status is not { IsVisible: true })
        {
            problems.Add($"{size}: the fee table has no Status column at {view.ActualWidth:0} wide");
        }

        if (view.ActualWidth < 960 && receipt.TranslatePoint(default, scroll).X > 100)
        {
            problems.Add($"{size}: the receipt stands beside the form at {view.ActualWidth:0} wide, and should stand under it");
        }

        problems.AddRange(CutTall(window, size));
        problems.AddRange(FooterWords(window, size));

        if (width is 683 or 546)
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"collect-half-{width}.png"));
        }

        // BUG-767: after Save and print the receipt is still on the page, under "The payment is saved" (as in a wide window), the saved page is not cut,
        // and it stays when the window goes wide and back.
        // BUG-769: a save that is refused while the form is scrolled down to the receipt shows its message inside the visible part of the page.
        desk.SaveProblem = Busy;

        for (var above = (DependencyObject)Named<TextBlock>(view, "Message"); above is not null; above = System.Windows.Media.VisualTreeHelper.GetParent(above))
        {
            (above as ScrollViewer)?.ScrollToEnd();
        }

        Settle(window);
        ShellCheck.Click(view.MainButton!);
        Until(() => view.IsReady);
        Settle(window);
        var refusal = Named<TextBlock>(view, "Message");
        var refusalAt = refusal.TranslatePoint(default, scroll).Y;

        if (refusal.Text != Busy || refusalAt < -0.5 || refusalAt + refusal.ActualHeight > scroll.ViewportHeight + 0.5)
        {
            problems.Add($"{size}: the message of a refused save is not in view ({refusalAt:0} of {scroll.ViewportHeight:0}): {refusal.Text}");
        }

        desk.SaveProblem = null;
        ShellCheck.Click(view.MainButton!);
        Until(() => view.Saved is not null && view.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(view).Contains("Receipt no. 2026-27/0001") || !GalleryCheck.Elements(view).Any(one => one.Name == "ReceiptPreview" && one.IsVisible && one.ActualHeight > 0))
        {
            problems.Add($"{size}: the receipt is not on the page after the payment is saved");
        }

        problems.AddRange(CutTall(window, $"{size} after saving"));

        foreach (var at in new[] { 1366, width })
        {
            window.Width = at;
            ((FrameworkElement)window.Content).Width = at;
            Settle(window);
            var again = GalleryCheck.Elements(view).FirstOrDefault(one => one.Name == "ReceiptPreview" && one.IsVisible && one.ActualHeight > 0);

            if (again is null || !SettingsCheck.Words(view).Contains("Receipt no. 2026-27/0001"))
            {
                problems.Add($"{size}: the receipt is not on the page after the window went to {at} wide");
            }
        }

        window.AskToLeave = () => true;
        window.Close();
        return problems;
    }

    // Cheques is a tab of the Fees page, opened as the program does. In a narrow window the name, the amount and the two buttons stay; the days waiting,
    // the date, the cheque number and then the status hide (DEC-152). The cheque is in the panel when a row is opened.
    private static IEnumerable<string> NarrowCheques(ThemeService themes, string folder, int width, int height)
    {
        var size = $"cheques {width}";
        string[] boxes = ["ChequeStatusFilter", "ChequeSearch"];
        var (window, view) = OpenCheques(themes, new ChequeBox { BounceCharge = Rupees(200) }, Role.Accountant, width, height);
        var problems = NarrowList(window, view, size, boxes, folder, $"cheques-half-{width}");
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();

        foreach (var button in ButtonsInRows(view))
        {
            var right = button.TranslatePoint(new Point(button.ActualWidth, 0), table).X;

            if (button.IsVisible && right > table.ActualWidth + 0.5)
            {
                problems.Add($"{size}: the button {button.Content} runs out of the table");
            }
        }

        // Planner ruling (DEC-160): at half width (683) the status is still shown; it hides last of all, at about 546.
        if (width == 683 && table.Columns.FirstOrDefault(one => Equals(one.Header, "Status")) is { Visibility: not Visibility.Visible })
        {
            problems.Add($"{size}: the Status column is hidden at half width");
        }

        var first = table.Items.Cast<ChequeLine>().First();
        _ = view.Side.OpenAsync(first.Row);
        Until(() => GalleryCheck.Elements(view).OfType<Drawer>().Any(one => one.IsOpen));
        Until(() => view.IsReady);
        Settle(window);
        problems.AddRange(NarrowPanel(window, view, size, boxes, folder, $"cheques-half-{width}"));

        // BUG-780: the question before a cheque is marked shows its number in the visible part of the page, without scrolling.
        // Two cheques of one student can be of the same amount, and the bank's paper shows the number.
        _ = view.Side.OpenAsync(first.Row, ChequeStatus.Cleared);
        Until(() => view.IsReady);
        Settle(window);
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        var named = GalleryCheck.Elements(view).OfType<TextBlock>().FirstOrDefault(text => text.IsVisible && text.Text.StartsWith(ChequeWords.NameOf(first.Row) + ", ", StringComparison.Ordinal));

        if (named is null)
        {
            problems.Add($"{size}: the question before marking a cheque does not name the cheque");
        }
        else
        {
            // BUG-786: the line of the question ("Cheque 004512, ..."), not the title of the panel, is inside the visible part of the page.
            var top = named.TranslatePoint(default, scroll).Y;
            var bottom = named.TranslatePoint(new Point(0, named.ActualHeight), scroll).Y;

            if (top < -0.5 || bottom > scroll.ViewportHeight + 0.5)
            {
                problems.Add($"{size}: the number of the cheque is not in view when the question is asked ({top:0} to {bottom:0} of {scroll.ViewportHeight:0})");
            }
        }


        window.Close();
        return problems;
    }

    // History is a tab of the Settings page, so it is opened there, as the program does (BUG-763, BUG-765).
    private static IEnumerable<string> NarrowHistory(ThemeService themes, string folder, int width, int height)
    {
        var size = $"history {width}";
        var (window, page) = SettingsCheck.Open(themes, new SettingsCheck.School(), width, height);
        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().First();
        tabs.SelectedIndex = tabs.Items.Cast<string>().ToList().IndexOf("History");

        // A section loads its content a moment after it is chosen (BUG-788).
        Until(() => GalleryCheck.Elements(page).OfType<HistoryView>().Any());
        var view = GalleryCheck.Elements(page).OfType<HistoryView>().Single();
        Until(() => view.IsReady && SettingsCheck.Words(view).Contains("Receipt saved"));
        Settle(window);
        string[] boxes = ["From", "To", "UserFilter", "TypeFilter"];
        var problems = NarrowList(window, view, size, boxes, folder, $"history-half-{width}");
        OpenRow(view, "Student's details changed");
        Until(() => view.Side.IsOpen);
        Settle(window);
        problems.AddRange(NarrowPanel(window, view, size, boxes, folder, $"history-half-{width}"));
        window.Close();
        return problems;
    }

    private static IEnumerable<string> NarrowUnpaid(ThemeService themes, string folder, int width, int height)
    {
        var size = $"unpaid fees {width}";
        var (window, view) = OpenUnpaid(themes, new Owing(), Role.Accountant, width, height);
        string[] boxes = ["Class", "DaysLate", "Smallest"];
        var problems = NarrowList(window, view, size, boxes, folder, $"unpaid-half-{width}");
        view.ChooseWhere = (name, _) => name;
        Tick(view, "Asha Rao");
        ShellCheck.Click(Named<Button>(view, "PrintSlips"));
        Until(() => Named<Drawer>(view, "PrintSide").IsOpen);
        Settle(window);
        problems.AddRange(NarrowPanel(window, view, size, boxes, folder, $"unpaid-half-{width}"));
        window.Close();
        return problems;
    }

    // The page with no panel: nothing scrolls sideways, and every box and button is inside the window.
    private static List<string> NarrowList(ShellWindow window, FrameworkElement view, string size, string[] boxes, string folder, string picture)
    {
        var problems = new List<string>();
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();

        if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
        {
            problems.Add($"{size}: the page scrolls sideways");
        }

        foreach (var (name, part) in Parts(view, boxes))
        {
            if (NotReached(scroll, part, size, name) is { } problem)
            {
                problems.Add(problem);
            }
        }

        // BUG-758: in a window of 546 x 576 (half of a small laptop) at least two whole rows are in the list (the page is at least 460 high and scrolls down).
        if (size.EndsWith("546"))
        {
            var whole = GalleryCheck.Elements(table).OfType<DataGridRow>().Count(row =>
                row.IsVisible && row.TranslatePoint(new Point(0, row.ActualHeight), table).Y <= table.ActualHeight + 0.5);

            if (whole < 2)
            {
                problems.Add($"{size}: only {whole} whole row(s) of the list are in view");
            }
        }

        // DEC-159: on a money list the class goes before the number or the days late the clerk acts on.
        foreach (var (first, later) in new[] { ("Class", "Number"), ("Class", "Days late") })
        {
            var early = table.Columns.FirstOrDefault(one => Equals(one.Header, first));
            var last = table.Columns.FirstOrDefault(one => Equals(one.Header, later));

            if (early is not null && last is not null && early.Visibility == Visibility.Visible && last.Visibility != Visibility.Visible)
            {
                problems.Add($"{size}: the {later} column is hidden while the Class column is still shown");
            }
        }

        if (GalleryCheck.Elements(table).OfType<ScrollViewer>().FirstOrDefault() is { ScrollableWidth: > 0.5 })
        {
            problems.Add($"{size}: the table scrolls sideways");
        }

        problems.AddRange(CutTall(window, size));
        problems.AddRange(TotalWord(view, size));
        problems.AddRange(GalleryCheck.TotalRowProblems(view).Select(problem => $"{size}: {problem}"));

        if (size.EndsWith("683") || size.EndsWith("546"))
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{picture}-list.png"));
        }

        return problems;
    }

    // The panel is open: the table and the boxes stop where it starts, or it takes the whole page; and nothing scrolls sideways.
    private static List<string> NarrowPanel(ShellWindow window, FrameworkElement view, string size, string[] boxes, string folder, string picture)
    {
        var problems = new List<string>();
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        var table = GalleryCheck.Elements(view).OfType<ListTable>().Single();
        var drawer = GalleryCheck.Elements(view).OfType<Drawer>().First(one => one.IsOpen);
        var drawerLeft = drawer.TranslatePoint(default, scroll).X;
        var pageLeft = view.TranslatePoint(default, scroll).X;
        var wholePage = drawer.ActualWidth >= view.ActualWidth - 1;

        if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
        {
            problems.Add($"{size}: with the panel open the page scrolls sideways");
        }

        if (!wholePage)
        {
            var tableEnd = table.TranslatePoint(new Point(table.ActualWidth, 0), scroll).X;

            if (tableEnd > drawerLeft + 0.5)
            {
                problems.Add($"{size}: the table runs under the open panel ({tableEnd:0} of {drawerLeft:0})");
            }

            // The boxes above the list (Excel and Print stand under the list, not beside the panel).
            foreach (var (name, part) in Parts(view, boxes).Where(one => one.Name is not ("Excel" or "Print")))
            {
                if (part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X > drawerLeft + 0.5)
                {
                    problems.Add($"{size}: {name} runs under the open panel");
                }
            }

            if (view.ActualWidth - drawer.ActualWidth < 299)
            {
                problems.Add($"{size}: the panel leaves {view.ActualWidth - drawer.ActualWidth:0} for the list, and should take the whole page");
            }
        }
        else if (Math.Abs(drawerLeft - pageLeft) > 1)
        {
            problems.Add($"{size}: the open panel takes the whole page but does not start at its left edge");
        }

        problems.AddRange(CutTall(window, $"{size} with the panel"));
        problems.AddRange(TotalWord(view, $"{size} with the panel"));

        if (size.EndsWith("683") || size.EndsWith("546"))
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{picture}-panel.png"));
        }

        return problems;
    }

    // The page of a narrow window is at least 460 high and scrolls down, and a part under the lower edge counts as cut by Cut. So the window is made tall
    // for a moment: nothing is then under the edge, and Cut finds what is cut sideways. That a part under the edge can be reached is proved by NotReached.
    private static List<string> CutTall(ShellWindow window, string size)
    {
        var content = (FrameworkElement)window.Content;
        var height = content.Height;
        content.Height = 1100;
        Settle(window);
        var found = GalleryCheck.Cut(content).Select(problem => $"{size}: {problem}").ToList();
        content.Height = height;
        Settle(window);
        return found;
    }

    // BUG-758: the page of a narrow window is at least 460 high and scrolls down. Every box and button is inside the window sideways, and a part under the
    // lower edge can be reached by scrolling down (Excel and Print may be there at first).
    private static string? NotReached(ScrollViewer scroll, FrameworkElement part, string size, string name)
    {
        var right = part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X;

        if (right > scroll.ViewportWidth + 0.5)
        {
            return $"{size}: {name} is cut off by the window ({right:0} of {scroll.ViewportWidth:0})";
        }

        scroll.ScrollToVerticalOffset(scroll.ScrollableHeight);
        scroll.UpdateLayout();
        var bottom = part.TranslatePoint(new Point(0, part.ActualHeight), scroll).Y;
        scroll.ScrollToVerticalOffset(0);
        scroll.UpdateLayout();
        return bottom > scroll.ViewportHeight + 0.5 ? $"{size}: {name} cannot be reached by scrolling down" : null;
    }

    // BUG-756: the word "Total" stands under the list even when the first column is hidden.
    // BUG-856: the words in the footer ("Balanced: ₹4,000 / ₹4,000 ✓") stand beside the buttons only when they have at least 160; otherwise the buttons go
    // under them. No word of them is ever broken over two lines, and the buttons are in the window.
    private static IEnumerable<string> FooterWords(ShellWindow window, string size)
    {
        var line = (TextBlock)window.FindName("StatusLine");
        var root = (FrameworkElement)window.Content;

        if (line.Text.Length == 0 || !line.IsVisible)
        {
            yield return $"{size}: the footer has no words to look at";
            yield break;
        }

        foreach (var word in line.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var probe = new TextBlock { Text = word, FontSize = line.FontSize, FontFamily = line.FontFamily, FontWeight = line.FontWeight, FontStyle = line.FontStyle };
            probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (probe.DesiredSize.Width > line.ActualWidth + 0.5)
            {
                yield return $"{size}: the word \"{word}\" of the footer is broken over two lines ({probe.DesiredSize.Width:0} needed, {line.ActualWidth:0} shown)";
            }
        }

        // BUG-858: when the buttons stand under the words, the words do not touch the line above, and the buttons do not touch the bottom of the window.
        if (line.Parent is FooterLine footer)
        {
            var wordsTop = line.TranslatePoint(default, footer).Y;
            var wordsBottom = wordsTop + line.ActualHeight;
            var under = footer.Children.OfType<FrameworkElement>().Skip(1).FirstOrDefault();

            if (under is { ActualHeight: > 0 } && under.TranslatePoint(default, footer).Y >= wordsBottom - 0.5)
            {
                var buttonsTop = under.TranslatePoint(default, footer).Y;

                if (wordsTop < 7.5 || buttonsTop - wordsBottom < 3.5 || footer.ActualHeight - (buttonsTop + under.ActualHeight) < 7.5)
                {
                    yield return $"{size}: the buttons under the words of the footer leave {wordsTop:0} above the words, {buttonsTop - wordsBottom:0} between, {footer.ActualHeight - (buttonsTop + under.ActualHeight):0} under";
                }
            }
        }

        foreach (var button in GalleryCheck.Elements(window).OfType<Button>().Where(one => one.IsVisible && one.ActualWidth > 0 && line.Parent is Panel parent && parent.Children.OfType<FrameworkElement>().Any(part => part.IsAncestorOf(one))))
        {
            var right = button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), root);

            if (right.X > root.ActualWidth + 0.5 || right.Y > root.ActualHeight + 0.5)
            {
                yield return $"{size}: a button of the footer ends at {right.X:0}, {right.Y:0} of {root.ActualWidth:0}, {root.ActualHeight:0}";
            }
        }
    }

    private static IEnumerable<string> TotalWord(FrameworkElement view, string size)
    {
        foreach (var table in GalleryCheck.Elements(view).OfType<ListTable>().Where(table => table.IsVisible))
        {
            var row = GalleryCheck.Elements(table).OfType<StackPanel>().FirstOrDefault(panel => panel.Name == "PART_Totals");

            if (row is { IsVisible: true } && !row.Children.OfType<TextBlock>().Any(cell => cell.IsVisible && cell.Text == "Total"))
            {
                yield return $"{size}: the total row has no word \"Total\"";
            }
        }
    }

    private static List<(string Name, FrameworkElement Part)> Parts(FrameworkElement view, string[] boxes)
    {
        var parts = boxes
            .Select(name => (name, Part: GalleryCheck.Elements(view).First(one => one.Name == name)))
            .ToList();

        if (GalleryCheck.Elements(view).OfType<ListPage>().FirstOrDefault() is { } list)
        {
            if (list.ExcelButton is { } excel)
            {
                parts.Add(("Excel", excel));
            }

            if (list.PrintButton is { } print)
            {
                parts.Add(("Print", print));
            }
        }

        return parts;
    }
}
