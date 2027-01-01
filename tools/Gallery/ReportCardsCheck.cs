using System.IO;
using System.Windows;
using System.Windows.Controls;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Desktop.Common;
using SchoolManager.Desktop.Screens.UI33_ReportCards;
using SchoolManager.Desktop.Shell;
using SchoolManager.Desktop.Theme;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Gallery;

/// <summary>The checks of TASK-065: UI-33, report cards. Writes 2 pictures.</summary>
internal static class ReportCardsCheck
{
    public static IEnumerable<string> Run(ThemeService themes, string folder)
    {
        var problems = new List<string>();

        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            problems.AddRange(Look(themes, theme, folder));
        }

        problems.AddRange(Choosing(themes));
        problems.AddRange(Remarks(themes));
        problems.AddRange(HalfWidth(themes));
        problems.AddRange(BigClass(themes));
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"report-cards-{theme}";
        var (window, page, _, _) = Open(themes, new Cards(), Role.Principal, theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Report cards", "Shows marks and grades", "1  Asha Verma", "2  Asha Verma", "3  Chetan Das", "DRAFT", "Maths:", "Overall:", "Attendance:", "Remark" })
        {
            if (!words.Any(one => one.Contains(word, StringComparison.Ordinal)))
            {
                yield return $"{name}: the page does not show \"{word}\"";
            }
        }

        // The boxes show the name of the class and not the program's text for it (BUG-508).
        if (words.Any(word => word.Contains("CardClass", StringComparison.Ordinal) || word.Contains("CardExam", StringComparison.Ordinal))
            || !words.Contains("Class 8 A") || !words.Contains("Final"))
        {
            yield return $"{name}: the class and exam boxes do not show \"Class 8 A\" and \"Final\" in words";
        }

        if (page.MainButton is not { IsEnabled: true } || page.MainButton.Content as string != "Print 3 cards")
        {
            yield return $"{name}: the main button is not \"Print 3 cards\" and on";
        }

        if (page.Status != ReportCardsPage.DraftNote)
        {
            yield return $"{name}: the status does not say that the cards are drafts";
        }

        foreach (var problem in GalleryCheck.Cut(page))
        {
            yield return $"{name}: {problem}";
        }

        GalleryCheck.Save((FrameworkElement)window.Content, 1, Path.Combine(folder, $"{name}.png"));
        window.Close();
    }

    // Unticking a student changes the count, and what is printed is exactly the ticked cards.
    private static IEnumerable<string> Choosing(ThemeService themes)
    {
        var (window, page, cards, paper) = Open(themes, new Cards(), Role.Principal, false);
        ShellCheck.Click(Named<Button>(page, "Open2"));
        Settle(window);

        if (!SettingsCheck.Words(page).Any(one => one.StartsWith("Asha Verma, Class 8 A, roll no. 2", StringComparison.Ordinal)))
        {
            yield return "Choosing: the second student of the same name does not show their own card";
        }

        var second = Named<CheckBox>(page, "Card2");
        second.IsChecked = false;
        second.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Settle(window);

        if (page.MainButton?.Content as string != "Print 2 cards")
        {
            yield return $"Choosing: the main button says \"{page.MainButton?.Content}\" after one student is unticked";
        }

        page.MainButton!.Focus();
        ShellCheck.Click(page.MainButton!);
        SettingsCheck.Until(() => paper.Printed.Count > 0);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);
        Settle(window);

        // The keyboard is back on the button that was pressed (DEC-48, BUG-516).
        if (System.Windows.Input.FocusManager.GetFocusedElement(window) != page.MainButton)
        {
            yield return $"Choosing: after Print the keyboard is on {System.Windows.Input.FocusManager.GetFocusedElement(window)}, not on the button";
        }

        if (!paper.Printed.SequenceEqual(["1", "3"]))
        {
            yield return $"Choosing: the printed cards are {string.Join(", ", paper.Printed)}";
        }

        if (page.Problem != "Sent to the printer.")
        {
            yield return $"Choosing: after printing the page says \"{page.Problem}\"";
        }

        // The message about the print is old once another student is chosen (BUG-518).
        ShellCheck.Click(Named<Button>(page, "Open1"));
        Settle(window);

        if (page.Problem.Length > 0)
        {
            yield return $"Choosing: the old message \"{page.Problem}\" stays after another student is chosen";
        }

        // Another class has other students, so everybody is ticked again (BUG-512).
        var drop = Named<ComboBox>(page, "CardClass");
        drop.SelectedIndex = 1;
        SettingsCheck.Until(() => page.IsReady);
        Settle(window);

        if (page.MainButton?.Content as string != "Print 3 cards")
        {
            yield return $"Choosing: after another class is chosen the main button says \"{page.MainButton?.Content}\"";
        }

        _ = cards;
        window.Close();
    }

    // A remark is saved by its button, and not once the results are finalised.
    private static IEnumerable<string> Remarks(ThemeService themes)
    {
        var (window, page, cards, _) = Open(themes, new Cards(), Role.Principal, false);
        ShellCheck.Click(Named<Button>(page, "Open2"));
        Settle(window);
        var box = Named<TextBox>(page, "CardRemark");
        box.Text = "Very good year.";
        Settle(window);
        var save = Named<Button>(page, "SaveRemark");

        if (!save.IsEnabled || !page.HasUnsavedWork)
        {
            yield return "Remarks: a typed remark is not seen as unsaved work";
        }

        // Choosing another student with an unsaved remark asks, and staying keeps it.
        var asked = 0;
        page.AskToLeave = () =>
        {
            asked++;
            return false;
        };
        ShellCheck.Click(Named<Button>(page, "Open3"));
        Settle(window);

        if (asked != 1 || box.Text != "Very good year.")
        {
            yield return "Remarks: another student was shown over an unsaved remark without asking";
        }

        box.Focus();
        ShellCheck.Click(save);
        SettingsCheck.Until(() => cards.Saved.Count > 0);
        SettingsCheck.Until(() => page.Problem.Length > 0);
        Settle(window);
        Settle(window);

        if (System.Windows.Input.FocusManager.GetFocusedElement(window) != box)
        {
            yield return $"Remarks: after Save remark the keyboard is on {System.Windows.Input.FocusManager.GetFocusedElement(window)}, not in the remark box";
        }

        // The remark of the second Asha Verma goes to the second one (BUG-502).
        if (cards.Saved.GetValueOrDefault(2) != "Very good year." || cards.Saved.ContainsKey(1) || page.Problem != "Remark saved for Asha Verma." || page.HasUnsavedWork)
        {
            yield return $"Remarks: the remark was not saved and said (\"{page.Problem}\")";
        }

        window.Close();

        var (lockedWindow, locked, _, _) = Open(themes, new Cards { Finalised = true }, Role.Principal, false);

        if (Named<TextBox>(locked, "CardRemark").IsEnabled || !SettingsCheck.Words(locked).Any(one => one.Contains(ReportCardsPage.Locked, StringComparison.Ordinal)))
        {
            yield return "Remarks: a finalised class still lets the remark be typed, or does not say why not";
        }

        if (SettingsCheck.Words(locked).Contains("DRAFT"))
        {
            yield return "Remarks: a finalised class still shows DRAFT";
        }

        lockedWindow.Close();
    }

    // Issue 253 (DEC-155): the report cards in a window of half a screen and in the smallest one, for the principal (who types remarks)
    // and for a class that is finalised (the remark is locked). No sideways scroll bar, nothing past the right edge, nothing cut, no dots,
    // and no word broken over two lines.
    private static IEnumerable<string> HalfWidth(ThemeService themes)
    {
        foreach (var finalised in new[] { false, true })
        {
            // The full window as well: a wide window looks as before, the card beside the list of students.
            foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1366, 720)))
            {
                var (window, page, _, _) = Open(themes, new Cards { Finalised = finalised }, Role.Principal, false, width, height);
                var where = $"Report cards{(finalised ? ", finalised" : string.Empty)}, at {width} wide";

                if (width == 1366)
                {
                    var tick = GalleryCheck.Elements(page).OfType<CheckBox>().FirstOrDefault(one => one.IsVisible);
                    var marks = GalleryCheck.Elements(page).OfType<TextBlock>().FirstOrDefault(one => one.IsVisible && one.Text.Contains("Maths:", StringComparison.Ordinal));

                    if (tick is null || marks is null || marks.TranslatePoint(default, page).X < tick.TranslatePoint(default, page).X + 150)
                    {
                        yield return $"{where}: the card is not beside the list of students, as it was before";
                    }
                }

                foreach (var problem in HalfWidthProbe.Problems(window, page, where))
                {
                    yield return problem;
                }

                foreach (var problem in StaffCheck.BrokenWords(page, where))
                {
                    yield return problem;
                }

                window.Close();
            }
        }
    }

    // A class of 40 with long names and six activities (Issue 253): in a wide window a long remark does not throw the card below the list
    // (it stays beside it, at the same height), and in a narrow one the card of the student that was chosen is brought into view.
    private static IEnumerable<string> BigClass(ThemeService themes)
    {
        var (window, page, _, _) = Open(themes, new Cards { Big = true }, Role.Principal, false, 1366, 720);
        var card = Named<StackPanel>(page, "CardPreview");
        var first = Named<Button>(page, "Open1");
        var remark = Named<TextBox>(page, "CardRemark");
        var before = card.TranslatePoint(default, page);
        remark.Text = new string('a', 295).Insert(100, " ").Insert(200, " ");
        Settle(window);
        var after = card.TranslatePoint(default, page);

        if (after.X < first.TranslatePoint(default, page).X + 200 || Math.Abs(after.Y - before.Y) > 1)
        {
            yield return "Report cards, 40 students, at 1366 wide: a long remark moves the card from beside the list";
        }

        window.AskToLeave = () => true;
        window.Close();

        foreach (var problem in BigNarrow(themes))
        {
            yield return problem;
        }
    }

    private static IEnumerable<string> BigNarrow(ThemeService themes)
    {
        foreach (var (width, height) in HalfWidthProbe.Sizes.Append((1100, 720)))
        {
            var (window, page, _, _) = Open(themes, new Cards { Big = true }, Role.Principal, false, width, height);
            var where = $"Report cards, 40 students, at {width} wide";
            var twenty = Named<Button>(page, "Open20");
            twenty.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Settle(window);
            var sheet = Named<StackPanel>(page, "CardPreview");
            var scroll = (ScrollViewer)window.FindName("PageScroll");
            var top = sheet.TranslatePoint(default, scroll).Y;

            if (top < 0 || top + Math.Min(sheet.ActualHeight, 40) > scroll.ViewportHeight)
            {
                yield return $"{where}: the card of student 20 is not in view after the name is pressed";
            }

            foreach (var problem in HalfWidthProbe.Problems(window, page, where))
            {
                yield return problem;
            }

            foreach (var problem in StaffCheck.BrokenWords(page, where))
            {
                yield return problem;
            }

            window.Close();
        }
    }

    private static (SchoolManager.Desktop.Shell.ShellWindow Window, ReportCardsPage Page, Cards Cards, Paper Paper) Open(
        ThemeService themes, Cards cards, Role role, bool dark, int width = 1366, int height = 720)
    {
        var paper = new Paper();
        var page = new ReportCardsPage(
            cards, new Results { Finalised = cards.Finalised, Big = cards.Big }, new Attendance(), cards,
            new PrintReportCardsAction(new Pc(), paper), new CurrentUser(1, "Test user", role));
        var window = ShellCheck.Open(themes, role, width, height, dark, at => at == PageId.Home ? page : null);
        SettingsCheck.Until(() => page.IsReady);
        Settle(window);
        return (window, page, cards, paper);
    }

    private static T Named<T>(FrameworkElement root, string name)
        where T : FrameworkElement => GalleryCheck.Elements(root).OfType<T>().First(part => part.Name == name);

    private static void Settle(Window window)
    {
        ShellCheck.Pump();
        window.UpdateLayout();
        ShellCheck.Pump();
    }

    private static readonly SchoolSnapshot School = new("Vidya Public School", "विद्या पब्लिक स्कूल", "12 Station Road, Jaipur", null, "0141-000000", null, null, null, "Principal");

    // Two students have the same name, and an admission number has a slash (RULE-17, BUG-502, BUG-506).
    private static readonly (long Enrolment, int Roll, string Name, string Admission)[] Three =
        [(1, 1, "Asha Verma", "1001"), (2, 2, "Asha Verma", "2026/12"), (3, 3, "Chetan Das", "1003")];

    // A class of 40 with long names (Issue 253): the list is much longer than the window, and a name needs several lines.
    private static readonly (long Enrolment, int Roll, string Name, string Admission)[] Forty =
        [.. Enumerable.Range(1, 40).Select(at => ((long)at, at, $"Lakshmi Narayanamurthy Krishnamoorthy Chattopadhyay {at}", $"{2000 + at}"))];

    private static (long Enrolment, int Roll, string Name, string Admission)[] Crowd(bool big) => big ? Forty : Three;

    private static readonly CardActivity[] Activities =
        [.. new[] { "Physical education A", "Art and craft A", "Music A", "Computer A", "Moral science A", "Library A" }.Select(name => new CardActivity(name, "A"))];

    // Stands in for the report card store and the marks store: the same three students, and the remarks that were saved.
    private sealed class Cards : IReportCardStore, IMarksStore
    {
        public bool Finalised { get; init; }

        public bool Big { get; init; }

        public Dictionary<long, string> Saved { get; } = [];

        public Result<IReadOnlyList<CardClass>> Classes(long? teacherUserId) => Result.Success<IReadOnlyList<CardClass>>(
            [
                new CardClass(1, "Class 8 A", ResultStyle.Both, [new CardExam(1, "Half-yearly"), new CardExam(2, "Final")]),
                new CardClass(2, "Class 9 B", ResultStyle.Both, [new CardExam(1, "Half-yearly"), new CardExam(2, "Final")]),
            ]);

        public Result<CardFacts> ReadFacts(long sectionId, long examId, long? teacherUserId) => Result.Success(new CardFacts(
            School, null, "2026-27", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), "Class 8 A", ResultStyle.Both,
            [new CardExam(1, "Half-yearly"), new CardExam(2, "Final")], new CardExam(examId, examId == 1 ? "Half-yearly" : "Final"),
            [.. Crowd(Big).Select(one => new CardStudent(
                one.Enrolment, one.Enrolment, one.Roll, one.Name, null, one.Admission, null, null, null, Saved.GetValueOrDefault(one.Enrolment), Big ? Activities : []))]));

        public Result<RemarkSheet> ReadRemarks(long examId, long sectionId, long? teacherUserId) => Result.Success(new RemarkSheet(
            "Final", "Class 8 A", Finalised, [.. Crowd(Big).Select(one => new RemarkRow(one.Enrolment, one.Roll, one.Name, Saved.GetValueOrDefault(one.Enrolment), 1))]));

        public Result<long> SaveRemark(long examId, long sectionId, long enrolmentId, long version, string? remark, long? teacherUserId, CurrentUser user)
        {
            Saved[enrolmentId] = remark ?? string.Empty;
            return Result.Success(version + 1);
        }

        public Result<MarkChoices> Choices(long? teacherUserId) => throw new NotSupportedException();

        public Result<MarkSheet> ReadMarks(long examSubjectId, long sectionId, long? teacherUserId) => throw new NotSupportedException();

        public Result<long> SaveMark(long examSubjectId, long sectionId, long enrolmentId, long version, MarkEntry entry, bool principal, long? teacherUserId, CurrentUser user) =>
            throw new NotSupportedException();

        public Result<ActivitySheet> ReadActivities(long examId, long classSubjectId, long sectionId, long? teacherUserId) => throw new NotSupportedException();

        public Result<long> SaveActivityGrade(long examId, long classSubjectId, long sectionId, long enrolmentId, long version, string? grade, long? teacherUserId, CurrentUser user) =>
            throw new NotSupportedException();
    }

    private sealed class Results : IResultsStore
    {
        public bool Finalised { get; init; }

        public bool Big { get; init; }

        public Result<ResultInputs> ReadInputs(long sectionId) => Result.Success(new ResultInputs(
            "Class 8 A", 3300, GradeScale.Starter,
            [.. Crowd(Big).Select(one => new StudentPapers(one.Enrolment, one.Roll, one.Name, [Subject("Maths", 60 + (int)one.Enrolment * 5), Subject("Hindi", 70 + (int)one.Enrolment * 5)]))]));

        public Result<SavedResults> ReadSaved(long sectionId) => Result.Success(new SavedResults(
            "Class 8 A", Finalised, null, new Dictionary<long, SavedDecision>()));

        public Result<int> SaveResults(long sectionId, IReadOnlyList<WorkedResult> results, CurrentUser user) => throw new NotSupportedException();

        public Result<IReadOnlyList<ResultClass>> Classes() => throw new NotSupportedException();

        public Result Decide(long sectionId, long enrolmentId, string? decision, string? reason, CurrentUser user) => throw new NotSupportedException();

        public Result Finalise(long sectionId, CurrentUser user) => throw new NotSupportedException();

        public Result Unlock(long sectionId, string reason, CurrentUser user) => throw new NotSupportedException();

        private static SubjectInput Subject(string name, int first) => new(
            name,
            [
                new PaperInput("Half-yearly", 40, 10000, new PaperMark(PaperStatus.Scored, first * 100)),
                new PaperInput("Final", 60, 10000, new PaperMark(PaperStatus.Scored, (first + 5) * 100)),
            ]);
    }

    private sealed class Attendance : IAttendanceReads
    {
        public Result<AttendanceDayRules> Rules() => Result.Success(new AttendanceDayRules(new SchoolCalendar([7], []), 7));

        public Result<IReadOnlyList<AttendanceTrack>> Tracks(ReportPeriod period, long? classId, long? sectionId) =>
            Result.Success<IReadOnlyList<AttendanceTrack>>([]);

        public Result<IReadOnlyList<AttendanceTrack>> OfStudent(long studentId, long? teacherId) => Result.Success<IReadOnlyList<AttendanceTrack>>([]);
    }

    private sealed class Pc : IPcSettings
    {
        public PcSettings Read() => new("Test printer", ReceiptLayout.A4);

        public Result Save(PcSettings settings) => Result.Success();
    }

    private sealed class Paper : IReportCardPaper
    {
        public List<string> Printed { get; } = [];

        public TestPrint Print(IReadOnlyList<ReportCardData> cards, string printer)
        {
            Printed.AddRange(cards.Select(card => card.EnrolmentId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            return new TestPrint(true, "Sent to the printer.");
        }
    }
}
