using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI07_HomeTeacher;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-053: UI-07, the teacher's Home, and the teachers of a section under Classes. Writes 4 pictures.</summary>
internal static class TeacherCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(HomeLook(themes, theme, folder));
            problems.AddRange(PanelLook(themes, theme, folder));
        }

        problems.AddRange(HomeStates(themes));
        problems.AddRange(PanelChanges(themes));
        problems.AddRange(PanelFails(themes));
        problems.AddRange(PanelLeft(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> HomeLook(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"home-teacher-{theme}";
        var view = new TeacherHomeView("Tara", new Morning(), () => Task.FromResult(Classes()));
        var window = ShellCheck.Open(themes, Role.Teacher, 1366, 720, theme == AppTheme.Dark, at => at == PageId.Home ? view : null);
        SettingsCheck.Until(() => view.IsReady);
        Settle(window);
        var words = SettingsCheck.Words(view);

        // Issue 253 (DEC-155): the teacher's Home fits half a screen too.
        foreach (var problem in HomeCheck.HalfWidth(
            themes, Role.Teacher, () => new TeacherHomeView("Tara", new Morning(), () => Task.FromResult(Classes())), "teacher", theme == AppTheme.Light ? folder : null, theme == AppTheme.Dark))
        {
            yield return problem;
        }

        foreach (var word in new[] { "Class 8 A", "42 students, class teacher", "Class 9 A", "1 student, Maths, Science" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the Home does not show \"{word}\"";
            }
        }

        if (words.Any(text => text.Contains("fee", StringComparison.OrdinalIgnoreCase) || text.Contains("salary", StringComparison.OrdinalIgnoreCase)))
        {
            yield return $"{name}: a teacher's Home mentions fees or salaries";
        }

        var asked = new List<HomeAsk>();
        view.Asked += (_, what) => asked.Add(what);

        foreach (var button in GalleryCheck.Elements(view).OfType<Button>().Where(one => one.Content is "Open students"))
        {
            ShellCheck.Click(button);
        }

        if (asked.Count != 2 || asked.Any(what => what != HomeAsk.OpenStudents))
        {
            yield return $"{name}: Open students on each card asks for {string.Join(' ', asked)}";
        }

        // Enter marks on each card opens the marks of that class.
        asked.Clear();
        var sections = new List<long?>();
        view.Asked += (_, _) => sections.Add(view.AskedSection);

        foreach (var button in GalleryCheck.Elements(view).OfType<Button>().Where(one => one.Content is "Enter marks"))
        {
            ShellCheck.Click(button);
        }

        if (asked.Count != 2 || asked.Any(what => what != HomeAsk.EnterMarks) || !sections.SequenceEqual([31L, 32L]))
        {
            yield return $"{name}: Enter marks on each card asks for {string.Join(' ', asked)} of {string.Join(' ', sections)}";
        }

        foreach (var problem in GalleryCheck.Cut(view))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // No class yet, and teacher logins switched off since the login.
    private static IEnumerable<string> HomeStates(ThemeService themes)
    {
        var empty = new TeacherHomeView("Tara", new Morning(), () => Task.FromResult(Result.Success<IReadOnlyList<TeacherClass>>([])));
        var window = ShellCheck.Open(themes, Role.Teacher, 1080, 560, false, at => at == PageId.Home ? empty : null);
        SettingsCheck.Until(() => empty.IsReady);
        Settle(window);

        if (!SettingsCheck.Words(empty).Contains(TeacherHomeView.NoClasses))
        {
            yield return "A teacher with no class is not told so";
        }

        window.Close();
        var off = new TeacherHomeView(
            "Tara", new Morning(), () => Task.FromResult(Result.Failure<IReadOnlyList<TeacherClass>>(TeacherScope.Off())));
        window = ShellCheck.Open(themes, Role.Teacher, 1080, 560, false, at => at == PageId.Home ? off : null);
        SettingsCheck.Until(() => SettingsCheck.Words(off).Contains(TeacherScope.LoginsOff));
        window.Close();
    }

    private static IEnumerable<string> PanelLook(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"classes-teachers-{theme}";
        var (window, panel, _) = OpenPanel(themes, new Store(), theme == AppTheme.Dark, 1366, 720);
        var words = SettingsCheck.Words(panel);

        foreach (var word in new[] { "Teachers of a section", "Class teacher", "Sunita Verma: Maths", "Rakesh Kumar: Whole section" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the panel does not show \"{word}\"";
            }
        }

        foreach (var problem in GalleryCheck.Cut(panel))
        {
            yield return $"{name}: {problem}";
        }

        panel.BringIntoView();
        Settle(window);
        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // Every change is saved at once, once, and the keyboard stays where the person was (DEC-48).
    private static IEnumerable<string> PanelChanges(ThemeService themes)
    {
        var store = new Store();
        var (window, panel, section) = OpenPanel(themes, store, false, 1366, 720);
        var classTeacher = Named<ComboBox>(panel, "ClassTeacher");
        classTeacher.Focus();

        // BUG-258: stepping through the list with the arrow keys saves nothing, not even the last one.
        classTeacher.SelectedItem = classTeacher.Items.Cast<Pick<long?>>().First(one => one.Value == null);
        classTeacher.SelectedItem = classTeacher.Items.Cast<Pick<long?>>().First(one => one.Value == 2);
        Settle(window);

        if (store.ClassTeacherSaves != 0 || !panel.HasUnsavedWork)
        {
            yield return "A class teacher was saved before Save was pressed, or the page does not know it has unsaved work";
        }

        ShellCheck.Click(Named<Button>(panel, "SaveClassTeacher"));
        SettingsCheck.Until(() => panel.IsEnabled && store.ClassTeacher == 2);
        Settle(window);

        if (store.ClassTeacherSaves != 1 || panel.HasUnsavedWork || panel.Problem != TeachersPanel.Saved)
        {
            yield return $"Save class teacher saved {store.ClassTeacherSaves} times, or did not say \"Saved.\"";
        }

        if (FocusManager.GetFocusedElement(window) != Named<ComboBox>(panel, "ClassTeacher"))
        {
            yield return "After Save class teacher the keyboard is not on the box, it is on "
                + (FocusManager.GetFocusedElement(window)?.ToString() ?? "nothing");
        }

        // Pressed twice at once: one subject teacher, not two. Sunita already has Maths here, so the whole section is new for her.
        var staff = Named<ComboBox>(panel, "TeacherStaff");
        staff.SelectedItem = staff.Items.Cast<Pick<long>>().First(one => one.Value == 1);
        var add = Named<Button>(panel, "AddTeacher");
        ShellCheck.Click(add);
        ShellCheck.Click(add);
        SettingsCheck.Until(() => panel.IsEnabled && store.Added > 0);
        Settle(window);

        if (store.Added != 1)
        {
            yield return $"Pressing Add twice saved {store.Added} subject teachers";
        }

        if (!panel.IsEnabled || FocusManager.GetFocusedElement(window) != Named<ComboBox>(panel, "TeacherStaff"))
        {
            yield return "After Add the keyboard is not on the teacher box, it is on "
                + (FocusManager.GetFocusedElement(window)?.ToString() ?? "nothing");
        }

        // The same again is refused in words, and nothing is lost.
        staff = Named<ComboBox>(panel, "TeacherStaff");
        staff.SelectedItem = staff.Items.Cast<Pick<long>>().First(one => one.Value == 1);
        ShellCheck.Click(Named<Button>(panel, "AddTeacher"));
        SettingsCheck.Until(() => panel.IsEnabled && panel.Problem.Length > 0);

        if (panel.Problem != "This teacher already has it.")
        {
            yield return $"Adding the same teacher again said \"{panel.Problem}\"";
        }

        // Remove: the line is gone, so the keyboard goes to the box for the next teacher.
        var remove = GalleryCheck.Elements(panel).OfType<Button>().First(one => one.Content is "Remove");
        remove.Focus();
        ShellCheck.Click(remove);
        SettingsCheck.Until(() => panel.IsEnabled && store.Removed == 1);
        Settle(window);

        if (FocusManager.GetFocusedElement(window) is not { } now || now != Named<ComboBox>(panel, "TeacherStaff"))
        {
            yield return "After Remove the keyboard is lost";
        }

        window.Close();
    }

    // BUG-256: a class teacher who has left is named, and a new one can be chosen.
    private static IEnumerable<string> PanelLeft(ThemeService themes)
    {
        var store = new Store { ClassTeacher = 3 };
        var (window, panel, _) = OpenPanel(themes, store, false, 1366, 720);
        var classTeacher = Named<ComboBox>(panel, "ClassTeacher");

        if (classTeacher.SelectedItem?.ToString() != "Meena Joshi (left)" || panel.Problem.Length > 0)
        {
            yield return $"A class teacher who left is shown as \"{classTeacher.SelectedItem}\", with the words \"{panel.Problem}\"";
        }

        if (Named<ComboBox>(panel, "TeacherStaff").Items.Cast<Pick<long>>().Any(one => one.Value == 3))
        {
            yield return "A staff member who left is offered as a subject teacher";
        }

        classTeacher.SelectedItem = classTeacher.Items.Cast<Pick<long?>>().First(one => one.Value == 1);
        ShellCheck.Click(Named<Button>(panel, "SaveClassTeacher"));
        SettingsCheck.Until(() => panel.IsEnabled && store.ClassTeacher == 1);
        window.Close();
    }

    // BUG-249 of TASK-052, again: a failed read must not leave boxes that look empty and can be saved.
    private static IEnumerable<string> PanelFails(ThemeService themes)
    {
        var store = new Store { Fail = true };
        var (window, panel, _) = OpenPanel(themes, store, false, 1366, 720, wait: false);
        SettingsCheck.Until(() => panel.Problem.Length > 0);

        if (panel.Problem != "The data is busy." || GalleryCheck.Elements(panel).OfType<Button>().Any(one => one.Content is "Remove"))
        {
            yield return "A failed read shows no reason, or still offers changes";
        }

        window.Close();
    }

    private static (ShellWindow Window, TeachersPanel Panel, ClassesSection Section) OpenPanel(
        ThemeService themes, Store store, bool dark, int width, int height, bool wait = true)
    {
        themes.Apply(dark ? AppTheme.Dark : AppTheme.Light);
        var (window, page) = SettingsCheck.Open(themes, new SettingsCheck.School(), width, height, teachers: store, dark: dark);
        var section = SettingsCheck.Shown<ClassesSection>(page);
        var panel = GalleryCheck.Elements(section).OfType<TeachersPanel>().Single();

        if (wait)
        {
            SettingsCheck.Until(() => store.Reads > 0 && SettingsCheck.Words(panel).Contains("Rakesh Kumar: Whole section"));
        }

        Settle(window);
        return (window, panel, section);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static Result<IReadOnlyList<TeacherClass>> Classes() => Result.Success<IReadOnlyList<TeacherClass>>(
    [
        new TeacherClass(31, "Class 8 A", 42, true, []),
        new TeacherClass(32, "Class 9 A", 1, false, ["Maths", "Science"]),
    ]);

    private sealed class Morning : IClock
    {
        public DateTimeOffset UtcNow => new(new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Local));

        public DateOnly Today => new(2026, 12, 24);
    }

    /// <summary>The teachers of two sections in memory.</summary>
    internal sealed class Store : IClassTeacherStore
    {
        private readonly List<SectionTeacherRow> _rows = [new(1, 1, "Sunita Verma", 71, "Maths"), new(2, 2, "Rakesh Kumar", null, null)];
        private long _next = 10;

        public bool Fail { get; init; }

        public int Reads { get; private set; }

        public int Added { get; private set; }

        public int Removed { get; private set; }

        public long? ClassTeacher { get; set; } = 1;

        public int ClassTeacherSaves { get; private set; }

        public Result<TeacherSetup> ReadTeachers()
        {
            Reads++;

            return Fail
                ? Result.Failure<TeacherSetup>(new AppError(AppErrorKind.Outside, "The data is busy."))
                : Result.Success(new TeacherSetup(
                    [new ClassStaffChoice(1, "Sunita Verma", true), new ClassStaffChoice(2, "Rakesh Kumar", true), new ClassStaffChoice(3, "Meena Joshi", true, Left: true)],
                    [
                        new SectionTeachers(31, "Class 8 A", ClassTeacher, 1, [.. _rows], [new SubjectChoice(71, "Maths"), new SubjectChoice(72, "Science")]),
                        new SectionTeachers(32, "Class 9 A", null, 1, [], [new SubjectChoice(71, "Maths")]),
                    ]));
        }

        public Result SetClassTeacher(long sectionId, long version, long? staffId, CurrentUser user)
        {
            ClassTeacherSaves++;
            ClassTeacher = staffId;
            return Result.Success();
        }

        public Result AddSectionTeacher(long sectionId, long staffId, long? subjectId, CurrentUser user)
        {
            if (_rows.Any(row => row.StaffId == staffId && row.SubjectId == subjectId))
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, "This teacher already has it."));
            }

            Added++;
            _rows.Add(new SectionTeacherRow(_next++, staffId, staffId == 1 ? "Sunita Verma" : "Rakesh Kumar", subjectId, null));
            return Result.Success();
        }

        public Result RemoveSectionTeacher(long id, CurrentUser user)
        {
            Removed++;
            _rows.RemoveAll(row => row.Id == id);
            return Result.Success();
        }
    }
}
