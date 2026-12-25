using System.Globalization;
using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;

namespace SchoolManager.Data.Repositories;

/// <summary>TBL-11 and TBL-12.</summary>
internal sealed class UserRepository(UnitOfWork unit, IClock clock) : IUsers
{
    private const string Columns = """
        SELECT id, username, display_name, role, password_hash, pin_hash, must_change_password,
               failed_pin_count, failed_password_count, wait_until, is_active
        FROM app_user
        """;

    private static readonly (string Text, Role Role)[] Roles =
    [
        ("SYSTEM", Role.System), ("PRINCIPAL", Role.Principal), ("ADMIN", Role.Admin),
        ("ACCOUNTANT", Role.Accountant), ("ADMISSION", Role.AdmissionClerk),
        ("RECEPTION", Role.Receptionist), ("TEACHER", Role.Teacher),
    ];

    public UserAccount? Find(string username) => One($"{Columns} WHERE username = @username;", new { username });

    public UserAccount? Get(long id) => One($"{Columns} WHERE id = @id;", new { id });

    public long Add(NewUser user, long by)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO app_user
                (username, display_name, role, password_hash, pin_hash, must_change_password, created_at, created_by)
            VALUES (@Username, @DisplayName, @role, @PasswordHash, @PinHash, @MustChangePassword, @now, @by)
            RETURNING id;
            """,
            new
            {
                user.Username,
                user.DisplayName,
                role = Array.Find(Roles, pair => pair.Role == user.Role).Text,
                user.PasswordHash,
                user.PinHash,
                user.MustChangePassword,
                now = Text(clock.UtcNow),
                by,
            },
            unit.Transaction);
    }

    public void SetTries(long id, int failedPasswords, int failedPins, DateTimeOffset? waitUntil) => Change(
        "UPDATE app_user SET failed_password_count = @failedPasswords, failed_pin_count = @failedPins, "
            + "wait_until = @until WHERE id = @id;",
        new { id, failedPasswords, failedPins, until = waitUntil is { } at ? Text(at) : null });

    public void LoggedIn(long id, DateTimeOffset at) =>
        Change("UPDATE app_user SET last_login_at = @at WHERE id = @id;", new { id, at = Text(at) });

    public string? SchoolName() => unit.Connection.ExecuteScalar<string?>(
        "SELECT name FROM school_profile WHERE id = 1;", transaction: unit.Transaction);

    public bool LastLoginWasDark() => unit.Connection.ExecuteScalar<string?>(
        "SELECT theme FROM app_user WHERE last_login_at IS NOT NULL ORDER BY last_login_at DESC LIMIT 1;",
        transaction: unit.Transaction) == "DARK";

    public void SetSecrets(
        long id, string passwordHash, string? pinHash, bool mustChangePassword, long by, DateTimeOffset at) => Change(
        "UPDATE app_user SET password_hash = @passwordHash, pin_hash = @pinHash, "
            + "must_change_password = @mustChangePassword, updated_at = @at, updated_by = @by, "
            + "row_version = row_version + 1 WHERE id = @id;",
        new { id, passwordHash, pinHash, mustChangePassword, by, at = Text(at) });

    public string? ResetCodeHash() => unit.Connection.ExecuteScalar<string?>(
        "SELECT code_hash FROM recovery_code WHERE used_at IS NULL AND replaced_at IS NULL;",
        transaction: unit.Transaction);

    public void UseResetCode(string newHash, DateTimeOffset at)
    {
        Change(
            "UPDATE recovery_code SET used_at = @at WHERE used_at IS NULL AND replaced_at IS NULL;",
            new { at = Text(at) });
        AddResetCode(newHash, at);
    }

    public void AddResetCode(string hash, DateTimeOffset at) => Change(
        "INSERT INTO recovery_code (code_hash, created_at) VALUES (@hash, @at);", new { hash, at = Text(at) });

    private UserAccount? One(string sql, object values)
    {
        unit.EnsureOpen();
        var row = unit.Connection.QuerySingleOrDefault<Row>(sql, values, unit.Transaction);

        return row is null
            ? null
            : new UserAccount(
                row.id,
                row.username,
                row.display_name,
                Array.Find(Roles, pair => pair.Text == row.role).Role,
                row.password_hash,
                row.pin_hash,
                row.must_change_password == 1,
                (int)row.failed_pin_count,
                (int)row.failed_password_count,
                row.wait_until is null
                    ? null
                    : DateTimeOffset.Parse(row.wait_until, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal),
                row.is_active == 1);
    }

    private void Change(string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static string Text(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    // Named as the columns are.
    private sealed class Row
    {
        public long id { get; set; }

        public string username { get; set; } = "";

        public string display_name { get; set; } = "";

        public string role { get; set; } = "";

        public string? password_hash { get; set; }

        public string? pin_hash { get; set; }

        public long must_change_password { get; set; }

        public long failed_pin_count { get; set; }

        public long failed_password_count { get; set; }

        public string? wait_until { get; set; }

        public long is_active { get; set; }
    }
}
