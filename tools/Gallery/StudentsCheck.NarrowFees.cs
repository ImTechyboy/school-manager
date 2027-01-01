using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI15_Unpaid;
using SchoolManager.Desktop.Screens.UI44_History;
using SchoolManager.Desktop.Screens.UI16_Receipts;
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
            problems.AddRange(NarrowCheques(themes, folder, width, height));
            problems.AddRange(NarrowHistory(themes, folder, width, height));

            if (width is 683 or 546)
            {
                problems.AddRange(NarrowRefund(themes, width, height));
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

    // BUG-754: the refund form takes the place of the list. It was not made for a narrow window, so the page keeps its least width and scrolls sideways
    // while it shows, and every fee can be read.
    private static IEnumerable<string> NarrowRefund(ThemeService themes, int width, int height)
    {
        var (window, _, refund) = OpenRefund(themes, new Till(), "2026-27/0004", width, height);
        Settle(window);
        var problems = GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"refund {width}: {problem}").ToList();

        foreach (var column in GalleryCheck.Elements(refund).OfType<ListTable>().SelectMany(table => table.Columns).Where(one => Equals(one.Header, "Fee")))
        {
            if (column.ActualWidth < 80)
            {
                problems.Add($"refund {width}: the Fee column is only {column.ActualWidth:0} wide, so the names of the fees cannot be read");
            }
        }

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
        var named = GalleryCheck.Elements(view).OfType<TextBlock>().FirstOrDefault(text => text.IsVisible && text.Text.StartsWith(ChequeWords.NameOf(first.Row), StringComparison.Ordinal));

        if (named is null)
        {
            problems.Add($"{size}: the question before marking a cheque does not name the cheque");
        }
        else
        {
            var bottom = named.TranslatePoint(new Point(0, named.ActualHeight), scroll).Y;

            if (bottom > scroll.ViewportHeight + 0.5)
            {
                problems.Add($"{size}: the number of the cheque is not in view when the question is asked ({bottom:0} of {scroll.ViewportHeight:0})");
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
