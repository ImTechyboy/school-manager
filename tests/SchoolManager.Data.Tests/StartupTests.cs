using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TEST-042, TEST-215, and the start-up checks on real data.</summary>
public sealed class StartupTests : IDisposable
{
    // The upgrade scripts the program has now.
    private static int Scripts => MigrationRunner.Embedded().Count;

    private readonly TestPc _pc = new("Sunrise School");

    public void Dispose() => _pc.Dispose();

    [Fact]
    public void A_healthy_start_is_ready()
    {
        var report = Start(_pc.Root);

        Assert.Equal((StartState.Ready, null, false, false), (report.State, report.Message, report.RestoreUndone, report.ClockLooksWrong));
        // Setup has not chosen a backup folder in this data.
        Assert.False(report.Backups!.SetUp);
    }

    // TEST-215: from the start of the swap, a cut-off restore is put back and told once.
    [Theory]
    [MemberData(nameof(SwapSteps))]
    public void A_cut_off_restore_is_put_back_at_the_next_start(RestoreStep step)
    {
        var after = CutOffAt(step);

        try
        {
            var first = Start(after);
            var second = Start(after);

            Assert.Equal((StartState.Ready, StartupCheck.Undone, true), (first.State, first.Message, first.RestoreUndone));
            Assert.Equal((StartState.Ready, false), (second.State, second.RestoreUndone));
            Assert.NotEqual(StartupCheck.Undone, second.Message);
            using var connection = Database(after).Open();
            Assert.Equal("Sunrise School", connection.ExecuteScalar<string>("SELECT name FROM school_profile;"));
        }
        finally
        {
            Directory.Delete(after, recursive: true);
        }
    }

    // TEST-215: a file that cannot be moved. Here a folder stands where a key file must go back.
    [Theory]
    [InlineData(RestoreStep.CurrentFilesMovedAside)]
    [InlineData(RestoreStep.KeysInPlace)]
    [InlineData(RestoreStep.Recorded)]
    public void If_the_old_data_cannot_be_put_back_it_is_not_opened(RestoreStep step)
    {
        var after = CutOffAt(step);

        try
        {
            var password = Path.Combine(after, "keys", "password.json");
            File.Delete(password);
            Directory.CreateDirectory(password);

            var report = Start(after);

            Assert.Equal(StartState.RestoreNotPutBack, report.State);
            Assert.StartsWith("The last restore did not finish, and your earlier data could not be put back yet.", report.Message, StringComparison.Ordinal);
            Assert.Null(report.Backups);
            Assert.True(File.Exists(password + ".before-restore"));
            Assert.True(File.Exists(Path.Combine(after, "data", "restore.json")));
        }
        finally
        {
            Directory.Delete(after, recursive: true);
        }
    }

    // TEST-215
    [Theory]
    [MemberData(nameof(SwapSteps))]
    public void With_another_copy_running_no_file_changes(RestoreStep step)
    {
        var after = CutOffAt(step);

        try
        {
            var before = Files(after);

            var report = Start(after, anotherCopy: true);

            Assert.Equal((StartState.AnotherCopyRunning, StartupCheck.AnotherCopy), (report.State, report.Message));
            Assert.Equal(before, Files(after));
        }
        finally
        {
            Directory.Delete(after, recursive: true);
        }
    }

    public static TheoryData<RestoreStep> SwapSteps() =>
        new(Enum.GetValues<RestoreStep>().Where(step => step >= RestoreStep.SwapStarted));

    // DEC-36: a cut-off restore may have moved both the data and the keys aside, which looks like a new PC.
    [Theory]
    [MemberData(nameof(SwapSteps))]
    public void The_app_puts_a_cut_off_restore_back_before_it_looks_for_data(RestoreStep step)
    {
        var after = CutOffAt(step);

        try
        {
            using var data = Pc(after);
            var report = new StartupCheck(data, new Tomorrow()).Run(() => false);

            Assert.Equal((StartState.Ready, true), (report.State, report.RestoreUndone));
            Assert.NotNull(report.Backups);
        }
        finally
        {
            Directory.Delete(after, recursive: true);
        }
    }

    // BUG-079: a saved key without any data is not a new PC.
    [Fact]
    public void A_PC_that_still_has_a_saved_key_is_not_new()
    {
        File.Delete(_pc.DatabasePath);
        File.Delete(Path.Combine(_pc.KeysFolder, "password.json"));
        Assert.NotEmpty(Directory.GetFiles(_pc.KeysFolder, "*.json"));

        using var data = Pc(_pc.Root);

        Assert.Equal(StartState.DataMissing, new StartupCheck(data, new Tomorrow()).Run(() => false).State);
    }

    // TEST-042
    [Fact]
    public void A_clock_earlier_than_the_last_receipt_is_warned_about()
    {
        _pc.Execute("DROP TRIGGER tr_receipt_fixed; UPDATE receipt SET created_at = '2099-01-01T00:00:00Z' WHERE id = 1;");

        var report = Start(_pc.Root);

        Assert.Equal((StartState.Ready, StartupCheck.ClockWrong, true), (report.State, report.Message, report.ClockLooksWrong));
    }

    [Fact]
    public void A_damaged_database_is_not_opened_for_editing()
    {
        var bytes = File.ReadAllBytes(_pc.DatabasePath);
        Array.Fill(bytes, (byte)7, 4096, bytes.Length - 4096);
        File.WriteAllBytes(_pc.DatabasePath, bytes);

        var report = Start(_pc.Root);

        Assert.Equal(StartState.DataDamaged, report.State);
        Assert.Equal("The data file looks damaged. Please restore a backup. The damaged file will be kept.", report.Message);
    }

    // TEST-223, BUG-071: only missing or damaged data may lead to a restore before login (DEC-36).
    [Fact]
    public void Missing_damaged_busy_and_read_only_data_are_told_apart()
    {
        var whole = File.ReadAllBytes(_pc.DatabasePath);

        File.Delete(_pc.DatabasePath);
        Assert.Equal(StartState.DataMissing, Start(_pc.Root).State);

        var broken = whole.ToArray();
        Array.Fill(broken, (byte)7, 4096, broken.Length - 4096);
        File.WriteAllBytes(_pc.DatabasePath, broken);
        Assert.Equal(StartState.DataDamaged, Start(_pc.Root).State);

        File.WriteAllBytes(_pc.DatabasePath, whole);
        StartReport busy;

        using (var other = _pc.Database.Open())
        {
            other.Execute("BEGIN IMMEDIATE;");
            busy = Start(_pc.Root);
        }

        Assert.Equal(StartState.DataProblem, busy.State);
        Assert.Equal(new DatabaseException(DatabaseProblem.Busy).Message, busy.Message);

        var file = new FileInfo(_pc.DatabasePath) { IsReadOnly = true };

        try
        {
            var readOnly = Start(_pc.Root);

            Assert.Equal(StartState.DataProblem, readOnly.State);
            Assert.Equal(new DatabaseException(DatabaseProblem.FolderReadOnly).Message, readOnly.Message);
        }
        finally
        {
            file.IsReadOnly = false;
        }
    }

    // BUG-072: the other ways the data can be missing or damaged (DEC-40).
    [Fact]
    public void A_missing_folder_and_an_impossible_file_are_told_apart_too()
    {
        var whole = File.ReadAllBytes(_pc.DatabasePath);

        foreach (var broken in new[] { [], whole[..10], whole[..^100] })
        {
            File.WriteAllBytes(_pc.DatabasePath, broken);
            Assert.Equal(StartState.DataDamaged, Start(_pc.Root).State);
        }

        Directory.Delete(Path.GetDirectoryName(_pc.DatabasePath)!, recursive: true);
        Assert.Equal(StartState.DataMissing, Start(_pc.Root).State);
    }

    // DEC-41, BUG-070: damage to the first page looks like a wrong key.
    [Fact]
    public void A_changed_byte_in_the_first_page_cannot_be_unlocked()
    {
        var bytes = File.ReadAllBytes(_pc.DatabasePath);
        bytes[3000] ^= 0xFF;
        File.WriteAllBytes(_pc.DatabasePath, bytes);

        var report = Start(_pc.Root);

        Assert.Equal(
            (StartState.DataNotUnlocked, "This data could not be unlocked."), (report.State, report.Message));
    }

    [Fact]
    public void The_app_starts_on_healthy_data_with_the_saved_key()
    {
        using var data = Pc(_pc.Root);
        var report = new StartupCheck(data, new Tomorrow()).Run(() => false);

        Assert.Equal(StartState.Ready, report.State);
        Assert.NotNull(report.Backups);
        Assert.True(data.Save(1, new UserChoices(Dark: true, SidebarFolded: true)).IsSuccess);
        Assert.Equal(new UserChoices(true, true), data.Read(1));
    }

    [Fact]
    public void Without_the_saved_key_the_data_cannot_be_unlocked()
    {
        foreach (var file in Directory.GetFiles(_pc.KeysFolder, "windows-*.json"))
        {
            File.Delete(file);
        }

        using var data = Pc(_pc.Root);
        var report = new StartupCheck(data, new Tomorrow()).Run(() => false);

        Assert.Equal(StartState.DataNotUnlocked, report.State);
        Assert.Equal("The saved key was not found. Enter the backup password or Recovery Key.", report.Message);
    }

    [Fact]
    public void A_PC_without_any_data_is_new_and_nothing_is_made_on_it()
    {
        var empty = Directory.CreateTempSubdirectory("start-new-").FullName;

        try
        {
            using var data = Pc(empty);
            var report = new StartupCheck(data, new Tomorrow()).Run(() => false);

            Assert.Equal((StartState.Ready, null, null), (report.State, report.Message, report.Backups));
            Assert.Empty(Directory.GetFileSystemEntries(empty));
        }
        finally
        {
            Directory.Delete(empty, recursive: true);
        }
    }

    [Fact]
    public void Data_that_is_gone_after_setup_is_missing_not_new()
    {
        File.Delete(_pc.DatabasePath);

        using var data = Pc(_pc.Root);

        Assert.Equal(StartState.DataMissing, new StartupCheck(data, new Tomorrow()).Run(() => false).State);
    }

    // ARCHITECTURE.md section 11: an update replaces the program, and the first start does the rest.
    [Fact]
    public void The_first_start_after_an_update_backs_up_and_then_upgrades()
    {
        StartState state;

        using (var data = Updated("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;"))
        {
            state = new StartupCheck(data, new SystemClock()).Run(() => false).State;
            new StartupCheck(data, new SystemClock()).Run(() => false);
        }

        Assert.Equal((StartState.Ready, Scripts + 1), (state, Version()));
        var made = Assert.Single(Directory.GetFiles(_pc.BackupFolder, "*-PRE_UPDATE.smbackup"));
        using var opened = _pc.Reader().Open(made, TestPc.Password, CurrentUser.System).Value;
        Assert.Equal("Sunrise School", opened.Contents.SchoolName);

        // An older app over this newer data changes nothing.
        using var older = Pc(_pc.Root);
        var report = new StartupCheck(older, new SystemClock()).Run(() => false);
        Assert.Equal(
            (StartState.DataProblem, "This data was saved by a newer version. Please update the app.", false),
            (report.State, report.Message, report.MayOfferRestore));
        Assert.Equal(Scripts + 1, Version());
    }

    [Theory]
    [InlineData("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT; INSERT INTO missing VALUES (1);")]
    [InlineData("CREATE TABLE extra (id INTEGER PRIMARY KEY, school INTEGER REFERENCES school_profile (id)) STRICT; INSERT INTO extra VALUES (1, 99);")]
    public void An_upgrade_that_fails_leaves_the_data_as_it_was(string sql)
    {
        using var data = Updated(sql);

        var report = new StartupCheck(data, new SystemClock()).Run(() => false);

        Assert.Equal((StartState.DataProblem, false), (report.State, report.MayOfferRestore));
        Assert.StartsWith("Your data could not be updated for this version. Nothing in it was changed.", report.Message, StringComparison.Ordinal);
        Assert.Equal(Scripts, Version());
        Assert.Equal(StartState.Ready, Start(_pc.Root).State);
    }

    [Fact]
    public void Without_its_backup_the_data_is_not_upgraded()
    {
        // A file stands where the backup folder must be.
        if (Directory.Exists(_pc.BackupFolder))
        {
            Directory.Delete(_pc.BackupFolder, recursive: true);
        }

        File.WriteAllText(_pc.BackupFolder, "");
        using var data = Updated("CREATE TABLE extra (id INTEGER PRIMARY KEY) STRICT;");

        var report = new StartupCheck(data, new SystemClock()).Run(() => false);

        Assert.Equal(StartState.DataProblem, report.State);
        Assert.NotNull(report.Message);
        Assert.Equal(Scripts, Version());
    }

    private PcData Updated(string sql) => new(
        new SchoolFiles(_pc.DatabasePath, _pc.KeysFolder, _pc.BackupFolder), _pc.Protector, "2.0.0", new SystemClock())
    {
        Migrations = [.. MigrationRunner.Embedded(), new(MigrationRunner.Embedded().Count + 1, "9999_test.sql", sql)],
    };

    private int Version()
    {
        using var connection = _pc.Database.Open();
        return connection.ExecuteScalar<int>("SELECT max(version) FROM schema_version;");
    }

    private PcData Pc(string root) => new(
        new SchoolFiles(Path.Combine(root, "data", "school.db"), Path.Combine(root, "keys"), Path.Combine(root, "backups")),
        _pc.Protector,
        "1.0.0",
        new SystemClock());

    [Fact]
    public async Task The_full_check_runs_once_a_week()
    {
        var clock = new SystemClock();
        var data = Data(_pc.Root);
        var check = new StartupCheck(data, clock);

        Assert.True((await check.RunWeeklyCheckAsync()).Value);
        Assert.False((await check.RunWeeklyCheckAsync()).Value);
        Assert.False(data.FullCheckIfDue(clock.UtcNow.AddDays(6)).Value);
        Assert.True(data.FullCheckIfDue(clock.UtcNow.AddDays(8)).Value);
        // The clock was moved back.
        Assert.True(data.FullCheckIfDue(clock.UtcNow.AddDays(-2)).Value);
    }

    // The acceptance criterion: closed for 3 days, one backup at the next start.
    [Fact]
    public void Three_days_closed_makes_one_backup_at_the_next_start()
    {
        _pc.Execute($"UPDATE app_setting SET value = '{_pc.BackupFolder}' WHERE key = 'backup.folder';");
        _pc.Execute("INSERT INTO backup_log (kind, file_path, succeeded, at, user_id) VALUES "
            + $"('DAILY', 'x', 1, '{DateTime.UtcNow.AddDays(-3):yyyy-MM-ddTHH:mm:ssZ}', 1);");
        var schedule = new BackupSchedule(
            new BackupStore(_pc.Database, _pc.Writer(), _pc.Reader()), Data(_pc.Root), new SystemClock());
        Assert.True(Start(_pc.Root).Backups!.Old);

        Assert.NotNull(schedule.RunIfDue(BackupMoment.Start).Value);
        Assert.Null(schedule.RunIfDue(BackupMoment.Start).Value);

        Assert.Single(Directory.GetFiles(_pc.BackupFolder, "*-DAILY.smbackup"));
        var status = Start(_pc.Root).Backups!;
        Assert.Equal((true, false, false), (status.SetUp, status.Old, status.Failed));
    }

    // The PC's folders as they are at one step of restoring another school's backup.
    private string CutOffAt(RestoreStep step)
    {
        using var other = new TestPc("Hill School");
        var made = other.BackUp().Value;
        var after = Directory.CreateTempSubdirectory("start-test-").FullName;
        var reader = _pc.Reader(afterStep: at =>
        {
            if (at == step)
            {
                BackupTests.Copy(_pc.Root, after);
            }
        });
        using var opened = reader.Open(made.Path, TestPc.Password, CurrentUser.System).Value;
        Assert.True(reader.Restore(opened, CurrentUser.System).IsSuccess);
        return after;
    }

    private DbConnectionFactory Database(string root) => new(Path.Combine(root, "data", "school.db"), _pc.Key);

    private DailyData Data(string root)
    {
        var files = new SchoolFiles(
            Path.Combine(root, "data", "school.db"), Path.Combine(root, "keys"), Path.Combine(root, "backups"));
        var reader = new BackupReader(files, _pc.Protector, _pc.Key, "1.0.0", new SystemClock());

        return new DailyData(Database(root), reader, new SystemClock());
    }

    private StartReport Start(string root, bool anotherCopy = false) =>
        new StartupCheck(Data(root), new Tomorrow()).Run(() => anotherCopy);

    // The filled test data is dated 9 in the morning, which may be later than now.
    private sealed class Tomorrow : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow.AddDays(1);

        public DateOnly Today => DateOnly.FromDateTime(UtcNow.ToLocalTime().DateTime);
    }

    private static string[] Files(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => path + " " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))
            .ToArray();
}
