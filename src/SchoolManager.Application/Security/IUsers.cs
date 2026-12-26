namespace SchoolManager.Application.Security;

/// <summary>A person who can log in (TBL-11), with the hashes and the count of wrong tries.</summary>
public sealed record UserAccount(
    long Id,
    string Username,
    string DisplayName,
    Role Role,
    string? PasswordHash,
    string? PinHash,
    bool MustChangePassword,
    int FailedPins,
    int FailedPasswords,
    DateTimeOffset? WaitUntil,
    bool IsActive);

/// <summary>A user to add.</summary>
public sealed record NewUser(
    string Username, string DisplayName, Role Role, string PasswordHash, string? PinHash, bool MustChangePassword,
    long? StaffId = null);

/// <summary>One line of the user list. It holds nothing secret.</summary>
/// <param name="Version">For "Someone else changed this" (SCHEMA.md section 2).</param>
public sealed record UserRow(
    long Id, string Username, string DisplayName, Role Role, long? StaffId, string? StaffName, bool IsActive, long Version);

/// <summary>What is typed for a user.</summary>
public sealed record UserDetails(string Username, string DisplayName, Role Role, long? StaffId);

/// <summary>A staff member a user can be linked to.</summary>
/// <param name="UserId">The user already linked to them, if any.</param>
public sealed record StaffChoice(long Id, string Name, long? UserId);

/// <summary>A password that somebody else reset.</summary>
public sealed record PasswordReset(string By, DateTimeOffset At);

/// <summary>The users and the password reset codes, inside one transaction.</summary>
public interface IUsers
{
    /// <summary>
    /// Capital and small letters do not matter. A username is saved tidied (RULE-44), so what was typed
    /// is tidied the same way first.
    /// </summary>
    UserAccount? Find(string username);

    UserAccount? Get(long id);

    /// <summary>Everyone who can or could log in, by name. "System" is not one of them.</summary>
    IReadOnlyList<UserRow> List();

    /// <summary>The staff members who have not left, by name.</summary>
    IReadOnlyList<StaffChoice> Staff();

    long Add(NewUser user, long by);

    /// <param name="version">The version that was read. Nothing is saved over a newer one.</param>
    void Change(long id, long version, UserDetails details, long by, DateTimeOffset at);

    /// <summary>Switches a login on or off.</summary>
    void SetActive(long id, long version, bool active, long by, DateTimeOffset at);

    /// <summary>
    /// The resets of this user's password by somebody else that they have not been told about: those
    /// since they last chose their own, or since they were last told while using their own.
    /// </summary>
    IReadOnlyList<PasswordReset> ResetsToTell(long id);

    void SetTries(long id, int failedPasswords, int failedPins, DateTimeOffset? waitUntil);

    void LoggedIn(long id, DateTimeOffset at);

    string? SchoolName();

    /// <summary>The username of the active principal, who is the only one a reset code is for. Null if there is none.</summary>
    string? PrincipalUsername();

    bool LastLoginWasDark();

    void SetSecrets(long id, string passwordHash, string? pinHash, bool mustChangePassword, long by, DateTimeOffset at);

    /// <summary>The hash of the reset code that can still be used.</summary>
    string? ResetCodeHash();

    /// <summary>Marks the live code as used and keeps the new one, which is then the only live one.</summary>
    void UseResetCode(string newHash, DateTimeOffset at);

    void AddResetCode(string hash, DateTimeOffset at);

    /// <summary>For setup: a code made before, which may never have been printed, stops working.</summary>
    void ReplaceResetCode(string hash, DateTimeOffset at);
}
