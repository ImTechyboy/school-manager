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
        problems.AddRange(Changing(themes));
        problems.AddRange(LongClass(themes, folder));
        problems.AddRange(HalfWidth(themes));
        problems.AddRange(StaffAttendanceCheck.BothTabs(themes));
        problems.AddRange(TeacherCards(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"attendance-{theme}";
        var (window, page, _) = Open(themes, new Store(), Role.Principal, theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Mark attendance", "Asha Verma", "Bina Rao", "Chetan Das" })
        {
            if (!words.Contains(word))
            {
                yield return $"{name}: the page does not show \"{word}\"";
            }
        }

        if (page.Status != "3 present, 0 absent")
        {
            yield return $"{name}: the footer says \"{page.Status}\"";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // P, A, L, H and V mark the student and go to the next one, Up and Down only move. Nothing is saved until Save, and a
    // second press saves once. Nothing can be marked while it saves.
    private static IEnumerable<string> Keyboard(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var first = Named<ListBox>(page, "Mark1");
        var second = Named<ListBox>(page, "Mark2");
        var third = Named<ListBox>(page, "Mark3");

        if (!IsFocusIn(window, first))
        {
            yield return "Keyboard: the keyboard is not on the first student when the page opens";
        }

        ShellCheck.Press(first, Key.A);
        ShellCheck.Press(second, Key.H);
        Settle(window);

        if (first.SelectedIndex != 1 || second.SelectedIndex != 3)
        {
            yield return $"Keyboard: A and H marked {first.SelectedIndex} and {second.SelectedIndex}, not 1 and 3";
        }

        if (page.Status != "1 present, 1 absent, 1 half day")
        {
            yield return $"Keyboard: the footer says \"{page.Status}\"";
        }

        if (!IsFocusIn(window, third))
        {
            yield return "Keyboard: the keyboard did not go on to the third student after the second was marked";
        }

        // Up and Down move and change nothing, also on the last student (BUG-292).
        ShellCheck.Press(third, Key.Up);
        Settle(window);

        if (!IsFocusIn(window, second) || second.SelectedIndex != 3)
        {
            yield return "Keyboard: Up did not move to the student above, or changed a mark";
        }

        ShellCheck.Press(second, Key.Down);
        ShellCheck.Press(third, Key.Down);
        ShellCheck.Press(third, Key.P);
        Settle(window);

        if (!IsFocusIn(window, third) || third.SelectedIndex != 0)
        {
            yield return "Keyboard: on the last student the keyboard moved away or the mark changed wrongly";
        }

        if (!page.HasUnsavedWork || store.Saves != 0)
        {
            yield return "Keyboard: marks were saved before Save was pressed, or not counted as unsaved";
        }

        var save = page.MainButton!;
        ShellCheck.Click(save);
        ShellCheck.Click(save);

        if (third.IsEnabled)
        {
            yield return "Keyboard: a student can still be marked while the page saves";
        }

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

    // A holiday and a day too old for a teacher show why, nothing can be saved, and an empty Day box asks for a day.
    private static IEnumerable<string> Closed(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store { Holiday = "Founders Day" }, Role.Principal, false, wait: false);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (page.Problem != "Today is a holiday: Founders Day.")
        {
            yield return $"Closed: a holiday says \"{page.Problem}\"";
        }

        if (page.MainButton!.IsEnabled)
        {
            yield return "Closed: Save is offered on a holiday";
        }

        window.Close();
        (window, page, _) = Open(themes, new Store(), Role.Teacher, false);
        Named<DatePicker>(page, "AttendanceDay").SelectedDate = new DateTime(2026, 12, 16);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (page.Problem != "This date is more than 7 days old. Ask the principal." || page.MainButton!.IsEnabled)
        {
            yield return $"Closed: a teacher on an old day sees \"{page.Problem}\"";
        }

        window.Close();
        (window, page, _) = Open(themes, new Store(), Role.Principal, false);
        Named<DatePicker>(page, "AttendanceDay").SelectedDate = null;
        SettingsCheck.Until(() => page.Problem == AttendancePage.NoDay);

        if (page.MainButton!.IsEnabled)
        {
            yield return "Closed: Save is on while the Day box is empty";
        }

        window.Close();
    }

    // The class or the day cannot be changed away from marks that are not saved without asking, and the answer of a slow
    // day that comes late is not shown (BUG-286, BUG-288).
    private static IEnumerable<string> Changing(ThemeService themes)
    {
        var store = new Store { SlowDay = new DateOnly(2026, 12, 22) };
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var day = Named<DatePicker>(page, "AttendanceDay");
        var asked = 0;
        var stay = true;
        page.AskToLeave = () =>
        {
            asked++;
            return !stay;
        };
        ShellCheck.Press(Named<ListBox>(page, "Mark1"), Key.A);
        day.SelectedDate = new DateTime(2026, 12, 23);
        Settle(window);

        if (asked != 1 || day.SelectedDate != new DateTime(2026, 12, 24) || Named<ListBox>(page, "Mark1").SelectedIndex != 1)
        {
            yield return $"Changing: a day chosen over unsaved marks asked {asked} times and left the day {day.SelectedDate}";
        }

        stay = false;

        // 22 Dec answers late. 23 Dec is chosen before it is there, and its marks are saved on 23 Dec.
        day.SelectedDate = new DateTime(2026, 12, 22);
        day.SelectedDate = new DateTime(2026, 12, 23);
        SettingsCheck.Until(() => store.ReadsOf(new DateOnly(2026, 12, 22)) > 0);

        // The late answer of 22 Dec has really come, and the page has dealt with it, before the marks are typed.
        SettingsCheck.Until(() => store.AnsweredOf(new DateOnly(2026, 12, 22)) > 0);
        Settle(window);
        Settle(window);
        ShellCheck.Press(Named<ListBox>(page, "Mark1"), Key.A);
        ShellCheck.Click(page.MainButton!);

        // Saved in the store is not saved on the page: closing the window before the page says Saved asks "Leave without saving?".
        SettingsCheck.Until(() => store.Saves > 0 && page.Problem == AttendancePage.Saved);

        if (store.LastDay != new DateOnly(2026, 12, 23))
        {
            yield return $"Changing: the marks were saved for {store.LastDay}, not for the day on the screen";
        }

        window.Close();
        var failing = new Store { Unreadable = true };
        (window, page, _) = Open(themes, failing, Role.Principal, false, wait: false);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        var retry = Named<Button>(page, "RetryAttendance");

        if (retry.Visibility != Visibility.Visible)
        {
            yield return "Changing: there is no Try again when the classes cannot be read";
        }

        failing.Unreadable = false;
        ShellCheck.Click(retry);
        SettingsCheck.Until(() => SettingsCheck.Words(page).Contains("Asha Verma"));
        window.Close();
    }

    // A class of 42 at 1080 x 560: after Save, "Saved." and the failure with its Reload stay in view (BUG-334), and Try again
    // opens the class that was chosen (BUG-338). The same at 683 and 546 wide, the windows of half a screen, where the page scrolls
    // sideways and the words and the Reload button must still be in view (BUG-714).
    private static IEnumerable<string> LongClass(ThemeService themes, string folder)
    {
        foreach (var width in new[] { 1080, 683, 546 })
        {
            foreach (var problem in LongClass(themes, width, folder))
            {
                yield return problem;
            }
        }
    }

    private static IEnumerable<string> LongClass(ThemeService themes, int width, string folder)
    {
        var store = new Store { Count = 42 };
        var (window, page, _) = Open(themes, store, Role.Principal, false, height: 560, width: width);
        var last = Named<ListBox>(page, "Mark42");
        ShellCheck.Press(last, Key.A);
        ShellCheck.Click(page.MainButton!);
        SettingsCheck.Until(() => page.Problem == AttendancePage.Saved);
        Settle(window);
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        var message = GalleryCheck.Elements(page).OfType<MessageBar>().First();

        // Issue 242: the roll number, the name and the five buttons of every student are in view together, and a long name wraps.
        scroll.ScrollToLeftEnd();
        window.UpdateLayout();

        foreach (var number in Enumerable.Range(1, 42))
        {
            foreach (var part in new FrameworkElement[] { Named<TextBlock>(page, $"Roll{number}"), Named<TextBlock>(page, $"Name{number}"), Named<ListBox>(page, $"Mark{number}") })
            {
                var left = part.TranslatePoint(new Point(0, 0), scroll).X;

                if (left < 0 || left + part.ActualWidth > scroll.ViewportWidth + 0.5)
                {
                    yield return $"LongClass {width}: {part.Name} is not in view with the rest of its row ({left:0} to {left + part.ActualWidth:0} of {scroll.ViewportWidth:0})";
                    break;
                }
            }
        }

        // BUG-727: with the buttons under the name, they are nearer to their own name than to the next one.
        if (width < 1080)
        {
            foreach (var number in Enumerable.Range(1, 41))
            {
                var name = Named<TextBlock>(page, $"Name{number}");
                var buttons = Named<ListBox>(page, $"Mark{number}");
                var next = Named<TextBlock>(page, $"Name{number + 1}");
                var own = buttons.TranslatePoint(default, page).Y - name.TranslatePoint(new Point(0, name.ActualHeight), page).Y;
                var after = next.TranslatePoint(default, page).Y - buttons.TranslatePoint(new Point(0, buttons.ActualHeight), page).Y;

                if (after < own + 8)
                {
                    yield return $"LongClass {width}: the buttons of student {number} are {own:0} from their name and {after:0} from the next name";
                    break;
                }
            }
        }

        var longName = Named<TextBlock>(page, "Name7");

        if (width < 1080 && (longName.ActualHeight < longName.FontSize * 2 || longName.TextTrimming != TextTrimming.None))
        {
            yield return $"LongClass {width}: a long name does not wrap onto a second line";
        }

        if (!StartsInView(scroll, message))
        {
            yield return $"LongClass {width}: \"Saved.\" is out of sight after saving 42 students";
        }

        // A picture of the middle of the class at 683 and at 546 wide, for the Product Owner to judge (BUG-727).
        if (width < 1080)
        {
            Named<TextBlock>(page, "Name21").BringIntoView();
            window.UpdateLayout();
            GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"attendance-class-of-42-{width}.png"));
        }

        // BUG-731: with the keyboard up the class, the roll number, the name and all five buttons of the chosen student are in view.
        if (width < 1080)
        {
            var inner = GalleryCheck.Elements(page).OfType<ScrollViewer>().First(one => one.Content == Named<StackPanel>(page, "AttendanceRows"));
            ShellCheck.Press(Named<ListBox>(page, "Mark21"), Key.Up);
            window.UpdateLayout();

            for (var at = 20; at > 5; at--)
            {
                var parts = new FrameworkElement[] { Named<TextBlock>(page, $"Roll{at}"), Named<TextBlock>(page, $"Name{at}"), Named<ListBox>(page, $"Mark{at}") };

                if (!IsFocusIn(window, Named<ListBox>(page, $"Mark{at}")))
                {
                    yield return $"LongClass {width}: the keyboard is not on student {at} after moving up";
                    break;
                }

                if (parts.Any(part => part.TranslatePoint(default, inner).Y < -0.5
                    || part.TranslatePoint(new Point(0, part.ActualHeight), inner).Y > inner.ViewportHeight + 0.5
                    || part.TranslatePoint(default, scroll).X < -0.5
                    || part.TranslatePoint(new Point(part.ActualWidth, 0), scroll).X > scroll.ViewportWidth + 0.5))
                {
                    yield return $"LongClass {width}: with the keyboard on student {at} the roll number, the name and the buttons are not all in view";
                    break;
                }

                ShellCheck.Press(Named<ListBox>(page, $"Mark{at}"), Key.Up);
                window.UpdateLayout();
            }
        }

        window.Close();
        var conflict = new Store { Count = 42, Conflict = true };
        (window, page, _) = Open(themes, conflict, Role.Principal, false, height: 560, width: width);
        ShellCheck.Press(Named<ListBox>(page, "Mark42"), Key.A);
        ShellCheck.Click(page.MainButton!);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);
        scroll = (ScrollViewer)window.FindName("PageScroll");

        if (!Within(scroll, Named<Button>(page, "ReloadAttendance")) || !StartsInView(scroll, GalleryCheck.Elements(page).OfType<MessageBar>().First()))
        {
            yield return $"LongClass {width}: the failure and its Reload button are out of sight";
        }

        // The marks are dropped, so closing the window does not stop to ask.
        page.AskToLeave = () => true;
        ShellCheck.Click(Named<Button>(page, "ReloadAttendance"));
        SettingsCheck.Until(() => !page.HasUnsavedWork);
        Settle(window);

        if (!IsFocusIn(window, Named<ListBox>(page, "Mark1")))
        {
            yield return $"LongClass {width}: after Reload the keyboard is not on the first student";
        }

        window.Close();
    }

    // A bar is as wide as the page, which in a window of half a screen is wider than the window: its words, at its left end, are in view.
    private static bool StartsInView(ScrollViewer scroll, FrameworkElement part)
    {
        var top = part.TranslatePoint(new Point(0, 0), scroll);
        var corner = part.TranslatePoint(new Point(part.ActualWidth, part.ActualHeight), scroll);
        return top.Y >= 0 && corner.Y <= scroll.ActualHeight && top.X >= 0 && top.X < scroll.ActualWidth - 40
            && (part.ActualWidth <= scroll.ActualWidth || top.X <= 16.5);
    }

    private static bool Within(ScrollViewer scroll, FrameworkElement part)
    {
        var top = part.TranslatePoint(new Point(0, 0), scroll);
        var corner = part.TranslatePoint(new Point(part.ActualWidth, part.ActualHeight), scroll);
        return top.Y >= 0 && corner.Y <= scroll.ActualHeight && top.X >= 0 && corner.X <= scroll.ActualWidth;
    }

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


    // Issue 253 (DEC-155): the student tab in a window of half a screen and in the smallest one. No sideways scroll bar, nothing past the
    // right edge, nothing cut, no dots, no word broken over two lines. In a wide window (1366) it looks as before: the class and the day
    // on one row, and the five buttons of a student beside the name.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1366, 720)))
        {
            var (window, page, _) = Open(themes, new Store { Count = 12 }, Role.Principal, false, height: height, width: width);
            var where = $"Mark attendance, at {width} wide";

            foreach (var problem in HalfWidthProbe.Problems(window, page, where))
            {
                yield return problem;
            }

            foreach (var problem in StaffCheck.BrokenWords(page, where))
            {
                yield return problem;
            }

            if (width == 1366)
            {
                var section = Named<ComboBox>(page, "AttendanceSection");
                var day = Named<DatePicker>(page, "AttendanceDay");

                if (Math.Abs(section.TranslatePoint(default, page).Y - day.TranslatePoint(default, page).Y) > 2)
                {
                    yield return $"{where}: the class and the day are not on one row, as before";
                }

                var name = Named<TextBlock>(page, "Name1");
                var buttons = Named<ListBox>(page, "Mark1");

                if (buttons.TranslatePoint(default, page).Y > name.TranslatePoint(default, page).Y + name.ActualHeight)
                {
                    yield return $"{where}: the buttons of a student are not beside the name, as before";
                }
            }

            window.Close();
        }
    }

    private static (SchoolManager.Desktop.Shell.ShellWindow Window, AttendancePage Page, Store Store) Open(
        ThemeService themes, Store store, Role role, bool dark, bool wait = true, int height = 720, int? width = null)
    {
        var page = new AttendancePage(store, new Morning(), new CurrentUser(role == Role.Teacher ? 81 : 1, "Test user", role));
        var window = ShellCheck.Open(themes, role, width ?? (height == 720 ? 1366 : 1080), height, dark, at => at == PageId.Home ? page : null);

        if (wait)
        {
            SettingsCheck.Until(() => SettingsCheck.Words(page).Contains(store.Count == 3 ? "Asha Verma" : "Student 1"));
        }

        Settle(window);
        return (window, page, store);
    }

    /// <summary>The Students tab with 12 students, for the page that holds both tabs (BUG-795).</summary>
    internal static AttendancePage TwelveStudents(Role role = Role.Principal) =>
        new(new Store { Count = 12 }, new Morning(), new CurrentUser(role == Role.Teacher ? 81 : 1, "Test user", role));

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
        // Read on a background thread, and asked on the thread of the screen.
        private readonly System.Collections.Concurrent.ConcurrentDictionary<DateOnly, int> _reads = [];
        private readonly System.Collections.Concurrent.ConcurrentDictionary<DateOnly, int> _answered = [];

        public int Saves { get; private set; }

        public DateOnly LastDay { get; private set; }

        public DateOnly? SlowDay { get; init; }

        public bool Unreadable { get; set; }

        public int ReadsOf(DateOnly day) => _reads.GetValueOrDefault(day);

        /// <summary>How many reads of the day have finished and given their sheet back.</summary>
        public int AnsweredOf(DateOnly day) => _answered.GetValueOrDefault(day);

        public string? Holiday { get; init; }

        public int Count { get; init; } = 3;

        public bool Conflict { get; init; }

        public List<AttendanceStatus> Marks { get; private set; } = [];

        public Result<AttendanceDayRules> Rules()
        {
            var day = new DateOnly(2026, 12, 24);
            var holidays = Holiday is null ? [] : new[] { new HolidayRange(Holiday, day, day, true, true) };

            return Result.Success(new AttendanceDayRules(new SchoolCalendar([7], holidays), 7));
        }

        public Result<IReadOnlyList<long>> NotMarked(DateOnly today, long? teacherId) =>
            Result.Success<IReadOnlyList<long>>(Saves > 0 ? [] : [31]);

        public Result<AttendanceCounts> Counts(DateOnly day) => Result.Success(new AttendanceCounts(0, 0));

        public Result<IReadOnlyList<AbsentStudent>> Absent(DateOnly day) => Result.Success<IReadOnlyList<AbsentStudent>>([]);

        public Result<IReadOnlyList<AttendanceSection>> Sections(long? teacherId) => Unreadable
            ? Result.Failure<IReadOnlyList<AttendanceSection>>(new AppError(AppErrorKind.Rule, "The classes could not be read."))
            : Result.Success<IReadOnlyList<AttendanceSection>>([new AttendanceSection(31, "Class 8 A")]);

        public Result<AttendanceSheet> Read(long sectionId, DateOnly date, long? teacherId)
        {
            _reads.AddOrUpdate(date, 1, (_, was) => was + 1);

            if (date == SlowDay)
            {
                Thread.Sleep(700);
            }

            var sheet = Sheet(sectionId, date);
            _answered.AddOrUpdate(date, 1, (_, was) => was + 1);
            return Result.Success(sheet);
        }

        private AttendanceSheet Sheet(long sectionId, DateOnly date) => new(
            sectionId, "Class 8 A", date, Saves > 0, Saves + 1,
            [.. Enumerable.Range(1, Count).Select(one => new AttendanceStudent(
                one,
                Count == 3 ? new[] { "Asha Verma", "Bina Rao", "Chetan Das" }[one - 1]
                    : one == 7 ? "Venkata Subramanian Raghunathan Iyer-Kulkarni" : $"Student {one}",
                one,
                one <= Marks.Count ? Marks[one - 1] : AttendanceStatus.Present))]);

        public Result Save(
            long sectionId, DateOnly date, long version, IReadOnlyList<AttendanceMark> marks, string? reason, long? teacherId, CurrentUser user)
        {
            Thread.Sleep(150);
            Saves++;
            LastDay = date;
            Marks = [.. marks.OrderBy(one => one.EnrolmentId).Select(one => one.Status)];

            if (Conflict)
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, SchoolManager.Application.SchoolSettings.ConcurrentChange.Message));
            }

            return Result.Success();
        }
    }
}
