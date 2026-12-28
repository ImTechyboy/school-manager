using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>Reads what the report cards need besides the marks (UI-33, TASK-065). It saves nothing.</summary>
public sealed class ReportCardStore(DbConnectionFactory connections, IClock clock) : IReportCardStore
{
    public const string NoClass = "That class was not found.";

    public const string NoExam = "That exam is not set up for this class.";

    public const string NotYours = "This class is not yours.";

    private const string ClassOf = "l.name || ifnull(' ' || t.name, '')";

    // A teacher's own sections are the ones they teach or are the class teacher of (DEC-122).
    private const string Own = """
        (@teacher IS NULL OR EXISTS (SELECT 1 FROM app_user u WHERE u.id = @teacher AND u.staff_id IS NOT NULL
            AND (o.class_teacher_id = u.staff_id OR EXISTS (SELECT 1 FROM section_teacher q WHERE q.class_section_id = o.id AND q.staff_id = u.staff_id))))
        """;

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IReadOnlyList<CardClass>> Classes(long? teacherUserId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var sections = Query<(long Id, string Name, string Style, long Level, long? Stream, long Year)>(
            unit,
            $"""
            SELECT o.id, {ClassOf} || ' ' || o.name, l.result_style, o.class_level_id, o.stream_id, o.academic_year_id
            FROM class_section o JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
            JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
            WHERE {Own}
            ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, o.id;
            """,
            new { teacher = teacherUserId }).ToList();
        var exams = Query<(long ExamId, string Name, long Level, long? Stream, long Year)>(
                unit,
                """
                SELECT e.id, e.name, k.class_level_id, k.stream_id, e.academic_year_id FROM exam_class k JOIN exam e ON e.id = k.exam_id
                ORDER BY e.sort_order, e.id;
                """)
            .ToList();

        IReadOnlyList<CardClass> list = [.. sections
            .Select(section => new CardClass(
                section.Id, section.Name, StyleOf(section.Style),
                [.. exams.Where(exam => exam.Level == section.Level && exam.Stream == section.Stream && exam.Year == section.Year)
                    .Select(exam => new CardExam(exam.ExamId, exam.Name))]))
            .Where(one => one.Exams.Count > 0)];

        return Result.Success(list);
    });

    public Result<CardFacts> ReadFacts(long sectionId, long examId, long? teacherUserId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var section = Query<(string Name, string Style, long Level, long? Stream, long Year, string Label, string From, string To)>(
                unit,
                $"""
                SELECT {ClassOf} || ' ' || o.name, l.result_style, o.class_level_id, o.stream_id, o.academic_year_id, w.label, w.start_date, w.end_date
                FROM class_section o JOIN academic_year w ON w.id = o.academic_year_id
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                WHERE o.id = @sectionId AND {Own};
                """,
                new { sectionId, teacher = teacherUserId })
            .Select(row => ((string, string, long, long?, long, string, string, string)?)row).FirstOrDefault();

        if (section is null)
        {
            var exists = Query<long>(unit, "SELECT count(*) FROM class_section WHERE id = @sectionId;", new { sectionId }).Single() > 0;

            return Result.Failure<CardFacts>(new AppError(exists ? AppErrorKind.Permission : AppErrorKind.Rule, exists ? NotYours : NoClass));
        }

        var (name, style, level, stream, year, label, from, to) = section.Value;
        var exams = Query<(long ExamId, string Name, long Share)>(
                unit,
                """
                SELECT e.id, e.name, k.share_percent FROM exam_class k JOIN exam e ON e.id = k.exam_id
                WHERE e.academic_year_id = @year AND k.class_level_id = @level AND ifnull(k.stream_id, 0) = ifnull(@stream, 0)
                ORDER BY e.sort_order, e.id;
                """,
                new { year, level, stream })
            .ToList();

        var found = exams.FindIndex(one => one.ExamId == examId);

        if (found < 0)
        {
            return Result.Failure<CardFacts>(new AppError(AppErrorKind.Rule, NoExam));
        }

        var chosen = exams[found];

        if (ReceiptRepository.School(unit) is not { } school)
        {
            return Result.Failure<CardFacts>(new AppError(AppErrorKind.Rule, "Finish the school's setup first."));
        }

        var logo = school.LogoId is { } logoId
            ? Query<byte[]>(unit, "SELECT content FROM attachment WHERE id = @logoId;", new { logoId }).FirstOrDefault()
            : null;
        var remarks = Query<(long Enrolment, string Remark)>(
                unit, "SELECT enrolment_id, remark FROM report_remark WHERE exam_id = @examId;", new { examId })
            .ToDictionary(row => row.Enrolment, row => row.Remark);
        var activities = Query<(long Enrolment, string Subject, string Grade)>(
                unit,
                """
                SELECT g.enrolment_id, b.name, g.grade FROM activity_grade g JOIN class_subject c ON c.id = g.class_subject_id
                JOIN subject b ON b.id = c.subject_id WHERE g.exam_id = @examId ORDER BY c.sort_order, b.name;
                """,
                new { examId })
            .ToLookup(row => row.Enrolment, row => new CardActivity(row.Subject, row.Grade));
        var parents = Query<(long Student, string Relation, string Name)>(
                unit,
                """
                SELECT g.student_id, g.relation, g.full_name FROM guardian g
                WHERE g.relation IN ('FATHER', 'MOTHER') AND g.student_id IN (SELECT e.student_id FROM enrolment e WHERE e.class_section_id = @sectionId)
                ORDER BY g.id;
                """,
                new { sectionId })
            .ToLookup(row => row.Student);
        var students = Query<(long Enrolment, long Student, long? Roll, string Name, string? Hindi, string AdmissionNo, long? Photo)>(
                unit,
                """
                SELECT e.id, s.id, e.roll_no, s.full_name, s.name_hindi, s.admission_no, s.photo_id
                FROM enrolment e JOIN student s ON s.id = e.student_id
                WHERE e.class_section_id = @sectionId AND e.left_on IS NULL AND s.status = 'ACTIVE'
                ORDER BY ifnull(e.roll_no, 1000000), s.full_name, e.id;
                """,
                new { sectionId })
            .Select(row => new CardStudent(
                row.Enrolment, row.Student, row.Roll is { } roll ? (int)roll : null, row.Name, row.Hindi, row.AdmissionNo,
                parents[row.Student].FirstOrDefault(one => one.Relation == "FATHER").Name,
                parents[row.Student].FirstOrDefault(one => one.Relation == "MOTHER").Name,
                row.Photo is { } photo ? Query<byte[]>(unit, "SELECT content FROM attachment WHERE id = @photo;", new { photo }).FirstOrDefault() : null,
                remarks.GetValueOrDefault(row.Enrolment), [.. activities[row.Enrolment]]))
            .ToList();

        return Result.Success(new CardFacts(
            school, logo, label, Date(from), Date(to), name, StyleOf(style),
            [.. exams.Where(one => one.Share > 0).Select(one => new CardExam(one.ExamId, one.Name))],
            new CardExam(chosen.ExamId, chosen.Name), students, unit.Settings.Get(Settings.ReceiptHindi)));
    });

    private static ResultStyle StyleOf(string style) => style switch
    {
        "MARKS" => ResultStyle.Marks,
        "GRADES" => ResultStyle.Grades,
        _ => ResultStyle.Both,
    };

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);
}
