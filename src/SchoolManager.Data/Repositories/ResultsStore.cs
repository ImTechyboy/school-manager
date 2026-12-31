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
        var students = Query<(long Enrolment, long? Roll, string Name)>(
            unit,
            """
            SELECT e.id, e.roll_no, s.full_name FROM enrolment e JOIN student s ON s.id = e.student_id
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
            (int?)student.Roll,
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

        // The remarks of the last exam lock with the results, so the page says how many students have none (Issue 247).
        var noRemark = Query<long>(
            unit,
            """
            SELECT count(*) FROM enrolment e JOIN student s ON s.id = e.student_id
            WHERE e.class_section_id = @sectionId AND e.left_on IS NULL AND s.status = 'ACTIVE'
              AND NOT EXISTS (
                SELECT 1 FROM report_remark r WHERE r.enrolment_id = e.id AND r.exam_id = (
                    SELECT x.id FROM class_section o JOIN exam x ON x.academic_year_id = o.academic_year_id
                    JOIN exam_class k ON k.exam_id = x.id AND k.class_level_id = o.class_level_id AND ifnull(k.stream_id, 0) = ifnull(o.stream_id, 0)
                    WHERE o.id = @sectionId ORDER BY x.sort_order DESC, x.id DESC LIMIT 1));
            """,
            new { sectionId }).Single();

        return Result.Success(new ResultInputs(section.Value.Item1, pass, grades, list) { NoRemark = (int)noRemark });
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
                var was = Query<(string Detail, long Version, long? Percent, string? Grade, string Outcome, string Suggestion, string? Decision)>(
                        unit,
                        "SELECT detail_json, row_version, percent_x100, grade, outcome, suggestion, decision FROM final_result WHERE enrolment_id = @id;",
                        new { id = item.EnrolmentId })
                    .Select(row => ((string, long, long?, string?, string, string, string?)?)row).FirstOrDefault();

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
                            detail_json = @detail, updated_at = @now, updated_by = @user, row_version = row_version + 1,
                            decision = CASE WHEN suggestion = @suggestion THEN decision END,
                            decision_reason = CASE WHEN suggestion = @suggestion THEN decision_reason END,
                            decided_by = CASE WHEN suggestion = @suggestion THEN decided_by END
                        WHERE enrolment_id = @id;
                        """,
                        values, unit.Transaction);
                }

                work.History.Add(user, new HistoryEntry(
                    was is null ? "ADD" : "EDIT", "final_result", item.EnrolmentId,
                    OldValues: was is null ? null : Shown(
                        item.Name, was.Value.Item3 is { } before ? (int)before : null, was.Value.Item4, was.Value.Item5, was.Value.Item6, PassLine(was.Value.Item1), was.Value.Item7),
                    NewValues: Shown(
                        item.Name, output.PercentX100, output.Grade,
                        output.Outcome switch { ResultOutcome.Pass => "PASS", ResultOutcome.Fail => "FAIL", _ => "NO_RESULT" },
                        values.suggestion, output.PassX100 / 100, was is { } stay && stay.Item6 == values.suggestion ? stay.Item7 : null)));
                changed++;
            }

            work.Commit();
            return Result.Success(changed);
        });
    }

    public const string NotWorkedOut = "The result of this student is not worked out yet.";
    public const string NeedsReason = "Give a reason to change the suggestion.";

    private const string ClassOf = "l.name || ifnull(' ' || t.name, '')";

    public Result<IReadOnlyList<ResultClass>> Classes() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<ResultClass> list = Query<(long Id, string Name)>(
                unit,
                $"""
                SELECT o.id, {ClassOf} || ' ' || o.name FROM class_section o JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                WHERE EXISTS (SELECT 1 FROM exam_class k JOIN exam e ON e.id = k.exam_id AND e.academic_year_id = o.academic_year_id
                    WHERE k.class_level_id = o.class_level_id AND ifnull(k.stream_id, 0) = ifnull(o.stream_id, 0))
                ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, o.id;
                """)
            .Select(row => new ResultClass(row.Id, row.Name)).ToList();

        return Result.Success(list);
    });

    public Result<SavedResults> ReadSaved(long sectionId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var section = Query<(string Name, string Class, long Level, long? Stream, long Year)>(
            unit,
            $"""
            SELECT {ClassOf} || ' ' || o.name, {ClassOf}, o.class_level_id, o.stream_id, o.academic_year_id
            FROM class_section o JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id WHERE o.id = @sectionId;
            """,
            new { sectionId }).Select(row => ((string, string, long, long?, long)?)row).FirstOrDefault();

        if (section is null)
        {
            return Result.Failure<SavedResults>(new AppError(AppErrorKind.Rule, NoClass));
        }

        var (name, className, level, stream, year) = section.Value;
        var total = Query<long>(
            unit,
            """
            SELECT ifnull(sum(k.share_percent), 0) FROM exam_class k JOIN exam e ON e.id = k.exam_id
            WHERE e.academic_year_id = @year AND k.class_level_id = @level AND ifnull(k.stream_id, 0) = ifnull(@stream, 0);
            """,
            new { year, level, stream }).Single();
        var rows = Query<(long Enrolment, string? Decision, string? Reason, long Paise, long Final, string? Suggestion, string? Outcome, long? Percent, string? Grade, string? Detail)>(
            unit,
            """
            SELECT e.id, f.decision, f.decision_reason,
                ifnull((SELECT sum(b.net_paise - b.paid_paise) FROM v_charge_balance b
                    WHERE b.student_id = e.student_id AND b.source <> 'LATE_FINE' AND b.due_date <= @today AND b.net_paise > b.paid_paise), 0),
                f.finalised_at IS NOT NULL, f.suggestion, f.outcome, f.percent_x100, f.grade, f.detail_json
            FROM enrolment e LEFT JOIN final_result f ON f.enrolment_id = e.id WHERE e.class_section_id = @sectionId;
            """,
            new { sectionId, today = clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }).ToList();

        return Result.Success(new SavedResults(
            name,
            rows.Any(row => row.Final == 1),
            total == 100 || total == 0 ? null : $"{className} shares total {total}%. They must total 100% before results are finalised.",
            rows.ToDictionary(row => row.Enrolment, row => new SavedDecision(
                row.Decision, row.Reason, row.Paise, row.Suggestion,
                row.Outcome is null ? null : new ResultOutput(
                    row.Percent is { } percent ? (int)percent : null, row.Grade,
                    row.Outcome switch { "PASS" => ResultOutcome.Pass, "FAIL" => ResultOutcome.Fail, _ => ResultOutcome.NoResult },
                    row.Suggestion switch { "PROMOTE" => ResultSuggestion.Promote, "REPEAT" => ResultSuggestion.Repeat, _ => ResultSuggestion.PrincipalToDecide },
                    PassLine(row.Detail!) * 100, [], []),
                row.Outcome is null ? null : ScaleOf(row.Detail!)))));
    });

    public Result Decide(long sectionId, long enrolmentId, string? decision, string? reason, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var row = Query<(string Name, string Suggestion, string? Decision, string? Reason, long Final)>(
                unit,
                """
                SELECT s.full_name, f.suggestion, f.decision, f.decision_reason, f.finalised_at IS NOT NULL
                FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id JOIN student s ON s.id = e.student_id
                WHERE f.enrolment_id = @enrolmentId AND e.class_section_id = @sectionId;
                """,
                new { enrolmentId, sectionId }).Select(one => ((string, string, string?, string?, long)?)one).FirstOrDefault();

            if (row is null)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, NotWorkedOut));
            }

            var (student, suggestion, was, wasReason, final) = row.Value;

            if (final == 1)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, Finalised));
            }

            if (decision is not (null or "PROMOTE" or "REPEAT"))
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Input, "Choose Promote or Repeat."));
            }

            if (decision is not null && suggestion != "PRINCIPAL_TO_DECIDE" && decision != suggestion && reason is null)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, NeedsReason));
            }

            if (was == decision && (decision is null || wasReason == reason))
            {
                return Result.Success(true);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                UPDATE final_result SET decision = @decision, decision_reason = @reason, decided_by = @user, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1 WHERE enrolment_id = @enrolmentId;
                """,
                new { decision, reason = decision is null ? null : reason, user = user.Id, now = Now(), enrolmentId }, unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "DECIDE", "final_result", enrolmentId, Reason: decision is null ? null : reason,
                OldValues: new { student, decision = Word(was) }, NewValues: new { student, decision = Word(decision) }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result Finalise(long sectionId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var rows = Query<(long Enrolment, string Name, long Final)>(
                unit,
                """
                SELECT f.enrolment_id, s.full_name, f.finalised_at IS NOT NULL FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id
                JOIN student s ON s.id = e.student_id WHERE e.class_section_id = @sectionId AND e.left_on IS NULL ORDER BY f.enrolment_id;
                """,
                new { sectionId }).ToList();

            if (rows.Count == 0)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, NotWorkedOut));
            }

            if (rows.Any(row => row.Final == 1))
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, Finalised));
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE final_result SET finalised_at = @now, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE enrolment_id IN @ids;",
                new { now = Now(), user = user.Id, ids = rows.Select(row => row.Enrolment).ToArray() }, unit.Transaction);
            SyncLock(unit, sectionId);

            foreach (var row in rows)
            {
                work.History.Add(user, new HistoryEntry("FINALISE", "final_result", row.Enrolment, NewValues: new { student = row.Name }));
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result Unlock(long sectionId, string reason, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var rows = Query<(long Enrolment, string Name)>(
                unit,
                """
                SELECT f.enrolment_id, s.full_name FROM final_result f JOIN enrolment e ON e.id = f.enrolment_id JOIN student s ON s.id = e.student_id
                WHERE e.class_section_id = @sectionId AND f.finalised_at IS NOT NULL ORDER BY f.enrolment_id;
                """,
                new { sectionId }).ToList();

            if (rows.Count == 0)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Rule, "The results of this class are not finalised."));
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE final_result SET finalised_at = NULL, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE enrolment_id IN @ids;",
                new { now = Now(), user = user.Id, ids = rows.Select(row => row.Enrolment).ToArray() }, unit.Transaction);
            SyncLock(unit, sectionId);

            foreach (var row in rows)
            {
                work.History.Add(user, new HistoryEntry("UNLOCK", "final_result", row.Enrolment, Reason: reason, NewValues: new { student = row.Name }));
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    private static string Word(string? decision) => decision switch { "PROMOTE" => "Promote", "REPEAT" => "Repeat", _ => "None" };

    // The exam setup of a class is locked while any section of the class is finalised. The marks are locked for each section by
    // its own finalised results (BUG-387).
    private static void SyncLock(UnitOfWork unit, long sectionId) =>
        unit.Connection.Execute(
            """
            UPDATE exam_class SET is_locked = EXISTS (
                SELECT 1 FROM final_result f JOIN enrolment n ON n.id = f.enrolment_id JOIN class_section p ON p.id = n.class_section_id
                JOIN exam e ON e.id = exam_class.exam_id
                WHERE f.finalised_at IS NOT NULL AND p.academic_year_id = e.academic_year_id
                    AND p.class_level_id = exam_class.class_level_id AND ifnull(p.stream_id, 0) = ifnull(exam_class.stream_id, 0))
            WHERE id IN (
                SELECT k.id FROM class_section o JOIN exam e ON e.academic_year_id = o.academic_year_id
                JOIN exam_class k ON k.exam_id = e.id AND k.class_level_id = o.class_level_id AND ifnull(k.stream_id, 0) = ifnull(o.stream_id, 0)
                WHERE o.id = @sectionId);
            """,
            new { sectionId }, unit.Transaction);

    // The words of a result in the history, the same for the old and the new one (BUG-430, BUG-432).
    private static object Shown(string student, int? percentX100, string? grade, string outcome, string suggestion, int passLine, string? decision) => new
    {
        student,
        percent = percentX100 is { } percent ? WorkOutResultsAction.Percent(percent) : "None",
        grade = grade ?? "None",
        result = outcome switch { "PASS" => "Pass", "FAIL" => "Fail", _ => "No result" },
        suggestion = suggestion switch { "PROMOTE" => "Promote", "REPEAT" => "Repeat", _ => "Principal to decide" },
        passLine = $"{passLine}%",
        decision = Word(decision),
    };

    // The grade names as they were when the result was saved, so a finalised report card keeps them whatever is changed later.
    private static IReadOnlyList<GradeBand>? ScaleOf(string detail)
    {
        using var document = System.Text.Json.JsonDocument.Parse(detail);

        if (!document.RootElement.TryGetProperty("scale", out var scale) || scale.ValueKind != System.Text.Json.JsonValueKind.Array)
        {
            return null;
        }

        var bands = scale.EnumerateArray()
            .Select(band => new GradeBand(band.GetProperty("grade").GetString() ?? string.Empty, band.GetProperty("minimumX100").GetInt32()))
            .ToList();

        return bands.Count == 0 || GradeScale.Check(bands) is not null ? null : bands;
    }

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
