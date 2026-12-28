using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Reports;

/// <summary>
/// The Exams group of UI-40 (TASK-069): the class result sheet and the subject averages of a section for an exam. Both are made from
/// the report cards of the section, so every number is the one that the cards print. A medical paper is left out of a subject, an Absent
/// paper counts as 0, and there are no ranks.
/// </summary>
public sealed class ExamReportsAction(IReportStore store, ReadReportCardsAction cards, ReadReportCardClassesAction classes) : IAction
{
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

        var made = await cards.RunAsync(user, section, exam);

        return !made.IsSuccess
            ? Result.Failure<ReportTable>(made.Error!)
            : Result.Success(request.Kind == ReportKind.ClassResults ? Sheet(head.Value, made.Value) : Averages(head.Value, made.Value));
    }

    // One row for each student in roll order: the subject totals, the overall percentage and the result, as the card prints them.
    private static ReportTable Sheet(ReportHead head, IReadOnlyList<ReportCardData> list)
    {
        var first = list[0];
        var subjects = SubjectNames(list);
        var showPercent = first.Style != ResultStyle.Grades;
        List<ReportColumn> columns = [new("Roll no.", 7, true), new("Student", 20), .. subjects.Select(name => new ReportColumn(name, 11))];

        if (showPercent)
        {
            columns.Add(new ReportColumn("Percent", 9));
        }

        columns.Add(new ReportColumn("Grade", 7));
        columns.Add(new ReportColumn("Result", 14));
        var rows = new List<ReportRow>();

        foreach (var card in list)
        {
            var cells = new List<object?> { card.RollNo, card.Name };
            cells.AddRange(subjects.Select(name => Total(card.Subjects.FirstOrDefault(one => one.Name == name), first.Style)));

            if (showPercent)
            {
                cells.Add(card.OverallPercent ?? "-");
            }

            cells.Add(card.OverallGrade ?? "-");
            cells.Add(card.Result ?? ReportCardWords.NotAllMarks);
            rows.Add(new ReportRow(cells));
        }

        return new ReportTable("Class result sheet", About(first), head, columns, rows, Permission) { Notes = Notes(first, list.Count) };
    }

    // How a subject total is written, as in the card: the percentage, the grade, or both.
    private static string Total(CardSubject? subject, ResultStyle style) => (subject?.Percent, subject?.Grade, style) switch
    {
        (null, _, _) => "-",
        (var percent, _, ResultStyle.Marks) => percent!,
        (_, var grade, ResultStyle.Grades) => grade ?? "-",
        (var percent, var grade, _) => grade is null ? percent! : $"{percent} {grade}",
    };

    // The average, the highest and the lowest total of each subject over the students that have one.
    private static ReportTable Averages(ReportHead head, IReadOnlyList<ReportCardData> list)
    {
        var first = list[0];
        var rows = new List<ReportRow>();

        foreach (var name in SubjectNames(list))
        {
            var totals = list
                .Select(card => card.Subjects.FirstOrDefault(one => one.Name == name)?.Percent)
                .Where(percent => percent is not null)
                .Select(percent => Whole(percent!))
                .ToList();

            rows.Add(totals.Count == 0
                ? new ReportRow([name, 0, "-", "-", "-"])
                : new ReportRow([name, totals.Count, Text((int)((2L * totals.Sum() + totals.Count) / (2L * totals.Count))), Text(totals.Max()), Text(totals.Min())]));
        }

        ReportColumn[] columns = [new("Subject", 24), new("Students", 10, true), new("Average", 11), new("Highest", 11), new("Lowest", 11)];

        return new ReportTable("Subject averages", About(first), head, columns, rows, Permission) { Notes = Notes(first, list.Count) };
    }

    // The subjects of the class in the order of the first card that has them.
    private static List<string> SubjectNames(IReadOnlyList<ReportCardData> list) =>
        [.. list.SelectMany(card => card.Subjects.Select(subject => subject.Name)).Distinct()];

    private static string About(ReportCardData card) => $"{card.Section}, {card.ExamName}, {card.Year}";

    private static IReadOnlyList<string> Notes(ReportCardData card, int students) =>
        [.. card.Draft ? new[] { DraftNote } : [], LeftOut, students == 1 ? "1 student." : $"{students.ToString(CultureInfo.InvariantCulture)} students."];

    // "66.00%" as hundredths of a percent, the way the results keep it.
    private static int Whole(string percent) =>
        (int)Math.Round(decimal.Parse(percent.TrimEnd('%'), CultureInfo.InvariantCulture) * 100m, MidpointRounding.AwayFromZero);

    private static string Text(int percentX100) => WorkOutResultsAction.Percent(percentX100) + "%";
}
