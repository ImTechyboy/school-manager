using System.IO.Compression;
using System.Security.Cryptography;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>One PC with its data, keys and backup folders, and its own school key.</summary>
internal sealed class TestPc : IDisposable
{
    public const string Password = "backup password";

    private readonly byte[] _keyBytes = RandomNumberGenerator.GetBytes(DataKey.Length);

    public TestPc(string? school)
    {
        Root = Directory.CreateTempSubdirectory("backup-test-").FullName;
        Key = DataKey.FromBytes(_keyBytes);
        RecoveryKey = RecoveryKey.Create();
        Keys = new KeyStore(KeysFolder, Protector);

        if (school is null)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        using var connection = Database.OpenOrCreate();
        new MigrationRunner("1.0.0").Upgrade(connection, _ => { });
        TriggerTests.Fill(connection);
        connection.Execute(
            "INSERT INTO school_profile (id, name, created_at, created_by) VALUES (1, @school, '2026-12-25T09:00:00Z', 1);",
            new { school });
        Keys.SaveForWindowsUser(Key);
        Keys.SaveForPassword(Key, Password);
        Keys.SaveForRecoveryKey(Key, RecoveryKey);
    }

    public string Root { get; }

    public DataKey Key { get; }

    public RecoveryKey RecoveryKey { get; }

    public KeyStore Keys { get; }

    public TestProtector Protector { get; } = new();

    public string DatabasePath => Path.Combine(Root, "data", "school.db");

    public string KeysFolder => Path.Combine(Root, "keys");

    public string BackupFolder => Path.Combine(Root, "backups");

    public DbConnectionFactory Database => new(DatabasePath, Key);

    public BackupWriter Writer(Func<string, long?>? freeSpace = null) =>
        new(Keys, Key, "1.0.0", new SystemClock(), freeSpace);

    public BackupReader Reader(
        bool knowsKey = true,
        Action<RestoreStep>? afterStep = null,
        Func<string, long?>? freeSpace = null,
        IReadOnlyList<Migration>? migrations = null,
        Action<TimeSpan>? wait = null) =>
        new(new SchoolFiles(DatabasePath, KeysFolder, BackupFolder), Protector, knowsKey ? Key : null, "1.0.0",
            new SystemClock(), freeSpace)
        {
            AfterStep = afterStep,
            Wait = wait ?? (_ => { }),
            Migrations = migrations ?? MigrationRunner.Embedded(),
        };

    public Result<BackupInfo> BackUp(string? folder = null, Func<string, long?>? freeSpace = null)
    {
        using var connection = Database.Open();
        return Writer(freeSpace).Write(connection, BackupKind.Manual, folder ?? BackupFolder, CurrentUser.System);
    }

    public void Execute(string sql)
    {
        using var connection = Database.Open();
        connection.Execute(sql);
    }

    public T Read<T>(string sql)
    {
        using var connection = Database.Open();
        return connection.ExecuteScalar<T>(sql)!;
    }

    public void Dispose()
    {
        Key.Dispose();
        Directory.Delete(Root, recursive: true);
    }

    // Stands in for DPAPI.
    internal sealed class TestProtector : IKeyProtector
    {
        private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

        public string UserId => "tester";

        public byte[] Protect(byte[] data)
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var locked = new byte[data.Length];
            using var aes = new AesGcm(_key, 16);
            aes.Encrypt(nonce, data, locked, tag);
            return [.. nonce, .. tag, .. locked];
        }

        public byte[] Unprotect(byte[] data)
        {
            var plain = new byte[data.Length - 28];
            using var aes = new AesGcm(_key, 16);
            aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
            return plain;
        }
    }
}

/// <summary>TEST-037 to TEST-040, and the edge cases of TASK-012.</summary>
public sealed class BackupTests : IDisposable
{
    // The upgrade scripts the program has now.
    private static int Scripts => MigrationRunner.Embedded().Count;

    private const string Damaged = "This backup is damaged and cannot be used. Your current data has not changed.";
    private const string CouldNotSave = "The backup could not be saved. Check that the disk is connected, has free space "
        + "and is not read-only, then try again.";

    private static readonly CurrentUser User = CurrentUser.System;

    private readonly TestPc _pc = new("Sunrise School");

    public void Dispose() => _pc.Dispose();

    [Fact]
    public void A_backup_is_a_zip_of_a_locked_database_the_exact_key_copies_and_a_description()
    {
        var made = _pc.BackUp().Value;

        Assert.EndsWith("-MANUAL.smbackup", made.Path, StringComparison.Ordinal);
        Assert.Equal([made.Path], Directory.GetFiles(_pc.BackupFolder));
        using var zip = ZipFile.OpenRead(made.Path);
        Assert.Equal(["school.db", "keys.json", "about.json"], zip.Entries.Select(entry => entry.FullName));
        var start = new byte[16];
        using (var database = zip.GetEntry("school.db")!.Open())
        {
            database.ReadExactly(start);
        }

        Assert.NotEqual("SQLite format 3\0"u8.ToArray(), start);
        using var keys = System.Text.Json.JsonDocument.Parse(zip.GetEntry("keys.json")!.Open());
        Assert.Equal(File.ReadAllText(Path.Combine(_pc.KeysFolder, "password.json")), keys.RootElement.GetProperty("password").GetString());
        Assert.Equal(File.ReadAllText(Path.Combine(_pc.KeysFolder, "recovery.json")), keys.RootElement.GetProperty("recovery").GetString());
        using var about = System.Text.Json.JsonDocument.Parse(zip.GetEntry("about.json")!.Open());
        Assert.Equal("Sunrise School", about.RootElement.GetProperty("schoolName").GetString());
        Assert.Equal(Scripts, about.RootElement.GetProperty("databaseVersion").GetInt32());
        Assert.Equal(made.Sha256, about.RootElement.GetProperty("sha256").GetString());

        Assert.Equal(
            $"MANUAL|{made.Path}|{made.SizeBytes}|{made.Sha256}|1|1",
            _pc.Read<string>("SELECT kind || '|' || file_path || '|' || size_bytes || '|' || sha256 || '|' || succeeded || '|' || user_id FROM backup_log;"));
        Assert.Equal("BACKUP", _pc.Read<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1;"));
    }

    // TEST-037
    [Fact]
    public void Restoring_brings_back_every_table_as_it_was()
    {
        var before = Tables(_pc.Database);
        var made = _pc.BackUp().Value;
        _pc.Execute("UPDATE school_profile SET name = 'Changed'; UPDATE app_setting SET value = 'B' WHERE key = 'fees.split_mode';");

        Restore(_pc.Reader(), made.Path, TestPc.Password);

        AssertSameTables(before, Tables(_pc.Database));
        Assert.Equal("RESTORE|1", _pc.Read<string>("SELECT kind || '|' || succeeded FROM backup_log ORDER BY id DESC LIMIT 1;"));
        // The data that was replaced is in its own backup, and no working file is left.
        Assert.Single(Directory.GetFiles(_pc.BackupFolder, "*-PRE_RESTORE.smbackup"));
        Assert.Equal(["school.db"], Directory.GetFiles(Path.GetDirectoryName(_pc.DatabasePath)!).Select(Path.GetFileName));
    }

    // DEC-109: the number of the program that last used the data is kept in a backup and comes back from a restore.
    // A restore by a program with a version of its own then writes that version, as it is no update.
    [Fact]
    public void The_program_number_is_kept_in_a_backup_and_a_restore_records_its_own()
    {
        _pc.Execute("PRAGMA user_version = 1000009;");
        var made = _pc.BackUp().Value;
        _pc.Execute("PRAGMA user_version = 0;");

        // A program whose version is not a number leaves what the backup held.
        var files = new SchoolFiles(_pc.DatabasePath, _pc.KeysFolder, _pc.BackupFolder);
        Restore(new BackupReader(files, _pc.Protector, _pc.Key, "dev", new SystemClock()) { Wait = _ => { } }, made.Path, TestPc.Password);
        Assert.Equal(1_000_009, _pc.Read<long>("PRAGMA user_version;"));

        Restore(_pc.Reader(), made.Path, TestPc.Password);
        Assert.Equal(1_000_000, _pc.Read<long>("PRAGMA user_version;"));
        Assert.Empty(Directory.GetFiles(_pc.BackupFolder, "*-PRE_UPDATE.smbackup"));
    }

    // The first acceptance criterion, and TEST-040.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Another_PC_restores_with_the_password_or_only_the_Recovery_Key(bool recovery)
    {
        var before = Tables(_pc.Database);
        var made = _pc.BackUp().Value;
        using var other = new TestPc(school: null);

        Restore(other.Reader(knowsKey: false), made.Path, recovery ? _pc.RecoveryKey.PrintedForm.ToLowerInvariant() : TestPc.Password);

        using var key = other.Keys.OpenForWindowsUser();
        AssertSameTables(before, Tables(new DbConnectionFactory(other.DatabasePath, key)));

        foreach (var file in new[] { "password.json", "recovery.json" })
        {
            Assert.Equal(File.ReadAllBytes(Path.Combine(_pc.KeysFolder, file)), File.ReadAllBytes(Path.Combine(other.KeysFolder, file)));
        }
    }

    // TEST-038
    [Theory]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(50)]
    [InlineData(70)]
    public void A_damaged_backup_is_refused_and_nothing_changes(int percent)
    {
        var made = _pc.BackUp().Value;
        var bytes = File.ReadAllBytes(made.Path);
        bytes[bytes.Length * percent / 100] ^= 0xFF;
        File.WriteAllBytes(made.Path, bytes);
        var before = Tables(_pc.Database);

        var result = _pc.Reader().Open(made.Path, TestPc.Password, User);

        Assert.Equal(Damaged, result.Error?.Message);
        AssertSameTables(before, Tables(_pc.Database));
        Assert.Equal("RESTORE|0", _pc.Read<string>("SELECT kind || '|' || succeeded FROM backup_log ORDER BY id DESC LIMIT 1;"));
        Assert.Equal(["school.db"], Directory.GetFiles(Path.GetDirectoryName(_pc.DatabasePath)!).Select(Path.GetFileName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a zip")]
    public void A_file_that_is_not_a_backup_is_refused(string text)
    {
        var path = Path.Combine(_pc.Root, "x.smbackup");
        File.WriteAllText(path, text);

        Assert.Equal(Damaged, _pc.Reader().Open(path, TestPc.Password, User).Error?.Message);
    }

    [Theory]
    [InlineData("wrong password", "That password is not right.")]
    [InlineData("", "That password is not right.")]
    [InlineData("0000-0000-0000-0000-0000-0000-0000-0000", "That Recovery Key is not right.")]
    public void A_wrong_secret_has_its_own_message(string secret, string message)
    {
        var made = _pc.BackUp().Value;

        Assert.Equal(message, _pc.Reader().Open(made.Path, secret, User).Error?.Message);
    }

    [Fact]
    public void A_backup_from_a_newer_version_is_refused()
    {
        using (var connection = _pc.Database.Open())
        {
            new MigrationRunner(WithSecond("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;"), "2.0.0").Upgrade(connection, _ => { });
        }

        var made = _pc.BackUp().Value;

        Assert.Equal(
            "This data was saved by a newer version. Please update the app.",
            _pc.Reader().Open(made.Path, TestPc.Password, User).Error?.Message);
    }

    [Fact]
    public void A_backup_of_another_school_is_shown_with_its_name()
    {
        using var other = new TestPc("Hill School");
        var theirs = other.BackUp().Value;
        var ours = _pc.BackUp().Value;

        using var from = _pc.Reader().Open(theirs.Path, TestPc.Password, User).Value;
        using var own = _pc.Reader().Open(ours.Path, TestPc.Password, User).Value;

        Assert.Equal(("Hill School", true), (from.Contents.SchoolName, from.Contents.FromAnotherSchool));
        Assert.Equal(("Sunrise School", false), (own.Contents.SchoolName, own.Contents.FromAnotherSchool));
    }

    // TEST-039: each step fails in turn. The other school has another key, so keys are swapped too.
    [Theory]
    [MemberData(nameof(Steps))]
    public void A_restore_that_fails_at_any_step_changes_nothing(RestoreStep step)
    {
        using var other = new TestPc("Hill School");
        var made = other.BackUp().Value;
        var before = Tables(_pc.Database);
        var keys = KeyTexts(_pc);
        var reader = _pc.Reader(afterStep: at =>
        {
            if (at == step)
            {
                throw new IOException("Stopped here.");
            }
        });
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        var result = reader.Restore(opened, User);

        Assert.Equal("The backup could not be restored. Your current data has not changed.", result.Error?.Message);
        AssertSameTables(before, Tables(_pc.Database));
        Assert.Equal(keys, KeyTexts(_pc));
        using var key = _pc.Keys.OpenForWindowsUser();
        using var connection = new DbConnectionFactory(_pc.DatabasePath, key).Open();
    }

    // TEST-039: the power goes off after each step. The files are copied as they are at that moment.
    [Theory]
    [MemberData(nameof(Steps))]
    public void A_restore_cut_off_at_any_step_is_undone_at_the_next_start(RestoreStep step)
    {
        using var other = new TestPc("Hill School");
        var made = other.BackUp().Value;
        var before = Tables(_pc.Database);
        var keys = KeyTexts(_pc);
        var after = Directory.CreateTempSubdirectory("cut-off-").FullName;

        try
        {
            var reader = _pc.Reader(afterStep: at =>
            {
                if (at == step)
                {
                    Copy(_pc.Root, after);
                }
            });
            using var opened = reader.Open(made.Path, TestPc.Password, User).Value;
            Assert.True(reader.Restore(opened, User).IsSuccess);

            var files = new SchoolFiles(
                Path.Combine(after, "data", "school.db"), Path.Combine(after, "keys"), Path.Combine(after, "backups"));
            new BackupReader(files, _pc.Protector, null, "1.0.0", new SystemClock()).UndoUnfinishedRestore();

            AssertSameTables(before, Tables(new DbConnectionFactory(files.DatabasePath, _pc.Key)));
            Assert.Equal(keys, Directory.GetFiles(files.KeysFolder).Order().Select(path => Path.GetFileName(path) + File.ReadAllText(path)));
            Assert.Equal(["school.db"], Directory.GetFiles(Path.Combine(after, "data")).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(after, recursive: true);
        }
    }

    // Recorded is the last step before the point of no return, so all of them are undone.
    public static TheoryData<RestoreStep> Steps() => new(Enum.GetValues<RestoreStep>());

    [Fact]
    public void Damaged_current_data_can_still_be_restored_and_its_file_is_kept()
    {
        var before = Tables(_pc.Database);
        var made = _pc.BackUp().Value;
        var broken = File.ReadAllBytes(_pc.DatabasePath);
        Array.Fill(broken, (byte)7, 4096, broken.Length - 4096);
        File.WriteAllBytes(_pc.DatabasePath, broken);

        Restore(_pc.Reader(), made.Path, TestPc.Password);

        AssertSameTables(before, Tables(_pc.Database));
        var kept = Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(_pc.DatabasePath)!, "damaged-*"));
        Assert.Equal(broken, File.ReadAllBytes(Path.Combine(kept, "school.db")));
    }

    [Fact]
    public void Nothing_is_replaced_if_the_current_data_cannot_be_saved_first()
    {
        var made = _pc.BackUp().Value;
        _pc.Execute("UPDATE school_profile SET name = 'Changed';");
        var reader = _pc.Reader(freeSpace: folder => folder == _pc.BackupFolder ? 0 : long.MaxValue);
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        var result = reader.Restore(opened, User);

        Assert.Equal(CouldNotSave, result.Error?.Message);
        Assert.Equal("Changed", _pc.Read<string>("SELECT name FROM school_profile;"));
    }

    [Fact]
    public void An_older_backup_is_upgraded_after_it_is_restored()
    {
        var made = _pc.BackUp().Value;

        Restore(_pc.Reader(migrations: WithSecond("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;")), made.Path, TestPc.Password);

        Assert.Equal(Scripts + 1, _pc.Read<long>("SELECT max(version) FROM schema_version;"));
        Assert.Single(Directory.GetFiles(_pc.BackupFolder, "*-PRE_UPDATE.smbackup"));
    }

    [Fact]
    public void A_failed_upgrade_undoes_the_restore()
    {
        var made = _pc.BackUp().Value;
        _pc.Execute("UPDATE school_profile SET name = 'Changed';");
        var reader = _pc.Reader(migrations: WithSecond("INSERT INTO missing VALUES (1);"));
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        var result = reader.Restore(opened, User);

        Assert.False(result.IsSuccess);
        Assert.Equal("Changed", _pc.Read<string>("SELECT name FROM school_profile;"));
        Assert.Equal(Scripts, _pc.Read<long>("SELECT max(version) FROM schema_version;"));
    }

    // A full disk, and a folder that cannot be written, such as on a USB stick that was pulled out.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_backup_that_cannot_be_written_is_recorded_and_leaves_no_file(bool full)
    {
        var folder = Path.Combine(_pc.Root, "usb");

        if (!full)
        {
            File.WriteAllText(folder, "not a folder");
        }

        var result = _pc.BackUp(folder, full ? _ => 0 : null);

        Assert.Equal(CouldNotSave, result.Error?.Message);
        Assert.Empty(Directory.Exists(folder) ? Directory.GetFiles(folder) : []);
        Assert.Equal("MANUAL|0|" + CouldNotSave, _pc.Read<string>("SELECT kind || '|' || succeeded || '|' || message FROM backup_log;"));
    }

    [Fact]
    public void A_damaged_key_copy_stops_the_backup()
    {
        File.AppendAllText(Path.Combine(_pc.KeysFolder, "recovery.json"), " ");

        Assert.Equal("The saved key is damaged. Enter the backup password or Recovery Key.", _pc.BackUp().Error?.Message);
        Assert.False(Directory.Exists(_pc.BackupFolder) && Directory.GetFiles(_pc.BackupFolder).Length > 0);
    }

    [Fact]
    public void The_backup_before_an_upgrade_is_real_and_holds_the_old_version()
    {
        using var connection = _pc.Database.Open();

        new MigrationRunner(WithSecond("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;"), "2.0.0")
            .Upgrade(connection, _pc.Writer().BeforeUpdate(_pc.BackupFolder));

        var file = Assert.Single(Directory.GetFiles(_pc.BackupFolder, "*-PRE_UPDATE.smbackup"));
        using var zip = ZipFile.OpenRead(file);
        using var about = System.Text.Json.JsonDocument.Parse(zip.GetEntry("about.json")!.Open());
        Assert.Equal(Scripts, about.RootElement.GetProperty("databaseVersion").GetInt32());
    }

    [Fact]
    public async Task Each_backup_action_checks_the_permission_first()
    {
        var store = new BackupStore(_pc.Database, _pc.Writer(), _pc.Reader());
        var admin = new CurrentUser(1, "System", Role.Admin);
        var clerk = admin with { Role = Role.AdmissionClerk };

        var refused = await new MakeBackupAction(store).RunAsync(clerk, _pc.BackupFolder);
        var copy = await new CopyBackupToUsbAction(store).RunAsync(clerk, _pc.BackupFolder);
        Assert.Equal(AppErrorKind.Permission, refused.Error?.Kind);
        Assert.Equal(AppErrorKind.Permission, copy.Error?.Kind);
        Assert.False(Directory.Exists(_pc.BackupFolder));

        var made = await new MakeBackupAction(store).RunAsync(admin, _pc.BackupFolder);
        var usb = await new CopyBackupToUsbAction(store).RunAsync(admin, _pc.BackupFolder);
        Assert.EndsWith("-USB.smbackup", usb.Value.Path, StringComparison.Ordinal);

        // Only the principal restores.
        var open = await new OpenBackupAction(store).RunAsync(admin, made.Value.Path, TestPc.Password);
        Assert.Equal(AppErrorKind.Permission, open.Error?.Kind);
        using var opened = (await new OpenBackupAction(store)
            .RunAsync(admin with { Role = Role.Principal }, made.Value.Path, TestPc.Password)).Value;
        var restore = await new RestoreBackupAction(store).RunAsync(admin, opened);
        Assert.Equal(AppErrorKind.Permission, restore.Error?.Kind);
        Assert.True((await new RestoreBackupAction(store).RunAsync(admin with { Role = Role.Principal }, opened)).IsSuccess);
    }

    // BUG-058: the caller is told apart from an ordinary failure, and nothing more is written.
    [Fact]
    public void A_restore_that_cannot_be_undone_says_that_the_app_must_close()
    {
        var made = _pc.BackUp().Value;
        var waits = 0;
        var reader = _pc.Reader(afterStep: BlockTheUndo, wait: _ => waits++);
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        var result = reader.Restore(opened, User);

        Assert.True(result.Error?.MustClose);
        Assert.Equal(4, waits);
        Assert.Equal(0, _pc.Read<long>("SELECT count(*) FROM backup_log WHERE succeeded = 0;"));
    }

    // BUG-058: a file that is let go after a moment does not close the app.
    [Fact]
    public void The_undo_is_tried_again_and_then_the_failure_is_an_ordinary_one()
    {
        var made = _pc.BackUp().Value;
        var reader = _pc.Reader(afterStep: BlockTheUndo, wait: _ => Unblock());
        using var opened = reader.Open(made.Path, TestPc.Password, User).Value;

        var result = reader.Restore(opened, User);

        Assert.False(result.IsSuccess);
        Assert.False(result.Error?.MustClose);
        Assert.Equal("The backup could not be restored. Your current data has not changed.", result.Error?.Message);
    }

    // BUG-058: the old database is back but the note remains, and staff have saved since.
    [Fact]
    public void Saves_beside_an_old_database_that_is_already_back_are_kept()
    {
        using var other = new TestPc("Hill School");
        var made = other.BackUp().Value;
        var after = Directory.CreateTempSubdirectory("already-back-").FullName;

        try
        {
            var reader = _pc.Reader(afterStep: step =>
            {
                if (step != RestoreStep.SwapStarted)
                {
                    return;
                }

                // The note is written and the old database is in place. Now something is saved: it
                // stays in the side file while the connection is open.
                using var connection = _pc.Database.Open();
                connection.Execute("UPDATE school_profile SET name = 'Saved since';");
                Copy(_pc.Root, after);
            });
            using var opened = reader.Open(made.Path, TestPc.Password, User).Value;
            Assert.True(reader.Restore(opened, User).IsSuccess);
            var files = new SchoolFiles(
                Path.Combine(after, "data", "school.db"), Path.Combine(after, "keys"), Path.Combine(after, "backups"));
            Assert.True(new FileInfo(files.DatabasePath + "-wal").Length > 0);

            new BackupReader(files, _pc.Protector, null, "1.0.0", new SystemClock()).UndoUnfinishedRestore();

            using var database = new DbConnectionFactory(files.DatabasePath, _pc.Key).Open();
            Assert.Equal("Saved since", database.ExecuteScalar<string>("SELECT name FROM school_profile;"));
        }
        finally
        {
            Directory.Delete(after, recursive: true);
        }
    }

    // BUG-060
    [Fact]
    public void Old_working_files_of_a_cut_off_backup_are_removed()
    {
        Directory.CreateDirectory(_pc.BackupFolder);
        var old = Path.Combine(_pc.BackupFolder, ".backup-old.db");
        var recent = Path.Combine(_pc.BackupFolder, ".backup-recent.db");
        File.WriteAllText(old, "x");
        File.WriteAllText(recent, "x");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-2));

        var made = _pc.BackUp().Value;

        Assert.Equal([recent, made.Path], Directory.GetFiles(_pc.BackupFolder).Order(StringComparer.Ordinal));
    }

    // Fails the restore at its last step, with something in the way of putting the old keys back.
    private void BlockTheUndo(RestoreStep step)
    {
        if (step != RestoreStep.Recorded)
        {
            return;
        }

        var password = Path.Combine(_pc.KeysFolder, "password.json");
        File.Delete(password);
        Directory.CreateDirectory(password);
        throw new IOException("Stopped here.");
    }

    private void Unblock()
    {
        var password = Path.Combine(_pc.KeysFolder, "password.json");

        if (Directory.Exists(password))
        {
            Directory.Delete(password);
        }
    }

    private static void Restore(BackupReader reader, string path, string secret)
    {
        using var opened = reader.Open(path, secret, User).Value;
        var result = reader.Restore(opened, User);
        Assert.Null(result.Error?.Message);
    }

    private static Migration[] WithSecond(string sql) => [.. MigrationRunner.Embedded(), new(MigrationRunner.Embedded().Count + 1, "9999_test.sql", sql)];

    private static string[] KeyTexts(TestPc pc) =>
        Directory.GetFiles(pc.KeysFolder).Order().Select(path => Path.GetFileName(path) + File.ReadAllText(path)).ToArray();

    internal static void Copy(string from, string to)
    {
        foreach (var folder in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, folder)));
        }

        // SQLite's shared-memory file holds locks on Windows and is made again anyway.
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith("-shm", StringComparison.Ordinal)))
        {
            File.Copy(file, Path.Combine(to, Path.GetRelativePath(from, file)), overwrite: true);
        }
    }

    // Each table's rows, in order.
    private static Dictionary<string, string[]> Tables(DbConnectionFactory database)
    {
        using var connection = database.Open();

        return connection.Query<string>("SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';")
            .ToDictionary(
                table => table,
                table => connection.Query($"SELECT * FROM \"{table}\" ORDER BY rowid;")
                    .Cast<IDictionary<string, object>>()
                    .Select(row => string.Join(",", row.Values))
                    .ToArray());
    }

    // The two logs may only have gained rows about what was done since.
    private static void AssertSameTables(Dictionary<string, string[]> expected, Dictionary<string, string[]> actual)
    {
        Assert.Equal(expected.Keys.Order(), actual.Keys.Order());

        foreach (var (table, rows) in expected)
        {
            Assert.Equal(rows, table is "audit_log" or "backup_log" ? actual[table].Take(rows.Length) : actual[table]);
        }
    }
}
