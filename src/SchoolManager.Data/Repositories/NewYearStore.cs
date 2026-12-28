using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>
/// Starting a new school year (TASK-066, UI-45, RULE-11, RULE-35). The first steps save into the new year, which is not current, so
/// they can be left and continued. The last step is one transaction for the whole school. Old fees are never touched: they keep
/// their students and due dates, so what the school is owed is the same before and after, except for the new year's fees.
/// </summary>
public sealed class NewYearStore(DbConnectionFactory connections, IClock clock) : INewYearStore
{
    public const string NoYear = "The school year is not set up yet.";
    public const string NoDraft = "Save the dates of the new year first.";

    public const string Stopped = "The new year could not be started. Nothing was changed. Try again.";
    public const string Exists = "That year name is already used by another school year.";
    public const string SectionExists = "That section is already in the new year.";
    public const string NoClass = "That class was not found.";

    private const string Format = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);
    private readonly FeeSetupStore _fees = new(connections, clock);

    public Result<NewYearState> Read() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        return Current(unit) is not { } current
            ? Failure<NewYearState>(NoYear)
            : Result.Success(State(unit, current, Next(unit, current)));
    });

    public Result SaveDates(NewYearDates dates, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(dates);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Current(unit) is not { } current)
            {
                return Failure<bool>(NoYear);
            }

            if (dates.From <= current.To)
            {
                return Failure<bool>(SaveNewYearDatesAction.AfterCurrent(current.To));
            }

            var next = Next(unit, current);

            if (Query<long>(unit, "SELECT count(*) FROM academic_year WHERE label = @label AND id <> @id;", new { label = dates.Label, id = next?.Id ?? 0 }).Single() > 0)
            {
                return Failure<bool>(Exists);
            }

            var now = Now();

            if (next is null)
            {
                var id = unit.Connection.ExecuteScalar<long>(
                    """
                    INSERT INTO academic_year (label, start_date, end_date, is_current, is_closed, created_at, created_by)
                    VALUES (@label, @start, @to, 0, 0, @now, @user) RETURNING id;
                    """,
                    new { label = dates.Label, start = Text(dates.From), to = Text(dates.To), now, user = user.Id }, unit.Transaction);
                unit.History.Add(user, new HistoryEntry("ADD", "academic_year", id, NewValues: new { label = dates.Label, start = Text(dates.From), to = Text(dates.To) }));
            }
            else if (next.Label != dates.Label || next.From != dates.From || next.To != dates.To)
            {
                // Copied fee amounts have due dates of the old start, so they are made again by the next copy (the fees are not made yet).
                if (next.From != dates.From)
                {
                    DropCopiedFees(unit, next.Id);
                }

                unit.Connection.Execute(
                    """
                    UPDATE academic_year SET label = @label, start_date = @start, end_date = @to, updated_at = @now, updated_by = @user,
                        row_version = row_version + 1 WHERE id = @id;
                    """,
                    new { label = dates.Label, start = Text(dates.From), to = Text(dates.To), now, user = user.Id, id = next.Id }, unit.Transaction);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "academic_year", next.Id,
                    OldValues: new { label = next.Label, start = Text(next.From), to = Text(next.To) },
                    NewValues: new { label = dates.Label, start = Text(dates.From), to = Text(dates.To) }));
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<int> CopyClasses(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Current(unit) is not { } current)
            {
                return Failure<int>(NoYear);
            }

            if (Next(unit, current) is not { } next)
            {
                return Failure<int>(NoDraft);
            }

            var values = new { cur = current.Id, next = next.Id, now = Now(), user = user.Id };
            var sections = unit.Connection.Execute(
                """
                INSERT INTO class_section (academic_year_id, class_level_id, stream_id, name, class_teacher_id, created_at, created_by)
                SELECT @next, o.class_level_id, o.stream_id, o.name, o.class_teacher_id, @now, @user
                FROM class_section o
                WHERE o.academic_year_id = @cur AND NOT EXISTS (
                    SELECT 1 FROM class_section n WHERE n.academic_year_id = @next AND n.class_level_id = o.class_level_id
                        AND ifnull(n.stream_id, 0) = ifnull(o.stream_id, 0) AND n.name = o.name)
                ORDER BY o.id;
                """,
                values, unit.Transaction);
            var subjects = unit.Connection.Execute(
                """
                INSERT INTO class_subject (academic_year_id, class_level_id, stream_id, subject_id, is_optional, sort_order, created_at, created_by)
                SELECT @next, c.class_level_id, c.stream_id, c.subject_id, c.is_optional, c.sort_order, @now, @user
                FROM class_subject c
                WHERE c.academic_year_id = @cur AND NOT EXISTS (
                    SELECT 1 FROM class_subject n WHERE n.academic_year_id = @next AND n.class_level_id = c.class_level_id
                        AND ifnull(n.stream_id, 0) = ifnull(c.stream_id, 0) AND n.subject_id = c.subject_id)
                ORDER BY c.id;
                """,
                values, unit.Transaction);

            // The teachers of a section follow it, in the sections that were just made or are still without them.
            var teachers = unit.Connection.Execute(
                """
                INSERT OR IGNORE INTO section_teacher (class_section_id, staff_id, subject_id, created_at, created_by)
                SELECT n.id, t.staff_id, t.subject_id, @now, @user
                FROM section_teacher t JOIN class_section o ON o.id = t.class_section_id AND o.academic_year_id = @cur
                JOIN class_section n ON n.academic_year_id = @next AND n.class_level_id = o.class_level_id
                    AND ifnull(n.stream_id, 0) = ifnull(o.stream_id, 0) AND n.name = o.name
                WHERE NOT EXISTS (SELECT 1 FROM section_teacher x WHERE x.class_section_id = n.id);
                """,
                values, unit.Transaction);

            if (sections > 0)
            {
                unit.History.Add(user, new HistoryEntry("ADD", "class_section", next.Id, NewValues: new { year = next.Label, sections, teachers }));
            }

            if (subjects > 0)
            {
                unit.History.Add(user, new HistoryEntry("ADD", "class_subject", next.Id, NewValues: new { year = next.Label, subjects }));
            }

            work.Commit();
            return Result.Success(sections);
        });
    }

    public Result AddSection(long classId, long? streamId, string name, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Current(unit) is not { } current)
            {
                return Failure<bool>(NoYear);
            }

            if (Next(unit, current) is not { } next)
            {
                return Failure<bool>(NoDraft);
            }

            if (Query<long>(unit, "SELECT count(*) FROM class_level WHERE id = @classId AND is_active = 1;", new { classId }).Single() == 0)
            {
                return Failure<bool>(NoClass);
            }

            if (Query<long>(
                unit,
                "SELECT count(*) FROM class_section WHERE academic_year_id = @year AND class_level_id = @classId AND ifnull(stream_id, 0) = ifnull(@streamId, 0) AND name = @name COLLATE NOCASE;",
                new { year = next.Id, classId, streamId, name }).Single() > 0)
            {
                return Failure<bool>(SectionExists);
            }

            var id = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO class_section (academic_year_id, class_level_id, stream_id, name, created_at, created_by)
                VALUES (@year, @classId, @streamId, @name, @now, @user) RETURNING id;
                """,
                new { year = next.Id, classId, streamId, name, now = Now(), user = user.Id }, unit.Transaction);
            unit.History.Add(user, new HistoryEntry("ADD", "class_section", id, NewValues: new { year = next.Label, classId, streamId, name }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<int> CopyFees(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Current(unit) is not { } current)
            {
                return Failure<int>(NoYear);
            }

            if (Next(unit, current) is not { } next)
            {
                return Failure<int>(NoDraft);
            }

            var made = _fees.CopyPlans(unit, user, current.Id, next.Id, next.From);
            var rules = unit.Connection.Execute(
                """
                INSERT INTO sibling_discount_rule (academic_year_id, child_position, percent_bp, created_at, created_by)
                SELECT @next, r.child_position, r.percent_bp, @now, @user FROM sibling_discount_rule r
                WHERE r.academic_year_id = @cur AND NOT EXISTS (
                    SELECT 1 FROM sibling_discount_rule n WHERE n.academic_year_id = @next AND n.child_position = r.child_position);
                """,
                new { cur = current.Id, next = next.Id, now = Now(), user = user.Id }, unit.Transaction);

            if (rules > 0)
            {
                unit.History.Add(user, new HistoryEntry("EDIT", "sibling_discount_rule", next.Id, NewValues: new { year = next.Label, rules }));
            }

            work.Commit();
            return Result.Success(made);
        });
    }

    public Result<NewYearStarted> Start(CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        try
        {
            return StartInside(user);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // The one transaction is rolled back when it stops, so the school is as it was.
            return Failure<NewYearStarted>(Stopped);
        }
    }

    private Result<NewYearStarted> StartInside(CurrentUser user)
    {
        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Current(unit) is not { } current)
            {
                return Failure<NewYearStarted>(NoYear);
            }

            var next = Next(unit, current);
            var state = State(unit, current, next);

            if (state.Problems.Count > 0 || next is null)
            {
                return Failure<NewYearStarted>(state.Problems.Count > 0 ? state.Problems[0] : NoDraft);
            }

            var moves = Moves(unit, current, next);
            var now = Now();
            var lastEnrolment = Query<long>(unit, "SELECT ifnull(max(id), 0) FROM enrolment;").Single();

            // The moves are written down once, so that every step below works on the same students.
            unit.Connection.Execute("CREATE TEMP TABLE ny_move (old_enrolment INTEGER PRIMARY KEY, student_id INTEGER NOT NULL, target INTEGER, kind TEXT NOT NULL);", transaction: unit.Transaction);

            foreach (var move in moves.Where(one => one.Kind is not null))
            {
                unit.Connection.Execute(
                    "INSERT INTO ny_move (old_enrolment, student_id, target, kind) VALUES (@Enrolment, @StudentId, @Target, @Kind);",
                    move, unit.Transaction);
            }

            var values = new { cur = current.Id, next = next.Id, start = Text(next.From), end = Text(current.To), now, user = user.Id };

            // One current year at a time, so the old one is switched off first.
            unit.Connection.Execute(
                "UPDATE academic_year SET is_current = 0, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @cur;", values, unit.Transaction);
            unit.Connection.Execute(
                "UPDATE academic_year SET is_current = 1, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @next;", values, unit.Transaction);

            unit.Connection.Execute(
                """
                INSERT INTO enrolment (student_id, academic_year_id, class_section_id, joined_on, is_new_admission, created_at, created_by)
                SELECT m.student_id, @next, m.target, @start, 0, @now, @user FROM ny_move m
                WHERE m.kind IN ('PROMOTED', 'REPEATED') ORDER BY m.old_enrolment;
                """,
                values, unit.Transaction);
            unit.Connection.Execute(
                """
                UPDATE enrolment SET outcome = (SELECT m.kind FROM ny_move m WHERE m.old_enrolment = enrolment.id),
                    updated_at = @now, updated_by = @user, row_version = row_version + 1
                WHERE id IN (SELECT old_enrolment FROM ny_move);
                """,
                values, unit.Transaction);
            unit.Connection.Execute(
                """
                UPDATE student SET status = 'PASSED_OUT', left_on = @end, left_reason = 'Passed out', updated_at = @now, updated_by = @user,
                    row_version = row_version + 1
                WHERE id IN (SELECT student_id FROM ny_move WHERE kind = 'PASSED_OUT');
                """,
                values, unit.Transaction);

            // Optional subjects and fees a student does not pay follow the student into the new class, where the class has them.
            unit.Connection.Execute(
                """
                INSERT INTO student_subject (enrolment_id, class_subject_id, created_at, created_by)
                SELECT DISTINCT ne.id, nc.id, @now, @user
                FROM student_subject ss JOIN class_subject oc ON oc.id = ss.class_subject_id
                JOIN ny_move m ON m.old_enrolment = ss.enrolment_id AND m.kind IN ('PROMOTED', 'REPEATED')
                JOIN enrolment ne ON ne.student_id = m.student_id AND ne.academic_year_id = @next
                JOIN class_section ts ON ts.id = ne.class_section_id
                JOIN class_subject nc ON nc.academic_year_id = @next AND nc.class_level_id = ts.class_level_id
                    AND ifnull(nc.stream_id, 0) = ifnull(ts.stream_id, 0) AND nc.subject_id = oc.subject_id;
                """,
                values, unit.Transaction);
            unit.Connection.Execute(
                """
                INSERT INTO fee_opt_out (enrolment_id, fee_head_id, reason, created_at, created_by)
                SELECT ne.id, o.fee_head_id, o.reason, @now, @user
                FROM fee_opt_out o JOIN ny_move m ON m.old_enrolment = o.enrolment_id AND m.kind IN ('PROMOTED', 'REPEATED')
                JOIN enrolment ne ON ne.student_id = m.student_id AND ne.academic_year_id = @next;
                """,
                values, unit.Transaction);
            unit.Connection.Execute("DROP TABLE ny_move;", transaction: unit.Transaction);

            // The fees of the new year, by RULE-24, for the students who were just put in a class.
            var fees = ChargeRepository.MakeForNew(unit, clock, user, lastEnrolment);

            if (!fees.IsSuccess)
            {
                return Result.Failure<NewYearStarted>(fees.Error!);
            }

            var result = new NewYearStarted(
                moves.Count(one => one.Kind == "PROMOTED"), moves.Count(one => one.Kind == "REPEATED"),
                moves.Count(one => one.Kind == "PASSED_OUT"), fees.Value.Made);
            unit.History.Add(user, new HistoryEntry(
                "START", "academic_year", next.Id,
                OldValues: new { label = current.Label },
                NewValues: new { label = next.Label, promoted = result.Promoted, repeated = result.Repeated, passedOut = result.PassedOut, fees = result.FeesMade }));
            work.Commit();
            return Result.Success(result);
        });
    }

    // What is read: the year now, and the new one if its dates are saved.

    private sealed record Year(long Id, string Label, DateOnly From, DateOnly To);

    private sealed record Move(long Enrolment, long StudentId, long? Target, string? Kind, string Class, string Section, string? Missing);

    private static Year? Current(UnitOfWork unit) => Query<(long Id, string Label, string From, string To)>(
            unit, "SELECT id, label, start_date, end_date FROM academic_year WHERE is_current = 1;")
        .Select(row => new Year(row.Id, row.Label, Date(row.From), Date(row.To))).FirstOrDefault();

    // The new year is the one that starts after the current one. Earlier years are history.
    private static Year? Next(UnitOfWork unit, Year current) => Query<(long Id, string Label, string From, string To)>(
            unit,
            "SELECT id, label, start_date, end_date FROM academic_year WHERE is_current = 0 AND start_date > @start ORDER BY start_date LIMIT 1;",
            new { start = Text(current.From) })
        .Select(row => new Year(row.Id, row.Label, Date(row.From), Date(row.To))).FirstOrDefault();

    private static NewYearState State(UnitOfWork unit, Year current, Year? next)
    {
        var moves = Moves(unit, current, next);
        var classes = Query<(long Id, string Name, long? Stream, string? StreamName)>(
                unit,
                """
                SELECT l.id, l.name, t.id, t.name FROM class_level l
                LEFT JOIN stream t ON t.id IN (SELECT DISTINCT o.stream_id FROM class_section o WHERE o.class_level_id = l.id AND o.academic_year_id = @year)
                WHERE l.is_active = 1 ORDER BY l.sort_order, t.name;
                """,
                new { year = current.Id })
            .Select(row => new NewYearClass(row.Id, row.Stream, row.Name + (row.StreamName is null ? string.Empty : " " + row.StreamName)))
            .ToList();

        var byClass = moves.GroupBy(one => one.Class).Select(group => new NewYearMove(
            group.Key, group.Count(one => one.Kind == "PROMOTED"), group.Count(one => one.Kind == "REPEATED"),
            group.Count(one => one.Kind == "PASSED_OUT"), group.Count(one => one.Kind is null))).ToList();
        var nextSections = next is null
            ? []
            : Query<string>(
                    unit,
                    $"""
                    SELECT {ClassOf} || ' ' || o.name FROM class_section o JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                    WHERE o.academic_year_id = @year ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name;
                    """,
                    new { year = next.Id })
                .ToList();
        var sectionsToCopy = next is null
            ? Query<long>(unit, "SELECT count(*) FROM class_section WHERE academic_year_id = @year;", new { year = current.Id }).Single()
            : Query<long>(
                unit,
                """
                SELECT count(*) FROM class_section o WHERE o.academic_year_id = @cur AND NOT EXISTS (
                    SELECT 1 FROM class_section n WHERE n.academic_year_id = @next AND n.class_level_id = o.class_level_id
                        AND ifnull(n.stream_id, 0) = ifnull(o.stream_id, 0) AND n.name = o.name);
                """,
                new { cur = current.Id, next = next.Id }).Single();
        var subjectsToCopy = Query<long>(
            unit,
            """
            SELECT count(*) FROM class_subject c WHERE c.academic_year_id = @cur AND (@next = 0 OR NOT EXISTS (
                SELECT 1 FROM class_subject n WHERE n.academic_year_id = @next AND n.class_level_id = c.class_level_id
                    AND ifnull(n.stream_id, 0) = ifnull(c.stream_id, 0) AND n.subject_id = c.subject_id));
            """,
            new { cur = current.Id, next = next?.Id ?? 0 }).Single();
        var plansToCopy = Query<long>(
            unit,
            """
            SELECT count(*) FROM fee_plan p JOIN fee_head h ON h.id = p.fee_head_id AND h.is_active = 1
            WHERE p.academic_year_id = @cur AND (@next = 0 OR NOT EXISTS (
                SELECT 1 FROM fee_plan n WHERE n.academic_year_id = @next AND n.class_level_id = p.class_level_id
                    AND ifnull(n.stream_id, 0) = ifnull(p.stream_id, 0) AND n.fee_head_id = p.fee_head_id));
            """,
            new { cur = current.Id, next = next?.Id ?? 0 }).Single();

        return new NewYearState(
            new NewYearDates(current.Label, current.From, current.To),
            next is null ? null : new NewYearDates(next.Label, next.From, next.To),
            (int)sectionsToCopy, (int)subjectsToCopy, (int)plansToCopy, classes, nextSections, byClass, Problems(next, moves));
    }

    // The check of UI-45. Starting the year is refused while it finds anything.
    private static List<string> Problems(Year? next, List<Move> moves)
    {
        var problems = new List<string>();

        if (next is null)
        {
            problems.Add(NoDraft);
            return problems;
        }

        var undecided = moves.Where(one => one.Kind is null).GroupBy(one => one.Section).OrderBy(one => one.Key, StringComparer.Ordinal).ToList();

        if (undecided.Count > 0)
        {
            var total = undecided.Sum(group => group.Count());
            problems.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{total} {(total == 1 ? "student has" : "students have")} no moving-up decision: {string.Join(", ", undecided.Select(group => $"{group.Key} ({group.Count()})"))}. Decide on the Results page."));
        }

        foreach (var group in moves.Where(one => one.Missing is not null).GroupBy(one => one.Missing!).OrderBy(one => one.Key, StringComparer.Ordinal))
        {
            problems.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{group.Key} is not in the new year. {group.Count()} {(group.Count() == 1 ? "student would" : "students would")} move there. Add it in the step for classes."));
        }

        return problems;
    }

    private static List<Move> Moves(UnitOfWork unit, Year current, Year? next)
    {
        var levels = Query<(long Id, long Order)>(unit, "SELECT id, sort_order FROM class_level WHERE is_active = 1 ORDER BY sort_order;").ToList();
        var nextSections = next is null
            ? []
            : Query<(long Id, long Level, long? Stream, string Name)>(
                    unit,
                    "SELECT id, class_level_id, stream_id, name FROM class_section WHERE academic_year_id = @year;",
                    new { year = next.Id })
                .ToDictionary(row => (row.Level, row.Stream ?? 0, row.Name.ToUpperInvariant()), row => row.Id);

        var list = new List<Move>();

        foreach (var row in Query<(long Id, long StudentId, long Level, long? Stream, string Name, long Order, string Class, string Section, string? Decision, string? Suggestion, long Finalised)>(
                unit,
                $"""
                SELECT e.id, e.student_id, o.class_level_id, o.stream_id, o.name, l.sort_order,
                    {ClassOf}, {ClassOf} || ' ' || o.name, f.decision, f.suggestion, f.finalised_at IS NOT NULL
                FROM enrolment e JOIN student s ON s.id = e.student_id JOIN class_section o ON o.id = e.class_section_id
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                LEFT JOIN final_result f ON f.enrolment_id = e.id
                WHERE e.academic_year_id = @year AND e.left_on IS NULL AND s.status = 'ACTIVE'
                    AND NOT EXISTS (SELECT 1 FROM certificate c WHERE c.student_id = s.id AND c.kind = 'TC' AND c.cancelled_at IS NULL)
                ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, e.id;
                """,
                new { year = current.Id }))
        {
            // The principal's decision wins. Without one, a finalised result suggests, and a pass line decides nothing before that.
            var decision = row.Decision ?? (row.Finalised == 1 && row.Suggestion is "PROMOTE" or "REPEAT" ? row.Suggestion : null);
            var place = levels.FindIndex(one => one.Id == row.Level);
            long? after = place >= 0 && place + 1 < levels.Count ? levels[place + 1].Id : null;

            string? kind = decision switch
            {
                "PROMOTE" => after is null ? "PASSED_OUT" : "PROMOTED",
                "REPEAT" => "REPEATED",
                _ => null,
            };

            long? target = null;
            string? missing = null;

            if (kind is "PROMOTED" or "REPEATED" && next is not null)
            {
                var level = kind == "PROMOTED" ? after!.Value : row.Level;

                if (nextSections.TryGetValue((level, row.Stream ?? 0, row.Name.ToUpperInvariant()), out var found))
                {
                    target = found;
                }
                else
                {
                    missing = Query<string>(
                        unit,
                        $"SELECT l.name || ifnull(' ' || (SELECT t.name FROM stream t WHERE t.id = @stream), '') FROM class_level l WHERE l.id = @level;",
                        new { level, stream = row.Stream }).Single() + " " + row.Name;
                }
            }

            list.Add(new Move(row.Id, row.StudentId, target, kind, row.Class, row.Section, missing));
        }

        return list;
    }

    private const string ClassOf = "l.name || ifnull(' ' || t.name, '')";

    private void DropCopiedFees(UnitOfWork unit, long year)
    {
        unit.Connection.Execute("DELETE FROM fee_plan_due WHERE fee_plan_id IN (SELECT id FROM fee_plan WHERE academic_year_id = @year);", new { year }, unit.Transaction);
        unit.Connection.Execute("DELETE FROM fee_plan WHERE academic_year_id = @year;", new { year }, unit.Transaction);
    }

    private static Result<T> Failure<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static string Text(DateOnly day) => day.ToString(Format, CultureInfo.InvariantCulture);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Format, CultureInfo.InvariantCulture);

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static IEnumerable<T> Query<T>(UnitOfWork unit, string sql, object? values = null) =>
        unit.Connection.Query<T>(sql, values, unit.Transaction);
}
