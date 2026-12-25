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

/// <summary>A user to add. There is no user list page here: TASK-018 builds it.</summary>
public sealed record NewUser(
    string Username, string DisplayName, Role Role, string PasswordHash, string? PinHash, bool MustChangePassword);

/// <summary>The users and the password reset codes, inside one transaction.</summary>
public interface IUsers
{
    /// <summary>Capital and small letters do not matter.</summary>
    UserAccount? Find(string username);

    UserAccount? Get(long id);

    long Add(NewUser user, long by);

    void SetTries(long id, int failedPasswords, int failedPins, DateTimeOffset? waitUntil);

    void LoggedIn(long id, DateTimeOffset at);

    string? SchoolName();

    bool LastLoginWasDark();

    void SetSecrets(long id, string passwordHash, string? pinHash, bool mustChangePassword, long by, DateTimeOffset at);

    /// <summary>The hash of the reset code that can still be used.</summary>
    string? ResetCodeHash();

    /// <summary>Marks the live code as used and keeps the new one, which is then the only live one.</summary>
    void UseResetCode(string newHash, DateTimeOffset at);

    void AddResetCode(string hash, DateTimeOffset at);
}
