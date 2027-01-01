using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI40_Reports;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

internal static partial class StudentsCheck
{
    // Issue 253 part 2 (DEC-155): the Reports page, the links, in a window of half a screen. No sideways scroll, every card inside the window, and nothing cut.
    // An open report is not part of this change: its choices, preview and paper keep the least width (listed in the pull request). Existing checks, no new test ID.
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
        }

        return problems;
    }
}
