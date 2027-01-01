using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI27_StaffAttendance;
using SchoolManager.Desktop.Screens.UI28_ImportPunches;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Printing.Reports;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-058: UI-27, Staff attendance, and TASK-059: UI-28, Import punches, on made-up staff. Writes 3 pictures.</summary>
internal static class StaffAttendanceCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
            problems.AddRange(PlainTabs(themes, theme));
            problems.AddRange(TabsApart(themes, theme, folder));
        }

        problems.AddRange(Receptionist(themes));
        problems.AddRange(NoMachine(themes, folder));
        problems.AddRange(ImportPunchesWindow(themes));
        problems.AddRange(EscapeClosesListFirst());
        problems.AddRange(EscapeClosesCalendarFirst());
        problems.AddRange(LatePunch(themes, folder));
        problems.AddRange(HalfWidth(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // The day page: the staff who work are listed, review is on top, and nothing can be made final with nothing to make final.
    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var (window, page) = Open(themes, Role.Principal, theme == AppTheme.Dark);
        var name = $"staff-attendance-{theme}";
        var words = GalleryCheck.Elements(page).OfType<TextBlock>().Select(text => text.Text).ToList();

        foreach (var word in new[] { "Staff attendance", "Needs review: nothing", "Everyone", "Sunita Verma (S0001)", "Not marked" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the page does not show {word}";
            }
        }

        if (words.Any(text => text.Contains("Rakesh", StringComparison.Ordinal)))
        {
            yield return $"{name}: someone who left is listed";
        }

        if (page.FinaliseButton.IsEnabled)
        {
            yield return $"{name}: Finalise day is on with nothing to make final";
        }

        if (page.MarkButton.IsEnabled)
        {
            yield return $"{name}: Mark selected is on before a row is chosen";
        }

        // Only the tab names are semi-bold. The font of a tab is passed on to all that is inside it (BUG-646).
        if (GalleryCheck.Elements(page).OfType<TextBlock>().First(text => text.Text == "Not marked").FontWeight != FontWeights.Normal)
        {
            yield return $"{name}: the text in a tab is bold";
        }

        var day = GalleryCheck.Elements(page).OfType<TabItem>().First(tab => Equals(tab.Header, "Day"));

        if (!GalleryCheck.Elements(day).OfType<TextBlock>().Any(text => text.Text == "Day" && text.FontWeight == FontWeights.SemiBold))
        {
            yield return $"{name}: the name of a tab is not semi-bold";
        }

        foreach (var problem in Fit(window, page))
        {
            yield return $"{name}, Day tab: {problem}";
        }

        page.EveryoneTable.SelectedItem = page.EveryoneTable.Items[0];
        ShellCheck.Pump();

        if (!page.MarkButton.IsEnabled)
        {
            yield return $"{name}: Mark selected is off after a row is chosen";
        }

        // The direct link is not made in the Gallery, so there is nothing to get from a machine (TASK-078 part 2).
        if (page.GetButton.Visibility == Visibility.Visible)
        {
            yield return $"{name}: Get from machine is shown with no link to a machine";
        }

        // The Month tab, cut off or unreadable in neither theme (BUG-648).
        page.Tabs.SelectedIndex = 1;
        SettingsCheck.Until(() => page.MonthTable.Items.Count == 1);

        foreach (var problem in Fit(window, page))
        {
            yield return $"{name}, Month tab: {problem}";
        }

        // The smallest window: the Month tab, with 1 and with 40 staff (BUG-668, BUG-670, BUG-672).
        foreach (var problem in SmallMonth(window, page, name))
        {
            yield return problem;
        }

        var (crowded, crowdedPage) = Open(themes, Role.Principal, theme == AppTheme.Dark, extraStaff: 39);

        foreach (var problem in SmallMonth(crowded, crowdedPage, $"{name}, 40 staff"))
        {
            yield return problem;
        }

        crowded.Close();

        // The Review tab lists nothing when no punch is wrong, and the Principal may match an ID.
        page.Tabs.SelectedIndex = 2;
        SettingsCheck.Until(() => GalleryCheck.Elements(page).OfType<TextBlock>().Any(text => text.Text == "Bad dates: none"));
        ShellCheck.Pump();

        if (!GalleryCheck.Elements(page).OfType<TextBlock>().Any(text => text.Text == "IDs not matched to anyone: none"))
        {
            yield return $"{name}: the Review tab does not say that no ID is waiting";
        }

        if (page.MatchIdButton.Visibility != Visibility.Visible)
        {
            yield return $"{name}: the Principal has no Match this ID button";
        }

        foreach (var problem in Fit(window, page))
        {
            yield return $"{name}, Review tab: {problem}";
        }

        // The Today tab (TASK-085): nobody has a shift in the pretend school, so nobody is listed.
        page.Tabs.SelectedIndex = StaffAttendancePage.TodayTab;
        SettingsCheck.Until(() => page.TodayCard.IsReady);
        ShellCheck.Pump();

        if (!GalleryCheck.Elements(page).OfType<TextBlock>().Any(text => text.Text == StaffTodayCard.NoStaff) || page.TodayCard.Shown.Count != 0)
        {
            yield return $"{name}: the Today tab does not say that no staff are listed";
        }

        foreach (var problem in Fit(window, page))
        {
            yield return $"{name}, Today tab: {problem}";
        }

        page.Tabs.SelectedIndex = 0;
        ShellCheck.Pump();

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    private static IEnumerable<string> Fit(Window window, FrameworkElement page)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
        return GalleryCheck.Cut(page).ToList();
    }

    // Issue 258: tabs that wrap onto a second row do not touch. Tabs on a row are at least 8 apart, rows at least 6, at 1080, 683 and 546 wide,
    // and the outline of the first tab is still whole (BUG-654, BUG-666).
    private static IEnumerable<string> TabsApart(ThemeService themes, AppTheme theme, string folder)
    {
        themes.Apply(theme);

        foreach (var width in new[] { 1080, 683, 546 })
        {
            var tabs = new TabControl();

            foreach (var header in new[] { "School", "Classes and sections", "Subjects", "Users", "Backups", "Fees", "Exams", "Transport", "New school year" })
            {
                tabs.Items.Add(new TabItem { Header = header, Content = new TextBlock { Text = header } });
            }

            var window = new Window { Content = tabs, Width = width, Height = 320, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
            window.SetResourceReference(Control.BackgroundProperty, "Background");
            window.Show();
            ShellCheck.Pump();
            window.UpdateLayout();

            var frames = tabs.Items.Cast<TabItem>()
                .Select(tab => (Border)tab.Template.FindName("Frame", tab))
                .Select(frame => new Rect(frame.TranslatePoint(default, tabs), frame.RenderSize))
                .ToList();

            for (var i = 0; i < frames.Count; i++)
            {
                for (var j = i + 1; j < frames.Count; j++)
                {
                    var (a, b) = (frames[i], frames[j]);
                    var across = Math.Max(b.Left - a.Right, a.Left - b.Right);
                    var down = Math.Max(b.Top - a.Bottom, a.Top - b.Bottom);

                    if ((across < 0 && down < 0) || (across < 0 && down < 5.5) || (down < 0 && across < 7.5))
                    {
                        yield return $"Tabs, {theme}, {width} wide: tab {i + 1} and tab {j + 1} touch ({across:0} across, {down:0} down)";
                    }
                }
            }

            if (width == 546)
            {
                GalleryCheck.Save(tabs, 1, Path.Combine(folder, $"tabs-wrapped-{theme}-546.png"));
            }

            if (frames.Min(one => one.Top) < 3 || frames.Min(one => one.Left) < 4)
            {
                yield return $"Tabs, {theme}, {width} wide: the first tab is too close to the edge, so its focus outline is cut";
            }

            if (frames.Select(one => Math.Round(one.Top)).Distinct().Count() < 2 && width < 700)
            {
                yield return $"Tabs, {theme}, {width} wide: the tabs did not wrap onto a second row, so the check shows nothing";
            }

            window.Close();
        }
    }

    // The Students and Staff tabs of the attendance page have the same tab look: the names are semi-bold, the text inside is not, and
    // nothing is cut off or hard to read in either theme (BUG-646, BUG-648, BUG-650).
    private static IEnumerable<string> PlainTabs(ThemeService themes, AppTheme theme)
    {
        themes.Apply(theme);
        var tabs = new TabControl();

        foreach (var header in new[] { "Students", "Staff" })
        {
            var inside = new TextBlock { Text = $"{header} page" };
            inside.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            tabs.Items.Add(new TabItem { Header = header, Content = inside });
        }

        var window = new Window { Content = tabs, Width = 640, Height = 320, ShowInTaskbar = false };
        window.SetResourceReference(Control.BackgroundProperty, "Background");
        window.Show();

        foreach (var problem in Fit(window, tabs))
        {
            yield return $"Attendance tabs, {theme}: {problem}";
        }

        if (GalleryCheck.Elements(tabs).OfType<TextBlock>().First(text => text.Text == "Students page").FontWeight != FontWeights.Normal)
        {
            yield return $"Attendance tabs, {theme}: the text in a tab is bold";
        }

        if (!GalleryCheck.Elements(tabs).OfType<TextBlock>().Any(text => text.Text == "Staff" && text.FontWeight == FontWeights.SemiBold))
        {
            yield return $"Attendance tabs, {theme}: the name of a tab is not semi-bold";
        }

        // The first tab starts a little in from the left edge, so its focus outline (3 wide) is not cut (BUG-654).
        var first = tabs.ItemContainerGenerator.ContainerFromIndex(0) as TabItem;
        var start = first?.TranslatePoint(new Point(0, 0), tabs);
        if (start is null || start.Value.X < 4)
        {
            yield return $"Attendance tabs, {theme}: the first tab is too close to the left edge, so its focus outline is cut";
        }

        // ... and a little in from the top edge as well (BUG-666).
        if (start is null || start.Value.Y < 3)
        {
            yield return $"Attendance tabs, {theme}: the first tab is too close to the top edge, so its focus outline is cut";
        }

        window.Close();
    }

    // The month tab lists the staff, and a receptionist (who cannot open UI-37) has the Mark and Leave buttons here.
    private static IEnumerable<string> Receptionist(ThemeService themes)
    {
        var (window, page) = Open(themes, Role.Receptionist, false);
        page.Tabs.SelectedIndex = 1;
        SettingsCheck.Until(() => page.MonthTable.Items.Count == 1);
        page.Tabs.SelectedIndex = 0;
        ShellCheck.Pump();

        if (page.MarkButton.Visibility != Visibility.Visible || page.MarkAllButton.Visibility != Visibility.Visible)
        {
            yield return "The receptionist does not have the mark buttons";
        }

        window.Close();
    }

    // TASK-086 (BUG-455, BUG-457): the Principal's window for a late first punch starts on the choice, asks for a reason, and keeps what was chosen.
    private static IEnumerable<string> LatePunch(ThemeService themes, string folder)
    {
        var window = new LatePunchWindow("Sunita Verma (S0001), 23 December", "Late punch needs approval: first punch 11:42");
        window.Show();
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();

        if (!window.ChoiceBox.IsKeyboardFocusWithin && !ReferenceEquals(Keyboard.FocusedElement, window.ChoiceBox))
        {
            yield return "The late punch window does not start on the choice";
        }

        if (window.ChoiceBox.Items.Count != 3 || !Equals(window.ChoiceBox.SelectedItem, LatePunchWindow.Late))
        {
            yield return "The late punch window does not offer Late, Half day and Keep absent";
        }

        foreach (var button in GalleryCheck.Elements(window).OfType<Button>().Where(one => Equals(one.Content, "Save decision")))
        {
            ShellCheck.Click(button);
        }

        ShellCheck.Pump();

        if (window.Chosen is not null || window.Problem.Text.Length == 0)
        {
            yield return $"The late punch window saves with no reason: {window.Chosen}, \"{window.Problem.Text}\"";
        }

        window.ChoiceBox.SelectedItem = LatePunchWindow.HalfDay;
        window.ReasonBox.Text = "Came after the meeting";

        foreach (var problem in GalleryCheck.Cut((FrameworkElement)window.Content))
        {
            yield return $"The late punch window: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "staff-attendance-late-punch.png"));
        window.Close();
    }

    // Issue 253: UI-28 is a window of its own (not a page of the main window), made no larger than the free part of the screen (BUG-803), (Esc closes it, as in the Leave window). The page is shown in such a window at 683, 546 and 540 wide with one unknown ID in its list, and nothing is cut (BUG-805).
    private static IEnumerable<string> ImportPunchesWindow(ThemeService themes)
    {
        var problems = new List<string>();

        // A small screen: 1366 x 768 at 125% leaves about 1093 x 566 free. The window is not larger, and the Import button is in it after scrolling to the end.
        var size = StaffAttendancePage.ImportSize(1093, 566);

        if (size.Width > 760 || size.Height > 566)
        {
            problems.Add($"UI-28 in a free area of 1093 x 566 is {size.Width:0} x {size.Height:0}");
        }

        foreach (var (width, height) in new[] { (size.Width, size.Height), (683.0, 720.0), (546.0, 576.0), (540.0, 560.0) })
        {
            var office = new StaffCheck.Office();
            var page = new ImportPunchesPage(office, office, new CurrentUser(2, "Test user", Role.Principal), new PunchSheets());
            var window = new Window
            {
                Title = "Import punches", Width = width, Height = height, ShowInTaskbar = false, Left = 0, Top = 0,
                Content = new Border { Child = page, Margin = new Thickness(16) },
            };
            window.SetResourceReference(Control.BackgroundProperty, "Surface");
            window.Show();
            ShellCheck.Pump();

            // One ID in the file that nobody has: the list and the box to match it are shown.
            page.UnknownTable.Source = new PagedRows<object>([new { Id = "4711", Punches = 3, Words = "Not matched to anyone" }], 500);

            for (FrameworkElement? part = page.UnknownTable; part is not null && part != page; part = part.Parent as FrameworkElement)
            {
                part.Visibility = Visibility.Visible;
            }

            window.UpdateLayout();
            ShellCheck.Pump();
            var name = $"import punches {width:0} x {height:0}";
            problems.AddRange(GalleryCheck.Cut((FrameworkElement)window.Content).Select(problem => $"{name}: {problem}"));

            var scroll = GalleryCheck.Elements(page).OfType<ScrollViewer>().First();
            scroll.ScrollToEnd();
            ShellCheck.Pump();
            var content = (FrameworkElement)window.Content;
            var below = page.ImportButton.TranslatePoint(new Point(0, page.ImportButton.ActualHeight), content).Y;

            if (!page.ImportButton.IsVisible || below > content.ActualHeight + 0.5 || page.ImportButton.TranslatePoint(default, content).Y < -0.5)
            {
                problems.Add($"{name}: the Import button is not in the window after scrolling to the end ({below:0} of {content.ActualHeight:0})");
            }

            window.Close();
        }

        return problems;
    }

    // BUG-811: Esc closes the open list first, and the window only on the next Esc.
    private static IEnumerable<string> EscapeClosesListFirst()
    {
        var list = new ComboBox { ItemsSource = new[] { "A", "B" } };
        var window = new Window { Width = 300, Height = 200, ShowInTaskbar = false, Left = 0, Top = 0, Content = list };
        StaffAttendancePage.CloseOnEscape(window);
        window.Show();
        ShellCheck.Pump();
        list.IsDropDownOpen = true;
        ShellCheck.Pump();
        Escape(list);

        if (list.IsDropDownOpen || !window.IsVisible)
        {
            yield return list.IsDropDownOpen ? "Esc does not close the open list" : "Esc closes the window while a list is open";
        }

        if (window.IsVisible)
        {
            Escape(list);

            if (window.IsVisible)
            {
                yield return "Esc does not close the window when no list is open";
            }
        }

        window.Close();
    }

    // BUG-813: the calendar of a date box closes itself and lets the key go on, so the window must leave that one Esc alone.
    private static IEnumerable<string> EscapeClosesCalendarFirst()
    {
        var picker = new DatePicker();
        var window = new Window { Width = 300, Height = 200, ShowInTaskbar = false, Left = 0, Top = 0, Content = picker };
        StaffAttendancePage.CloseOnEscape(window);
        window.Show();
        ShellCheck.Pump();
        picker.IsDropDownOpen = true;
        ShellCheck.Pump();
        Escape(picker);

        if (!window.IsVisible)
        {
            yield return "Esc closes the window while the calendar of a date box is open";
        }
        else
        {
            // The calendar closes itself with that key (as the control does); the next Esc is for the window.
            picker.IsDropDownOpen = false;
            ShellCheck.Pump();
            Escape(picker);

            if (window.IsVisible)
            {
                yield return "Esc does not close the window after the calendar is closed";
            }
        }

        window.Close();
    }

    private static void Escape(UIElement on)
    {
        foreach (var routed in new[] { Keyboard.PreviewKeyDownEvent, Keyboard.KeyDownEvent })
        {
            var press = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(on), 0, Key.Escape) { RoutedEvent = routed };
            on.RaiseEvent(press);

            if (press.Handled)
            {
                break;
            }
        }
    }

    // UI-28 with no machine that is on says what to do, and nothing can be imported.
    private static IEnumerable<string> NoMachine(ThemeService themes, string folder)
    {
        var office = new StaffCheck.Office();
        var page = new ImportPunchesPage(office, office, new CurrentUser(2, "Test user", Role.Principal), new PunchSheets());
        var window = ShellCheck.Open(themes, Role.Principal, 1366, 720, false, at => at == PageId.Attendance ? page : null);
        window.Go(PageId.Attendance);
        SettingsCheck.Until(() => page.Problem.Text.Length > 0);
        ShellCheck.Pump();

        if (!page.Problem.Text.Contains("no machine", StringComparison.Ordinal))
        {
            yield return $"UI-28 with no machine says: {page.Problem.Text}";
        }

        if (page.ImportButton.IsEnabled)
        {
            yield return "UI-28 can import with no file";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "import-punches-no-machine.png"));
        window.Close();
    }

    // The Month tab in the smallest window, 1080 x 560. The size is given to the content of the window (as the Gallery does when it opens
    // one), not to the window: the headings are whole, and an ordinary name with its staff number is not shortened (BUG-670, BUG-672).
    private static IEnumerable<string> SmallMonth(ShellWindow window, StaffAttendancePage page, string name)
    {
        var content = (FrameworkElement)window.Content;
        content.Width = 1080;
        content.Height = 560;
        page.Tabs.SelectedIndex = 1;
        SettingsCheck.Until(() => page.MonthTable.Items.Count >= 1);
        var problems = Fit(window, page).Select(problem => $"{name}, Month tab, smallest window: {problem}").ToList();

        // The list is sorted by name and only the rows in view are made, so the extra people come after "Sunita Verma": her row is in view
        // with 40 staff too. A check that finds no name is a problem, so it can never pass by looking at nothing (BUG-685).
        var found = false;

        foreach (var cell in GalleryCheck.Elements(page.MonthTable).OfType<TextBlock>().Where(text => text.Text == "Sunita Verma (S0001)"))
        {
            found = true;
            var shown = cell.ActualWidth;
            cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            if (cell.DesiredSize.Width > shown + 0.5)
            {
                problems.Add($"{name}, Month tab, smallest window: the name Sunita Verma (S0001) is shortened");
            }

            cell.InvalidateMeasure();
        }

        if (!found)
        {
            problems.Add($"{name}, Month tab, smallest window: the name Sunita Verma (S0001) is not on show, so it was not checked");
        }

        content.Width = 1366;
        content.Height = 720;
        ShellCheck.Pump();
        window.UpdateLayout();
        return problems;
    }

    // Issue 253 (DEC-155): every tab of the staff page in a window of half a screen and in the smallest one: no sideways scroll bar, nothing past
    // the right edge, nothing cut, no dots, no word broken. The columns that stay are the ones that carry meaning. In a wide window (1366)
    // it looks as before: the buttons of the day on one row and every column of the tables shown.
    // The page that holds the tabs Students and Staff, as a principal opens it (BUG-795): the window asks the tab that is shown, so both fit,
    // and going back and forth keeps them fitting. If the page said that it does not fit, the window would keep 992 and this would fail.
    internal static IEnumerable<string> BothTabs(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes)
        {
            var office = new StaffCheck.Office();
            var user = new CurrentUser(2, "Test user", Role.Principal);
            var staff = new StaffAttendancePage(office, office, user, new PunchSheets());
            var pages = new AttendancePages(AttendanceCheck.TwelveStudents(), staff);
            var window = ShellCheck.Open(themes, Role.Principal, width, height, false, at => at == PageId.Attendance ? pages : null);
            window.Go(PageId.Attendance);
            SettingsCheck.Until(() => pages.Students!.IsReady);
            ShellCheck.Pump();

            foreach (var tab in new[] { 0, 1, 0 })
            {
                pages.Tabs.SelectedIndex = tab;
                SettingsCheck.Until(() => tab == 0 || staff.EveryoneTable.Items.Count >= 1);
                ShellCheck.Pump();
                window.UpdateLayout();
                ShellCheck.Pump();
                var where = $"Attendance, both tabs, {(tab == 0 ? "Students" : "Staff")}, at {width} wide";

                if (!pages.FitsNarrow)
                {
                    yield return $"{where}: the page says that it does not fit a narrow window";
                }

                foreach (var problem in HalfWidthProbe.Problems(window, pages, where))
                {
                    yield return problem;
                }
            }

            window.Close();
        }
    }

    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1366, 720)))
        {
            var (window, page) = Open(themes, Role.Principal, false, extraStaff: 12, width: width, height: height);
            var names = new[] { "Day", "Month", "Review punches", "Today" };

            // The full window is looked at on the two tabs that hold the tables; the others only need the narrow sizes.
            for (var tab = 0; tab < names.Length; tab++)
            {
                if (width == 1366 && tab > 1)
                {
                    break;
                }

                page.Tabs.SelectedIndex = tab;

                if (tab == 1)
                {
                    SettingsCheck.Until(() => page.MonthTable.Items.Count >= 1);
                }

                ShellCheck.Pump();
                window.UpdateLayout();
                ShellCheck.Pump();
                var where = $"Staff attendance, {names[tab]}, at {width} wide";

                foreach (var problem in HalfWidthProbe.Problems(window, page, where))
                {
                    yield return problem;
                }

                foreach (var problem in StaffCheck.BrokenWords(page, where))
                {
                    yield return problem;
                }
            }

            // The columns that carry meaning are never the ones that go (Everyone: staff, times, status; Month: staff, present, late, absent, to review).
            foreach (var (table, keep, name) in new[]
            {
                (page.EveryoneTable, new[] { 0, 1, 2, 4 }, "Everyone"),
                (page.MonthTable, new[] { 0, 1, 2, 4, 10 }, "Month"),
            })
            {
                var hidden = keep.Where(at => table.Columns[at].Visibility != Visibility.Visible).Select(at => table.Columns[at].Header).ToList();

                if (hidden.Count > 0)
                {
                    yield return $"Staff attendance, {name}, at {width} wide: the column {string.Join(", ", hidden)} is hidden";
                }

                if (width == 1366 && table.Columns.Any(column => column.Visibility != Visibility.Visible))
                {
                    yield return $"Staff attendance, {name}, at {width} wide: a column is hidden in a wide window";
                }
            }

            if (width == 1366)
            {
                page.Tabs.SelectedIndex = 0;
                ShellCheck.Pump();
                window.UpdateLayout();
                var buttons = GalleryCheck.Elements(page).OfType<Button>().Where(one => one.IsVisible).ToList();
                var first = buttons.FirstOrDefault(one => one.Content as string == "Previous day");
                var last = buttons.FirstOrDefault(one => one.Content as string == "Today");

                if (first is null || last is null || Math.Abs(first.TranslatePoint(default, page).Y - last.TranslatePoint(default, page).Y) > 2)
                {
                    yield return $"Staff attendance, Day, at {width} wide: the buttons of the day are not on one row, as before";
                }
            }

            window.Close();
        }
    }

    private static (ShellWindow Window, StaffAttendancePage Page) Open(ThemeService themes, Role role, bool dark, int extraStaff = 0, int width = 1366, int height = 720)
    {
        var office = new StaffCheck.Office();

        for (var person = 0; person < extraStaff; person++)
        {
            var details = new StaffDetails($"Teacher Person {person + 1}", null, "Teacher", null, null, null, new DateOnly(2020, 4, 1));
            office.Add($"S{person + 100:0000}", details, new StaffBank("State Bank", "123456789012", "SBIN0001234", "ABCDE1234F", null, null), 1, DateTimeOffset.UtcNow);
        }

        var user = new CurrentUser(role == Role.Principal ? 2 : 4, "Test user", role);
        var page = new StaffAttendancePage(office, office, user, new PunchSheets());
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Attendance ? page : null);
        window.Go(PageId.Attendance);
        SettingsCheck.Until(() => page.EveryoneTable.Items.Count >= 1);
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
        return (window, page);
    }
}
