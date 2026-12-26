using Dapper;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.TestSchool;

/// <summary>A made-up user, with what a tester types.</summary>
/// <param name="Pin">Null for a user who chooses a password and PIN at the first login.</param>
internal sealed record MadeUser(string Username, Role Role, string Password, string? Pin);

internal sealed record MadeSchool(
    IReadOnlyList<MadeUser> Users, string BackupPassword, string RecoveryKey, string ResetCode);

/// <summary>Makes a made-up school in an empty data folder. It never touches data that is there.</summary>
internal static class SchoolMaker
{
    public const string SchoolName = "Test School (made up)";

    // The principal is as the setup wizard leaves them. The others are as a new user is.
    private static readonly MadeUser[] People =
    [
        new("principal", Role.Principal, "test-principal-1", "1111"),
        new("admin", Role.Admin, "test-admin-1", null),
        new("accountant", Role.Accountant, "test-accountant-1", null),
        new("admissions", Role.AdmissionClerk, "test-admissions-1", null),
        new("reception", Role.Receptionist, "test-reception-1", null),
    ];

    private const string BackupPassword = "test-backup-1";

    /// <param name="root">The School Manager folder, which holds data, keys and backups.</param>
    /// <param name="schoolName">The large set has a name of its own.</param>
    /// <returns>Null if any data or key file is already there.</returns>
    public static MadeSchool? Make(
        string root, IKeyProtector protector, IClock clock, string appVersion, string schoolName = SchoolName)
    {
        var data = Path.Combine(root, "data");
        var keysFolder = Path.Combine(root, "keys");

        // A folder that may not be read throws, so it is never taken for an empty one.
        if (HoldsAFile(data) || HoldsAFile(keysFolder))
        {
            return null;
        }

        Directory.CreateDirectory(data);
        using var key = DataKey.Create();
        var recoveryKey = RecoveryKey.Create();
        var keys = new KeyStore(keysFolder, protector);
        keys.SaveForWindowsUser(key);
        keys.SaveForPassword(key, BackupPassword);
        keys.SaveForRecoveryKey(key, recoveryKey);

        var database = new DbConnectionFactory(Path.Combine(data, "school.db"), key);

        using (var connection = database.OpenOrCreate())
        {
            new MigrationRunner(appVersion).Upgrade(connection, _ => { });
            connection.Execute(
                "INSERT INTO school_profile (id, name, created_at, created_by) VALUES (1, @schoolName, @now, 1);",
                new { schoolName, now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture) });
        }

        var resetCode = RecoveryCodeService.NewCode();

        using (var unit = new UnitOfWork(database, clock))
        {
            foreach (var person in People)
            {
                unit.Users.Add(
                    new NewUser(
                        person.Username,
                        $"Test {person.Username}",
                        person.Role,
                        PasswordHasher.Hash(person.Password),
                        person.Pin is null ? null : PasswordHasher.Hash(person.Pin),
                        MustChangePassword: person.Pin is null),
                    CurrentUser.System.Id);
            }

            unit.Users.AddResetCode(RecoveryCodeService.HashOf(resetCode), clock.UtcNow);
            var saved = unit.Settings.Set(
                Settings.BackupFolder, Path.GetFullPath(Path.Combine(root, "backups")), CurrentUser.System);

            if (!saved.IsSuccess)
            {
                throw new InvalidOperationException(saved.Error!.Message);
            }

            unit.Commit();
        }

        return new MadeSchool(People, BackupPassword, recoveryKey.PrintedForm, resetCode);
    }

    private static bool HoldsAFile(string folder) =>
        File.Exists(folder) || (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any());
}
