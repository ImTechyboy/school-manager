using System.Globalization;
using Microsoft.Data.Sqlite;

namespace SchoolManager.Data.Connection;

/// <summary>Why the database could not be used.</summary>
public enum DatabaseProblem
{
    FileMissing,
    FolderMissing,
    FolderReadOnly,
    NotADatabase,
    CouldNotUnlock,
    Busy,
    Damaged,
    CouldNotOpen,
    ReadWriteFailed,
    DiskFull,
}

/// <summary>
/// A database problem the user can be told about. It carries only the plain message, never the
/// library's own error or a command, so the key cannot travel with it.
/// </summary>
public sealed class DatabaseException(DatabaseProblem problem, bool ownFile = false, int? sqliteErrorCode = null)
    : Exception(MessageFor(problem, ownFile))
{
    private const string Damaged =
        "The data file looks damaged. Please restore a backup. The damaged file will be kept.";

    public DatabaseProblem Problem { get; } = problem;

    /// <summary>For the log only.</summary>
    public int? SqliteErrorCode { get; } = sqliteErrorCode;

    private static string MessageFor(DatabaseProblem problem, bool ownFile) => problem switch
    {
        // The school's own file is not "some other file": it has been damaged (DEC-16).
        DatabaseProblem.NotADatabase when ownFile => Damaged,
        DatabaseProblem.Damaged => Damaged,
        DatabaseProblem.CouldNotOpen => "The data file could not be opened. Close other programs that may be using it, "
            + "then try again. If this keeps happening, ask your computer person to check that you are allowed to open it.",
        DatabaseProblem.ReadWriteFailed => "The data could not be read or saved. Check that the disk is connected, then try again.",
        DatabaseProblem.DiskFull => "The disk is full, so this change was not saved. Free some space, then try again.",
        DatabaseProblem.FileMissing => "The data file was not found.",
        DatabaseProblem.FolderMissing => "The data folder was not found.",
        DatabaseProblem.FolderReadOnly => "The data folder is read-only. Allow changes to it and try again.",
        DatabaseProblem.NotADatabase => "This file is not a School Manager database.",
        DatabaseProblem.CouldNotUnlock => "This data could not be unlocked.",
        DatabaseProblem.Busy => "The data is busy. Please try again.",
        _ => throw new ArgumentOutOfRangeException(nameof(problem)),
    };
}

/// <summary>
/// The only place that opens a database connection (SCHEMA.md section 3). The file uses the
/// SQLCipher 4 format. The caller owns the key and disposes of each connection.
/// </summary>
public sealed class DbConnectionFactory
{
    private const int BusyWaitSeconds = 5;
    private const int PageSize = 4096;

    private readonly string _path;
    private readonly DataKey _key;
    private readonly bool _pickedByUser;

    static DbConnectionFactory() => SQLitePCL.Batteries_V2.Init();

    /// <param name="pickedByUser">
    /// True for a file the user chose, such as one to restore. False for the school's own data file.
    /// </param>
    public DbConnectionFactory(string databasePath, DataKey key, bool pickedByUser = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        ArgumentNullException.ThrowIfNull(key);

        _path = Path.GetFullPath(databasePath);
        _key = key;
        _pickedByUser = pickedByUser;
    }

    /// <summary>
    /// True only while a file is being made that is thrown away if anything goes wrong. It does not wait for the
    /// disk after each save, so its maker does that once at the end.
    /// </summary>
    internal bool IsDraft { get; init; }

    /// <summary>Opens a database that already exists.</summary>
    public SqliteConnection Open() => Connect(mayCreate: false);

    /// <summary>Opens the database, making an empty locked one first if there is no file.</summary>
    public SqliteConnection OpenOrCreate() => Connect(mayCreate: true);

    /// <summary>
    /// Turns an error from a later command into a plain one, or returns null if it is not one
    /// the user can act on.
    /// </summary>
    public static DatabaseException? Describe(SqliteException error)
    {
        ArgumentNullException.ThrowIfNull(error);

        // SQLITE_BUSY, SQLITE_LOCKED, SQLITE_READONLY, SQLITE_IOERR, SQLITE_CORRUPT, SQLITE_FULL,
        // SQLITE_CANTOPEN and SQLITE_NOTADB. A wrong key is told apart when the file is opened, so
        // NOTADB from a later command means a damaged page.
        DatabaseProblem? problem = error.SqliteErrorCode switch
        {
            5 or 6 => DatabaseProblem.Busy,
            8 => DatabaseProblem.FolderReadOnly,
            10 => DatabaseProblem.ReadWriteFailed,
            11 or 26 => DatabaseProblem.Damaged,
            13 => DatabaseProblem.DiskFull,
            14 => DatabaseProblem.CouldNotOpen,
            _ => null,
        };

        return problem is { } known ? new DatabaseException(known, sqliteErrorCode: error.SqliteErrorCode) : null;
    }

    private SqliteConnection Connect(bool mayCreate)
    {
        CheckPlace(mayCreate);

        // Only files that are not there now can be removed if creating the database fails (BUG-011).
        string[] newFiles = mayCreate && !File.Exists(_path)
            ? new[] { _path, _path + "-wal", _path + "-shm" }.Where(file => !File.Exists(file)).ToArray()
            : [];

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = _path,
            Mode = mayCreate ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            Pooling = false,

            // Without this the library keeps retrying a busy database for 30 seconds.
            DefaultTimeout = BusyWaitSeconds,
        }.ToString());

        try
        {
            connection.Open();
            Unlock(connection);
            CheckSettings(connection);
            return connection;
        }
        catch (SqliteException error)
        {
            connection.Dispose();
            Remove(newFiles);

            // SQLITE_NOTADB means a wrong key, or a file that is something else.
            if (error.SqliteErrorCode == 26)
            {
                throw WhyUnreadable();
            }

            if (Describe(error) is { } plain)
            {
                throw plain;
            }

            throw;
        }
        catch
        {
            connection.Dispose();
            Remove(newFiles);
            throw;
        }
    }

    private static void Remove(string[] files)
    {
        foreach (var file in files.Where(File.Exists))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // The message for the original problem matters more than a file left behind.
            }
        }
    }

    private void CheckPlace(bool mayCreate)
    {
        var folder = Path.GetDirectoryName(_path);

        if (!Directory.Exists(folder))
        {
            throw new DatabaseException(DatabaseProblem.FolderMissing);
        }

        var file = new FileInfo(_path);

        if (!file.Exists && !mayCreate)
        {
            throw new DatabaseException(DatabaseProblem.FileMissing);
        }

        // 1 to 15 bytes is an impossible size, and the library stops with an error it cannot name
        // (BUG-036). It is refused here, before anything is sent to it or written. An empty file
        // would be treated as a new database, which only creating may do.
        if (file.Exists && (file.Length is > 0 and < 16 || (file.Length == 0 && !mayCreate)))
        {
            throw Unreadable();
        }

        // Saving needs new files beside the database, so the folder must accept them.
        if ((file.Exists && file.IsReadOnly) || !CanWriteTo(folder))
        {
            throw new DatabaseException(DatabaseProblem.FolderReadOnly);
        }
    }

    private static bool CanWriteTo(string folder)
    {
        try
        {
            using var probe = new FileStream(
                Path.Combine(folder, $".write-check-{Guid.NewGuid():N}"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception error) when (error is UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    // The order matters: the format first, then the key, then everything else.
    private void Unlock(SqliteConnection connection)
    {
        Execute(connection, "PRAGMA cipher = 'sqlcipher';");
        Execute(connection, "PRAGMA legacy = 4;");

        // The only command built as text, because a PRAGMA takes no parameter. Never log it.
        SendKey(connection);

        Execute(connection, "PRAGMA foreign_keys = ON;");
        Execute(connection, "PRAGMA busy_timeout = 5000;");
        Execute(connection, "PRAGMA journal_mode = WAL;");
        Execute(connection, $"PRAGMA synchronous = {(IsDraft ? "OFF" : "FULL")};");

        // Reading once makes a wrong key fail now and not at the first real query.
        Read(connection, "SELECT count(*) FROM sqlite_master;");
    }

    private void SendKey(SqliteConnection connection)
    {
        var command = KeyCommand(Convert.ToHexString(_key.Bytes));

        try
        {
            Execute(connection, command);
        }
        catch (SqliteException)
        {
            // The library's error is dropped on purpose, in case it repeats the command.
            throw new InvalidOperationException("The database did not accept the key.");
        }
    }

    private static string KeyCommand(string hex) =>
        hex.Length == DataKey.Length * 2 && hex.All(char.IsAsciiHexDigit)
            ? $"PRAGMA key = \"x'{hex}'\";"
            : throw new InvalidOperationException("The data key is not 64 hex digits.");

    private void CheckSettings(SqliteConnection connection)
    {
        if (Read(connection, "PRAGMA foreign_keys;") != "1"
            || !string.Equals(Read(connection, "PRAGMA journal_mode;"), "wal", StringComparison.OrdinalIgnoreCase)
            || Read(connection, "PRAGMA synchronous;") != (IsDraft ? "0" : "2"))
        {
            throw new InvalidOperationException("The database did not accept its safety settings.");
        }
    }

    // A plain SQLite file is refused as "could not be unlocked" (TEST-005). Anything else whose
    // size is not a whole number of pages cannot be a locked database at all.
    private DatabaseException WhyUnreadable()
    {
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Span<byte> start = stackalloc byte[16];
            var read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);

            if (start[..read].SequenceEqual("SQLite format 3\0"u8))
            {
                return new DatabaseException(DatabaseProblem.CouldNotUnlock);
            }

            return stream.Length == 0 || stream.Length % PageSize != 0
                ? Unreadable()
                : new DatabaseException(DatabaseProblem.CouldNotUnlock);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return new DatabaseException(DatabaseProblem.CouldNotOpen);
        }
    }

    // A file that cannot be a database at all: "damaged" if it is the school's own.
    private DatabaseException Unreadable() => new(DatabaseProblem.NotADatabase, ownFile: !_pickedByUser);

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static string? Read(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }
}
