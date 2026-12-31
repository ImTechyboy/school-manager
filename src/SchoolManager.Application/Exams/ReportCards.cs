using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Attendance;
using SchoolManager.Domain.Exams;
using SchoolManager.Domain.Licence;

namespace SchoolManager.Application.Exams;

/// <summary>What a class shows on its report cards: marks, grades or both (Q-34, TBL-13).</summary>
public enum ResultStyle
{
    Marks,
    Grades,
    Both,
}

/// <summary>An exam that the report card of a class can be made for.</summary>
public sealed record CardExam(long ExamId, string Name);

/// <summary>A section with its exams, for the choice at the top of UI-33.</summary>
public sealed record CardClass(long SectionId, string Name, ResultStyle Style, IReadOnlyList<CardExam> Exams);

/// <param name="Remark">The remark of the chosen exam, or null.</param>
/// <param name="Activities">The grades of activities outside the main subjects in the chosen exam.</param>
public sealed record CardStudent(
    long EnrolmentId, long StudentId, int? RollNo, string Name, string? NameHindi, string AdmissionNo, string? Father, string? Mother,
    byte[]? Photo, string? Remark, IReadOnlyList<CardActivity> Activities, IReadOnlyList<CardExtra>? Extra = null);

/// <summary>A mark of the chosen exam when that exam has no share, so it is not among the papers that the results work out.</summary>
public sealed record CardExtra(string Subject, PaperInput Paper);

public sealed record CardActivity(string Subject, string Grade);

/// <summary>Everything about a section that the report cards need and the results do not hold (TBL-13, TBL-58, TBL-59).</summary>
/// <param name="Exams">Every exam of the class, in order. These are the columns of the card.</param>
/// <param name="Chosen">The exam that the remark and the activity grades belong to.</param>
/// <param name="Hindi">Whether Hindi names are printed (the school's setting).</param>
public sealed record CardFacts(
    SchoolSnapshot School, byte[]? Logo, string Year, DateOnly YearFrom, DateOnly YearTo, string Section, ResultStyle Style,
    IReadOnlyList<CardExam> Exams, CardExam Chosen, IReadOnlyList<CardStudent> Students, bool Hindi = true);

/// <summary>Reads what the report cards need besides the marks. A teacher (<c>teacherUserId</c>) reads only their own sections.</summary>
public interface IReportCardStore
{
    Result<IReadOnlyList<CardClass>> Classes(long? teacherUserId);

    Result<CardFacts> ReadFacts(long sectionId, long examId, long? teacherUserId);
}

/// <summary>One cell of a card: what the student got in one exam of one subject.</summary>
/// <param name="Marks">"72 / 100", "Absent", "Medical", or "-" if there is no mark.</param>
public sealed record CardCell(string Marks, string? Grade);

/// <param name="Exams">One cell for each exam of the card, in the order of <see cref="ReportCardData.Exams"/>.</param>
/// <param name="Percent">The subject as a percentage, such as "66.00%", or null if it could not be worked out.</param>
public sealed record CardSubject(string Name, IReadOnlyList<CardCell> Exams, string? Percent, string? Grade);

/// <summary>One report card, as it is printed (TASK-065). Every word is already chosen, so the page only lays it out.</summary>
/// <param name="Result">"Pass", "Fail" or "No result"; null while marks are still missing, so the line is left out.</param>
/// <param name="Incomplete">True while marks are missing: the card then says so instead of a result.</param>
/// <param name="EnrolmentId">Tells two students of the same name apart.</param>
/// <param name="Draft">True until the results of the class are finalised. A draft card says DRAFT.</param>
/// <param name="Decision">"Promoted to the next class" or "To repeat the class", only once the results are finalised.</param>
/// <param name="Attendance">Such as "91% (Absent 12 of 200 days)", or "Not marked yet".</param>
public sealed record ReportCardData(
    SchoolSnapshot School, byte[]? Logo, string Year, string Section, ResultStyle Style, bool Draft, string ExamName,
    IReadOnlyList<string> Exams, string Name, string? NameHindi, string AdmissionNo, int? RollNo, string? Father, string? Mother, byte[]? Photo,
    IReadOnlyList<CardSubject> Subjects, string? OverallPercent, string? OverallGrade, string? Result, string? Decision,
    IReadOnlyList<CardActivity> Activities, string? Remark, string Attendance, bool Hindi = true, long EnrolmentId = 0, bool Incomplete = false);

public static class ReportCardWords
{
    public const string NotAllMarks = "Not all marks are in yet";
}

internal static class ReportCardAccess
{
    public static Permission View => new(Area.Marks, Verb.View);
}

/// <summary>The sections that have an exam, for UI-33. A teacher sees their own sections only (DEC-122).</summary>
public sealed class ReadReportCardClassesAction(IReportCardStore store) : IAction
{
    public static Permission Permission => ReportCardAccess.View;

    public async Task<Result<IReadOnlyList<CardClass>>> RunAsync(CurrentUser user)
    {
        var scope = MarksAccess.Scope(user, Permission);

        return scope.IsSuccess
            ? await Task.Run(() => store.Classes(scope.Value))
            : Result.Failure<IReadOnlyList<CardClass>>(scope.Error!);
    }
}

/// <summary>
/// Makes the report cards of a section for one exam: marks, grades or both as the class is set, the activities, the remark and the
/// attendance. Until the results are finalised every card says DRAFT (TASK-065). Nothing is saved.
/// </summary>
public sealed class ReadReportCardsAction(IReportCardStore cards, IResultsStore results, IAttendanceReads attendance) : IAction
{
    public const string NoStudents = "This class has no students.";

    public const string NotMarked = "Not marked yet";

    public static Permission Permission => ReportCardAccess.View;

    public async Task<Result<IReadOnlyList<ReportCardData>>> RunAsync(CurrentUser user, long sectionId, long examId)
    {
        var scope = MarksAccess.Scope(user, Permission);

        if (!scope.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<ReportCardData>>(scope.Error!);
        }

        return await Task.Run(() => Build(sectionId, examId, scope.Value));
    }

    private Result<IReadOnlyList<ReportCardData>> Build(long sectionId, long examId, long? teacherUserId)
    {
        var facts = cards.ReadFacts(sectionId, examId, teacherUserId);

        if (!facts.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<ReportCardData>>(facts.Error!);
        }

        if (facts.Value.Students.Count == 0)
        {
            return Result.Failure<IReadOnlyList<ReportCardData>>(new AppError(AppErrorKind.Rule, NoStudents));
        }

        var inputs = results.ReadInputs(sectionId);

        if (!inputs.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<ReportCardData>>(inputs.Error!);
        }

        var saved = results.ReadSaved(sectionId);

        if (!saved.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<ReportCardData>>(saved.Error!);
        }

        var days = Days(facts.Value, sectionId);
        var grades = GradeScale.Of(inputs.Value.Grades);
        var worked = WorkOutResultsAction.WorkOut(inputs.Value).ToDictionary(one => one.EnrolmentId, one => one.Output);
        var papers = inputs.Value.Students.ToDictionary(one => one.EnrolmentId, one => one.Subjects);
        var draft = !saved.Value.Finalised;
        var list = new List<ReportCardData>();

        foreach (var student in facts.Value.Students)
        {
            var subjects = papers.GetValueOrDefault(student.EnrolmentId) ?? [];
            var kept = saved.Value.Students.GetValueOrDefault(student.EnrolmentId);

            // A finalised class prints what was saved, even if the pass line or the grades changed afterwards.
            var output = !draft && kept?.Saved is { } was ? was : worked.GetValueOrDefault(student.EnrolmentId);
            // The grade names of a finalised class are the ones it was saved with, even if the scale was changed afterwards.
            var scale = !draft && kept?.Scale is { Count: > 0 } bands ? GradeScale.Of(bands) : grades;
            list.Add(Card(facts.Value, student, subjects, output, kept, scale, inputs.Value.PassX100, draft, days));
        }

        return Result.Success<IReadOnlyList<ReportCardData>>(list);
    }

    private ReportCardData Card(
        CardFacts facts, CardStudent student, IReadOnlyList<SubjectInput> subjects, ResultOutput? output, SavedDecision? kept,
        GradeScale grades, int passX100, bool draft, IReadOnlyDictionary<long, string> days)
    {
        var names = facts.Exams.Select(one => one.Name).ToList();
        var extra = student.Extra ?? [];

        // The totals of the subjects come from the marks that are there, so a half-year card shows its own percentages while the final exam is
        // still open. The marks are locked once the class is finalised, so a final card shows the same totals.
        var entered = subjects
            .Select(subject => new SubjectInput(subject.Subject, [.. subject.Papers.Where(paper => paper.Mark.Status != PaperStatus.NotEntered)]))
            .Where(subject => subject.Papers.Count > 0)
            .ToList();
        var totals = ResultCalculator.Work(entered, passX100, grades).Subjects.ToDictionary(one => one.Subject, one => one.PercentX100);
        var rows = subjects.Select(subject => Row(subject.Subject, names, subject.Papers.ToDictionary(paper => paper.Exam), extra, totals, grades)).ToList();

        // A subject that is only marked in an exam with no share still shows its mark.
        foreach (var only in extra.Select(one => one.Subject).Distinct().Where(name => subjects.All(subject => subject.Subject != name)))
        {
            rows.Add(Row(only, names, [], extra, totals, grades));
        }

        var complete = output is not null && (output.Missing.Count == 0 || !draft);
        var result = !complete
            ? null
            : output!.Outcome switch
            {
                ResultOutcome.NoResult => "No result",
                ResultOutcome.Pass => "Pass",
                _ => "Fail",
            };

        return new ReportCardData(
            facts.School, facts.Logo, facts.Year, facts.Section, facts.Style, draft, facts.Chosen.Name, names, student.Name, student.NameHindi,
            student.AdmissionNo, student.RollNo, student.Father, student.Mother, student.Photo, rows,
            complete && output!.PercentX100 is { } overall ? WorkOutResultsAction.Percent(overall) + "%" : null, complete ? output!.Grade : null, result,
            draft ? null : Decision(kept, output), student.Activities, student.Remark,
            days.GetValueOrDefault(student.EnrolmentId, NotMarked), facts.Hindi, student.EnrolmentId, !complete);
    }

    private static CardSubject Row(
        string subject, List<string> names, Dictionary<string, PaperInput> papers, IReadOnlyList<CardExtra> extra,
        Dictionary<string, int?> totals, GradeScale grades)
    {
        var total = totals.GetValueOrDefault(subject);

        return new CardSubject(
            subject,
            [.. names.Select(name => Cell(
                papers.GetValueOrDefault(name) ?? extra.FirstOrDefault(one => one.Subject == subject && one.Paper.Exam == name)?.Paper, grades))],
            total is { } percent ? WorkOutResultsAction.Percent(percent) + "%" : null,
            total is { } value ? grades.For(value).Grade : null);
    }

    // A decision of the principal wins. Without one, the suggestion stands.
    private static string? Decision(SavedDecision? kept, ResultOutput? output) =>
        (kept?.Decision, output?.Suggestion) switch
        {
            ("PROMOTE", _) or (null, ResultSuggestion.Promote) => "Promoted to the next class",
            ("REPEAT", _) or (null, ResultSuggestion.Repeat) => "To repeat the class",
            _ => null,
        };

    /// <summary>How a mark is written on the card: "72 / 100", "Absent", "Medical" or "-".</summary>
    internal static CardCell Cell(PaperInput? paper, GradeScale grades)
    {
        if (paper is null)
        {
            return new CardCell("-", null);
        }

        var (mark, max) = (paper.Mark, paper.MaxX100);

        return mark.Status switch
        {
            PaperStatus.Medical => new CardCell("Medical", null),
            PaperStatus.NotEntered => new CardCell("-", null),
            PaperStatus.Absent => new CardCell("Absent", grades.For(0).Grade),
            _ => new CardCell(
                $"{Number(mark.MarksX100 + mark.GraceX100)} / {Number(max)}",
                grades.For((int)((2L * (mark.MarksX100 + mark.GraceX100) * 10000 + max) / (2L * max))).Grade),
        };
    }

    private static string Number(int x100) => (x100 / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// The attendance line of a card: "50% (absent 0 of 1 day, 1 half day)". Half days are said when there are any. With Hindi on
    /// the same line follows in Hindi after a slash, as the school's name does.
    /// </summary>
    public static string AttendanceWords(int percent, int absent, int half, int days, bool hindi)
    {
        var english = $"{percent}% (absent {absent} of {days} {(days == 1 ? "day" : "days")}"
            + (half > 0 ? $", {half} half {(half == 1 ? "day" : "days")}" : string.Empty) + ")";

        if (!hindi)
        {
            return english;
        }

        var hindiWords = $"{percent}% (अनुपस्थित {absent} / {days} दिन"
            + (half > 0 ? $", {half} {(half == 1 ? "आधा दिन" : "आधे दिन")}" : string.Empty) + ")";
        return $"{english} / {hindiWords}";
    }

    private Dictionary<long, string> Days(CardFacts facts, long sectionId)
    {
        var found = new Dictionary<long, string>();
        var rules = attendance.Rules();
        var tracks = rules.IsSuccess
            ? attendance.Tracks(new ReportPeriod(facts.YearFrom, facts.YearTo), null, sectionId)
            : Result.Failure<IReadOnlyList<AttendanceTrack>>(rules.Error!);

        if (!rules.IsSuccess || !tracks.IsSuccess)
        {
            return found;
        }

        foreach (var track in tracks.Value)
        {
            var counted = track.Marks
                .Where(mark => rules.Value.Calendar.IsSchoolDay(mark.Day, forStudents: true) && mark.Day >= track.JoinedOn
                    && (track.LeftOn is not { } left || mark.Day <= left))
                .ToList();

            if (AttendancePercent.Of(counted, rules.Value.Calendar) is { } percent)
            {
                var absent = counted.Count(mark => mark.Status == AttendanceStatus.Absent);
                var half = counted.Count(mark => mark.Status == AttendanceStatus.HalfDay);
                found[track.EnrolmentId] = AttendanceWords(percent, absent, half, counted.Count, facts.Hindi);
            }
        }

        return found;
    }
}

public interface IReportCardPaper
{
    /// <summary>One card on each A4 page, in the order given. Slow, so it is not called on the screen's thread.</summary>
    TestPrint Print(IReadOnlyList<ReportCardData> cards, string printer);
}

/// <summary>Prints report cards on this PC's printer. It changes nothing, so it works without a key (RULE-16).</summary>
public sealed class PrintReportCardsAction(IPcSettings pc, IReportCardPaper paper) : IAction
{
    public const string NoCards = "Choose at least one student.";

    public static Permission Permission => ReportCardAccess.View;

    public async Task<Result<TestPrint>> RunAsync(CurrentUser user, IReadOnlyList<ReportCardData> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        var allowed = RolePermissions.Check(user, Permission, LicenceUse.Export);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<TestPrint>(allowed.Error!);
        }

        if (cards.Count == 0)
        {
            return Result.Failure<TestPrint>(new AppError(AppErrorKind.Input, NoCards));
        }

        return await Task.Run(() =>
        {
            var here = pc.Read();

            return string.IsNullOrWhiteSpace(here.Printer)
                ? Result.Success(new TestPrint(false, PrintReceiptAction.NoPrinter))
                : Result.Success(paper.Print(cards, here.Printer));
        });
    }
}
