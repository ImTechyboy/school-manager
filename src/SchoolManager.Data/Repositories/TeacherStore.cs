using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Who teaches which section (TBL-15 class_teacher_id and TBL-18), and the classes a teacher login can open.
/// Only the current school year counts: a teacher moved during the year loses the old section at once, and a
/// past year's class is not opened.
/// </summary>
public sealed class TeacherStore(DbConnectionFactory connections, IClock clock) : ITeacherQueries, IClassTeacherStore
{
    private const string NoYear = "The school year is not set up yet.";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IReadOnlyList<TeacherClass>> Classes(long userId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (!unit.Settings.Get(Settings.TeacherLogins))
        {
            return Result.Failure<IReadOnlyList<TeacherClass>>(TeacherScope.Off());
        }

        // Sections where this login's staff member is the class teacher or has a subject, with the students now in it.
        var sections = Query<(long Id, string Name, long Own, long Students)>(
            unit,
            """
            SELECT o.id, l.name || ifnull(' ' || t.name, '') || ' ' || o.name,
                (o.class_teacher_id = u.staff_id),
                (SELECT count(*) FROM enrolment e JOIN student s ON s.id = e.student_id
                 WHERE e.class_section_id = o.id AND e.left_on IS NULL AND s.status = 'ACTIVE')
            FROM app_user u
            JOIN class_section o ON o.class_teacher_id = u.staff_id
                OR EXISTS (SELECT 1 FROM section_teacher k WHERE k.class_section_id = o.id AND k.staff_id = u.staff_id)
            JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
            JOIN class_level l ON l.id = o.class_level_id
            LEFT JOIN stream t ON t.id = o.stream_id
            WHERE u.id = @userId AND u.staff_id IS NOT NULL
            ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, o.id;
            """,
            new { userId }).ToList();
        var subjects = Query<(long SectionId, string Name)>(
            unit,
            """
            SELECT k.class_section_id, s.name FROM section_teacher k
            JOIN app_user u ON u.staff_id = k.staff_id JOIN subject s ON s.id = k.subject_id
            WHERE u.id = @userId ORDER BY s.name;
            """,
            new { userId }).ToLookup(row => row.SectionId, row => row.Name);

        return Result.Success<IReadOnlyList<TeacherClass>>(sections
            .Select(row => new TeacherClass(row.Id, row.Name, (int)row.Students, row.Own == 1, subjects[row.Id].ToList()))
            .ToList());
    });

    public Result<TeacherSetup> ReadTeachers() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        // Those who left are listed too: a section may still name one of them as class teacher (BUG-256).
        var staff = Query<(long Id, string Name, long Login, long Left)>(
                unit,
                """
                SELECT s.id, s.full_name, EXISTS (SELECT 1 FROM app_user u WHERE u.staff_id = s.id AND u.role = 'TEACHER'),
                    s.left_on IS NOT NULL
                FROM staff s ORDER BY s.full_name COLLATE NOCASE, s.id;
                """)
            .Select(row => new ClassStaffChoice(row.Id, row.Name, row.Login == 1, row.Left == 1))
            .ToList();
        var sections = Query<(long Id, string Name, long? Teacher, long Version, long ClassId, long? StreamId)>(
            unit,
            """
            SELECT o.id, l.name || ifnull(' ' || t.name, '') || ' ' || o.name, o.class_teacher_id, o.row_version,
                o.class_level_id, o.stream_id
            FROM class_section o
            JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
            JOIN class_level l ON l.id = o.class_level_id
            LEFT JOIN stream t ON t.id = o.stream_id
            ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, o.id;
            """).ToList();
        var others = Query<(long Id, long SectionId, long StaffId, string Name, long? SubjectId, string? Subject)>(
                unit,
                """
                SELECT k.id, k.class_section_id, k.staff_id, s.full_name, k.subject_id, j.name
                FROM section_teacher k JOIN staff s ON s.id = k.staff_id LEFT JOIN subject j ON j.id = k.subject_id
                ORDER BY j.name IS NULL, j.name, s.full_name COLLATE NOCASE, k.id;
                """)
            .ToLookup(row => row.SectionId, row => new SectionTeacherRow(row.Id, row.StaffId, row.Name, row.SubjectId, row.Subject));
        var classSubjects = Query<(long ClassId, long? StreamId, long Id, string Name)>(
                unit,
                """
                SELECT c.class_level_id, c.stream_id, s.id, s.name FROM class_subject c
                JOIN academic_year w ON w.id = c.academic_year_id AND w.is_current = 1
                JOIN subject s ON s.id = c.subject_id AND s.is_active = 1
                ORDER BY c.sort_order, s.name;
                """)
            .ToList();

        return Result.Success(new TeacherSetup(
            staff,
            sections.Select(row => new SectionTeachers(
                    row.Id, row.Name, row.Teacher, row.Version, others[row.Id].ToList(),
                    classSubjects.Where(one => one.ClassId == row.ClassId && one.StreamId == row.StreamId)
                        .Select(one => new SubjectChoice(one.Id, one.Name)).ToList()))
                .ToList()));
    });

    public Result SetClassTeacher(long sectionId, long version, long? staffId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (CurrentSection(unit, sectionId) is not { } section || section.Version != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (staffId is { } wanted && !Active(unit, wanted))
            {
                return Refuse("Choose a staff member who is still here.");
            }

            if (section.Teacher == staffId)
            {
                return Result.Success(true);
            }

            Execute(
                unit,
                """
                UPDATE class_section
                SET class_teacher_id = @staffId, updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id = @sectionId;
                """,
                new { staffId, now = Now(), user = user.Id, sectionId });
            work.History.Add(user, new HistoryEntry(
                "CLASS_TEACHER", "class_section", sectionId,
                OldValues: new { section = SectionName(unit, sectionId), classTeacher = StaffName(unit, section.Teacher) },
                NewValues: new { section = SectionName(unit, sectionId), classTeacher = StaffName(unit, staffId) }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result AddSectionTeacher(long sectionId, long staffId, long? subjectId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (CurrentSection(unit, sectionId) is null)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (!Active(unit, staffId))
            {
                return Refuse("Choose a staff member who is still here.");
            }

            if (subjectId is { } subject && Count(
                unit,
                """
                SELECT count(*) FROM class_section o JOIN class_subject c ON c.academic_year_id = o.academic_year_id
                    AND c.class_level_id = o.class_level_id AND c.stream_id IS o.stream_id
                JOIN subject j ON j.id = c.subject_id AND j.is_active = 1
                WHERE o.id = @sectionId AND c.subject_id = @subject;
                """,
                new { sectionId, subject }) == 0)
            {
                return Refuse("Choose a subject of this class.");
            }

            if (Count(
                unit,
                "SELECT count(*) FROM section_teacher WHERE class_section_id = @sectionId AND staff_id = @staffId AND subject_id IS @subjectId;",
                new { sectionId, staffId, subjectId }) > 0)
            {
                return Refuse("This teacher already has it.");
            }

            var id = Insert(
                unit,
                """
                INSERT INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by)
                VALUES (@sectionId, @staffId, @subjectId, @now, @user) RETURNING id;
                """,
                new { sectionId, staffId, subjectId, now = Now(), user = user.Id });
            work.History.Add(user, new HistoryEntry(
                "ADD", "section_teacher", id,
                NewValues: new { section = SectionName(unit, sectionId), teacher = StaffName(unit, staffId), subject = SubjectName(unit, subjectId) }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result RemoveSectionTeacher(long id, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var old = Query<(long SectionId, long StaffId, long? SubjectId)>(
                    unit, "SELECT class_section_id, staff_id, subject_id FROM section_teacher WHERE id = @id;", new { id })
                .Select(row => ((long, long, long?)?)row)
                .FirstOrDefault();

            if (old is not { } found)
            {
                return Refuse(ConcurrentChange.Message);
            }

            var recorded = new
            {
                section = SectionName(unit, found.Item1),
                teacher = StaffName(unit, found.Item2),
                subject = SubjectName(unit, found.Item3),
            };
            Execute(unit, "DELETE FROM section_teacher WHERE id = @id;", new { id });
            work.History.Add(user, new HistoryEntry("REMOVE", "section_teacher", id, OldValues: recorded));
            work.Commit();
            return Result.Success(true);
        });
    }

    private static (long Version, long? Teacher)? CurrentSection(UnitOfWork unit, long id) =>
        Query<(long Version, long? Teacher)>(
                unit,
                """
                SELECT o.row_version, o.class_teacher_id FROM class_section o
                JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1 WHERE o.id = @id;
                """,
                new { id })
            .Select(row => ((long, long?)?)row)
            .FirstOrDefault();

    // Names, never numbers, so the history can be read (BUG-262).
    private static string? StaffName(UnitOfWork unit, long? id) =>
        id is null ? null : Query<string>(unit, "SELECT full_name FROM staff WHERE id = @id;", new { id }).FirstOrDefault();

    private static string? SubjectName(UnitOfWork unit, long? id) =>
        id is null ? null : Query<string>(unit, "SELECT name FROM subject WHERE id = @id;", new { id }).FirstOrDefault();

    private static string? SectionName(UnitOfWork unit, long id) =>
        Query<string>(
                unit,
                """
                SELECT l.name || ifnull(' ' || t.name, '') || ' ' || o.name FROM class_section o
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id WHERE o.id = @id;
                """,
                new { id })
            .FirstOrDefault();

    private static bool Active(UnitOfWork unit, long staffId) =>
        Count(unit, "SELECT count(*) FROM staff WHERE id = @staffId AND left_on IS NULL;", new { staffId }) == 1;

    private static Result<bool> Refuse(string message) =>
        Result.Failure<bool>(new AppError(AppErrorKind.Rule, message));

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);

    private static long Count(UnitOfWork unit, string sql, object values) =>
        unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);

    private static void Execute(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static long Insert(UnitOfWork unit, string sql, object values)
    {
        unit.EnsureOpen();
        return unit.Connection.ExecuteScalar<long>(sql, values, unit.Transaction);
    }

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
