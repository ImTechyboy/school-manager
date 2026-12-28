using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.Transport;

/// <summary>A student who has a stop now.</summary>
public sealed record StopStudent(long StudentId, string Name, string AdmissionNo, string ClassText, DateOnly From);

/// <summary>A stop of the route with the students who have it now.</summary>
public sealed record StopWithStudents(BusStop Stop, IReadOnlyList<StopStudent> Students);

/// <summary>A route with its stops and "32 of 40 seats". <paramref name="Seats"/> is 0 when the route has no vehicle.</summary>
public sealed record RouteSeats(BusRoute Route, int Seats, int Used, IReadOnlyList<StopWithStudents> Stops)
{
    public bool OverSeats => Seats > 0 && Used > Seats;
}

/// <summary>What happened when a stop was given. <paramref name="OverSeats"/> is a warning only: the stop was saved (RULE-38).</summary>
public sealed record BusAssigned(bool OverSeats, int Used, int Seats);

/// <summary>A student found by the admission number, to be given a stop. <paramref name="ComingText"/> is a stop given from a later day.</summary>
public sealed record BusStudent(long StudentId, string Name, string AdmissionNo, string ClassText, string? StopText, string? ComingText = null);

/// <summary>A student who has a stop and also pays a fee type of the school that looks like a bus fee: charged twice.</summary>
public sealed record OldBusFeeStudent(long StudentId, string Name, string ClassText, string FeeType);

public interface ITransportStudents
{
    /// <summary>The route with its stops and the students of each, and how many seats are used.</summary>
    Result<RouteSeats> Students(long routeId);

    /// <summary>
    /// Gives the student this stop from this day. A stop that the student has now ends the day before (RULE-38).
    /// The fees follow: the new fee counts from the next unbilled month, and billed months never change.
    /// </summary>
    Result<BusAssigned> Assign(long studentId, long stopId, DateOnly from, CurrentUser user);

    /// <summary>Stops the bus: the stop ends on this day. Later months that are not billed are cancelled.</summary>
    Result StopBus(long studentId, DateOnly lastDay, CurrentUser user);

    Result<BusStudent> FindStudent(string admissionNo);

    /// <summary>Students with a stop who also pay a fee type of the school named like a bus fee.</summary>
    Result<IReadOnlyList<OldBusFeeStudent>> OldBusFee();
}

public static class StopRules
{
    public const string NoStudent = "This student is not in a class this year.";
    public const string Left = "This student has left school.";
    public const string NoStop = "This stop was not found.";
    public const string StopOff = "This stop or its route is not in use. Choose another stop.";
    public const string NoAdmissionNo = "Enter the admission number of the student.";
    public const string NotFound = "No student has this admission number.";
    public const string NoBus = "This student has no stop now.";
    public const string SameStop = "The student is already on this stop.";

    public static string TooEarly(string day) => $"The stop cannot start before {day}: the student joined on that day.";

    public static string BeforeThisMonth(string day) => $"The stop can start from {day}, the first day of this month, at the earliest.";

    public static string AfterYear(string day) => $"The stop cannot start after {day}, the last day of the school year.";

    public static string LaterThanOld(string day) => $"The student has this stop from {day}. Choose a later day.";

    public static string BeforeStart(string day) => $"The stop started on {day}. It cannot end before that.";

    public static string SeatsWarning(int used, int seats) => $"{used} students on a vehicle with {seats} seats. The stop was saved.";
}

public sealed class ReadRouteStudentsAction(ITransportStudents store) : IAction
{
    public static Permission Permission => TransportRules.View;

    public Task<Result<RouteSeats>> RunAsync(CurrentUser user, long routeId) => TransportRules.Read(user, () => store.Students(routeId));
}

public sealed class ReadOldBusFeeAction(ITransportStudents store) : IAction
{
    public static Permission Permission => TransportRules.View;

    public Task<Result<IReadOnlyList<OldBusFeeStudent>>> RunAsync(CurrentUser user) => TransportRules.Read(user, store.OldBusFee);
}

public sealed class FindBusStudentAction(ITransportStudents store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public async Task<Result<BusStudent>> RunAsync(CurrentUser user, string admissionNo)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<BusStudent>(allowed.Error!);
        }

        var clean = Domain.Students.TextCleaner.Clean(admissionNo);

        return clean.Length == 0
            ? Result.Failure<BusStudent>(new AppError(AppErrorKind.Input, StopRules.NoAdmissionNo))
            : await Task.Run(() => store.FindStudent(clean));
    }
}

/// <summary>Gives a student a stop from a day, or changes the stop. Only the principal and an admin may (UI-36).</summary>
public sealed class AssignStopAction(ITransportStudents store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public async Task<Result<BusAssigned>> RunAsync(CurrentUser user, long studentId, long stopId, DateOnly from)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => store.Assign(studentId, stopId, from, user))
            : Result.Failure<BusAssigned>(allowed.Error!);
    }
}

/// <summary>Stops the bus for a student from the day after this day (UI-36).</summary>
public sealed class StopBusAction(ITransportStudents store) : IAction
{
    public static Permission Permission => TransportRules.Change;

    public Task<Result> RunAsync(CurrentUser user, long studentId, DateOnly lastDay) =>
        TransportRules.Write(user, Permission, () => store.StopBus(studentId, lastDay, user));
}
