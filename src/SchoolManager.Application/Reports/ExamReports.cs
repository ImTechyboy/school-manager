using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Application.Reports;

/// <summary>
/// The Exams group of UI-40 (TASK-069): the class result sheet and the subject averages of a section for an exam. Both are made from
/// the report cards of the section, so every number is the one that the cards print. A medical paper is left out of a subject, an Absent
/// paper counts as 0, and there are no ranks.
/// </summary>
public sealed class ExamReportsAction(IReportStore store, ReadReportCardsAction cards, ReadReportCardClassesAction classes, IResultsStore results) : IAction
{
    /// <summary>The choice "Whole year" in the list of exams: the subject totals over all exams, as the cards print them.</summary>
    public const long WholeYear = 0;

    public const string ChooseExam = "Choose a class and an exam.";

    public const string DraftNote = "These results are not final yet: the class has not been finalised.";

    public const string LeftOut = "Medical papers are left out of a subject, and an Absent paper counts as 0.";

    public static Permission Permission => new(Area.Marks, Verb.Export);

    /// <summary>The sections that have an exam, to choose from.</summary>
    public Task<Result<IReadOnlyList<CardClass>>> ChoicesAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess ? classes.RunAsync(user) : Task.FromResult(Result.Failure<IReadOnlyList<CardClass>>(allowed.Error!));
    }

    public async Task<Result<ReportTable>> RunAsync(CurrentUser user, ReportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.Kind is not (ReportKind.ClassResults or ReportKind.SubjectAverages))
        {
            throw new ArgumentException($"{request.Kind} is not an exam report.", nameof(request));
        }

        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<ReportTable>(allowed.Error!);
        }

        if (request.SectionId is not { } section || request.ExamId is not { } exam)
        {
            return FeeSetupAccess.Wrong<ReportTable>(ChooseExam);
        }

        var head = await Task.Run(store.Head);

        if (!head.IsSuccess)
        {
            return Result.Failure<ReportTable>(head.Error!);
        }

        // The totals of the whole year do not depend on the exam that the cards are made for, so the last exam of the section serves.
        var cardExam = exam;

        if (exam == WholeYear)
        {
            var list = await classes.RunAsync(user);

            if (!list.IsSuccess)
            {
                return Result.Failure<ReportTable>(list.Error!);
            }

            cardExam = list.Value.FirstOrDefault(one => one.SectionId == section)?.Exams.LastOrDefault()?.ExamId ?? WholeYear;

            if (cardExam == WholeYear)
            {
                return FeeSetupAccess.Wrong<ReportTable>(ChooseExam);
            }
        }

        var made = await cards.RunAsync(user, section, cardExam);

        if (!made.IsSuccess)
        {
            return Result.Failure<ReportTable>(made.Error!);
        }

        var whole = exam == WholeYear;
        var scale = made.Value[0].Style == ResultStyle.Marks ? null : await Task.Run(() => results.ReadInputs(section));

        if (scale is { IsSuccess: false })
        {
            return Result.Failure<ReportTable>(scale.Error!);
        }

        var grades = scale is null ? null : GradeScale.Of(scale.Value.Grades);

        return Result.Success(request.Kind == ReportKind.ClassResults
            ? Sheet(head.Value, made.Value, whole)
            : Averages(head.Value, made.Value, whole, grades));
    }

    // One row for each student in roll order. For the whole year: the subject totals, the overall percentage and the result, as the card prints
    // them. For one exam: what each student got in that exam, as the cell of the card shows it.
    private static ReportTable Sheet(ReportHead head, IReadOnlyList<ReportCardData> list, bool whole)
    {
        var first = list[0];
        var subjects = SubjectNames(list);
        var showPercent = whole && first.Style != ResultStyle.Grades;
        List<ReportColumn> columns = [new("Roll no.", 7, true), new("Student", 20), .. subjects.Select(name => new ReportColumn(name, 13))];

        if (showPercent)
        {
            columns.Add(new ReportColumn("Percent", 11));
        }

        if (whole)
        {
            columns.Add(new ReportColumn("Grade", 9));
            columns.Add(new ReportColumn("Result", 14));
        }

        var at = first.Exams.ToList().IndexOf(first.ExamName);
        var rows = new List<ReportRow>();

        foreach (var card in list)
        {
            var cells = new List<object?> { card.RollNo, card.Name };
            cells.AddRange(subjects.Select(name => whole
                ? Total(card.Subjects.FirstOrDefault(one => one.Name == name), first.Style)
                : Written(card.Subjects.FirstOrDefault(one => one.Name == name), at, first.Style)));

            if (showPercent)
            {
                cells.Add(card.OverallPercent ?? "-");
            }

            if (whole)
            {
                cells.Add(card.OverallGrade ?? "-");
                cells.Add(card.Result ?? ReportCardWords.NotAllMarks);
            }

            rows.Add(new ReportRow(cells));
        }

        return new ReportTable("Class result sheet", About(first, whole), head, columns, rows, Permission) { Notes = Notes(first, list.Count) };
    }

    // How a subject total is written, as in the card: the percentage, the grade, or both.
    private static string Total(CardSubject? subject, ResultStyle style) => (subject?.Percent, subject?.Grade, style) switch
    {
        (null, _, _) => "-",
        (var percent, _, ResultStyle.Marks) => percent!,
        (_, var grade, ResultStyle.Grades) => grade ?? "-",
        (var percent, var grade, _) => grade is null ? percent! : $"{percent} {grade}",
    };

    // The cell of the chosen exam, written as the card writes it: the marks, the grade, or both.
    private static string Written(CardSubject? subject, int at, ResultStyle style)
    {
        var cell = subject is not null && at >= 0 && at < subject.Exams.Count ? subject.Exams[at] : null;

        // An absent paper is written in words, as on the report card, whatever the grade of 0 is.
        return (cell, style) switch
        {
            (null, _) => "-",
            ({ Marks: "Absent" }, _) => "Absent",
            (_, ResultStyle.Marks) => cell.Marks,
            (_, ResultStyle.Grades) => cell.Grade ?? cell.Marks,
            _ => cell.Grade is null ? cell.Marks : $"{cell.Marks} {cell.Grade}",
        };
    }

    // The average, the highest and the lowest total of each subject over the students that have one. With grades, the grade of that
    // percentage stands beside it, on the scale of the card.
    private static ReportTable Averages(ReportHead head, IReadOnlyList<ReportCardData> list, bool whole, GradeScale? grades)
    {
        var first = list[0];
        var at = first.Exams.ToList().IndexOf(first.ExamName);
        var rows = new List<ReportRow>();

        foreach (var name in SubjectNames(list))
        {
            var totals = list
                .Select(card => card.Subjects.FirstOrDefault(one => one.Name == name))
                .Select(subject => whole ? (subject?.Percent is { } percent ? Whole(percent) : (int?)null) : OfCell(subject, at))
                .Where(percent => percent is not null)
                .Select(percent => percent!.Value)
                .ToList();

            rows.Add(totals.Count == 0
                ? new ReportRow([name, 0, "-", "-", "-"])
                : new ReportRow([
                    name, totals.Count, Text((int)((2L * totals.Sum() + totals.Count) / (2L * totals.Count)), grades), Text(totals.Max(), grades), Text(totals.Min(), grades)]));
        }

        ReportColumn[] columns = [new("Subject", 24), new("Students", 10, true), new("Average", 14), new("Highest", 14), new("Lowest", 14)];

        return new ReportTable("Subject averages", About(first, whole), head, columns, rows, Permission) { Notes = Notes(first, list.Count) };
    }

    // The percentage of one cell: Absent is 0, a medical paper or a mark that is not there is left out.
    private static int? OfCell(CardSubject? subject, int at)
    {
        var cell = subject is not null && at >= 0 && at < subject.Exams.Count ? subject.Exams[at] : null;

        if (cell is null)
        {
            return null;
        }

        if (cell.Marks == "Absent")
        {
            return 0;
        }

        var parts = cell.Marks.Split(" / ");

        return parts.Length == 2
            && decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var got)
            && decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var max) && max > 0
                ? (int)Math.Round(got * 10000m / max, MidpointRounding.AwayFromZero)
                : null;
    }

    // The subjects of the class in the order of the first card that has them.
    private static List<string> SubjectNames(IReadOnlyList<ReportCardData> list) =>
        [.. list.SelectMany(card => card.Subjects.Select(subject => subject.Name)).Distinct()];

    private static string About(ReportCardData card, bool whole) => $"{card.Section}, {(whole ? "Whole year" : card.ExamName)}, {card.Year}";

    private static IReadOnlyList<string> Notes(ReportCardData card, int students) =>
        [.. card.Draft ? new[] { DraftNote } : [], LeftOut, students == 1 ? "1 student." : $"{students.ToString(CultureInfo.InvariantCulture)} students."];

    // "66.00%" as hundredths of a percent, the way the results keep it.
    private static int Whole(string percent) =>
        (int)Math.Round(decimal.Parse(percent.TrimEnd('%'), CultureInfo.InvariantCulture) * 100m, MidpointRounding.AwayFromZero);

    private static string Text(int percentX100, GradeScale? grades) =>
        WorkOutResultsAction.Percent(percentX100) + "%" + (grades is null ? "" : " " + grades.For(percentX100).Grade);
}
