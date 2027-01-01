using System.IO;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Reports;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI40_Reports;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

internal static partial class StudentsCheck
{
    // Issue 253 part 2 (DEC-155): the Reports page, the links, in a window of half a screen. No sideways scroll, every card inside the window, and nothing cut.
    // An open report too: the choices above the paper, the paper's own box, and Print, PDF and Excel reached by scrolling down. Existing checks, no new test ID.
    private static IEnumerable<string> NarrowReports(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var (width, height) in new[] { (1366, 720), (683, 720), (546, 576), (540, 560) })
        {
            var size = $"reports {width}";
            var (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, width, height);
            var scroll = (ScrollViewer)window.FindName("PageScroll");

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                problems.Add($"{size}: the page scrolls sideways");
            }

            var cards = ((Panel)page.Content).Children.OfType<FrameworkElement>().ToList();

            if (cards.Count == 0)
            {
                problems.Add($"{size}: the page has no cards");
            }

            foreach (var card in cards)
            {
                var right = card.TranslatePoint(new Point(card.ActualWidth, 0), scroll).X;

                if (right > scroll.ViewportWidth + 0.5)
                {
                    problems.Add($"{size}: a card of the reports is cut off by the window ({right:0} of {scroll.ViewportWidth:0})");
                }
            }

            problems.AddRange(CutTall(window, size));

            if (width is 683 or 546)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"reports-half-{width}.png"));
            }

            window.Close();

            // Every report that the principal opens, at 683 and 546: the page does not scroll sideways, the paper keeps its columns whole (only its own frame
            // scrolls sideways), the choices stand above it, it has at least 260 high, and Print, PDF and Excel are inside the window (BUG-773, BUG-775).
            var shown = 0;
            var kinds = width is 683 or 546
                ? "DailyCollection FeeTypes UnpaidFees Discounts CancelledReceipts Refunds Cheques DailyBook Expenses ClassList Admissions Left Birthdays MonthlyRegister LowAttendance ClassResults SubjectAverages SalaryRegister Advances"
                    .Split(' ').Select(Enum.Parse<ReportKind>).ToList()
                : [ReportKind.DailyCollection];

            foreach (var kind in kinds)
            {
                (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, width, height);
                scroll = (ScrollViewer)window.FindName("PageScroll");
                ShellCheck.Click(Named<Button>(page, $"Open{kind}"));
                Settle(window);
                var view = page.Report!;
                size = $"open report {kind} {width}";

                // Some reports ask for a choice first and show no paper: there is nothing to check for them here (each is opened on its own in ReportsCheck).
                var isShown = false;

                for (var wait = 0; wait < 40 && !isShown; wait++)
                {
                    isShown = view.IsReady && view.Table is not null;
                    ShellCheck.Pump();
                    Thread.Sleep(100);
                }

                if (!isShown)
                {
                    window.Close();
                    continue;
                }

                Settle(window);
                shown++;

                if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
                {
                    problems.Add($"{size}: the page scrolls sideways");
                }

                var frame = Named<ScrollViewer>(view, "PaperFrame");
                var choices = GalleryCheck.Elements(view).OfType<ReportPage>().Single();
                var stacked = width < 760;

                if (choices.IsStacked != stacked)
                {
                    problems.Add($"{size}: the choices are {(choices.IsStacked ? "above" : "beside")} the paper");
                }

                if (stacked && frame.ActualHeight < 255)
                {
                    problems.Add($"{size}: the paper has only {frame.ActualHeight:0} high");
                }

                foreach (var part in new FrameworkElement[] { frame, choices.ExcelButton!, choices.PdfButton!, choices.PrintButton! })
                {
                    var edge = part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X;

                    if (edge > scroll.ViewportWidth + 0.5)
                    {
                        problems.Add($"{size}: {part.Name.Replace("PART_", string.Empty, StringComparison.Ordinal)} is cut off by the window ({edge:0} of {scroll.ViewportWidth:0})");
                    }
                }

                // No amount, date or receipt number is broken in two, as in WholeWords. The frame may scroll sideways, so the words are measured, not looked at.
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
                        problems.Add($"{size}: {text.Text} is broken in two");
                    }
                }

                if (kind == ReportKind.DailyCollection)
                {
                    problems.AddRange(CutTall(window, size));

                    if (width is 683 or 546)
                    {
                        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"report-half-{width}.png"));
                    }
                }

                window.Close();
            }

            if (width is 683 or 546 && shown < 3)
            {
                problems.Add($"open reports at {width}: only {shown} kinds of report showed a paper");
            }
        }

        return problems;
    }
}
