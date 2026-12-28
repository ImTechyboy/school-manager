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
        themes.Apply(AppTheme.Light);
        return problems;
    }

    private static IEnumerable<string> Look(ThemeService themes, AppTheme theme, string folder)
    {
        var name = $"report-cards-{theme}";
        var (window, page, _, _) = Open(themes, new Cards(), Role.Principal, theme == AppTheme.Dark);
        var words = SettingsCheck.Words(page);

        foreach (var word in new[] { "Report cards", "Shows marks and grades", "1  Asha Verma", "2  Bina Rao", "DRAFT", "Maths:", "Overall:", "Attendance:", "Remark" })
        {
            if (!words.Any(one => one.Contains(word, StringComparison.Ordinal)))
            {
                yield return $"{name}: the page does not show \"{word}\"";
            }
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
        ShellCheck.Click(Named<Button>(page, "Open1002"));
        Settle(window);

        if (!SettingsCheck.Words(page).Any(one => one.StartsWith("Bina Rao, Class 8 A", StringComparison.Ordinal)))
        {
            yield return "Choosing: the name of a student does not show that card";
        }

        var second = Named<CheckBox>(page, "Card1002");
        second.IsChecked = false;
        second.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Settle(window);

        if (page.MainButton?.Content as string != "Print 2 cards")
        {
            yield return $"Choosing: the main button says \"{page.MainButton?.Content}\" after one student is unticked";
        }

        ShellCheck.Click(page.MainButton!);
        SettingsCheck.Until(() => paper.Printed.Count > 0);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (!paper.Printed.SequenceEqual(["Asha Verma", "Chetan Das"]))
        {
            yield return $"Choosing: the printed cards are {string.Join(", ", paper.Printed)}";
        }

        if (page.Problem != "Sent to the printer.")
        {
            yield return $"Choosing: after printing the page says \"{page.Problem}\"";
        }

        _ = cards;
        window.Close();
    }

    // A remark is saved by its button, and not once the results are finalised.
    private static IEnumerable<string> Remarks(ThemeService themes)
    {
        var (window, page, cards, _) = Open(themes, new Cards(), Role.Principal, false);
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
        ShellCheck.Click(Named<Button>(page, "Open1002"));
        Settle(window);

        if (asked != 1 || box.Text != "Very good year.")
        {
            yield return "Remarks: another student was shown over an unsaved remark without asking";
        }

        ShellCheck.Click(save);
        SettingsCheck.Until(() => cards.Saved.Count > 0);
        SettingsCheck.Until(() => page.Problem.Length > 0);

        if (cards.Saved.GetValueOrDefault(1) != "Very good year." || page.Problem != "Remark saved for Asha Verma." || page.HasUnsavedWork)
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

    private static (Window Window, ReportCardsPage Page, Cards Cards, Paper Paper) Open(ThemeService themes, Cards cards, Role role, bool dark)
    {
        var paper = new Paper();
        var page = new ReportCardsPage(
            cards, new Results { Finalised = cards.Finalised }, new Attendance(), cards,
            new PrintReportCardsAction(new Pc(), paper), new CurrentUser(1, "Test user", role));
        var window = ShellCheck.Open(themes, role, 1366, 720, dark, at => at == PageId.Home ? page : null);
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

    private static readonly (long Enrolment, int Roll, string Name, string Admission)[] People =
        [(1, 1, "Asha Verma", "1001"), (2, 2, "Bina Rao", "1002"), (3, 3, "Chetan Das", "1003")];

    // Stands in for the report card store and the marks store: the same three students, and the remarks that were saved.
    private sealed class Cards : IReportCardStore, IMarksStore
    {
        public bool Finalised { get; init; }

        public Dictionary<long, string> Saved { get; } = [];

        public Result<IReadOnlyList<CardClass>> Classes(long? teacherUserId) => Result.Success<IReadOnlyList<CardClass>>(
            [new CardClass(1, "Class 8 A", ResultStyle.Both, [new CardExam(1, "Half-yearly"), new CardExam(2, "Final")])]);

        public Result<CardFacts> ReadFacts(long sectionId, long examId, long? teacherUserId) => Result.Success(new CardFacts(
            School, null, "2026-27", new DateOnly(2026, 4, 1), new DateOnly(2027, 3, 31), "Class 8 A", ResultStyle.Both,
            [new CardExam(1, "Half-yearly"), new CardExam(2, "Final")], new CardExam(examId, examId == 1 ? "Half-yearly" : "Final"),
            [.. People.Select(one => new CardStudent(
                one.Enrolment, one.Enrolment, one.Roll, one.Name, null, one.Admission, null, null, null, Saved.GetValueOrDefault(one.Enrolment), []))]));

        public Result<RemarkSheet> ReadRemarks(long examId, long sectionId, long? teacherUserId) => Result.Success(new RemarkSheet(
            "Final", "Class 8 A", Finalised, [.. People.Select(one => new RemarkRow(one.Enrolment, one.Roll, one.Name, Saved.GetValueOrDefault(one.Enrolment), 1))]));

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

        public Result<ResultInputs> ReadInputs(long sectionId) => Result.Success(new ResultInputs(
            "Class 8 A", 3300, GradeScale.Starter,
            [.. People.Select(one => new StudentPapers(one.Enrolment, one.Roll, one.Name, [Subject("Maths", 60 + (int)one.Enrolment * 5), Subject("Hindi", 70 + (int)one.Enrolment * 5)]))]));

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
            Printed.AddRange(cards.Select(card => card.Name));
            return new TestPrint(true, "Sent to the printer.");
        }
    }
}
