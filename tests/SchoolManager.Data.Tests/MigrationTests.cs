using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>A new locked database in its own folder, removed afterwards.</summary>
internal sealed class TestDatabase : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("upgrade-test-").FullName;
    private readonly DataKey _key = DataKey.Create();

    public DbConnectionFactory Factory => new(Path.Combine(_folder, "school.db"), _key);

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }
}

public sealed class MigrationTests : IDisposable
{
    private const string AppVersion = "1.0.0";

    private readonly TestDatabase _database = new();

    private static Migration Second(string sql) => new(2, "0002_test.sql", sql);

    public void Dispose() => _database.Dispose();

    // TEST-030
    [Fact]
    public void A_new_database_has_every_part()
    {
        using var connection = Create();

        Assert.Equal(73, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';"));
        Assert.Equal(2, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'view';"));
        // The indexes SQLite makes by itself have no SQL text.
        Assert.Equal(94, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND sql IS NOT NULL;"));
        Assert.Equal(35, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'trigger';"));
        Assert.Equal("ok", connection.ExecuteScalar<string>("PRAGMA integrity_check;"));
        Assert.Empty(connection.Query("PRAGMA foreign_key_check;"));
    }

    [Fact]
    public void The_built_in_script_is_the_approved_one_unchanged()
    {
        var script = Assert.Single(MigrationRunner.Embedded());

        using var stream = typeof(MigrationTests).Assembly.GetManifestResourceStream("0001_initial.sql")!;
        using var reader = new StreamReader(stream);

        Assert.Equal((1, "0001_initial.sql"), (script.Version, script.Name));
        Assert.Equal(reader.ReadToEnd(), script.Sql);
    }

    [Fact]
    public void A_new_database_records_its_version_without_a_backup()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 25, 14, 30, 5, TimeSpan.FromHours(5.5)));
        using var connection = _database.Factory.OpenOrCreate();

        new MigrationRunner(AppVersion, clock).Upgrade(connection, _ => Assert.Fail("There is nothing to back up."));

        var row = Assert.Single(connection.Query<(long, string, string, string)>(
            "SELECT version, name, app_version, applied_at FROM schema_version;"));
        Assert.Equal((1L, "0001_initial.sql", AppVersion, "2026-12-25T09:00:05Z"), row);
        Assert.Equal(64, connection.ExecuteScalar<string>("SELECT script_sha256 FROM schema_version;")!.Length);
    }

    [Fact]
    public void A_new_database_has_the_first_run_rows()
    {
        using var connection = Create();

        Assert.Equal(
            "1|system|System|SYSTEM|",
            connection.ExecuteScalar<string>(
                "SELECT id || '|' || username || '|' || display_name || '|' || role || '|' || ifnull(password_hash, '') FROM app_user;"));
        Assert.Equal(
            ["Nursery", "LKG", "UKG", .. Enumerable.Range(1, 12).Select(number => $"Class {number}")],
            Names(connection, "SELECT name FROM class_level ORDER BY sort_order;"));
        Assert.Equal(["Science", "Commerce", "Arts"], Names(connection, "SELECT name FROM stream ORDER BY id;"));
        Assert.Equal(
            ["Previous dues", "Tuition", "Transport", "Exam", "Computer", "Late fine", "Bounce charge"],
            Names(connection, "SELECT name FROM fee_head ORDER BY priority;"));
        Assert.Equal(
            ["A1 9100", "A2 8100", "B1 7100", "B2 6100", "C1 5100", "C2 4100", "D 3300", "E 0"],
            Names(connection, "SELECT grade || ' ' || min_percent_x100 FROM grade_band ORDER BY min_percent_x100 DESC;"));
        Assert.Equal(1, Count(connection, "SELECT count(*) FROM grade_scale;"));
        Assert.Equal(["Teachers", "Office", "Drivers"], Names(connection, "SELECT name FROM shift_group ORDER BY id;"));
        Assert.Equal(
            ["Basic", "HRA", "Other allowance", "PF", "ESI", "Professional tax"],
            Names(connection, "SELECT name FROM salary_component ORDER BY sort_order;"));
        Assert.Equal(
            ["Electricity", "Repairs", "Stationery", "Fuel", "Other"],
            Names(connection, "SELECT name FROM expense_category ORDER BY id;"));
    }

    [Fact]
    public void A_new_database_has_every_setting_with_its_default()
    {
        using var connection = Create();

        Assert.Equal(
            [
                "backup.daily_time=13:00", "backup.folder=", "backup.keep_daily=14", "backup.keep_monthly=12",
                "backup.usb_reminder_days=7", "calendar.weekly_off_days=7", "exam.pass_percent=33",
                "fees.accountant_limit_paise=0", "fees.bounce_charge_paise=0", "fees.fine_amount_paise=0",
                "fees.fine_grace_days=0", "fees.fine_max_paise=0", "fees.fine_type=NONE",
                "fees.mid_year_joiner=FROM_JOINING_MONTH", "fees.sibling_leaves=KEEP_TO_YEAR_END", "fees.split_mode=A",
                "fees.split_others_percent=10", "fees.start_date=", "print.receipt_hindi=OFF", "security.attendance_edit_days=7",
                "security.auto_lock_minutes=10", "security.teacher_logins=OFF",
            ],
            Names(connection, "SELECT key || '=' || value FROM app_setting ORDER BY key;"));
    }

    [Fact]
    public void Starting_again_changes_nothing()
    {
        Create().Dispose();
        using var connection = _database.Factory.Open();

        new MigrationRunner("2.0.0").Upgrade(connection, _ => Assert.Fail("Nothing changes, so no backup."));

        Assert.Equal(1, Count(connection, "SELECT count(*) FROM schema_version;"));
        Assert.Equal(15, Count(connection, "SELECT count(*) FROM class_level;"));
    }

    // SCHEMA.md section 12, point 6: start from a filled database of the previous version.
    [Fact]
    public void An_upgrade_backs_up_first_and_keeps_the_data()
    {
        using var connection = Create();
        connection.Execute("UPDATE app_setting SET value = 'B' WHERE key = 'fees.split_mode';");
        var versionsAtBackup = 0L;

        Runner(Second("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;")).Upgrade(
            connection,
            open => versionsAtBackup = Count(open, "SELECT count(*) FROM schema_version;"));

        Assert.Equal(1, versionsAtBackup);
        Assert.Equal(2, Count(connection, "SELECT max(version) FROM schema_version;"));
        Assert.Equal("B", connection.ExecuteScalar<string>("SELECT value FROM app_setting WHERE key = 'fees.split_mode';"));
        Assert.Equal(15, Count(connection, "SELECT count(*) FROM class_level;"));
    }

    [Fact]
    public void A_failed_backup_stops_the_upgrade()
    {
        using var connection = Create();

        Assert.Throws<IOException>(() => Runner(Second("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;"))
            .Upgrade(connection, _ => throw new IOException("No room.")));

        AssertStillOnVersionOne(connection);
    }

    // TEST-032
    [Fact]
    public void A_script_that_fails_halfway_leaves_version_one_working()
    {
        Create().Dispose();

        using (var connection = _database.Factory.Open())
        {
            Assert.Throws<SqliteException>(() => Runner(Second(
                "CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT; DELETE FROM stream; INSERT INTO missing VALUES (1);"))
                .Upgrade(connection, _ => { }));
        }

        using var reopened = _database.Factory.Open();
        new MigrationRunner(AppVersion).Upgrade(reopened, _ => Assert.Fail("Nothing changes, so no backup."));
        AssertStillOnVersionOne(reopened);
    }

    [Fact]
    public void A_broken_link_between_rows_undoes_the_upgrade()
    {
        using var connection = Create();

        // The pragma puts off the check until the end, as a script that rebuilds a table might.
        var error = Assert.Throws<InvalidOperationException>(() => Runner(Second(
            "PRAGMA defer_foreign_keys = ON; CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT; "
            + "UPDATE stream SET created_by = 999;"))
            .Upgrade(connection, _ => { }));

        Assert.Contains("foreign key", error.Message, StringComparison.Ordinal);
        AssertStillOnVersionOne(connection);
    }

    [Fact]
    public void A_first_run_that_fails_leaves_an_empty_database_that_can_be_made_again()
    {
        using var connection = _database.Factory.OpenOrCreate();

        Assert.Throws<SqliteException>(() => Runner(Second("INSERT INTO missing VALUES (1);")).Upgrade(connection, _ => { }));

        Assert.Equal(0, Count(connection, "SELECT count(*) FROM sqlite_master;"));
        new MigrationRunner(AppVersion).Upgrade(connection, _ => { });
        Assert.Equal(1, Count(connection, "SELECT count(*) FROM schema_version;"));
    }

    [Fact]
    public void A_database_from_a_newer_version_is_refused_and_not_changed()
    {
        using var connection = Create();
        Runner(Second("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;")).Upgrade(connection, _ => { });

        var error = Assert.Throws<NewerDatabaseException>(() =>
            new MigrationRunner(AppVersion).Upgrade(connection, _ => Assert.Fail("Nothing changes, so no backup.")));

        Assert.Equal("This data was saved by a newer version. Please update the app.", error.Message);
        Assert.Equal(2, Count(connection, "SELECT count(*) FROM schema_version;"));
    }

    [Fact]
    public void A_locked_database_of_something_else_is_not_touched()
    {
        using var connection = _database.Factory.OpenOrCreate();
        connection.Execute("CREATE TABLE note (name TEXT);");

        var error = Assert.Throws<DatabaseException>(() => new MigrationRunner(AppVersion).Upgrade(connection, _ => { }));

        Assert.Equal(DatabaseProblem.NotADatabase, error.Problem);
        Assert.Equal(1, Count(connection, "SELECT count(*) FROM sqlite_master;"));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void Scripts_must_be_numbered_in_order(int version) =>
        Assert.Throws<ArgumentException>(() => new MigrationRunner([new Migration(version, "x.sql", "")], AppVersion));

    private SqliteConnection Create()
    {
        var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner(AppVersion).Upgrade(connection, _ => { });
        return connection;
    }

    private static MigrationRunner Runner(Migration second) =>
        new([.. MigrationRunner.Embedded(), second], AppVersion);

    private static void AssertStillOnVersionOne(SqliteConnection connection)
    {
        Assert.Equal(1, Count(connection, "SELECT max(version) FROM schema_version;"));
        Assert.Equal(0, Count(connection, "SELECT count(*) FROM sqlite_master WHERE name = 'extra';"));
        Assert.Equal(3, Count(connection, "SELECT count(*) FROM stream;"));
    }

    private static long Count(SqliteConnection connection, string sql) => connection.ExecuteScalar<long>(sql);

    private static string[] Names(SqliteConnection connection, string sql) => connection.Query<string>(sql).ToArray();

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
