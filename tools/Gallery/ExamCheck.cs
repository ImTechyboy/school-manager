using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Screens.UI30_ExamSetup;
using SchoolManager.Desktop.Screens.UI42_Settings;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-061: UI-30 exam setup and the grades section of Settings. Writes 4 pictures.</summary>
internal static class ExamCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(SetupLook(themes, theme, folder));
            problems.AddRange(GradesLook(themes, theme, folder));
        }

        problems.AddRange(SetupChanges(themes));
        problems.AddRange(GradesChanges(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> SetupLook(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"exams-{theme}";
        var (window, page, _) = OpenSetup(themes, new Store(), theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Exams", "Class, share and subjects", "Shares of each class", "Class 8 shares total 90%. They must total 100% before results are finalised." })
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

    private static IEnumerable<string> GradesLook(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"settings-grades-{theme}";
        var (window, section) = OpenGrades(themes, new Store(), theme == AppTheme.Dark);
        var typed = section.Typed;

        if (typed.Count != 8 || typed[0].Grade != "A1" || typed[0].From != "91" || typed[7].Grade != "E" || typed[7].From != "0")
        {
            yield return $"{name}: the starter grades are not shown";
        }

        foreach (var problem in GalleryCheck.Cut(section))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // One press adds one exam, a class is saved once with its share, and a refusal is shown with its reason.
    private static IEnumerable<string> SetupChanges(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = OpenSetup(themes, store, false);
        var name = Named<TextBox>(page, "ExamName");
        name.Text = "Unit test";
        var add = Named<Button>(page, "AddExam");
        ShellCheck.Click(add);
        ShellCheck.Click(add);
        SettingsCheck.Until(() => page.IsEnabled && store.Added > 0);
        Settle(window);

        if (store.Added != 1)
        {
            yield return $"Exam setup: pressing Add twice added {store.Added} exams";
        }

        Named<TextBox>(page, "ExamShare").Text = "10";
        ShellCheck.Click(Named<Button>(page, "SaveExamClass"));
        ShellCheck.Click(Named<Button>(page, "SaveExamClass"));
        SettingsCheck.Until(() => page.IsEnabled && store.ClassSaves > 0);
        Settle(window);

        if (store.ClassSaves != 1 || store.LastShare != 10 || page.Problem != ExamSetupPage.Saved)
        {
            yield return $"Exam setup: saving a class saved {store.ClassSaves} times with share {store.LastShare}, and says \"{page.Problem}\"";
        }

        // A refusal comes with its reason, and the page keeps what was typed.
        store.Refuse = "Class 8 shares would total 130%. They cannot be above 100%.";
        Named<TextBox>(page, "ExamShare").Text = "60";
        ShellCheck.Click(Named<Button>(page, "SaveExamClass"));
        SettingsCheck.Until(() => page.IsEnabled && page.Problem == store.Refuse);

        if (!page.IsEnabled)
        {
            yield return "Exam setup: the page stays locked after a refusal";
        }

        window.Close();
        var failing = new Store { ReadFails = true };
        (window, page, _) = OpenSetup(themes, failing, false, wait: false);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        window.Close();
    }

    private static IEnumerable<string> GradesChanges(ThemeService themes)
    {
        var store = new Store();
        var (window, section) = OpenGrades(themes, store, false);
        var from = Named<TextBox>(section, "GradeFrom7");
        from.Text = "abc";
        _ = section.SaveAsync();
        SettingsCheck.Until(() => section.Problem.Length > 0);

        if (section.Problem != GradesSection.BadNumber)
        {
            yield return $"Grades: a wrong number says \"{section.Problem}\"";
        }

        from.Text = "33.5";
        Named<TextBox>(section, "GradeFrom8").Text = "0";
        _ = section.SaveAsync();
        SettingsCheck.Until(() => store.GradeSaves > 0 && section.Message == SettingsSection.Saved);

        if (store.Grades.Single(one => one.Grade == "D").MinimumX100 != 3350)
        {
            yield return "Grades: the saved percentage is not the one typed";
        }

        window.Close();
    }

    private static (Window Window, ExamSetupPage Page, Store Store) OpenSetup(ThemeService themes, Store store, bool dark, bool wait = true)
    {
        var page = new ExamSetupPage(store, new CurrentUser(1, "Test user", Role.Principal));
        var window = ShellCheck.Open(themes, Role.Principal, 1366, 720, dark, at => at == PageId.Home ? page : null);

        if (wait)
        {
            SettingsCheck.Until(() => page.IsReady);
        }

        Settle(window);
        return (window, page, store);
    }

    private static (Window Window, GradesSection Section) OpenGrades(ThemeService themes, Store store, bool dark)
    {
        var section = new GradesSection(store, new CurrentUser(1, "Test user", Role.Principal));
        var window = ShellCheck.Open(themes, Role.Principal, 1366, 720, dark, at => at == PageId.Home ? section : null);
        SettingsCheck.Until(() => section.IsReady);
        Settle(window);
        return (window, section);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    /// <summary>One class with two main subjects and two exams in memory.</summary>
    private sealed class Store : IExamStore
    {
        private readonly List<ExamRow> _exams =
        [
            new(1, "Half-yearly", 1, [new(11, 8, null, "Class 8", 40, 1, false, [new(1, "Maths", 8000, 3300, null)])]),
            new(2, "Final", 1, [new(12, 8, null, "Class 8", 50, 1, false, [new(1, "Maths", 10000, 3300, null)])]),
        ];

        public int Added { get; private set; }

        public int ClassSaves { get; private set; }

        public int LastShare { get; private set; }

        public int GradeSaves { get; private set; }

        public bool ReadFails { get; init; }

        public string? Refuse { get; set; }

        public IReadOnlyList<GradeBand> Grades { get; private set; } = GradeScale.Starter;

        public Result<ExamSetup> Read() => ReadFails
            ? Result.Failure<ExamSetup>(new AppError(AppErrorKind.Rule, "The exams could not be read."))
            : Result.Success(new ExamSetup(
                "2026-27",
                _exams,
                [new ExamClassChoice(8, null, "Class 8", [new(1, "Maths"), new(2, "Science")])],
                [new ClassShare(8, null, "Class 8", _exams.SelectMany(one => one.Classes).Sum(one => one.Share))]));

        public Result AddExam(string name, CurrentUser user)
        {
            Thread.Sleep(150);
            Added++;
            _exams.Add(new ExamRow(10 + Added, name, 1, []));
            return Result.Success();
        }

        public Result RenameExam(long id, long version, string name, CurrentUser user) => Result.Success();

        public Result RemoveExam(long id, long version, CurrentUser user) => Result.Success();

        public Result SaveClass(SaveExamClass change, CurrentUser user)
        {
            Thread.Sleep(150);

            if (Refuse is not null)
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, Refuse));
            }

            ClassSaves++;
            LastShare = change.Share;
            return Result.Success();
        }

        public Result RemoveClass(long id, long version, CurrentUser user) => Result.Success();

        public Result<ClassShare> ShareOf(long classLevelId, long? streamId) => Result.Success(new ClassShare(8, null, "Class 8", 90));

        public Result<IReadOnlyList<GradeBand>> ReadGrades() => Result.Success(Grades);

        public Result SaveGrades(IReadOnlyList<GradeBand> bands, CurrentUser user)
        {
            GradeSaves++;
            Grades = bands;
            return Result.Success();
        }
    }
}
