using Dapper;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Security;
using SchoolManager.Data.Backup;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Repositories;
using Xunit;

namespace SchoolManager.Data.Tests;

/// <summary>TASK-047: the rules behind the Backup page, and the automatic part of TEST-125, TEST-217 and TEST-219.</summary>
public sealed class BackupPageTests : IDisposable
{
    private const string NotAllowed = "You are not allowed to do this.";

    private readonly LoginSchool _school = new();
    private readonly string _newPc = Directory.CreateTempSubdirectory("new-pc-").FullName;

    // As TestSchool makes them: System is 1, then the principal and the admin.
    private readonly CurrentUser _principal = new(2, "Test principal", Role.Principal);
    private readonly CurrentUser _admin = new(3, "Test admin", Role.Admin);

    public void Dispose()
    {
        _school.Dispose();
        Directory.Delete(_newPc, recursive: true);
    }

    private PcData Pc(string? root = null) => new(Files(root ?? _school.Root), _school.Protector, "1.0.0", _school.Clock);

    private static SchoolFiles Files(string root) => new(
        Path.Combine(root, "data", "school.db"), Path.Combine(root, "keys"), Path.Combine(root, "backups"));

    private PcData Open(string? root = null)
    {
        var data = Pc(root);
        Assert.Equal(StartState.Ready, new StartupCheck(data, _school.Clock).Run(() => false).State);
        return data;
    }

    private string BackUp()
    {
        using var data = Open();
        return data.Make(BackupKind.Manual, Path.Combine(_school.Root, "backups"), CurrentUser.System).Value.Path;
    }

    private static async Task<Result> RestoreAsync(IRestoreSteps steps, string file, string secret)
    {
        var opened = await steps.OpenAsync(file, secret);

        if (!opened.IsSuccess)
        {
            return opened;
        }

        using (opened.Value)
        {
            return await steps.RestoreAsync(opened.Value);
        }
    }

    // DEC-80: an upgrade that fails and is tried again keeps the backup it already made.
    [Fact]
    public void An_upgrade_tried_again_on_unchanged_data_makes_no_second_backup()
    {
        var folder = Path.Combine(_school.Root, "backups");
        string[] Made() => Directory.GetFiles(folder, "*PRE_UPDATE*");

        void FailToUpgrade()
        {
            using var data = new PcData(Files(_school.Root), _school.Protector, "2.0.0", _school.Clock)
            {
                Migrations = [.. MigrationRunner.Embedded(), new(MigrationRunner.Embedded().Count + 1, "9999_test.sql", "INSERT INTO missing VALUES (1);")],
            };
            Assert.Equal(StartState.DataProblem, new StartupCheck(data, _school.Clock).Run(() => false).State);
        }

        FailToUpgrade();
        var first = Assert.Single(Made());
        FailToUpgrade();
        Assert.Equal(first, Assert.Single(Made()));

        // Something is saved with the old app, so the old backup no longer holds everything.
        BackUp();
        FailToUpgrade();
        Assert.Equal(2, Made().Length);

        // A backup that was damaged since it was made is not relied on.
        foreach (var file in Made())
        {
            File.WriteAllText(file, "damaged");
        }

        FailToUpgrade();
        Assert.Equal(3, Made().Length);
    }

    // BUG-202: two updates in a row, with nothing saved between them, make a backup each.
    [Fact]
    public void A_later_update_makes_its_own_backup()
    {
        var folder = Path.Combine(_school.Root, "backups");
        Migration[] second = [.. MigrationRunner.Embedded(), new(MigrationRunner.Embedded().Count + 1, "9999_test.sql", "CREATE TABLE two (id INTEGER) STRICT;")];
        Migration[] third = [.. second, new(MigrationRunner.Embedded().Count + 2, "9998_test.sql", "CREATE TABLE three (id INTEGER) STRICT;")];

        foreach (var migrations in new[] { second, third })
        {
            using var data = new PcData(Files(_school.Root), _school.Protector, "2.0.0", _school.Clock) { Migrations = migrations };
            Assert.Equal(StartState.Ready, new StartupCheck(data, _school.Clock).Run(() => false).State);
        }

        Assert.Equal(2, Directory.GetFiles(folder, "*PRE_UPDATE*").Length);
    }

    private StartState StartAs(string version)
    {
        using var data = new PcData(Files(_school.Root), _school.Protector, version, _school.Clock);
        return new StartupCheck(data, _school.Clock).Run(() => false).State;
    }

    private long DataNumber() => _school.Read<long>("PRAGMA user_version;");

    // DEC-109 (TEST-130): any update backs up first, also when the data layout stays as it is.
    [Fact]
    public void Any_update_makes_a_backup_first_and_only_a_higher_program_is_an_update()
    {
        var folder = Path.Combine(_school.Root, "backups");
        string[] Made() => Directory.Exists(folder) ? Directory.GetFiles(folder, "*PRE_UPDATE*") : [];

        // New data starts with the number of the program that made it, and the same program is no update.
        Assert.Equal(1_000_000, DataNumber());
        Assert.Equal(StartState.Ready, StartAs("1.0.0"));
        Assert.Empty(Made());

        Assert.Equal(StartState.Ready, StartAs("1.0.1"));
        Assert.Single(Made());
        Assert.Equal(1_000_001, DataNumber());

        // The same version again, and an older program over this data: no backup, and the number stays.
        Assert.Equal(StartState.Ready, StartAs("1.0.1"));
        Assert.Equal(StartState.Ready, StartAs("1.0.0"));
        Assert.Single(Made());
        Assert.Equal(1_000_001, DataNumber());

        // A later update needs a backup of its own, though nothing was saved since the last one.
        Assert.Equal(StartState.Ready, StartAs("1.1.0"));
        Assert.Equal(2, Made().Length);
        Assert.Equal(1_001_000, DataNumber());

        // Data from before the number was kept counts as an update.
        _school.Execute("PRAGMA user_version = 0;");
        Assert.Equal(StartState.Ready, StartAs("1.1.1"));
        Assert.Equal(3, Made().Length);
        Assert.Equal(1_001_001, DataNumber());
    }

    // DEC-109: the window says that a backup is being made, only while one is.
    [Fact]
    public void The_window_says_when_the_backup_before_an_update_is_made()
    {
        var calls = new List<bool>();

        StartState StartWith(string version)
        {
            using var data = new PcData(Files(_school.Root), _school.Protector, version, _school.Clock) { Waiting = calls.Add };
            return new StartupCheck(data, _school.Clock).Run(() => false).State;
        }

        Assert.Equal(StartState.Ready, StartWith("1.0.0"));
        Assert.Empty(calls);
        Assert.Equal(StartState.Ready, StartWith("1.0.1"));
        Assert.Equal([true, false], calls);
        Assert.Equal("Please wait. Making a backup before the update.", PcData.MakingBackup);
    }

    [Fact]
    public void An_update_that_cannot_back_up_changes_nothing_and_says_so()
    {
        var folder = Path.Combine(_school.Root, "backups");

        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }

        // A file stands where the backup folder must be.
        File.WriteAllText(folder, string.Empty);
        using var data = new PcData(Files(_school.Root), _school.Protector, "1.0.1", _school.Clock);

        var report = new StartupCheck(data, _school.Clock).Run(() => false);

        Assert.Equal(StartState.DataProblem, report.State);
        Assert.StartsWith(
            "A backup could not be made before the update, so nothing was changed. "
            + "Free some space on this PC, then start the program again. If this keeps happening, ask for help.",
            report.Message,
            StringComparison.Ordinal);
        Assert.Equal(1_000_000, DataNumber());

        // The log gets the kind of problem as a number (BUG-238): 1000 and up is a backup problem.
        Assert.Equal(1_000 + (int)BackupProblem.CouldNotSave, report.Code);
    }

    // BUG-238: a missing key file also ends in the same words for the school, and the log tells them apart.
    [Fact]
    public void An_update_that_cannot_back_up_for_a_missing_key_says_which_kind_in_the_log()
    {
        File.Delete(Path.Combine(_school.Root, "keys", "password.json"));

        using var data = new PcData(Files(_school.Root), _school.Protector, "1.0.1", _school.Clock);

        var report = new StartupCheck(data, _school.Clock).Run(() => false);

        Assert.Equal(StartState.DataProblem, report.State);
        Assert.StartsWith("A backup could not be made before the update", report.Message, StringComparison.Ordinal);
        Assert.Equal(2_000 + (int)KeyProblem.Missing, report.Code);
        Assert.Equal(1_000_000, DataNumber());
    }

    [Fact]
    public async Task A_PC_with_no_data_restores_before_login_with_the_Recovery_Key()
    {
        var file = BackUp();

        using (var data = Pc(_newPc))
        {
            var check = new StartupCheck(data, _school.Clock);
            Assert.True(check.MayRestoreBeforeLogin());
            var restored = await RestoreAsync(
                new RestoreBeforeLogin(data, check.MayRestoreBeforeLogin), file, _school.Made.RecoveryKey);
            Assert.Null(restored.Error?.Message);
        }

        using var after = Open(_newPc);
        Assert.False(after.IsNewPc());
        using var connection = after.Database!.Open();
        Assert.Equal(6, connection.ExecuteScalar<long>("SELECT count(*) FROM app_user;"));
    }

    [Theory]
    [InlineData("damaged")]
    [InlineData("missing")]
    public async Task Damaged_or_missing_data_is_restored_before_login_and_the_damaged_file_is_kept(string what)
    {
        var file = BackUp();

        if (what == "damaged")
        {
            File.WriteAllBytes(_school.DatabasePath, new byte[5000]);
        }
        else
        {
            File.Delete(_school.DatabasePath);
        }

        using (var data = Pc())
        {
            var check = new StartupCheck(data, _school.Clock);
            Assert.True(check.Run(() => false).MayOfferRestore);
            Assert.Null((await RestoreAsync(
                new RestoreBeforeLogin(data, check.MayRestoreBeforeLogin), file, _school.Made.RecoveryKey)).Error?.Message);
        }

        using var after = Open();
        var kept = Directory.GetDirectories(Path.Combine(_school.Root, "data"), "damaged-*");

        if (what == "damaged")
        {
            Assert.Equal(5000, new FileInfo(Path.Combine(Assert.Single(kept), "school.db")).Length);
        }
    }

    [Fact]
    public async Task Healthy_or_busy_data_is_never_replaced_before_login()
    {
        var file = BackUp();
        using var data = Pc();
        var check = new StartupCheck(data, _school.Clock);
        var steps = new RestoreBeforeLogin(data, check.MayRestoreBeforeLogin);
        var before = File.ReadAllBytes(_school.DatabasePath);

        Assert.False(check.Run(() => false).MayOfferRestore);
        Assert.Equal(RestoreBeforeLogin.NotNeeded, (await steps.OpenAsync(file, _school.Made.BackupPassword)).Error?.Message);

        // It was opened while it was allowed, and the data is healthy again just before the restore.
        using var opened = data.Open(file, _school.Made.BackupPassword, CurrentUser.System).Value;
        Assert.Equal(RestoreBeforeLogin.NotNeeded, (await steps.RestoreAsync(opened)).Error?.Message);
        Assert.Equal(before, File.ReadAllBytes(_school.DatabasePath));

        File.SetAttributes(_school.DatabasePath, FileAttributes.ReadOnly);

        try
        {
            Assert.False(check.MayRestoreBeforeLogin());
        }
        finally
        {
            File.SetAttributes(_school.DatabasePath, FileAttributes.Normal);
        }
    }

    // DEC-41, cases 1 to 4.
    [Fact]
    public async Task After_the_unlock_box_a_restore_is_allowed_only_while_its_reason_is_still_true()
    {
        var file = BackUp();
        var healthy = File.ReadAllBytes(_school.DatabasePath);
        var spoilt = healthy.ToArray();
        spoilt[3000] ^= 0xFF;
        File.WriteAllBytes(_school.DatabasePath, spoilt);
        using var steps = new DataUnlocker(_school.DatabasePath, _school.Keys);
        var unlock = new UnlockData(steps);

        Assert.False(unlock.MayStillRestore());
        unlock.Unlock("not the password");
        Assert.False(unlock.MayStillRestore());
        Assert.True(unlock.Unlock(_school.Made.BackupPassword).MayOfferRestore);
        Assert.True(unlock.MayStillRestore());
        File.WriteAllBytes(_school.DatabasePath, healthy);
        Assert.False(unlock.MayStillRestore());
        File.WriteAllBytes(_school.DatabasePath, spoilt);

        var shared = new[] { "password.json", "recovery.json" }.Select(name => Path.Combine(_school.Root, "keys", name)).ToArray();
        var good = shared.Select(File.ReadAllText).ToArray();
        Array.ForEach(shared, path => File.WriteAllText(path, "damaged"));
        Assert.Equal(UnlockState.CannotCheck, unlock.Unlock("anything").State);
        Assert.True(unlock.MayStillRestore());
        File.WriteAllText(shared[0], good[0]);
        Assert.False(unlock.MayStillRestore());
        File.WriteAllText(shared[0], "damaged");

        using (var data = Pc())
        {
            Assert.Null((await RestoreAsync(
                new RestoreBeforeLogin(data, unlock.MayStillRestore), file, _school.Made.BackupPassword)).Error?.Message);
        }

        Open().Dispose();
        Assert.Single(Directory.GetDirectories(Path.Combine(_school.Root, "data"), "damaged-*"));
    }

    // Copying a database can leave its damage behind, and then nobody could look at the damaged file.
    [Fact]
    public async Task A_damaged_file_that_can_still_be_copied_is_kept_too()
    {
        var file = BackUp();
        _school.Execute("PRAGMA writable_schema = ON; DELETE FROM sqlite_master WHERE name = 'ix_backup_at';");

        using (var data = Pc())
        {
            var check = new StartupCheck(data, _school.Clock);
            Assert.Equal(StartState.DataDamaged, check.Run(() => false).State);
            Assert.Null((await RestoreAsync(
                new RestoreBeforeLogin(data, check.MayRestoreBeforeLogin), file, _school.Made.BackupPassword)).Error?.Message);
        }

        Assert.Single(Directory.GetDirectories(Path.Combine(_school.Root, "data"), "damaged-*"));
        Open().Dispose();
    }

    [Fact]
    public async Task A_principal_alone_can_do_everything_on_the_page()
    {
        using var data = Open();
        using var runner = new BackupRunner(new BackupSchedule(data, data, _school.Clock), data, _school.Clock);
        var units = new UnitOfWorkFactory(data.Database!, _school.Clock);
        var folder = Path.Combine(_newPc, "chosen");

        Assert.True((await new ChooseBackupFolderAction(units).RunAsync(_principal, folder)).IsSuccess);
        var made = await new MakeBackupAction(data).RunAsync(_principal, folder);
        Assert.True((await new CopyBackupToUsbAction(data).RunAsync(_principal, Path.Combine(_newPc, "usb"))).IsSuccess);
        Assert.Null((await new CheckHistoryAction(new HistoryRepository(data.Database!)).RunAsync(_principal)).Value);
        Assert.True((await RestoreAsync(
            new RestoreAsUser(data, runner, _principal), made.Value.Path, _school.Made.BackupPassword)).IsSuccess);

        // The current data was saved first, in this PC's own folder. After the start both are listed.
        using var after = Open();
        var shown = (await new ShowBackupsAction(after, after, _school.Clock).RunAsync(_principal)).Value;
        Assert.Equal(folder, shown.Facts.Folder);
        Assert.Equal(
            [BackupKind.Manual, BackupKind.PreRestore],
            shown.Files.Select(one => one.Kind).Order());
        Assert.True(shown.SpaceNeeded > 0);
    }

    // TEST-123, the part of HistoryTests that needs keys and a backup folder.
    [Fact]
    public async Task Every_action_on_the_page_adds_a_history_row_with_its_user()
    {
        using var data = Open();
        using var runner = new BackupRunner(new BackupSchedule(data, data, _school.Clock), data, _school.Clock);
        var watch = new HistoryWatch(_school.Database);
        var folder = Path.Combine(_newPc, "chosen");

        await watch.Step(nameof(ChooseBackupFolderAction), _admin,
            () => new ChooseBackupFolderAction(new UnitOfWorkFactory(data.Database!, _school.Clock)).RunAsync(_admin, folder));
        var made = await watch.Step(nameof(MakeBackupAction), _admin, () => new MakeBackupAction(data).RunAsync(_admin, folder));
        await watch.Step(nameof(CopyBackupToUsbAction), _admin,
            () => new CopyBackupToUsbAction(data).RunAsync(_admin, Path.Combine(_newPc, "usb")));
        var key = new NewRecoveryKeyAction(data).Make(_principal).Value;
        await watch.Step(nameof(NewRecoveryKeyAction), _principal, () => new NewRecoveryKeyAction(data).SaveAsync(_principal, key, key[^7..]));
        await watch.Step(nameof(RestoreBackupAction), _principal,
            () => RestoreAsync(new RestoreAsUser(data, runner, _principal), made.Value.Path, _school.Made.BackupPassword));

        Assert.Equal(HistoryTests.OfBackups.Order(StringComparer.Ordinal), watch.Ran);
    }

    // DEC-37: once the data was replaced, or is stuck halfway, nothing more is saved.
    [Theory]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    [InlineData(false, false, 1)]
    public async Task After_a_restore_only_an_ordinary_failure_lets_backups_go_on(bool works, bool mustClose, int backups)
    {
        using var data = Open();
        var stand = new Stand(data, works ? null : new AppError(AppErrorKind.Outside, "No.", MustClose: mustClose));
        using var runner = new BackupRunner(new BackupSchedule(stand, data, _school.Clock), data, _school.Clock);

        await new RestoreAsUser(stand, runner, _principal).RestoreAsync(new Nothing());
        await runner.BackUpIfDueAsync(BackupMoment.Closing);

        Assert.Equal(backups, stand.Made);
        Assert.Equal(backups == 0, await runner.StatusAsync() is null);
    }

    [Fact]
    public async Task An_admin_backs_up_but_never_restores_or_makes_a_key_and_a_clerk_does_nothing()
    {
        using var data = Open();
        var units = new UnitOfWorkFactory(data.Database!, _school.Clock);
        var clerk = new CurrentUser(4, "Test accountant", Role.Accountant);
        var file = BackUp();

        Assert.True((await new ShowBackupsAction(data, data, _school.Clock).RunAsync(_admin)).IsSuccess);
        Assert.True((await new ChooseBackupFolderAction(units).RunAsync(_admin, _newPc)).IsSuccess);
        // Without a licence key too, as backing up always works (DEC-91).
        var noKey = _admin with { Licence = new LicenceGate(() => false) };
        Assert.True((await new ChooseBackupFolderAction(units).RunAsync(noKey, _newPc)).IsSuccess);
        Assert.True((await new CheckHistoryAction(new HistoryRepository(data.Database!)).RunAsync(_admin)).IsSuccess);
        Assert.Equal(NotAllowed, new NewRecoveryKeyAction(data).Make(_admin).Error?.Message);
        Assert.Equal(NotAllowed, (await new NewRecoveryKeyAction(data)
            .SaveAsync(_admin, _school.Made.RecoveryKey, _school.Made.RecoveryKey[^6..])).Error?.Message);
        using var runner = new BackupRunner(new BackupSchedule(data, data, _school.Clock), data, _school.Clock);
        Assert.Equal(NotAllowed, (await RestoreAsync(
            new RestoreAsUser(data, runner, _admin), file, _school.Made.BackupPassword)).Error?.Message);

        Assert.Equal(NotAllowed, (await new ShowBackupsAction(data, data, _school.Clock).RunAsync(clerk)).Error?.Message);
        Assert.Equal(NotAllowed, (await new ChooseBackupFolderAction(units).RunAsync(clerk, _newPc)).Error?.Message);
        Assert.Equal(NotAllowed, (await new CheckHistoryAction(new HistoryRepository(data.Database!)).RunAsync(clerk)).Error?.Message);
    }

    [Fact]
    public async Task Choosing_a_folder_is_in_the_history_and_a_folder_beside_the_app_is_refused()
    {
        var action = new ChooseBackupFolderAction(_school.Data);

        Assert.False((await action.RunAsync(_principal, "backups")).IsSuccess);
        Assert.True((await action.RunAsync(_principal, _newPc)).IsSuccess);
        Assert.Contains(
            Path.GetFileName(_newPc),
            _school.Read<string>("SELECT new_json FROM audit_log ORDER BY id DESC LIMIT 1;"),
            StringComparison.Ordinal);
        Assert.Equal(_newPc, _school.Data.Run(unit => Result.Success(unit.Settings.Get(Settings.BackupFolder))).Value);
    }

    [Fact]
    public async Task A_changed_history_row_is_found()
    {
        _school.Login.LogIn("principal", _school.Password("principal"));
        _school.Login.LogIn("principal", _school.Password("principal"));
        var check = new CheckHistoryAction(new HistoryRepository(_school.Database()));
        Assert.Null((await check.RunAsync(_principal)).Value);

        // The app itself cannot change a row, so its guard is taken away first.
        using (var connection = _school.Database().Open())
        {
            foreach (var guard in connection.Query<string>(
                "SELECT name FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 'audit_log';").ToList())
            {
                connection.Execute($"DROP TRIGGER {guard};");
            }

            connection.Execute("UPDATE audit_log SET user_name = 'Someone' WHERE id = (SELECT max(id) FROM audit_log);");
        }

        Assert.Equal(_school.Read<long>("SELECT max(id) FROM audit_log;"), (await check.RunAsync(_principal)).Value);
    }

    [Fact]
    public async Task A_new_Recovery_Key_replaces_the_old_one_only_after_it_is_typed_back()
    {
        var old = _school.Made.RecoveryKey;
        var oldBackup = BackUp();
        using var data = Open();
        var action = new NewRecoveryKeyAction(data);
        var key = action.Make(_principal).Value;

        foreach (var wrong in new[] { "", "??????", key[..4], key[^5..], old[^7..] })
        {
            Assert.Equal(NewRecoveryKeyAction.NotTheSame, (await action.SaveAsync(_principal, key, wrong)).Error?.Message);
        }

        _school.Keys.OpenWithRecoveryKey(old).Dispose();

        // Small letters, spaces and dashes are read as in the key itself.
        Assert.True((await action.SaveAsync(_principal, key, " " + key[^7..].ToLowerInvariant() + " ")).IsSuccess);

        _school.Keys.OpenWithRecoveryKey(key).Dispose();
        _school.Keys.OpenWithPassword(_school.Made.BackupPassword).Dispose();
        Assert.Throws<KeyException>(() => _school.Keys.OpenWithRecoveryKey(old));
        Assert.Equal("NEW_RECOVERY_KEY", _school.Read<string>("SELECT action FROM audit_log ORDER BY id DESC LIMIT 1;"));
        Assert.Equal(0, _school.Read<long>($"SELECT count(*) FROM audit_log WHERE new_json LIKE '%{key[..9]}%';"));

        // New backups open with the new key, and older ones with the old key.
        var made = data.Make(BackupKind.Manual, _newPc, _principal).Value.Path;
        data.Open(made, key, _principal).Value.Dispose();
        Assert.False(data.Open(made, old, _principal).IsSuccess);
        data.Open(oldBackup, old, _principal).Value.Dispose();
    }

    [Fact]
    public async Task If_the_history_cannot_be_written_the_old_Recovery_Key_stays()
    {
        using var data = Open();
        var action = new NewRecoveryKeyAction(data);
        var key = action.Make(_principal).Value;
        var saved = false;
        var file = Path.Combine(_school.Root, "keys", "recovery.json");
        var before = File.ReadAllText(file);

        // The change is refused when it is committed, after the new copy was written.
        Assert.Throws<IOException>(() => _school.Keys.ReplaceRecoveryKey(
            _school.Keys.OpenForWindowsUser(), RecoveryKey.Parse(key)!, () =>
            {
                saved = File.ReadAllText(file) != before;
                throw new IOException("Stopped here.");
            }));
        Assert.True(saved);
        Assert.Equal(before, File.ReadAllText(file));

        // And with the data busy, nothing is touched at all.
        using var other = _school.Database().Open();
        using var hold = other.BeginTransaction(deferred: false);
        Assert.Equal("The data is busy. Please try again.", (await action.SaveAsync(_principal, key, key[^7..])).Error?.Message);
        Assert.Equal(before, File.ReadAllText(file));
    }

    // BUG-131: the list says that backups are missing, and still shows those on this PC.
    [Fact]
    public async Task An_unplugged_backup_disk_is_not_shown_as_no_backups()
    {
        using var data = Open();
        var disk = Path.Combine(_newPc, "disk");
        var folder = Path.Combine(disk, "backups");
        var show = new ShowBackupsAction(data, data, _school.Clock);
        await new ChooseBackupFolderAction(new UnitOfWorkFactory(data.Database!, _school.Clock)).RunAsync(_principal, folder);
        var before = (await show.RunAsync(_principal)).Value;
        Assert.True(before.FolderRead);
        Assert.Empty(before.Files);
        Assert.True((await new MakeBackupAction(data).RunAsync(_principal, folder)).IsSuccess);
        var there = (await show.RunAsync(_principal)).Value;
        Assert.True(there.FolderRead);
        Assert.Single(there.Files);
        Directory.CreateDirectory(data.OwnBackupFolder);
        File.Copy(
            there.Files[0].Path, Path.Combine(data.OwnBackupFolder, "SchoolManager-20261201-100000-PRE_RESTORE.smbackup"));

        Directory.Delete(disk, recursive: true);

        var gone = (await show.RunAsync(_principal)).Value;
        Assert.False(gone.FolderRead);
        Assert.Equal(BackupKind.PreRestore, Assert.Single(gone.Files).Kind);
    }

    // TEST-125, without a real USB stick: the folder goes while the copy is being made.
    [Fact]
    public void A_USB_drive_pulled_out_gives_a_plain_message_and_no_listed_file()
    {
        var usb = Path.Combine(_newPc, "usb");
        var pulled = new Pulled(_school.Clock, usb);
        using var data = new PcData(Files(_school.Root), _school.Protector, "1.0.0", pulled);
        Assert.True(data.QuickCheck().IsSuccess);
        pulled.Armed = true;

        var made = data.Make(BackupKind.Usb, usb, _principal);

        Assert.True(pulled.Gone);
        Assert.Equal(
            "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again.",
            made.Error?.Message);
        Assert.Empty(BackupFiles.List([usb]).Files);
        Assert.Null(data.Read().Value.LastUsbAt);
    }

    // BUG-135: the disk fails while the finished backup is read back. A folder in place of one of the
    // files that opening it needs stops it there. The school's own data is not to blame.
    [Fact]
    public void A_disk_that_fails_while_the_backup_is_read_back_gives_the_same_message()
    {
        var usb = Path.Combine(_newPc, "usb");
        var clock = new Blocked(_school.Clock, usb);
        using var data = new PcData(Files(_school.Root), _school.Protector, "1.0.0", clock);
        Assert.True(data.QuickCheck().IsSuccess);

        var made = data.Make(BackupKind.Usb, usb, _principal);

        Assert.True(clock.Done);
        Assert.Equal(
            "The backup could not be saved. Check that the disk is connected, has free space and is not read-only, then try again.",
            made.Error?.Message);
        Assert.Empty(BackupFiles.List([usb]).Files);
    }

    // BUG-137
    [Fact]
    public void A_backup_folder_that_may_not_be_read_does_not_hide_the_others()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root")
        {
            Assert.Skip("The folder is closed as Linux does it, and that does not stop root.");
            return;
        }

        var file = BackUp();
        var closed = Directory.CreateDirectory(Path.Combine(_newPc, "closed")).FullName;
        File.SetUnixFileMode(closed, UnixFileMode.None);

        try
        {
            var list = BackupFiles.List([closed, Path.GetDirectoryName(file)!]);

            Assert.False(list.AllRead);
            Assert.Equal(file, Assert.Single(list.Files).Path);
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // The clock is read after the data was copied, when the name of the working files is known.
    private sealed class Blocked(IClock clock, string folder) : IClock
    {
        public bool Done { get; private set; }

        public DateTimeOffset UtcNow
        {
            get
            {
                if (!Done && Directory.Exists(folder) && Directory.EnumerateFiles(folder, ".backup-*.db").FirstOrDefault() is { } copy)
                {
                    Directory.CreateDirectory(Path.ChangeExtension(copy, ".check-wal"));
                    Done = true;
                }

                return clock.UtcNow;
            }
        }

        public DateOnly Today => clock.Today;
    }

    // The clock is read just after the data was copied, before the file gets its name.
    private sealed class Pulled(IClock clock, string folder) : IClock
    {
        public bool Armed { get; set; }

        public bool Gone { get; private set; }

        public DateTimeOffset UtcNow
        {
            get
            {
                if (Armed && Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any())
                {
                    Directory.Delete(folder, recursive: true);
                    Gone = true;
                }

                return clock.UtcNow;
            }
        }

        public DateOnly Today => clock.Today;
    }

    private sealed class Nothing : IOpenedBackup
    {
        public BackupContents Contents => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }

    private sealed class Stand(IBackups real, AppError? answer) : IBackups
    {
        public int Made { get; private set; }

        public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user)
        {
            Made++;
            return real.Make(kind, folder, user);
        }

        public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user) => throw new NotSupportedException();

        public Result Restore(IOpenedBackup backup, CurrentUser user) =>
            answer is null ? Result.Success() : Result.Failure(answer);
    }
}
