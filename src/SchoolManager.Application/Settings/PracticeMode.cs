using SchoolManager.Application.Common;
using SchoolManager.Application.Security;

namespace SchoolManager.Application.SchoolSettings;

/// <param name="Username">What is typed at the login.</param>
public sealed record PracticeUser(string Username, string Name, Role Role);

/// <summary>What everybody may know about the practice school (RULE-43). Every person in it is made up.</summary>
public static class PracticeMode
{
    /// <summary>It guards nothing. All practice users have it, and they exist only in <c>practice.db</c>.</summary>
    public const string Password = "practice";

    public const string Pin = "1234";

    /// <summary>Shown while the practice school is opened or made, which can take a while (BUG-223).</summary>
    public const string GettingReady = "Getting the practice school ready. Please wait.";

    /// <summary>The date in the practice school on the day it is made.</summary>
    public static DateOnly FirstDay { get; } = new(2026, 12, 24);

    /// <summary>One for each role that can log in now.</summary>
    public static IReadOnlyList<PracticeUser> Users { get; } =
    [
        new("principal", "Principal", Role.Principal),
        new("admin", "Admin", Role.Admin),
        new("accountant", "Accountant", Role.Accountant),
        new("admissions", "Admission Clerk", Role.AdmissionClerk),
        new("reception", "Receptionist", Role.Receptionist),
    ];
}

/// <summary>
/// The date in Practice mode. It starts at <see cref="PracticeMode.FirstDay"/> and goes on with the days since the
/// school was made, so that its fees and its school year always fit the date (DEC-85).
/// </summary>
/// <param name="pc">The clock of this PC.</param>
/// <param name="madeOn">The PC's date on the day the practice school was made.</param>
public sealed class PracticeClock(IClock pc, DateOnly madeOn) : IClock
{
    // If the PC's date is earlier than that, it stays wrong here too, and the app says so.
    private readonly int _days = PracticeMode.FirstDay.DayNumber - madeOn.DayNumber;

    public DateOnly Today => pc.Today.AddDays(_days);

    public DateTimeOffset UtcNow => pc.UtcNow.AddDays(_days);
}

public interface IPracticeSchool
{
    /// <summary>The clock for everything that is done in the practice school. Only after <see cref="OpenAsync"/>.</summary>
    IClock Clock { get; }

    /// <summary>
    /// Opens the practice school. It is made first if it is not there, cannot be opened or is from another version
    /// of the app. The school's own data is never read or changed.
    /// </summary>
    Task<Result> OpenAsync();

    /// <summary>Makes it again as it was on the first day. Nothing in it may be open.</summary>
    Task<Result> ResetAsync();
}
