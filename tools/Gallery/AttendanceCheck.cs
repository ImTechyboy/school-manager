using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI25_MarkAttendance;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-054: UI-25, mark attendance, by keyboard and in both themes. Writes 2 pictures.</summary>
internal static class AttendanceCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Keyboard(themes));
        problems.AddRange(Closed(themes));
        problems.AddRange(TeacherCards(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"attendance-{theme}";
        var (window, page, _) = Open(themes, new Store(), Role.Principal, theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Mark attendance", "Asha Verma", "Bina Rao", "Chetan Das", "3 present, 0 absent" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the page does not show \"{word}\"";
            }
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // P, A, L, H and V mark the student and go to the next one. Nothing is saved until Save, and a second press saves once.
    private static IEnumerable<string> Keyboard(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var first = Named<ListBox>(page, "Mark1");
        var second = Named<ListBox>(page, "Mark2");
        first.Focus();
        ShellCheck.Press(first, Key.A);
        ShellCheck.Press(second, Key.H);
        Settle(window);

        if (first.SelectedIndex != 1 || second.SelectedIndex != 3)
        {
            yield return $"Keyboard: A and H marked {first.SelectedIndex} and {second.SelectedIndex}, not 1 and 3";
        }

        if (Footer(page) != "1 present, 1 absent, 1 half day")
        {
            yield return $"Keyboard: the footer says \"{Footer(page)}\"";
        }

        if (!IsFocusIn(window, Named<ListBox>(page, "Mark3")))
        {
            yield return "Keyboard: the focus did not go on to the third student after the second was marked";
        }

        if (!page.HasUnsavedWork || store.Saves != 0)
        {
            yield return "Keyboard: marks were saved before Save was pressed, or not counted as unsaved";
        }

        var save = Named<Button>(page, "SaveAttendance");
        ShellCheck.Click(save);
        ShellCheck.Click(save);
        SettingsCheck.Until(() => store.Saves > 0 && page.Problem == AttendancePage.Saved);
        Settle(window);

        if (store.Saves != 1 || page.HasUnsavedWork)
        {
            yield return $"Keyboard: pressing Save twice saved {store.Saves} times, or the page still holds unsaved marks";
        }

        if (store.Marks.Count != 3 || store.Marks[0] != AttendanceStatus.Absent || store.Marks[1] != AttendanceStatus.HalfDay)
        {
            yield return "Keyboard: the saved marks are not the ones chosen";
        }

        window.Close();
    }

    // A holiday and a day too old for a teacher show why, and nothing can be saved.
    private static IEnumerable<string> Closed(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store { Holiday = "Founders Day" }, Role.Principal, false, wait: false);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (page.Problem != "Today is a holiday: Founders Day.")
        {
            yield return $"Closed: a holiday says \"{page.Problem}\"";
        }

        if (Named<Button>(page, "SaveAttendance").IsEnabled)
        {
            yield return "Closed: Save is offered on a holiday";
        }

        window.Close();
        (window, page, _) = Open(themes, new Store(), Role.Teacher, false);
        Named<DatePicker>(page, "AttendanceDay").SelectedDate = new DateTime(2026, 12, 16);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (page.Problem != "This date is more than 7 days old. Ask the principal." || Named<Button>(page, "SaveAttendance").IsEnabled)
        {
            yield return $"Closed: a teacher on an old day sees \"{page.Problem}\"";
        }

        window.Close();
    }

    // The logical focus is a line of the choice of the student after the last one marked, or the choice itself.
    // Each class card of a teacher's Home says whether today is marked, and has a button that opens that class.
    private static IEnumerable<string> TeacherCards(ThemeService themes)
    {
        IReadOnlyList<TeacherClass> classes = [new(31, "Class 8 A", 3, true, []), new(32, "Class 9 A", 2, false, ["Maths"])];
        var view = new SchoolManager.Desktop.Screens.UI07_HomeTeacher.TeacherHomeView(
            "Tara", new Morning(), () => Task.FromResult(Result.Success(classes)),
            () => Task.FromResult(Result.Success(new AttendanceToday(2, [31], null))));
        var window = ShellCheck.Open(themes, Role.Teacher, 1366, 720, false, at => at == PageId.Home ? view : null);
        SettingsCheck.Until(() => view.IsReady);
        Settle(window);
        var words = SettingsCheck.Words(view);

        if (!words.Contains("Attendance not marked today") || !words.Contains("Attendance marked today"))
        {
            yield return "Teacher cards: the cards do not say which class is marked today";
        }

        var asked = new List<(HomeAsk What, long? Section)>();
        view.Asked += (_, what) => asked.Add((what, view.AskedSection));
        ShellCheck.Click(GalleryCheck.Elements(view).OfType<Button>().First(one => one.Content is "Mark attendance"));

        if (asked.Count != 1 || asked[0] != (HomeAsk.MarkAttendance, 31L))
        {
            yield return "Teacher cards: Mark attendance on the first card does not ask for its class";
        }

        window.Close();
    }

    private static bool IsFocusIn(Window window, ListBox choice) =>
        System.Windows.Input.FocusManager.GetFocusedElement(window) is DependencyObject now
        && (now == choice || (now is ListBoxItem item && ItemsControl.ItemsControlFromItemContainer(item) == choice));

    private static string Footer(FrameworkElement page) => Named<TextBlock>(page, "AttendanceFooter").Text;

    private static (Window Window, AttendancePage Page, Store Store) Open(
        ThemeService themes, Store store, Role role, bool dark, bool wait = true)
    {
        var page = new AttendancePage(store, new Morning(), new CurrentUser(role == Role.Teacher ? 81 : 1, "Test user", role));
        var window = ShellCheck.Open(themes, role, 1366, 720, dark, at => at == PageId.Home ? page : null);

        if (wait)
        {
            SettingsCheck.Until(() => SettingsCheck.Words(page).Contains("Asha Verma"));
        }

        Settle(window);
        return (window, page, store);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private sealed class Morning : IClock
    {
        public DateTimeOffset UtcNow => new(new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Local));

        public DateOnly Today => new(2026, 12, 24);
    }

    /// <summary>One section of three students in memory.</summary>
    private sealed class Store : IAttendanceStore
    {
        public int Saves { get; private set; }

        public string? Holiday { get; init; }

        public List<AttendanceStatus> Marks { get; private set; } = [AttendanceStatus.Present, AttendanceStatus.Present, AttendanceStatus.Present];

        public Result<AttendanceDayRules> Rules()
        {
            var day = new DateOnly(2026, 12, 24);
            var holidays = Holiday is null ? [] : new[] { new HolidayRange(Holiday, day, day, true, true) };

            return Result.Success(new AttendanceDayRules(new SchoolCalendar([7], holidays), 7));
        }

        public Result<IReadOnlyList<long>> NotMarked(DateOnly today, long? teacherId) =>
            Result.Success<IReadOnlyList<long>>(Saves > 0 ? [] : [31]);

        public Result<IReadOnlyList<AttendanceSection>> Sections(long? teacherId) =>
            Result.Success<IReadOnlyList<AttendanceSection>>([new AttendanceSection(31, "Class 8 A")]);

        public Result<AttendanceSheet> Read(long sectionId, DateOnly date, long? teacherId) => Result.Success(new AttendanceSheet(
            sectionId, "Class 8 A", date, Saves > 0, Saves + 1,
            [
                new AttendanceStudent(1, "Asha Verma", 1, Marks[0]),
                new AttendanceStudent(2, "Bina Rao", 2, Marks[1]),
                new AttendanceStudent(3, "Chetan Das", 3, Marks[2]),
            ]));

        public Result Save(
            long sectionId, DateOnly date, long version, IReadOnlyList<AttendanceMark> marks, string? reason, long? teacherId, CurrentUser user)
        {
            Thread.Sleep(150);
            Saves++;
            Marks = [.. marks.OrderBy(one => one.EnrolmentId).Select(one => one.Status)];
            return Result.Success();
        }
    }
}
