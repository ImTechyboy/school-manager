using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Data.Repositories;

/// <summary>What the attendance reports and the profile read (TASK-055).</summary>
public sealed partial class AttendanceStore
{
    private const string TrackColumns = """
        e.id AS EnrolmentId, s.id AS StudentId, s.full_name AS Name, e.roll_no AS Roll,
            ifnull(l.name || ifnull(' ' || t.name, '') || ' ' || o.name, '') AS Class, y.label AS Year,
            e.joined_on AS JoinedOn, e.left_on AS LeftOn, p.full_name AS Parent, p.phone AS Phone
        """;

    private const string TrackTables = """
        FROM enrolment e JOIN student s ON s.id = e.student_id
        JOIN academic_year y ON y.id = e.academic_year_id
        JOIN class_section o ON o.id = e.class_section_id JOIN class_level l ON l.id = o.class_level_id
        LEFT JOIN stream t ON t.id = o.stream_id
        LEFT JOIN guardian p ON p.id = (SELECT x.id FROM guardian x WHERE x.student_id = s.id ORDER BY x.is_primary DESC, x.id LIMIT 1)
        """;

    public Result<IReadOnlyList<AttendanceTrack>> Tracks(ReportPeriod period, long? classId, long? sectionId)
    {
        ArgumentNullException.ThrowIfNull(period);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var rows = Query<TrackRow>(
                    unit,
                    $"""
                    SELECT {TrackColumns} {TrackTables}
                    WHERE y.start_date <= @to AND y.end_date >= @from AND e.joined_on <= @to AND (e.left_on IS NULL OR e.left_on >= @from)
                        AND (@classId IS NULL OR o.class_level_id = @classId) AND (@sectionId IS NULL OR o.id = @sectionId)
                    ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, e.roll_no IS NULL, e.roll_no, s.full_name COLLATE NOCASE, e.id;
                    """,
                    new { from = Text(period.From), to = Text(period.To), classId, sectionId })
                .ToList();

            return Result.Success(Tracked(unit, rows, Text(period.From), Text(period.To)));
        });
    }

    public Result<IReadOnlyList<AttendanceTrack>> OfStudent(long studentId, long? teacherId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (teacherId is not null && !unit.Settings.Get(Settings.TeacherLogins))
        {
            return Result.Failure<IReadOnlyList<AttendanceTrack>>(TeacherScope.Off());
        }

        // A teacher sees the sections where they are the class teacher or take a subject, and nothing else.
        var rows = Query<TrackRow>(
                unit,
                $"""
                SELECT {TrackColumns} {TrackTables} WHERE s.id = @studentId
                    AND (@teacherId IS NULL OR EXISTS (SELECT 1 FROM app_user u WHERE u.id = @teacherId AND u.staff_id IS NOT NULL
                        AND (o.class_teacher_id = u.staff_id
                            OR EXISTS (SELECT 1 FROM section_teacher k WHERE k.class_section_id = o.id AND k.staff_id = u.staff_id))))
                ORDER BY y.start_date DESC, e.id DESC;
                """,
                new { studentId, teacherId })
            .ToList();

        if (teacherId is not null && rows.Count == 0)
        {
            return Result.Failure<IReadOnlyList<AttendanceTrack>>(new AppError(AppErrorKind.Rule, "This student was not found."));
        }

        return Result.Success(Tracked(unit, rows, null, null));
    });

    // One read for the marks of all of them, in the dates asked for (all of them if none).
    private static IReadOnlyList<AttendanceTrack> Tracked(UnitOfWork unit, List<TrackRow> rows, string? from, string? to)
    {
        var marks = rows.Count == 0
            ? new Dictionary<long, List<DayMark>>()
            : Query<(long Enrolment, string Day, string Status)>(
                    unit,
                    """
                    SELECT a.enrolment_id, g.attendance_date, a.status FROM student_attendance a
                    JOIN attendance_register g ON g.id = a.register_id
                    WHERE a.enrolment_id IN @ids AND (@from IS NULL OR g.attendance_date >= @from) AND (@to IS NULL OR g.attendance_date <= @to)
                    ORDER BY g.attendance_date;
                    """,
                    new { ids = rows.Select(row => row.EnrolmentId).ToList(), from, to })
                .GroupBy(mark => mark.Enrolment)
                .ToDictionary(group => group.Key, group => group.Select(mark => new DayMark(Date(mark.Day), AttendanceStatusText.FromCode(mark.Status))).ToList());

        return
        [
            .. rows.Select(row => new AttendanceTrack(
                row.EnrolmentId, row.StudentId, row.Name, row.Roll is { } roll ? (int)roll : null, row.Class, row.Year, Date(row.JoinedOn),
                row.LeftOn is null ? null : Date(row.LeftOn), row.Parent, row.Phone, marks.GetValueOrDefault(row.EnrolmentId) ?? [])),
        ];
    }

    // A class with settable properties, so that a read of no rows needs no types from the reader.
    private sealed class TrackRow
    {
        public long EnrolmentId { get; set; }

        public long StudentId { get; set; }

        public string Name { get; set; } = string.Empty;

        public long? Roll { get; set; }

        public string Class { get; set; } = string.Empty;

        public string Year { get; set; } = string.Empty;

        public string JoinedOn { get; set; } = string.Empty;

        public string? LeftOn { get; set; }

        public string? Parent { get; set; }

        public string? Phone { get; set; }
    }
}
