using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Exams;

namespace SchoolManager.Data.Repositories;

/// <summary>Exams, the share of each class in them, their subjects, and the grades (TBL-52 to TBL-56).</summary>
public sealed class ExamStore(DbConnectionFactory connections, IClock clock) : IExamStore
{
    public const string SameName = "There is already an exam with this name.";
    public const string NoYear = "The school year is not set up yet.";
    public const string HasMarks = "Marks are already entered for this. Nothing was changed.";
    public const string Finalised = "The results of this class are finalised. They must be unlocked first.";
    public const string OutsideYear = "Choose a date in this school year.";
    public const string LowerThanMark = "A mark already entered is higher than the new maximum. Nothing was changed.";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<ExamSetup> Read() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var year = Query<(long Id, string Label)>(unit, "SELECT id, label FROM academic_year WHERE is_current = 1;").FirstOrDefault();

        if (year.Id == 0)
        {
            return Result.Success(new ExamSetup(null, [], [], []));
        }

        var subjects = Query<(long ExamClass, long ClassSubject, string Name, long Max, long Pass, string? Date)>(
                unit,
                """
                SELECT s.exam_class_id, s.class_subject_id, b.name, s.max_marks_x100, s.pass_marks_x100, s.exam_date
                FROM exam_subject s JOIN class_subject c ON c.id = s.class_subject_id JOIN subject b ON b.id = c.subject_id
                JOIN exam_class k ON k.id = s.exam_class_id JOIN exam e ON e.id = k.exam_id
                WHERE e.academic_year_id = @year ORDER BY c.sort_order, b.name, s.id;
                """,
                new { year = year.Id })
            .ToLookup(row => row.ExamClass, row => new ExamSubjectRow(
                row.ClassSubject, row.Name, (int)row.Max, (int)row.Pass, row.Date is null ? null : DateOnly.ParseExact(row.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture)));
        var classes = Query<(long Id, long ExamId, long LevelId, long? StreamId, string Name, long Share, long Version, long Locked)>(
                unit,
                $"""
                SELECT k.id, k.exam_id, k.class_level_id, k.stream_id, {ClassName}, k.share_percent, k.row_version, k.is_locked
                FROM exam_class k JOIN exam e ON e.id = k.exam_id JOIN class_level l ON l.id = k.class_level_id
                LEFT JOIN stream t ON t.id = k.stream_id
                WHERE e.academic_year_id = @year ORDER BY l.sort_order, ifnull(k.stream_id, 0);
                """,
                new { year = year.Id })
            .ToLookup(row => row.ExamId, row => new ExamClassRow(
                row.Id, row.LevelId, row.StreamId, row.Name, (int)row.Share, row.Version, row.Locked == 1, subjects[row.Id].ToList()));
        IReadOnlyList<ExamRow> exams = Query<(long Id, string Name, long Version)>(
                unit,
                "SELECT id, name, row_version FROM exam WHERE academic_year_id = @year ORDER BY sort_order, id;",
                new { year = year.Id })
            .Select(row => new ExamRow(row.Id, row.Name, row.Version, classes[row.Id].ToList()))
            .ToList();

        var choices = Query<(long LevelId, long? StreamId, string Name, long ClassSubject, string Subject)>(
                unit,
                $"""
                SELECT c.class_level_id, c.stream_id, {ClassName}, c.id, b.name
                FROM class_subject c JOIN subject b ON b.id = c.subject_id AND b.kind = 'MAIN'
                JOIN class_level l ON l.id = c.class_level_id LEFT JOIN stream t ON t.id = c.stream_id
                WHERE c.academic_year_id = @year AND l.is_active = 1
                ORDER BY l.sort_order, ifnull(c.stream_id, 0), c.sort_order, b.name;
                """,
                new { year = year.Id })
            .GroupBy(row => (row.LevelId, row.StreamId, row.Name))
            .Select(group => new ExamClassChoice(
                group.Key.LevelId, group.Key.StreamId, group.Key.Name,
                [.. group.Select(row => new ExamSubjectChoice(row.ClassSubject, row.Subject))]))
            .ToList();
        IReadOnlyList<ClassShare> shares =
        [
            .. choices.Select(choice => new ClassShare(
                choice.ClassLevelId, choice.StreamId, choice.Name,
                exams.SelectMany(exam => exam.Classes)
                    .Where(one => one.ClassLevelId == choice.ClassLevelId && one.StreamId == choice.StreamId)
                    .Sum(one => one.Share))),
        ];

        return Result.Success(new ExamSetup(year.Label, exams, choices, shares));
    });

    public Result AddExam(string name, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Year(unit) is not { } year)
            {
                return Refuse(NoYear);
            }

            if (Count(unit, "SELECT count(*) FROM exam WHERE academic_year_id = @year AND name = @name COLLATE NOCASE;", new { year, name }) > 0)
            {
                return Refuse(SameName);
            }

            var id = Insert(
                unit,
                """
                INSERT INTO exam (academic_year_id, name, sort_order, created_at, created_by)
                VALUES (@year, @name, (SELECT ifnull(max(sort_order), 0) + 1 FROM exam WHERE academic_year_id = @year), @now, @user)
                RETURNING id;
                """,
                new { year, name, now = Now(), user = user.Id });
            work.History.Add(user, new HistoryEntry("ADD", "exam", id, NewValues: new { name }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result RenameExam(long id, long version, string name, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var was = Query<(string Name, long Version)>(unit, "SELECT name, row_version FROM exam WHERE id = @id;", new { id }).FirstOrDefault();

            if (was.Name is null || was.Version != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (Count(unit, "SELECT count(*) FROM exam WHERE academic_year_id = (SELECT academic_year_id FROM exam WHERE id = @id) AND id <> @id AND name = @name COLLATE NOCASE;", new { id, name }) > 0)
            {
                return Refuse(SameName);
            }

            Execute(
                unit,
                "UPDATE exam SET name = @name, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                new { id, name, now = Now(), user = user.Id });
            work.History.Add(user, new HistoryEntry("EDIT", "exam", id, OldValues: new { name = was.Name }, NewValues: new { name }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result RemoveExam(long id, long version, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var was = Query<(string Name, long Version)>(unit, "SELECT name, row_version FROM exam WHERE id = @id;", new { id }).FirstOrDefault();

            if (was.Name is null || was.Version != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (Count(
                unit,
                """
                SELECT (SELECT count(*) FROM mark m JOIN exam_subject s ON s.id = m.exam_subject_id JOIN exam_class k ON k.id = s.exam_class_id WHERE k.exam_id = @id)
                    + (SELECT count(*) FROM activity_grade WHERE exam_id = @id)
                    + (SELECT count(*) FROM report_remark WHERE exam_id = @id);
                """,
                new { id }) > 0)
            {
                return Refuse(HasMarks);
            }

            if (Count(unit, "SELECT count(*) FROM exam_class WHERE exam_id = @id AND is_locked = 1;", new { id }) > 0)
            {
                return Refuse(Finalised);
            }

            Execute(unit, "DELETE FROM exam_subject WHERE exam_class_id IN (SELECT id FROM exam_class WHERE exam_id = @id);", new { id });
            Execute(unit, "DELETE FROM exam_class WHERE exam_id = @id;", new { id });
            Execute(unit, "DELETE FROM exam WHERE id = @id;", new { id });
            work.History.Add(user, new HistoryEntry("REMOVE", "exam", id, OldValues: new { name = was.Name }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result SaveClass(SaveExamClass change, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Year(unit) is not { } year)
            {
                return Refuse(NoYear);
            }

            var exam = Query<string>(unit, "SELECT name FROM exam WHERE id = @id AND academic_year_id = @year;", new { id = change.ExamId, year }).FirstOrDefault();
            var className = ClassNameOf(unit, change.ClassLevelId, change.StreamId);

            if (exam is null || className is null)
            {
                return Refuse(ConcurrentChange.Message);
            }

            // Every subject must be a main subject of this class in this year.
            var allowed = Query<long>(
                    unit,
                    """
                    SELECT c.id FROM class_subject c JOIN subject b ON b.id = c.subject_id AND b.kind = 'MAIN'
                    WHERE c.academic_year_id = @year AND c.class_level_id = @level AND ifnull(c.stream_id, 0) = ifnull(@stream, 0);
                    """,
                    new { year, level = change.ClassLevelId, stream = change.StreamId })
                .ToHashSet();

            if (change.Subjects.Any(one => !allowed.Contains(one.ClassSubjectId)))
            {
                return Refuse("Choose only the main subjects of this class.");
            }

            var span = Query<(string Start, string End)>(unit, "SELECT start_date, end_date FROM academic_year WHERE id = @year;", new { year }).First();

            if (change.Subjects.Any(one => Text(one.Date) is { } day && (string.CompareOrdinal(day, span.Start) < 0 || string.CompareOrdinal(day, span.End) > 0)))
            {
                return Refuse(OutsideYear);
            }

            var existing = Query<(long Id, long Version, long Locked, long Share)>(
                    unit,
                    "SELECT id, row_version, is_locked, share_percent FROM exam_class WHERE exam_id = @exam AND class_level_id = @level AND ifnull(stream_id, 0) = ifnull(@stream, 0);",
                    new { exam = change.ExamId, level = change.ClassLevelId, stream = change.StreamId })
                .Select(row => ((long, long, long, long)?)row)
                .FirstOrDefault();

            if (existing is { } there && (there.Item2 != change.Version || change.Version == 0))
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (existing is null && change.Version != 0)
            {
                return Refuse(ConcurrentChange.Message);
            }

            // One finalised exam of the class is enough: a new paper would have no marks (BUG-322).
            if (existing is { Item3: 1 } || (existing is null && Count(
                unit,
                """
                SELECT count(*) FROM exam_class k JOIN exam e ON e.id = k.exam_id
                WHERE e.academic_year_id = @year AND k.class_level_id = @level AND ifnull(k.stream_id, 0) = ifnull(@stream, 0) AND k.is_locked = 1;
                """,
                new { year, level = change.ClassLevelId, stream = change.StreamId }) > 0))
            {
                return Refuse(Finalised);
            }

            var others = Count(
                unit,
                """
                SELECT ifnull(sum(k.share_percent), 0) FROM exam_class k JOIN exam e ON e.id = k.exam_id
                WHERE e.academic_year_id = @year AND k.class_level_id = @level AND ifnull(k.stream_id, 0) = ifnull(@stream, 0) AND k.exam_id <> @exam;
                """,
                new { year, level = change.ClassLevelId, stream = change.StreamId, exam = change.ExamId });

            if (others + change.Share > 100)
            {
                return Refuse($"{className} shares would total {others + change.Share}%. They cannot be above 100%.");
            }

            var before = existing is null ? null : SubjectsText(unit, existing.Value.Item1);
            var now = Now();
            long examClass;

            if (existing is { } found)
            {
                examClass = found.Item1;
                var kept = Query<(long Id, long ClassSubject)>(unit, "SELECT id, class_subject_id FROM exam_subject WHERE exam_class_id = @examClass;", new { examClass }).ToList();

                foreach (var old in kept.Where(row => change.Subjects.All(one => one.ClassSubjectId != row.ClassSubject)))
                {
                    if (Count(unit, "SELECT count(*) FROM mark WHERE exam_subject_id = @id;", new { id = old.Id }) > 0)
                    {
                        return Refuse(HasMarks);
                    }

                    Execute(unit, "DELETE FROM exam_subject WHERE id = @id;", new { id = old.Id });
                }

                foreach (var one in change.Subjects)
                {
                    if (kept.FirstOrDefault(row => row.ClassSubject == one.ClassSubjectId) is { Id: > 0 } row)
                    {
                        // A smaller maximum is refused if any mark entered is already higher.
                        if (Count(unit, "SELECT count(*) FROM mark WHERE exam_subject_id = @id AND ifnull(marks_x100, 0) + grace_x100 > @max;", new { id = row.Id, max = one.MaxX100 }) > 0)
                        {
                            return Refuse(LowerThanMark);
                        }

                        Execute(
                            unit,
                            """
                            UPDATE exam_subject SET max_marks_x100 = @max, pass_marks_x100 = @pass, exam_date = @date,
                                updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;
                            """,
                            new { id = row.Id, max = one.MaxX100, pass = one.PassX100, date = Text(one.Date), now, user = user.Id });
                    }
                    else
                    {
                        AddSubject(unit, examClass, one, now, user.Id);
                    }
                }

                Execute(
                    unit,
                    "UPDATE exam_class SET share_percent = @share, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @examClass;",
                    new { share = change.Share, now, user = user.Id, examClass });
            }
            else
            {
                examClass = Insert(
                    unit,
                    """
                    INSERT INTO exam_class (exam_id, class_level_id, stream_id, share_percent, grade_scale_id, created_at, created_by)
                    VALUES (@exam, @level, @stream, @share, (SELECT min(id) FROM grade_scale), @now, @user) RETURNING id;
                    """,
                    new { exam = change.ExamId, level = change.ClassLevelId, stream = change.StreamId, share = change.Share, now, user = user.Id });

                foreach (var one in change.Subjects)
                {
                    AddSubject(unit, examClass, one, now, user.Id);
                }
            }

            var after = SubjectsText(unit, examClass);
            work.History.Add(user, new HistoryEntry(
                existing is null ? "ADD" : "EDIT",
                "exam_class",
                examClass,
                OldValues: before is null ? null : new { exam, @class = className, share = (int)existing!.Value.Item4, subjects = before },
                NewValues: new { exam, @class = className, share = change.Share, subjects = after }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result RemoveClass(long id, long version, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var was = Query<(long Version, long Locked, string Exam, string Class, long Share)>(
                    unit,
                    $"""
                    SELECT k.row_version, k.is_locked, e.name, {ClassName}, k.share_percent FROM exam_class k JOIN exam e ON e.id = k.exam_id
                    JOIN class_level l ON l.id = k.class_level_id LEFT JOIN stream t ON t.id = k.stream_id WHERE k.id = @id;
                    """,
                    new { id })
                .FirstOrDefault();

            if (was.Exam is null || was.Version != version)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (was.Locked == 1)
            {
                return Refuse(Finalised);
            }

            // Marks, and also the activity grades and remarks of the students of this class in this exam (BUG-361).
            if (Count(
                unit,
                """
                SELECT (SELECT count(*) FROM mark m JOIN exam_subject s ON s.id = m.exam_subject_id WHERE s.exam_class_id = @id)
                    + (SELECT count(*) FROM activity_grade a JOIN exam_class k ON k.id = @id AND k.exam_id = a.exam_id
                        JOIN enrolment n ON n.id = a.enrolment_id JOIN class_section o ON o.id = n.class_section_id
                        WHERE o.class_level_id = k.class_level_id AND ifnull(o.stream_id, 0) = ifnull(k.stream_id, 0))
                    + (SELECT count(*) FROM report_remark r JOIN exam_class k ON k.id = @id AND k.exam_id = r.exam_id
                        JOIN enrolment n ON n.id = r.enrolment_id JOIN class_section o ON o.id = n.class_section_id
                        WHERE o.class_level_id = k.class_level_id AND ifnull(o.stream_id, 0) = ifnull(k.stream_id, 0));
                """,
                new { id }) > 0)
            {
                return Refuse(HasMarks);
            }

            var subjects = SubjectsText(unit, id);
            Execute(unit, "DELETE FROM exam_subject WHERE exam_class_id = @id;", new { id });
            Execute(unit, "DELETE FROM exam_class WHERE id = @id;", new { id });
            work.History.Add(user, new HistoryEntry(
                "REMOVE", "exam_class", id, OldValues: new { exam = was.Exam, @class = was.Class, share = (int)was.Share, subjects }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<ClassShare> ShareOf(long classLevelId, long? streamId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (Year(unit) is not { } year)
        {
            return Result.Failure<ClassShare>(new AppError(AppErrorKind.Rule, NoYear));
        }

        var name = ClassNameOf(unit, classLevelId, streamId);

        if (name is null)
        {
            return Result.Failure<ClassShare>(new AppError(AppErrorKind.Rule, ConcurrentChange.Message));
        }

        var total = Count(
            unit,
            """
            SELECT ifnull(sum(k.share_percent), 0) FROM exam_class k JOIN exam e ON e.id = k.exam_id
            WHERE e.academic_year_id = @year AND k.class_level_id = @level AND ifnull(k.stream_id, 0) = ifnull(@stream, 0);
            """,
            new { year, level = classLevelId, stream = streamId });

        return Result.Success(new ClassShare(classLevelId, streamId, name, (int)total));
    });

    public Result<IReadOnlyList<GradeBand>> ReadGrades() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<GradeBand> bands = Query<(string Grade, long Minimum, string? Remark)>(
                unit,
                "SELECT grade, min_percent_x100, remark FROM grade_band WHERE grade_scale_id = (SELECT min(id) FROM grade_scale) ORDER BY min_percent_x100 DESC;")
            .Select(row => new GradeBand(row.Grade, (int)row.Minimum, row.Remark))
            .ToList();

        return Result.Success(bands);
    });

    public Result SaveGrades(IReadOnlyList<GradeBand> bands, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(bands);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var scale = Count(unit, "SELECT ifnull(min(id), 0) FROM grade_scale;", new { });

            if (scale == 0)
            {
                return Refuse(ConcurrentChange.Message);
            }

            var before = GradesText(Query<(string Grade, long Minimum, string? Remark)>(
                unit, "SELECT grade, min_percent_x100, remark FROM grade_band WHERE grade_scale_id = @scale ORDER BY min_percent_x100 DESC;", new { scale })
                .Select(row => new GradeBand(row.Grade, (int)row.Minimum, row.Remark)));
            var after = GradesText(bands);

            if (before == after)
            {
                return Result.Success(true);
            }

            Execute(unit, "DELETE FROM grade_band WHERE grade_scale_id = @scale;", new { scale });

            foreach (var band in bands)
            {
                Execute(
                    unit,
                    "INSERT INTO grade_band (grade_scale_id, grade, min_percent_x100, remark) VALUES (@scale, @grade, @minimum, @remark);",
                    new { scale, grade = band.Grade, minimum = band.MinimumX100, remark = band.Remark });
            }

            Execute(
                unit,
                "UPDATE grade_scale SET updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @scale;",
                new { scale, now = Now(), user = user.Id });
            work.History.Add(user, new HistoryEntry("EDIT", "grade_scale", scale, OldValues: new { grades = before }, NewValues: new { grades = after }));
            work.Commit();
            return Result.Success(true);
        });
    }

    private const string ClassName = "l.name || ifnull(' ' || t.name, '')";

    private static string GradesText(IEnumerable<GradeBand> bands) => string.Join(
        ", ", bands.OrderByDescending(band => band.MinimumX100).Select(band => $"{band.Grade} from {Percent(band.MinimumX100)}%{(string.IsNullOrEmpty(band.Remark) ? string.Empty : $" ({band.Remark})")}"));

    private static string Percent(int x100) => (x100 / 100m).ToString("0.##", CultureInfo.InvariantCulture);

    private static string SubjectsText(UnitOfWork unit, long examClass) => string.Join(
        ", ",
        Query<(string Name, long Max, long Pass, string? Date)>(
                unit,
                """
                SELECT b.name, s.max_marks_x100, s.pass_marks_x100, s.exam_date FROM exam_subject s JOIN class_subject c ON c.id = s.class_subject_id
                JOIN subject b ON b.id = c.subject_id WHERE s.exam_class_id = @examClass ORDER BY c.sort_order, b.name;
                """,
                new { examClass })
            .Select(row => $"{row.Name} {Percent((int)row.Max)} (pass {Percent((int)row.Pass)}){(row.Date is null ? string.Empty : $" on {DateOnly.ParseExact(row.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}")}"));

    private static void AddSubject(UnitOfWork unit, long examClass, ExamSubjectRow one, string now, long user) => Execute(
        unit,
        """
        INSERT INTO exam_subject (exam_class_id, class_subject_id, max_marks_x100, pass_marks_x100, exam_date, created_at, created_by)
        VALUES (@examClass, @subject, @max, @pass, @date, @now, @user);
        """,
        new { examClass, subject = one.ClassSubjectId, max = one.MaxX100, pass = one.PassX100, date = Text(one.Date), now, user });

    private static string? Text(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static long? Year(UnitOfWork unit) =>
        Query<long>(unit, "SELECT id FROM academic_year WHERE is_current = 1;").Select(id => (long?)id).FirstOrDefault();

    private static string? ClassNameOf(UnitOfWork unit, long level, long? stream) => Query<string>(
            unit,
            $"SELECT {ClassName} FROM class_level l LEFT JOIN stream t ON t.id = @stream WHERE l.id = @level;",
            new { level, stream })
        .FirstOrDefault();

    private static Result<bool> Refuse(string message) => Result.Failure<bool>(new AppError(AppErrorKind.Rule, message));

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
