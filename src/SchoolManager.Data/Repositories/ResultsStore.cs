using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Data.Repositories;

/// <summary>The worked results of a class (TBL-60). One save is one transaction, and a changed result is one history row.</summary>
public sealed class ResultsStore(DbConnectionFactory connections, IClock clock) : IResultsStore
{
    public const string Finalised = "The results of this class are finalised. They must be unlocked first.";
    public const string NoClass = "That class was not found.";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<ResultInputs> ReadInputs(long sectionId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var section = Query<(string Name, long Year)>(
            unit,
            """
            SELECT l.name || ifnull(' ' || t.name, '') || ' ' || o.name, o.academic_year_id
            FROM class_section o JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id WHERE o.id = @sectionId;
            """,
            new { sectionId }).Select(row => ((string, long)?)row).FirstOrDefault();

        if (section is null)
        {
            return Result.Failure<ResultInputs>(new AppError(AppErrorKind.Rule, NoClass));
        }

        // Every paper of the class, in the order of the exams. An exam with no share does not count.
        var papers = Query<(long ExamSubject, long ClassSubject, string Subject, long Optional, string Exam, long Share, long Max)>(
            unit,
            """
            SELECT s.id, c.id, b.name, c.is_optional, e.name, k.share_percent, s.max_marks_x100
            FROM class_section o JOIN exam e ON e.academic_year_id = o.academic_year_id
            JOIN exam_class k ON k.exam_id = e.id AND k.class_level_id = o.class_level_id AND ifnull(k.stream_id, 0) = ifnull(o.stream_id, 0)
            JOIN exam_subject s ON s.exam_class_id = k.id JOIN class_subject c ON c.id = s.class_subject_id
            JOIN subject b ON b.id = c.subject_id AND b.kind = 'MAIN'
            WHERE o.id = @sectionId AND k.share_percent > 0
            ORDER BY c.sort_order, b.name, c.id, e.sort_order, e.id;
            """,
            new { sectionId }).ToList();
        var students = Query<(long Enrolment, string Name)>(
            unit,
            """
            SELECT e.id, s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id
            WHERE e.class_section_id = @sectionId AND e.left_on IS NULL AND s.status = 'ACTIVE'
            ORDER BY ifnull(e.roll_no, 1000000), s.full_name, e.id;
            """,
            new { sectionId }).ToList();
        var marks = Query<(long Enrolment, long ExamSubject, string Status, long? Marks, long Grace)>(
            unit,
            """
            SELECT m.enrolment_id, m.exam_subject_id, m.status, m.marks_x100, m.grace_x100
            FROM mark m JOIN enrolment e ON e.id = m.enrolment_id WHERE e.class_section_id = @sectionId;
            """,
            new { sectionId }).ToDictionary(row => (row.Enrolment, row.ExamSubject));
        var chosen = Query<(long Enrolment, long ClassSubject)>(
            unit,
            "SELECT y.enrolment_id, y.class_subject_id FROM student_subject y JOIN enrolment e ON e.id = y.enrolment_id WHERE e.class_section_id = @sectionId;",
            new { sectionId }).ToHashSet();
        var grades = Query<(string Grade, long Minimum, string? Remark)>(
                unit, "SELECT grade, min_percent_x100, remark FROM grade_band WHERE grade_scale_id = (SELECT min(id) FROM grade_scale);")
            .Select(row => new GradeBand(row.Grade, (int)row.Minimum, row.Remark)).ToList();
        var pass = unit.Settings.Get(Settings.ExamPassPercent) * 100;

        var list = students.Select(student => new StudentPapers(
            student.Enrolment,
            student.Name,
            [.. papers
                .Where(paper => paper.Optional == 0 || chosen.Contains((student.Enrolment, paper.ClassSubject)))
                .GroupBy(paper => paper.ClassSubject)
                .Select(subject => new SubjectInput(
                    subject.First().Subject,
                    [.. subject.Select(paper => new PaperInput(
                        paper.Exam, (int)paper.Share, (int)paper.Max,
                        marks.TryGetValue((student.Enrolment, paper.ExamSubject), out var mark)
                            ? new PaperMark(StatusOf(mark.Status), (int)(mark.Marks ?? 0), (int)mark.Grace)
                            : new PaperMark(PaperStatus.NotEntered)))]))])).ToList();

        return Result.Success(new ResultInputs(section.Value.Item1, pass, grades, list));
    });

    public Result<int> SaveResults(long sectionId, IReadOnlyList<WorkedResult> results, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(results);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Query<long>(
                unit,
                "SELECT count(*) FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id WHERE e.class_section_id = @sectionId AND f.finalised_at IS NOT NULL;",
                new { sectionId }).Single() > 0)
            {
                return Result.Failure<int>(new AppError(AppErrorKind.Rule, Finalised));
            }

            var changed = 0;

            foreach (var item in results)
            {
                var output = item.Output;
                var was = Query<(string Detail, long Version, long? Percent, string? Grade, string Outcome, string Suggestion)>(
                        unit,
                        "SELECT detail_json, row_version, percent_x100, grade, outcome, suggestion FROM final_result WHERE enrolment_id = @id;",
                        new { id = item.EnrolmentId })
                    .Select(row => ((string, long, long?, string?, string, string)?)row).FirstOrDefault();

                if (was?.Item1 == item.DetailJson)
                {
                    continue;
                }

                var values = new
                {
                    id = item.EnrolmentId,
                    percent = output.PercentX100,
                    grade = output.Grade,
                    outcome = output.Outcome switch { ResultOutcome.Pass => "PASS", ResultOutcome.Fail => "FAIL", _ => "NO_RESULT" },
                    suggestion = output.Suggestion switch
                    {
                        ResultSuggestion.Promote => "PROMOTE",
                        ResultSuggestion.Repeat => "REPEAT",
                        _ => "PRINCIPAL_TO_DECIDE",
                    },
                    detail = item.DetailJson,
                    now = Now(),
                    user = user.Id,
                };

                unit.EnsureOpen();

                if (was is null)
                {
                    unit.Connection.Execute(
                        """
                        INSERT INTO final_result (enrolment_id, percent_x100, grade, outcome, suggestion, detail_json, created_at, created_by)
                        VALUES (@id, @percent, @grade, @outcome, @suggestion, @detail, @now, @user);
                        """,
                        values, unit.Transaction);
                }
                else
                {
                    unit.Connection.Execute(
                        """
                        UPDATE final_result SET percent_x100 = @percent, grade = @grade, outcome = @outcome, suggestion = @suggestion,
                            detail_json = @detail, updated_at = @now, updated_by = @user, row_version = row_version + 1
                        WHERE enrolment_id = @id;
                        """,
                        values, unit.Transaction);
                }

                work.History.Add(user, new HistoryEntry(
                    was is null ? "ADD" : "EDIT", "final_result", item.EnrolmentId,
                    OldValues: was is null ? null : Shown(
                        item.Name, was.Value.Item3 is { } before ? (int)before : null, was.Value.Item4, was.Value.Item5, was.Value.Item6, PassLine(was.Value.Item1)),
                    NewValues: Shown(
                        item.Name, output.PercentX100, output.Grade,
                        output.Outcome switch { ResultOutcome.Pass => "PASS", ResultOutcome.Fail => "FAIL", _ => "NO_RESULT" },
                        values.suggestion, output.PassX100 / 100)));
                changed++;
            }

            work.Commit();
            return Result.Success(changed);
        });
    }

    // The words of a result in the history, the same for the old and the new one (BUG-430, BUG-432).
    private static object Shown(string student, int? percentX100, string? grade, string outcome, string suggestion, int passLine) => new
    {
        student,
        percent = percentX100 is { } percent ? WorkOutResultsAction.Percent(percent) : "None",
        grade = grade ?? "None",
        result = outcome switch { "PASS" => "Pass", "FAIL" => "Fail", _ => "No result" },
        suggestion = suggestion switch { "PROMOTE" => "Promote", "REPEAT" => "Repeat", _ => "Principal to decide" },
        passLine = $"{passLine}%",
    };

    private static int PassLine(string detail)
    {
        using var document = System.Text.Json.JsonDocument.Parse(detail);

        return document.RootElement.TryGetProperty("passX100", out var pass) && pass.ValueKind == System.Text.Json.JsonValueKind.Number ? pass.GetInt32() / 100 : 0;
    }

    private static PaperStatus StatusOf(string status) => status switch
    {
        "SCORED" => PaperStatus.Scored,
        "ABSENT" => PaperStatus.Absent,
        "MEDICAL" => PaperStatus.Medical,
        "RETEST" => PaperStatus.Retest,
        _ => PaperStatus.NotEntered,
    };

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
