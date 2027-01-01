using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Screens.UI45_NewYear;
using SchoolManager.Desktop.Screens.UI43_Users;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-020: "Classes and subjects" on UI-42, on made-up data.</summary>
internal static class SettingsCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.Classes", () => Classes(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.Subjects", () => Subjects(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.EveryTab", () => EveryTab(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.TabsApart", () => TabsApart(themes)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.Admin", () => Admin(themes)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.HalfWidth", () => HalfWidth(themes)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.Failures", () => Failures(themes)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.SectionsCheck.Run", () => SectionsCheck.Run(themes)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.Users", () => Users(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.UsersCheck.Run", () => UsersCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.StaffCheck.Run", () => StaffCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.TeacherCheck.Run", () => TeacherCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.PayrollCheck.Run", () => PayrollCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.StaffAttendanceCheck.Run", () => StaffAttendanceCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.MachinesCheck.Run", () => MachinesCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.ExamCheck.Run", () => ExamCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.MarksCheck.Run", () => MarksCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.ResultsCheck.Run", () => ResultsCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.ReportCardsCheck.Run", () => ReportCardsCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.NewYearCheck.Run", () => NewYearCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.AttendanceCheck.Run", () => AttendanceCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.FeeSetupCheck.Run", () => FeeSetupCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.AutoFillCheck.Run", () => AutoFillCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.StudentsCheck.Run", () => StudentsCheck.Run(themes, folder)));
        problems.AddRange(GalleryCheck.Noted("SettingsCheck.TransportCheck.Run", () => TransportCheck.Run(themes, folder)));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    // The tabs that had no picture (BUG-733): each of School, Calendar and holidays, Security and Printing, in both looks and both sizes.
    private static IEnumerable<string> EveryTab(ThemeService themes, string folder)
    {
        foreach (var (theme, width, height) in new[] { (AppTheme.Light, 1080, 560), (AppTheme.Dark, 1366, 720) })
        {
            themes.Apply(theme);
            var (window, page) = Open(themes, new School(), width, height, dark: theme == AppTheme.Dark);
            var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();

            foreach (var tab in new[] { "School", "Calendar and holidays", "Security", "Printing" })
            {
                var at = tabs.Items.Cast<string>().ToList().IndexOf(tab);

                if (at < 0)
                {
                    yield return $"Settings has no tab {tab}";
                    continue;
                }

                tabs.SelectedIndex = at;
                window.UpdateLayout();
                ShellCheck.Pump();
                window.UpdateLayout();

                foreach (var problem in Look(window, page, folder, $"{tab.ToLowerInvariant().Replace(' ', '-')}-{theme}-{width}"))
                {
                    yield return problem;
                }
            }

            window.Close();
        }

        themes.Apply(AppTheme.Light);
    }

    // Issue 258: the tabs of Settings, on the real page at 1080, 683 and 546 wide, are 8 apart on a row and 6 between rows. At 546 they
    // are on more than one row, so that the check shows something. (The same is asked of the student profile in StudentsCheck.)
    private static IEnumerable<string> TabsApart(ThemeService themes)
    {
        foreach (var (width, height) in new[] { (1080, 560), (683, 720), (546, 720) })
        {
            var (window, page) = Open(themes, new School(), width, height);
            var rows = 0;

            foreach (var problem in GalleryCheck.TabsApart(page, $"Settings, {width} wide", count => rows = Math.Max(rows, count)))
            {
                yield return problem;
            }

            if (width == 546 && rows < 2)
            {
                yield return "Settings, 546 wide: the tabs are on one row, so the check of their space shows nothing";
            }

            window.Close();
        }
    }

    private static IEnumerable<string> Classes(ThemeService themes, string folder)
    {
        var school = new School();
        var (window, page) = Open(themes, school, 1366, 720);
        var section = Shown<ClassesSection>(page);
        var list = (ItemsControl)section.FindName("List");
        Until(() => list.Items.Count == 15);
        window.UpdateLayout();

        if (list.Items.Count != 15 || !Words(section).Contains("Science A") || !Words(section).Contains("Commerce A"))
        {
            yield return "The classes and their sections are not shown";
        }

        foreach (var problem in Look(window, section, folder, "classes-Light-1366"))
        {
            yield return problem;
        }

        ((ComboBox)section.FindName("Level")).SelectedIndex = 13;
        ((ComboBox)section.FindName("Stream")).SelectedIndex = 1;
        ((TextBox)section.FindName("SectionName")).Text = "B";
        ShellCheck.Click((Button)section.FindName("Add"));
        window.UpdateLayout();

        if (!section.HasUnsavedWork || !Words(section).Contains("Science B (not saved)"))
        {
            yield return "Add section did not put the section on the list";
        }

        // Neither another page nor the other form is shown without asking.
        var asked = 0;
        window.AskToLeave = () =>
        {
            asked++;
            return false;
        };
        page.AskToLeave = window.AskToLeave;
        window.Go(PageId.Home);
        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();
        tabs.SelectedIndex = 2;
        ShellCheck.Pump();

        if (asked != 2 || window.Current != PageId.Settings || tabs.SelectedIndex != 1 || Shown<ClassesSection>(page) != section)
        {
            yield return "Unsaved classes were left without staying after the question";
        }

        ShellCheck.Click(section.SaveButton);
        Until(() => school.SavedClasses is not null && !section.HasUnsavedWork);

        if (school.SavedClasses is not { Used.Count: 15, NewSections: [{ ClassId: 14, StreamId: 1, Name: "B" }] })
        {
            yield return "Save did not send the ticked classes and the new section";
        }

        themes.Apply(AppTheme.Dark);
        window.UpdateLayout();

        foreach (var problem in Look(window, section, folder, "classes-Dark-1366"))
        {
            yield return problem;
        }

        window.Close();
        themes.Apply(AppTheme.Light);
        (window, page) = Open(themes, new School(), 1080, 560);
        section = Shown<ClassesSection>(page);
        Until(() => ((ItemsControl)section.FindName("List")).Items.Count == 15);
        window.UpdateLayout();

        foreach (var problem in Look(window, section, folder, "classes-Light-1080"))
        {
            yield return problem;
        }

        window.Close();
    }

    private static IEnumerable<string> Subjects(ThemeService themes, string folder)
    {
        foreach (var (width, height) in new[] { (1366, 720), (1080, 560) })
        {
            var school = new School();
            var (window, page) = Open(themes, school, width, height);
            GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single().SelectedIndex = 2;
            window.UpdateLayout();
            var section = Shown<SubjectsSection>(page);
            var list = (ItemsControl)section.FindName("List");
            Until(() => list.Items.Count == 2);
            ((TextBox)section.FindName("NewName")).Text = "Yoga";
            ((CheckBox)section.FindName("Activity")).IsChecked = true;
            ShellCheck.Click((Button)section.FindName("Add"));
            window.UpdateLayout();

            if (list.Items.Count != 3 || !section.HasUnsavedWork || !Words(section).Contains("Yoga  · Activity"))
            {
                yield return $"{width}: Add subject did not put the subject on the list";
            }

            foreach (var problem in Look(window, section, folder, $"subjects-Light-{width}"))
            {
                yield return problem;
            }

            var asked = 0;
            section.AskToLeave = () =>
            {
                asked++;
                return false;
            };
            var level = (ComboBox)section.FindName("Level");
            level.SelectedIndex = 1;
            ShellCheck.Pump();

            if (asked != 1 || level.SelectedIndex != 0 || list.Items.Count != 3)
            {
                yield return $"{width}: changing class with unsaved subjects did not ask and stay";
            }

            ShellCheck.Click(section.SaveButton);
            Until(() => school.SavedSubjects is not null && !section.HasUnsavedWork);

            if (school.SavedSubjects is not { ClassId: 1, NewSubjects: [{ Name: "Yoga", Activity: true }] }
                || !school.SavedSubjects.Studied.Select(s => s.Name).SequenceEqual(["Physics", "Yoga"]))
            {
                yield return $"{width}: Save did not send the new subject and the ticks";
            }

            window.Close();
        }
    }

    // What a failed read must never lead to, and the footer's button.
    private static IEnumerable<string> Failures(ThemeService themes)
    {
        // BUG-093: the list was never there.
        var school = new School { FailClasses = true };
        var (window, page) = Open(themes, school, 1366, 720);
        var classes = Shown<ClassesSection>(page);
        Until(() => Words(classes).Contains("The data is busy. Please try again."));
        window.UpdateLayout();
        ShellCheck.Click(classes.SaveButton);
        ShellCheck.Pump();

        if (classes.SaveButton.IsEnabled || school.SavedClasses is not null)
        {
            yield return "Save worked although the classes could not be read";
        }

        window.Close();

        // BUG-095: the next class could not be read.
        school = new School();
        (window, page) = Open(themes, school, 1366, 720);
        GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single().SelectedIndex = 2;
        window.UpdateLayout();
        var section = Shown<SubjectsSection>(page);
        Until(() => section.SaveButton.IsEnabled);
        school.FailSubjects = true;
        var level = (ComboBox)section.FindName("Level");
        level.SelectedIndex = 1;
        Until(() => level.SelectedIndex == 0);

        if (!GalleryCheck.Elements(window).Contains(section.SaveButton))
        {
            yield return "Save is not in the window's footer";
        }

        ShellCheck.Click(section.SaveButton);
        Until(() => school.SavedSubjects is not null);

        if (level.SelectedIndex != 0 || school.SavedSubjects is not { ClassId: 1 })
        {
            yield return "After a class could not be read, its name was used for another class's subjects";
        }

        window.Close();

        // BUG-099 and BUG-101: a name still in the box is saved, and a repeat is refused at once.
        school = new School();
        (window, page) = Open(themes, school, 1366, 720);
        classes = Shown<ClassesSection>(page);
        Until(() => classes.SaveButton.IsEnabled);
        ((ComboBox)classes.FindName("Level")).SelectedIndex = 13;
        ((ComboBox)classes.FindName("Stream")).SelectedIndex = 1;
        var name = (TextBox)classes.FindName("SectionName");
        name.Text = "a";
        ShellCheck.Click((Button)classes.FindName("Add"));
        // The red bar is drawn at the next layout.
        window.UpdateLayout();

        if (!Words(classes).Contains("There is already a section a in Class 11 Science."))
        {
            yield return "A repeated section was not refused when it was added";
        }

        name.Text = "C";

        if (!classes.HasUnsavedWork)
        {
            yield return "A name in the box does not count as unsaved";
        }

        ShellCheck.Click(classes.SaveButton);
        // The window is closed only once the save has been read back, or it would ask and wait.
        Until(() => school.SavedClasses is not null && !classes.HasUnsavedWork);

        if (school.SavedClasses is not { NewSections: [{ Name: "C" }] })
        {
            yield return "Save left out the name still in the box";
        }

        window.Close();
    }

    private static IEnumerable<string> Admin(ThemeService themes)
    {
        var (window, page) = Open(themes, new School(), 1366, 720, Role.Admin);
        var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();

        if (!tabs.Items.Cast<string>().SequenceEqual(["Calendar and holidays", "Printing", "Staff attendance", "History", "Users"]))
        {
            yield return "An admin does not see just the sections with settings marked A, and Staff attendance";
        }

        window.UpdateLayout();
        Until(() => page.MainButton is { IsEnabled: true });
        window.UpdateLayout();

        if (!GalleryCheck.Elements(page).OfType<Button>().Any(button => button.Name == "AddHoliday"))
        {
            yield return "An admin cannot add a holiday (DEC-49)";
        }

        window.Close();
    }

    // UI-43 under the tabs, at the smallest size, with its button in the footer.
    private static IEnumerable<string> Users(ThemeService themes, string folder)
    {
        foreach (var role in new[] { Role.Principal, Role.Admin })
        {
            var (window, page) = Open(themes, new School(), 1080, 560, role);
            var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single();
            tabs.SelectedIndex = tabs.Items.Count - 1;
            window.UpdateLayout();
            var users = Shown<UsersSection>(page);
            Until(() => users.AddButton.IsEnabled);
            window.UpdateLayout();
            var scroll = (ScrollViewer)window.FindName("PageScroll");

            if (scroll.ScrollableHeight > 0.5 || !GalleryCheck.Elements(window).Contains(users.AddButton))
            {
                yield return $"{role}: Users is {scroll.ScrollableHeight:0} too high under the tabs, or Add user is not in the footer";
            }

            foreach (var problem in Look(window, users, folder, $"users-{role}-1080"))
            {
                yield return problem;
            }

            // Ctrl+N opens the drawer for a new user, and does nothing while it is open.
            if (!window.Shortcut(Key.N, ModifierKeys.Control) || users.AddButton.IsEnabled
                || window.Shortcut(Key.N, ModifierKeys.Control))
            {
                yield return $"{role}: Ctrl+N does not add a user";
            }

            window.Close();
        }
    }

    // Issue 253 (DEC-155): every section that says it fits (SettingsPage.FitsNarrow), with each tab inside it, as admin and as principal, at half a
    // screen and in the smallest window: no sideways scroll bar, nothing past the right edge, nothing cut. The sections that say they do not fit keep
    // the least width and scroll sideways (BUG-782), and a section is left out of the list in the page only when this check passes for it.
    internal static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var role in new[] { Role.Admin, Role.Principal, Role.Accountant })
        {
            foreach (var (width, height) in HalfWidthProbe.Sizes)
            {
                var (window, page) = Open(themes, new School(), width, height, role, teachers: new TeacherCheck.Store(), newYear: NewYearCheck.SettingsParts());
                var tabs = GalleryCheck.Elements(page).OfType<SegmentedChoice>().First();
                var checkedSections = 0;

                for (var at = 0; at < tabs.Items.Count; at++)
                {
                    tabs.SelectedIndex = at;
                    window.UpdateLayout();

                    // A section loads its content a moment after it is chosen, so wait before looking (BUG-788).
                    for (var wait = 0; wait < 4; wait++)
                    {
                        ShellCheck.Pump();
                        Thread.Sleep(100);
                    }

                    ShellCheck.Pump();
                    var name = $"Settings as {role}, {tabs.Items[at]}, at {width} wide";

                    if (!page.FitsNarrow)
                    {
                        // The window keeps this section at its least width, so it scrolls sideways and nothing is out of reach.
                        var scroll = (ScrollViewer)window.FindName("PageScroll");

                        if (scroll.ComputedHorizontalScrollBarVisibility != Visibility.Visible)
                        {
                            yield return $"{name}: the page does not fit but has no sideways scroll bar";
                        }

                        continue;
                    }

                    checkedSections++;

                    foreach (var problem in HalfWidthProbe.Problems(window, page, name))
                    {
                        yield return problem;
                    }

                    // A rupee sign stands beside its box, never alone at the end of a line (BUG-804).
                    foreach (var sign in GalleryCheck.Elements(page).OfType<TextBlock>().Where(one => one.IsVisible && one.Text == "₹" && one.Parent is Panel { Children.Count: > 1 }))
                    {
                        var parent = (Panel)sign.Parent;
                        var next = parent.Children[parent.Children.IndexOf(sign) + 1 < parent.Children.Count ? parent.Children.IndexOf(sign) + 1 : 0];
                        var apart = Math.Abs(sign.TranslatePoint(default, page).Y - next.TranslatePoint(default, page).Y);

                        if (apart > 20)
                        {
                            yield return $"{name}: a rupee sign stands apart from its box";
                        }
                    }

                    // The Licence boxes use the room there is, not half of it (BUG-802): at least 400 wide at 546 and wider.
                    if (Equals(tabs.Items[at], "Licence"))
                    {
                        foreach (var box in GalleryCheck.Elements(page).OfType<TextBox>().Where(one => one.IsVisible && one.ActualWidth > 0 && one.ActualWidth < 400))
                        {
                            yield return $"{name}: a box is only {box.ActualWidth:0} wide";
                        }
                    }

                    // The tabs inside the section too (Fees and Staff attendance have them).
                    foreach (var inner in GalleryCheck.Elements(page).OfType<SegmentedChoice>().Where(one => one != tabs && one.IsVisible))
                    {
                        for (var tab = 0; tab < inner.Items.Count; tab++)
                        {
                            inner.SelectedIndex = tab;
                            window.UpdateLayout();
                            ShellCheck.Pump();

                            foreach (var problem in HalfWidthProbe.Problems(window, page, $"{name}, {inner.Items[tab]}"))
                            {
                                yield return problem;
                            }
                        }
                    }
                }

                if (checkedSections < (role == Role.Accountant ? 1 : 3))
                {
                    yield return $"Settings as {role} at {width} wide: only {checkedSections} sections were checked";
                }

                window.Close();
            }
        }
    }

    // Opened on "Classes", or for an admin on the first section they have.
    internal static (ShellWindow Window, SettingsPage Page) Open(
        ThemeService themes, School school, int width, int height, Role role = Role.Principal, SectionsCheck.Office? office = null,
        FeeSetupCheck.Plans? fees = null, AutoFillCheck.Percents? percents = null, IClassTeacherStore? teachers = null, bool dark = false, NewYearParts? newYear = null)
    {
        office ??= new SectionsCheck.Office();
        var page = new SettingsPage(
            new SettingsParts(
                school, school, office, office, office, office, office, fees ?? new FeeSetupCheck.Plans(),
                percents ?? new AutoFillCheck.Percents(), new UsersCheck.People(), office, new StudentsCheck.Records())
            {
                Teachers = teachers,
                NewYear = newYear,
            },
            new CurrentUser(1, "Test user", role));

        var window = ShellCheck.Open(themes, role, width, height, dark, pages: at => at == PageId.Settings ? page : null);
        window.Go(PageId.Settings);
        window.UpdateLayout();

        if (role == Role.Principal)
        {
            GalleryCheck.Elements(page).OfType<SegmentedChoice>().Single().SelectedIndex = 1;
            window.UpdateLayout();
        }

        ShellCheck.Pump();
        return (window, page);
    }

    private static IEnumerable<string> Look(Window window, FrameworkElement section, string folder, string name)
    {
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"settings-{name}.png"));
        return GalleryCheck.Cut(section).Select(problem => $"{name}: {problem}");
    }

    internal static T Shown<T>(FrameworkElement page) => GalleryCheck.Elements(page).OfType<T>().Single();

    internal static List<string> Words(FrameworkElement root) =>
        GalleryCheck.Elements(root).OfType<TextBlock>().Select(text => text.Text).ToList();

    // The screens read and save in the background, so the check waits for them. If it never comes, the
    // check stops there: going on would report something else, far from the cause (BUG-189).
    internal static void Until(
        Func<bool> done, [CallerArgumentExpression(nameof(done))] string what = "", [CallerFilePath] string file = "",
        [CallerLineNumber] int line = 0)
    {
        var until = DateTime.UtcNow.AddSeconds(10);

        while (!done() && DateTime.UtcNow < until)
        {
            ShellCheck.Pump();
            Thread.Sleep(10);
        }

        if (!done())
        {
            throw new TimeoutException($"{Path.GetFileName(file)}, line {line}: 10 seconds passed, and this did not come: {what}");
        }

        ShellCheck.Pump();
    }

    internal sealed class School : IClassStore, ISubjectStore
    {
        /// <summary>The next read of each kind says the data is busy.</summary>
        public bool FailClasses { get; set; }

        public bool FailSubjects { get; set; }

        /// <summary>How long each read of the subjects takes.</summary>
        public int SubjectsDelay { get; set; }

        public (long Id, string Name)? Renamed { get; private set; }

        public long? RemovedSubject { get; private set; }

        public ClassChanges? SavedClasses { get; private set; }

        public SubjectChanges? SavedSubjects { get; private set; }

        public Result<ClassSetup> ReadClasses()
        {
            if (FailClasses)
            {
                FailClasses = false;
                return Result.Failure<ClassSetup>(Busy);
            }

            string[] names = ["Nursery", "LKG", "UKG", .. Enumerable.Range(1, 12).Select(n => $"Class {n}")];

            return Result.Success(new ClassSetup(
                "2026-27",
                names.Select((name, i) => new ClassRow(i + 1, name, true)).ToList(),
                [new StreamRow(1, "Science"), new StreamRow(2, "Commerce")],
                [new SectionRow(14, 1, "A", 11, 1), new SectionRow(14, 2, "A", 12, 1)]));
        }

        public Result SaveClasses(ClassChanges changes, CurrentUser user)
        {
            SavedClasses = changes;
            return Result.Success();
        }

        public Result<SubjectSetup> ReadSubjects(long? classId, long? streamId)
        {
            Thread.Sleep(SubjectsDelay);

            if (FailSubjects)
            {
                FailSubjects = false;
                return Result.Failure<SubjectSetup>(Busy);
            }

            return Result.Success(new SubjectSetup(
                [new SubjectRow(1, "Physics", "भौतिकी", false), new SubjectRow(2, "Accounts", null, false)],
                [new StudiedSubject("Physics", false)]));
        }

        public Result RenameSection(long id, long version, string name, CurrentUser user)
        {
            Renamed = (id, name);
            return Result.Success();
        }

        public Result RemoveSection(long id, long version, CurrentUser user) =>
            Result.Failure(new AppError(AppErrorKind.Rule, "Section A of Class 11 cannot be removed: a student is or was in it."));

        public Result RenameSubject(long id, long version, string name, string? hindiName, CurrentUser user)
        {
            Renamed = (id, name);
            return Result.Success();
        }

        public Result RemoveSubject(long id, long version, CurrentUser user)
        {
            RemovedSubject = id;
            return Result.Success();
        }

        private static AppError Busy => new(AppErrorKind.Outside, "The data is busy. Please try again.");

        public Result SaveSubjects(SubjectChanges changes, CurrentUser user)
        {
            SavedSubjects = changes;
            return Result.Success();
        }
    }
}
