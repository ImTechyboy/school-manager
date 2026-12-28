using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Transport;
using SchoolManager.Data.Connection;
using SchoolManager.Domain.Amounts;

namespace SchoolManager.Data.Repositories;

/// <summary>Vehicles, routes and stops (TASK-071, TBL-62 to TBL-64). Nothing is deleted: a row is made inactive.</summary>
public sealed partial class TransportStore(DbConnectionFactory connections, IClock clock) : ITransportStore, ITransportStudents
{
    private readonly UnitOfWorkFactory _work = new(connections, clock);

    public Result<IReadOnlyList<Vehicle>> Vehicles() => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<Vehicle> vehicles = unit.Connection
            .Query<(long Id, string Registration, string? Name, long Seats, string? Driver, string? Phone, long Active, long Routes, long Version)>(
                """
                SELECT v.id, v.registration_no, v.name, v.seats, v.driver_name, v.driver_phone, v.is_active,
                       (SELECT count(*) FROM bus_route r WHERE r.vehicle_id = v.id AND r.is_active = 1), v.row_version
                FROM vehicle v ORDER BY v.registration_no COLLATE NOCASE, v.id;
                """,
                transaction: unit.Transaction)
            .Select(row => new Vehicle(row.Id, row.Registration, row.Name, (int)row.Seats, row.Driver, row.Phone, row.Active == 1, (int)row.Routes, row.Version))
            .ToList();

        return Result.Success(vehicles);
    });

    public Result<IReadOnlyList<VehicleChoice>> VehicleChoices(long? alsoId) => _work.Run(work =>
    {
        var unit = (UnitOfWork)work;
        IReadOnlyList<VehicleChoice> choices = unit.Connection
            .Query<(long Id, string Registration, string? Name, long Active)>(
                "SELECT id, registration_no, name, is_active FROM vehicle WHERE is_active = 1 OR id = @alsoId ORDER BY registration_no COLLATE NOCASE, id;",
                new { alsoId },
                unit.Transaction)
            .Select(row => new VehicleChoice(row.Id, Words(row.Registration, row.Name), row.Active == 1))
            .ToList();

        return Result.Success(choices);
    });

    public Result<IReadOnlyList<BusRoute>> Routes() => _work.Run(work => RoutesOf((UnitOfWork)work, clock.Today));

    internal static Result<IReadOnlyList<BusRoute>> RoutesOf(UnitOfWork unit, DateOnly today)
    {
        IReadOnlyList<BusRoute> routes = unit.Connection
            .Query<(long Id, string Name, long? VehicleId, string? Registration, string? VehicleName, long Active, long Stops, long Students, long Version)>(
                $"""
                SELECT r.id, r.name, r.vehicle_id, v.registration_no, v.name, r.is_active,
                       (SELECT count(*) FROM bus_stop s WHERE s.route_id = r.id AND s.is_active = 1),
                       (SELECT count(*) FROM student_transport t JOIN bus_stop s ON s.id = t.bus_stop_id WHERE s.route_id = r.id AND {Riding} AND t.enrolment_id IN (SELECT e.id FROM enrolment e WHERE e.left_on IS NULL AND e.academic_year_id = (SELECT id FROM academic_year WHERE is_current = 1))),
                       r.row_version
                FROM bus_route r LEFT JOIN vehicle v ON v.id = r.vehicle_id
                ORDER BY r.name COLLATE NOCASE, r.id;
                """,
                new { today = Text(today) },
                unit.Transaction)
            .Select(row => new BusRoute(
                row.Id, row.Name, row.VehicleId, row.Registration is null ? null : Words(row.Registration, row.VehicleName), row.Active == 1,
                (int)row.Stops, (int)row.Students, row.Version))
            .ToList();

        return Result.Success(routes);
    }

    public Result<IReadOnlyList<BusStop>> Stops(long routeId) => _work.Run(work => StopsOf((UnitOfWork)work, routeId, clock.Today));

    internal static Result<IReadOnlyList<BusStop>> StopsOf(UnitOfWork unit, long routeId, DateOnly today)
    {
        IReadOnlyList<BusStop> stops = unit.Connection
            .Query<(long Id, long RouteId, string Name, long Order, string? Pickup, string? Drop, long Fee, long Active, long Students, long Version)>(
                $"""
                SELECT s.id, s.route_id, s.name, s.stop_order, s.pickup_time, s.drop_time, s.monthly_fee_paise, s.is_active,
                       (SELECT count(*) FROM student_transport t WHERE t.bus_stop_id = s.id AND {Riding} AND t.enrolment_id IN (SELECT e.id FROM enrolment e WHERE e.left_on IS NULL AND e.academic_year_id = (SELECT id FROM academic_year WHERE is_current = 1))), s.row_version
                FROM bus_stop s WHERE s.route_id = @routeId ORDER BY s.stop_order, s.name COLLATE NOCASE, s.id;
                """,
                new { routeId, today = Text(today) },
                unit.Transaction)
            .Select(row => new BusStop(row.Id, row.RouteId, row.Name, (int)row.Order, row.Pickup, row.Drop, new Money(row.Fee), row.Active == 1, (int)row.Students, row.Version))
            .ToList();

        return Result.Success(stops);
    }

    public Result AddVehicle(VehicleDetails details, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (RegistrationTaken(unit, details.RegistrationNo, null))
            {
                return Refused<bool>(TransportRules.RegistrationTaken);
            }

            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO vehicle (registration_no, name, seats, driver_name, driver_phone, created_at, created_by)
                VALUES (@RegistrationNo, @Name, @Seats, @DriverName, @DriverPhone, @now, @user) RETURNING id;
                """,
                new { details.RegistrationNo, details.Name, details.Seats, details.DriverName, details.DriverPhone, now = Now(), user = user.Id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("ADD", "vehicle", id, NewValues: Shown(details)));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result ChangeVehicle(long id, long version, VehicleDetails details, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var old = unit.Connection.QuerySingleOrDefault<(string? Registration, string? Name, long Seats, string? Driver, string? Phone, long Version)>(
                "SELECT registration_no, name, seats, driver_name, driver_phone, row_version FROM vehicle WHERE id = @id;", new { id }, unit.Transaction);

            if (old.Registration is null || old.Version != version)
            {
                return Refused<bool>(ConcurrentChange.Message);
            }

            var before = new VehicleDetails(old.Registration, old.Name, (int)old.Seats, old.Driver, old.Phone);

            if (before == details)
            {
                return Result.Success(true);
            }

            if (RegistrationTaken(unit, details.RegistrationNo, id))
            {
                return Refused<bool>(TransportRules.RegistrationTaken);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                UPDATE vehicle SET registration_no = @RegistrationNo, name = @Name, seats = @Seats, driver_name = @DriverName, driver_phone = @DriverPhone,
                       updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;
                """,
                new { details.RegistrationNo, details.Name, details.Seats, details.DriverName, details.DriverPhone, now = Now(), user = user.Id, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("EDIT", "vehicle", id, OldValues: Shown(before), NewValues: Shown(details)));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result SetVehicleActive(long id, long version, bool active, CurrentUser user) => SetActive(
        "vehicle", id, version, active, user,
        unit => active ? null : Using(unit, "SELECT count(*) FROM bus_route WHERE vehicle_id = @id AND is_active = 1;", id, TransportRules.VehicleHasRoutes));

    public Result AddRoute(string name, long? vehicleId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (RouteNameTaken(unit, name, null))
            {
                return Refused<bool>(TransportRules.RouteNameTaken);
            }

            if (VehicleRefusal(unit, vehicleId) is { } refusal)
            {
                return Refused<bool>(refusal);
            }

            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                "INSERT INTO bus_route (name, vehicle_id, created_at, created_by) VALUES (@name, @vehicleId, @now, @user) RETURNING id;",
                new { name, vehicleId, now = Now(), user = user.Id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("ADD", "bus_route", id, NewValues: new { name, vehicle = VehicleText(unit, vehicleId) }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result ChangeRoute(long id, long version, string name, long? vehicleId, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var old = unit.Connection.QuerySingleOrDefault<(string? Name, long? VehicleId, long Version)>(
                "SELECT name, vehicle_id, row_version FROM bus_route WHERE id = @id;", new { id }, unit.Transaction);

            if (old.Name is null || old.Version != version)
            {
                return Refused<bool>(ConcurrentChange.Message);
            }

            if (old.Name == name && old.VehicleId == vehicleId)
            {
                return Result.Success(true);
            }

            if (RouteNameTaken(unit, name, id))
            {
                return Refused<bool>(TransportRules.RouteNameTaken);
            }

            if (old.VehicleId != vehicleId && VehicleRefusal(unit, vehicleId) is { } refusal)
            {
                return Refused<bool>(refusal);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                "UPDATE bus_route SET name = @name, vehicle_id = @vehicleId, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                new { name, vehicleId, now = Now(), user = user.Id, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry(
                "EDIT", "bus_route", id, OldValues: new { name = old.Name, vehicle = VehicleText(unit, old.VehicleId) }, NewValues: new { name, vehicle = VehicleText(unit, vehicleId) }));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result SetRouteActive(long id, long version, bool active, CurrentUser user) => SetActive(
        "bus_route", id, version, active, user,
        unit => active
            ? unit.Connection.ExecuteScalar<bool>(
                "SELECT EXISTS (SELECT 1 FROM bus_route r JOIN vehicle v ON v.id = r.vehicle_id WHERE r.id = @id AND v.is_active = 0);", new { id }, unit.Transaction)
                ? TransportRules.VehicleNotInUse
                : null
            : Using(
                unit,
                $"SELECT count(*) FROM student_transport t JOIN bus_stop s ON s.id = t.bus_stop_id WHERE s.route_id = @id AND {Riding} AND t.enrolment_id IN (SELECT e.id FROM enrolment e WHERE e.left_on IS NULL AND e.academic_year_id = (SELECT id FROM academic_year WHERE is_current = 1));",
                id,
                TransportRules.RouteHasStudents));

    public Result AddStop(long routeId, StopDetails details, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;

            if (!unit.Connection.ExecuteScalar<bool>("SELECT EXISTS (SELECT 1 FROM bus_route WHERE id = @routeId);", new { routeId }, unit.Transaction))
            {
                return Refused<bool>(TransportRules.NoRoute);
            }

            if (StopNameTaken(unit, routeId, details.Name, null))
            {
                return Refused<bool>(TransportRules.StopNameTaken);
            }

            unit.EnsureOpen();
            var id = unit.Connection.ExecuteScalar<long>(
                """
                INSERT INTO bus_stop (route_id, name, stop_order, pickup_time, drop_time, monthly_fee_paise, created_at, created_by)
                VALUES (@routeId, @Name, @Order, @Pickup, @Drop, @fee, @now, @user) RETURNING id;
                """,
                new { routeId, details.Name, details.Order, details.Pickup, details.Drop, fee = details.Fee.Paise, now = Now(), user = user.Id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("ADD", "bus_stop", id, NewValues: Shown(details)));
            work.Commit();
            return Result.Success(true);
        });
    }

    public Result ChangeStop(long id, long version, StopDetails details, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var old = unit.Connection.QuerySingleOrDefault<(long RouteId, string? Name, long Order, string? Pickup, string? Drop, long Fee, long Version)>(
                "SELECT route_id, name, stop_order, pickup_time, drop_time, monthly_fee_paise, row_version FROM bus_stop WHERE id = @id;",
                new { id },
                unit.Transaction);

            if (old.Name is null || old.Version != version)
            {
                return Refused<bool>(ConcurrentChange.Message);
            }

            var before = new StopDetails(old.Name, (int)old.Order, old.Pickup, old.Drop, new Money(old.Fee));

            if (before == details)
            {
                return Result.Success(true);
            }

            if (StopNameTaken(unit, old.RouteId, details.Name, id))
            {
                return Refused<bool>(TransportRules.StopNameTaken);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                """
                UPDATE bus_stop SET name = @Name, stop_order = @Order, pickup_time = @Pickup, drop_time = @Drop, monthly_fee_paise = @fee,
                       updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;
                """,
                new { details.Name, details.Order, details.Pickup, details.Drop, fee = details.Fee.Paise, now = Now(), user = user.Id, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("EDIT", "bus_stop", id, OldValues: Shown(before), NewValues: Shown(details)));

            // A new fee counts from the next month that is not billed yet (RULE-38).
            if (before.Fee != details.Fee && FitStudentsOf(unit, user, id) is { IsSuccess: false } failed)
            {
                return Result.Failure<bool>(failed.Error!);
            }

            work.Commit();
            return Result.Success(true);
        });
    }

    public Result SetStopActive(long id, long version, bool active, CurrentUser user) => SetActive(
        "bus_stop", id, version, active, user,
        unit => active ? null : Using(unit, $"SELECT count(*) FROM student_transport t WHERE t.bus_stop_id = @id AND {Riding} AND t.enrolment_id IN (SELECT e.id FROM enrolment e WHERE e.left_on IS NULL AND e.academic_year_id = (SELECT id FROM academic_year WHERE is_current = 1));", id, TransportRules.StopHasStudents));

    // The table name is one of three fixed words written in this file, never typed text.
    private Result SetActive(string table, long id, long version, bool active, CurrentUser user, Func<UnitOfWork, string?> refusal)
    {
        ArgumentNullException.ThrowIfNull(user);

        return _work.Run(work =>
        {
            var unit = (UnitOfWork)work;
            var old = unit.Connection.QuerySingleOrDefault<(long Active, long Version)?>(
                $"SELECT is_active, row_version FROM {table} WHERE id = @id;", new { id }, unit.Transaction);

            if (old is not { } stored || stored.Version != version)
            {
                return Refused<bool>(ConcurrentChange.Message);
            }

            if ((stored.Active == 1) == active)
            {
                return Result.Success(true);
            }

            if (refusal(unit) is { } message)
            {
                return Refused<bool>(message);
            }

            unit.EnsureOpen();
            unit.Connection.Execute(
                $"UPDATE {table} SET is_active = @active, updated_at = @now, updated_by = @user, row_version = row_version + 1 WHERE id = @id;",
                new { active = active ? 1 : 0, now = Now(), user = user.Id, id },
                unit.Transaction);
            work.History.Add(user, new HistoryEntry("EDIT", table, id, OldValues: new { used = stored.Active == 1 }, NewValues: new { used = active }));
            work.Commit();
            return Result.Success(true);
        });
    }

    // The message for a count above 0, or null when nothing uses it.
    private string? Using(UnitOfWork unit, string countSql, long id, Func<int, string> message) =>
        unit.Connection.ExecuteScalar<long>(countSql, new { id, today = Text(clock.Today) }, unit.Transaction) is var count and > 0 ? message((int)count) : null;

    private static object Shown(VehicleDetails details) => new
    {
        registrationNo = details.RegistrationNo, name = details.Name, seats = details.Seats, driverName = details.DriverName, driverPhone = details.DriverPhone,
    };

    private static object Shown(StopDetails details) => new
    {
        name = details.Name, order = details.Order, pickup = details.Pickup, drop = details.Drop, feePaise = details.Fee.Paise,
    };

    // The vehicle is written in the history by its words, not its number.
    private static string? VehicleText(UnitOfWork unit, long? id) => id is null
        ? null
        : unit.Connection.QuerySingleOrDefault<(string? Registration, string? Name)>(
            "SELECT registration_no, name FROM vehicle WHERE id = @id;", new { id }, unit.Transaction) is { Registration: { } registration } found
            ? Words(registration, found.Name)
            : null;

    private static string Words(string registration, string? name) => string.IsNullOrEmpty(name) ? registration : $"{registration} ({name})";

    private static Result<T> Refused<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Rule, message));

    private static bool RegistrationTaken(UnitOfWork unit, string registration, long? except) => unit.Connection.ExecuteScalar<bool>(
        "SELECT EXISTS (SELECT 1 FROM vehicle WHERE replace(registration_no, ' ', '') = replace(@registration, ' ', '') COLLATE NOCASE AND id IS NOT @except);",
        new { registration, except }, unit.Transaction);

    private static bool RouteNameTaken(UnitOfWork unit, string name, long? except) => unit.Connection.ExecuteScalar<bool>(
        "SELECT EXISTS (SELECT 1 FROM bus_route WHERE name = @name COLLATE NOCASE AND id IS NOT @except);",
        new { name, except }, unit.Transaction);

    private static bool StopNameTaken(UnitOfWork unit, long routeId, string name, long? except) => unit.Connection.ExecuteScalar<bool>(
        "SELECT EXISTS (SELECT 1 FROM bus_stop WHERE route_id = @routeId AND name = @name COLLATE NOCASE AND id IS NOT @except);",
        new { routeId, name, except }, unit.Transaction);

    // A route takes a vehicle that is there and in use.
    private static string? VehicleRefusal(UnitOfWork unit, long? id) => id is null
        ? null
        : unit.Connection.QuerySingleOrDefault<long?>("SELECT is_active FROM vehicle WHERE id = @id;", new { id }, unit.Transaction) switch
        {
            null => TransportRules.NoVehicle,
            0 => TransportRules.VehicleNotInUse,
            _ => null,
        };

    private string Now() => clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
