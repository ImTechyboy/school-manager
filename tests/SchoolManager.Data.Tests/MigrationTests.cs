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

    // The scripts the app has now. A test of a later upgrade adds one more.
    private static long Last => MigrationRunner.Embedded().Count;

    private static Migration Second(string sql) => new(MigrationRunner.Embedded().Count + 1, "9999_test.sql", sql);

    public void Dispose() => _database.Dispose();

    // TEST-030
    [Fact]
    public void A_new_database_has_every_part()
    {
        using var connection = Create();

        Assert.Equal(74, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%';"));
        Assert.Equal(2, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'view';"));
        // The indexes SQLite makes by itself have no SQL text.
        Assert.Equal(96, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND sql IS NOT NULL;"));
        Assert.Equal(35, Count(connection, "SELECT count(*) FROM sqlite_master WHERE type = 'trigger';"));
        Assert.Equal("ok", connection.ExecuteScalar<string>("PRAGMA integrity_check;"));
        Assert.Empty(connection.Query("PRAGMA foreign_key_check;"));
    }

    [Fact]
    public void The_built_in_script_is_the_approved_one_unchanged()
    {
        var script = MigrationRunner.Embedded()[0];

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

        var rows = connection.Query<(long, string, string, string)>(
            "SELECT version, name, app_version, applied_at FROM schema_version ORDER BY version;").ToList();
        Assert.Equal(
            [(1L, "0001_initial.sql", AppVersion, "2026-12-25T09:00:05Z"), (2L, "0002_staff_leave_by.sql", AppVersion, "2026-12-25T09:00:05Z"),
             (3L, "0003_t52_link.sql", AppVersion, "2026-12-25T09:00:05Z"), (4L, "0004_certificate_look.sql", AppVersion, "2026-12-25T09:00:05Z"),
             (5L, "0005_first_punch_cutoff.sql", AppVersion, "2026-12-25T09:00:05Z"),
             (6L, "0006_t52_job.sql", AppVersion, "2026-12-25T09:00:05Z"), (7L, "0007_houses.sql", AppVersion, "2026-12-25T09:00:05Z"),
             (8L, "0008_staff_today_order.sql", AppVersion, "2026-12-25T09:00:05Z"), (9L, "0009_id_card_look.sql", AppVersion, "2026-12-25T09:00:05Z")],
            rows);
        Assert.All(connection.Query<string>("SELECT script_sha256 FROM schema_version;"), sha => Assert.Equal(64, sha.Length));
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
                "attendance.first_punch_cutoff_minutes=", "attendance.first_valid_date=2020-01-01", "backup.daily_time=13:00", "backup.folder=", "backup.keep_daily=14", "backup.keep_monthly=12",
                "backup.usb_reminder_days=7", "calendar.weekly_off_days=7", "certificates.design=STANDARD",
                "certificates.letterhead_bottom_mm=25", "certificates.letterhead_id=", "certificates.letterhead_top_mm=40", "exam.pass_percent=33",
                "fees.accountant_limit_paise=0", "fees.bounce_charge_paise=0", "fees.fine_amount_paise=0",
                "fees.fine_grace_days=0", "fees.fine_max_paise=0", "fees.fine_type=NONE",
                "fees.mid_year_joiner=FROM_JOINING_MONTH", "fees.sibling_leaves=KEEP_TO_YEAR_END", "fees.split_mode=A",
                "fees.split_others_percent=10", "fees.start_date=", "home.staff_today_order=PROBLEMS_FIRST", "idcards.colour=1", "idcards.style=BAND", "idcards.use_houses=OFF",
                "print.receipt_hindi=OFF", "security.attendance_edit_days=7",
                "security.auto_lock_minutes=10", "security.teacher_logins=OFF", "staff.leave_by=PRINCIPAL",
            ],
            Names(connection, "SELECT key || '=' || value FROM app_setting ORDER BY key;"));
    }

    // BUG-266, SCHEMA.md section 12, point 6: a school made by the version before has data, and must have
    // every setting after the update. A setting that is missing stops the program that reads it.
    [Fact]
    public void A_school_from_the_version_before_gets_every_setting_and_keeps_its_own()
    {
        using var connection = _database.Factory.OpenOrCreate();
        new MigrationRunner([MigrationRunner.Embedded()[0]], AppVersion).Upgrade(connection, _ => { });
        connection.Execute("DELETE FROM app_setting WHERE key = 'staff.leave_by' OR key LIKE 'certificates.%';");
        connection.Execute("UPDATE app_setting SET value = 'B' WHERE key = 'fees.split_mode';");
        connection.Execute(
            "INSERT INTO staff (staff_no, full_name, designation, joined_on, created_at, created_by) VALUES ('S0001', 'Sunita Verma', 'Teacher', '2020-04-01', '2026-12-01T00:00:00Z', 1);");
        // TASK-087: every student already saved gets the full address cut at a word end, in SQL, and is marked to check.
        string[] addresses =
        [
            "12 Station Road", "House 214, Gandhi Nagar, Near Water Tank, Jaipur", "1234567890123456789012345678 Road", new string('A', 40), "",
            "मकान नंबर 12 गांधी नगर जयपुर राजस्थान भारत", "Exactly twenty-eight chars!!!!",
        ];

        for (var i = 0; i < addresses.Length; i++)
        {
            connection.Execute(
                "INSERT INTO student (admission_no, full_name, search_text, date_of_birth, gender, address, admission_date, created_at, created_by) VALUES (@no, 'Asha', 'asha', '2016-02-29', 'FEMALE', @address, '2026-04-01', '2026-12-01T00:00:00Z', 1);",
                new { no = $"A{i}", address = addresses[i] });
        }

        var backedUp = 0L;

        new MigrationRunner(AppVersion).Upgrade(connection, open => backedUp = Count(open, "SELECT count(*) FROM app_setting WHERE key = 'staff.leave_by';"));

        foreach (var (address, card, check, byHand) in connection.Query<(string, string, long, long)>("SELECT address, id_card_address, id_card_address_check, id_card_address_by_hand FROM student;"))
        {
            Assert.Equal(SchoolManager.Application.Students.IdCardAddress.Cut(address), card);
            Assert.InRange(SchoolManager.Application.Students.IdCardAddress.Length(card), 0, SchoolManager.Application.Students.IdCardAddress.Longest);
            Assert.Equal((1L, 0L), (check, byHand));
        }

        Assert.Equal("House 214, Gandhi Nagar,", connection.ExecuteScalar<string>("SELECT id_card_address FROM student WHERE admission_no = 'A1';"));
        Assert.Equal("1234567890123456789012345678", connection.ExecuteScalar<string>("SELECT id_card_address FROM student WHERE admission_no = 'A2';"));

        Assert.Equal(0, backedUp);
        var kept = connection.Query<(string, string)>("SELECT key, value FROM app_setting;").ToDictionary(row => row.Item1, row => row.Item2);

        foreach (var setting in SchoolManager.Application.Common.Settings.All)
        {
            Assert.True(kept.ContainsKey(setting.Key) || setting.Key == "print.receipt_layout", $"{setting.Key} is missing after the update");
        }

        Assert.Equal("PRINCIPAL", kept["staff.leave_by"]);
        Assert.Equal(("STANDARD", "", "40", "25"), (kept["certificates.design"], kept["certificates.letterhead_id"], kept["certificates.letterhead_top_mm"], kept["certificates.letterhead_bottom_mm"]));
        Assert.Equal("B", kept["fees.split_mode"]);
        Assert.Equal(1, Count(connection, "SELECT count(*) FROM staff;"));
    }

    [Fact]
    public void Starting_again_changes_nothing()
    {
        Create().Dispose();
        using var connection = _database.Factory.Open();

        new MigrationRunner("2.0.0").Upgrade(connection, _ => Assert.Fail("Nothing changes, so no backup."));

        Assert.Equal(Last, Count(connection, "SELECT count(*) FROM schema_version;"));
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

        Assert.Equal(Last, versionsAtBackup);
        Assert.Equal(Last + 1, Count(connection, "SELECT max(version) FROM schema_version;"));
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
        Assert.Equal(Last, Count(connection, "SELECT count(*) FROM schema_version;"));
    }

    [Fact]
    public void A_database_from_a_newer_version_is_refused_and_not_changed()
    {
        using var connection = Create();
        Runner(Second("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;")).Upgrade(connection, _ => { });

        var error = Assert.Throws<NewerDatabaseException>(() =>
            new MigrationRunner(AppVersion).Upgrade(connection, _ => Assert.Fail("Nothing changes, so no backup.")));

        Assert.Equal("This data was saved by a newer version. Please update the app.", error.Message);
        Assert.Equal(Last + 1, Count(connection, "SELECT count(*) FROM schema_version;"));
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

    // TEST-207: the two linked tables are rebuilt as SCHEMA.md section 12, step 8 says (DEC-31).
    [Fact]
    public void Linked_tables_can_be_rebuilt_without_losing_anything()
    {
        using var connection = Create();
        TriggerTests.Fill(connection);
        var parts = Schema(connection);
        var rows = Rows(connection);

        Runner(Second(Rebuild(connection))).Upgrade(connection, _ => { });

        Assert.Equal(Last + 1, Count(connection, "SELECT max(version) FROM schema_version;"));
        Assert.Equal(parts, Schema(connection));
        Assert.Equal(rows, Rows(connection));
        Assert.Empty(connection.Query("PRAGMA foreign_key_check;"));
        Assert.Equal(1, Count(connection, "PRAGMA foreign_keys;"));
        // The links are really checked again.
        Assert.Throws<SqliteException>(() => connection.Execute("DELETE FROM fee_head WHERE id = 2;"));
    }

    // TEST-207
    [Theory]
    [InlineData("UPDATE charge SET fee_head_id = 999 WHERE id = 1;")]
    [InlineData("INSERT INTO missing VALUES (1);")]
    public void A_rebuild_that_goes_wrong_changes_nothing(string mistake)
    {
        using var connection = Create();
        TriggerTests.Fill(connection);
        var parts = Schema(connection);
        var rows = Rows(connection);

        Assert.ThrowsAny<Exception>(() => Runner(Second(Rebuild(connection) + mistake)).Upgrade(connection, _ => { }));

        Assert.Equal(Last, Count(connection, "SELECT max(version) FROM schema_version;"));
        Assert.Equal(parts, Schema(connection));
        Assert.Equal(rows, Rows(connection));
        Assert.Equal(1, Count(connection, "PRAGMA foreign_keys;"));
    }

    // Views and triggers go first. Then each table is made under a new name, filled, and renamed.
    private static string Rebuild(SqliteConnection connection)
    {
        var others = connection.Query<(string Type, string Name, string Sql)>(
            "SELECT type, name, sql FROM sqlite_master WHERE type IN ('view', 'trigger') ORDER BY type DESC, rowid;").ToArray();
        var script = new System.Text.StringBuilder();

        foreach (var (type, name, _) in others)
        {
            script.AppendLine($"DROP {type} {name};");
        }

        foreach (var table in new[] { "fee_head", "charge" })
        {
            var create = connection.ExecuteScalar<string>("SELECT sql FROM sqlite_master WHERE name = @table;", new { table })!;
            // Calculated columns cannot be copied.
            var columns = string.Join(", ", connection.Query<string>(
                "SELECT name FROM pragma_table_xinfo(@table) WHERE hidden = 0;", new { table }));

            script.AppendLine(create.Replace($"CREATE TABLE {table}", $"CREATE TABLE {table}_new", StringComparison.Ordinal) + ";");
            script.AppendLine($"INSERT INTO {table}_new ({columns}) SELECT {columns} FROM {table};");
            script.AppendLine($"DROP TABLE {table};");
            script.AppendLine($"ALTER TABLE {table}_new RENAME TO {table};");

            foreach (var index in connection.Query<string>(
                "SELECT sql FROM sqlite_master WHERE type = 'index' AND tbl_name = @table AND sql IS NOT NULL;", new { table }))
            {
                script.AppendLine(index + ";");
            }
        }

        // Views before triggers, as some triggers read a view.
        foreach (var (_, _, sql) in others)
        {
            script.AppendLine(sql + ";");
        }

        return script.ToString();
    }

    // Every table, index, view and trigger, and every link. A rename puts quotes round the table's name.
    private static string[] Schema(SqliteConnection connection) =>
    [
        .. Names(connection, "SELECT type || ' ' || name || ' ' || replace(ifnull(sql, ''), '\"', '') FROM sqlite_master ORDER BY type, name;"),
        .. Names(connection, "SELECT m.name || ' ' || l.\"from\" || ' ' || l.\"table\" || ' ' || l.on_delete FROM sqlite_master m, pragma_foreign_key_list(m.name) l WHERE m.type = 'table' ORDER BY 1;"),
    ];

    private static string[] Rows(SqliteConnection connection) =>
        new[] { "fee_head", "charge", "charge_adjustment", "receipt_line" }
            .SelectMany(table => connection.Query($"SELECT * FROM {table} ORDER BY id;")
                .Cast<IDictionary<string, object>>()
                .Select(row => table + ":" + string.Join(",", row.Values)))
            .ToArray();

    [Theory]
    [InlineData(2)]
    [InlineData(0)]
    public void Scripts_must_be_numbered_in_order(int version) =>
        Assert.Throws<ArgumentException>(() => new MigrationRunner([new Migration(version, "x.sql", "")], AppVersion));

    // BUG-049: the starting values of SCHEMA.md section 11 (DEC-30) that no test reads yet.
    [Fact]
    public void A_new_database_has_the_approved_starting_values()
    {
        using var connection = Create();

        Assert.Equal(
            [
                "Previous dues PREVIOUS_DUES 0", "Tuition REGULAR 1", "Transport TRANSPORT 1", "Exam REGULAR 1",
                "Computer REGULAR 1", "Late fine LATE_FINE 0", "Bounce charge BOUNCE_CHARGE 0",
            ],
            Names(connection, "SELECT name || ' ' || kind || ' ' || sibling_discount_applies FROM fee_head ORDER BY priority;"));
        Assert.Equal(
            [
                "Basic EARNING FIXED 1 1", "HRA EARNING FIXED 1 0", "Other allowance EARNING FIXED 1 0",
                "PF DEDUCTION PERCENT_OF_BASIC 0 0", "ESI DEDUCTION PERCENT_OF_BASIC 0 0",
                "Professional tax DEDUCTION FIXED 0 0",
            ],
            Names(connection, "SELECT name || ' ' || kind || ' ' || calculation || ' ' || reduces_with_absence || ' ' || is_basic FROM salary_component ORDER BY sort_order;"));
        Assert.Equal(
            ["08:00 14:00 not saved", "08:00 14:00 not saved", "08:00 14:00 not saved"],
            Names(connection, "SELECT start_time || ' ' || end_time || ' ' || ifnull(updated_at, 'not saved') FROM shift_group;"));
        Assert.Equal("Standard", connection.ExecuteScalar<string>("SELECT name FROM grade_scale;"));
    }

    [Fact]
    public void The_fingerprint_is_the_same_for_windows_and_linux_line_endings()
    {
        string Fingerprint(string sql)
        {
            using var database = new TestDatabase();
            using var connection = database.Factory.OpenOrCreate();
            Runner(Second(sql)).Upgrade(connection, _ => { });
            return connection.ExecuteScalar<string>($"SELECT script_sha256 FROM schema_version WHERE version = {Last + 1};")!;
        }

        const string Unix = "CREATE TABLE extra (\n  id INTEGER PRIMARY KEY\n) STRICT;\n";

        Assert.Equal(
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Unix))),
            Fingerprint(Unix));
        Assert.Equal(Fingerprint(Unix), Fingerprint(Unix.Replace("\n", "\r\n", StringComparison.Ordinal)));
    }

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
        Assert.Equal(Last, Count(connection, "SELECT max(version) FROM schema_version;"));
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
