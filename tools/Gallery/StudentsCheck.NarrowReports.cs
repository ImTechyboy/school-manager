using System.IO;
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

            if (width < 540 || width > 1366)
            {
                continue;
            }

            (window, page) = OpenReports(themes, new Books(new School()), Role.Principal, width, height);
            scroll = (ScrollViewer)window.FindName("PageScroll");
            var view = OpenReport(window, page, ReportKind.DailyCollection);
            size = $"open report {width}";

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                problems.Add($"{size}: the page scrolls sideways");
            }

            var paper = Named<ListBox>(view, "PaperLines");
            var choices = GalleryCheck.Elements(view).OfType<ReportPage>().Single();
            var stacked = width < 760;

            if (choices.IsStacked != stacked)
            {
                problems.Add($"{size}: the choices are {(choices.IsStacked ? "above" : "beside")} the paper");
            }

            foreach (var part in new FrameworkElement[] { paper, choices.ExcelButton!, choices.PdfButton!, choices.PrintButton! })
            {
                var edge = part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X;

                if (edge > scroll.ViewportWidth + 0.5)
                {
                    problems.Add($"{size}: {part.Name.Replace("PART_", string.Empty, StringComparison.Ordinal)} is cut off by the window ({edge:0} of {scroll.ViewportWidth:0})");
                }
            }

            problems.AddRange(CutTall(window, size));

            if (width is 683 or 546)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"report-half-{width}.png"));
            }

            window.Close();
        }

        return problems;
    }
}
