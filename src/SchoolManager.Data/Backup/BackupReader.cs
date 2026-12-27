using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Data.Backup;

/// <summary>The steps of a restore, so that tests can stop it after each one (TEST-039).</summary>
public enum RestoreStep
{
    CurrentDataSaved,
    SwapStarted,
    CurrentFilesMovedAside,
    DatabaseInPlace,
    KeysInPlace,
    Upgraded,
    Recorded,
}

/// <summary>The files of one PC that a restore works on.</summary>
/// <param name="DatabasePath"><c>school.db</c>.</param>
/// <param name="KeysFolder">The protected key copies.</param>
/// <param name="BackupFolder">Where the current data is saved before it is replaced.</param>
public sealed record SchoolFiles(string DatabasePath, string KeysFolder, string BackupFolder);

/// <summary>
/// Restores a backup: unlock, check, save the current data, swap the files and upgrade. Until the
/// last step succeeds, a note of the swap lets it be undone, even after a power cut.
/// </summary>
/// <param name="currentKey">The key of the data on this PC, or null if it is not known.</param>
public sealed class BackupReader(
    SchoolFiles files,
    IKeyProtector protector,
    DataKey? currentKey,
    string appVersion,
    IClock clock,
    Func<string, long?>? freeSpace = null)
{
    private const string Note = "restore.json";
    private const string Aside = ".before-restore";
    private const string WorkingCopy = ".restore-";

    private readonly string _database = Path.GetFullPath(files.DatabasePath);
    private readonly string _keysFolder = Path.GetFullPath(files.KeysFolder);
    private readonly KeyStore _keys = new(files.KeysFolder, protector);

    /// <summary>The upgrade scripts this app knows. Tests add one.</summary>
    public IReadOnlyList<Migration> Migrations { get; init; } = MigrationRunner.Embedded();

    /// <summary>How to wait between tries to undo. Tests give their own.</summary>
    public Action<TimeSpan> Wait { get; init; } = Thread.Sleep;

    /// <summary>Called after each step. Only tests set it.</summary>
    public Action<RestoreStep>? AfterStep { get; init; }

    private string DataFolder => Path.GetDirectoryName(_database)!;

    private string NotePath => Path.Combine(DataFolder, Note);

    /// <summary>Unlocks a backup and checks it. Nothing on this PC is changed.</summary>
    public Result<OpenedBackup> Open(string file, string secret, CurrentUser user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        ArgumentNullException.ThrowIfNull(secret);
        ArgumentNullException.ThrowIfNull(user);

        DataKey? key = null;
        var working = Path.Combine(DataFolder, $"{WorkingCopy}{Guid.NewGuid():N}.db");

        try
        {
            var (copies, about) = ReadTexts(file);
            key = Unlock(copies, secret);
            Directory.CreateDirectory(DataFolder);
            Extract(file, working, about);
            var school = CheckCopy(working, key);
            var madeAt = DateTimeOffset.TryParse(
                about.Date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
                ? date
                : throw new BackupException(BackupProblem.Damaged);
            var here = CurrentSchool(key);
            var contents = new BackupContents(
                school, madeAt, about.AppVersion, here.Length > 0 && !string.Equals(here, school, StringComparison.Ordinal));

            var opened = new OpenedBackup(Path.GetFullPath(file), working, key, copies, about, contents);
            key = null;
            return Result.Success(opened);
        }
        catch (Exception error) when (BackupWriter.Explain(error) is { } plain)
        {
            Discard(working);
            var message = error is IOException or UnauthorizedAccessException
                ? new BackupException(BackupProblem.CouldNotRead).Message
                : plain.Message;
            RecordFailure(file, message, user, key);
            return Result.Failure<OpenedBackup>(plain with { Message = message });
        }
        finally
        {
            key?.Dispose();
        }
    }

    /// <summary>Replaces the data on this PC. The app must have no connection open, and restarts after.</summary>
    public Result Restore(OpenedBackup backup, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ArgumentNullException.ThrowIfNull(user);
        backup.EnsureUsable();

        var keepOldFiles = false;

        try
        {
            UndoUnfinishedRestore(keepWorkingCopy: backup.WorkingCopy);
            keepOldFiles = !SaveCurrentData(backup.Key, user);
            AfterStep?.Invoke(RestoreStep.CurrentDataSaved);
            Swap(backup, user);
        }
        catch (Exception error)
        {
            // Whatever went wrong, the current data goes back first. If it cannot, the app must close,
            // and nothing more is saved: the next start puts the older files back (DEC-37).
            if (!TryToUndo(backup.WorkingCopy))
            {
                return Result.Failure(new AppError(
                    AppErrorKind.Outside, new BackupException(BackupProblem.NotPutBack).Message, MustClose: true));
            }

            // A failed upgrade or check has no message of its own.
            var expected = BackupWriter.Explain(error);
            var message = expected is null || error is IOException or UnauthorizedAccessException
                ? new BackupException(BackupProblem.CouldNotRestore).Message
                : expected.Message;
            RecordFailure(backup.File, message, user, backup.Key);

            // Anything else is a fault in the app, and is passed on to be logged.
            if (expected is null && error is not (SqliteException or InvalidOperationException))
            {
                throw;
            }

            return Result.Failure(new AppError(AppErrorKind.Outside, message, expected?.Code));
        }

        // The restore is complete. Old files of damaged data are kept for someone to look at.
        FinishAside(keepOldFiles);
        backup.Dispose();
        return Result.Success();
    }

    /// <summary>
    /// Puts the old files back if a restore was cut off, for example by a power cut. Call it at
    /// every start, before the data is opened. True if there was a cut-off restore to undo.
    /// </summary>
    public bool UndoUnfinishedRestore() => UndoUnfinishedRestore(keepWorkingCopy: null);

    // A virus scanner that holds a file usually lets go quickly, so it is tried a few times.
    private bool TryToUndo(string workingCopy)
    {
        foreach (var pause in new[] { 0, 200, 500, 1000, 2000 })
        {
            if (pause > 0)
            {
                Wait(TimeSpan.FromMilliseconds(pause));
            }

            try
            {
                UndoUnfinishedRestore(keepWorkingCopy: workingCopy);
                return true;
            }
            catch (Exception error) when (BackupWriter.Explain(error) is not null)
            {
                // The note stays until every file is back.
            }
        }

        return false;
    }

    private bool UndoUnfinishedRestore(string? keepWorkingCopy)
    {
        var cutOff = File.Exists(NotePath);

        if (cutOff)
        {
            var entries = ReadNote();
            var database = Path.GetFileName(_database);
            var sideFiles = new[] { database + "-wal", database + "-shm" };

            // If the old database is already back, the files beside it are its own and may hold
            // saves, so they stay. Before that, they belong to the restored one.
            var oldIsBack = entries.Any(entry => !entry.InKeys && entry.Name == database && entry.Existed)
                && !File.Exists(_database + Aside);

            // The side files go first, while it can still be told whose they are.
            foreach (var entry in entries.OrderByDescending(entry => !entry.InKeys && sideFiles.Contains(entry.Name)))
            {
                var target = PathOf(entry);

                if (!entry.Existed)
                {
                    if (!(oldIsBack && !entry.InKeys && sideFiles.Contains(entry.Name)))
                    {
                        File.Delete(target);
                    }
                }
                else if (File.Exists(target + Aside))
                {
                    File.Move(target + Aside, target, overwrite: true);
                }
            }

            File.Delete(NotePath);
        }

        if (Directory.Exists(DataFolder))
        {
            foreach (var left in Directory.GetFiles(DataFolder, WorkingCopy + "*"))
            {
                if (keepWorkingCopy is null || !left.StartsWith(keepWorkingCopy, StringComparison.Ordinal))
                {
                    BackupWriter.Remove(left);
                }
            }
        }

        return cutOff;
    }

    // False if the current data or its keys are too damaged to back up. Its files are then kept.
    private bool SaveCurrentData(DataKey backupKey, CurrentUser user)
    {
        if (!File.Exists(_database))
        {
            return true;
        }

        // A PC that lost its Windows key copy still has the same school key as the backup.
        foreach (var key in new[] { currentKey, backupKey }.OfType<DataKey>())
        {
            try
            {
                using var connection = new DbConnectionFactory(_database, key).Open();

                // Copying can hide some damage, and a damaged file is always kept (DEC-36).
                if (connection.Query<string>("PRAGMA quick_check;").ToArray() is not ["ok"])
                {
                    return false;
                }

                new BackupWriter(_keys, key, appVersion, clock, freeSpace)
                    .WriteOrThrow(connection, BackupKind.PreRestore, files.BackupFolder, user);
                return true;
            }
            catch (Exception error) when (IsDamage(error))
            {
                // Try the other key.
            }
        }

        return false;
    }

    private static bool IsDamage(Exception error) => error switch
    {
        KeyException => true,
        DatabaseException known => known.Problem
            is DatabaseProblem.Damaged or DatabaseProblem.NotADatabase or DatabaseProblem.CouldNotUnlock,
        SqliteException sqlite => sqlite.SqliteErrorCode is 11 or 26,
        _ => false,
    };

    private void Swap(OpenedBackup backup, CurrentUser user)
    {
        Directory.CreateDirectory(_keysFolder);
        var entries = Targets(backup.Key);

        foreach (var entry in entries)
        {
            File.Delete(PathOf(entry) + Aside);
        }

        WriteNote(entries);
        AfterStep?.Invoke(RestoreStep.SwapStarted);

        foreach (var entry in entries.Where(entry => entry.Existed))
        {
            File.Move(PathOf(entry), PathOf(entry) + Aside);
        }

        AfterStep?.Invoke(RestoreStep.CurrentFilesMovedAside);
        File.Move(backup.WorkingCopy, _database);
        AfterStep?.Invoke(RestoreStep.DatabaseInPlace);
        _keys.WriteProtectedCopies(backup.Copies);
        _keys.SaveForWindowsUser(backup.Key);
        AfterStep?.Invoke(RestoreStep.KeysInPlace);

        var database = new DbConnectionFactory(_database, backup.Key);
        var writer = new BackupWriter(_keys, backup.Key, appVersion, clock, freeSpace);

        using (var connection = database.Open())
        {
            new MigrationRunner(Migrations, appVersion).Upgrade(connection, writer.BeforeUpdate(files.BackupFolder));

            // A restore is not an update: the data now counts as used by this program (DEC-109).
            if (DataVersion.Of(appVersion) is { } number)
            {
                DataVersion.Write(connection, number);
            }

            AfterStep?.Invoke(RestoreStep.Upgraded);
            user = UserIn(connection, user);
        }

        writer.Record(database, "RESTORE", backup.File, new FileInfo(backup.File).Length, backup.About.Sha256, null, user);
        AfterStep?.Invoke(RestoreStep.Recorded);

        // From here on the restored data is the school's data.
        File.Delete(NotePath);
    }

    private List<SwapEntry> Targets(DataKey newKey)
    {
        var name = Path.GetFileName(_database);
        var entries = new List<SwapEntry>
        {
            new(false, name, false),
            new(false, name + "-wal", false),
            new(false, name + "-shm", false),
            new(true, KeyStore.PasswordFile, false),
            new(true, KeyStore.RecoveryFile, false),
            new(true, _keys.WindowsFile(), false),
        };

        // Other Windows users' copies open the old key only. Without them, they are asked for the
        // password once, instead of being told the data cannot be unlocked.
        if (currentKey is null || !CryptographicOperations.FixedTimeEquals(currentKey.Bytes, newKey.Bytes))
        {
            entries.AddRange(Directory.GetFiles(_keysFolder, "windows-*.json")
                .Select(path => Path.GetFileName(path))
                .Where(file => file != _keys.WindowsFile())
                .Select(file => new SwapEntry(true, file, false)));
        }

        return entries.Select(entry => entry with { Existed = File.Exists(PathOf(entry)) }).ToList();
    }

    private void FinishAside(bool keep)
    {
        var kept = Path.Combine(
            DataFolder, "damaged-" + clock.UtcNow.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
        var folders = new[] { DataFolder, _keysFolder };

        foreach (var old in folders.SelectMany(folder => Directory.GetFiles(folder, "*" + Aside)).Distinct())
        {
            try
            {
                if (keep)
                {
                    Directory.CreateDirectory(kept);
                    File.Move(old, Path.Combine(kept, Path.GetFileName(old)[..^Aside.Length]), overwrite: true);
                }
                else
                {
                    File.Delete(old);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The restore has worked. A file left aside does no harm.
            }
        }
    }

    private string PathOf(SwapEntry entry) =>
        Path.Combine(entry.InKeys ? _keysFolder : DataFolder, Path.GetFileName(entry.Name));

    // Written beside and renamed, so it is either whole or not there.
    private void WriteNote(List<SwapEntry> entries)
    {
        var temporary = NotePath + ".tmp";

        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(entries)));
            stream.Flush(flushToDisk: true);
        }

        File.Move(temporary, NotePath, overwrite: true);
    }

    private SwapEntry[] ReadNote()
    {
        try
        {
            return JsonSerializer.Deserialize<SwapEntry[]>(File.ReadAllText(NotePath))
                ?? throw new BackupException(BackupProblem.CouldNotRestore);
        }
        catch (JsonException)
        {
            throw new BackupException(BackupProblem.CouldNotRestore);
        }
    }

    private static (KeyCopies, BackupAbout) ReadTexts(string file)
    {
        try
        {
            return BackupFile.ReadTexts(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new BackupException(BackupProblem.CouldNotRead);
        }
    }

    private void Extract(string file, string working, BackupAbout about)
    {
        var length = new FileInfo(file).Length;

        if ((freeSpace ?? BackupWriter.FreeSpace)(DataFolder) < length)
        {
            throw new DatabaseException(DatabaseProblem.DiskFull);
        }

        BackupFile.ExtractDatabase(file, working, about.Sha256);
    }

    // The same box takes the password or the Recovery Key (UI-41).
    private static DataKey Unlock(KeyCopies copies, string secret)
    {
        var password = WrappedKey.FromJson(copies.Password);
        var recovery = WrappedKey.FromJson(copies.Recovery);
        var code = RecoveryKey.Parse(secret);

        // Both copies are put on this PC, so a backup with one damaged copy is refused (BUG-056).
        if (password is null || recovery is null)
        {
            throw new BackupException(BackupProblem.Damaged);
        }

        var key = (secret.Length > 0 ? password.Unwrap(secret) : null)
            ?? (code is null ? null : recovery.Unwrap(code.Characters));

        if (key is not null)
        {
            return key;
        }

        throw new KeyException(code is null ? KeyProblem.WrongPassword : KeyProblem.WrongRecoveryKey);
    }

    // Returns the school's name. A newer database is refused, and anything broken is "damaged".
    private string CheckCopy(string working, DataKey key)
    {
        try
        {
            using var connection = new DbConnectionFactory(working, key, pickedByUser: true).Open();
            BackupWriter.CheckWhole(connection);

            var version = connection.ExecuteScalar<long?>("SELECT max(version) FROM schema_version;");

            if (version is null)
            {
                throw new BackupException(BackupProblem.Damaged);
            }

            if (version > Migrations.Count)
            {
                throw new NewerDatabaseException();
            }

            BackupWriter.RefusePractice(connection);
            return BackupWriter.SchoolName(connection);
        }
        catch (Exception error) when (error is SqliteException or DatabaseException)
        {
            throw new BackupException(BackupProblem.Damaged);
        }
    }

    // Empty if there is no school here, or its data cannot be read.
    private string CurrentSchool(DataKey backupKey)
    {
        foreach (var key in new[] { currentKey, backupKey }.OfType<DataKey>().Where(_ => File.Exists(_database)))
        {
            try
            {
                using var connection = new DbConnectionFactory(_database, key).Open();
                return BackupWriter.SchoolName(connection);
            }
            catch (Exception error) when (BackupWriter.Explain(error) is not null)
            {
                // Try the other key.
            }
        }

        return "";
    }

    // Failed attempts are recorded in the data that stays in use, if there is any that can be written.
    private void RecordFailure(string file, string message, CurrentUser user, DataKey? backupKey)
    {
        foreach (var key in new[] { currentKey, backupKey }.OfType<DataKey>().Where(_ => File.Exists(_database)))
        {
            try
            {
                new BackupWriter(_keys, key, appVersion, clock, freeSpace).Record(
                    new DbConnectionFactory(_database, key), "RESTORE", Path.GetFullPath(file), null, null, message, user);
                return;
            }
            catch (Exception error) when (BackupWriter.Explain(error) is not null)
            {
                // Try the other key.
            }
        }
    }

    // The same person in the restored data, or "System" if that data does not know them.
    private static CurrentUser UserIn(SqliteConnection connection, CurrentUser user) =>
        connection.ExecuteScalar<string?>("SELECT display_name FROM app_user WHERE id = @Id;", new { user.Id }) == user.Name
            ? user
            : CurrentUser.System;

    private static void Discard(string working) =>
        BackupWriter.Remove(working, working + "-wal", working + "-shm");

    private sealed record SwapEntry(bool InKeys, string Name, bool Existed);
}

/// <summary>An unlocked and checked backup, ready to restore.</summary>
public sealed class OpenedBackup : IOpenedBackup
{
    private bool _disposed;

    internal OpenedBackup(
        string file, string workingCopy, DataKey key, KeyCopies copies, BackupAbout about, BackupContents contents)
    {
        File = file;
        WorkingCopy = workingCopy;
        Key = key;
        Copies = copies;
        About = about;
        Contents = contents;
    }

    public BackupContents Contents { get; }

    internal string File { get; }

    internal string WorkingCopy { get; }

    internal DataKey Key { get; }

    internal KeyCopies Copies { get; }

    internal BackupAbout About { get; }

    // A restore that failed may have used up the working copy. The backup is then opened again.
    internal void EnsureUsable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!System.IO.File.Exists(WorkingCopy))
        {
            throw new InvalidOperationException("Open the backup again before restoring it.");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Key.Dispose();
        BackupWriter.Remove(WorkingCopy, WorkingCopy + "-wal", WorkingCopy + "-shm");
    }
}
