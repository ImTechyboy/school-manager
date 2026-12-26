using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Application.Fees;
using SchoolManager.Application.Reports;
using SchoolManager.Application.SchoolSettings;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;
using SchoolManager.Data.Reports;
using SchoolManager.Data.Repositories;

namespace SchoolManager.Data.Backup;

/// <summary>
/// This PC's data as the app meets it at a start. The key is read only after an unfinished restore
/// has been undone, because a cut-off restore may have changed the key files (DEC-36).
/// </summary>
public sealed class PcData(SchoolFiles files, IKeyProtector protector, string appVersion, IClock clock)
    : IDailyData, IBackups, IBackupPlace, IRecoveryKeys, IUserChoices, IReportData,
        INewSchool, IUnfinishedSetup, ISafetyStore, IClockStore, IDisposable
{
    private const string AlreadyASchool = "This PC already has a school. Close School Manager and open it again.";
    private const string NotUpdated =
        "Your data could not be updated for this version. Nothing in it was changed. Please get help before you go on.";

    /// <summary>What the window says while the backup before an update is made (DEC-109).</summary>
    public const string MakingBackup = "Please wait. Making a backup before the update.";

    private const string NotBackedUp =
        "A backup could not be made before the update, so nothing was changed. "
        + "Free some space on this PC, then start the program again. If this keeps happening, ask for help.";

    private const string FolderRefused = "Backups cannot be saved in this folder. Choose another one.";

    /// <summary>The upgrade scripts this app knows. Tests add one.</summary>
    public IReadOnlyList<Migration> Migrations { get; init; } = MigrationRunner.Embedded();

    /// <summary>
    /// Called with true when the backup before an update begins and with false when it is over, so that the window
    /// can say <see cref="MakingBackup"/> and the program does not look frozen.
    /// </summary>
    public Action<bool>? Waiting { get; init; }

    /// <summary>Called with the copy made before an upgrade (DEC-77). Tests look at it.</summary>
    public Action<string>? DataCopied { get; init; }

    private DataKey? _key;
    private DbConnectionFactory? _database;
    private DailyData? _daily;
    private BackupStore? _store;

    // New only if the folders can be read and hold neither the data nor any saved key: a PC with a
    // key but no data has lost its data (DEC-33, BUG-079). The one exception is a power cut while
    // setup made the data: then the half-made file is there, and no shared key copy.
    public bool IsNewPc() =>
        HoldsNone(DataFolder, Path.GetFileName(files.DatabasePath))
        && (HoldsNone(files.KeysFolder, "*.json")
            || (File.Exists(HalfMade) && HoldsNone(files.KeysFolder, KeyStore.PasswordFile)
                && HoldsNone(files.KeysFolder, KeyStore.RecoveryFile)));

    private string HalfMade => files.DatabasePath + ".setup";

    /// <summary>
    /// Step 1 of setup. The data is made under another name and renamed at the end, so a power cut
    /// leaves a new PC or a whole school, and never data without its key.
    /// </summary>
    public Result Create(string schoolName, string licenceKey)
    {
        if (!IsNewPc())
        {
            return Result.Failure(new AppError(AppErrorKind.Rule, AlreadyASchool));
        }

        return DatabaseGuard.Run(() =>
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                EmptyHalfMade();
                using var key = DataKey.Create();
                Fill(new DbConnectionFactory(HalfMade, key), schoolName, licenceKey);
                new KeyStore(files.KeysFolder, protector).SaveForWindowsUser(key);
                File.Move(HalfMade, files.DatabasePath);
                return Result.Success(true);
            }
            catch (KeyException error)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Outside, error.Message));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Its own text may hold a file path.
                return Result.Failure<bool>(new AppError(
                    AppErrorKind.Outside, new DatabaseException(DatabaseProblem.ReadWriteFailed).Message));
            }
        });
    }

    // The half-made file is emptied and never missing: without it, a key left by a power cut would look
    // like a school that lost its data (BUG-167).
    private void EmptyHalfMade()
    {
        File.WriteAllBytes(HalfMade, []);

        foreach (var file in new[] { HalfMade, files.DatabasePath })
        {
            File.Delete(file + "-wal");
            File.Delete(file + "-shm");
        }
    }

    public Result<bool> MayStartAgain() => HoldsNone(files.KeysFolder, KeyStore.PasswordFile)
        && HoldsNone(files.KeysFolder, KeyStore.RecoveryFile)
            ? DatabaseGuard.Run(() =>
            {
                var database = Opened(_database);
                var progress = new SetupStore(database, clock).ReadProgress();

                if (!progress.IsSuccess)
                {
                    return Result.Failure<bool>(progress.Error!);
                }

                using var connection = database.Open();
                var used = connection.ExecuteScalar<long>(
                    """
                    SELECT EXISTS (SELECT 1 FROM student) OR EXISTS (SELECT 1 FROM fee_plan)
                        OR EXISTS (SELECT 1 FROM charge) OR EXISTS (SELECT 1 FROM receipt);
                    """);
                return Result.Success(progress.Value.Next <= SetupStep.Safety && used == 0);
            })
            : Result.Success(false);

    public Result StartAgain()
    {
        var allowed = MayStartAgain();

        if (!allowed.IsSuccess || !allowed.Value)
        {
            return Result.Failure(allowed.Error ?? new AppError(AppErrorKind.Rule, StartSetupAgainAction.TooLate));
        }

        try
        {
            // From this one step on, the PC is new: this is how a power cut in step 1 leaves it.
            File.Move(files.DatabasePath, HalfMade, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Result.Failure(new AppError(
                AppErrorKind.Outside, new DatabaseException(DatabaseProblem.ReadWriteFailed).Message));
        }

        _key?.Dispose();
        (_key, _database, _daily, _store) = (null, null, null, null);

        try
        {
            EmptyHalfMade();

            // Also the key of another Windows user: its data is gone, and it would look like a school
            // that lost its data (BUG-126).
            foreach (var copy in Directory.GetFiles(files.KeysFolder, "windows-*.json"))
            {
                File.Delete(copy);
            }

            File.Delete(HalfMade);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // What is left is locked, and step 1 clears it.
        }

        return Result.Success();
    }

    private void Fill(DbConnectionFactory database, string schoolName, string licenceKey)
    {
        using (var connection = database.OpenOrCreate())
        {
            new MigrationRunner(appVersion).Upgrade(connection, _ => { });
        }

        using var unit = new UnitOfWork(database, clock);
        unit.Connection.Execute(
            """
            INSERT INTO school_profile (id, name, licence_key, created_at, created_by)
            VALUES (1, @schoolName, @licenceKey, @now, @user);
            """,
            new
            {
                schoolName,
                licenceKey,
                now = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                user = CurrentUser.System.Id,
            },
            unit.Transaction);
        unit.History.Add(CurrentUser.System, new HistoryEntry("ADD", "school_profile", 1, NewValues: new { name = schoolName }));
        unit.History.Add(CurrentUser.System, Setup.Record(SetupStep.Licence));
        unit.Commit();
    }

    public Result SaveSafety(
        string backupPassword, string recoveryKey, string resetCodeHash, string folder, CurrentUser user)
    {
        var key = RecoveryKey.Parse(recoveryKey)
            ?? throw new ArgumentException("This is not a Recovery Key.", nameof(recoveryKey));

        if (!CanHoldBackups(folder))
        {
            return Result.Failure(new AppError(AppErrorKind.Input, FolderRefused));
        }

        return DatabaseGuard.Run(() =>
        {
            using var unit = new UnitOfWork(Opened(_database), clock);
            unit.Users.ReplaceResetCode(resetCodeHash, clock.UtcNow);
            var before = unit.Settings.Get(Settings.BackupFolder);
            var saved = unit.Settings.Set(Settings.BackupFolder, folder, user);

            if (!saved.IsSuccess)
            {
                return Result.Failure<bool>(saved.Error!);
            }

            unit.History.Add(user, new HistoryEntry(
                "EDIT", "app_setting",
                OldValues: new { setting = Settings.BackupFolder.Key, value = before },
                NewValues: new { setting = Settings.BackupFolder.Key, value = folder }));
            unit.History.Add(user, new HistoryEntry("NEW_RECOVERY_KEY", "recovery_copy"));
            unit.History.Add(user, Setup.Record(SetupStep.Safety));

            try
            {
                // The history and the key copies are kept together, or neither is.
                new KeyStore(files.KeysFolder, protector)
                    .ReplaceSharedCopies(Opened(_key), backupPassword, key, unit.Commit);
                return Result.Success(true);
            }
            catch (KeyException error)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Outside, error.Message));
            }
        });
    }

    private static bool CanHoldBackups(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            using var probe = new FileStream(
                Path.Combine(folder, $".write-check-{Guid.NewGuid():N}"), FileMode.CreateNew, FileAccess.Write,
                FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException)
        {
            return false;
        }
    }

    private string DataFolder => Path.GetDirectoryName(files.DatabasePath)!;

    // A folder that is not there holds nothing. One that may not be read is not known to be empty.
    private static bool HoldsNone(string folder, string pattern)
    {
        try
        {
            return !Directory.EnumerateFiles(folder, pattern).Any();
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private bool DataFolderCanBeRead()
    {
        try
        {
            _ = Directory.EnumerateFiles(DataFolder).Any();
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A folder that may not be read is said to be just that. It is not known to hold a restore, and one
    // that does is undone at the next start that can read it (BUG-091).
    public Result<bool> UndoUnfinishedRestore() => DataFolderCanBeRead()
        ? DailyData.Undo(Reader(currentKey: null))
        : Result.Failure<bool>(new AppError(
            AppErrorKind.Outside, new DatabaseException(DatabaseProblem.CouldNotOpen).Message));

    public Result QuickCheck()
    {
        if (!File.Exists(files.DatabasePath))
        {
            // Data that may not be read only looks missing, so no restore is offered for it.
            if (!DataFolderCanBeRead())
            {
                return Failed(new DatabaseException(DatabaseProblem.CouldNotOpen).Message, DataFault.Other);
            }

            var missing = Directory.Exists(Path.GetDirectoryName(files.DatabasePath))
                ? DatabaseProblem.FileMissing
                : DatabaseProblem.FolderMissing;

            return Failed(new DatabaseException(missing).Message, DataFault.Missing);
        }

        if (_daily is null)
        {
            var keys = new KeyStore(files.KeysFolder, protector);

            try
            {
                _key = keys.OpenForWindowsUser();
            }
            catch (KeyException error)
            {
                // A key file that is only busy is not a reason to ask for the backup password.
                var fault = error.Problem == KeyProblem.CouldNotRead ? DataFault.Other : DataFault.NotUnlocked;
                return Failed(error.Message, fault);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return Failed(new DatabaseException(DatabaseProblem.CouldNotOpen).Message, DataFault.Other);
            }

            _database = new DbConnectionFactory(files.DatabasePath, _key);
            var reader = Reader(_key);
            _daily = new DailyData(_database, reader, clock);
            _store = new BackupStore(_database, new BackupWriter(keys, _key, appVersion, clock), reader);
        }

        return _daily.QuickCheck();
    }

    private string BeforeUpdate => files.DatabasePath + ".before-update";

    // The first start after an update comes here with older data. The backup goes into this PC's own folder,
    // because the school's chosen one may be on a drive that is not there now.
    public Result Upgrade()
    {
        var copied = false;
        var backupFailed = false;
        int? backupWhy = null;

        try
        {
            using (var connection = Opened(_database).Open())
            {
                // A program with a higher version than the one that last used the data is an update, and an update
                // always makes its backup first, even when the data layout stays as it is (DEC-109).
                var number = DataVersion.Of(appVersion);
                var isUpdate = number is { } running && DataVersion.Read(connection) < running;
                var backedUp = false;

                void BackUp(SqliteConnection source)
                {
                    Waiting?.Invoke(true);

                    try
                    {
                        // Before step 5 of setup there is no backup password, so no backup can be made (DEC-77).
                        if (MayStartAgain() is { IsSuccess: true, Value: true })
                        {
                            CopyData(source);
                            copied = true;
                            return;
                        }

                        var writer = new BackupWriter(new KeyStore(files.KeysFolder, protector), Opened(_key), appVersion, clock);

                        // An update that failed before, with nothing saved since, has its backup already (DEC-80).
                        if (!writer.HasBackupBeforeUpdate(source, files.BackupFolder))
                        {
                            writer.BeforeUpdate(files.BackupFolder)(source);
                        }
                    }
                    catch (Exception error) when (BackupWriter.Explain(error) is not null)
                    {
                        backupFailed = true;
                        backupWhy = WhyNotBackedUp(error);
                        throw;
                    }
                    finally
                    {
                        Waiting?.Invoke(false);
                    }
                }

                new MigrationRunner(Migrations, appVersion).Upgrade(connection, source =>
                {
                    BackUp(source);
                    backedUp = true;
                });

                // The layout was already right, so the runner made no backup. Nothing has been changed yet. Before
                // step 5 of setup the locked copy of DEC-77 is made instead, as for a layout change.
                if (isUpdate && !backedUp)
                {
                    BackUp(connection);
                }

                if (isUpdate)
                {
                    DataVersion.Write(connection, number!.Value);
                }
            }

            RemoveCopy();
            return Result.Success();
        }
        catch (Exception error) when (BackupWriter.Explain(error) is { } plain)
        {
            return NotUpgraded(backupFailed ? new AppError(AppErrorKind.Outside, NotBackedUp, backupWhy ?? plain.Code) : plain, copied);
        }
        catch (Exception error) when (error is SqliteException or InvalidOperationException)
        {
            // A fault in a script, or its last checks failed. The runner has undone all of it.
            return NotUpgraded(
                new AppError(AppErrorKind.Outside, NotUpdated, (error as SqliteException)?.SqliteErrorCode), copied);
        }
    }

    // For the log only, which never holds words of an error (BUG-238): the kind of problem as a number. A backup
    // problem is 1000 and up, a key problem 2000 and up, and a disk fault 1000 (could not save).
    private static int? WhyNotBackedUp(Exception error) => error switch
    {
        BackupException backup => 1000 + (int)backup.Problem,
        KeyException key => 2000 + (int)key.Problem,
        IOException or UnauthorizedAccessException => 1000 + (int)BackupProblem.CouldNotSave,
        _ => null,
    };

    // The copy stays locked with the same key. First everything saved goes into the one file that is copied.
    private void CopyData(SqliteConnection source)
    {
        if (source.QuerySingle<(long Busy, long, long)>("PRAGMA wal_checkpoint(TRUNCATE);").Busy != 0)
        {
            throw new DatabaseException(DatabaseProblem.Busy);
        }

        using (var from = new FileStream(files.DatabasePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var to = new FileStream(BeforeUpdate, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            from.CopyTo(to);
            to.Flush(flushToDisk: true);
        }

        DataCopied?.Invoke(BeforeUpdate);
    }

    private Result NotUpgraded(AppError why, bool copied)
    {
        if (copied)
        {
            try
            {
                File.Delete(files.DatabasePath + "-wal");
                File.Delete(files.DatabasePath + "-shm");
                File.Move(BeforeUpdate, files.DatabasePath, overwrite: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The data itself was already put back by the database, as the upgrade is all or nothing.
            }
        }

        return Result.Failure(why);
    }

    // Also one that a power cut left behind.
    private void RemoveCopy()
    {
        try
        {
            File.Delete(BeforeUpdate);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // It is locked with the data key, and the next start tries again.
        }
    }

    /// <summary>The open data, for the screens. Null until the quick check has read the key.</summary>
    public DbConnectionFactory? Database => _database;

    public Result<BackupFacts> Read() => Opened(_daily).Read();

    public Result<bool> ConfirmClock(CurrentUser user) => Opened(_daily).ConfirmClock(user);

    public Result<bool> FullCheckIfDue(DateTimeOffset now) => Opened(_daily).FullCheckIfDue(now);

    public Result<BackupInfo> Make(BackupKind kind, string folder, CurrentUser user) =>
        Opened(_store).Make(kind, folder, user);

    public Result<IOpenedBackup> Open(string file, string secret, CurrentUser user)
    {
        var opened = Restorer().Open(file, secret, user);

        return opened.IsSuccess
            ? Result.Success<IOpenedBackup>(opened.Value)
            : Result.Failure<IOpenedBackup>(opened.Error!);
    }

    public Result Restore(IOpenedBackup backup, CurrentUser user) => Restorer().Restore((OpenedBackup)backup, user);

    // Before login the key may be missing, or the data itself (DEC-36). A restore works without them.
    private BackupReader Restorer() => Reader(_key);

    public string OwnBackupFolder => files.BackupFolder;

    public long DatabaseBytes => new FileInfo(files.DatabasePath) is { Exists: true } file ? file.Length : 0;

    public string NewKey() => RecoveryKey.Create().PrintedForm;

    public Result Save(string printedKey, CurrentUser user)
    {
        var recoveryKey = RecoveryKey.Parse(printedKey)
            ?? throw new ArgumentException("This is not a Recovery Key.", nameof(printedKey));
        var keys = new KeyStore(files.KeysFolder, protector);

        return DatabaseGuard.Run(() =>
        {
            using var unit = new UnitOfWork(Opened(_database), clock);
            unit.History.Add(user, new HistoryEntry("NEW_RECOVERY_KEY", "recovery_copy"));

            try
            {
                // The history row and the key are kept together, or neither is.
                keys.ReplaceRecoveryKey(Opened(_key), recoveryKey, unit.Commit);
                return Result.Success(true);
            }
            catch (KeyException error)
            {
                return Result.Failure<bool>(new AppError(AppErrorKind.Outside, error.Message));
            }
        });
    }

    public UserChoices Read(long userId) => UserChoiceRows.Read(_database, userId);

    public Result Save(long userId, UserChoices choices) => UserChoiceRows.Save(_database, userId, choices);

    // Named in full, because IDailyData has a Read of its own.
    Result<ReportData> IReportData.Read() => new ReportDataReader(Opened(_database)).Read();

    public void Dispose() => _key?.Dispose();

    private BackupReader Reader(DataKey? currentKey) => new(files, protector, currentKey, appVersion, clock) { Migrations = Migrations };

    private static QuickCheckFailure Failed(string message, DataFault fault) =>
        new(new AppError(AppErrorKind.Outside, message), fault);

    private static T Opened<T>(T? part)
        where T : class => part ?? throw new InvalidOperationException("The data has not been opened.");
}
