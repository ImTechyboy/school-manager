using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Classes, sections and subjects (TBL-13 to TBL-17). Sections and each class's subjects belong to
/// the current school year.
/// </summary>
public sealed class ClassStore(DbConnectionFactory connections, IClock clock) : IClassStore, ISubjectStore
{
    private const string NoYear = "The school year is not set up yet.";

    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<ClassSetup> ReadClasses() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var year = CurrentYear(unit);

        var classes = Query<(long Id, string Name, long Active)>(
                unit, "SELECT id, name, is_active FROM class_level ORDER BY sort_order;")
            .Select(row => new ClassRow(row.Id, row.Name, row.Active == 1))
            .ToList();
        var streams = Query<(long Id, string Name)>(unit, "SELECT id, name FROM stream WHERE is_active = 1 ORDER BY id;")
            .Select(row => new StreamRow(row.Id, row.Name))
            .ToList();
        var sections = Query<(long ClassId, long? StreamId, string Name)>(
                unit,
                """
                SELECT class_level_id, stream_id, name FROM class_section
                WHERE academic_year_id = @year ORDER BY ifnull(stream_id, 0), name;
                """,
                new { year = year?.Id })
            .Select(row => new SectionRow(row.ClassId, row.StreamId, row.Name))
            .ToList();

        return Result.Success(new ClassSetup(year?.Label, classes, streams, sections));
    });

    public Result SaveClasses(ClassChanges changes, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var now = Now();
            var used = changes.Used.ToHashSet();
            var classes = Query<(long Id, string Name, long Active)>(
                unit, "SELECT id, name, is_active FROM class_level ORDER BY sort_order;").ToList();

            foreach (var level in classes)
            {
                var wanted = used.Contains(level.Id);

                if (wanted == (level.Active == 1))
                {
                    continue;
                }

                if (!wanted && Count(unit,
                    """
                    SELECT count(*) FROM enrolment e
                    JOIN class_section s ON s.id = e.class_section_id
                    JOIN academic_year y ON y.id = e.academic_year_id
                    WHERE s.class_level_id = @Id AND e.left_on IS NULL AND y.is_closed = 0;
                    """,
                    new { level.Id }) > 0)
                {
                    return Refuse($"{level.Name} has students, so it cannot be hidden.");
                }

                Execute(
                    unit,
                    """
                    UPDATE class_level
                    SET is_active = @wanted, updated_at = @now, updated_by = @user, row_version = row_version + 1
                    WHERE id = @Id;
                    """,
                    new { wanted, now, user = user.Id, level.Id });
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "class_level", level.Id,
                    OldValues: new { used = level.Active == 1 }, NewValues: new { used = wanted }));
            }

            if (changes.NewSections.Count > 0)
            {
                if (CurrentYear(unit) is not { } year)
                {
                    return Refuse(NoYear);
                }

                foreach (var section in changes.NewSections)
                {
                    var level = classes.Single(c => c.Id == section.ClassId);

                    if (!used.Contains(level.Id))
                    {
                        return Refuse($"Tick {level.Name} before adding a section to it.");
                    }

                    var there = Query<string>(
                        unit,
                        """
                        SELECT name FROM class_section
                        WHERE academic_year_id = @year AND class_level_id = @ClassId AND stream_id IS @StreamId;
                        """,
                        new { year = year.Id, section.ClassId, section.StreamId });

                    // "a" and "A" would be read as the same section.
                    if (there.Contains(section.Name, StringComparer.CurrentCultureIgnoreCase))
                    {
                        var stream = section.StreamId is null
                            ? ""
                            : " " + Query<string>(unit, "SELECT name FROM stream WHERE id = @StreamId;", section).Single();

                        return Refuse($"There is already a section {section.Name} in {level.Name}{stream}.");
                    }

                    var id = Insert(
                        unit,
                        """
                        INSERT INTO class_section (academic_year_id, class_level_id, stream_id, name, created_at, created_by)
                        VALUES (@year, @ClassId, @StreamId, @Name, @now, @user) RETURNING id;
                        """,
                        new { year = year.Id, section.ClassId, section.StreamId, section.Name, now, user = user.Id });
                    work.History.Add(user, new HistoryEntry(
                        "ADD", "class_section", id,
                        NewValues: new { classId = section.ClassId, streamId = section.StreamId, name = section.Name }));
                }
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<SubjectSetup> ReadSubjects(long? classId, long? streamId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var subjects = Query<(long Id, string Name, string? Hindi, string Kind)>(
                unit, "SELECT id, name, name_hindi, kind FROM subject WHERE is_active = 1 ORDER BY kind DESC, id;")
            .Select(row => new SubjectRow(row.Id, row.Name, row.Hindi, row.Kind == "ACTIVITY"))
            .ToList();
        var studied = Query<(string Name, long Optional)>(
                unit,
                """
                SELECT s.name, c.is_optional FROM class_subject c JOIN subject s ON s.id = c.subject_id
                WHERE c.academic_year_id = @year AND c.class_level_id = @classId AND c.stream_id IS @streamId
                ORDER BY c.sort_order, c.id;
                """,
                new { year = CurrentYear(unit)?.Id, classId, streamId })
            .Select(row => new StudiedSubject(row.Name, row.Optional == 1))
            .ToList();

        return Result.Success(new SubjectSetup(subjects, studied));
    });

    public Result SaveSubjects(SubjectChanges changes, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var now = Now();
            var ids = Query<(long Id, string Name)>(unit, "SELECT id, name FROM subject;")
                .ToDictionary(row => row.Name, row => row.Id, StringComparer.CurrentCultureIgnoreCase);

            foreach (var subject in changes.NewSubjects)
            {
                if (ids.ContainsKey(subject.Name))
                {
                    return Refuse($"There is already a subject called {subject.Name}.");
                }

                var id = Insert(
                    unit,
                    """
                    INSERT INTO subject (name, name_hindi, kind, created_at, created_by)
                    VALUES (@Name, @HindiName, @kind, @now, @user) RETURNING id;
                    """,
                    new
                    {
                        subject.Name,
                        subject.HindiName,
                        kind = subject.Activity ? "ACTIVITY" : "MAIN",
                        now,
                        user = user.Id,
                    });
                ids.Add(subject.Name, id);
                work.History.Add(user, new HistoryEntry(
                    "ADD", "subject", id,
                    NewValues: new { name = subject.Name, nameHindi = subject.HindiName, activity = subject.Activity }));
            }

            if (changes.ClassId is { } classId)
            {
                if (CurrentYear(unit) is not { } year)
                {
                    return Refuse(NoYear);
                }

                var refused = SaveStudied(unit, user, year.Id, classId, changes, ids, now);

                if (refused is not null)
                {
                    return Refuse(refused);
                }
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    // Returns why it cannot be saved, or null.
    private static string? SaveStudied(
        UnitOfWork unit, CurrentUser user, long year, long classId, SubjectChanges changes,
        Dictionary<string, long> ids, string now)
    {
        var before = Query<(long Id, long SubjectId, long Optional, long Order, string Name)>(
                unit,
                """
                SELECT c.id, c.subject_id, c.is_optional, c.sort_order, s.name
                FROM class_subject c JOIN subject s ON s.id = c.subject_id
                WHERE c.academic_year_id = @year AND c.class_level_id = @classId AND c.stream_id IS @StreamId;
                """,
                new { year, classId, changes.StreamId })
            .ToDictionary(row => row.SubjectId);
        var order = 0;

        foreach (var chosen in changes.Studied)
        {
            var subject = ids[chosen.Name];
            order++;

            if (!before.Remove(subject, out var row))
            {
                var added = Insert(
                    unit,
                    """
                    INSERT INTO class_subject
                        (academic_year_id, class_level_id, stream_id, subject_id, is_optional, sort_order, created_at, created_by)
                    VALUES (@year, @classId, @StreamId, @subject, @Optional, @order, @now, @user) RETURNING id;
                    """,
                    new { year, classId, changes.StreamId, subject, chosen.Optional, order, now, user = user.Id });
                unit.History.Add(user, new HistoryEntry(
                    "ADD", "class_subject", added,
                    NewValues: new { classId, streamId = changes.StreamId, subjectId = subject, optional = chosen.Optional }));
            }
            else if (row.Optional == 1 != chosen.Optional || row.Order != order)
            {
                Execute(
                    unit,
                    """
                    UPDATE class_subject
                    SET is_optional = @Optional, sort_order = @order, updated_at = @now, updated_by = @user,
                        row_version = row_version + 1
                    WHERE id = @Id;
                    """,
                    new { chosen.Optional, order, now, user = user.Id, row.Id });

                if (row.Optional == 1 != chosen.Optional)
                {
                    unit.History.Add(user, new HistoryEntry(
                        "EDIT", "class_subject", row.Id,
                        OldValues: new { optional = row.Optional == 1 }, NewValues: new { optional = chosen.Optional }));
                }
            }
        }

        // What is left was unticked. It may go only while nothing has been recorded for it.
        foreach (var row in before.Values)
        {
            var used = Count(
                unit,
                """
                SELECT (SELECT count(*) FROM student_subject WHERE class_subject_id = @Id)
                     + (SELECT count(*) FROM exam_subject WHERE class_subject_id = @Id)
                     + (SELECT count(*) FROM activity_grade WHERE class_subject_id = @Id);
                """,
                new { row.Id });

            if (used > 0)
            {
                return $"{row.Name} cannot be removed from this class: it already has students or marks.";
            }

            Execute(unit, "DELETE FROM class_subject WHERE id = @Id;", new { row.Id });
            unit.History.Add(user, new HistoryEntry(
                "REMOVE", "class_subject", row.Id,
                OldValues: new { classId, streamId = changes.StreamId, subjectId = row.SubjectId }));
        }

        return null;
    }

    private static Result<bool> Refuse(string message) =>
        Result.Failure<bool>(new AppError(AppErrorKind.Rule, message));

    private static (long Id, string Label)? CurrentYear(UnitOfWork unit) =>
        Query<(long Id, string Label)>(unit, "SELECT id, label FROM academic_year WHERE is_current = 1;")
            .Select(row => ((long, string)?)row)
            .FirstOrDefault();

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
