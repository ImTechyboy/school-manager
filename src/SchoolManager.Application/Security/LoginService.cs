using SchoolManager.Application.Common;
using SchoolManager.Domain.Amounts;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Security;

/// <summary>Someone who has given their password.</summary>
/// <param name="MustChooseSecrets">True at the first login: a new password and a PIN come first.</param>
/// <param name="Notice">Shown before anything else: somebody else reset this principal's password (DEC-33).</param>
public sealed record Session(CurrentUser User, string Username, bool MustChooseSecrets, string? Notice = null);

/// <summary>
/// Logging in, and the rules for wrong tries (RULE-07 and RULE-40). Keep one for as long as the app
/// runs, so that a wait also holds if the PC's clock is moved forward. It never logs what was typed.
/// </summary>
public sealed class LoginService(
    IUnitOfWorkFactory data, IClock clock, TimeProvider? timer = null, LicenceGate? licence = null) : IPasswordCheck
{
    public const string WrongLogin = PrincipalApproval.WrongLogin;
    public const string EnterPassword = "Please enter your password.";
    public const string ShortPassword = "The password needs at least 8 characters.";
    public const string BadPin = "The PIN needs 4 to 6 digits.";
    public const string SamePassword = "Choose a new password, not the old one.";
    public const string ChooseFirst = "Log in and choose your own password first, then approve.";
    private const int UsualLockMinutes = 10;

    public const int MinPasswordLength = 8;
    public const int TriesAllowed = 5;
    private const int LongestWaitMinutes = 15;

    private readonly TimeProvider _timer = timer ?? TimeProvider.System;
    private readonly Dictionary<long, (long Started, TimeSpan Length)> _waits = [];
    private readonly Lock _gate = new();

    public Result<Session> LogIn(string username, string password)
    {
        lock (_gate)
        {
            return data.Run(unit =>
            {
                var checkedUser = Check(unit, username, password);

                if (!checkedUser.IsSuccess)
                {
                    return Result.Failure<Session>(checkedUser.Error!);
                }

                var account = checkedUser.Value;
                var user = Current(account);
                // Read before this login is in the history.
                var notice = ResetNotice(unit, account);
                // A password lets the PIN be used again.
                unit.Users.SetTries(account.Id, 0, 0, null);
                unit.Users.LoggedIn(account.Id, clock.UtcNow);
                unit.History.Add(user, new HistoryEntry("LOGIN", "app_user", account.Id));
                unit.Commit();

                return Result.Success(new Session(user, account.Username, account.MustChangePassword, notice));
            });
        }
    }

    /// <summary>For the principal's approval box. Nobody is logged in or out, and the PIN stays as it was.</summary>
    public Task<Result<CurrentUser>> CheckAsync(string username, string password, CancellationToken cancel) => Task.Run(
        () =>
        {
            lock (_gate)
            {
                return data.Run(unit =>
                {
                    var checkedUser = Check(unit, username, password);

                    if (!checkedUser.IsSuccess)
                    {
                        return Result.Failure<CurrentUser>(checkedUser.Error!);
                    }

                    var account = checkedUser.Value;

                    // A password someone else gave may not approve anything (DEC-46). It was right,
                    // so it is not a wrong try.
                    if (account is { Role: Role.Principal, MustChangePassword: true })
                    {
                        return Refuse<CurrentUser>(AppErrorKind.Rule, ChooseFirst);
                    }

                    unit.Users.SetTries(account.Id, 0, account.FailedPins, null);
                    unit.Commit();
                    return Result.Success(Current(account));
                });
            }
        },
        cancel);

    /// <summary>For the top of the login card. Empty if it cannot be read.</summary>
    public string SchoolName() => Look(unit => unit.Users.SchoolName() ?? string.Empty, string.Empty);

    /// <summary>For the reset sheets, so a school that forgot it can still log in. Empty if it cannot be read.</summary>
    public string PrincipalUsername() => Look(unit => unit.Users.PrincipalUsername() ?? string.Empty, string.Empty);

    /// <summary>The login screen uses the theme of the last person on this PC (UI_GUIDE.md section 4).</summary>
    public bool StartsDark() => Look(unit => unit.Users.LastLoginWasDark(), false);

    /// <summary>After how many minutes without use the screen locks.</summary>
    public int LockMinutes() => Look(unit => unit.Settings.Get(Settings.AutoLockMinutes), UsualLockMinutes);

    /// <summary>The username may have been changed since the login. Null if it cannot be read.</summary>
    public string? UsernameOf(long userId) => Look(unit => unit.Users.Get(userId)?.Username, null);

    private T Look<T>(Func<IUnitOfWork, T> read, T otherwise)
    {
        var found = data.Run(unit => Result.Success(read(unit)));
        return found.IsSuccess ? found.Value : otherwise;
    }

    /// <summary>Opens the lock screen. After 5 wrong PINs only the password does.</summary>
    public Result CheckPin(long userId, string pin)
    {
        lock (_gate)
        {
            return data.Run(unit =>
            {
                var account = unit.Users.Get(userId);

                if (account is not { IsActive: true, PinHash: not null } || account.FailedPins >= TriesAllowed)
                {
                    return Refuse<bool>(AppErrorKind.Rule, EnterPassword);
                }

                var right = PasswordHasher.Matches(pin, account.PinHash);
                var failed = right ? 0 : account.FailedPins + 1;
                unit.Users.SetTries(account.Id, account.FailedPasswords, failed, account.WaitUntil);
                unit.Commit();

                if (right)
                {
                    return Result.Success(true);
                }

                var left = TriesAllowed - failed;
                return Refuse<bool>(AppErrorKind.Input, left == 0
                    ? EnterPassword
                    : $"Wrong PIN. {left} {(left == 1 ? "try" : "tries")} left.");
            });
        }
    }

    /// <summary>At the first login, the user's own password and PIN replace the given password.</summary>
    public Result<Session> ChooseSecrets(Session session, string newPassword, string pin)
    {
        ArgumentNullException.ThrowIfNull(session);

        if (SecretProblem(newPassword, pin) is { } problem)
        {
            return Refuse<Session>(AppErrorKind.Input, problem);
        }

        lock (_gate)
        {
            return data.Run(unit =>
            {
                var account = unit.Users.Get(session.User.Id);

                if (account is not { IsActive: true, MustChangePassword: true })
                {
                    return Refuse<Session>(AppErrorKind.Permission, "You are not allowed to do this.");
                }

                if (PasswordHasher.Matches(newPassword, account.PasswordHash))
                {
                    return Refuse<Session>(AppErrorKind.Input, SamePassword);
                }

                unit.Users.SetSecrets(account.Id, PasswordHasher.Hash(newPassword), PasswordHasher.Hash(pin),
                    mustChangePassword: false, by: account.Id, clock.UtcNow);
                unit.History.Add(session.User, new HistoryEntry("PASSWORD_CHANGED", "app_user", account.Id));
                unit.Commit();
                return Result.Success(session with { MustChooseSecrets = false });
            });
        }
    }

    /// <summary>What is wrong with a new password or PIN, or null if both may be used.</summary>
    public static string? SecretProblem(string? password, string? pin)
    {
        if (password is null || password.Length < MinPasswordLength)
        {
            return ShortPassword;
        }

        return pin is { Length: >= 4 and <= 6 } && pin.All(char.IsAsciiDigit) ? null : BadPin;
    }

    /// <summary>1 minute after the 5th wrong password, then double each time, up to 15 (RULE-40).</summary>
    public static TimeSpan WaitAfter(int wrongPasswords) => wrongPasswords < TriesAllowed
        ? TimeSpan.Zero
        : TimeSpan.FromMinutes(Math.Min(1 << Math.Min(wrongPasswords - TriesAllowed, 4), LongestWaitMinutes));

    private static string? ResetNotice(IUnitOfWork unit, UserAccount account)
    {
        if (account.Role != Role.Principal)
        {
            return null;
        }

        var resets = unit.Users.ResetsToTell(account.Id).Select(reset =>
        {
            var at = reset.At.ToLocalTime().DateTime;
            return $"{reset.By} reset your password on {IndianFormat.Date(DateOnly.FromDateTime(at))}, "
                + $"{IndianFormat.Time(TimeOnly.FromDateTime(at))}.";
        }).ToList();

        return resets.Count == 0
            ? null
            : string.Join(Environment.NewLine, resets) + Environment.NewLine + "If you did not ask for this, speak to them.";
    }

    // Saves the count of wrong tries itself. After a success the caller saves and commits.
    private Result<UserAccount> Check(IUnitOfWork unit, string? username, string? password)
    {
        var account = unit.Users.Find(TextCleaner.Clean(username));

        // Switched off, or a teacher while teacher logins are off: told apart from nobody by nothing.
        if (account is not { IsActive: true, PasswordHash: not null }
            || account.Role == Role.System
            || (account.Role == Role.Teacher && !unit.Settings.Get(Settings.TeacherLogins)))
        {
            PasswordHasher.Matches(password, null);
            return Refuse<UserAccount>(AppErrorKind.Input, WrongLogin);
        }

        if (Waiting(unit, account) is { } remaining)
        {
            return Refuse<UserAccount>(AppErrorKind.Rule, WaitMessage(remaining));
        }

        if (PasswordHasher.Matches(password, account.PasswordHash))
        {
            _waits.Remove(account.Id);
            return Result.Success(account);
        }

        var failed = account.FailedPasswords + 1;
        var wait = WaitAfter(failed);
        unit.Users.SetTries(account.Id, failed, account.FailedPins, wait > TimeSpan.Zero ? clock.UtcNow + wait : null);
        unit.Commit();

        if (wait == TimeSpan.Zero)
        {
            return Refuse<UserAccount>(AppErrorKind.Input, WrongLogin);
        }

        _waits[account.Id] = (_timer.GetTimestamp(), wait);
        return Refuse<UserAccount>(AppErrorKind.Rule, WaitMessage(wait));
    }

    // Two measures of the same wait. The saved time holds after a restart. The running timer holds
    // when the clock is moved forward. A clock moved back never makes the wait longer than it was.
    private TimeSpan? Waiting(IUnitOfWork unit, UserAccount account)
    {
        var saved = account.WaitUntil is { } until ? until - clock.UtcNow : TimeSpan.Zero;
        var full = WaitAfter(account.FailedPasswords);

        if (saved > full)
        {
            saved = full;

            if (full > TimeSpan.Zero)
            {
                unit.Users.SetTries(account.Id, account.FailedPasswords, account.FailedPins, clock.UtcNow + full);
                unit.Commit();
            }
        }

        // A password reset sets the count back to none, which ends the wait.
        var running = full > TimeSpan.Zero && _waits.TryGetValue(account.Id, out var wait)
            ? wait.Length - _timer.GetElapsedTime(wait.Started)
            : TimeSpan.Zero;
        var remaining = saved > running ? saved : running;

        return remaining > TimeSpan.Zero ? remaining : null;
    }

    private static string WaitMessage(TimeSpan remaining)
    {
        var minutes = (int)Math.Ceiling(remaining.TotalMinutes);
        return $"Too many tries. Wait {minutes} {(minutes == 1 ? "minute" : "minutes")}.";
    }

    private CurrentUser Current(UserAccount account) => new(account.Id, account.DisplayName, account.Role) { Licence = licence };

    private static Result<T> Refuse<T>(AppErrorKind kind, string message) =>
        Result.Failure<T>(new AppError(kind, message));
}
