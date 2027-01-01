using System.Windows;
using System.Windows.Controls;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Shell;

namespace SchoolManager.Gallery;

/// <summary>
/// Issue 253 (DEC-155): what a page of the shell must satisfy in a window of half a screen and in the smallest one. The page
/// scrolls down only, nothing runs past the right edge and nothing is cut. The first few overruns are named, with how far.
/// </summary>
internal static class HalfWidthProbe
{
    /// <summary>The widths and heights that Issue 253 asks for.</summary>
    internal static readonly (int Width, int Height)[] Sizes = [(683, 720), (546, 576), (540, 560)];

    /// <summary>
    /// The grid of a table fits the rows to its columns in steps of its own after a layout (the rows of the Payroll table were 714 wide in a
    /// table of 442 when they were read too soon). The page is given up to about a second to settle: layout, wait, until no row is wider than its
    /// table. If it never does, false is returned and the problem is reported by the checks that follow.
    /// </summary>
    internal static bool Settle(ShellWindow window, FrameworkElement page)
    {
        for (var tries = 0; tries < 50 && RowWiderThanTable(page); tries++)
        {
            window.UpdateLayout();
            ShellCheck.Pump();
            Thread.Sleep(10);
        }

        window.UpdateLayout();
        ShellCheck.Pump();
        return !RowWiderThanTable(page);
    }

    private static bool RowWiderThanTable(FrameworkElement page) => GalleryCheck.Elements(page).OfType<ListTable>()
        .Where(table => table.IsVisible && table.Spare.Count > 0)
        .Any(table => GalleryCheck.Elements(table).OfType<FrameworkElement>()
            .Any(one => one.IsVisible && one.GetType().Name == "DataGridCellsPanel" && one.ActualWidth > table.ActualWidth + 0.5));

    internal static IEnumerable<string> Problems(ShellWindow window, FrameworkElement page, string size)
    {
        Settle(window, page);
        var scroll = (ScrollViewer)window.FindName("PageScroll");

        if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
        {
            yield return $"{size}: the page scrolls sideways by {scroll.ScrollableWidth:0}";
        }

        foreach (var part in GalleryCheck.Elements(page).OfType<FrameworkElement>()
            .Where(one => one.IsVisible && one.ActualWidth > 0 && one is TextBlock or Button or TextBox or ComboBox or ListTable
                && !InsideSideScroll(one, scroll))
            .Select(one => (Part: one, Edge: one.TranslatePoint(new Point(one.ActualWidth, 0), scroll).X))
            .Where(one => one.Edge > scroll.ViewportWidth + 0.5)
            .Take(4))
        {
            yield return $"{size}: {part.Part.GetType().Name} {(part.Part is TextBlock text ? text.Text : part.Part.Name)} ends at {part.Edge:0} of {scroll.ViewportWidth:0}";
        }

        // Text shortened with dots where the whole text would need more room (DEC-155: names wrap, they are never cut with dots).
        foreach (var text in GalleryCheck.Elements(page).OfType<TextBlock>()
            .Where(one => one.IsVisible && one.ActualWidth > 0 && one.TextTrimming != TextTrimming.None && one.TextWrapping == TextWrapping.NoWrap && one.Text.Length > 0)
            .Take(200))
        {
            text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (text.DesiredSize.Width > text.ActualWidth + 0.5)
            {
                yield return $"{size}: \"{text.Text}\" is cut with dots ({text.DesiredSize.Width:0} needed, {text.ActualWidth:0} shown)";
            }
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{size}: {problem}";
        }
    }

    // A part inside a scroll area of its own, which scrolls sideways by design (the amounts of Class amounts), may stand past the edge of it.
    private static bool InsideSideScroll(DependencyObject part, ScrollViewer pageScroll)
    {
        for (var up = System.Windows.Media.VisualTreeHelper.GetParent(part); up is not null; up = System.Windows.Media.VisualTreeHelper.GetParent(up))
        {
            if (up is ScrollViewer other && other != pageScroll && other.HorizontalScrollBarVisibility != ScrollBarVisibility.Disabled)
            {
                return true;
            }
        }

        return false;
    }
}
