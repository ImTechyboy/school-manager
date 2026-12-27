using System.Globalization;
using Dapper;
using SchoolManager.Application.Attendance;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Attendance;

namespace SchoolManager.Data.Repositories;

/// <summary>The registers of the sections, one for each section and day (TBL-43, TBL-44).</summary>
public sealed class AttendanceStore(DbConnectionFactory connections, IClock clock) : IAttendanceStore
{
    private const string Dates = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<AttendanceDayRules> Rules() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var holidays = Query<(string Name, string From, string To, string For)>(
                unit, "SELECT name, from_date, to_date, applies_to FROM holiday;")
            .Select(row => new HolidayRange(
                row.Name, Date(row.From), Date(row.To), row.For is "BOTH" or "STUDENTS", row.For is "BOTH" or "STAFF"))
            .ToList();

        return Result.Success(new AttendanceDayRules(
            new SchoolCalendar(unit.Settings.Get(Settings.WeeklyOffDays), holidays),
            unit.Settings.Get(Settings.AttendanceEditDays)));
    });

    public Result<IReadOnlyList<AttendanceSection>> Sections(long? teacherId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (teacherId is not null && !unit.Settings.Get(Settings.TeacherLogins))
        {
            return Result.Failure<IReadOnlyList<AttendanceSection>>(TeacherScope.Off());
        }

        IReadOnlyList<AttendanceSection> sections = Query<(long Id, string Name)>(
                unit,
                """
                SELECT o.id, l.name || ifnull(' ' || t.name, '') || ' ' || o.name FROM class_section o
                JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                WHERE @teacher IS NULL OR EXISTS (
                    SELECT 1 FROM app_user u WHERE u.id = @teacher AND u.staff_id IS NOT NULL AND (o.class_teacher_id = u.staff_id
                        OR EXISTS (SELECT 1 FROM section_teacher k WHERE k.class_section_id = o.id AND k.staff_id = u.staff_id)))
                ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, o.id;
                """,
                new { teacher = teacherId })
            .Select(row => new AttendanceSection(row.Id, row.Name))
            .ToList();

        return Result.Success(sections);
    });

    public Result<IReadOnlyList<long>> NotMarked(DateOnly today, long? teacherId)
    {
        var sections = Sections(teacherId);

        if (!sections.IsSuccess)
        {
            return Result.Failure<IReadOnlyList<long>>(sections.Error!);
        }

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var marked = Query<long>(
                    unit, "SELECT class_section_id FROM attendance_register WHERE attendance_date = @day;", new { day = Text(today) })
                .ToHashSet();
            IReadOnlyList<long> open = sections.Value.Select(one => one.Id).Where(id => !marked.Contains(id)).ToList();

            return Result.Success(open);
        });
    }

    public Result<AttendanceSheet> Read(long sectionId, DateOnly date, long? teacherId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (Check(unit, sectionId, teacherId) is { } refused)
        {
            return Result.Failure<AttendanceSheet>(refused);
        }

        return Result.Success(Sheet(unit, sectionId, date));
    });

    public Result Save(
        long sectionId, DateOnly date, long version, IReadOnlyList<AttendanceMark> marks, string? reason, long? teacherId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(marks);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Check(unit, sectionId, teacherId) is { } refused)
            {
                return Result.Failure<bool>(refused);
            }

            var sheet = Sheet(unit, sectionId, date);

            if (sheet.Version != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            var chosen = new Dictionary<long, AttendanceStatus>();

            foreach (var mark in marks)
            {
                if (sheet.Students.All(one => one.EnrolmentId != mark.EnrolmentId) || !chosen.TryAdd(mark.EnrolmentId, mark.Status))
                {
                    return Refuse("Those students are not in this section on this day.");
                }
            }

            var after = sheet.Students
                .Select(one => one with { Status = chosen.GetValueOrDefault(one.EnrolmentId, one.Status) })
                .ToList();
            var now = Now();
            long register;

            if (sheet.Marked)
            {
                register = Insert(unit, "SELECT id FROM attendance_register WHERE class_section_id = @sectionId AND attendance_date = @day;", new { sectionId, day = Text(date) });
                Execute(
                    unit,
                    "UPDATE attendance_register SET updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @register;",
                    new { now, user = user.Id, register });
                Execute(unit, "DELETE FROM student_attendance WHERE register_id = @register;", new { register });
            }
            else
            {
                register = Insert(
                    unit,
                    """
                    INSERT INTO attendance_register (class_section_id, attendance_date, created_at, created_by)
                    VALUES (@sectionId, @day, @now, @user) RETURNING id;
                    """,
                    new { sectionId, day = Text(date), now, user = user.Id });
            }

            foreach (var one in after)
            {
                Execute(
                    unit,
                    "INSERT INTO student_attendance (register_id, enrolment_id, status) VALUES (@register, @enrolment, @status);",
                    new { register, enrolment = one.EnrolmentId, status = AttendanceStatusText.Code(one.Status) });
            }

            var changes = sheet.Marked
                ? string.Join(
                    "; ",
                    sheet.Students.Zip(after).Where(pair => pair.First.Status != pair.Second.Status).Select(pair =>
                        $"{pair.First.Name}: {AttendanceStatusText.Words(pair.First.Status)} to {AttendanceStatusText.Words(pair.Second.Status)}"))
                : "";

            work.History.Add(user, new HistoryEntry(
                sheet.Marked ? "EDIT" : "MARK",
                "attendance_register",
                register,
                reason,
                sheet.Marked ? Counts(sheet.SectionName, date, sheet.Students, null) : null,
                Counts(sheet.SectionName, date, after, sheet.Marked ? changes : null)));
            work.Commit();
            return Result.Success(true);
        });
    }

    private static object Counts(string section, DateOnly date, IReadOnlyList<AttendanceStudent> students, string? changes)
    {
        int Of(AttendanceStatus status) => students.Count(one => one.Status == status);

        return changes is null
            ? new
            {
                section, date = Text(date), present = Of(AttendanceStatus.Present), absent = Of(AttendanceStatus.Absent),
                late = Of(AttendanceStatus.Late), halfDay = Of(AttendanceStatus.HalfDay), leave = Of(AttendanceStatus.Leave),
            }
            : new
            {
                section, date = Text(date), present = Of(AttendanceStatus.Present), absent = Of(AttendanceStatus.Absent),
                late = Of(AttendanceStatus.Late), halfDay = Of(AttendanceStatus.HalfDay), leave = Of(AttendanceStatus.Leave),
                changes,
            };
    }

    /// <summary>Null if the section may be used. A teacher's own section only, and only while teacher logins are on.</summary>
    private static AppError? Check(UnitOfWork unit, long sectionId, long? teacherId)
    {
        if (Count(
            unit,
            """
            SELECT count(*) FROM class_section o JOIN academic_year w ON w.id = o.academic_year_id AND w.is_current = 1
            WHERE o.id = @sectionId;
            """,
            new { sectionId }) == 0)
        {
            return new AppError(AppErrorKind.Rule, ConcurrentChange.Message);
        }

        if (teacherId is not { } user)
        {
            return null;
        }

        if (!unit.Settings.Get(Settings.TeacherLogins))
        {
            return TeacherScope.Off();
        }

        var own = Count(
            unit,
            """
            SELECT count(*) FROM app_user u JOIN class_section o ON o.id = @sectionId
            WHERE u.id = @user AND u.staff_id IS NOT NULL AND (o.class_teacher_id = u.staff_id
                OR EXISTS (SELECT 1 FROM section_teacher k WHERE k.class_section_id = o.id AND k.staff_id = u.staff_id));
            """,
            new { user, sectionId });

        return own == 1 ? null : new AppError(AppErrorKind.Permission, "That class is not yours.");
    }

    private static AttendanceSheet Sheet(UnitOfWork unit, long sectionId, DateOnly date)
    {
        var day = Text(date);
        var name = Query<string>(
                unit,
                """
                SELECT l.name || ifnull(' ' || t.name, '') || ' ' || o.name FROM class_section o
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id WHERE o.id = @sectionId;
                """,
                new { sectionId })
            .First();
        var register = Query<(long Id, long Version)>(
                unit,
                "SELECT id, row_version FROM attendance_register WHERE class_section_id = @sectionId AND attendance_date = @day;",
                new { sectionId, day })
            .Select(row => ((long, long)?)row)
            .FirstOrDefault();
        var students = Query<(long Id, string Name, long? Roll, string? Status)>(
                unit,
                """
                SELECT e.id, s.full_name, e.roll_no, a.status FROM enrolment e
                JOIN student s ON s.id = e.student_id
                LEFT JOIN student_attendance a ON a.enrolment_id = e.id AND a.register_id = @register
                WHERE e.class_section_id = @sectionId AND e.joined_on <= @day AND (e.left_on IS NULL OR e.left_on >= @day)
                ORDER BY e.roll_no IS NULL, e.roll_no, s.full_name COLLATE NOCASE, e.id;
                """,
                new { sectionId, day, register = register?.Item1 ?? 0L })
            .Select(row => new AttendanceStudent(
                row.Id, row.Name, row.Roll is { } roll ? (int)roll : null,
                row.Status is null ? AttendanceStatus.Present : AttendanceStatusText.FromCode(row.Status)))
            .ToList();

        return new AttendanceSheet(sectionId, name, date, register is not null, register?.Item2 ?? 0, students);
    }

    private static Result<bool> Refuse(string message) => Result.Failure<bool>(new AppError(AppErrorKind.Rule, message));

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly date) => date.ToString(Dates, CultureInfo.InvariantCulture);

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
