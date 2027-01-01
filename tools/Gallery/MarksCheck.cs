using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI31_Marks;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-062: UI-31, enter marks, by keyboard, for a principal and a teacher. Writes 2 pictures.</summary>
internal static class MarksCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Keyboard(themes));
        problems.AddRange(Steps(themes));
        problems.AddRange(Teacher(themes));
        problems.AddRange(Others(themes));
        problems.AddRange(LongClass(themes));
        problems.AddRange(WantedClass(themes));
        problems.AddRange(HalfWidth(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"marks-{theme}";
        var (window, page, _) = Open(themes, new Store(), Role.Principal, theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Enter marks", "Asha Verma", "Bina Rao", "Chetan Das", NotEntered })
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

    private const string NotEntered = MarksPage.NotEntered;

    // Enter saves the line and moves down. A mark above the maximum is refused with its words, keeps what was typed, and the
    // keyboard goes back to the box. Another choice over a refused line asks first.
    private static IEnumerable<string> Keyboard(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var first = Named<TextBox>(page, "Marks1");
        var second = Named<TextBox>(page, "Marks2");

        if (!IsFocusIn(window, first))
        {
            yield return "Keyboard: the keyboard is not on the first line when the page opens";
        }

        first.Text = "79.25";
        ShellCheck.Press(first, Key.Enter);
        SettingsCheck.Until(() => store.Saved.ContainsKey(1) && page.Status.StartsWith("Saved ", StringComparison.Ordinal));
        Settle(window);

        if (store.Saved[1].MarksX100 != 7925 || !IsFocusIn(window, second))
        {
            yield return "Keyboard: Enter did not save 79.25 and move to the next line";
        }

        second.Text = "80.5";
        ShellCheck.Press(second, Key.Enter);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);

        if (page.Problem != "Bina Rao: The maximum is 80." || second.Text != "80.5" || store.Saved.ContainsKey(2))
        {
            yield return $"Keyboard: a mark above the maximum says \"{page.Problem}\" or the typed text was lost";
        }

        var asked = 0;
        page.AskToLeave = () =>
        {
            asked++;
            return false;
        };
        var section = Named<ComboBox>(page, "MarksSubject");
        var was = section.SelectedIndex;
        section.SelectedIndex = was == 0 ? 1 : 0;
        Settle(window);

        if (asked != 1 || section.SelectedIndex != was || !page.HasUnsavedWork)
        {
            yield return $"Keyboard: another subject over a refused line asked {asked} times and left the choice on {section.SelectedIndex}";
        }

        // Absent has no marks. Typing marks into it makes it a marks line again.
        page.AskToLeave = () => true;
        second.Text = "60";
        ShellCheck.Press(second, Key.Enter);
        // The store has the mark before the page has heard of it: the old refusal is still on the page until the save is finished.
        SettingsCheck.Until(() => store.Saved.ContainsKey(2) && page.Problem.Length == 0);
        Settle(window);

        if (store.Saved[2].MarksX100 != 6000 || page.Problem.Length > 0)
        {
            yield return "Keyboard: the corrected mark was not saved";
        }

        // The principal gives grace marks with a reason, and medical papers.
        var third = Named<TextBox>(page, "Marks3");
        third.Text = "70";
        Named<TextBox>(page, "Grace3").Text = "2";
        ShellCheck.Press(Named<TextBox>(page, "Grace3"), Key.Enter);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (!page.Problem.EndsWith(SaveMarkAction.NeedsReason, StringComparison.Ordinal))
        {
            yield return $"Keyboard: grace marks without a reason say \"{page.Problem}\"";
        }

        Named<TextBox>(page, "GraceReason3").Text = "Rain on the day";
        ShellCheck.Press(Named<TextBox>(page, "GraceReason3"), Key.Enter);
        SettingsCheck.Until(() => store.Saved.ContainsKey(3) && page.Problem.Length == 0);

        if (store.Saved[3].GraceX100 != 200 || store.Saved[3].GraceReason != "Rain on the day")
        {
            yield return "Keyboard: the grace marks and their reason were not saved";
        }

        // An activity grade is saved when the line is left, not as it is chosen, and a remark as the line is left.
        Named<ComboBox>(page, "MarksSubject").SelectedIndex = 2;
        SettingsCheck.Until(() => GalleryCheck.Elements(page).OfType<ComboBox>().Any(one => one.Name == "Grade1"));
        Settle(window);
        var grade = Named<ComboBox>(page, "Grade1");
        grade.Focus();
        Settle(window);
        grade.SelectedIndex = 1;
        Settle(window);

        if (store.Grades.ContainsKey(1))
        {
            yield return "Keyboard: the activity grade was saved as it was chosen, before the line was left";
        }

        // Opening the grade list again is not leaving the line either.
        grade.IsDropDownOpen = true;
        Settle(window);
        (grade.ItemContainerGenerator.ContainerFromIndex(0) as ComboBoxItem)?.Focus();
        Settle(window);
        Thread.Sleep(250);
        Settle(window);

        if (store.Grades.ContainsKey(1))
        {
            yield return "Keyboard: opening the grade list saved the line";
        }

        grade.IsDropDownOpen = false;
        Named<ComboBox>(page, "Grade2").Focus();
        SettingsCheck.Until(() => store.Grades.ContainsKey(1));

        if (store.Grades[1] != "A1")
        {
            yield return "Keyboard: the activity grade was not saved when the line was left";
        }

        Named<ComboBox>(page, "MarksSubject").SelectedIndex = 3;
        SettingsCheck.Until(() => GalleryCheck.Elements(page).OfType<TextBox>().Any(one => one.Name == "Remark1"));
        Settle(window);
        var remark = Named<TextBox>(page, "Remark1");
        remark.Text = "Works hard";
        ShellCheck.Press(remark, Key.Enter);
        SettingsCheck.Until(() => store.Remarks.ContainsKey(1));

        if (store.Remarks[1] != "Works hard")
        {
            yield return "Keyboard: the remark was not saved";
        }

        window.Close();
    }

    // BUG-353: going down the status list one step at a time saves nothing and keeps the marks, and the wheel over a closed list
    // does not change it.
    private static IEnumerable<string> Steps(ThemeService themes)
    {
        var store = new Store();
        store.Saved[1] = new MarkEntry(MarkStatus.Scored, 6000);
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var status = Named<ComboBox>(page, "Status1");
        var marks = Named<TextBox>(page, "Marks1");
        marks.Focus();
        Settle(window);
        status.Focus();

        foreach (var step in new[] { 1, 2, 3 })
        {
            status.SelectedIndex = step;
            Settle(window);
            Thread.Sleep(150);
            Settle(window);

            if (store.Saved[1].Status != MarkStatus.Scored || store.Saved[1].MarksX100 != 6000 || marks.Text != "60")
            {
                yield return $"Steps: step {step} down the status list saved the line or emptied the marks (\"{marks.Text}\")";
            }
        }

        status.SelectedIndex = 0;
        var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
        status.RaiseEvent(wheel);
        Settle(window);

        if (status.SelectedIndex != 0 || !wheel.Handled)
        {
            yield return "Steps: the wheel over a closed status list changed it or was not passed to the page";
        }

        // Opening the list again, as with the mouse, moves the keyboard to a choice in the pop-up. That is not leaving the line.
        status.SelectedIndex = 1;
        status.IsDropDownOpen = true;
        Settle(window);
        Thread.Sleep(150);
        (status.ItemContainerGenerator.ContainerFromIndex(0) as ComboBoxItem)?.Focus();
        Settle(window);
        Thread.Sleep(250);
        Settle(window);

        if (store.Saved[1].Status != MarkStatus.Scored || marks.Text != "60")
        {
            yield return "Steps: opening the status list again saved the line or emptied the marks";
        }

        status.IsDropDownOpen = false;
        status.SelectedIndex = 0;
        Settle(window);

        // Absent is saved when the line is left, and then its marks box is empty.
        status.SelectedIndex = 1;
        Named<TextBox>(page, "Marks2").Focus();
        SettingsCheck.Until(() => store.Saved[1].Status == MarkStatus.Absent);
        Settle(window);

        if (marks.Text.Length > 0)
        {
            yield return "Steps: an Absent line still shows marks after it was saved";
        }

        window.Close();
    }

    // A teacher has no Medical or Retest and no grace boxes, and a line the principal set cannot be changed.
    private static IEnumerable<string> Teacher(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store { Locked3 = true }, Role.Teacher, false);
        var status = Named<ComboBox>(page, "Status1");

        if (status.Items.Count != 2 || GalleryCheck.Elements(page).OfType<TextBox>().Any(one => one.Name.StartsWith("Grace", StringComparison.Ordinal)))
        {
            yield return "Teacher: a teacher is offered Medical, Retest or grace marks";
        }

        if (Named<TextBox>(page, "Marks3").IsEnabled)
        {
            yield return "Teacher: a line the principal gave grace marks to can be changed";
        }

        window.Close();
    }

    // A finalised class cannot be entered. When the choices cannot be read there is a Try again that works.
    private static IEnumerable<string> Others(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store { Finalised = true }, Role.Principal, false);

        if (page.Problem != "The results of this class are finalised. They must be unlocked first." || Named<TextBox>(page, "Marks1").IsEnabled)
        {
            yield return $"Others: a finalised class says \"{page.Problem}\" and still takes marks";
        }

        window.Close();
        var failing = new Store { Unreadable = true };
        (window, page, _) = Open(themes, failing, Role.Principal, false, wait: false);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        var retry = Named<Button>(page, "RetryMarks");

        if (retry.Visibility != Visibility.Visible)
        {
            yield return "Others: there is no Try again when the exams cannot be read";
        }

        failing.Unreadable = false;
        ShellCheck.Click(retry);
        SettingsCheck.Until(() => SettingsCheck.Words(page).Contains("Asha Verma"));
        Settle(window);

        if (page.Problem.Length > 0)
        {
            yield return $"Others: the old message \"{page.Problem}\" stays after Try again";
        }

        window.Close();
    }

    // A class card of the teacher's Home opens its marks. A class with no exam says so instead of showing another class (BUG-449).
    private static IEnumerable<string> WantedClass(ThemeService themes)
    {
        var teacher = new CurrentUser(81, "Test user", Role.Teacher);
        var page = new MarksPage(new Store(), new Morning(), teacher) { WantedSection = 99 };
        var window = ShellCheck.Open(themes, Role.Teacher, 1366, 720, false, at => at == PageId.Home ? page : null);
        SettingsCheck.Until(() => page.IsReady);
        Settle(window);

        if (page.Problem != MarksPage.NoExamForClass)
        {
            yield return $"WantedClass: a class with no exam says \"{page.Problem}\" instead of \"{MarksPage.NoExamForClass}\"";
        }

        window.Close();

        var found = new MarksPage(new Store(), new Morning(), teacher) { WantedSection = 41 };
        window = ShellCheck.Open(themes, Role.Teacher, 1366, 720, false, at => at == PageId.Home ? found : null);
        SettingsCheck.Until(() => found.IsReady);
        Settle(window);

        if (found.Problem.Length > 0)
        {
            yield return $"WantedClass: a class with an exam says \"{found.Problem}\"";
        }

        window.Close();
    }

    // A class of 42 at 1080 x 560: the refusal stays in sight, and nothing is cut.
    private static IEnumerable<string> LongClass(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store { Count = 42 }, Role.Principal, false, height: 560);
        var last = Named<TextBox>(page, "Marks42");
        last.Text = "99";
        ShellCheck.Press(last, Key.Enter);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);
        var scroll = (ScrollViewer)window.FindName("PageScroll");
        var bar = GalleryCheck.Elements(page).OfType<MessageBar>().First();
        var top = bar.TranslatePoint(new Point(0, 0), scroll);
        var bottom = bar.TranslatePoint(new Point(bar.ActualWidth, bar.ActualHeight), scroll);

        if (top.Y < 0 || bottom.Y > scroll.ActualHeight)
        {
            yield return "LongClass: the refusal is out of sight after a mark on the last line of a class of 42";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"LongClass: {problem}";
        }

        last.Text = "50";
        ShellCheck.Press(last, Key.Enter);
        SettingsCheck.Until(() => page.Problem.Length == 0);
        window.Close();
    }

    // Issue 253 (DEC-155): every subject of the exam (marks, an activity, remarks), as the principal (grace marks) and as a teacher, in a
    // window of half a screen and in the smallest one. No sideways scroll bar, nothing past the right edge, nothing cut, no dots, and
    // no word broken over two lines.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var role in new[] { Role.Principal, Role.Teacher })
        {
            // The full window as well: a wide window looks as before, one row for each student with a gap of 4.
            foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1366, 720)))
            {
                var (window, page, _) = Open(themes, new Store { Count = 12 }, role, false, width: width, height: height);
                var subjects = Named<ComboBox>(page, "MarksSubject");

                for (var at = 0; at < subjects.Items.Count; at++)
                {
                    subjects.SelectedIndex = at;
                    SettingsCheck.Until(() => page.IsReady);
                    Settle(window);
                    Settle(window);
                    var where = $"Marks as {role}, {subjects.Items[at]}, at {width} wide";

                    foreach (var problem in HalfWidthProbe.Problems(window, page, where))
                    {
                        yield return problem;
                    }

                    foreach (var problem in StaffCheck.BrokenWords(page, where))
                    {
                        yield return problem;
                    }

                    // The word Grace stands right before its box, on the same row (BUG-820).
                    foreach (var word in GalleryCheck.Elements(page).OfType<TextBlock>().Where(one => one.IsVisible && one.Text == "Grace").Take(3))
                    {
                        var box = ((Panel)word.Parent).Children.OfType<TextBox>().FirstOrDefault();

                        if (box is null || Math.Abs(word.TranslatePoint(default, page).Y + word.ActualHeight / 2 - (box.TranslatePoint(default, page).Y + box.ActualHeight / 2)) > 4)
                        {
                            yield return $"{where}: the word Grace is not on the same row as its box";
                        }
                    }

                    // A line on two rows has a larger gap to the next student than a line on one row (BUG-822).
                    // A new row begins where a part starts at the same place as the one before it, or further left (BUG-824).
                    foreach (var line in GalleryCheck.Elements(page).OfType<WrapPanel>().Where(one => one.IsVisible && one.Children.Count > 2 && one.Children[0] is TextBlock))
                    {
                        var starts = line.Children.OfType<FrameworkElement>().Where(part => part.IsVisible).Select(part => part.TranslatePoint(default, line).X).ToList();
                        var twoRows = starts.Zip(starts.Skip(1)).Any(two => two.Second <= two.First);

                        if (twoRows && line.Margin.Bottom < 10)
                        {
                            yield return $"{where}: a student on two rows has only {line.Margin.Bottom:0} of gap to the next";
                        }

                        if (!twoRows && line.Margin.Bottom != 4)
                        {
                            yield return $"{where}: a student on one row has a gap of {line.Margin.Bottom:0} to the next, not 4 as before";
                        }
                    }
                }

                window.Close();
            }
        }
    }

    private static (SchoolManager.Desktop.Shell.ShellWindow Window, MarksPage Page, Store Store) Open(
        ThemeService themes, Store store, Role role, bool dark, bool wait = true, int height = 720, int width = 0)
    {
        var page = new MarksPage(store, new Morning(), new CurrentUser(role == Role.Teacher ? 81 : 1, "Test user", role));
        var window = ShellCheck.Open(themes, role, width > 0 ? width : height == 720 ? 1366 : 1080, height, dark, at => at == PageId.Home ? page : null);

        if (wait)
        {
            SettingsCheck.Until(() => page.IsReady);
        }

        Settle(window);
        return (window, page, store);
    }

    private static bool IsFocusIn(Window window, TextBox box) =>
        System.Windows.Input.FocusManager.GetFocusedElement(window) == box;

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    internal sealed class Morning : IClock
    {
        public DateTimeOffset UtcNow => new(new DateTime(2026, 12, 24, 10, 42, 0, DateTimeKind.Local));

        public DateOnly Today => new(2026, 12, 24);
    }

    /// <summary>One exam, one class with Maths (80), Hindi, an activity and remarks, and its students, in memory.</summary>
    internal sealed class Store : IMarksStore
    {
        public int Count { get; init; } = 3;

        public bool Finalised { get; init; }

        public bool Locked3 { get; init; }

        public bool Unreadable { get; set; }

        public System.Collections.Concurrent.ConcurrentDictionary<long, MarkEntry> Saved { get; } = [];

        public System.Collections.Concurrent.ConcurrentDictionary<long, string> Grades { get; } = [];

        public System.Collections.Concurrent.ConcurrentDictionary<long, string> Remarks { get; } = [];

        private string Name(long id) => Count == 3 ? new[] { "Asha Verma", "Bina Rao", "Chetan Das" }[id - 1] : $"Student {id}";

        public Result<MarkChoices> Choices(long? teacherUserId) => Unreadable
            ? Result.Failure<MarkChoices>(new AppError(AppErrorKind.Outside, "The exams could not be read. Please try again."))
            : Result.Success(new MarkChoices(
                [new MarkExam(1, "Half-yearly", [new MarkSection(
                    41, "Class 8 A",
                    [new MarkPaper(11, "Maths", 8000), new MarkPaper(12, "Hindi", 10000)],
                    [new MarkActivity(21, "Art")], true, Finalised)])],
                ["A1", "A2", "B1", "E"]));

        public Result<MarkSheet> ReadMarks(long examSubjectId, long sectionId, long? teacherUserId) => Result.Success(new MarkSheet(
            "Half-yearly", "Class 8 A", "Maths", 8000, Finalised,
            [.. Enumerable.Range(1, Count).Select(one => Saved.TryGetValue(one, out var entry)
                ? new MarkRow(one, one, Name(one), entry.Status, entry.MarksX100, entry.GraceX100, entry.GraceReason, 1)
                : Locked3 && one == 3 ? new MarkRow(one, one, Name(one), MarkStatus.Scored, 7000, 200, "Rain", 1)
                : new MarkRow(one, one, Name(one), MarkStatus.NotEntered, null, 0, null, 0))]));

        public Result<long> SaveMark(long examSubjectId, long sectionId, long enrolmentId, long version, MarkEntry entry, bool principal, long? teacherUserId, CurrentUser user)
        {
            Thread.Sleep(100);

            if (entry.MarksX100 > 8000)
            {
                return Result.Failure<long>(new AppError(AppErrorKind.Rule, SaveMarkAction.Maximum(8000)));
            }

            Saved[enrolmentId] = entry;
            return Result.Success(version + 1);
        }

        public Result<ActivitySheet> ReadActivities(long examId, long classSubjectId, long sectionId, long? teacherUserId) => Result.Success(new ActivitySheet(
            "Half-yearly", "Class 8 A", "Art", Finalised,
            [.. Enumerable.Range(1, Count).Select(one => new ActivityRow(one, one, Name(one), Grades.GetValueOrDefault(one), Grades.ContainsKey(one) ? 1 : 0))]));

        public Result<long> SaveActivityGrade(long examId, long classSubjectId, long sectionId, long enrolmentId, long version, string? grade, long? teacherUserId, CurrentUser user)
        {
            Grades[enrolmentId] = grade ?? string.Empty;
            return Result.Success(version + 1);
        }

        public Result<RemarkSheet> ReadRemarks(long examId, long sectionId, long? teacherUserId) => Result.Success(new RemarkSheet(
            "Half-yearly", "Class 8 A", Finalised,
            [.. Enumerable.Range(1, Count).Select(one => new RemarkRow(one, one, Name(one), Remarks.GetValueOrDefault(one), Remarks.ContainsKey(one) ? 1 : 0))]));

        public Result<long> SaveRemark(long examId, long sectionId, long enrolmentId, long version, string? remark, long? teacherUserId, CurrentUser user)
        {
            Remarks[enrolmentId] = remark ?? string.Empty;
            return Result.Success(version + 1);
        }
    }
}
