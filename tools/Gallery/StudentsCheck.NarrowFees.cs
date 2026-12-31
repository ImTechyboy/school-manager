using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI15_Unpaid;
using SchoolManager.Desktop.Screens.UI16_Receipts;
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
            var corner = part.TranslatePoint(new Point(part.ActualWidth, part.ActualHeight), scroll);

            if (corner.X > scroll.ViewportWidth + 0.5 || corner.Y > scroll.ActualHeight + 0.5)
            {
                problems.Add($"{size}: {name} is cut off by the window ({corner.X:0} of {scroll.ViewportWidth:0})");
            }
        }

        if (GalleryCheck.Elements(table).OfType<ScrollViewer>().FirstOrDefault() is { ScrollableWidth: > 0.5 })
        {
            problems.Add($"{size}: the table scrolls sideways");
        }

        problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"{size}: {problem}"));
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

        problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"{size} with the panel: {problem}"));
        problems.AddRange(TotalWord(view, $"{size} with the panel"));

        if (size.EndsWith("683") || size.EndsWith("546"))
        {
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{picture}-panel.png"));
        }

        return problems;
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
