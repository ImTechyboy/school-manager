using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI32_Results;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-064: UI-32, results and moving up, for the principal and an admin. Writes 2 pictures.</summary>
internal static class ResultsCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Finalise(themes));
        problems.AddRange(Decisions(themes));
        problems.AddRange(Admin(themes));
        problems.AddRange(HalfWidth(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"results-{theme}";
        var (window, page, _) = Open(themes, new Store { Missing = true }, Role.Principal, theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Results and moving up", "Asha Verma", "Bina Rao", "66.00%", "Not ready to finalise:", "Maths in Half-yearly is not entered for Chetan Das." })
        {
            if (!words.Any(one => one.Contains(word, StringComparison.Ordinal)))
            {
                yield return $"{name}: the page does not show \"{word}\"";
            }
        }

        if (page.MainButton is not { IsEnabled: false } || page.MainButton.Content as string != "Finalise Class 8 A")
        {
            yield return $"{name}: the main button is not \"Finalise Class 8 A\" and off while a mark is missing";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // Ready: the button is on, finalising asks first, then the unlock panel comes and unlocking needs a reason.
    private static IEnumerable<string> Finalise(ThemeService themes)
    {
        var store = new Store { NoRemark = 2 };
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var asked = 0;
        var question = string.Empty;
        page.Confirmer = given =>
        {
            asked++;
            question = given;
            return asked > 1;
        };

        // Issue 247: students with no remark are said once, in the question, with the way on and the way back.
        if (!page.FinaliseQuestion.Contains("2 students have no remark for the report card", StringComparison.Ordinal)
            || !page.FinaliseQuestion.Contains("Keep open", StringComparison.Ordinal) || !page.FinaliseQuestion.Contains("Finalise to go on", StringComparison.Ordinal))
        {
            yield return $"Finalise: the question does not warn about the students with no remark: {page.FinaliseQuestion}";
        }

        if (page.MainButton is not { IsEnabled: true })
        {
            yield return "Finalise: the main button is off though nothing is missing";
        }

        page.MainButton?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Settle(window);

        if (store.Finalised)
        {
            yield return "Finalise: the results were finalised though the question was answered No";
        }

        if (asked != 1 || !question.Contains("2 students have no remark", StringComparison.Ordinal))
        {
            yield return $"Finalise: the question was not asked once with the warning: {asked}, {question}";
        }

        page.MainButton?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SettingsCheck.Until(() => store.Finalised && page.Status == "Finalised");
        Settle(window);

        var unlock = Named<StackPanel>(page, "UnlockPanel");

        if (!store.Finalised || unlock.Visibility != Visibility.Visible || page.MainButton is not { IsEnabled: false })
        {
            yield return "Finalise: after finalising the unlock panel is not shown or the main button is still on";
        }

        Named<Button>(page, "UnlockResults").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);

        if (page.Problem != UnlockResultsAction.NeedsReason || !store.Finalised)
        {
            yield return "Finalise: unlocking without a reason was not refused with its words";
        }

        Named<TextBox>(page, "UnlockReason").Text = "Marks were wrong";
        Named<Button>(page, "UnlockResults").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SettingsCheck.Until(() => !store.Finalised && page.Status == "Unlocked");
        Settle(window);

        if (store.Finalised || unlock.Visibility == Visibility.Visible)
        {
            yield return "Finalise: the results were not unlocked with a reason";
        }

        window.Close();
    }

    // A decision is saved only by its Save button, and one against the suggestion needs a reason.
    private static IEnumerable<string> Decisions(ThemeService themes)
    {
        var store = new Store();
        var (window, page, _) = Open(themes, store, Role.Principal, false);
        var decision = Named<ComboBox>(page, "Decision1");
        var save = Named<Button>(page, "SaveDecision1");

        if (save.IsEnabled || page.HasUnsavedWork)
        {
            yield return "Decisions: Save is on before anything is changed";
        }

        decision.SelectedItem = "Repeat";
        Settle(window);

        if (!save.IsEnabled || !page.HasUnsavedWork || store.Decisions.Count > 0)
        {
            yield return "Decisions: a changed choice was saved without the button, or Save stayed off";
        }

        // The class cannot be left over an unsaved decision without asking, and staying keeps it.
        var asks = 0;
        page.AskToLeave = () =>
        {
            asks++;
            return false;
        };
        var classes = Named<ComboBox>(page, "ResultsClass");

        if (classes.Items.Count > 1)
        {
            classes.SelectedIndex = 1;
            Settle(window);

            if (asks != 1 || classes.SelectedIndex != 0 || !ReferenceEquals(decision.SelectedItem, "Repeat"))
            {
                yield return "Decisions: leaving over an unsaved decision did not ask, or did not keep the choice";
            }
        }

        save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);

        if (page.Problem != "Asha Verma: " + Store.NeedsReason || !ReferenceEquals(decision.SelectedItem, "Repeat"))
        {
            yield return $"Decisions: the refusal was not shown with its words and the choice kept (\"{page.Problem}\")";
        }

        Named<TextBox>(page, "Reason1").Text = "Long illness";

        // Another line changed and not saved: saving the first one keeps it, and the class cannot be finalised meanwhile (BUG-393).
        var other = Named<ComboBox>(page, "Decision2");
        other.SelectedItem = "Repeat";
        Settle(window);
        save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        SettingsCheck.Until(() => store.Decisions.ContainsKey(1) && page.Status.StartsWith("Saved ", StringComparison.Ordinal));
        Settle(window);

        if (store.Decisions[1] != ("REPEAT", "Long illness") || page.Problem.Length > 0)
        {
            yield return "Decisions: the decision was not saved with its reason";
        }

        // After Save the keyboard stays with that student (DEC-48, BUG-816).
        var now = Named<ComboBox>(page, "Decision1");

        if (System.Windows.Input.FocusManager.GetFocusedElement(window) is not DependencyObject there || !(ReferenceEquals(there, now) || now.IsAncestorOf(there)))
        {
            yield return "Decisions: after Save the keyboard is not on the Decision box of that student";
        }

        var kept = Named<ComboBox>(page, "Decision2");

        if (!ReferenceEquals(kept.SelectedItem, "Repeat") || !page.HasUnsavedWork || page.MainButton is not { IsEnabled: false })
        {
            yield return "Decisions: saving one decision dropped another unsaved one, or Finalise stayed on";
        }

        kept.SelectedItem = ResultsPage.NotDecided;
        Settle(window);

        if (page.HasUnsavedWork)
        {
            yield return "Decisions: taking a choice back left the line unsaved";
        }

        window.Close();
    }

    private static IEnumerable<string> Admin(ThemeService themes)
    {
        var (window, page, _) = Open(themes, new Store(), Role.Admin, false);

        if (page.MainButton is not null || GalleryCheck.Elements(page).OfType<Button>().Any(one => one.Name.StartsWith("SaveDecision", StringComparison.Ordinal)))
        {
            yield return "Admin: an admin can finalise or decide";
        }

        if (!SettingsCheck.Words(page).Contains("Asha Verma"))
        {
            yield return "Admin: an admin does not see the results";
        }

        window.Close();
    }

    // Issue 253 (DEC-155): the results of a class (ready, not ready and finalised), as the principal, in a window of half a screen and in the
    // smallest one. No sideways scroll bar, nothing past the right edge, nothing cut, no dots, no word broken over two lines. The window then
    // grows back and the table is in one line for each student again.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        // A small class in a full window is in one line for each student, as it always was (BUG-812).
        var (full, fullPage) = ExamCheck.OpenExams(themes, Role.Principal, 1366, 720, "Results", results: new Store());

        if (!OneLine(fullPage))
        {
            yield return "Results at 1366 wide with 3 students: the table is not in one line for each student";
        }

        full.Close();

        foreach (var (name, make) in new (string, Func<Store>)[]
        {
            ("ready", () => new Store { FullMarks = true }),
            ("not ready", () => new Store { Missing = true }),
            ("finalised", () => new Store { Finalised = true, FullMarks = true }),
        })
        {
            foreach (var (width, height) in HalfWidthProbe.Sizes)
            {
                var (window, page) = ExamCheck.OpenExams(themes, Role.Principal, width, height, "Results", results: make());
                var where = $"Results ({name}) at {width} wide, in the Exams page";

                foreach (var problem in HalfWidthProbe.Problems(window, page, where))
                {
                    yield return problem;
                }

                foreach (var problem in StaffCheck.BrokenWords(page, where))
                {
                    yield return problem;
                }

                if (OneLine(page))
                {
                    yield return $"{where}: the table is still in one line for each student";
                }


                // Growing and shrinking in one step each change the layout at once (BUG-812).
                foreach (var (size, inOneLine) in new[] { (1366, true), (620, false), (1366, true) })
                {
                    ((FrameworkElement)window.Content).Width = size;
                    Settle(window);

                    if (OneLine(page) != inOneLine)
                    {
                        yield return $"{where}: at {size} wide the table is {(inOneLine ? "not in one line" : "still in one line")} for each student";
                    }
                }

                window.Close();
            }
        }
    }

    private static bool OneLine(FrameworkElement page) =>
        GalleryCheck.Elements(page).OfType<FrameworkElement>().Any(one => one.IsVisible && one.Name == "Result1" && one is Grid { ColumnDefinitions.Count: 10 });

    private static (ShellWindow Window, ResultsPage Page, Store Store) Open(ThemeService themes, Store store, Role role, bool dark, int width = 1366, int height = 720)
    {
        var page = new ResultsPage(store, new CurrentUser(1, "Test user", role));
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Home ? page : null);
        SettingsCheck.Until(() => page.IsReady);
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

    internal sealed class Store : IResultsStore
    {
        public const string NeedsReason = "Give a reason to change the suggestion.";

        public bool Missing { get; init; }

        /// <summary>A student with full marks, 100.00% (BUG-814).</summary>
        public bool FullMarks { get; init; }

        /// <summary>The students with no report card remark (Issue 247).</summary>
        public int NoRemark { get; init; }

        public bool Finalised { get; set; }

        public Dictionary<long, (string Decision, string? Reason)> Decisions { get; } = [];

        public Result<ResultInputs> ReadInputs(long sectionId)
        {
            var students = new List<StudentPapers>
            {
                new(1, 1, "Asha Verma", [Subject("Maths", 60, 70)]),
                new(2, 2, "Bina Rao", [Subject("Maths", 20, 20)]),
                new(3, 3, "Chetan Das", [Subject("Maths", Missing ? null : 80, Missing ? null : 90)]),
            };

            if (FullMarks)
            {
                students.Add(new(4, 4, "Divya Nair", [Subject("Maths", 100, 100)]));
            }

            return Result.Success(new ResultInputs("Class 8 A", 3300, GradeScale.Starter, students) { NoRemark = NoRemark });
        }

        public Result<IReadOnlyList<ResultClass>> Classes() =>
            Result.Success<IReadOnlyList<ResultClass>>([new ResultClass(1, "Class 8 A"), new ResultClass(2, "Class 8 B")]);

        public Result<SavedResults> ReadSaved(long sectionId) => Result.Success(new SavedResults(
            "Class 8 A", Finalised, null,
            new Dictionary<long, SavedDecision>
            {
                [1] = new(Decisions.TryGetValue(1, out var one) ? one.Decision : null, one.Reason, 0, "PROMOTE"),
                [2] = new(Decisions.TryGetValue(2, out var two) ? two.Decision : null, two.Reason, 230000, "PROMOTE"),
            }));

        public Result<int> SaveResults(long sectionId, IReadOnlyList<WorkedResult> results, CurrentUser user) => Result.Success(0);

        public Result Decide(long sectionId, long enrolmentId, string? decision, string? reason, CurrentUser user)
        {
            if (decision is not null && enrolmentId == 1 && decision != "PROMOTE" && reason is null)
            {
                return Result.Failure(new AppError(AppErrorKind.Rule, NeedsReason));
            }

            if (decision is null)
            {
                Decisions.Remove(enrolmentId);
            }
            else
            {
                Decisions[enrolmentId] = (decision, reason);
            }

            return Result.Success();
        }

        public Result Finalise(long sectionId, CurrentUser user)
        {
            Finalised = true;
            return Result.Success();
        }

        public Result Unlock(long sectionId, string reason, CurrentUser user)
        {
            Finalised = false;
            return Result.Success();
        }

        private static SubjectInput Subject(string name, int? first, int? second) => new(
            name,
            [
                new PaperInput("Half-yearly", 40, 10000, first is null ? new PaperMark(PaperStatus.NotEntered) : new PaperMark(PaperStatus.Scored, first.Value * 100)),
                new PaperInput("Final", 60, 10000, second is null ? new PaperMark(PaperStatus.NotEntered) : new PaperMark(PaperStatus.Scored, second.Value * 100)),
            ]);
    }
}
