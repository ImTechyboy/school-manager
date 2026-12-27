using System.Security.Cryptography;
using SchoolManager.Application.Common;
using SchoolManager.Application.Payroll;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Security;

/// <summary>What UI-43 shows.</summary>
public sealed record UserList(IReadOnlyList<UserRow> Users, IReadOnlyList<StaffChoice> Staff);

/// <summary>
/// The rules shared by the user actions (ARCHITECTURE.md section 8, DEC-33). The table says that an
/// admin may not touch a Principal or Admin. Whose login it is, only the action can check.
/// </summary>
public static class UserRules
{
    public const string NoName = "Enter the name.";
    public const string NoUsername = "Enter a username.";
    public const string UsernameUsed = "This username is already used. Choose another.";
    public const string NoRole = "Choose a role.";
    public const string TeacherNeedsStaff = "A teacher login must be linked to a staff member, so the classes can be found.";
    public const string StaffUsed = "This staff member already has a login.";
    public const string LastPrincipal = "The last active principal cannot be switched off.";
    public const string LastPrincipalRole = "The last active principal must stay a principal.";
    public const string NotYourself = "You cannot switch off your own login.";
    public const string NotYourRole = "You cannot change your own role.";
    public const string OwnPassword = "Use the Password reset code to change your own password.";
    public const string IsOff = "This user is switched off.";
    public const string IsOn = "This user is already switched on.";
    public const string SomeoneElse = "Someone else changed this. Reload and try again.";

    // Small letters and digits without l, o, i, 0 and 1, so it can be read out and copied by hand.
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
    private const int PasswordLength = 10;

    /// <summary>The roles that can be given, as far as this user may give them. A teacher is made here too: the login is linked to a staff member, and their classes come from that link.</summary>
    public static IReadOnlyList<Role> RolesFor(CurrentUser user) =>
        new[] { Role.Principal, Role.Admin, Role.Accountant, Role.AdmissionClerk, Role.Receptionist, Role.Teacher }
            .Where(role => MayManage(user, AddUserAction.Permission, role))
            .ToList();

    /// <summary>The role in words, as in ARCHITECTURE.md section 8.</summary>
    public static string NameOf(Role role) => role == Role.AdmissionClerk ? "Admission Clerk" : role.ToString();

    /// <summary>May this user add, change, or switch off or on somebody with that role?</summary>
    public static bool MayManage(CurrentUser user, Permission permission, Role role)
    {
        ArgumentNullException.ThrowIfNull(user);

        return RolePermissions.For(user.Role, permission) switch
        {
            Grant.Yes => true,
            Grant.ExceptPrincipalAndAdmin => role is not (Role.Principal or Role.Admin),
            _ => false,
        };
    }

    /// <summary>A principal's password has its own line in the table: an admin may reset it (RULE-08).</summary>
    public static bool MayReset(CurrentUser user, Role role)
    {
        ArgumentNullException.ThrowIfNull(user);

        return role == Role.Principal
            ? RolePermissions.For(user.Role, new Permission(Area.PrincipalPasswordReset, Verb.Edit)) == Grant.Yes
            : MayManage(user, ResetPasswordAction.Permission, role);
    }

    internal static string NewPassword() => RandomNumberGenerator.GetString(Alphabet, PasswordLength);

    internal static UserDetails Clean(UserDetails typed) => typed with
    {
        Username = TextCleaner.Clean(typed.Username),
        DisplayName = TextCleaner.Clean(typed.DisplayName),
    };

    /// <summary>What is wrong with the details, or null. The boxes are looked at from the top.</summary>
    /// <param name="old">The user as saved, or null for a new one.</param>
    internal static AppError? Problem(IUnitOfWork unit, UserDetails details, UserRow? old)
    {
        if (details.DisplayName.Length == 0)
        {
            return new(AppErrorKind.Input, NoName);
        }

        if (details.Username.Length == 0)
        {
            return new(AppErrorKind.Input, NoUsername);
        }

        // Find covers "system", which is not on the list. The list covers capitals beyond A to Z.
        if ((unit.Users.Find(details.Username) is { } found && found.Id != old?.Id)
            || unit.Users.List().Any(user => user.Id != old?.Id
                && string.Equals(user.Username, details.Username, StringComparison.OrdinalIgnoreCase)))
        {
            return new(AppErrorKind.Input, UsernameUsed);
        }

        if (details.Role != old?.Role && (details.Role is Role.System || !Enum.IsDefined(details.Role)))
        {
            return new(AppErrorKind.Input, NoRole);
        }

        if (details.Role == Role.Teacher && details.StaffId is null)
        {
            return new(AppErrorKind.Input, TeacherNeedsStaff);
        }

        // A link that is already there stays, also after the staff member has left.
        if (details.StaffId is { } staff && staff != old?.StaffId
            && unit.Users.Staff().FirstOrDefault(choice => choice.Id == staff) is not { UserId: null })
        {
            return new(AppErrorKind.Input, StaffUsed);
        }

        return null;
    }

    /// <summary>True if no other active principal would be left without this one.</summary>
    // Only a principal who has not left counts, and whose login is on (DEC-114): a principal who has left but
    // still has a login does not keep the school running.
    internal static bool IsLastPrincipal(IUnitOfWork unit, UserRow user)
    {
        if (user is not { Role: Role.Principal, IsActive: true })
        {
            return false;
        }

        var left = unit.Staff.List().Where(staff => staff.HasLeft).Select(staff => staff.Id).ToHashSet();

        return !unit.Users.List().Any(other =>
            other.Id != user.Id && other is { Role: Role.Principal, IsActive: true } && !(other.StaffId is { } id && left.Contains(id)));
    }

    internal static Result<UserRow> Read(IUnitOfWork unit, long id, long version) =>
        unit.Users.List().FirstOrDefault(user => user.Id == id) is { } row && row.Version == version
            ? Result.Success(row)
            : Refuse<UserRow>(AppErrorKind.Rule, SomeoneElse);

    // Names, never passwords (RULE-42).
    internal static object History(UserDetails details) => new
    {
        username = details.Username,
        name = details.DisplayName,
        role = NameOf(details.Role),
        staffId = details.StaffId,
    };

    internal static Result<T> NotAllowed<T>() => Refuse<T>(AppErrorKind.Permission, "You are not allowed to do this.");

    internal static Result<T> Refuse<T>(AppErrorKind kind, string message) =>
        Result.Failure<T>(new AppError(kind, message));
}

/// <summary>
/// The list. An admin sees the users they may change, and the principals, whose password they may
/// reset. They do not see other admins.
/// </summary>
public sealed class ReadUsersAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.Users, Verb.View);

    public async Task<Result<UserList>> RunAsync(CurrentUser user)
    {
        var allowed = RolePermissions.Check(user, Permission);

        return allowed.IsSuccess
            ? await Task.Run(() => data.Run(unit => Result.Success(new UserList(
                unit.Users.List()
                    .Where(row => UserRules.MayManage(user, Permission, row.Role) || UserRules.MayReset(user, row.Role))
                    .ToList(),
                unit.Users.Staff()))))
            : Result.Failure<UserList>(allowed.Error!);
    }
}

/// <summary>Adds a user and gives back their first password, which is shown once.</summary>
public sealed class AddUserAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => new(Area.Users, Verb.Create);

    public async Task<Result<string>> RunAsync(CurrentUser user, UserDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<string>(allowed.Error!);
        }

        if (!UserRules.MayManage(user, Permission, details.Role))
        {
            return UserRules.NotAllowed<string>();
        }

        var clean = UserRules.Clean(details);

        return await Task.Run(() =>
        {
            // Hashing is slow on purpose, so it is done before the data is locked.
            var password = UserRules.NewPassword();
            var hash = PasswordHasher.Hash(password);

            return data.Run(unit =>
            {
                if (UserRules.Problem(unit, clean, null) is { } problem)
                {
                    return Result.Failure<string>(problem);
                }

                var id = unit.Users.Add(
                    new NewUser(clean.Username, clean.DisplayName, clean.Role, hash, null, true, clean.StaffId), user.Id);
                unit.History.Add(user, new HistoryEntry("ADD", "app_user", id, NewValues: UserRules.History(clean)));
                unit.Commit();
                return Result.Success(password);
            });
        });
    }
}

public sealed class EditUserAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Users, Verb.Edit);

    /// <param name="version">As read in the list.</param>
    public async Task<Result> RunAsync(CurrentUser user, long id, long version, UserDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = UserRules.Clean(details);

        return await Task.Run(() => data.Run(unit =>
        {
            var read = UserRules.Read(unit, id, version);

            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            var old = read.Value;

            // Neither the role they have nor the one they would get may be out of reach.
            if (!UserRules.MayManage(user, Permission, old.Role) || !UserRules.MayManage(user, Permission, clean.Role))
            {
                return UserRules.NotAllowed<bool>();
            }

            if (UserRules.Problem(unit, clean, old) is { } problem)
            {
                return Result.Failure<bool>(problem);
            }

            // The last working principal stays linked to their staff member, so that they cannot be marked as left afterwards (BUG-279).
            if (old.StaffId is not null && clean.StaffId != old.StaffId && UserRules.IsLastPrincipal(unit, old))
            {
                return UserRules.Refuse<bool>(AppErrorKind.Rule, StaffRules.LastPrincipalLinked);
            }

            if (clean.Role != old.Role)
            {
                if (UserRules.IsLastPrincipal(unit, old))
                {
                    return UserRules.Refuse<bool>(AppErrorKind.Rule, UserRules.LastPrincipalRole);
                }

                if (id == user.Id)
                {
                    return UserRules.Refuse<bool>(AppErrorKind.Rule, UserRules.NotYourRole);
                }
            }

            var before = new UserDetails(old.Username, old.DisplayName, old.Role, old.StaffId);

            if (clean != before)
            {
                unit.Users.Change(id, version, clean, user.Id, clock.UtcNow);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "app_user", id, OldValues: UserRules.History(before), NewValues: UserRules.History(clean)));
                unit.Commit();
            }

            return Result.Success(true);
        }));
    }
}

/// <summary>
/// Gives a user a new password, shown once. The history keeps who did it, and a principal is told at
/// the next login (DEC-33).
/// </summary>
public sealed class ResetPasswordAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Users, Verb.Edit);

    /// <param name="version">As read in the list.</param>
    public async Task<Result<string>> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<string>(allowed.Error!);
        }

        // Or anyone at an unlocked PC could take over the login.
        if (id == user.Id && user.Role == Role.Principal)
        {
            return UserRules.Refuse<string>(AppErrorKind.Rule, UserRules.OwnPassword);
        }

        return await Task.Run(() =>
        {
            var password = UserRules.NewPassword();
            var hash = PasswordHasher.Hash(password);

            return data.Run(unit =>
            {
                var read = UserRules.Read(unit, id, version);

                if (!read.IsSuccess)
                {
                    return Result.Failure<string>(read.Error!);
                }

                if (!UserRules.MayReset(user, read.Value.Role))
                {
                    return UserRules.NotAllowed<string>();
                }

                if (!read.Value.IsActive)
                {
                    return UserRules.Refuse<string>(AppErrorKind.Rule, UserRules.IsOff);
                }

                // The old PIN opens nothing until the user has logged in and chosen a new one. It stays, so
                // that a principal who uses the Password reset code instead is not asked to choose twice.
                unit.Users.SetSecrets(
                    id, hash, unit.Users.Get(id)!.PinHash, mustChangePassword: true, user.Id, clock.UtcNow);
                unit.Users.SetTries(id, 0, 0, null);
                unit.History.Add(user, new HistoryEntry("PASSWORD_RESET", "app_user", id));
                unit.Commit();
                return Result.Success(password);
            });
        });
    }
}

/// <summary>Stops a login. The user stays in the old records, and can be switched on again (DEC-56).</summary>
public sealed class SwitchOffUserAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Users, Verb.Edit);

    /// <param name="version">As read in the list.</param>
    public async Task<Result> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var read = UserRules.Read(unit, id, version);

            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            if (!UserRules.MayManage(user, Permission, read.Value.Role))
            {
                return UserRules.NotAllowed<bool>();
            }

            if (UserRules.IsLastPrincipal(unit, read.Value))
            {
                return UserRules.Refuse<bool>(AppErrorKind.Rule, UserRules.LastPrincipal);
            }

            if (id == user.Id)
            {
                return UserRules.Refuse<bool>(AppErrorKind.Rule, UserRules.NotYourself);
            }

            if (!read.Value.IsActive)
            {
                return UserRules.Refuse<bool>(AppErrorKind.Rule, UserRules.IsOff);
            }

            unit.Users.SetActive(id, version, false, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "EDIT", "app_user", id, OldValues: new { active = true }, NewValues: new { active = false }));
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// Lets a switched-off user log in again, with the same history and a new password that is shown once
/// (DEC-56). The old password stops working.
/// </summary>
public sealed class SwitchOnUserAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.Users, Verb.Edit);

    /// <param name="version">As read in the list.</param>
    public async Task<Result<string>> RunAsync(CurrentUser user, long id, long version)
    {
        var allowed = RolePermissions.Check(user, Permission);

        if (!allowed.IsSuccess)
        {
            return Result.Failure<string>(allowed.Error!);
        }

        return await Task.Run(() =>
        {
            var password = UserRules.NewPassword();
            var hash = PasswordHasher.Hash(password);

            return data.Run(unit =>
            {
                var read = UserRules.Read(unit, id, version);

                if (!read.IsSuccess)
                {
                    return Result.Failure<string>(read.Error!);
                }

                if (!UserRules.MayManage(user, Permission, read.Value.Role))
                {
                    return UserRules.NotAllowed<string>();
                }

                if (read.Value.IsActive)
                {
                    return UserRules.Refuse<string>(AppErrorKind.Rule, UserRules.IsOn);
                }

                // The PIN is kept for the same reason as in a reset.
                unit.Users.SetActive(id, version, true, user.Id, clock.UtcNow);
                unit.Users.SetSecrets(
                    id, hash, unit.Users.Get(id)!.PinHash, mustChangePassword: true, user.Id, clock.UtcNow);
                unit.Users.SetTries(id, 0, 0, null);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "app_user", id, OldValues: new { active = false }, NewValues: new { active = true }));
                // The new password has its own line, so a principal is told of it as after any reset.
                unit.History.Add(user, new HistoryEntry("PASSWORD_RESET", "app_user", id));
                unit.Commit();
                return Result.Success(password);
            });
        });
    }
}
