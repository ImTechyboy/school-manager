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

    public IReadOnlyList<UserRow> List()
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<(long Id, string Username, string Name, string Role, long? StaffId, string? Staff, long Active, long Version)>(
                """
                SELECT u.id, u.username, u.display_name, u.role, u.staff_id, s.full_name, u.is_active, u.row_version
                FROM app_user u LEFT JOIN staff s ON s.id = u.staff_id
                WHERE u.role <> 'SYSTEM' ORDER BY u.display_name COLLATE NOCASE, u.id;
                """,
                transaction: unit.Transaction)
            .Select(row => new UserRow(
                row.Id, row.Username, row.Name, RoleOf(row.Role), row.StaffId, row.Staff, row.Active == 1, row.Version))
            .ToList();
    }

    public IReadOnlyList<StaffChoice> Staff()
    {
        unit.EnsureOpen();

        return unit.Connection
            .Query<(long Id, string Name, long? UserId)>(
                """
                SELECT s.id, s.full_name, u.id FROM staff s LEFT JOIN app_user u ON u.staff_id = s.id
                WHERE s.left_on IS NULL ORDER BY s.full_name COLLATE NOCASE, s.id;
                """,
                transaction: unit.Transaction)
            .Select(row => new StaffChoice(row.Id, row.Name, row.UserId))
            .ToList();
    }

    public void Change(long id, long version, UserDetails details, long by, DateTimeOffset at) => Change(
        "UPDATE app_user SET username = @Username, display_name = @DisplayName, role = @role, staff_id = @StaffId, "
            + "updated_at = @at, updated_by = @by, row_version = row_version + 1 WHERE id = @id AND row_version = @version;",
        new { id, version, details.Username, details.DisplayName, role = Text(details.Role), details.StaffId, by, at = Text(at) });

    public void SetActive(long id, long version, bool active, long by, DateTimeOffset at) => Change(
        "UPDATE app_user SET is_active = @active, updated_at = @at, updated_by = @by, row_version = row_version + 1 "
            + "WHERE id = @id AND row_version = @version;",
        new { id, version, active, by, at = Text(at) });

    public IReadOnlyList<PasswordReset> ResetsToTell(long id)
    {
        unit.EnsureOpen();

        // A login counts as having told them only if the password before it was their own choice.
        // Somebody else may have used the given one (BUG-147).
        return unit.Connection
            .Query<(string By, string At)>(
                """
                SELECT user_name, at FROM audit_log
                WHERE entity = 'app_user' AND entity_id = @id AND action = 'PASSWORD_RESET' AND user_id <> @id
                  AND id > ifnull((SELECT max(own.id) FROM audit_log own WHERE own.user_id = @id AND (
                      own.action = 'PASSWORD_CHANGED' OR (own.action = 'LOGIN' AND
                          (SELECT p.user_id FROM audit_log p
                           WHERE p.entity = 'app_user' AND p.entity_id = @id AND p.id < own.id
                             AND p.action IN ('PASSWORD_CHANGED', 'PASSWORD_RESET')
                           ORDER BY p.id DESC LIMIT 1) = @id))), 0)
                ORDER BY id;
                """,
                new { id },
                unit.Transaction)
            .Select(row => new PasswordReset(row.By, When(row.At)))
            .ToList();
    }

    public long Add(NewUser user, long by)
    {
        unit.EnsureOpen();

        return unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO app_user
                (username, display_name, role, password_hash, pin_hash, must_change_password, staff_id, created_at, created_by)
            VALUES (@Username, @DisplayName, @role, @PasswordHash, @PinHash, @MustChangePassword, @StaffId, @now, @by)
            RETURNING id;
            """,
            new
            {
                user.Username,
                user.DisplayName,
                role = Text(user.Role),
                user.PasswordHash,
                user.PinHash,
                user.MustChangePassword,
                user.StaffId,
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

    public string? PrincipalUsername() => unit.Connection.ExecuteScalar<string?>(
        "SELECT username FROM app_user WHERE role = 'PRINCIPAL' AND is_active = 1 ORDER BY id LIMIT 1;", transaction: unit.Transaction);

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

    public void ReplaceResetCode(string hash, DateTimeOffset at)
    {
        Change(
            "UPDATE recovery_code SET replaced_at = @at WHERE used_at IS NULL AND replaced_at IS NULL;",
            new { at = Text(at) });
        AddResetCode(hash, at);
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
                RoleOf(row.role),
                row.password_hash,
                row.pin_hash,
                row.must_change_password == 1,
                (int)row.failed_pin_count,
                (int)row.failed_password_count,
                row.wait_until is null
                    ? null
                    : When(row.wait_until),
                row.is_active == 1);
    }

    private void Change(string sql, object values)
    {
        unit.EnsureOpen();
        unit.Connection.Execute(sql, values, unit.Transaction);
    }

    private static string Text(Role role) => Array.Find(Roles, pair => pair.Role == role).Text;

    private static Role RoleOf(string text) => Array.Find(Roles, pair => pair.Text == text).Role;

    private static DateTimeOffset When(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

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
