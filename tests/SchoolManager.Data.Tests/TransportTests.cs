using SchoolManager.Application.Common;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Application.Security;
using SchoolManager.Application.Transport;
using SchoolManager.Data.Repositories;
using SchoolManager.Domain.Amounts;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-071 (TEST-174): routes, stops and vehicles (UI-36, REQ-59, RULE-38).</summary>
public sealed class TransportTests : FeeTests
{
    private static readonly CurrentUser Office = new(82, "Office", Role.Admin);
    private static readonly CurrentUser Accountant = new(83, "Accountant", Role.Accountant);
    private static readonly CurrentUser Teacher = new(84, "Teacher", Role.Teacher);

    private readonly TransportStore _transport;

    public TransportTests()
    {
        _pc.Execute(
            $"INSERT INTO app_user (id, username, display_name, role, password_hash, created_at, created_by) VALUES (82, 'office', 'Office', 'ADMIN', 'x', {By}), (83, 'acc', 'Accountant', 'ACCOUNTANT', 'x', {By}), (84, 'teach', 'Teacher', 'TEACHER', 'x', {By});");
        _transport = new TransportStore(_pc.Database, _clock);
    }

    private static VehicleDetails Bus(string registration = "RJ14 PA 1234") => new(registration, "Big bus", 40, "Ramesh", "9876500001");

    private static StopDetails Stop(string name = "Gandhi Nagar", long rupees = 800) => new(name, 1, "07:15", "14:30", Money.FromRupees(rupees));

    private async Task<(long Route, long Stop)> RouteWithStop()
    {
        Assert.True((await new AddRouteAction(_transport).RunAsync(Principal, "Route 1", null)).IsSuccess);
        var route = _transport.Routes().Value.Single();
        Assert.True((await new AddStopAction(_transport).RunAsync(Principal, route.Id, Stop())).IsSuccess);
        return (route.Id, _transport.Stops(route.Id).Value.Single().Id);
    }

    private async Task Board(long student, long stop) =>
        await Task.Run(() => _pc.Execute(
            $"INSERT INTO student_transport (enrolment_id, bus_stop_id, from_date, created_at, created_by) SELECT e.id, {stop}, '2026-04-01', {By} FROM enrolment e WHERE e.student_id = {student};"));

    [Fact]
    public async Task A_stop_with_students_cannot_be_switched_off_until_they_are_moved()
    {
        var (route, stop) = await RouteWithStop();
        var one = await Admit("2026-04-01");
        var two = await Admit("2026-04-01");
        await Board(one, stop);
        await Board(two, stop);
        var stored = _transport.Stops(route).Value.Single();

        Assert.Equal(2, stored.Students);

        var refused = await new SetStopActiveAction(_transport).RunAsync(Principal, stored.Id, stored.Version, false);

        Assert.Equal("2 students use this stop. Move the students to another stop first.", refused.Error!.Message);
        Assert.True(_transport.Stops(route).Value.Single().Active);

        // The route is refused as well while the stop has students.
        var routeNow = _transport.Routes().Value.Single();
        Assert.Equal(2, routeNow.Students);
        Assert.Equal(
            "2 students use the stops of this route. Move the students to another route first.",
            (await new SetRouteActiveAction(_transport).RunAsync(Principal, routeNow.Id, routeNow.Version, false)).Error!.Message);

        // Once they are moved (their stop ended) the stop and the route can be switched off, and on again.
        _pc.Execute("UPDATE student_transport SET to_date = '2026-05-31';");
        _clock.Today = new DateOnly(2026, 6, 1);
        stored = _transport.Stops(route).Value.Single();
        Assert.Equal(0, stored.Students);
        Assert.True((await new SetStopActiveAction(_transport).RunAsync(Principal, stored.Id, stored.Version, false)).IsSuccess);
        routeNow = _transport.Routes().Value.Single();
        Assert.True((await new SetRouteActiveAction(_transport).RunAsync(Principal, routeNow.Id, routeNow.Version, false)).IsSuccess);
        Assert.False(_transport.Routes().Value.Single().Active);
        routeNow = _transport.Routes().Value.Single();
        Assert.True((await new SetRouteActiveAction(_transport).RunAsync(Principal, routeNow.Id, routeNow.Version, true)).IsSuccess);
    }

    [Fact]
    public async Task One_student_is_said_in_the_singular()
    {
        var (route, stop) = await RouteWithStop();
        await Board(await Admit("2026-04-01"), stop);
        var stored = _transport.Stops(route).Value.Single();

        Assert.Equal(
            "1 student uses this stop. Move the student to another stop first.",
            (await new SetStopActiveAction(_transport).RunAsync(Principal, stored.Id, stored.Version, false)).Error!.Message);
    }

    [Fact]
    public async Task A_route_may_have_no_vehicle_and_a_stop_may_have_no_fee()
    {
        Assert.True((await new AddRouteAction(_transport).RunAsync(Office, "  Route   2 ", null)).IsSuccess);
        var route = _transport.Routes().Value.Single();

        Assert.Equal(("Route 2", null), (route.Name, route.VehicleId));
        Assert.True((await new AddStopAction(_transport).RunAsync(Office, route.Id, Stop("Free stop", 0))).IsSuccess);
        Assert.Equal(Money.Zero, _transport.Stops(route.Id).Value.Single().Fee);
    }

    [Fact]
    public async Task A_vehicle_with_an_active_route_cannot_be_switched_off_and_the_route_can_change_vehicle()
    {
        Assert.True((await new AddVehicleAction(_transport).RunAsync(Principal, Bus("rj14 pa 1234"))).IsSuccess);
        Assert.True((await new AddVehicleAction(_transport).RunAsync(Principal, Bus("RJ14 PA 9999"))).IsSuccess);
        var vehicles = _transport.Vehicles().Value;

        Assert.Equal("RJ14 PA 1234", vehicles[0].RegistrationNo);
        Assert.Equal("9876500001", vehicles[0].DriverPhone);
        Assert.Equal(
            TransportRules.RegistrationTaken, (await new AddVehicleAction(_transport).RunAsync(Principal, Bus("RJ14 PA 9999"))).Error!.Message);

        Assert.True((await new AddRouteAction(_transport).RunAsync(Principal, "North", vehicles[0].Id)).IsSuccess);
        var route = _transport.Routes().Value.Single();

        Assert.Equal("RJ14 PA 1234 (Big bus)", route.VehicleText);
        Assert.Equal(
            "1 active route uses this vehicle. Give it another vehicle first.",
            (await new SetVehicleActiveAction(_transport).RunAsync(Principal, vehicles[0].Id, vehicles[0].Version, false)).Error!.Message);

        Assert.True((await new ChangeRouteAction(_transport).RunAsync(Principal, route.Id, route.Version, "North", vehicles[1].Id)).IsSuccess);
        Assert.True((await new SetVehicleActiveAction(_transport).RunAsync(Principal, vehicles[0].Id, vehicles[0].Version, false)).IsSuccess);
        Assert.Equal([vehicles[1].Id], _transport.VehicleChoices(null).Value.Select(choice => choice.Id));

        // The same number written without its spaces is the same vehicle (BUG-581).
        Assert.Equal(TransportRules.RegistrationTaken, (await new AddVehicleAction(_transport).RunAsync(Principal, Bus("rj14pa9999"))).Error!.Message);

        // A switched-off change with an old version of the row is refused too (BUG-581).
        Assert.Equal(
            ConcurrentChange.Message,
            (await new SetRouteActiveAction(_transport).RunAsync(Principal, route.Id, route.Version, false)).Error!.Message);

        // A route does not take a vehicle that is not in use, new or changed, and cannot be switched on with one (BUG-579).
        Assert.Equal(TransportRules.VehicleNotInUse, (await new AddRouteAction(_transport).RunAsync(Principal, "South", vehicles[0].Id)).Error!.Message);
        var again = _transport.Routes().Value.Single();
        Assert.Equal(
            TransportRules.VehicleNotInUse, (await new ChangeRouteAction(_transport).RunAsync(Principal, again.Id, again.Version, "North", vehicles[0].Id)).Error!.Message);
        Assert.True((await new SetRouteActiveAction(_transport).RunAsync(Principal, again.Id, again.Version, false)).IsSuccess);
        var current = _transport.Vehicles().Value.Single(one => one.Id == vehicles[1].Id);
        Assert.True((await new SetVehicleActiveAction(_transport).RunAsync(Principal, current.Id, current.Version, false)).IsSuccess);
        var off = _transport.Routes().Value.Single();
        Assert.Equal(TransportRules.VehicleNotInUse, (await new SetRouteActiveAction(_transport).RunAsync(Principal, off.Id, off.Version, true)).Error!.Message);
    }

    [Fact]
    public async Task Names_are_unique_and_a_second_change_with_an_old_version_is_refused()
    {
        var (route, stop) = await RouteWithStop();

        Assert.Equal(TransportRules.RouteNameTaken, (await new AddRouteAction(_transport).RunAsync(Principal, "route 1", null)).Error!.Message);
        Assert.Equal(TransportRules.StopNameTaken, (await new AddStopAction(_transport).RunAsync(Principal, route, Stop("GANDHI NAGAR"))).Error!.Message);

        var stored = _transport.Stops(route).Value.Single();
        Assert.True((await new ChangeStopAction(_transport).RunAsync(Principal, stop, stored.Version, Stop("Gandhi Nagar", 900))).IsSuccess);
        Assert.Equal(
            ConcurrentChange.Message,
            (await new ChangeStopAction(_transport).RunAsync(Principal, stop, stored.Version, Stop("Gandhi Nagar", 1000))).Error!.Message);
        Assert.Equal(Money.FromRupees(900), _transport.Stops(route).Value.Single().Fee);
    }

    [Fact]
    public async Task What_is_typed_is_checked_and_the_fee_is_whole_rupees()
    {
        var (route, _) = await RouteWithStop();

        Assert.Equal(TransportRules.WrongFee, (await new AddStopAction(_transport).RunAsync(Principal, route, Stop("B") with { Fee = new Money(80050) })).Error!.Message);
        Assert.Equal(TransportRules.WrongFee, (await new AddStopAction(_transport).RunAsync(Principal, route, Stop("B") with { Fee = new Money(-100) })).Error!.Message);
        Assert.Equal(TransportRules.WrongTime, (await new AddStopAction(_transport).RunAsync(Principal, route, Stop("B") with { Pickup = "7.15" })).Error!.Message);
        Assert.Equal(TransportRules.WrongOrder, (await new AddStopAction(_transport).RunAsync(Principal, route, Stop("B") with { Order = 0 })).Error!.Message);
        Assert.Equal(TransportRules.WrongSeats, (await new AddVehicleAction(_transport).RunAsync(Principal, Bus() with { Seats = 0 })).Error!.Message);
        Assert.Equal(TransportRules.WrongPhone, (await new AddVehicleAction(_transport).RunAsync(Principal, Bus() with { DriverPhone = "12345" })).Error!.Message);
        Assert.Equal(TransportRules.NoName, (await new AddRouteAction(_transport).RunAsync(Principal, "   ", null)).Error!.Message);

        // A time is kept the same way each time.
        Assert.True((await new AddStopAction(_transport).RunAsync(Principal, route, Stop("C") with { Pickup = "7:05", Drop = null })).IsSuccess);
        Assert.Equal(("07:05", null), _transport.Stops(route).Value.Single(one => one.Name == "C") is var stop ? (stop.Pickup, stop.Drop) : default);
    }

    [Fact]
    public async Task Only_the_principal_and_an_admin_change_the_accountant_looks_and_a_teacher_sees_nothing()
    {
        Assert.True((await new AddVehicleAction(_transport).RunAsync(Office, Bus())).IsSuccess);

        Assert.True((await new ReadVehiclesAction(_transport).RunAsync(Accountant)).IsSuccess);
        Assert.True((await new ReadRoutesAction(_transport).RunAsync(Accountant)).IsSuccess);
        Assert.Equal("You are not allowed to do this.", (await new AddVehicleAction(_transport).RunAsync(Accountant, Bus("X 1"))).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await new AddRouteAction(_transport).RunAsync(Accountant, "R", null)).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await new ReadVehiclesAction(_transport).RunAsync(Teacher)).Error!.Message);
        Assert.Equal("You are not allowed to do this.", (await new ReadStopsAction(_transport).RunAsync(Teacher, 1)).Error!.Message);
        Assert.Single(_transport.Vehicles().Value);
    }
}
