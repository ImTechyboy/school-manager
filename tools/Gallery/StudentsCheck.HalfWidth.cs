using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Application.Security;

namespace SchoolManager.Gallery;

internal static partial class StudentsCheck
{
    // Issue 253 (DEC-155): the full-size windows too, with the panel open (as Receipts does). In a window of half a screen the list needs no sideways scroll bar. The boxes above it wrap, the name is
    // whole (it wraps and is never cut with dots), the spare columns are hidden, Excel and Print stay in the window, and an open
    // panel leaves the boxes above the list clear, or takes the whole page when there is too little room beside it.
    private static IEnumerable<string> HalfWidth(ThemeService themes, string folder)
    {
        foreach (var (width, height) in new[] { (1920, 1032), (1366, 720), (1080, 560), (683, 720), (546, 576), (540, 560) })
        {
            var size = $"students {width}";
            var (window, page) = Open(themes, new School(), Role.Principal, width, height);
            var scroll = (ScrollViewer)window.FindName("PageScroll");
            var table = GalleryCheck.Elements(page).OfType<ListTable>().Single();
            var list = GalleryCheck.Elements(page).OfType<ListPage>().First();
            var problems = new List<string>();

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                problems.Add($"{size}: the page scrolls sideways");
            }

            // The boxes above the list, Excel and Print: inside the part of the window the page has.
            var parts = new List<(string Name, FrameworkElement Part)>
            {
                ("Class", Named<ComboBox>(page, "Class")),
                ("Section", Named<ComboBox>(page, "Section")),
                ("Status", Named<ComboBox>(page, "Status")),
                ("the search box", Named<TextBox>(page, "NameBox")),
            };

            if (list.ExcelButton is { } excel)
            {
                parts.Add(("Excel", excel));
            }

            if (list.PrintButton is { } print)
            {
                parts.Add(("Print", print));
            }

            foreach (var (name, part) in parts)
            {
                if (NotReached(scroll, part, size, name) is { } problem)
                {
                    problems.Add(problem);
                }
            }

            // The table: no sideways scroll bar of its own, and the name and the status always there. The name is whole.
            var inner = GalleryCheck.Elements(table).OfType<ScrollViewer>().FirstOrDefault();

            if (inner is { ScrollableWidth: > 0.5 })
            {
                problems.Add($"{size}: the table scrolls sideways");
            }

            foreach (var heading in new[] { "Name", "Status" })
            {
                var column = table.Columns.FirstOrDefault(one => Equals(one.Header, heading));

                if (column is null || column.Visibility != Visibility.Visible || column.ActualWidth < 20)
                {
                    problems.Add($"{size}: the {heading} column is not shown");
                }
            }

            foreach (var cell in GalleryCheck.Elements(table).OfType<TextBlock>().Where(one => one.Text == "Asha Rao"))
            {
                var right = cell.TranslatePoint(new Point(cell.ActualWidth, 0), table).X;
                var left = cell.TranslatePoint(default, table).X;

                if (left < -0.5 || right > table.ActualWidth + 0.5 || cell.TextTrimming != TextTrimming.None)
                {
                    problems.Add($"{size}: the name is cut or runs out of the table");
                }
            }

            problems.AddRange(CutTall(window, size));

            // At 1366 and 1080 this is the very window of students-Light-{width}-list.png (the same page, size and look), so it is not saved twice.
            if (width is not (540 or 1366 or 1080))
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"students-half-{width}-list.png"));
            }

            // An open panel: the boxes above the list stay clear of it, or it takes the whole page.
            OpenRow(page, "Asha Rao");
            Until(() => Named<Button>(page, "OpenProfile").IsEnabled);
            Settle(window);
            var drawer = Side(page);
            var drawerLeft = drawer.TranslatePoint(default, scroll).X;

            var pageLeft = page.TranslatePoint(default, scroll).X;
            var wholePage = drawer.ActualWidth >= page.ActualWidth - 1;

            if (!wholePage)
            {
                // The list itself stops where the panel starts, so no column is under it (DEC-152, as on Receipts).
                var tableEnd = table.TranslatePoint(new Point(table.ActualWidth, 0), scroll).X;

                if (tableEnd > drawerLeft + 0.5)
                {
                    problems.Add($"{size}: the table runs under the open panel ({tableEnd:0} of {drawerLeft:0})");
                }

                foreach (var (name, part) in parts.Take(4))
                {
                    var corner = part.TranslatePoint(new Point(part.ActualWidth, 0), scroll);

                    if (corner.X > drawerLeft + 0.5)
                    {
                        problems.Add($"{size}: {name} runs under the open panel");
                    }
                }
            }
            else if (Math.Abs(drawerLeft - pageLeft) > 1)
            {
                problems.Add($"{size}: the open panel takes the whole page but does not start at its left edge");
            }

            // With less than 300 left beside it, the panel must take the whole page, and with more it must leave that room.
            if (!wholePage && page.ActualWidth - drawer.ActualWidth < 299)
            {
                problems.Add($"{size}: the open panel leaves the list only {page.ActualWidth - drawer.ActualWidth:0} of room, and does not take the whole page");
            }

            if (scroll.ComputedHorizontalScrollBarVisibility == Visibility.Visible || scroll.ScrollableWidth > 0.5)
            {
                problems.Add($"{size}: the page scrolls sideways with the panel open");
            }

            if (!InView(window, Named<Button>(page, "OpenProfile")))
            {
                problems.Add($"{size}: Open profile is out of view beside the open panel");
            }

            if (width is 683 or 546)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"students-half-{width}-panel.png"));
            }

            window.Close();

            foreach (var problem in problems)
            {
                yield return problem;
            }
        }
    }

    // Issue 253: the student's profile fits a window of half a screen, tab by tab. The buttons wrap under the name, the tabs wrap, the rows with buttons
    // put the buttons under their words when there is no room beside them, and the form of the Edit button takes the whole page.
    private static IEnumerable<string> ProfileHalfWidth(ThemeService themes, string folder)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var (window, page) = Open(themes, new School(), Role.Principal, width, height);
            OpenProfile(page, "Asha Rao");
            var profile = page.Profile!;
            var tabs = Named<SegmentedChoice>(page, "Tabs");

            foreach (var tab in tabs.Items.Cast<string>().ToList())
            {
                Choose(page, tab);
                Settle(window);
                var size = $"profile {tab} {width}";

                foreach (var problem in HalfWidthProbe.Problems(window, profile, size))
                {
                    yield return problem;
                }

                foreach (var problem in GalleryCheck.Cut(profile))
                {
                    yield return $"{size}: {problem}";
                }

                if (width == 546 && tab is "Details" or "Fees")
                {
                    GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"profile-half-{tab.ToLowerInvariant()}-546.png"));
                }
            }

            Choose(page, "Details");
            ShellCheck.Click(profile.EditButton!);
            Until(() => page.Profile?.Form is not null);
            Settle(window);

            foreach (var problem in HalfWidthProbe.Problems(window, profile, $"profile edit form {width}"))
            {
                yield return problem;
            }

            window.AskToLeave = () => true;
            window.Close();
        }
    }
}
