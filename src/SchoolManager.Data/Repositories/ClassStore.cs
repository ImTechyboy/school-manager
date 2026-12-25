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

        var classes = Query<(long Id, string Name, long Active, long Version)>(
                unit, "SELECT id, name, is_active, row_version FROM class_level ORDER BY sort_order;")
            .Select(row => new ClassRow(row.Id, row.Name, row.Active == 1, row.Version))
            .ToList();
        var streams = Query<(long Id, string Name)>(unit, "SELECT id, name FROM stream WHERE is_active = 1 ORDER BY id;")
            .Select(row => new StreamRow(row.Id, row.Name))
            .ToList();
        var sections = Query<(long ClassId, long? StreamId, string Name, long Id, long Version)>(
                unit,
                """
                SELECT class_level_id, stream_id, name, id, row_version FROM class_section
                WHERE academic_year_id = @year ORDER BY ifnull(stream_id, 0), name;
                """,
                new { year = year?.Id })
            .Select(row => new SectionRow(row.ClassId, row.StreamId, row.Name, row.Id, row.Version))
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
            var classes = Query<(long Id, string Name, long Active, long Version)>(
                unit, "SELECT id, name, is_active, row_version FROM class_level ORDER BY sort_order;").ToList();

            // Before anything is written: the page's list must be as new as the data (DEC-47).
            if (changes.ReadVersions is { } read
                && classes.Any(level => !read.TryGetValue(level.Id, out var version) || version != level.Version))
            {
                return Refuse(ConcurrentChange.Message);
            }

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

    public Result RenameSection(long id, long version, string name, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Section(unit, id, version) is not { } section)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (section.Name == name)
            {
                return Result.Success(true);
            }

            var others = Query<string>(
                unit,
                """
                SELECT name FROM class_section
                WHERE academic_year_id = @Year AND class_level_id = @ClassId AND stream_id IS @StreamId AND id <> @id;
                """,
                new { section.Year, section.ClassId, section.StreamId, id });

            if (others.Contains(name, StringComparer.CurrentCultureIgnoreCase))
            {
                return Refuse($"There is already a section {name} in {section.Level}.");
            }

            Execute(
                unit,
                """
                UPDATE class_section
                SET name = @name, updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id = @id;
                """,
                new { name, now = Now(), user = user.Id, id });
            work.History.Add(user, new HistoryEntry(
                "EDIT", "class_section", id, OldValues: new { name = section.Name }, NewValues: new { name }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result RemoveSection(long id, long version, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Section(unit, id, version) is not { } section)
            {
                return Refuse(ConcurrentChange.Message);
            }

            var what = $"Section {section.Name} of {section.Level} cannot be removed";

            // A student who has left still counts (DEC-45).
            if (Count(unit, "SELECT count(*) FROM enrolment WHERE class_section_id = @id;", new { id }) > 0)
            {
                return Refuse($"{what}: a student is or was in it.");
            }

            if (Count(unit, "SELECT count(*) FROM attendance_register WHERE class_section_id = @id;", new { id }) > 0)
            {
                return Refuse($"{what}: attendance has been marked for it.");
            }

            if (Count(
                unit,
                """
                SELECT (SELECT count(*) FROM section_teacher WHERE class_section_id = @id)
                     + (SELECT count(*) FROM class_section WHERE id = @id AND class_teacher_id IS NOT NULL);
                """,
                new { id }) > 0)
            {
                return Refuse($"{what}: a teacher is linked to it. Take the teacher off it first.");
            }

            Execute(unit, "DELETE FROM class_section WHERE id = @id;", new { id });
            work.History.Add(user, new HistoryEntry(
                "REMOVE", "class_section", id,
                OldValues: new { classId = section.ClassId, streamId = section.StreamId, name = section.Name }));
            work.Commit();
            return Result.Success(true);
        });
    }

    // The section as it is now, or null if it is not the one the page read.
    private static SectionRecord? Section(UnitOfWork unit, long id, long version) =>
        Query<(long Year, long ClassId, long? StreamId, string Name, string Level, long Version)>(
                unit,
                """
                SELECT s.academic_year_id, s.class_level_id, s.stream_id, s.name, c.name, s.row_version
                FROM class_section s JOIN class_level c ON c.id = s.class_level_id WHERE s.id = @id;
                """,
                new { id })
            .Where(row => row.Version == version)
            .Select(row => new SectionRecord(row.Year, row.ClassId, row.StreamId, row.Name, row.Level))
            .FirstOrDefault();

    private sealed record SectionRecord(long Year, long ClassId, long? StreamId, string Name, string Level);

    public Result<SubjectSetup> ReadSubjects(long? classId, long? streamId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var subjects = Query<(long Id, string Name, string? Hindi, string Kind, long Version)>(
                unit,
                "SELECT id, name, name_hindi, kind, row_version FROM subject WHERE is_active = 1 ORDER BY kind DESC, id;")
            .Select(row => new SubjectRow(row.Id, row.Name, row.Hindi, row.Kind == "ACTIVITY", row.Version))
            .ToList();
        var studied = Query<(string Name, long Optional, long SubjectId, long Version)>(
                unit,
                """
                SELECT s.name, c.is_optional, c.subject_id, c.row_version
                FROM class_subject c JOIN subject s ON s.id = c.subject_id
                WHERE c.academic_year_id = @year AND c.class_level_id = @classId AND c.stream_id IS @streamId
                ORDER BY c.sort_order, c.id;
                """,
                new { year = CurrentYear(unit)?.Id, classId, streamId })
            .ToList();

        return Result.Success(new SubjectSetup(subjects, studied.Select(row => new StudiedSubject(row.Name, row.Optional == 1)).ToList())
        {
            ReadVersions = studied.ToDictionary(row => row.SubjectId, row => row.Version),
        });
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
                if (ids.TryGetValue(subject.Name, out var there))
                {
                    // A hidden subject added again comes back, with what it had before (DEC-45).
                    if (Return(unit, user, there, subject, now) is { } problem)
                    {
                        return Refuse(problem);
                    }

                    continue;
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

    // Brings a hidden subject back. Returns why not, or null when it is back.
    private static string? Return(UnitOfWork unit, CurrentUser user, long id, NewSubject added, string now)
    {
        var old = Query<(string Name, string? Hindi, string Kind, long Active)>(
            unit, "SELECT name, name_hindi, kind, is_active FROM subject WHERE id = @id;", new { id }).Single();

        if (old.Active == 1)
        {
            return $"There is already a subject called {added.Name}.";
        }

        // Another kind would change old results: only main subjects count in the average (DEC-51).
        var activity = old.Kind == "ACTIVITY";

        if (added.Activity != activity)
        {
            var kind = activity ? "an activity" : "a main subject";
            return $"{old.Name} was used before as {kind}. Add it as {kind}, or use another name.";
        }

        var hindi = added.HindiName ?? old.Hindi;
        Execute(
            unit,
            """
            UPDATE subject SET is_active = 1, name_hindi = @hindi, updated_at = @now, updated_by = @user,
                row_version = row_version + 1
            WHERE id = @id;
            """,
            new { hindi, now, user = user.Id, id });
        unit.History.Add(user, new HistoryEntry(
            "EDIT", "subject", id,
            OldValues: new { hidden = true, nameHindi = old.Hindi },
            NewValues: new { hidden = false, nameHindi = hindi }));
        return null;
    }

    public Result RenameSubject(long id, long version, string name, string? hindiName, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Subject(unit, id, version) is not { } old)
            {
                return Refuse(ConcurrentChange.Message);
            }

            if (old.Name == name && old.Hindi == hindiName)
            {
                return Result.Success(true);
            }

            // Hidden ones count too: the name would be taken when one of them came back.
            var others = Query<string>(unit, "SELECT name FROM subject WHERE id <> @id;", new { id });

            if (others.Contains(name, StringComparer.CurrentCultureIgnoreCase))
            {
                return Refuse($"There is already a subject called {name}.");
            }

            Execute(
                unit,
                """
                UPDATE subject SET name = @name, name_hindi = @hindiName, updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id = @id;
                """,
                new { name, hindiName, now = Now(), user = user.Id, id });
            work.History.Add(user, new HistoryEntry(
                "EDIT", "subject", id,
                OldValues: new { name = old.Name, nameHindi = old.Hindi },
                NewValues: new { name, nameHindi = hindiName }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result RemoveSubject(long id, long version, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Subject(unit, id, version) is not { } old)
            {
                return Refuse(ConcurrentChange.Message);
            }

            var classes = Count(
                unit,
                """
                SELECT count(*) FROM class_subject c JOIN academic_year y ON y.id = c.academic_year_id
                WHERE c.subject_id = @id AND y.is_closed = 0;
                """,
                new { id });
            var teachers = Count(
                unit,
                """
                SELECT count(*) FROM section_teacher t
                JOIN class_section s ON s.id = t.class_section_id
                JOIN academic_year y ON y.id = s.academic_year_id
                WHERE t.subject_id = @id AND y.is_closed = 0;
                """,
                new { id });

            if (classes > 0)
            {
                return Refuse($"{old.Name} cannot be removed: a class studies it. Untick it for those classes first.");
            }

            if (teachers > 0)
            {
                return Refuse($"{old.Name} cannot be removed: a teacher has it. Take it off the teacher first.");
            }

            // What is left belongs to closed years.
            var used = Count(
                unit,
                """
                SELECT (SELECT count(*) FROM class_subject WHERE subject_id = @id)
                     + (SELECT count(*) FROM section_teacher WHERE subject_id = @id);
                """,
                new { id }) > 0;

            if (used)
            {
                Execute(
                    unit,
                    """
                    UPDATE subject SET is_active = 0, updated_at = @now, updated_by = @user, row_version = row_version + 1
                    WHERE id = @id;
                    """,
                    new { now = Now(), user = user.Id, id });
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "subject", id,
                    OldValues: new { name = old.Name, hidden = false }, NewValues: new { name = old.Name, hidden = true }));
            }
            else
            {
                Execute(unit, "DELETE FROM subject WHERE id = @id;", new { id });
                work.History.Add(user, new HistoryEntry(
                    "REMOVE", "subject", id, OldValues: new { name = old.Name, nameHindi = old.Hindi }));
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    private static SubjectRecord? Subject(UnitOfWork unit, long id, long version) =>
        Query<(string Name, string? Hindi, long Version)>(
                unit, "SELECT name, name_hindi, row_version FROM subject WHERE id = @id AND is_active = 1;", new { id })
            .Where(row => row.Version == version)
            .Select(row => new SubjectRecord(row.Name, row.Hindi))
            .FirstOrDefault();

    private sealed record SubjectRecord(string Name, string? Hindi);

    // Returns why it cannot be saved, or null.
    private static string? SaveStudied(
        UnitOfWork unit, CurrentUser user, long year, long classId, SubjectChanges changes,
        Dictionary<string, long> ids, string now)
    {
        var before = Query<(long Id, long SubjectId, long Optional, long Order, string Name, long Version)>(
                unit,
                """
                SELECT c.id, c.subject_id, c.is_optional, c.sort_order, s.name, c.row_version
                FROM class_subject c JOIN subject s ON s.id = c.subject_id
                WHERE c.academic_year_id = @year AND c.class_level_id = @classId AND c.stream_id IS @StreamId;
                """,
                new { year, classId, changes.StreamId })
            .ToDictionary(row => row.SubjectId);
        var order = 0;

        if (changes.ReadVersions is { } read
            && (read.Count != before.Count
                || before.Values.Any(row => !read.TryGetValue(row.SubjectId, out var version) || version != row.Version)))
        {
            return ConcurrentChange.Message;
        }

        foreach (var chosen in changes.Studied)
        {
            if (!ids.TryGetValue(chosen.Name, out var subject))
            {
                return ConcurrentChange.Message;
            }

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
