using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Exams;
using SchoolManager.Domain.Exams;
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
    public const string NoPlace = "That section is not a section of the next class.";
    public const string NoFee = "That fee is not in the new year.";

    private const string PlaceKey = "new_year.placements";

    private const string Format = "yyyy-MM-dd";

    private readonly UnitOfWorkFactory _work = new(connections, clock);
    private readonly FeeSetupStore _fees = new(connections, clock);
    private readonly ResultsStore _results = new(connections, clock);

    public Result<NewYearState> Read()
    {
        var stale = StaleDecisions();

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            return Current(unit) is not { } current
                ? Failure<NewYearState>(NoYear)
                : Result.Success(State(unit, current, Next(unit, current), stale));
        });
    }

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

            // No months between the years, so no fees and no days are lost.
            if (dates.From.DayNumber - current.To.DayNumber > 31)
            {
                return Failure<bool>(SaveNewYearDatesAction.Gap(current.To));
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
                // Copied fee amounts have due dates of the old start, so they are made again for the new start (the fees are not made yet).
                // The amounts the Principal chose are kept (BUG-503).
                var kept = new List<(long Class, long? Stream, long Head, long Paise)>();

                if (next.From != dates.From)
                {
                    kept = Query<(long Class, long? Stream, long Head, long Paise)>(
                        unit,
                        """
                        SELECT p.class_level_id, p.stream_id, p.fee_head_id, ifnull((SELECT max(d.amount_paise) FROM fee_plan_due d WHERE d.fee_plan_id = p.id), 0)
                        FROM fee_plan p WHERE p.academic_year_id = @year;
                        """,
                        new { year = next.Id }).ToList();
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

                if (kept.Count > 0)
                {
                    _fees.CopyPlans(unit, user, current.Id, next.Id, dates.From);

                    foreach (var one in kept)
                    {
                        var plan = Query<long?>(
                            unit,
                            "SELECT id FROM fee_plan WHERE academic_year_id = @year AND class_level_id = @cls AND stream_id IS @stream AND fee_head_id = @head;",
                            new { year = next.Id, cls = one.Class, stream = one.Stream, head = one.Head }).FirstOrDefault();

                        if (plan is { } id)
                        {
                            _fees.ChangeAmount(unit, user, next.Id, id, one.Paise);
                        }
                    }
                }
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
                SELECT @next, o.class_level_id, o.stream_id, o.name,
                    (SELECT f.id FROM staff f WHERE f.id = o.class_teacher_id AND f.left_on IS NULL), @now, @user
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
                WHERE NOT EXISTS (SELECT 1 FROM section_teacher x WHERE x.class_section_id = n.id)
                    AND EXISTS (SELECT 1 FROM staff f WHERE f.id = t.staff_id AND f.left_on IS NULL);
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
        var stale = StaleDecisions();

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (Current(unit) is not { } current)
            {
                return Failure<NewYearStarted>(NoYear);
            }

            var next = Next(unit, current);
            var state = State(unit, current, next, stale);

            if (state.Problems.Count > 0 || next is null)
            {
                return Failure<NewYearStarted>(state.Problems.Count > 0 ? state.Problems[0] : NoDraft);
            }

            var moves = Moves(unit, current, next, stale);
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
            // A student who has a bus stop keeps it in the new year, from its first day, if the stop and its route are still in use
            // (RULE-38: a stop belongs to the student, not to a year). A student who stopped the bus or left has none. The bus fees
            // follow below, by the same rules as at any other time.
            var stopsKept = unit.Connection.Execute(
                """
                INSERT INTO student_transport (enrolment_id, bus_stop_id, from_date, created_at, created_by)
                SELECT ne.id, t.bus_stop_id, @start, @now, @user
                FROM student_transport t JOIN ny_move m ON m.old_enrolment = t.enrolment_id AND m.kind IN ('PROMOTED', 'REPEATED')
                JOIN enrolment ne ON ne.student_id = m.student_id AND ne.academic_year_id = @next
                JOIN bus_stop b ON b.id = t.bus_stop_id JOIN bus_route r ON r.id = b.route_id
                WHERE t.to_date IS NULL AND b.is_active = 1 AND r.is_active = 1;
                """,
                values, unit.Transaction);
            // Admission gives no roll number, so the students of each new section are numbered by name, from 1 (DEC-128).
            unit.Connection.Execute(
                """
                CREATE TEMP TABLE ny_roll AS
                SELECT e.id AS id, ROW_NUMBER() OVER (PARTITION BY e.class_section_id ORDER BY s.full_name COLLATE NOCASE, s.id) AS roll
                FROM enrolment e JOIN student s ON s.id = e.student_id WHERE e.academic_year_id = @next AND e.roll_no IS NULL;
                """,
                values, unit.Transaction);
            unit.Connection.Execute("UPDATE enrolment SET roll_no = (SELECT r.roll FROM ny_roll r WHERE r.id = enrolment.id) WHERE id IN (SELECT id FROM ny_roll);", transaction: unit.Transaction);
            unit.Connection.Execute("DROP TABLE ny_roll;", transaction: unit.Transaction);
            unit.Connection.Execute("DELETE FROM app_setting WHERE key = @key;", new { key = PlaceKey }, unit.Transaction);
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
                NewValues: new { label = next.Label, promoted = result.Promoted, repeated = result.Repeated, passedOut = result.PassedOut, fees = result.FeesMade, busStopsKept = stopsKept }));
            work.Commit();
            return Result.Success(result);
        });
    }

    public Result SavePlace(long sectionId, long? enrolmentId, long? newSectionId, CurrentUser user)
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

            if (newSectionId is { } wanted && Query<long>(
                unit,
                "SELECT count(*) FROM class_section WHERE id = @wanted AND academic_year_id = @year AND stream_id IS NOT NULL;",
                new { wanted, year = next.Id }).Single() == 0)
            {
                return Failure<bool>(NoPlace);
            }

            var placed = Placements(unit);
            var all = enrolmentId is null ? placed.Sections : placed.Students;
            var key = enrolmentId ?? sectionId;

            if (newSectionId is { } to)
            {
                all[key] = to;
            }
            else
            {
                all.Remove(key);
            }

            unit.Connection.Execute(
                """
                INSERT INTO app_setting (key, value, updated_at, updated_by) VALUES (@key, @value, @now, @user)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at, updated_by = excluded.updated_by;
                """,
                new { key = PlaceKey, value = System.Text.Json.JsonSerializer.Serialize(placed), now = Now(), user = user.Id }, unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "PLACE", "academic_year", next.Id,
                NewValues: new { placed = placed.Sections.Count + placed.Students.Count }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result SaveFees(IReadOnlyList<NewYearFeeChange> changes, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(changes);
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

            foreach (var change in changes)
            {
                if (!_fees.ChangeAmount(unit, user, next.Id, change.PlanId, change.Paise))
                {
                    return Failure<bool>(NoFee);
                }
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    // The decisions of the principal that are older than the suggestion of the marks as they are now (BUG-389, BUG-485). A finalised
    // class is left alone. This reads with its own connections, before the one piece of work that may write.
    private HashSet<long> StaleDecisions()
    {
        var saved = _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            return Result.Success(Query<(long Enrolment, long Section, string Suggestion)>(
                    unit,
                    """
                    SELECT e.id, e.class_section_id, f.suggestion FROM enrolment e JOIN final_result f ON f.enrolment_id = e.id
                    JOIN academic_year y ON y.id = e.academic_year_id AND y.is_current = 1
                    WHERE f.decision IS NOT NULL AND f.finalised_at IS NULL;
                    """)
                .ToList());
        });

        var stale = new HashSet<long>();

        if (!saved.IsSuccess)
        {
            return stale;
        }

        foreach (var section in saved.Value.GroupBy(one => one.Section))
        {
            var inputs = _results.ReadInputs(section.Key);

            if (!inputs.IsSuccess)
            {
                continue;
            }

            var now = WorkOutResultsAction.WorkOut(inputs.Value).ToDictionary(
                one => one.EnrolmentId,
                one => one.Output.Suggestion switch { ResultSuggestion.Promote => "PROMOTE", ResultSuggestion.Repeat => "REPEAT", _ => "PRINCIPAL_TO_DECIDE" });

            foreach (var one in section.Where(one => !now.TryGetValue(one.Enrolment, out var current) || current != one.Suggestion))
            {
                stale.Add(one.Enrolment);
            }
        }

        return stale;
    }

    private static Placed Placements(UnitOfWork unit)
    {
        var value = Query<string>(unit, "SELECT value FROM app_setting WHERE key = @key;", new { key = PlaceKey }).FirstOrDefault();

        try
        {
            return value is null
                ? new Placed([], [])
                : System.Text.Json.JsonSerializer.Deserialize<Placed>(value) ?? new Placed([], []);
        }
        catch (System.Text.Json.JsonException)
        {
            return new Placed([], []);
        }
    }

    // What is read: the year now, and the new one if its dates are saved.

    private sealed record Year(long Id, string Label, DateOnly From, DateOnly To);

    private sealed record Move(
        long Enrolment, long StudentId, long? Target, string? Kind, string Class, string Section, string? Missing,
        long OldSection, string Student, bool NeedsPlace, List<(long Id, string Name)>? Choices);

    // Where the principal has placed students: whole sections by their old section, and single students by their enrolment.
    private sealed record Placed(Dictionary<long, long> Sections, Dictionary<long, long> Students);

    private static Year? Current(UnitOfWork unit) => Query<(long Id, string Label, string From, string To)>(
            unit, "SELECT id, label, start_date, end_date FROM academic_year WHERE is_current = 1;")
        .Select(row => new Year(row.Id, row.Label, Date(row.From), Date(row.To))).FirstOrDefault();

    // The new year is the one that starts after the current one. Earlier years are history.
    private static Year? Next(UnitOfWork unit, Year current) => Query<(long Id, string Label, string From, string To)>(
            unit,
            "SELECT id, label, start_date, end_date FROM academic_year WHERE is_current = 0 AND start_date > @start ORDER BY start_date LIMIT 1;",
            new { start = Text(current.From) })
        .Select(row => new Year(row.Id, row.Label, Date(row.From), Date(row.To))).FirstOrDefault();

    private static NewYearState State(UnitOfWork unit, Year current, Year? next, HashSet<long> stale)
    {
        var moves = Moves(unit, current, next, stale);
        var places = Placements(unit);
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
            (int)sectionsToCopy, (int)subjectsToCopy, (int)plansToCopy, classes, nextSections, byClass, Problems(next, moves),
            Places(moves, places), next is null ? [] : FeeLines(unit, next), Notes(unit, current, next));
    }

    // The sections that lost their class teacher because the teacher has left. The year can start, but the principal should know.
    private static List<string> Notes(UnitOfWork unit, Year current, Year? next)
    {
        if (next is null)
        {
            return [];
        }

        var names = Query<string>(
                unit,
                $"""
                SELECT {ClassOf} || ' ' || n.name FROM class_section n JOIN class_level l ON l.id = n.class_level_id LEFT JOIN stream t ON t.id = n.stream_id
                JOIN class_section o ON o.academic_year_id = @cur AND o.class_level_id = n.class_level_id
                    AND ifnull(o.stream_id, 0) = ifnull(n.stream_id, 0) AND o.name = n.name
                WHERE n.academic_year_id = @next AND n.class_teacher_id IS NULL AND o.class_teacher_id IS NOT NULL
                ORDER BY l.sort_order, ifnull(n.stream_id, 0), n.name;
                """,
                new { cur = current.Id, next = next.Id })
            .ToList();

        return names.Count == 0
            ? []
            : [$"{string.Join(", ", names)} {(names.Count == 1 ? "has" : "have")} no class teacher because the teacher has left. Choose one under Classes."];
    }

    private static List<NewYearFee> FeeLines(UnitOfWork unit, Year next) => Query<(long Id, string Class, string Fee, long Paise)>(
            unit,
            $"""
            SELECT p.id, {ClassOf}, h.name, ifnull((SELECT max(d.amount_paise) FROM fee_plan_due d WHERE d.fee_plan_id = p.id), 0)
            FROM fee_plan p JOIN class_level l ON l.id = p.class_level_id LEFT JOIN stream t ON t.id = p.stream_id JOIN fee_head h ON h.id = p.fee_head_id
            WHERE p.academic_year_id = @year ORDER BY l.sort_order, ifnull(p.stream_id, 0), h.priority;
            """,
            new { year = next.Id })
        .Select(row => new NewYearFee(row.Id, row.Class, row.Fee, row.Paise))
        .ToList();

    private static List<NewYearPlace> Places(List<Move> moves, Placed placed) => moves
        .Where(one => one.Choices is not null)
        .GroupBy(one => one.OldSection)
        .Select(group => new NewYearPlace(
            group.Key, group.First().Section, group.First().Choices!.Select(one => new NewYearChoice(one.Id, one.Name)).ToList(),
            placed.Sections.TryGetValue(group.Key, out var whole) ? whole : null,
            group.Select(one => new NewYearStudentPlace(one.Enrolment, one.Student, placed.Students.TryGetValue(one.Enrolment, out var own) ? own : null)).ToList()))
        .ToList();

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

        var unplaced = moves.Where(one => one.NeedsPlace).ToList();

        if (unplaced.Count > 0)
        {
            var names = unplaced.Take(5).Select(one => $"{one.Student} ({one.Section})");
            problems.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{unplaced.Count} {(unplaced.Count == 1 ? "student needs" : "students need")} a stream in the next class: {string.Join(", ", names)}{(unplaced.Count > 5 ? $" and {unplaced.Count - 5} more" : string.Empty)}. Choose it in the step for moving up."));
        }

        foreach (var group in moves.Where(one => one.Missing is not null).GroupBy(one => one.Missing!).OrderBy(one => one.Key, StringComparer.Ordinal))
        {
            problems.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{group.Key} is not in the new year. {group.Count()} {(group.Count() == 1 ? "student would" : "students would")} move there. Add it in the step for classes."));
        }

        return problems;
    }

    private static List<Move> Moves(UnitOfWork unit, Year current, Year? next, HashSet<long> stale)
    {
        var placed = Placements(unit);
        var levels = Query<(long Id, long Order)>(unit, "SELECT id, sort_order FROM class_level WHERE is_active = 1 ORDER BY sort_order;").ToList();
        var nextSections = next is null
            ? []
            : Query<(long Id, long Level, long? Stream, string Name)>(
                    unit,
                    "SELECT id, class_level_id, stream_id, name FROM class_section WHERE academic_year_id = @year;",
                    new { year = next.Id })
                .ToDictionary(row => (row.Level, row.Stream ?? 0, row.Name.ToUpperInvariant()), row => row.Id);

        // The sections of the new year that belong to a stream, by class.
        var streamed = next is null
            ? []
            : Query<(long Id, long Level, string Name)>(
                    unit,
                    $"""
                    SELECT o.id, o.class_level_id, {ClassOf} || ' ' || o.name FROM class_section o JOIN class_level l ON l.id = o.class_level_id
                    JOIN stream t ON t.id = o.stream_id WHERE o.academic_year_id = @year ORDER BY t.name, o.name;
                    """,
                    new { year = next.Id })
                .GroupBy(row => row.Level)
                .ToDictionary(group => group.Key, group => group.Select(row => (row.Id, row.Name)).ToList());

        var list = new List<Move>();

        foreach (var row in Query<(long Id, long StudentId, long Level, long? Stream, string Name, long Order, string Class, string Section, string? Decision, string? Suggestion, long Finalised, long OldSection, string Student)>(
                unit,
                $"""
                SELECT e.id, e.student_id, o.class_level_id, o.stream_id, o.name, l.sort_order,
                    {ClassOf}, {ClassOf} || ' ' || o.name, f.decision, f.suggestion, f.finalised_at IS NOT NULL, o.id, s.full_name
                FROM enrolment e JOIN student s ON s.id = e.student_id JOIN class_section o ON o.id = e.class_section_id
                JOIN class_level l ON l.id = o.class_level_id LEFT JOIN stream t ON t.id = o.stream_id
                LEFT JOIN final_result f ON f.enrolment_id = e.id
                WHERE e.academic_year_id = @year AND e.left_on IS NULL AND s.status = 'ACTIVE'
                    AND NOT EXISTS (SELECT 1 FROM certificate c WHERE c.student_id = s.id AND c.kind = 'TC' AND c.cancelled_at IS NULL)
                ORDER BY l.sort_order, ifnull(o.stream_id, 0), o.name, e.id;
                """,
                new { year = current.Id }))
        {
            // The principal's decision wins, if the result is final or the decision was made on the suggestion as it is now (BUG-485).
            // Without a decision, a finalised result suggests, and a pass line decides nothing before that.
            var decision = row.Finalised == 0 && stale.Contains(row.Id)
                ? null
                : row.Decision ?? (row.Finalised == 1 && row.Suggestion is "PROMOTE" or "REPEAT" ? row.Suggestion : null);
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
            var needsPlace = false;
            List<(long Id, string Name)>? choices = null;

            if (kind is "PROMOTED" or "REPEATED" && next is not null)
            {
                var level = kind == "PROMOTED" ? after!.Value : row.Level;

                if (nextSections.TryGetValue((level, row.Stream ?? 0, row.Name.ToUpperInvariant()), out var found))
                {
                    target = found;
                }
                else if (row.Stream is null && streamed.TryGetValue(level, out var options))
                {
                    // A class without streams moving into one with streams: the principal says where each student goes.
                    choices = options;
                    var wanted = placed.Students.TryGetValue(row.Id, out var own) ? own : placed.Sections.TryGetValue(row.OldSection, out var whole) ? whole : (long?)null;

                    if (wanted is { } chosen && options.Any(one => one.Id == chosen))
                    {
                        target = chosen;
                    }
                    else
                    {
                        needsPlace = true;
                    }
                }
                else
                {
                    missing = Query<string>(
                        unit,
                        $"SELECT l.name || ifnull(' ' || (SELECT t.name FROM stream t WHERE t.id = @stream), '') FROM class_level l WHERE l.id = @level;",
                        new { level, stream = row.Stream }).Single() + " " + row.Name;
                }
            }

            list.Add(new Move(row.Id, row.StudentId, target, kind, row.Class, row.Section, missing, row.OldSection, row.Student, needsPlace, choices));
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
