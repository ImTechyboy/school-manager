using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Transport;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>Students and their stops (TASK-072, TBL-65). Every change makes the bus fees follow (RULE-24, RULE-38).</summary>
public sealed partial class TransportStore
{
    private const string Dates = "yyyy-MM-dd";

    // Students who have this stop now and have not left.
    // Only this school year: a stop of last year does not fill a seat (BUG-569).
    private const string Riding = "(t.from_date <= @today AND (t.to_date IS NULL OR t.to_date >= @today))";

    // A stop that runs today or starts on a later day, and has not ended (BUG-633).
    internal const string Open = "(t.to_date IS NULL OR t.to_date >= @today)";

    private const string Live = Riding + " AND e.left_on IS NULL AND e.academic_year_id = (SELECT id FROM academic_year WHERE is_current = 1)";

    public Result<RouteSeats> Students(long routeId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        if (RoutesOf(unit, clock.Today).Value.FirstOrDefault(one => one.Id == routeId) is not { } route)
        {
            return Result.Failure<RouteSeats>(new AppError(AppErrorKind.Rule, TransportRules.NoRoute));
        }

        var seats = (int)unit.Connection.ExecuteScalar<long>(
            "SELECT ifnull((SELECT v.seats FROM bus_route r JOIN vehicle v ON v.id = r.vehicle_id WHERE r.id = @routeId), 0);",
            new { routeId },
            unit.Transaction);
        var students = unit.Connection
            .Query<(long Stop, long Id, string Name, string AdmissionNo, string Class, string From)>(
                $"""
                SELECT b.id, s.id, s.full_name, s.admission_no, l.name || ifnull(' ' || m.name, '') || ' ' || c.name, t.from_date
                FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id
                JOIN enrolment e ON e.id = t.enrolment_id JOIN student s ON s.id = e.student_id
                JOIN class_section c ON c.id = e.class_section_id JOIN class_level l ON l.id = c.class_level_id
                LEFT JOIN stream m ON m.id = c.stream_id
                WHERE b.route_id = @routeId AND {Live}
                ORDER BY s.full_name COLLATE NOCASE, s.id;
                """,
                new { routeId, today = Text(clock.Today) },
                unit.Transaction)
            .ToLookup(row => row.Stop, row => new StopStudent(row.Id, row.Name, row.AdmissionNo, row.Class, Date(row.From)));
        var stops = StopsOf(unit, routeId, clock.Today).Value
            .Select(stop => new StopWithStudents(stop, [.. students[stop.Id]]))
            .ToList();

        return Result.Success(new RouteSeats(route, seats, stops.Sum(one => one.Students.Count), stops));
    });

    public Result<BusAssigned> Assign(long studentId, long stopId, DateOnly from, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var done = AssignIn(unit, clock, user, studentId, stopId, from, fees: true);

            if (done.IsSuccess)
            {
                work.Commit();
            }

            return done;
        });
    }

    /// <summary>
    /// Gives the stop inside a transaction that is already open. A new admission uses this too, and makes its
    /// fees itself afterwards (<paramref name="fees"/> false).
    /// </summary>
    internal static Result<BusAssigned> AssignIn(
        UnitOfWork unit, IClock clock, CurrentUser user, long studentId, long stopId, DateOnly from, bool fees)
    {
        var enrolment = unit.Connection.QuerySingleOrDefault<(long Id, string Joined, string? Left, string YearEnd)?>(
            """
            SELECT e.id, e.joined_on, e.left_on, y.end_date FROM enrolment e JOIN academic_year y ON y.id = e.academic_year_id
            WHERE e.student_id = @studentId AND y.is_current = 1;
            """,
            new { studentId },
            unit.Transaction);

        if (enrolment is not { } place)
        {
            return Refused<BusAssigned>(StopRules.NoStudent);
        }

        if (place.Left is not null)
        {
            return Refused<BusAssigned>(StopRules.Left);
        }

        var stop = unit.Connection.QuerySingleOrDefault<(long Id, string? Name, long StopOn, long RouteOn, string Route, long RouteId)?>(
            """
            SELECT b.id, b.name, b.is_active, r.is_active, r.name, r.id FROM bus_stop b JOIN bus_route r ON r.id = b.route_id WHERE b.id = @stopId;
            """,
            new { stopId },
            unit.Transaction);

        if (stop is not { Name: not null } found)
        {
            return Refused<BusAssigned>(StopRules.NoStop);
        }

        if (found.StopOn == 0 || found.RouteOn == 0)
        {
            return Refused<BusAssigned>(StopRules.StopOff);
        }

        var today = clock.Today;
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var joined = Date(place.Joined);

        if (from < joined)
        {
            return Refused<BusAssigned>(StopRules.TooEarly(Text(joined)));
        }

        if (from < monthStart)
        {
            return Refused<BusAssigned>(StopRules.BeforeThisMonth(Text(monthStart)));
        }

        if (from > Date(place.YearEnd))
        {
            return Refused<BusAssigned>(StopRules.AfterYear(place.YearEnd));
        }

        // The stretch that still reaches this day: it has no last day, or its last day is this day or later (BUG-567).
        var old = unit.Connection.QueryFirstOrDefault<(long Id, long Stop, string From, string? To)?>(
            """
            SELECT id, bus_stop_id, from_date, to_date FROM student_transport
            WHERE enrolment_id = @Id AND (to_date IS NULL OR to_date >= @from) ORDER BY from_date DESC;
            """,
            new { place.Id, from = Text(from) },
            unit.Transaction);

        if (old is { } before)
        {
            if (before.Stop == stopId && before.To is null)
            {
                return Refused<BusAssigned>(StopRules.SameStop);
            }

            if (Date(before.From) > from)
            {
                return Refused<BusAssigned>(StopRules.LaterThanOld(before.From));
            }

            // The stop that began on this same day was given by mistake: put it right, so there is still one stop at a time (BUG-577).
            if (Date(before.From) == from)
            {
                unit.EnsureOpen();
                unit.Connection.Execute(
                    "UPDATE student_transport SET bus_stop_id = @stopId, to_date = NULL, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @Id;",
                    new { stopId, now = Stamp(clock), user = user.Id, before.Id },
                    unit.Transaction);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "student_transport", before.Id,
                    OldValues: new { busStopId = before.Stop, toDate = before.To }, NewValues: new { busStopId = stopId, toDate = (string?)null, stop = $"{found.Route}, {found.Name}" }));

                return Finish(unit, clock, user, studentId, found.RouteId, fees);
            }

            // One stop at a time: the old one ends the day before the new one starts (RULE-38).
            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE student_transport SET to_date = @to, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @Id;",
                new { to = Text(from.AddDays(-1)), now = Stamp(clock), user = user.Id, before.Id },
                unit.Transaction);
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "student_transport", before.Id, OldValues: new { toDate = before.To }, NewValues: new { toDate = Text(from.AddDays(-1)) }));
        }

        unit.EnsureOpen();
        var id = unit.Connection.ExecuteScalar<long>(
            "INSERT INTO student_transport (enrolment_id, bus_stop_id, from_date, created_at, created_by) VALUES (@Id, @stopId, @from, @now, @user) RETURNING id;",
            new { place.Id, stopId, from = Text(from), now = Stamp(clock), user = user.Id },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            "ADD", "student_transport", id, NewValues: new { stop = $"{found.Route}, {found.Name}", fromDate = Text(from) }));

        return Finish(unit, clock, user, studentId, found.RouteId, fees);
    }

    // The bus fees follow the new stop, and the seats of its route are counted for the warning.
    private static Result<BusAssigned> Finish(UnitOfWork unit, IClock clock, CurrentUser user, long studentId, long routeId, bool fees)
    {
        if (fees && ChargeRepository.Fit(unit, clock, user, studentId) is { IsSuccess: false } failed)
        {
            return Result.Failure<BusAssigned>(failed.Error!);
        }

        var seats = (int)unit.Connection.ExecuteScalar<long>(
            "SELECT ifnull((SELECT v.seats FROM bus_route r JOIN vehicle v ON v.id = r.vehicle_id WHERE r.id = @routeId), 0);",
            new { routeId },
            unit.Transaction);
        var used = (int)unit.Connection.ExecuteScalar<long>(
            $"""
            SELECT count(*) FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id
            JOIN enrolment e ON e.id = t.enrolment_id WHERE b.route_id = @routeId AND {Live};
            """,
            new { routeId, today = Text(clock.Today) },
            unit.Transaction);

        return Result.Success(new BusAssigned(seats > 0 && used > seats, used, seats));
    }

    public Result StopBus(long studentId, DateOnly lastDay, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            // The stop that runs today, even if it has a last day still to come (BUG-621). Stops given from a later day have not started.
            var today = Text(clock.Today);
            var live = unit.Connection.QuerySingleOrDefault<(long Id, string From, string? To)?>(
                $"""
                SELECT t.id, t.from_date, t.to_date FROM student_transport t JOIN enrolment e ON e.id = t.enrolment_id
                JOIN academic_year y ON y.id = e.academic_year_id
                WHERE e.student_id = @studentId AND y.is_current = 1 AND {Riding};
                """,
                new { studentId, today },
                unit.Transaction);
            var later = unit.Connection.Query<(long Id, string From, long Stop)>(
                    """
                    SELECT t.id, t.from_date, t.bus_stop_id FROM student_transport t JOIN enrolment e ON e.id = t.enrolment_id
                    JOIN academic_year y ON y.id = e.academic_year_id
                    WHERE e.student_id = @studentId AND y.is_current = 1 AND t.from_date > @today ORDER BY t.from_date;
                    """,
                    new { studentId, today },
                    unit.Transaction)
                .ToList();

            if (live is null && later.Count == 0)
            {
                return Refused<bool>(StopRules.NoBus);
            }

            unit.EnsureOpen();

            // Stops that start after the last day are taken away. If one starts on or before it, that one is the last stop: it ends
            // on the last day, and the one that runs today already ended the day before it (RULE-38).
            var away = later.Where(one => Date(one.From) > lastDay).ToList();
            var last = later.Where(one => Date(one.From) <= lastDay).Select(one => ((long Id, string From, long Stop)?)one).LastOrDefault();

            if (last is { } ends)
            {
                unit.Connection.Execute(
                    "UPDATE student_transport SET to_date = @to, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @Id;",
                    new { to = Text(lastDay), now = Stamp(clock), user = user.Id, ends.Id },
                    unit.Transaction);
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "student_transport", ends.Id, OldValues: new { toDate = (string?)null }, NewValues: new { toDate = Text(lastDay) }));
            }
            else if (live is { } found)
            {
                if (lastDay < Date(found.From))
                {
                    return Refused<bool>(StopRules.BeforeStart(found.From));
                }

                unit.Connection.Execute(
                    "UPDATE student_transport SET to_date = @to, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @Id;",
                    new { to = Text(lastDay), now = Stamp(clock), user = user.Id, found.Id },
                    unit.Transaction);
                work.History.Add(user, new HistoryEntry(
                    "EDIT", "student_transport", found.Id, OldValues: new { toDate = found.To }, NewValues: new { toDate = Text(lastDay) }));
            }

            // A stop that was given from a later day, and has not started, is taken away with the bus.
            foreach (var one in away)
            {
                unit.Connection.Execute("DELETE FROM student_transport WHERE id = @Id;", new { one.Id }, unit.Transaction);
                work.History.Add(user, new HistoryEntry("REMOVE", "student_transport", one.Id, OldValues: new { fromDate = one.From, busStopId = one.Stop }));
            }

            if (ChargeRepository.Fit(unit, clock, user, studentId) is { IsSuccess: false } failed)
            {
                return Result.Failure<bool>(failed.Error!);
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result<BusStudent> FindStudent(string admissionNo) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        var found = unit.Connection.QuerySingleOrDefault<(long Id, string? Name, string AdmissionNo, string Class, string? Route, string? Stop, string? Coming)?>(
            """
            SELECT s.id, s.full_name, s.admission_no, l.name || ifnull(' ' || m.name, '') || ' ' || c.name,
                (SELECT r.name FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id JOIN bus_route r ON r.id = b.route_id
                 WHERE t.enrolment_id = e.id AND t.from_date <= @today AND (t.to_date IS NULL OR t.to_date >= @today)),
                (SELECT b.name FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id
                 WHERE t.enrolment_id = e.id AND t.from_date <= @today AND (t.to_date IS NULL OR t.to_date >= @today)),
                (SELECT r.name || ', ' || b.name || ' from ' || t.from_date FROM student_transport t JOIN bus_stop b ON b.id = t.bus_stop_id JOIN bus_route r ON r.id = b.route_id
                 WHERE t.enrolment_id = e.id AND t.from_date > @today ORDER BY t.from_date LIMIT 1)
            FROM student s JOIN enrolment e ON e.student_id = s.id JOIN academic_year y ON y.id = e.academic_year_id AND y.is_current = 1
            JOIN class_section c ON c.id = e.class_section_id JOIN class_level l ON l.id = c.class_level_id LEFT JOIN stream m ON m.id = c.stream_id
            WHERE s.admission_no = @admissionNo COLLATE NOCASE AND e.left_on IS NULL;
            """,
            new { admissionNo, today = Text(clock.Today) },
            unit.Transaction);

        return found is { Name: not null } student
            ? Result.Success(new BusStudent(student.Id, student.Name, student.AdmissionNo, student.Class, student.Route is null ? null : $"{student.Route}, {student.Stop}", student.Coming))
            : Result.Failure<BusStudent>(new AppError(AppErrorKind.Rule, StopRules.NotFound));
    });

    public Result<IReadOnlyList<OldBusFeeStudent>> OldBusFee() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;

        // A fee type of the school (not the Transport type) whose name has "bus" in it, paid by a student who has a stop now.
        IReadOnlyList<OldBusFeeStudent> students = unit.Connection
            .Query<(long Id, string Name, string Class, string FeeType)>(
                $"""
                SELECT DISTINCT s.id, s.full_name, l.name || ifnull(' ' || m.name, '') || ' ' || c.name, h.name
                FROM student_transport t JOIN enrolment e ON e.id = t.enrolment_id JOIN student s ON s.id = e.student_id
                JOIN class_section c ON c.id = e.class_section_id JOIN class_level l ON l.id = c.class_level_id LEFT JOIN stream m ON m.id = c.stream_id
                JOIN charge g ON g.enrolment_id = e.id AND g.cancelled_at IS NULL
                JOIN fee_head h ON h.id = g.fee_head_id AND h.kind = 'REGULAR' AND h.name LIKE '%bus%' COLLATE NOCASE
                WHERE {Live}
                  AND NOT EXISTS (SELECT 1 FROM fee_opt_out o WHERE o.enrolment_id = e.id AND o.fee_head_id = h.id)
                ORDER BY s.full_name COLLATE NOCASE, s.id;
                """,
                param: new { today = Text(clock.Today) },
                transaction: unit.Transaction)
            .Select(row => new OldBusFeeStudent(row.Id, row.Name, row.Class, row.FeeType))
            .ToList();

        return Result.Success(students);
    });

    // After a stop's fee changed: the students who have it now get their unbilled months again.
    private Result FitStudentsOf(UnitOfWork unit, CurrentUser user, long stopId)
    {
        var students = unit.Connection.Query<long>(
            """
            SELECT DISTINCT e.student_id FROM student_transport t JOIN enrolment e ON e.id = t.enrolment_id
            JOIN academic_year y ON y.id = e.academic_year_id AND y.is_current = 1
            WHERE t.bus_stop_id = @stopId AND (t.to_date IS NULL OR t.to_date >= @today);
            """,
            new { stopId, today = Text(clock.Today) },
            unit.Transaction).ToList();

        foreach (var student in students)
        {
            if (ChargeRepository.Fit(unit, clock, user, student) is { IsSuccess: false } failed)
            {
                return failed;
            }
        }

        return Result.Success();
    }

    private static string Stamp(IClock clock) => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static DateOnly Date(string text) => DateOnly.ParseExact(text, Dates, CultureInfo.InvariantCulture);

    private static string Text(DateOnly day) => day.ToString(Dates, CultureInfo.InvariantCulture);
}
