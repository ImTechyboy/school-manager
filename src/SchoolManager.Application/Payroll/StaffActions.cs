using System.Globalization;
using System.Text.RegularExpressions;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Domain.Students;

namespace SchoolManager.Application.Payroll;

/// <summary>What UI-37 shows: the staff, and whether this user sees bank and tax numbers.</summary>
public sealed record StaffList(IReadOnlyList<StaffRow> Staff, IReadOnlyList<LoginChoice> Logins, bool SeesBank, bool MayEditBank);

/// <summary>
/// The rules shared by the staff actions (REQ-60, TBL-66). Staff are never deleted. A staff member
/// who leaves is kept with a leaving date, and may come back.
/// </summary>
public static partial class StaffRules
{
    public const string NoName = "Enter the name.";
    public const string WrongLetters = "This name has letters that cannot be printed. Use the letters of the keyboard.";
    public const string NoDesignation = "Enter the job, such as Teacher or Clerk.";
    public const string NoJoinDate = "Enter the day they joined.";
    public const string WrongPhone = "A phone number has 10 digits.";
    public const string FutureBirthDate = "The date of birth cannot be in the future.";
    public const string BornAfterJoining = "The date of birth is after the day they joined.";
    public const string WrongAccount = "A bank account number has 6 to 20 digits.";
    public const string WrongIfsc = "An IFSC code has 4 letters, a 0, then 6 letters or digits.";
    public const string WrongPan = "A PAN has 5 letters, 4 digits and a letter.";
    public const string WrongUan = "A UAN has 12 digits.";
    public const string WrongEsi = "An ESI number has 10 or 17 digits.";
    public const string NoBankRight = "You are not allowed to see or change bank and tax numbers.";
    public const string NoLeaveDate = "Enter the day they left.";
    public const string FutureLeaveDate = "The leaving date cannot be in the future.";
    public const string LeftBeforeJoining = "The leaving date is before the day they joined.";
    public const string HasLeft = "This staff member has already left.";
    public const string HasNotLeft = "This staff member has not left.";
    public const string LeftOnlyBank = "A staff member who has left can only have their bank and tax numbers corrected.";
    public const string JoinedAfterLeaving = "The day they joined is after the day they left.";
    public const string BackBeforeLeaving = "They cannot rejoin before the day they left.";
    public const string NotFound = "This staff member was not found.";
    public const string NoLogin = "Choose the login.";
    public const string OnlyPrincipalLeft = "The only principal cannot be marked as left.";
    public const string NotYourLogin = "You are not allowed to change this person's login.";
    public const string LastPrincipalLinked = "The last active principal's login must stay linked to this person.";
    public const string LoginUsed = "This login is linked to another staff member. Unlink it there first.";
    public const string StaffUsed = UserRules.StaffUsed;
    public const string LeftCannotLink = "A staff member who left cannot be linked to a new login.";
    public const string SomeoneElse = UserRules.SomeoneElse;

    private const int MinBankDigits = 6;
    private const int MaxBankDigits = 20;

    public static Permission ViewPermission => new(Area.StaffDetails, Verb.View);

    /// <summary>Bank, PAN, UAN and ESI: see <see cref="RolePermissions.SeesStaffBank"/>. They also need to view staff.</summary>
    public static bool SeesBank(CurrentUser user) =>
        RolePermissions.For(user.Role, ViewPermission) == Grant.Yes && RolePermissions.SeesStaffBank(user.Role);

    public static bool MayEditBank(CurrentUser user) =>
        RolePermissions.For(user.Role, new Permission(Area.StaffDetails, Verb.Edit)) == Grant.Yes
        && RolePermissions.ChangesStaffBank(user.Role);

    /// <summary>May this user link a login with this role? The same as managing it in Users (BUG-251).</summary>
    public static bool MayLink(CurrentUser user, Role role) =>
        RolePermissions.For(user.Role, new Permission(Area.Users, Verb.Edit)) != Grant.No
        && UserRules.MayManage(user, new Permission(Area.Users, Verb.Edit), role);

    /// <summary>
    /// A row as this user may see it. A login is shown only to those who may manage that user in Users. An
    /// admin does not see a principal's login here, and cannot change it (BUG-269): a staff member that has
    /// one is saved with the link left as it is.
    /// </summary>
    internal static StaffRow Seen(CurrentUser user, StaffRow row)
    {
        if (row.LoginRole is not { } role)
        {
            return row;
        }

        var mayView = RolePermissions.For(user.Role, new Permission(Area.Users, Verb.View)) != Grant.No
            && UserRules.MayManage(user, new Permission(Area.Users, Verb.View), role);

        return mayView ? row : row with { UserId = null, Username = null, LoginRole = null, LoginActive = false };
    }

    internal static Result<T> Refuse<T>(AppErrorKind kind, string message) =>
        Result.Failure<T>(new AppError(kind, message));

    internal static Result<T> Wrong<T>(string message) => Refuse<T>(AppErrorKind.Input, message);

    internal static Result<T> NotAllowed<T>() => Refuse<T>(AppErrorKind.Permission, "You are not allowed to do this.");

    internal static Result<T> Allowed<T>(CurrentUser user, Permission permission)
    {
        ArgumentNullException.ThrowIfNull(user);
        var check = RolePermissions.Check(user, permission);

        return check.IsSuccess && check.Value == Grant.Yes
            ? Result.Success<T>(default!)
            : Result.Failure<T>(check.Error ?? new AppError(AppErrorKind.Permission, "You are not allowed to do this."));
    }

    internal static StaffDetails Tidy(StaffDetails typed) => typed with
    {
        FullName = TextCleaner.Clean(typed.FullName),
        NameHindi = Blank(typed.NameHindi),
        Designation = TextCleaner.Clean(typed.Designation),
        Phone = Blank(typed.Phone),
        Address = Blank(typed.Address),
    };

    /// <summary>Spaces and dashes are not kept. Letters are capitals.</summary>
    internal static StaffBank Tidy(StaffBank typed) => typed with
    {
        BankName = Blank(typed.BankName),
        BankAccount = Compact(typed.BankAccount),
        BankIfsc = Compact(typed.BankIfsc),
        Pan = Compact(typed.Pan),
        Uan = Compact(typed.Uan),
        EsiNo = Compact(typed.EsiNo),
    };

    /// <summary>The first thing wrong with the tidied details, or null. The phone is rewritten as 10 digits.</summary>
    internal static AppError? Problem(ref StaffDetails details, DateOnly today)
    {
        if (details.FullName.Length == 0)
        {
            return new(AppErrorKind.Input, NoName);
        }

        if (!NameLetters.CanPrint(details.FullName) || !NameLetters.CanPrint(details.NameHindi))
        {
            return new(AppErrorKind.Input, WrongLetters);
        }

        if (details.Designation.Length == 0)
        {
            return new(AppErrorKind.Input, NoDesignation);
        }

        if (details.JoinedOn is null)
        {
            return new(AppErrorKind.Input, NoJoinDate);
        }

        if (details.Phone is not null)
        {
            if (!PhoneNumber.TryDigits(details.Phone, out var digits))
            {
                return new(AppErrorKind.Input, WrongPhone);
            }

            details = details with { Phone = digits };
        }

        return details.DateOfBirth is { } born
            ? born > today ? new(AppErrorKind.Input, FutureBirthDate)
                : born > details.JoinedOn ? new(AppErrorKind.Input, BornAfterJoining)
                : null
            : null;
    }

    internal static AppError? Problem(StaffBank bank) =>
        bank.BankAccount is { } account && (account.Length is < MinBankDigits or > MaxBankDigits || !account.All(char.IsAsciiDigit))
            ? new(AppErrorKind.Input, WrongAccount)
        : bank.BankIfsc is { } ifsc && !Ifsc().IsMatch(ifsc) ? new(AppErrorKind.Input, WrongIfsc)
        : bank.Pan is { } pan && !Pan().IsMatch(pan) ? new(AppErrorKind.Input, WrongPan)
        : bank.Uan is { } uan && !(uan.Length == 12 && uan.All(char.IsAsciiDigit)) ? new(AppErrorKind.Input, WrongUan)
        : bank.EsiNo is { } esi && !(esi.Length is 10 or 17 && esi.All(char.IsAsciiDigit)) ? new(AppErrorKind.Input, WrongEsi)
        : null;

    internal static bool IsEmpty(StaffBank bank) =>
        bank.BankName is null && bank.BankAccount is null && bank.BankIfsc is null
        && bank.Pan is null && bank.Uan is null && bank.EsiNo is null;

    // Names only. The numbers themselves are not written to the history, which an admin may read.
    internal static object History(string staffNo, StaffDetails details, bool bankChanged = false) => new
    {
        staffNo,
        name = details.FullName,
        nameHindi = details.NameHindi,
        designation = details.Designation,
        phone = details.Phone,
        address = details.Address,
        dateOfBirth = details.DateOfBirth?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        joinedSchool = details.JoinedOn?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        bankChanged = bankChanged ? true : (bool?)null,
    };

    internal static Result<StaffRow> Read(IUnitOfWork unit, long id, long? version)
    {
        var row = unit.Staff.Get(id);

        return row is null ? Refuse<StaffRow>(AppErrorKind.Rule, NotFound)
            : version is { } v && row.Version != v ? Refuse<StaffRow>(AppErrorKind.Rule, SomeoneElse)
            : Result.Success(row);
    }

    internal static string? Blank(string? text)
    {
        var clean = TextCleaner.Clean(text);
        return clean.Length == 0 ? null : clean;
    }

    private static string? Compact(string? text)
    {
        var tidy = new string((text ?? "").Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant();
        return tidy.Length == 0 ? null : tidy;
    }

    [GeneratedRegex("^[A-Z]{4}0[A-Z0-9]{6}$")]
    private static partial Regex Ifsc();

    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")]
    private static partial Regex Pan();
}

/// <summary>
/// The list of staff, and the logins that can be linked. Nobody gets a bank or tax number from here.
/// </summary>
public sealed class ReadStaffAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => StaffRules.ViewPermission;

    public async Task<Result<StaffList>> RunAsync(CurrentUser user)
    {
        var allowed = StaffRules.Allowed<StaffList>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit => Result.Success(new StaffList(
                [.. unit.Staff.List().Select(row => StaffRules.Seen(user, row))],
                [.. unit.Staff.Logins().Where(login => StaffRules.MayLink(user, login.Role))],
                StaffRules.SeesBank(user),
                StaffRules.MayEditBank(user)))));
    }
}

/// <summary>One staff member. The bank and tax numbers are filled in only for a role that may see them (TEST-135).</summary>
public sealed class ReadStaffProfileAction(IUnitOfWorkFactory data) : IAction
{
    public static Permission Permission => StaffRules.ViewPermission;

    public async Task<Result<StaffProfile>> RunAsync(CurrentUser user, long id)
    {
        var allowed = StaffRules.Allowed<StaffProfile>(user, Permission);

        return !allowed.IsSuccess ? allowed
            : await Task.Run(() => data.Run(unit =>
            {
                var read = StaffRules.Read(unit, id, null);

                return read.IsSuccess
                    ? Result.Success(new StaffProfile(read.Value, StaffRules.SeesBank(user) ? unit.Staff.Bank(id) : null))
                    : Result.Failure<StaffProfile>(read.Error!);
            }));
    }
}

/// <summary>Adds a staff member with the next staff number (TBL-06). Gives back the new id.</summary>
public sealed class AddStaffAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffDetails, Verb.Create);

    /// <param name="bank">Null if none was typed. Only the principal may give it.</param>
    /// <param name="login">The login to link, or null for none.</param>
    public async Task<Result<long>> RunAsync(CurrentUser user, StaffDetails details, StaffBank? bank = null, LoginSet? login = null)
    {
        ArgumentNullException.ThrowIfNull(details);
        var allowed = StaffRules.Allowed<long>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        var clean = StaffRules.Tidy(details);
        var cleanBank = StaffRules.Tidy(bank ?? new StaffBank(null, null, null, null, null, null));

        var problem = StaffRules.Problem(ref clean, clock.Today)
            ?? (StaffRules.IsEmpty(cleanBank) ? null : StaffRules.Problem(cleanBank));

        if (problem is not null)
        {
            return Result.Failure<long>(problem);
        }

        if (!StaffRules.IsEmpty(cleanBank) && !StaffRules.MayEditBank(user))
        {
            return StaffRules.Refuse<long>(AppErrorKind.Permission, StaffRules.NoBankRight);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var next = unit.Numbers.Next("STAFF", "ALL");
            var number = "S" + next.Number.ToString(CultureInfo.InvariantCulture).PadLeft(next.MinDigits, '0');
            var id = unit.Staff.Add(number, clean, cleanBank, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "ADD", "staff", id, NewValues: StaffRules.History(number, clean, !StaffRules.IsEmpty(cleanBank))));

            // In the same transaction: a refused login saves no staff member and uses no number (BUG-245).
            if (login?.UserId is not null && StaffLogins.Apply(unit, user, clock, unit.Staff.Get(id)!, login.UserId) is { } wrong)
            {
                return Result.Failure<long>(wrong);
            }

            unit.Commit();
            return Result.Success(id);
        }));
    }
}

/// <summary>Changes the details. Leaving <c>bank</c> null keeps the bank and tax numbers as they are.</summary>
public sealed class EditStaffAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffDetails, Verb.Edit);

    /// <param name="version">As read in the list.</param>
    /// <param name="bank">Null for a user who may not see the numbers. They stay as saved.</param>
    /// <param name="login">The login to have after saving, or null to leave it as it is.</param>
    public async Task<Result> RunAsync(
        CurrentUser user, long id, long version, StaffDetails details, StaffBank? bank = null, LoginSet? login = null)
    {
        ArgumentNullException.ThrowIfNull(details);
        var allowed = StaffRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (bank is not null && !StaffRules.MayEditBank(user))
        {
            return StaffRules.Refuse<bool>(AppErrorKind.Permission, StaffRules.NoBankRight);
        }

        var clean = StaffRules.Tidy(details);
        var cleanBank = bank is null ? null : StaffRules.Tidy(bank);
        var problem = StaffRules.Problem(ref clean, clock.Today) ?? (cleanBank is null ? null : StaffRules.Problem(cleanBank));

        if (problem is not null)
        {
            return Result.Failure<bool>(problem);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var read = StaffRules.Read(unit, id, version);

            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            var old = read.Value;
            var bankChanged = cleanBank is not null && cleanBank != unit.Staff.Bank(id);

            // A staff member who left cannot have joined after leaving (BUG-259).
            if (old.LeftOn is { } left && clean.JoinedOn > left)
            {
                return StaffRules.Wrong<bool>(StaffRules.JoinedAfterLeaving);
            }

            // The final salary needs the right bank numbers, so those can still be corrected. Nothing else can.
            if (old.HasLeft && clean != old.Details)
            {
                return StaffRules.Refuse<bool>(AppErrorKind.Rule, StaffRules.LeftOnlyBank);
            }

            var linkChanged = login is not null && login.UserId != old.UserId;

            // Rejoining sets the day again. Here a staff member who left keeps the join day they had.
            if (clean == old.Details && !bankChanged && !linkChanged)
            {
                return Result.Success(true);
            }

            if (clean != old.Details || bankChanged)
            {
                unit.Staff.Change(id, clean, bankChanged ? cleanBank : null, user.Id, clock.UtcNow);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "staff", id,
                    OldValues: StaffRules.History(old.StaffNo, old.Details),
                    NewValues: StaffRules.History(old.StaffNo, clean, bankChanged)));
            }

            // In the same transaction, so a refused login saves nothing at all (BUG-245).
            if (linkChanged && StaffLogins.Apply(unit, user, clock, old, login!.UserId) is { } wrong)
            {
                return Result.Failure<bool>(wrong);
            }

            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// The staff member stays in the records with a leaving date. If they have a login, the person asked
/// whether to switch it off, and <c>switchOffLogin</c> is the answer. The last principal's login cannot be
/// switched off, and nothing is saved then.
/// </summary>
public sealed class MarkStaffLeftAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffDetails, Verb.Edit);

    public async Task<Result> RunAsync(
        CurrentUser user, long id, long version, DateOnly? leftOn, string? reason, bool switchOffLogin)
    {
        var allowed = StaffRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (leftOn is not { } day)
        {
            return StaffRules.Wrong<bool>(StaffRules.NoLeaveDate);
        }

        if (day > clock.Today)
        {
            return StaffRules.Wrong<bool>(StaffRules.FutureLeaveDate);
        }

        var why = StaffRules.Blank(reason);

        return await Task.Run(() => data.Run(unit =>
        {
            var read = StaffRules.Read(unit, id, version);

            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            var staff = read.Value;

            if (staff.HasLeft)
            {
                return StaffRules.Refuse<bool>(AppErrorKind.Rule, StaffRules.HasLeft);
            }

            if (day < staff.Details.JoinedOn)
            {
                return StaffRules.Wrong<bool>(StaffRules.LeftBeforeJoining);
            }

            // The only principal is never marked as left, with their login switched off or not (BUG-273).
            var linked = staff is { UserId: not null, LoginActive: true }
                ? unit.Users.List().FirstOrDefault(row => row.Id == staff.UserId)
                : null;

            if (linked is not null && UserRules.IsLastPrincipal(unit, linked))
            {
                return StaffRules.Refuse<bool>(AppErrorKind.Rule, StaffRules.OnlyPrincipalLeft);
            }

            var login = switchOffLogin ? linked : null;

            if (login is not null)
            {
                var wrong = LoginProblem(unit, user, login);

                if (wrong is not null)
                {
                    return Result.Failure<bool>(wrong);
                }
            }

            unit.Staff.SetLeft(id, day, user.Id, clock.UtcNow);

            // Nothing is worked out for the days after (DEC-112). What was worked out already goes, except final days and hand marks.
            unit.Attendance.RemoveOpenStaffDays(id, day);
            unit.History.Add(user, new HistoryEntry(
                "LEFT", "staff", id, Reason: why,
                OldValues: new { leftOn = (string?)null },
                NewValues: new { leftOn = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), loginSwitchedOff = login is not null }));

            if (login is not null)
            {
                unit.Users.SetActive(login.Id, login.Version, false, user.Id, clock.UtcNow);
                unit.History.Add(user, new HistoryEntry(
                    "EDIT", "app_user", login.Id, OldValues: new { active = true }, NewValues: new { active = false }));
            }

            unit.Commit();
            return Result.Success(true);
        }));
    }

    private static AppError? LoginProblem(IUnitOfWork unit, CurrentUser user, UserRow login)
    {
        var mayManage = RolePermissions.For(user.Role, new Permission(Area.Users, Verb.Edit)) != Grant.No
            && UserRules.MayManage(user, new Permission(Area.Users, Verb.Edit), login.Role);

        return UserRules.IsLastPrincipal(unit, login) ? new AppError(AppErrorKind.Rule, UserRules.LastPrincipal)
            : !mayManage ? new AppError(AppErrorKind.Permission, "You are not allowed to switch off this login.")
            : login.Id == user.Id ? new AppError(AppErrorKind.Rule, UserRules.NotYourself)
            : null;
    }
}

/// <summary>
/// A staff member who left comes back. They keep the same staff number and history, and the day they
/// rejoin is the new join day. A login that was switched off stays off, and is switched on in Users.
/// </summary>
public sealed class RejoinStaffAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffDetails, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long id, long version, DateOnly? joinedOn)
    {
        var allowed = StaffRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (joinedOn is not { } day)
        {
            return StaffRules.Wrong<bool>(StaffRules.NoJoinDate);
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var read = StaffRules.Read(unit, id, version);

            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            var staff = read.Value;

            if (staff.LeftOn is not { } left)
            {
                return StaffRules.Refuse<bool>(AppErrorKind.Rule, StaffRules.HasNotLeft);
            }

            if (day < left)
            {
                return StaffRules.Wrong<bool>(StaffRules.BackBeforeLeaving);
            }

            unit.Staff.Rejoin(id, day, user.Id, clock.UtcNow);
            unit.History.Add(user, new HistoryEntry(
                "BACK", "staff", id,
                OldValues: new { leftOn = left.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                NewValues: new { joinedSchool = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) }));

            // The days that were taken away when they left come back if they were not away (for instance after a mistake).
            SchoolManager.Application.Attendance.WorkOutDaysAction.Refresh(unit, user, clock, left.AddDays(1), clock.Today, new HashSet<long> { id });
            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>The login a staff member should have after a save: a user, or none. Null in an action means "leave it".</summary>
public sealed record LoginSet(long? UserId);

/// <summary>
/// Links a staff member to a login, or takes the link away (<c>userId</c> null). The user must be
/// somebody this user may change (ARCHITECTURE.md section 8, DEC-33).
/// </summary>
public sealed class LinkStaffLoginAction(IUnitOfWorkFactory data, IClock clock) : IAction
{
    public static Permission Permission => new(Area.StaffDetails, Verb.Edit);

    public async Task<Result> RunAsync(CurrentUser user, long staffId, long? userId)
    {
        var allowed = StaffRules.Allowed<bool>(user, Permission);

        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        return await Task.Run(() => data.Run(unit =>
        {
            var read = StaffRules.Read(unit, staffId, null);

            if (!read.IsSuccess)
            {
                return Result.Failure<bool>(read.Error!);
            }

            if (StaffLogins.Apply(unit, user, clock, read.Value, userId) is { } problem)
            {
                return Result.Failure<bool>(problem);
            }

            unit.Commit();
            return Result.Success(true);
        }));
    }
}

/// <summary>
/// The link between a staff member and a login. It is used inside the transaction of the add and edit
/// actions too, so that a refused link saves nothing (BUG-245).
/// </summary>
internal static class StaffLogins
{
    private static Permission UsersEdit => new(Area.Users, Verb.Edit);

    /// <summary>Makes the change and writes the history, or says what is wrong and changes nothing.</summary>
    public static AppError? Apply(IUnitOfWork unit, CurrentUser user, IClock clock, StaffRow staff, long? userId)
    {
        var users = unit.Users.List();
        var current = staff.UserId is { } linked ? users.FirstOrDefault(row => row.Id == linked) : null;
        var target = userId is { } wanted ? users.FirstOrDefault(row => row.Id == wanted) : null;

        if (userId is not null && target is null)
        {
            return new AppError(AppErrorKind.Input, StaffRules.NoLogin);
        }

        if (target?.Id == current?.Id)
        {
            return null;
        }

        if (target is not null && staff.HasLeft)
        {
            return new AppError(AppErrorKind.Rule, StaffRules.LeftCannotLink);
        }

        if (target is { StaffId: not null } && target.StaffId != staff.Id)
        {
            return new AppError(AppErrorKind.Rule, StaffRules.LoginUsed);
        }

        // Who may change this login comes first, so that nobody reads a rule about something they did not try (BUG-275).
        foreach (var row in new[] { current, target }.OfType<UserRow>())
        {
            if (RolePermissions.For(user.Role, UsersEdit) == Grant.No || !UserRules.MayManage(user, UsersEdit, row.Role))
            {
                return new AppError(AppErrorKind.Permission, StaffRules.NotYourLogin);
            }
        }

        // The last principal's login must stay linked.
        if (current is not null && UserRules.IsLastPrincipal(unit, current))
        {
            return new AppError(AppErrorKind.Rule, StaffRules.LastPrincipalLinked);
        }

        if (current is not null)
        {
            Set(unit, user, clock, current, null);
        }

        if (target is not null)
        {
            Set(unit, user, clock, target, staff.Id);
        }

        // The usernames, because a number here would read as a staff number (BUG-247).
        unit.History.Add(user, new HistoryEntry(
            "LINK", "staff", staff.Id,
            OldValues: new { login = current?.Username },
            NewValues: new { login = target?.Username }));
        return null;
    }

    private static void Set(IUnitOfWork unit, CurrentUser user, IClock clock, UserRow row, long? staffId)
    {
        unit.Users.Change(
            row.Id, row.Version, new UserDetails(row.Username, row.DisplayName, row.Role, staffId), user.Id, clock.UtcNow);
        unit.History.Add(user, new HistoryEntry(
            "EDIT", "app_user", row.Id,
            OldValues: UserRules.History(new UserDetails(row.Username, row.DisplayName, row.Role, row.StaffId)),
            NewValues: UserRules.History(new UserDetails(row.Username, row.DisplayName, row.Role, staffId))));
    }
}
