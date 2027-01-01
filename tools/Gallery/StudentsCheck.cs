using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Students;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI10_Students;
using SchoolManager.Desktop.Screens.UI11_Profile;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-040 to TASK-042: UI-10 to UI-13, on made-up students.</summary>
internal static partial class StudentsCheck
{
    private static readonly DateOnly Today = new(2026, 12, 24);

    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, 1366, 720, folder));
        }

        problems.AddRange(Look(themes, AppTheme.Light, 1080, 560, folder));
        problems.AddRange(GalleryCheck.Noted("Students ProfileTabsApart", () => ProfileTabsApart(themes)));
        problems.AddRange(GalleryCheck.Noted("Students HalfWidth", () => HalfWidth(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students ProfileHalfWidth", () => ProfileHalfWidth(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Receipts and Unpaid fees at half a screen", () => NarrowFees(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Reports at half a screen", () => NarrowReports(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Filters", () => Filters(themes)));
        problems.AddRange(GalleryCheck.Noted("Students States", () => States(themes)));
        problems.AddRange(GalleryCheck.Noted("Students Roles", () => Roles(themes)));
        problems.AddRange(GalleryCheck.Noted("Students Edit", () => Edit(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Moves", () => Moves(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students OptOuts", () => OptOuts(themes)));
        problems.AddRange(GalleryCheck.Noted("Students Discounts", () => Discounts(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students PreviousDuesAndFines", () => PreviousDuesAndFines(themes)));
        problems.AddRange(GalleryCheck.Noted("Students Documents", () => Documents(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students CertificatesTab", () => CertificatesTab(themes)));
        problems.AddRange(GalleryCheck.Noted("Students CertificatesPageCheck", () => CertificatesPageCheck(themes)));
        problems.AddRange(GalleryCheck.Noted("Certificates page at half a screen", () => CertificatesHalfWidth(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Admissions", () => Admissions(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students CollectFees", () => CollectFees(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Receipts", () => Receipts(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Cheques", () => Cheques(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students RefundPage", () => RefundPage(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students DailyBookPage", () => DailyBookPage(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Imports", () => Imports(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Siblings", () => Siblings(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students UnpaidFees", () => UnpaidFees(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students Reports", () => Reports(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students History", () => History(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("Students FromSetup", () => FromSetup(themes)));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // The list, its drawer and every tab, with nothing cut off and no scrolling of the whole page.
    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, int width, int height, string folder)
    {
        var (window, page) = Open(themes, new School(), Role.Principal, width, height, theme == AppTheme.Dark);
        var name = $"students-{theme}-{width}";
        var problems = new List<string>();

        void Picture(string part, bool wanted = true)
        {
            Settle(window);
            problems.AddRange(GalleryCheck.Cut(page).Select(problem => $"{name} {part}: {problem}"));

            if (((ScrollViewer)window.FindName("PageScroll")).ScrollableHeight > 0.5)
            {
                problems.Add($"{name} {part}: the whole page scrolls");
            }

            if (wanted)
            {
                GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}-{part}.png"));
            }
        }

        Picture("list");
        OpenRow(page, "Asha Rao");
        Until(() => Named<Button>(page, "OpenProfile").IsEnabled);
        Settle(window);

        if (!InView(window, Named<Button>(page, "OpenProfile")) || !IsOn(window, Named<Button>(page, "OpenProfile")))
        {
            problems.Add($"{name}: Open profile is out of view, or does not have the keyboard");
        }

        Picture("drawer", width == 1366);
        ShellCheck.Click(Named<Button>(page, "OpenProfile"));
        Until(() => page.Profile?.IsReady == true);
        Picture("details", theme == AppTheme.Light);
        Choose(page, "Fees");
        Picture("fees");
        problems.AddRange(GalleryCheck.MonthsCut(page).Select(problem => $"{name} fees: {problem}"));

        if (width == 1080)
        {
            // The rest of the tab. The wheel moves the page also over a table.
            var body = GalleryCheck.Elements(page.Profile!).OfType<ScrollViewer>().First(scroll => scroll.ScrollableHeight > 0);
            var table = GalleryCheck.Elements(page).OfType<ListTable>().First();
            table.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            Settle(window);

            if (body.VerticalOffset <= 0)
            {
                problems.Add($"{name}: the wheel over a table does not move the page");
            }

            body.ScrollToEnd();
            Picture("fees-end");
        }

        Choose(page, "Documents");
        Picture("documents", width == 1366 && theme == AppTheme.Light);
        Choose(page, "History");
        Picture("history", width == 1366 && theme == AppTheme.Light);
        window.Close();
        return problems;
    }

    // Issue 258: the tabs of the student profile are 8 apart, at 1080, 683 and 546 wide.
    private static IEnumerable<string> ProfileTabsApart(ThemeService themes)
    {
        foreach (var (width, height) in new[] { (1080, 560), (683, 720), (546, 720) })
        {
            var (window, page) = Open(themes, new School(), Role.Principal, width, height);
            OpenProfile(page, "Asha Rao");

            // The profile has few tabs and the page is 992 wide at the least, so they stay on one row: 8 between them. The rows of tabs that
            // wrap are checked on Settings.
            foreach (var problem in GalleryCheck.TabsApart(page, $"Student profile, {width} wide"))
            {
                yield return problem;
            }

            window.Close();
        }
    }

    private static IEnumerable<string> Filters(ThemeService themes)
    {
        var (window, page) = Open(themes, new School(), Role.Principal);
        var (classes, sections) = (Named<ComboBox>(page, "Class"), Named<ComboBox>(page, "Section"));
        var (status, box) = (Named<ComboBox>(page, "Status"), Named<TextBox>(page, "NameBox"));

        if (sections.IsEnabled || !Names(page).SequenceEqual(["Asha Rao", "Binu Shah", "Ravi Kumar"]))
        {
            yield return $"The list starts with {string.Join(", ", Names(page))}";
        }

        Pick(classes, "Class 2");
        Until(() => Names(page).SequenceEqual(["Ravi Kumar"]));

        if (!Names(page).SequenceEqual(["Ravi Kumar"]) || string.Join(", ", sections.Items.Cast<object>()) != "All sections, A")
        {
            yield return "Choosing a class does not filter the list and the sections";
        }

        box.Text = "nobody";
        var words = new List<string>();
        Until(() => (words = SettingsCheck.Words(page)).Contains("Nothing matches these filters"));

        if (!words.Contains("Nothing matches these filters"))
        {
            yield return "A name that matches nobody does not say so";
        }

        Pick(status, "Left");

        // The list is read again first, and has no button meanwhile.
        Until(() => GalleryCheck.Elements(page).OfType<Button>().Any(button => Equals(button.Content, "Clear filters")));
        ShellCheck.Click(Button(page, "Clear filters"));
        Until(() => Names(page).Count == 3);

        if (Names(page).Count != 3 || box.Text.Length > 0 || $"{classes.SelectedItem}{status.SelectedItem}" != "All classesActive"
            || !IsOn(window, box))
        {
            yield return "Clear filters does not clear every filter";
        }

        // Back from a profile the filter, the row and the change are there.
        box.Text = "asha";
        Until(() => Names(page).Count == 1);
        OpenProfile(page, "Asha Rao");
        ShellCheck.Click(Named<Button>(page, "ToList"));
        Until(() => page.Profile is null);
        Settle(window);

        if (page.Profile is not null || page.MainButton is not { Content: "New admission" } || box.Text != "asha" || !Names(page).SequenceEqual(["Asha Rao"])
            || FocusManager.GetFocusedElement(window) is not DataGridCell)
        {
            yield return "Back to students does not come back to the same row of the same list";
        }

        window.Close();
    }

    private static IEnumerable<string> States(ThemeService themes)
    {
        var (window, page) = Open(themes, new School { IsEmpty = true }, Role.Principal, wait: "No students yet");

        if (!SettingsCheck.Words(page).Contains("No students yet"))
        {
            yield return "A school without students does not say so";
        }

        window.Close();

        var school = new School { Fails = true };
        (window, page) = Open(themes, school, Role.Principal, wait: "Try again");
        school.Fails = false;
        ShellCheck.Click(Button(page, "Try again"));
        Until(() => Names(page).Count == 3);

        if (Names(page).Count != 3)
        {
            yield return "Try again does not read the students again";
        }

        // A profile that cannot be read says so, and can be tried again.
        OpenRow(page, "Asha Rao");
        Until(() => Named<Button>(page, "OpenProfile").IsEnabled);
        school.Fails = true;
        ShellCheck.Click(Named<Button>(page, "OpenProfile"));
        Until(() => SettingsCheck.Words(page).Contains("Try again"));

        if (page.MainButton!.IsEnabled)
        {
            yield return "A student that was not read can be edited";
        }

        school.Fails = false;
        ShellCheck.Click(Button(page, "Try again"));
        Until(() => page.Profile!.IsReady);

        if (!page.Profile!.IsReady || !page.MainButton.IsEnabled)
        {
            yield return "Try again does not read the student again";
        }

        window.Close();
    }

    // TEST-110, the part on the screen. The query itself is checked in StudentProfileTests.
    private static IEnumerable<string> Roles(ThemeService themes)
    {
        (Role Role, string Tabs, string Buttons)[] expected =
        [
            (Role.Principal, "Details, Fees, Results, Documents, History", "Edit, Change section, Mark as left"),
            (Role.Admin, "Details, Results, Documents, History", "Edit, Change section, Mark as left"),
            (Role.Accountant, "Details, Fees, Documents", ""),
            (Role.AdmissionClerk, "Details, Documents", "Edit, Change section, Mark as left"),
            (Role.Receptionist, "Details", ""),
            (Role.Teacher, "Details", ""),
        ];

        foreach (var (role, tabs, buttons) in expected)
        {
            var (window, page) = Open(themes, new School(), role);
            OpenProfile(page, "Asha Rao");
            var shownTabs = string.Join(", ", Named<SegmentedChoice>(page, "Tabs").Items.Cast<string>());
            var shown = GalleryCheck.Elements(page).OfType<Button>().Append(page.MainButton)
                .Select(button => button?.Content as string)
                .Where(text => text is "Edit" or "Change section" or "Mark as left" or "Take back")
                .Order(StringComparer.Ordinal);
            var wanted = buttons.Split(", ", StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal);

            if (shownTabs != tabs || !shown.SequenceEqual(wanted))
            {
                yield return $"{role} sees the tabs {shownTabs} and the buttons {string.Join(", ", shown)}";
            }

            if (role == Role.Accountant)
            {
                Choose(page, "Fees");

                if (GalleryCheck.Elements(page).OfType<Button>().Any(b => b.Content is "Opt out of a fee" or "Undo opt-out" or "Cancel discount"))
                {
                    yield return "The accountant can opt a student out or cancel a discount";
                }

                if (GalleryCheck.Elements(page).OfType<Button>().Count(b => b.Content is "Add discount" or "End discount") != 2)
                {
                    yield return "The accountant cannot add or end a discount";
                }

                Choose(page, "Documents");

                if (GalleryCheck.Elements(page).OfType<Button>().Any(b => b.Content is "Add document"))
                {
                    yield return "The accountant can add a document";
                }
            }

            window.Close();
        }

        // The tabs of later stages are there only when asked for.
        var parts = Parts(new School());
        var profile = new ProfileView(parts, User(Role.Principal), 1) { ShowsLaterTabs = true };
        var later = ShellCheck.Open(themes, Role.Principal, 1366, 720, false, at => at == PageId.Students ? profile : null);
        later.Go(PageId.Students);
        Until(() => profile.IsReady);
        var all = Named<SegmentedChoice>(profile, "Tabs");
        all.SelectedItem = "Attendance";
        Settle(later);

        // BUG-691: the tabs of a profile are at least 100 wide, as before the rows of buttons were changed.
        if (all.Items.Cast<object>().Select(one => ((FrameworkElement)all.ItemContainerGenerator.ContainerFromItem(one)).ActualWidth).Any(width => width < 99.5))
        {
            yield return "A tab of the student's profile is narrower than 100";
        }

        // The Results tab shows the finalised result and each paper, and is not one of the later tabs.
        all.SelectedItem = "Results";
        Settle(later);
        var seen = SettingsCheck.Words(profile);

        if (!seen.Contains("2026-27 · Class 8 A") || !seen.Contains("Overall 66.00% · Grade B2 · Pass · Promote")
            || !seen.Contains("Maths, Half-yearly: 60 of 100 (60.00%)") || !seen.Contains("Maths, Final: Medical, left out"))
        {
            yield return "The Results tab of a student does not show the finalised result and its papers";
        }

        all.SelectedItem = "Attendance";
        Settle(later);

        if (string.Join(", ", all.Items.Cast<string>()) != "Details, Fees, Attendance, Results, Documents, History"
            || !SettingsCheck.Words(profile).Contains("Coming in a later stage"))
        {
            yield return "The tabs of later stages do not say that they are coming";
        }

        later.Close();
    }

    private static IEnumerable<string> Edit(ThemeService themes, string folder)
    {
        var school = new School();
        // As wide as the test PC's screen, so that the picture shows the whole drawer.
        var (window, page) = Open(themes, school, Role.Principal, 1080);
        OpenProfile(page, "Asha Rao");
        var edit = page.MainButton!;
        var file = Path.Combine(folder, "photo.jpg");
        page.Profile!.ChooseFile = _ => file;
        ShellCheck.Click(edit);
        Settle(window);
        var side = Side(page);
        var name = Named<TextBox>(page, "FullName");

        if (!IsOn(window, name) || edit.IsEnabled || !InView(window, Named<Button>(page, "SaveForm")))
        {
            yield return "Edit does not open the form with the cursor in the name";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-edit.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"students edit: {problem}";
        }

        if (side.HasChanges)
        {
            yield return "A form just opened counts as changed";
        }

        // BUG-725: the tabs stay on while a panel is open. On the Fees tab the panel leaves room for the total, and the rest fits.
        Choose(page, "Fees");
        Settle(window);

        foreach (var problem in GalleryCheck.TotalRowProblems(page.Profile!).Concat(GalleryCheck.Cut(page)))
        {
            yield return $"students edit, Fees tab with the panel open: {problem}";
        }

        Choose(page, "Details");
        Settle(window);

        // Every wrong box says why, and the first gets the cursor.
        var phone = GalleryCheck.Elements(page).OfType<TextBox>().First(box => box.Name == "ParentPhone");
        phone.Text = "123";
        name.Text = " ";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);
        var words = SettingsCheck.Words(page);

        if (!words.Contains(StudentMessages.NoName) || !words.Contains(StudentMessages.WrongPhone) || !IsOn(window, name) || !side.HasChanges)
        {
            yield return "Saving wrong boxes does not show what is wrong";
        }

        // A file that is no photo is refused, and a photo is saved with the rest.
        File.WriteAllBytes(file, [1, 2, 3]);
        ShellCheck.Click(Named<Button>(page, "ChoosePhoto"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("This file is not a photo the app can read."))
        {
            yield return "A file that is no photo is not refused";
        }

        File.WriteAllBytes(file, School.Picture);
        ShellCheck.Click(Named<Button>(page, "ChoosePhoto"));
        File.Delete(file);

        // A date typed and not left yet is saved too.
        name.Text = "Asha R";
        phone.Text = "9111111111";
        var born = GalleryCheck.Elements(Named<DatePicker>(page, "Born")).OfType<TextBox>().Single();
        born.Focus();
        born.Text = "02/05/2016";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !side.IsOpen);
        Settle(window);

        if (school.Students[0].Student is not { FullName: "Asha R" } saved || school.Students[0].Parents[0].Phone != "9111111111"
            || !SettingsCheck.Words(page).Contains("Saved.") || !SettingsCheck.Words(page).Contains("Asha R") || !edit.IsEnabled)
        {
            yield return "A changed name and phone are not saved and shown";
        }
        else if (saved.DateOfBirth != new DateOnly(2016, 5, 2) && Keyboard.FocusedElement is not null)
        {
            yield return $"A date that was still being typed was saved as {saved.DateOfBirth}";
        }

        if (school.Photo is not [0xFF, 0xD8, ..])
        {
            yield return "A chosen photo is not saved as a small JPEG";
        }

        // TEST-111, the part on the screen.
        ShellCheck.Click(edit);
        Settle(window);
        school.Students[0] = school.Students[0] with
        {
            RowVersion = school.Students[0].RowVersion + 1, Student = school.Students[0].Student with { FullName = "Usha Rao" },
        };
        Named<TextBox>(page, "FullName").Text = "Asha again";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => page.Profile!.Form?.Problem.Length > 0);

        if (page.Profile!.Form?.Problem != ConcurrentChange.Message || school.Students[0].Student.FullName != "Usha Rao")
        {
            yield return "The second of two people is not told that someone else changed the student";
        }

        side.AskToLeave = _ => true;
        side.RequestClose();
        Until(() => SettingsCheck.Words(page).Contains("Usha Rao"));

        if (!SettingsCheck.Words(page).Contains("Usha Rao"))
        {
            yield return "The profile still shows the old student after someone else's change";
        }

        // Changes not saved are asked about.
        ShellCheck.Click(edit);
        Settle(window);
        Named<TextBox>(page, "FullName").Text = "x";
        var asked = 0;
        side.AskToLeave = _ =>
        {
            asked++;
            return asked > 1;
        };
        ShellCheck.Click(Named<Button>(page, "ToList"));
        ShellCheck.Pump();

        if (asked != 1 || page.Profile is null || !page.HasUnsavedWork)
        {
            yield return "Back to students does not ask about changes not saved";
        }

        side.RequestClose();
        window.Close();
    }

    private static IEnumerable<string> Moves(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.Principal, 1080);
        OpenProfile(page, "Asha Rao");
        ShellCheck.Click(Named<Button>(page, "ChangeSection"));
        Settle(window);

        if (Named<ComboBox>(page, "NewSection").SelectedItem is not Pick<long> { Name: "B" })
        {
            yield return "The only other section is not chosen by itself";
        }

        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "ChangeSection"));
        Settle(window);
        Pick(Named<ComboBox>(page, "NewClass"), "Class 2");
        Settle(window);
        var french = GalleryCheck.Elements(page).OfType<CheckBox>().Single();
        french.IsChecked = true;
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-section.png"));
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);

        if (school.Change is not { SectionId: 3, OptionalSubjectIds: [81] } || !IsOn(window, Named<Button>(page, "ChangeSection")))
        {
            yield return $"Change section saved {school.Change}";
        }

        ShellCheck.Click(Named<Button>(page, "MarkLeft"));
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);
        var day = Named<DatePicker>(page, "LeavingDate");
        var before = SettingsCheck.Words(page);
        day.SelectedDate = new DateTime(2026, 11, 20);
        Settle(window);
        var after = SettingsCheck.Words(page);

        // December is due on the 10th: owed if the student leaves today, and cancelled for 20 November.
        if (!before.Contains(MarkLeftAction.NoReason) || !before.Contains("₹2,000") || !after.Contains("Will be cancelled")
            || !before.Contains("Stay owed") || !after.Contains("₹4,000") || !after.Contains("₹1,000"))
        {
            yield return $"Mark as left shows {string.Join(" | ", after.Where(word => word.Contains('₹')))}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-left.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"mark as left: {problem}";
        }

        Named<TextBox>(page, "LeavingReason").Text = "Moved to Pune";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);
        var words = SettingsCheck.Words(page);

        if (!words.Contains("Left on 20 Nov 2026") || !words.Contains("The student was marked as left.")
            || Named<Button>(page, "MarkLeft").IsVisible || Named<Button>(page, "ChangeSection").IsVisible)
        {
            yield return "A student marked as left is not shown as left";
        }

        ShellCheck.Click(Named<Button>(page, "TakeBack"));
        Settle(window);
        Named<DatePicker>(page, "BackDate").SelectedDate = new DateTime(2026, 11, 20);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(TakeBackAction.TooEarly))
        {
            yield return "A student can come back on the day of leaving";
        }

        Named<DatePicker>(page, "BackDate").SelectedDate = new DateTime(2026, 12, 1);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);

        if (school.Students[0].Status != StudentStatus.Active || !Named<Button>(page, "MarkLeft").IsVisible)
        {
            yield return "A student who left cannot be taken back";
        }

        window.Close();

        // An admin hears the rule and no amounts.
        (window, page) = Open(themes, new School(), Role.Admin);
        OpenProfile(page, "Asha Rao");
        ShellCheck.Click(Named<Button>(page, "MarkLeft"));
        Settle(window);
        words = SettingsCheck.Words(page);

        if (words.Any(word => word.Contains('₹')) || !words.Any(word => word.StartsWith("Unpaid fees due after", StringComparison.Ordinal)))
        {
            yield return "Mark as left shows an admin amounts, or does not tell the rule";
        }

        Side(page).IsOpen = false;
        window.Close();
    }

    private static IEnumerable<string> OptOuts(ThemeService themes)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.Principal);
        OpenProfile(page, "Asha Rao");
        Choose(page, "Fees");
        ShellCheck.Click(Named<Button>(page, "OptOut"));
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("Choose the fee.") || !SettingsCheck.Words(page).Contains(OptOutAction.NoReason))
        {
            yield return "An empty opt-out does not say what is missing";
        }

        Named<ComboBox>(page, "FeeType").SelectedIndex = 0;
        Named<TextBox>(page, "OptOutReason").Text = "Staff child";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("Tuition: Staff child") || !Equals(Named<SegmentedChoice>(page, "Tabs").SelectedItem, "Fees"))
        {
            yield return "An opt-out is not shown on the Fees tab after saving";
        }

        var answer = false;
        page.Profile!.Ask = (_, _, _, _) => answer;
        ShellCheck.Click(Button(page, "Undo opt-out"));
        ShellCheck.Pump();

        if (!school.IsOptedOut)
        {
            yield return "Undo opt-out does not ask first";
        }

        answer = true;
        ShellCheck.Click(Button(page, "Undo opt-out"));
        Until(() => page.Profile.IsReady && SettingsCheck.Words(page).Contains("The student pays Tuition again."));

        if (school.IsOptedOut || SettingsCheck.Words(page).Contains("Tuition: Staff child"))
        {
            yield return "Undo opt-out does not take the opt-out away";
        }

        window.Close();
    }

    // DEC-102: the principal enters previous dues, and a fine above the limit needs the principal.
    private static IEnumerable<string> PreviousDuesAndFines(ThemeService themes)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.Principal);
        OpenProfile(page, "Asha Rao");
        Choose(page, "Fees");
        ShellCheck.Click(Named<Button>(page, "EditPreviousDues"));
        Until(() => Side(page).IsOpen);
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(IndianFormat.WholeRupeesMessage))
        {
            yield return "Previous dues with no amount are saved";
        }

        Named<MoneyBox>(page, "PreviousAmount").Text = "3000";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => SettingsCheck.Words(page).Contains("The previous dues were saved."));
        Settle(window);

        if (school.PreviousAmount != Domain.Amounts.Money.FromRupees(3000)
            || !SettingsCheck.Words(page).Contains("₹3,000 from before the school's fees started."))
        {
            yield return "Previous dues are not saved and shown on the Fees tab";
        }

        // BUG-799: in a wide window the Edit button stands next to its words, not far off at the right edge.
        var words = GalleryCheck.Elements(page).OfType<TextBlock>().FirstOrDefault(text => text.IsVisible && text.Text.Contains("from before the school's fees started", StringComparison.Ordinal));
        var edit = Named<Button>(page, "EditPreviousDues");

        if (words is null)
        {
            yield return "Previous dues: the words of the previous dues are not on show, so the place of the Edit button was not checked";
        }
        else if (edit.TranslatePoint(default, page).X - words.TranslatePoint(new Point(words.ActualWidth, 0), page).X is var gap && (gap < -0.5 || gap > 20))
        {
            yield return $"Previous dues: the Edit button starts {gap:0} after its words, not next to them";
        }

        // BUG-809: the buttons of the header of a profile stand at the right edge of the page, for a short name and for a longer one.
        var rights = new List<double>();

        foreach (var name in new[] { "Asha Rao", "Binu Shah" })
        {
            if (page.Profile is not null)
            {
                ShellCheck.Click(Named<Button>(page, "ToList"));
                Until(() => page.Profile is null);
                Settle(window);
            }

            OpenProfile(page, name);
            Settle(window);
            var header = GalleryCheck.Elements(page).OfType<Button>()
                .Where(button => button.IsVisible && button.Name is "ToList" or "ChangeSection" or "MarkLeft" or "TakeBack").ToList();

            if (header.Count == 0)
            {
                yield return $"Profile of {name}: the buttons of the header are not on show, so their place was not checked";
                continue;
            }

            var last = header.OrderBy(button => button.TranslatePoint(default, page).X).Last();
            var right = last.TranslatePoint(new Point(last.ActualWidth, 0), page).X;
            rights.Add(right);

            // The row of the header is as wide as the page, and its last button ends at the right edge of the row, as before (within 1).
            DependencyObject? up = last;

            while (up is not null and not BesideOrBelow)
            {
                up = System.Windows.Media.VisualTreeHelper.GetParent(up);
            }

            if (up is not BesideOrBelow row)
            {
                yield return $"Profile of {name}: the buttons of the header are not in a row that puts them at the right";
                continue;
            }

            var edge = row.TranslatePoint(new Point(row.ActualWidth, 0), page).X;

            if (Math.Abs(edge - right) > 1)
            {
                yield return $"Profile of {name}: the last button of the header ends {edge - right:0} before the right edge of its row";
            }
        }

        if (rights.Count == 2 && Math.Abs(rights[0] - rights[1]) > 1)
        {
            yield return "The buttons of the header of a profile are in another place for each name";
        }

        // Once money is paid towards them, the principal is told why Edit is gone.
        school.PreviousIsPaid = true;
        window.Close();
        (window, page) = Open(themes, school, Role.Principal);
        OpenProfile(page, "Asha Rao");
        Choose(page, "Fees");

        if (!SettingsCheck.Words(page).Contains(PreviousDuesAction.AlreadyPaid)
            || GalleryCheck.Elements(page).OfType<Button>().Any(button => button.Name == "EditPreviousDues"))
        {
            yield return "Paid previous dues have an Edit button, or nothing says why they cannot be changed";
        }

        window.Close();

        school = new School { HasFine = true };
        (window, page) = Open(themes, school, Role.Accountant);
        OpenProfile(page, "Asha Rao");
        Choose(page, "Fees");

        if (GalleryCheck.Elements(page).OfType<Button>().Any(button => button.Name == "EditPreviousDues"))
        {
            yield return "The accountant can edit previous dues";
        }

        var approve = false;
        var asked = 0;
        page.Profile!.AskPrincipal = () =>
        {
            asked++;
            return approve ? new Approval(new CurrentUser(1, "Head", Role.Principal), "Flood") : null;
        };
        ShellCheck.Click(Named<Button>(page, "RemoveFine"));
        Until(() => Side(page).IsOpen);
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(RemoveFineForm.StillGrows))
        {
            yield return "A daily fine of an unpaid fee is removed without saying that it grows again";
        }

        Named<MoneyBox>(page, "FineAmount").Text = "200";
        Named<TextBox>(page, "FineReason").Text = "Was ill";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));

        // The question to the principal and the answer come after the click: wait for them before looking (a timing flake otherwise).
        Until(() => asked == 1 && SettingsCheck.Words(page).Contains(LimitUse.NeedsPrincipal));
        Settle(window);

        // The save runs on another thread and asks the principal when it gets there, so wait for the answer to show (a timing flake otherwise).
        var asking = DateTime.UtcNow.AddSeconds(10);

        while (!(asked == 1 && SettingsCheck.Words(page).Contains(LimitUse.NeedsPrincipal)) && DateTime.UtcNow < asking)
        {
            ShellCheck.Pump();
            Thread.Sleep(10);
        }

        Settle(window);

        if (asked != 1 || !Side(page).IsOpen || school.Removed.Amount != Domain.Amounts.Money.Zero
            || !SettingsCheck.Words(page).Contains(LimitUse.NeedsPrincipal))
        {
            yield return "A fine above the limit is removed without the principal";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"remove fine: {problem}";
        }

        approve = true;
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => SettingsCheck.Words(page).Contains("₹200 of the late fine was removed."));

        if (school.Removed != (Domain.Amounts.Money.FromRupees(200), true) || Side(page).IsOpen)
        {
            yield return "A fine above the limit is not removed after the principal approves";
        }

        window.Close();
    }

    // DEC-67: the drawer of UI-19 on the Fees tab, and End and Cancel beside each discount.
    private static IEnumerable<string> Discounts(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.Principal, 1080);
        OpenProfile(page, "Asha Rao");
        Choose(page, "Fees");
        var give = page.Profile!.Discount!;
        var side = (Drawer)give.FindName("Side");
        ShellCheck.Click(Named<Button>(page, "AddDiscount"));
        Until(() => side.IsOpen);
        Settle(window);

        if (!side.IsOpen || page.MainButton!.IsEnabled || !InView(window, Named<Button>(give, "Save")))
        {
            yield return "Add discount does not open the drawer in view, with Edit off";
        }

        // DEC-152: the open panel does not lie over a total of the Fees tab.
        foreach (var problem in GalleryCheck.TotalRowProblems(page.Profile!))
        {
            yield return $"Add discount: {problem}";
        }

        foreach (var problem in GalleryCheck.MonthsCut(page))
        {
            yield return $"Add discount: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-give.png"));

        // Another form asks before it takes the place of a discount that is half typed.
        Named<TextBox>(give, "PercentBox").Text = "10";
        Named<TextBox>(give, "Reason").Text = "Staff child";
        var asked = 0;
        side.AskToLeave = _ =>
        {
            asked++;
            return false;
        };
        ShellCheck.Click(Named<Button>(page, "MarkLeft"));
        ShellCheck.Click(Named<Button>(page, "ToList"));
        ShellCheck.Pump();

        if (asked != 2 || page.Profile is null || page.Profile.Form is not null || !page.HasUnsavedWork)
        {
            yield return "A discount that is not saved can be lost without a question";
        }

        ShellCheck.Click(Named<Button>(give, "Save"));
        Until(() => SettingsCheck.Words(page).Contains("The discount was given."));
        Settle(window);
        var words = SettingsCheck.Words(page);

        if (side.IsOpen || school.Given.Count != 2 || !page.MainButton!.IsEnabled || page.HasUnsavedWork
            || !words.Contains("Tuition: 10% off each fee, December 2026") || !words.Contains("Tuition: ₹200 off each fee, July 2026"))
        {
            yield return $"A given discount is not shown on the Fees tab: {string.Join(" | ", words.Where(word => word.Contains("off", StringComparison.Ordinal)))}";
        }

        // End: first what will be owed, and a reason is needed.
        ShellCheck.Click(Button(page, "End discount"));
        Until(() => SettingsCheck.Words(page).Contains("Will owe: ₹5,100"));
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Settle(window);
        words = SettingsCheck.Words(page);

        if (!words.Contains("Owes now: ₹5,000") || !words.Contains("Will owe: ₹5,100") || !words.Contains(AddDiscountAction.NoReason)
            || !Side(page).IsOpen || !IsOn(window, Named<TextBox>(page, "EndReason")))
        {
            yield return "End discount does not show what the student will owe, or saves without a reason";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-end-discount.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"end discount: {problem}";
        }

        Named<TextBox>(page, "EndReason").Text = "Left the job";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);

        if (school.Ended != (2, false, "Left the job") || !SettingsCheck.Words(page).Contains("Ended")
            || !SettingsCheck.Words(page).Contains("The discount was ended. The student now owes ₹5,100."))
        {
            yield return $"End discount saved {school.Ended}";
        }

        Button(page, "Cancel discount").BringIntoView();
        Settle(window);
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, "students-discounts.png"));

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"given discounts: {problem}";
        }

        // Cancel, when somebody else was faster: the page is read again once the form is closed.
        ShellCheck.Click(Button(page, "Cancel discount"));
        Settle(window);
        Named<TextBox>(page, "EndReason").Text = "Wrong child";
        school.Given.RemoveAll(one => one.Id == 2);
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => page.Profile!.Form?.Problem.Length > 0);
        Side(page).IsOpen = false;
        Until(() => page.Profile!.IsReady && !SettingsCheck.Words(page).Contains("Ended"));
        Settle(window);

        if (SettingsCheck.Words(page).Contains("Ended"))
        {
            yield return "A discount that somebody else cancelled stays on the page";
        }

        ShellCheck.Click(Button(page, "Cancel discount"));
        Settle(window);
        Named<TextBox>(page, "EndReason").Text = "Wrong child";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);

        if (school.Ended != (1, true, "Wrong child"))
        {
            yield return $"Cancel discount saved {school.Ended}";
        }

        window.Close();
    }

    private static IEnumerable<string> Documents(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page) = Open(themes, school, Role.Principal);
        OpenProfile(page, "Asha Rao");
        Choose(page, "Documents");
        var profile = page.Profile!;
        ShellCheck.Click(Button(page, "View"));
        Until(() => Side(page).IsOpen);
        Settle(window);

        if (Side(page).Content is not Image { ActualWidth: > 50 } || !IsOn(window, Named<Button>(page, "SaveCopy")))
        {
            yield return "View does not show the picture";
        }

        var copy = Path.Combine(folder, "copy.bin");
        profile.ChoosePlace = _ => copy;
        ShellCheck.Click(Named<Button>(page, "SaveCopy"));

        if (!File.Exists(copy) || !File.ReadAllBytes(copy).SequenceEqual(School.Picture))
        {
            yield return "Save a copy does not save the file";
        }

        File.Delete(copy);
        profile.ChoosePlace = _ => Path.Combine(folder, "missing", "copy.bin");
        ShellCheck.Click(Named<Button>(page, "SaveCopy"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains("The copy could not be saved there. Choose another folder and try again."))
        {
            yield return "A copy that could not be saved is not said to be so";
        }

        Side(page).IsOpen = false;
        Settle(window);

        // A file of another kind is refused, whatever its name says.
        var file = Path.Combine(folder, "birth.pdf");
        File.WriteAllBytes(file, [1, 2, 3, 4]);
        profile.ChooseFile = _ => file;
        ShellCheck.Click(Named<Button>(page, "AddDocument"));
        Settle(window);
        ShellCheck.Click(Named<Button>(page, "ChooseFile"));
        Settle(window);

        if (!SettingsCheck.Words(page).Contains(StudentMessages.WrongKind))
        {
            yield return "A file of another kind is not refused";
        }

        File.WriteAllBytes(file, "%PDF-1.7 "u8.ToArray());
        ShellCheck.Click(Named<Button>(page, "ChooseFile"));
        Named<TextBox>(page, "DocumentTitle").Text = "Transfer certificate";
        ShellCheck.Click(Named<Button>(page, "SaveForm"));
        Until(() => !Side(page).IsOpen);
        Settle(window);
        File.Delete(file);

        if (!SettingsCheck.Words(page).Contains("Transfer certificate"))
        {
            yield return "A new document is not shown";
        }

        window.Close();
    }

    private static CurrentUser User(Role role) => new(2, "Test user", role);

    private static StudentParts Parts(School school) => new(
        school, school, school, school, school, school, new PrincipalApproval(new Nobody()), new PhotoShrinker(), school, school, school, school)
    {
        Reports = new Books(school).Parts,
    };

    private static (ShellWindow Window, StudentsPage Page) Open(
        ThemeService themes, School school, Role role, int width = 1366, int height = 720, bool dark = false, string wait = "Asha Rao",
        StudentParts? parts = null)
    {
        var page = new StudentsPage(parts ?? Parts(school), User(role));
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Students ? page : null);
        window.Go(PageId.Students);
        Until(() => SettingsCheck.Words(page).Contains(wait));
        Settle(window);
        return (window, page);
    }

    private static void OpenRow(StudentsPage page, string name)
    {
        var table = GalleryCheck.Elements(page).OfType<ListTable>().Single();
        var line = table.Items.Cast<StudentLine>().Single(row => row.Name == name);
        table.SelectedItem = line;
        table.UpdateLayout();
        var row = (DataGridRow)table.ItemContainerGenerator.ContainerFromItem(line);
        row.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, Key.Enter)
        {
            RoutedEvent = Keyboard.PreviewKeyDownEvent,
        });
        Settle(Window.GetWindow(page)!);
    }

    private static void OpenProfile(StudentsPage page, string name)
    {
        OpenRow(page, name);
        Until(() => Named<Button>(page, "OpenProfile").IsEnabled);
        ShellCheck.Click(Named<Button>(page, "OpenProfile"));
        Until(() => page.Profile?.IsReady == true);
        Settle(Window.GetWindow(page)!);
    }

    private static void Choose(StudentsPage page, string tab)
    {
        Named<SegmentedChoice>(page, "Tabs").SelectedItem = tab;
        Settle(Window.GetWindow(page)!);
    }

    private static void Pick(ComboBox box, string name) =>
        box.SelectedItem = box.Items.Cast<object>().Single(item => item.ToString() == name);

    private static List<string> Names(StudentsPage page) =>
        GalleryCheck.Elements(page).OfType<ListTable>().SingleOrDefault()?.Items.Cast<StudentLine>().Select(line => line.Name).ToList() ?? [];

    private static bool IsOn(Window window, IInputElement control) => FocusManager.GetFocusedElement(window) == control;

    private static bool InView(ShellWindow window, FrameworkElement button)
    {
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        var corner = button.TranslatePoint(new Point(button.ActualWidth, button.ActualHeight), scroll);
        return corner.X <= scroll.ActualWidth && corner.Y <= scroll.ActualHeight;
    }

    private static Drawer Side(StudentsPage page) =>
        page.Profile is { } profile
            ? ((Grid)profile.Content).Children.OfType<Drawer>().Single()
            : ((Grid)page.List.Content).Children.OfType<Drawer>().Single();

    // Made in code, so the window does not know the names. A button that is hidden is found too.
    private static T Named<T>(DependencyObject root, string name)
        where T : FrameworkElement => Below(root).OfType<T>().First(part => part.Name == name);

    private static IEnumerable<DependencyObject> Below(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var below in Below(child))
            {
                yield return below;
            }
        }
    }

    private static Button Button(StudentsPage page, string text) =>
        GalleryCheck.Elements(page).OfType<Button>().First(button => Equals(button.Content, text));

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static void Until(
        Func<bool> done, [CallerArgumentExpression(nameof(done))] string what = "", [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0) => SettingsCheck.Until(done, what, file, line);

    private sealed class Nobody : IPasswordCheck
    {
        public Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel) =>
            throw new NotSupportedException();
    }

    /// <summary>The students in memory. It stands in for the data, which the Gallery does not use.</summary>
    private sealed partial class School : IStudentQueries, IStudentStore, IStudentMoves, IChargeStore, IDiscountStore, ILateFineStore, IClock
    {
        public static readonly byte[] Picture = Draw();

        private static readonly SectionChoice[] Places =
        [
            new(1, 1, null, "Class 1", "Class 1", "A", true, [new(71, "Sanskrit")]),
            new(2, 1, null, "Class 1", "Class 1", "B", true, [new(71, "Sanskrit")]),
            new(3, 2, null, "Class 2", "Class 2", "A", true, [new(81, "French")]),
            new(4, 11, 1, "Class 11", "Class 11 Science", "A", true, []),
            new(5, 11, 2, "Class 11", "Class 11 Commerce", "A", true, []),
            new(6, 11, 2, "Class 11", "Class 11 Commerce", "B", true, []),
            new(7, 12, null, "Class 12", "Class 12", "A", false, []),
        ];

        private readonly List<StudentDocument> _documents =
        [
            new(1, "Birth certificate", "birth.png", true, Moment(4)), new(2, "Aadhaar card", "aadhaar.pdf", false, Moment(4)),
        ];

        public List<StudentProfile> Students { get; } =
        [
            Person(1, "2026/1", "Asha Rao", "आशा राव", 1, 1), Person(2, "2026/2", "Binu Shah", null, 2, null),
            Person(3, "2026/10", "Ravi Kumar", null, 3, 12), Person(4, "2025/7", "Old Student", null, 3, null) with { Status = StudentStatus.Left },
        ];

        public List<GivenDiscount> Given { get; } =
        [
            new(1, "Tuition", false, null, Rupees(200), new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 31), "Merit",
                "Asha Principal", new DateOnly(2026, 7, 1), Rupees(200), false, true),
        ];

        public (long Id, bool Cancel, string Reason) Ended { get; private set; }

        public bool Fails { get; set; }

        public bool IsEmpty { get; init; }

        public bool IsOptedOut { get; private set; }

        public SectionChange? Change { get; private set; }

        public byte[] Photo { get; private set; } = Picture;

        public DateOnly Today => StudentsCheck.Today;

        public DateTimeOffset UtcNow => new(2026, 12, 24, 6, 0, 0, TimeSpan.Zero);

        public Result<StudentList> List(StudentFilter filter, long? teacherId) => Ready(() => IsEmpty
            ? new StudentList([], false)
            : new StudentList(
                Students
                    .Where(one => (filter.Status is null || one.Status == filter.Status)
                        && (filter.ClassId is null || one.Place!.ClassId == filter.ClassId)
                        && (filter.SectionId is null || one.Place!.SectionId == filter.SectionId)
                        && (one.Student.FullName.Contains(filter.Text ?? "", StringComparison.OrdinalIgnoreCase)
                            || one.AdmissionNo.Contains(filter.Text ?? "", StringComparison.Ordinal)))
                    .Select(one => new StudentRow(
                        one.Id, one.AdmissionNo, one.Student.FullName, one.Student.NameHindi, one.Place!.ClassName,
                        (int)one.Place.ClassId, one.Place.RollNo, one.Parents[0].Name, one.Parents[0].Phone, one.Status))
                    .ToList(),
                true));

        public Result<IReadOnlyList<SectionChoice>> Sections(long? teacherId) => Ready<IReadOnlyList<SectionChoice>>(() => Places);

        public Result<StudentProfile> Profile(long studentId, ProfileScope scope) => Ready(() => Students[(int)studentId - 1] with
        {
            Siblings = scope.Siblings ? Family.ToList() : null,
            Photo = scope.Files ? Photo : null,
            Documents = scope.Files ? _documents.ToList() : null,
            Money = scope.Money ? Money() : null,
            History = scope.History ? History : null,
            Results = scope.Results ? Results : null,
        });

        private static readonly IReadOnlyList<StudentResult> Results =
        [
            new StudentResult(
                "2026-27", "Class 8 A", "66.00%", "B2", "Pass", "Promote",
                [new ResultPaperLine("Maths", "Half-yearly", "60 of 100", "60.00%", true), new ResultPaperLine("Maths", "Final", "Medical", null, false)]),
        ];

        public Result<DocumentContent> Document(long studentId, long documentId) =>
            Ready(() => new DocumentContent("birth.png", Picture));

        public Result Edit(StudentChange change, CurrentUser user) => Save(change.StudentId, change.RowVersion, one =>
        {
            Photo = change.Photo ?? Photo;
            _documents.AddRange((change.NewDocuments ?? []).Select(
                file => new StudentDocument(_documents.Count + 1, file.Title, file.FileName, false, Moment(12))));
            return one with { Student = change.Student, Parents = change.Parents };
        });

        public Result ChangeSection(SectionChange change, CurrentUser user)
        {
            Change = change;
            var to = Places.Single(place => place.Id == change.SectionId);
            return Save(change.StudentId, change.RowVersion, one => one with { Place = PlaceOf(to, null) });
        }

        public Result MarkLeft(Leaving leaving, CurrentUser user) => Save(
            leaving.StudentId, leaving.RowVersion,
            one => one with { Status = StudentStatus.Left, LeftOn = leaving.LeftOn, LeftReason = leaving.Reason });

        public Result TakeBack(Returning returning, CurrentUser user) => Save(
            returning.StudentId, returning.RowVersion,
            one => one with { Status = StudentStatus.Active, LeftOn = null, LeftReason = null });

        public Result OptOut(long studentId, long feeTypeId, string reason, CurrentUser user)
        {
            IsOptedOut = true;
            return Result.Success();
        }

        public Result OptIn(long studentId, long feeTypeId, CurrentUser user)
        {
            IsOptedOut = false;
            return Result.Success();
        }

        Result<DiscountForm> IDiscountStore.Read(long studentId) => Result.Success(new DiscountForm(
            "Asha Rao",
            [
                new DiscountFeeType(1, "Tuition", false,
                    [new(new DateOnly(2026, 12, 1), "December 2026", Rupees(1000)), new(new DateOnly(2027, 1, 1), "January 2027", Rupees(1000))]),
            ],
            new LimitUse(Rupees(200), Rupees(5000))));

        public Result<IReadOnlyList<GivenDiscount>> List(long studentId) => Ready<IReadOnlyList<GivenDiscount>>(() => Given.ToList());

        public Result<DiscountResult> Give(NewDiscount discount, CurrentUser user, Approval? approval, bool save)
        {
            if (save)
            {
                Given.Insert(0, new GivenDiscount(
                    2, "Tuition", false, discount.BasisPoints, discount.Amount, discount.From, discount.To, discount.Reason,
                    user.Name, Today, Rupees(100), false, true));
            }

            return Result.Success(new DiscountResult(
                save, false, [new("December 2026", discount.From, Rupees(1000), Rupees(900))], Rupees(100),
                new LimitUse(Rupees(300), Rupees(5000))));
        }

        public Result<DiscountEnd> End(long discountId, bool cancel, string reason, CurrentUser user, bool save)
        {
            var at = Given.FindIndex(one => one.Id == discountId);

            if (at < 0)
            {
                return Result.Failure<DiscountEnd>(new AppError(AppErrorKind.Input, "This discount was not found."));
            }

            if (save)
            {
                Ended = (discountId, cancel, reason);
                Given[at] = Given[at] with { IsEnded = true, CanCancel = !cancel };
            }

            return Result.Success(new DiscountEnd(
                save, [new("December 2026", new DateOnly(2026, 12, 10), Rupees(900), Rupees(1000))], Rupees(5000), Rupees(5100)));
        }

        public Result<StudentRecord> Read(long studentId) => throw new NotSupportedException();

        public Result<FeesMade> Create(long? studentId, CurrentUser user) => throw new NotSupportedException();

        public Result SavePreviousDues(long studentId, Money amount, Money shown, CurrentUser user)
        {
            PreviousAmount = amount;
            return Result.Success();
        }

        public Money PreviousAmount { get; private set; }

        /// <summary>Gives the student one unpaid late fine of ₹300.</summary>
        public bool HasFine { get; set; }

        public bool PreviousIsPaid { get; set; }

        public (Money Amount, bool Approved) Removed { get; private set; }

        public Result Remove(
            long studentId, DateOnly dueOn, Money amount, string reason, Approval? approval, CurrentUser user)
        {
            if (user.Role != Role.Principal && approval is null && amount > Rupees(100))
            {
                return Result.Failure(new AppError(AppErrorKind.Permission, LimitUse.NeedsPrincipal));
            }

            Removed = (amount, approval is not null);
            return Result.Success();
        }

        private static StudentOptOut Computer => new(2, "Computer", "Has one at home", Moment(8), "Asha Principal");

        private static IReadOnlyList<StudentHistoryLine> History =>
        [
            new(Moment(12), "Asha Principal", "Parent's details changed", null, ["Phone: 9876500000 → 9876543210"]),
            new(Moment(8), "Asha Principal", "Opted out of a fee", "Has a computer at home", ["Fee: Computer"]),
            new(Moment(4), "Sunita Clerk", "Student admitted", null, ["Name: Asha Rao", "Date of birth: 1 May 2016"]),
        ];

        private StudentMoney Money()
        {
            var money = Fees();

            if (HasFine)
            {
                var due = new DateOnly(2026, 11, 10);
                money = money with
                {
                    Fees = [.. money.Fees, new StudentFeeLine(0, "Late fine", "Due 10 Nov 2026", due, Rupees(300 - (long)(Removed.Amount.Paise / 100)), Rupees(0), Rupees(0), null, false) { IsLateFine = true, GrowsTomorrow = true }],
                };
            }

            return money with { Previous = new PreviousDues(PreviousAmount, PreviousIsPaid) };
        }

        private StudentMoney Fees() => new(
            Enumerable.Range(0, 12).Select(month =>
            {
                var due = new DateOnly(2026, 4, 10).AddMonths(month);
                var paid = month < 7 ? 1000 : 0;
                return new StudentFeeLine(
                    month + 1, "Tuition", due.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture), due,
                    Rupees(1000), Rupees(month == 3 ? 200 : 0), Rupees(paid), null, paid == 0);
            }).ToList(),
            [
                new("R-1042", new DateOnly(2026, 10, 9), Rupees(3000), "UPI", "Valid", null, Rupees(0)),
                new("R-0911", new DateOnly(2026, 7, 8), Rupees(3000), "Cheque", "Bounced", "No money in the account", Rupees(0)),
            ],
            [new(Moment(7), "Tuition, July 2026", Rupees(200), false, "Merit", "Asha Principal", false)],
            IsOptedOut ? [new(1, "Tuition", "Staff child", Moment(12), "Asha Principal"), Computer] : [Computer],
            [new(1, "Tuition")]);

        private static Money Rupees(long rupees) => Domain.Amounts.Money.FromRupees(rupees);

        private static DateTimeOffset Moment(int month) => new(2026, month, 1, 6, 0, 0, TimeSpan.Zero);

        private static StudentPlace PlaceOf(SectionChoice at, long? roll) => new(
            at.Id, at.ClassId, null, $"{at.ClassName} {at.Name}", "2026-27", true, roll, new DateOnly(2026, 4, 1), null);

        private static StudentProfile Person(long id, string number, string name, string? hindi, int section, long? roll) => new(
            id, number, 1,
            new StudentDetails(name, hindi, new DateOnly(2016, 5, 1), Gender.Female, new DateOnly(2026, 4, 1), "General", "B+", null, "12 MG Road, Nashik"),
            [
                new ParentDetails(ParentRelation.Father, "Mohan Rao", "9876543210", true, "Shopkeeper", Id: 1),
                new ParentDetails(ParentRelation.Mother, "Lata Rao", null, Id: 2),
            ],
            StudentStatus.Active, null, null, PlaceOf(Places[section - 1], roll), []);

        private Result<T> Ready<T>(Func<T> read) => Fails
            ? Result.Failure<T>(new AppError(AppErrorKind.Outside, "The data is busy. Please try again."))
            : Result.Success(read());

        private Result Save(long id, long version, Func<StudentProfile, StudentProfile> change)
        {
            var one = Students[(int)id - 1];

            if (one.RowVersion != version)
            {
                return Result.Failure(new AppError(AppErrorKind.Input, ConcurrentChange.Message));
            }

            Students[(int)id - 1] = change(one) with { RowVersion = version + 1 };
            return Result.Success();
        }

        private static byte[] Draw()
        {
            var visual = new DrawingVisual();

            using (var drawing = visual.RenderOpen())
            {
                drawing.DrawRectangle(Brushes.LightSteelBlue, null, new Rect(0, 0, 200, 250));
                drawing.DrawEllipse(Brushes.SaddleBrown, null, new Point(100, 95), 45, 55);
                drawing.DrawEllipse(Brushes.Teal, null, new Point(100, 250), 90, 80);
            }

            var picture = new RenderTargetBitmap(200, 250, 96, 96, PixelFormats.Pbgra32);
            picture.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(picture));
            using var stream = new MemoryStream();
            png.Save(stream);
            return stream.ToArray();
        }
    }
}
