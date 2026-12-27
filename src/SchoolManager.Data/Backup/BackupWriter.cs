using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using SchoolManager.Application.Backup;
using SchoolManager.Application.Common;
using SchoolManager.Data.Connection;
using SchoolManager.Data.Keys;

namespace SchoolManager.Data.Backup;

/// <summary>Makes a locked backup and proves it good before it counts (ARCHITECTURE.md section 6).</summary>
/// <param name="key">The key that locks the data being backed up.</param>
/// <param name="freeSpace">Bytes free on the disk of a folder. Tests give their own.</param>
public sealed class BackupWriter(
    KeyStore keys,
    DataKey key,
    string appVersion,
    IClock clock,
    Func<string, long?>? freeSpace = null)
{
    private const string WorkingName = ".backup-";

    /// <summary>
    /// Makes a backup of the open database and records the attempt in <c>backup_log</c>, whether it
    /// worked or not. The connection must not be inside a transaction.
    /// </summary>
    public Result<BackupInfo> Write(SqliteConnection source, BackupKind kind, string folder, CurrentUser user)
    {
        try
        {
            return Result.Success(WriteOrThrow(source, kind, folder, user));
        }
        catch (Exception error) when (Explain(error) is { } plain)
        {
            return Result.Failure<BackupInfo>(plain);
        }
    }

    /// <summary>
    /// True if the last thing saved in this data is its own PRE_UPDATE backup in the folder, and that backup is
    /// still whole. An upgrade that failed and is tried again then needs no second one (DEC-80).
    /// </summary>
    public bool HasBackupBeforeUpdate(SqliteConnection source, string folder)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);

        // A backup writes its own two rows after it is made. Anything saved later adds another history row.
        var last = source.QuerySingleOrDefault<(string? Path, string? Sha256)>(
            """
            SELECT b.file_path, b.sha256 FROM audit_log a JOIN backup_log b ON b.id = a.entity_id
            WHERE a.id = (SELECT max(id) FROM audit_log) AND a.entity = 'backup_log' AND b.kind = 'PRE_UPDATE' AND b.succeeded = 1;
            """);

        if (last is not { Path: { } path, Sha256: { } sha256 }
            || !string.Equals(Path.GetDirectoryName(path), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)
            || !File.Exists(path))
        {
            return false;
        }

        var check = Path.Combine(Path.GetFullPath(folder), $"{WorkingName}{Guid.NewGuid():N}.check");

        try
        {
            // Read back as when it was made. A file that was damaged since is not relied on.
            var (copies, about) = BackupFile.ReadTexts(path);

            // An upgrade that worked adds no history row, so its backup is still the last thing. That one holds
            // the data from before the upgrade, and the next upgrade needs its own (BUG-202).
            var version = source.ExecuteScalar<long>("SELECT max(version) FROM schema_version;");

            // A backup that a program made before an earlier update is not this program's: it holds the data from before
            // that update (DEC-109).
            if (about.Sha256 != sha256 || about.DatabaseVersion != version || about.AppVersion != appVersion
                || copies != keys.ReadProtectedCopies())
            {
                return false;
            }

            Verify(path, check, copies, about);
            return true;
        }
        catch (Exception error) when (Explain(error) is not null || error is InvalidDataException)
        {
            return false;
        }
        finally
        {
            Remove(check, check + "-wal", check + "-shm");
        }
    }

    /// <summary>The PRE_UPDATE backup for <see cref="MigrationRunner.Upgrade"/>. It throws if it cannot.</summary>
    public Action<SqliteConnection> BeforeUpdate(string folder) =>
        source => WriteOrThrow(source, BackupKind.PreUpdate, folder, CurrentUser.System);

    internal BackupInfo WriteOrThrow(SqliteConnection source, BackupKind kind, string folder, CurrentUser user)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(user);

        var target = Path.GetFullPath(folder);
        BackupInfo made;

        try
        {
            made = Make(source, kind, target);
        }
        catch (Exception error) when (Explain(error) is { } plain)
        {
            try
            {
                Record(source, kind, target, null, plain.Message, user);
            }
            catch (Exception second) when (Explain(second) is not null)
            {
                // The data itself cannot be written, so the first problem is the one to report.
            }

            throw;
        }

        Record(source, kind, made.Path, made, null, user);
        return made;
    }

    /// <summary>The plain message for a problem that can be expected, or null for a fault in the app.</summary>
    internal static AppError? Explain(Exception error)
    {
        var (message, code) = error switch
        {
            BackupException or KeyException or NewerDatabaseException => (error.Message, (int?)null),
            DatabaseException known => (known.Message, known.SqliteErrorCode),

            // Read-only, input or output, full, or cannot open: the backup's disk.
            SqliteException { SqliteErrorCode: 8 or 10 or 13 or 14 } sqlite =>
                (new BackupException(BackupProblem.CouldNotSave).Message, sqlite.SqliteErrorCode),
            SqliteException sqlite when DbConnectionFactory.Describe(sqlite) is { } known =>
                (known.Message, known.SqliteErrorCode),
            IOException or UnauthorizedAccessException =>
                (new BackupException(BackupProblem.CouldNotSave).Message, null),
            _ => (null, null),
        };

        return message is null ? null : new AppError(AppErrorKind.Outside, message, code);
    }

    internal static long? FreeSpace(string folder)
    {
        try
        {
            return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace;
        }
        catch (ArgumentException)
        {
            // A network share has no drive to ask. Writing will fail by itself if it is full.
            return null;
        }
    }

    private BackupInfo Make(SqliteConnection source, BackupKind kind, string folder)
    {
        RefusePractice(source);
        Directory.CreateDirectory(folder);
        RemoveLeftOvers(folder);

        var size = source.ExecuteScalar<long>("PRAGMA page_count;") * source.ExecuteScalar<long>("PRAGMA page_size;");

        if ((freeSpace ?? FreeSpace)(folder) < size * 2)
        {
            throw new BackupException(BackupProblem.CouldNotSave);
        }

        var copies = keys.ReadProtectedCopies();

        // Every working file is made inside the final folder, so it keeps its permissions (DEC-17).
        var work = Path.Combine(folder, $"{WorkingName}{Guid.NewGuid():N}");
        var clean = work + ".db";
        var zip = work + ".tmp";
        var check = work + ".check";

        try
        {
            source.Execute("VACUUM INTO @Path;", new { Path = clean });

            var now = clock.UtcNow;
            var about = new BackupAbout(
                SchoolName(source),
                now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                appVersion,
                (int)source.ExecuteScalar<long>("SELECT max(version) FROM schema_version;"),
                BackupFile.Fingerprint(clean));
            BackupFile.Write(zip, clean, copies, about);
            File.Delete(clean);

            try
            {
                Verify(zip, check, copies, about);
            }
            catch (DatabaseException error) when (error.Problem is not DatabaseProblem.Damaged)
            {
                // The backup's disk, such as a USB stick pulled out. The school's data is not to blame.
                throw new BackupException(BackupProblem.CouldNotSave);
            }

            var path = FreeName(folder, kind, now.ToLocalTime());
            var length = new FileInfo(zip).Length;
            File.Move(zip, path);
            return new BackupInfo(path, length, about.Sha256);
        }
        finally
        {
            Remove(clean, zip, check, check + "-wal", check + "-shm");
        }
    }

    // A backup cut off by a power cut leaves working files as large as the data (BUG-060). Only old
    // ones go, so that a backup being made at this moment keeps its own.
    private void RemoveLeftOvers(string folder)
    {
        var dayAgo = clock.UtcNow.UtcDateTime.AddDays(-1);

        Remove(Directory.GetFiles(folder, WorkingName + "*")
            .Where(file => File.GetLastWriteTimeUtc(file) < dayAgo)
            .ToArray());
    }

    // Read back from the disk, the backup must hold what was meant and its database must open.
    private void Verify(string zip, string check, KeyCopies copies, BackupAbout about)
    {
        var (readKeys, readAbout) = BackupFile.ReadTexts(zip);

        if (readKeys != copies || readAbout != about)
        {
            throw new BackupException(BackupProblem.CouldNotSave);
        }

        BackupFile.ExtractDatabase(zip, check, about.Sha256);

        using var connection = new DbConnectionFactory(check, key).Open();
        CheckWhole(connection);
    }

    internal static void CheckWhole(SqliteConnection connection)
    {
        if (connection.Query<string>("PRAGMA integrity_check;").ToArray() is not ["ok"]
            || connection.Query("PRAGMA foreign_key_check;").Any())
        {
            throw new DatabaseException(DatabaseProblem.Damaged);
        }
    }

    internal static void RefusePractice(SqliteConnection connection)
    {
        if (connection.ExecuteScalar<long?>("SELECT is_practice FROM school_profile WHERE id = 1;") == 1)
        {
            throw new BackupException(BackupProblem.Practice);
        }
    }

    internal static string SchoolName(SqliteConnection connection) =>
        connection.ExecuteScalar<string?>("SELECT name FROM school_profile WHERE id = 1;") ?? "";

    internal static void Remove(params string[] files)
    {
        foreach (var file in files)
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Left behind, for example on a pulled USB stick. It is never listed as a backup.
            }
        }
    }

    private static string FreeName(string folder, BackupKind kind, DateTimeOffset local)
    {
        var name = $"SchoolManager-{local.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Code(kind)}";
        var path = Path.Combine(folder, name + BackupFile.Extension);

        for (var number = 2; File.Exists(path); number++)
        {
            path = Path.Combine(folder, $"{name}-{number}{BackupFile.Extension}");
        }

        return path;
    }

    private static string Code(BackupKind kind) => kind switch
    {
        BackupKind.Daily => "DAILY",
        BackupKind.Usb => "USB",
        BackupKind.Manual => "MANUAL",
        BackupKind.PreUpdate => "PRE_UPDATE",
        BackupKind.PreRestore => "PRE_RESTORE",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private void Record(
        SqliteConnection source, BackupKind kind, string path, BackupInfo? made, string? message, CurrentUser user) =>
        Record(new DbConnectionFactory(source.DataSource, key), Code(kind), path, made?.SizeBytes, made?.Sha256, message, user);

    /// <summary>One row in <c>backup_log</c> and one in the history (RULE-42). No message means success.</summary>
    internal void Record(
        DbConnectionFactory database, string kind, string path, long? size, string? sha256, string? message, CurrentUser user)
    {
        using var unit = new UnitOfWork(database, clock);
        var succeeded = message is null;

        var id = unit.Connection.ExecuteScalar<long>(
            """
            INSERT INTO backup_log (kind, file_path, size_bytes, sha256, succeeded, message, at, user_id)
            VALUES (@Kind, @Path, @Size, @Sha256, @Succeeded, @Message, @At, @User)
            RETURNING id;
            """,
            new
            {
                Kind = kind,
                Path = path,
                Size = size,
                Sha256 = sha256,
                Succeeded = succeeded,
                Message = message,
                At = clock.UtcNow.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                User = user.Id,
            },
            unit.Transaction);
        unit.History.Add(user, new HistoryEntry(
            kind == "RESTORE" ? "RESTORE" : "BACKUP",
            "backup_log",
            id,
            NewValues: new { kind, succeeded }));
        unit.Commit();
    }
}
