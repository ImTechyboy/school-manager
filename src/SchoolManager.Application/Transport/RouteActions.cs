using System.Globalization;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Transport;

/// <summary>A school bus or van (TBL-62). Never deleted: a vehicle that is not used any more is made inactive.</summary>
public sealed record Vehicle(
    long Id, string RegistrationNo, string? Name, int Seats, string? DriverName, string? DriverPhone, bool Active, int Routes, long Version);

/// <summary>What is typed for a vehicle.</summary>
public sealed record VehicleDetails(string RegistrationNo, string? Name, int Seats, string? DriverName, string? DriverPhone);

/// <summary>A bus route (TBL-63). A route can have no vehicle yet.</summary>
public sealed record BusRoute(long Id, string Name, long? VehicleId, string? VehicleText, bool Active, int Stops, int Students, long Version);

/// <summary>A stop of a route with its monthly fee (TBL-64). <paramref name="Students"/> counts the students who have it now.</summary>
public sealed record BusStop(
    long Id, long RouteId, string Name, int Order, string? Pickup, string? Drop, Money Fee, bool Active, int Students, long Version);

/// <summary>What is typed for a stop.</summary>
public sealed record StopDetails(string Name, int Order, string? Pickup, string? Drop, Money Fee);

/// <summary>A vehicle to pick for a route: the active ones, and the one the route already has.</summary>
public sealed record VehicleChoice(long Id, string Text, bool Active);

public interface ITransportStore
{
    Result<IReadOnlyList<Vehicle>> Vehicles();

    Result<IReadOnlyList<VehicleChoice>> VehicleChoices(long? alsoId);

    Result<IReadOnlyList<BusRoute>> Routes();

    Result<IReadOnlyList<BusStop>> Stops(long routeId);

    Result AddVehicle(VehicleDetails details, CurrentUser user);

    Result ChangeVehicle(long id, long version, VehicleDetails details, CurrentUser user);

    /// <summary>Refused while an active route uses the vehicle.</summary>
    Result SetVehicleActive(long id, long version, bool active, CurrentUser user);

    Result AddRoute(string name, long? vehicleId, CurrentUser user);

    Result ChangeRoute(long id, long version, string name, long? vehicleId, CurrentUser user);

    /// <summary>Refused while a student has a stop of the route.</summary>
    Result SetRouteActive(long id, long version, bool active, CurrentUser user);

    Result AddStop(long routeId, StopDetails details, CurrentUser user);

    /// <summary>A changed fee affects only the months that are not billed yet (RULE-38).</summary>
    Result ChangeStop(long id, long version, StopDetails details, CurrentUser user);

    /// <summary>Refused while a student has the stop: the students are moved first (TEST-174).</summary>
    Result SetStopActive(long id, long version, bool active, CurrentUser user);
}

/// <summary>The rules for what is typed about the transport, so that the screen can say them before saving.</summary>
public static class TransportRules
{
    public const int LongestName = 60;
    public const int MostSeats = 200;
    public const int MostStops = 100;
    public const string NoName = "Enter a name.";
    public const string LongName = "A name can have 60 letters at most.";
    public const string NoRegistration = "Enter the registration number of the vehicle.";
    public const string LongRegistration = "A registration number can have 20 letters and numbers at most.";
    public const string RegistrationTaken = "A vehicle with this registration number is already there.";
    public const string WrongSeats = "Seats must be a number from 1 to 200.";
    public const string WrongPhone = "The driver's phone number must have 10 digits.";
    public const string RouteNameTaken = "A route with this name is already there.";
    public const string StopNameTaken = "This route already has a stop with this name.";
    public const string WrongOrder = "The stop's place on the route must be a number from 1 to 100.";
    public const string WrongTime = "Write the time as hours and minutes, for example 07:30.";
    public const string WrongFee = "The monthly fee must be in whole rupees, and not below 0.";
    public const string NoRoute = "Choose a route first.";
    public const string NoVehicle = "This vehicle was not found.";
    public const string VehicleNotInUse = "This vehicle is not in use. Make it active first, or choose another vehicle.";
    public const string NoFee = "Enter the monthly fee. Write 0 if the stop has no fee.";

    public static Permission View => new(Area.Transport, Verb.View);

    public static Permission Add => new(Area.Transport, Verb.Create);

    public static Permission Change => new(Area.Transport, Verb.Edit);

    public static Result<string> Name(string? name)
    {
        var clean = TextCleaner.Clean(name);

        return clean.Length == 0 ? Refuse(NoName)
            : clean.EnumerateRunes().Count() > LongestName ? Refuse(LongName)
            : Result.Success(clean);
    }

    public static Result<VehicleDetails> Vehicle(VehicleDetails? details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var registration = TextCleaner.Clean(details.RegistrationNo).ToUpperInvariant();

        if (registration.Length == 0)
        {
            return Fail<VehicleDetails>(NoRegistration);
        }

        if (registration.EnumerateRunes().Count() > 20)
        {
            return Fail<VehicleDetails>(LongRegistration);
        }

        if (details.Seats is < 1 or > MostSeats)
        {
            return Fail<VehicleDetails>(WrongSeats);
        }

        var name = Optional(details.Name);
        var driver = Optional(details.DriverName);

        if ((name is not null && name.EnumerateRunes().Count() > LongestName) || (driver is not null && driver.EnumerateRunes().Count() > LongestName))
        {
            return Fail<VehicleDetails>(LongName);
        }

        string? phone = null;

        if (Optional(details.DriverPhone) is { } typed)
        {
            if (!PhoneNumber.TryDigits(typed, out var digits))
            {
                return Fail<VehicleDetails>(WrongPhone);
            }

            phone = digits;
        }

        return Result.Success(new VehicleDetails(registration, name, details.Seats, driver, phone));
    }

    public static Result<StopDetails> Stop(StopDetails? details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var name = Name(details.Name);

        if (!name.IsSuccess)
        {
            return Result.Failure<StopDetails>(name.Error!);
        }

        if (details.Order is < 1 or > MostStops)
        {
            return Fail<StopDetails>(WrongOrder);
        }

        if (details.Fee.Paise < 0 || details.Fee.Paise % Money.PaisePerRupee != 0)
        {
            return Fail<StopDetails>(WrongFee);
        }

        var pickup = Time(details.Pickup, out var pickupGood);
        var drop = Time(details.Drop, out var dropGood);

        return pickupGood && dropGood
            ? Result.Success(new StopDetails(name.Value, details.Order, pickup, drop, details.Fee))
            : Fail<StopDetails>(WrongTime);
    }

    /// <summary>"3 students" or "1 student", for the messages.</summary>
    public static string Students(int count) => count == 1 ? "1 student" : $"{count.ToString(CultureInfo.InvariantCulture)} students";

    public static string StopHasStudents(int count) =>
        $"{Students(count)} {(count == 1 ? "uses" : "use")} this stop. Move {(count == 1 ? "the student" : "the students")} to another stop first.";

    public static string RouteHasStudents(int count) =>
        $"{Students(count)} {(count == 1 ? "uses" : "use")} the stops of this route. Move {(count == 1 ? "the student" : "the students")} to another route first.";

    public static string VehicleHasRoutes(int count) =>
        $"{(count == 1 ? "1 active route uses" : $"{count.ToString(CultureInfo.InvariantCulture)} active routes use")} this vehicle. Give {(count == 1 ? "it" : "them")} another vehicle first.";

    private static string? Optional(string? text) => TextCleaner.Clean(text) is { Length: > 0 } clean ? clean : null;

    // Empty is allowed. Otherwise hours and minutes, written the same way each time.
    private static string? Time(string? text, out bool good)
    {
        good = true;
        var clean = Optional(text);

        if (clean is null)
        {
            return null;
        }

        if (TimeOnly.TryParseExact(clean, ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return time.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        good = false;
        return null;
    }

    private static Result<string> Refuse(string message) => Result.Failure<string>(new AppError(AppErrorKind.Input, message));

    private static Result<T> Fail<T>(string message) => Result.Failure<T>(new AppError(AppErrorKind.Input, message));

    internal static async Task<Result<T>> Read<T>(CurrentUser user, Func<Result<T>> work)
    {
        var allowed = RolePermissions.Check(user, View);

        return allowed.IsSuccess ? await Task.Run(work) : Result.Failure<T>(allowed.Error!);
    }

    internal static async Task<Result> Write(CurrentUser user, Permission permission, Func<Result> work)
    {
        var allowed = RolePermissions.Check(user, permission);

        return allowed.IsSuccess ? await Task.Run(work) : allowed;
    }
}

public sealed class ReadVehiclesAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.View;

    public Task<Result<IReadOnlyList<Vehicle>>> RunAsync(CurrentUser user) => TransportRules.Read(user, store.Vehicles);
}

public sealed class ReadVehicleChoicesAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.View;

    /// <param name="alsoId">The vehicle the route has now, shown even if it is no longer in use.</param>
    public Task<Result<IReadOnlyList<VehicleChoice>>> RunAsync(CurrentUser user, long? alsoId) =>
        TransportRules.Read(user, () => store.VehicleChoices(alsoId));
}

public sealed class ReadRoutesAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.View;

    public Task<Result<IReadOnlyList<BusRoute>>> RunAsync(CurrentUser user) => TransportRules.Read(user, store.Routes);
}

public sealed class ReadStopsAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.View;

    public Task<Result<IReadOnlyList<BusStop>>> RunAsync(CurrentUser user, long routeId) => TransportRules.Read(user, () => store.Stops(routeId));
}

public sealed class AddVehicleAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Add;

    public async Task<Result> RunAsync(CurrentUser user, VehicleDetails details)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TransportRules.Vehicle(details);

        return clean.IsSuccess ? await Task.Run(() => store.AddVehicle(clean.Value, user)) : Result.Failure(clean.Error!);
    }
}

public sealed class ChangeVehicleAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, VehicleDetails details)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TransportRules.Vehicle(details);

        return clean.IsSuccess ? await Task.Run(() => store.ChangeVehicle(id, version, clean.Value, user)) : Result.Failure(clean.Error!);
    }
}

public sealed class SetVehicleActiveAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public Task<Result> RunAsync(CurrentUser user, long id, long version, bool active) =>
        TransportRules.Write(user, Permission, () => store.SetVehicleActive(id, version, active, user));
}

public sealed class AddRouteAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Add;

    public async Task<Result> RunAsync(CurrentUser user, string name, long? vehicleId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TransportRules.Name(name);

        return clean.IsSuccess ? await Task.Run(() => store.AddRoute(clean.Value, vehicleId, user)) : Result.Failure(clean.Error!);
    }
}

public sealed class ChangeRouteAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, string name, long? vehicleId)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TransportRules.Name(name);

        return clean.IsSuccess ? await Task.Run(() => store.ChangeRoute(id, version, clean.Value, vehicleId, user)) : Result.Failure(clean.Error!);
    }
}

public sealed class SetRouteActiveAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public Task<Result> RunAsync(CurrentUser user, long id, long version, bool active) =>
        TransportRules.Write(user, Permission, () => store.SetRouteActive(id, version, active, user));
}

public sealed class AddStopAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Add;

    public async Task<Result> RunAsync(CurrentUser user, long routeId, StopDetails details)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TransportRules.Stop(details);

        return clean.IsSuccess ? await Task.Run(() => store.AddStop(routeId, clean.Value, user)) : Result.Failure(clean.Error!);
    }
}

public sealed class ChangeStopAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, StopDetails details)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = TransportRules.Stop(details);

        return clean.IsSuccess ? await Task.Run(() => store.ChangeStop(id, version, clean.Value, user)) : Result.Failure(clean.Error!);
    }
}

public sealed class SetStopActiveAction(ITransportStore store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public Task<Result> RunAsync(CurrentUser user, long id, long version, bool active) =>
        TransportRules.Write(user, Permission, () => store.SetStopActive(id, version, active, user));
}
